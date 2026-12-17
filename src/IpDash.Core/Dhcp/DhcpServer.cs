using IpDash.Core.Localization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace IpDash.Core.Dhcp;

/// <summary>Runs a <see cref="DhcpEngine"/> on UDP port 67 of one local IPv4 address.</summary>
public sealed class DhcpServer : IAsyncDisposable
{
    private readonly DhcpEngine _engine;
    private readonly RateLimiter _limiter = new();
    private readonly LeaseStore _leases;
    private DateTimeOffset _lastDropReport;
    private Socket? _socket;
    private CancellationTokenSource? _cts;
    private Task? _loop;

    public event Action<string>? Log;

    public bool IsRunning => _loop is { IsCompleted: false };

    public DhcpServer(DhcpServerConfig config, LeaseStore leases)
    {
        _engine = new DhcpEngine(config, leases, isInUse: PingAsync);
        _leases = leases;
        _engine.Log += m => Log?.Invoke(m);
    }

    public void Start()
    {
        if (IsRunning) return;

        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp)
        {
            EnableBroadcast = true,
        };
        try
        {
            // On Windows a socket bound to an interface address also receives the broadcasts that
            // arrive on that interface, and broadcasts it sends leave through that interface.
            socket.Bind(new IPEndPoint(_engine.ServerAddress, DhcpEngine.ServerPort));
        }
        catch (SocketException ex)
        {
            socket.Dispose();
            throw new InvalidOperationException(ex.SocketErrorCode switch
            {
                SocketError.AddressAlreadyInUse =>
                    L.T("El puerto 67 ya está en uso. ¿Hay otro servidor DHCP corriendo (por ejemplo, Conexión compartida a Internet)?"),
                SocketError.AddressNotAvailable =>
                    L.T("La IP {0} no está configurada en ningún adaptador. Asignala primero como IP fija.", _engine.ServerAddress),
                SocketError.AccessDenied => L.T("Sin permiso para usar el puerto 67. Ejecutá la app como administrador."),
                _ => L.T("No se pudo abrir el puerto 67: {0}", ex.Message),
            }, ex);
        }

        _socket = socket;
        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => ReceiveLoopAsync(socket, _cts.Token));
        Log?.Invoke(L.T("Servidor DHCP iniciado en {0}:67", _engine.ServerAddress));
    }

    public async Task StopAsync()
    {
        if (_cts is null) return;
        _cts.Cancel();
        _socket?.Dispose();
        try { if (_loop is not null) await _loop; } catch (OperationCanceledException) { }
        _cts.Dispose();
        _cts = null;
        _leases.Flush();
        _socket = null;
        _loop = null;
        Log?.Invoke(L.T("Servidor DHCP detenido."));
    }

    private async Task ReceiveLoopAsync(Socket socket, CancellationToken ct)
    {
        var buffer = new byte[1500];
        while (!ct.IsCancellationRequested)
        {
            SocketReceiveFromResult received;
            try
            {
                received = await socket.ReceiveFromAsync(buffer, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0), ct);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionReset)
            {
                continue; // ICMP port unreachable from an earlier unicast; harmless.
            }

            // Clients send from port 68; relay agents from 67. Anything else is not DHCP.
            if (received.RemoteEndPoint is not IPEndPoint { Port: 67 or 68 }) continue;
            if (!DhcpPacket.TryParse(buffer.AsSpan(0, received.ReceivedBytes), out var request)) continue;

            var now = DateTimeOffset.Now;
            if (!_limiter.TryAcquire(request.ClientMac, now))
            {
                if (now - _lastDropReport > TimeSpan.FromSeconds(30))
                {
                    _lastDropReport = now;
                    Log?.Invoke(L.T("Demasiados paquetes DHCP: se descartaron {0} en total (posible inundación).", _limiter.Dropped));
                }
                continue;
            }

            try
            {
                var reply = await _engine.HandleAsync(request, ct);
                if (reply is not null)
                    await socket.SendToAsync(reply.Packet.ToBytes(), SocketFlags.None, reply.Destination, ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                Log?.Invoke(L.T("Error procesando {0}: {1}", request, ex.Message));
            }
        }
    }

    private static async Task<bool> PingAsync(IPAddress ip, CancellationToken ct)
    {
        try
        {
            using var ping = new Ping();
            var r = await ping.SendPingAsync(ip, TimeSpan.FromMilliseconds(400), cancellationToken: ct);
            return r.Status == IPStatus.Success;
        }
        catch (PingException)
        {
            return false;
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
