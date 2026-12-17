namespace IpDash.Core.Dhcp;

public enum LeaseState
{
    /// <summary>Offered to a client that has not confirmed it yet.</summary>
    Offered,
    /// <summary>Acknowledged and in use.</summary>
    Bound,
    /// <summary>Released by the client; the address keeps an affinity to that MAC.</summary>
    Released,
    /// <summary>A client reported the address as already in use (DHCPDECLINE).</summary>
    Declined,
}

public sealed class Lease
{
    public string Ip { get; set; } = "";
    public string Mac { get; set; } = "";
    public string HostName { get; set; } = "";
    public LeaseState State { get; set; }
    public DateTimeOffset Start { get; set; }
    public DateTimeOffset Expires { get; set; }
    public bool IsReservation { get; set; }

    public bool IsActive(DateTimeOffset now) => State is LeaseState.Bound or LeaseState.Offered or LeaseState.Declined && Expires > now;

    public Lease Clone() => (Lease)MemberwiseClone();
}
