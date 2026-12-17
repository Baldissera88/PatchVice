namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Security.AccessControl;
    using System.Security.Cryptography;
    using System.Security.Principal;

    // Where a copy of PatchVice.exe may run from. A process that is elevated (an administrator) or SYSTEM never starts a file from a
    // folder the user can write: anything at the user's level could swap the file between the check and the start, or put a DLL next
    // to it (Windows looks in the folder of the exe first, and .NET loads some DLLs by name, wtsapi32.dll and userenv.dll among them).
    // Such a copy lives in %ProgramData%\PatchVice\Smart\Run (SYSTEM and Administrators only), or the window runs in place.
    public static class ShadowSafety
    {
        public const string SystemSid = "S-1-5-18";
        public const string AdministratorsSid = "S-1-5-32-544";
        public const string CreatorOwnerSid = "S-1-3-0";

        // Rights that change a folder or the files in it: write, append (make files and folders), attributes, delete, the access and the
        // owner. Generic all and generic write as they can stand in an inherit-only entry.
        public const int ChangeMask = 0x0002 | 0x0004 | 0x0010 | 0x0100 | 0x10000 | 0x0040 | 0x40000 | 0x80000 | 0x10000000 | 0x40000000;

        // An owner that no user at the user's level can be. The administrator who runs now is not enough here: a process of the same
        // user that is not elevated is the same owner.
        public static bool IsAdminOwner(string sid)
        {
            return sid == SystemSid || sid == AdministratorsSid || sid == ProgramDataAcl.TrustedInstallerSid;
        }

        // True when an entry of the access list lets someone else than SYSTEM, Administrators or TrustedInstaller change the folder or
        // the files that are made in it. CREATOR OWNER stands for whoever makes a file, which can only be one of those here.
        public static bool LetsOthersChange(string sid, int rights, bool allow)
        {
            if (!allow || (rights & ChangeMask) == 0) return false;
            if (IsAdminOwner(sid) || sid == CreatorOwnerSid) return false;
            return true;
        }

        // The folder for the copy of the window. Elevated: the admin folder only, and null (run in place) when it could not be made safe.
        public static string AppCopyFolder(bool elevated, string userFolder, string adminFolder, bool adminFolderSafe)
        {
            if (!elevated) return string.IsNullOrEmpty(userFolder) ? null : userFolder;
            return adminFolderSafe && !string.IsNullOrEmpty(adminFolder) ? adminFolder : null;
        }

        // The notifier belongs in the user's session at the user's level (the task runs it for the Users group, least privilege). An
        // elevated one is not copied to the user's folder: it runs in place from Program Files.
        public static bool NotifierMayCopy(bool elevated) { return !elevated; }

        // A copy that runs elevated but is not in the admin folder: someone started a file of the user's folder as an administrator.
        public static bool IsMisplacedElevatedCopy(bool elevated, string running, string adminFolder)
        {
            if (!elevated || !ShadowRules.IsRunningCopy(running)) return false;
            return !InFolder(running, adminFolder);
        }

        public static bool InFolder(string file, string folder)
        {
            if (string.IsNullOrEmpty(file) || string.IsNullOrEmpty(folder)) return false;
            try { return string.Equals(WinPath.GetDirectoryName(WinPath.GetFullPath(file)), WinPath.GetFullPath(folder).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase); }
            catch (Exception) { return false; }
        }

        // ---------- this PC ----------

        public static bool IsWindows { get { return Path.DirectorySeparatorChar == '\\'; } }

        // An administrator with the rights turned on (UAC: run as administrator), or SYSTEM. Never on other systems.
        public static bool IsElevated()
        {
            if (!IsWindows) return false;
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    if (id.User != null && id.User.Value == SystemSid) return true;
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch (Exception) { return false; }
        }

        public static string AdminFolder { get { return SmartPaths.RunFolder; } }

        // Makes the Smart folders and sets their access (SmartPaths.Ensure), then checks the Run folder and the two above it: no link,
        // an owner of the administrators, nobody else may change them. True when a copy may be started from the Run folder.
        public static bool PrepareAdminFolder()
        {
            try
            {
                SmartPaths.Ensure();
                return IsAdminOnly(AdminFolder) && IsAdminOnly(SmartPaths.Root) && IsAdminOnly(ProgramDataAcl.Root);
            }
            catch (Exception) { return false; }
        }

        // On Windows: the folder is there, is no link, its owner is SYSTEM, Administrators or TrustedInstaller and no entry lets anyone
        // else change it. Elsewhere true (nothing runs elevated there).
        public static bool IsAdminOnly(string dir)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return false;
                if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) return false;
                if (!IsWindows) return true;
                DirectorySecurity ds = Directory.GetAccessControl(dir, AccessControlSections.Owner | AccessControlSections.Access);
                IdentityReference owner = ds.GetOwner(typeof(SecurityIdentifier));
                if (owner == null || !IsAdminOwner(owner.Value)) return false;
                foreach (FileSystemAccessRule r in ds.GetAccessRules(true, true, typeof(SecurityIdentifier)))
                    if (LetsOthersChange(r.IdentityReference.Value, (int)r.FileSystemRights, r.AccessControlType == AccessControlType.Allow)) return false;
                return true;
            }
            catch (Exception) { return false; }
        }

        // SHA256 of an open stream from its start, or null.
        public static string HashStream(Stream s)
        {
            try
            {
                s.Position = 0;
                using (SHA256 sha = SHA256.Create()) return ShadowRules.Hex(sha.ComputeHash(s));
            }
            catch (Exception) { return null; }
        }
    }

    // A file system that can hold a file open so that nobody can change, rename or delete it (FileShare.Read) while it is checked and
    // started. Windows can still start an exe that is held this way.
    public interface IShadowHold
    {
        Stream Hold(string file);
    }

    public static class ShadowStart
    {
        // Starts the copy only when it still has the hash of the installed file. With IShadowHold the copy is held from before the check
        // until the process has started, so it cannot be swapped in between; once it runs, Windows keeps the image from being written.
        public static bool Verified(IShadowFs fs, string copy, string installedExe, string arguments, Func<string, string, bool> start)
        {
            string want = fs.Hash(installedExe);
            if (want == null) return false;
            IShadowHold h = fs as IShadowHold;
            if (h == null) return fs.Hash(copy) == want && start(copy, arguments);
            using (Stream held = h.Hold(copy))
            {
                if (held == null || ShadowSafety.HashStream(held) != want) return false;
                return start(copy, arguments);
            }
        }
    }
}
