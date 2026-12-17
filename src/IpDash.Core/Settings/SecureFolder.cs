using IpDash.Core.Localization;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace IpDash.Core.Settings;

/// <summary>
/// The app runs as administrator and keeps its files under %ProgramData%, where standard users may create
/// folders. To stop a non-admin from planting files or links that the elevated app would then read or
/// overwrite, the data folder must be owned by Administrators/SYSTEM and writable only by them.
/// </summary>
[SupportedOSPlatform("windows")]
public static class SecureFolder
{
    private static readonly SecurityIdentifier Admins = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier System = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Users = new(WellKnownSidType.BuiltinUsersSid, null);

    /// <summary>Creates or repairs the folder. Returns a message when an untrusted folder had to be set aside.</summary>
    public static string? Ensure(string path)
    {
        string? note = null;
        var dir = new DirectoryInfo(path);
        if (dir.Exists && !IsTrusted(dir))
        {
            var aside = $"{path}.untrusted-{DateTime.Now:yyyyMMddHHmmss}";
            Directory.Move(path, aside);
            note = L.T("La carpeta de datos no pertenecía a un administrador y se apartó a {0}. Se creó una nueva.", aside);
            dir = new DirectoryInfo(path);
        }

        var security = BuildSecurity();
        if (!dir.Exists)
            dir.Create(security);
        dir.SetAccessControl(security);
        return note;
    }

    /// <summary>True when the folder exists, is not a link and is owned by Administrators or SYSTEM.</summary>
    public static bool IsTrusted(string path)
    {
        var dir = new DirectoryInfo(path);
        return dir.Exists && IsTrusted(dir);
    }

    private static bool IsTrusted(DirectoryInfo dir)
    {
        if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false; // junction or symlink
        var owner = dir.GetAccessControl().GetOwner(typeof(SecurityIdentifier));
        return owner is not null && (owner.Equals(Admins) || owner.Equals(System));
    }

    private static DirectorySecurity BuildSecurity()
    {
        var security = new DirectorySecurity();
        security.SetOwner(Admins);
        // Do not inherit the permissive ProgramData ACL.
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        security.AddAccessRule(new FileSystemAccessRule(System, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(Admins, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        security.AddAccessRule(new FileSystemAccessRule(Users, FileSystemRights.ReadAndExecute, inherit, PropagationFlags.None, AccessControlType.Allow));
        return security;
    }
}
