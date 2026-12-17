using System.Text.Json;

namespace IpDash.Core.Dhcp;

/// <summary>Thread-safe lease table keyed by IP, optionally persisted to a JSON file.</summary>
public sealed class LeaseStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Lease> _byIp = new(StringComparer.Ordinal);
    private readonly string? _path;
    private readonly object _saveGate = new();

    public event EventHandler? Changed;

    public LeaseStore(string? path = null)
    {
        _path = path;
        Load();
    }

    public IReadOnlyList<Lease> Snapshot()
    {
        lock (_gate) return _byIp.Values.Select(l => l.Clone()).OrderBy(l => Version.Parse(l.Ip)).ToList();
    }

    public Lease? GetByIp(string ip)
    {
        lock (_gate) return _byIp.TryGetValue(ip, out var l) ? l.Clone() : null;
    }

    /// <summary>Most recent lease for a MAC, if any.</summary>
    public Lease? GetByMac(string mac)
    {
        lock (_gate)
            return _byIp.Values.Where(l => l.Mac == mac && l.State != LeaseState.Declined)
                .OrderByDescending(l => l.Expires).FirstOrDefault()?.Clone();
    }

    public void Upsert(Lease lease)
    {
        lock (_gate)
        {
            // A MAC holds a single address: drop stale records for the same client elsewhere.
            foreach (var other in _byIp.Values.Where(l => l.Mac == lease.Mac && l.Ip != lease.Ip && l.State != LeaseState.Declined).ToList())
                _byIp.Remove(other.Ip);
            _byIp[lease.Ip] = lease.Clone();
        }
        OnChanged();
    }

    public bool Remove(string ip)
    {
        bool removed;
        lock (_gate) removed = _byIp.Remove(ip);
        if (removed) OnChanged();
        return removed;
    }

    public void Clear()
    {
        lock (_gate) _byIp.Clear();
        OnChanged();
    }

    private int _saveScheduled;

    private void OnChanged()
    {
        // Coalesce writes: at most one save every 2 s, however many packets arrive.
        if (_path is not null && Interlocked.Exchange(ref _saveScheduled, 1) == 0)
        {
            _ = Task.Delay(TimeSpan.FromSeconds(2)).ContinueWith(_ =>
            {
                Interlocked.Exchange(ref _saveScheduled, 0);
                Save();
            }, TaskScheduler.Default);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Writes pending changes now (on stop and exit).</summary>
    public void Flush() => Save();

    private void Load()
    {
        if (_path is null || !File.Exists(_path) || new FileInfo(_path).Length > 20_000_000) return;
        try
        {
            var leases = JsonSerializer.Deserialize<List<Lease>>(File.ReadAllText(_path)) ?? [];
            lock (_gate)
                foreach (var l in leases) _byIp[l.Ip] = l;
        }
        catch (Exception)
        {
            // A corrupt lease file must not stop the server; start empty.
        }
    }

    private void Save()
    {
        if (_path is null) return;
        try
        {
            List<Lease> copy;
            lock (_gate) copy = _byIp.Values.Select(l => l.Clone()).ToList();
            lock (_saveGate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                var tmp = _path + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(copy, new JsonSerializerOptions { WriteIndented = true }));
                File.Move(tmp, _path, overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Persistence is best effort.
        }
    }
}
