using System.Security.AccessControl;
using System.Security.Principal;

namespace BimmerDock.Shared;

/// <summary>
/// <c>C:\ProgramData\BimmerDock</c>: the folder the BimmerDock apps share on one PC (state files, backups).
/// </summary>
/// <remarks>
/// By default a folder created in ProgramData can only be changed by the user who created it. The apps run as different
/// users (the ESeries Switch as administrator, the others as the signed-in user), so whoever creates the folder lets every
/// signed-in user change what is in it.
/// </remarks>
public static class SharedFolder
{
    /// <summary>The folder (tests may point it elsewhere).</summary>
    public static string Path { get; internal set; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "BimmerDock");

    static bool checkedRights;

    internal static void ResetForTests() => checkedRights = false;

    /// <summary>
    /// Creates the folder if needed, and returns it. The first call also makes sure every signed-in user may change
    /// what is in it (only possible for its owner or an administrator; never throws for the access rights).
    /// </summary>
    public static string Ensure()
    {
        var folder = Directory.CreateDirectory(Path);
        if (!checkedRights)
        {
            checkedRights = true;
            GrantUsers(folder);
        }
        return Path;
    }

    static void GrantUsers(DirectoryInfo folder)
    {
        try
        {
            var users = new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null);
            const FileSystemRights rights = FileSystemRights.Modify | FileSystemRights.Synchronize;
            const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            var security = folder.GetAccessControl();
            bool granted = security.GetAccessRules(true, true, typeof(SecurityIdentifier))
                .OfType<FileSystemAccessRule>()
                .Any(r => r.IdentityReference == users && r.AccessControlType == AccessControlType.Allow
                    && (r.FileSystemRights & rights) == rights && (r.InheritanceFlags & inherit) == inherit);
            if (granted)
                return;
            security.AddAccessRule(new FileSystemAccessRule(users, rights, inherit, PropagationFlags.None, AccessControlType.Allow));
            folder.SetAccessControl(security);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException or PlatformNotSupportedException or IOException)
        {
            // Not the owner: the folder still works for whoever may write it
        }
    }

    /// <summary>A file inside the folder (the folder is created if needed).</summary>
    public static string File(string name) => System.IO.Path.Combine(Ensure(), name);
}
