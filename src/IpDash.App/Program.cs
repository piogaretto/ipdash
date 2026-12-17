using System.IO;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Principal;
using IpDash.Core.Settings;

namespace IpDash.App;

/// <summary>
/// Entry point. The single-file IpDash.exe unpacks a few native WPF libraries on start. By default .NET puts them
/// under the user's %TEMP%, a folder that any program running as that user can write to, and IpDash runs as
/// administrator: malware without admin rights could plant a library there and have it loaded with admin rights.
/// So, before WPF loads anything, IpDash makes sure those libraries come from %ProgramData%\IpDash\runtime,
/// which only administrators can write, and otherwise restarts itself pointing .NET there.
/// </summary>
internal static class Program
{
    private const string ExtractDirVariable = "DOTNET_BUNDLE_EXTRACT_BASE_DIR";
    private const string RelaunchedVariable = "IPDASH_SAFE_RELAUNCH";

    [STAThread]
    private static int Main(string[] args)
    {
        if (OperatingSystem.IsWindows()) Mitigations.Apply();
        try
        {
            switch (CheckNativeLibraries(out var safeDir))
            {
                case Check.Relaunch:
                    Relaunch(args, safeDir);
                    return 0;
                case Check.Fail:
                    Fail("IpDash no pudo preparar una carpeta protegida para sus componentes (%ProgramData%\\IpDash\\runtime) y no va a iniciar.\n\n" +
                         "IpDash could not prepare a protected folder for its components and will not start.");
                    return 1;
            }
        }
        catch (Exception ex)
        {
            Fail("IpDash no pudo verificar de dónde carga sus componentes y no va a iniciar.\n" +
                 "IpDash could not verify where its components are loaded from and will not start.\n\n" + ex.Message);
            return 1;
        }
        return RunApp();
    }

    private enum Check { Run, Relaunch, Fail }

    private static Check CheckNativeLibraries(out string safeDir)
    {
        safeDir = "";
        if (!OperatingSystem.IsWindows()) return Check.Run;
#pragma warning disable IL3000 // Empty on purpose: that is how a single-file bundle is recognised.
        var bundled = string.IsNullOrEmpty(typeof(Program).Assembly.Location);
#pragma warning restore IL3000
        // Installed (MSIX) or development builds load their libraries from the program folder, not from %TEMP%.
        if (!bundled) return Check.Run;
        // Without admin rights there is nothing to escalate to (and the protected folder cannot be made).
        if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) return Check.Run;

        var dataDir = new SettingsStore().Folder;
        safeDir = Path.Combine(dataDir, "runtime");

        // Make %ProgramData%\IpDash and its runtime folder admin-only and owned by Administrators. A folder that
        // someone else created (or a link) is set aside, and then the libraries must be unpacked again.
        var changed = SecureFolder.Ensure(dataDir) is not null;
        changed |= SecureFolder.Ensure(safeDir) is not null;

        var current = Environment.GetEnvironmentVariable(ExtractDirVariable);
        var extractedHere = !string.IsNullOrEmpty(current) && SamePath(current, safeDir);
        if (extractedHere && !changed && SecureFolder.IsTrusted(dataDir)) return Check.Run;

        // Restart once with the protected folder; never loop.
        return Environment.GetEnvironmentVariable(RelaunchedVariable) == "1" ? Check.Fail : Check.Relaunch;
    }

    private static void Relaunch(string[] args, string safeDir)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Unknown executable path.");
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment[ExtractDirVariable] = safeDir;
        psi.Environment[RelaunchedVariable] = "1";
        // Already elevated: the new process inherits the admin token without another prompt.
        Process.Start(psi);
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
                      Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    // Plain Win32 message box: WPF must not be touched before the check above.
    private static void Fail(string message)
    {
        if (OperatingSystem.IsWindows()) _ = NativeMessageBox.Show(message);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunApp()
    {
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}

internal static class NativeMessageBox
{
    private const uint MB_OK = 0x0, MB_ICONERROR = 0x10;

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, ExactSpelling = true, EntryPoint = "MessageBoxW")]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static int Show(string text) => MessageBoxW(IntPtr.Zero, text, "IpDash", MB_OK | MB_ICONERROR);
}

/// <summary>Windows process mitigations that cost nothing for a normal run.</summary>
internal static class Mitigations
{
    private const int ProcessImageLoadPolicy = 10;
    private const uint NoRemoteImages = 0x1, NoLowMandatoryLabelImages = 0x2, PreferSystem32Images = 0x4;

    [System.Runtime.InteropServices.DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool SetProcessMitigationPolicy(int policy, ref uint buffer, nuint length);

    /// <summary>
    /// Never load DLLs from network shares or from files written by low-integrity processes (browser downloads in
    /// progress, sandboxed apps), and take Windows DLLs from System32 before any copy next to the exe.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static void Apply()
    {
        var flags = NoRemoteImages | NoLowMandatoryLabelImages | PreferSystem32Images;
        // Best effort: an older Windows that lacks a flag just keeps its defaults.
        _ = SetProcessMitigationPolicy(ProcessImageLoadPolicy, ref flags, sizeof(uint));
    }
}
