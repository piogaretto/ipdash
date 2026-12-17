using IpDash.Core.Localization;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace IpDash.Core.Net;

public sealed record ProcessResult(int ExitCode, string Output)
{
    public bool Success => ExitCode == 0;
}

/// <summary>Runs console tools such as netsh without showing a window.</summary>
public static class ProcessRunner
{
    static ProcessRunner() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>
    /// Absolute path of a tool in System32. The app runs elevated, so it never resolves tools through PATH or the
    /// working directory, where a planted netsh.exe could otherwise run with administrator rights.
    /// </summary>
    public static string SystemTool(string exe)
    {
        if (exe.IndexOfAny(['\\', '/', ':']) >= 0) throw new ArgumentException(L.T("Solo un nombre de archivo."), nameof(exe));
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), exe);
    }

    public static async Task<ProcessResult> RunAsync(string fileName, IEnumerable<string> args, CancellationToken ct = default)
    {
        // Windows console tools write in the OEM code page (e.g. 850), not UTF-8.
        Encoding encoding;
        try { encoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage); }
        catch (ArgumentException) { encoding = Encoding.UTF8; }

        var psi = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System),
            StandardOutputEncoding = encoding,
            StandardErrorEncoding = encoding,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException(L.T("No se pudo ejecutar {0}.", fileName));
        process.StandardInput.Close();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        ct = timeout.Token;
        var stdout = process.StandardOutput.ReadToEndAsync(ct);
        var stderr = process.StandardError.ReadToEndAsync(ct);
        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw;
        }
        var output = ((await stdout) + (await stderr)).Trim();
        return new ProcessResult(process.ExitCode, output);
    }
}
