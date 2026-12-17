using IpDash.Core.Localization;
using System.Runtime.Versioning;

namespace IpDash.Core.Net;

[SupportedOSPlatform("windows")]
public static class WindowsFirewall
{
    public const string RuleName = "IpDash - Servidor DHCP (UDP 67)";

    /// <summary>Adds an inbound allow rule for UDP 67 if it does not exist. Returns true if it was created.</summary>
    public static async Task<bool> EnsureDhcpRuleAsync(string programPath, CancellationToken ct = default)
    {
        var show = await ProcessRunner.RunAsync(ProcessRunner.SystemTool("netsh.exe"), ["advfirewall", "firewall", "show", "rule", $"name={RuleName}"], ct);
        if (show.Success) return false;

        var add = await ProcessRunner.RunAsync(ProcessRunner.SystemTool("netsh.exe"),
        [
            "advfirewall", "firewall", "add", "rule", $"name={RuleName}", "dir=in", "action=allow",
            "protocol=UDP", "localport=67", $"program={programPath}", "profile=any",
        ], ct);
        if (!add.Success) throw new InvalidOperationException(L.T("No se pudo crear la regla del firewall:\n{0}", add.Output));
        return true;
    }
}
