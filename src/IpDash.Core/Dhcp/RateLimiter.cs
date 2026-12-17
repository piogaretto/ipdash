namespace IpDash.Core.Dhcp;

/// <summary>
/// Token buckets that cap how many DHCP packets are processed per second, overall and per client MAC,
/// so a flood of packets cannot pin the CPU, fill the log or rewrite the lease file continuously.
/// </summary>
public sealed class RateLimiter(double globalPerSecond = 100, double globalBurst = 200,
    double perClientPerSecond = 5, double perClientBurst = 20, int maxTrackedClients = 4096)
{
    private readonly object _gate = new();
    private readonly Bucket _global = new(globalBurst);
    private readonly Dictionary<string, Bucket> _clients = new();

    public long Dropped { get; private set; }

    public bool TryAcquire(string clientKey, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_clients.Count >= maxTrackedClients && !_clients.ContainsKey(clientKey))
                Prune(now);

            if (!_clients.TryGetValue(clientKey, out var client))
            {
                if (_clients.Count >= maxTrackedClients) { Dropped++; return false; }
                client = new Bucket(perClientBurst) { Last = now };
                _clients[clientKey] = client;
            }

            _global.Refill(now, globalPerSecond, globalBurst);
            client.Refill(now, perClientPerSecond, perClientBurst);
            if (_global.Tokens < 1 || client.Tokens < 1) { Dropped++; return false; }
            _global.Tokens--;
            client.Tokens--;
            return true;
        }
    }

    private void Prune(DateTimeOffset now)
    {
        foreach (var key in _clients.Where(kv => now - kv.Value.Last > TimeSpan.FromMinutes(1)).Select(kv => kv.Key).ToList())
            _clients.Remove(key);
    }

    private sealed class Bucket(double tokens)
    {
        public double Tokens = tokens;
        public DateTimeOffset Last = DateTimeOffset.MinValue;

        public void Refill(DateTimeOffset now, double perSecond, double burst)
        {
            if (Last != DateTimeOffset.MinValue)
                Tokens = Math.Min(burst, Tokens + Math.Max(0, (now - Last).TotalSeconds) * perSecond);
            Last = now;
        }
    }
}
