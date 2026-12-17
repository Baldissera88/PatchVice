namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Security.AccessControl;
    using System.Security.Principal;

    // The folders of PatchVice under %ProgramData%. Cache and Downloads are for SYSTEM and Administrators only, so a user
    // cannot swap a file that an administrator's run will install. Logs can be read by users.
    public static class ProgramDataAcl
    {
        public static string RootFor(string programData)
        {
            if (string.IsNullOrEmpty(programData)) programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            return Path.Combine(programData, "PatchVice");
        }

        // The known folder (from HKLM), never the variable %ProgramData%: a user can set that variable in HKCU\Environment, and an
        // elevated process of that user would then use a folder the user controls.
        public static string Root { get { return RootFor(null); } }
        public static string Cache { get { return Path.Combine(Root, "Cache"); } }
        public static string Downloads { get { return Path.Combine(Root, "Downloads"); } }
        public static string Logs { get { return Path.Combine(Root, "Logs"); } }
        public static string HistoryFile { get { return Path.Combine(Root, "History.jsonl"); } }
        // The installs that wait for a restart (see PendingStore). Users can read it, only administrators write it.
        public static string PendingFile { get { return WinPath.Combine(Root, "Pending.json"); } }

        // A cache folder the current user can write: the ProgramData one for an administrator, else one in the user's profile.
        public static string UserCache
        {
            get { return Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PatchVice"), "Cache"); }
        }

        public static bool IsAdmin()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch (Exception) { return false; }
        }

        public const string TrustedInstallerSid = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";

        // An owner that a user cannot be: SYSTEM, Administrators, TrustedInstaller, or the administrator who runs PatchVice now.
        // A folder owned by anyone else was made by a user (anyone can make a folder in ProgramData), who could change its access
        // and put files in it.
        public static bool IsTrustedOwner(string ownerSid, string currentUserSid)
        {
            if (string.IsNullOrEmpty(ownerSid)) return false;
            if (ownerSid == "S-1-5-18" || ownerSid == "S-1-5-32-544" || ownerSid == TrustedInstallerSid) return true;
            return !string.IsNullOrEmpty(currentUserSid) && string.Equals(ownerSid, currentUserSid, StringComparison.OrdinalIgnoreCase);
        }

        // Creates the folders and, as an administrator on Windows, sets their access. Returns what went wrong in words.
        // A folder that is a link (junction) is removed first; when a user made the folders, Cache and Downloads are emptied,
        // as nothing in them can be trusted.
        public static List<string> Ensure()
        {
            List<string> warnings = new List<string>();
            string[] dirs = { Root, Cache, Downloads, Logs };
            bool windowsAdmin = Path.DirectorySeparatorChar == '\\' && IsAdmin();
            if (windowsAdmin)
                foreach (string d in dirs)
                {
                    try
                    {
                        if (Directory.Exists(d) && (File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0)
                        {
                            Directory.Delete(d, false);
                            warnings.Add(d + " was a link to another folder and was removed.");
                        }
                    }
                    catch (Exception ex) { warnings.Add("Could not check " + d + ": " + ex.Message); }
                }
            foreach (string d in dirs)
            {
                try { Directory.CreateDirectory(d); }
                catch (Exception ex) { warnings.Add("Could not create " + d + ": " + ex.Message); }
            }
            if (!windowsAdmin) return warnings;
            bool tainted = false;
            string me = null;
            try { using (WindowsIdentity id = WindowsIdentity.GetCurrent()) me = id.User == null ? null : id.User.Value; }
            catch (Exception) { }
            foreach (string d in dirs)
            {
                try
                {
                    IdentityReference o = Directory.GetAccessControl(d, AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier));
                    if (!IsTrustedOwner(o == null ? null : o.Value, me)) tainted = true;
                }
                catch (Exception) { tainted = true; }
            }
            Secure(Root, true, warnings);
            Secure(Cache, false, warnings);
            Secure(Downloads, false, warnings);
            Secure(Logs, true, warnings);
            if (tainted)
            {
                foreach (string d in new string[] { Cache, Downloads })
                {
                    try
                    {
                        Directory.Delete(d, true);
                        Directory.CreateDirectory(d);
                        Secure(d, false, warnings);
                    }
                    catch (Exception ex) { warnings.Add("Could not empty " + d + ": " + ex.Message); }
                }
                warnings.Add("The PatchVice folders in ProgramData were not made by an administrator. Their access was reset and the cache was emptied.");
            }
            return warnings;
        }

        static void Secure(string dir, bool usersRead, List<string> warnings)
        {
            try
            {
                if (!Directory.Exists(dir)) return;
                DirectorySecurity ds = new DirectorySecurity();
                // No inheritance from ProgramData, and what was inherited is dropped.
                ds.SetAccessRuleProtection(true, false);
                InheritanceFlags inh = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
                ds.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, inh, PropagationFlags.None, AccessControlType.Allow));
                ds.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, inh, PropagationFlags.None, AccessControlType.Allow));
                if (usersRead)
                    ds.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.ReadAndExecute, inh, PropagationFlags.None, AccessControlType.Allow));
                Directory.SetAccessControl(dir, ds);
            }
            catch (Exception ex)
            {
                warnings.Add("Could not restrict access to " + dir + ": " + ex.Message);
            }
            // The owner may always change the access, so it must be the Administrators group.
            try
            {
                DirectorySecurity o = new DirectorySecurity();
                o.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
                Directory.SetAccessControl(dir, o);
            }
            catch (Exception ex)
            {
                warnings.Add("Could not set the owner of " + dir + ": " + ex.Message);
            }
        }
    }
}
