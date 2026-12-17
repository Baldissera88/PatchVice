namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Security.AccessControl;
    using System.Security.Principal;
    using System.Text.RegularExpressions;

    // The folder of Smart updates under %ProgramData%\PatchVice\Smart. SYSTEM and Administrators only, except:
    // status.json (users may read it) and the Users folder (a user may make a file there and then change only that file).
    public static class SmartPaths
    {
        public static string RootFor(string programData)
        {
            return Path.Combine(ProgramDataAcl.RootFor(programData), "Smart");
        }

        // The known folder, not %ProgramData% (see ProgramDataAcl.Root).
        public static string Root { get { return RootFor(null); } }
        public static string StateFile { get { return Path.Combine(Root, "state.json"); } }
        public static string StatusFile { get { return Path.Combine(Root, "status.json"); } }
        public static string TonightFile { get { return Path.Combine(Root, "tonight.json"); } }
        public static string UsersFolder { get { return Path.Combine(Root, "Users"); } }
        // The shadow copy of PatchVice.exe that the agent runs from (SYSTEM and Administrators only, nobody else can read or change it).
        public static string RunFolder { get { return RunFolderFor(Root); } }

        public static string RunFolderFor(string smartRoot)
        {
            return Path.Combine(smartRoot, "Run");
        }

        // A SID looks like S-1-5-21-1-2-3-1001. Anything else is refused, so a name cannot reach out of the folder.
        public static bool IsSid(string sid)
        {
            return sid != null && sid.Length <= 184 && Regex.IsMatch(sid, "^S-1-[0-9]+(-[0-9]+)+$");
        }

        // The choice file of one user, or null for a text that is not a SID.
        public static string ChoiceFile(string sid)
        {
            return ChoiceFileIn(UsersFolder, sid);
        }

        public static string ChoiceFileIn(string usersFolder, string sid)
        {
            if (!IsSid(sid)) return null;
            return Path.Combine(usersFolder, sid + ".json");
        }

        // Makes the folders and, as an administrator on Windows, sets their access. Returns what went wrong in words.
        public static List<string> Ensure()
        {
            List<string> warnings = ProgramDataAcl.Ensure();
            bool windowsAdmin = Path.DirectorySeparatorChar == '\\' && ProgramDataAcl.IsAdmin();
            try
            {
                if (windowsAdmin && Directory.Exists(Root) && (File.GetAttributes(Root) & FileAttributes.ReparsePoint) != 0)
                {
                    Directory.Delete(Root, false);
                    warnings.Add(Root + " was a link to another folder and was removed.");
                }
                Directory.CreateDirectory(Root);
                // A user who made the Smart folder before PatchVice could have put a link here: setting the access of the Users
                // folder would then change the access of the folder it points to.
                if (windowsAdmin && Directory.Exists(UsersFolder) && (File.GetAttributes(UsersFolder) & FileAttributes.ReparsePoint) != 0)
                {
                    Directory.Delete(UsersFolder, false);
                    warnings.Add(UsersFolder + " was a link to another folder and was removed.");
                }
                Directory.CreateDirectory(UsersFolder);
                if (windowsAdmin && Directory.Exists(RunFolder) && (File.GetAttributes(RunFolder) & FileAttributes.ReparsePoint) != 0)
                {
                    Directory.Delete(RunFolder, false);
                    warnings.Add(RunFolder + " was a link to another folder and was removed.");
                }
                // A Run folder that someone else than an administrator made holds files that cannot be trusted: SYSTEM would start them.
                if (windowsAdmin && Directory.Exists(RunFolder))
                {
                    string runOwner = OwnerOf(RunFolder);
                    string who = null;
                    try { using (WindowsIdentity id = WindowsIdentity.GetCurrent()) who = id.User == null ? null : id.User.Value; }
                    catch (Exception) { }
                    if (!ProgramDataAcl.IsTrustedOwner(runOwner, who))
                    {
                        Directory.Delete(RunFolder, true);
                        warnings.Add(RunFolder + " was not made by an administrator and was removed.");
                    }
                }
                Directory.CreateDirectory(RunFolder);
            }
            catch (Exception ex) { warnings.Add("Could not create " + Root + ": " + ex.Message); return warnings; }
            if (!windowsAdmin) return warnings;
            string me = null;
            try { using (WindowsIdentity id = WindowsIdentity.GetCurrent()) me = id.User == null ? null : id.User.Value; }
            catch (Exception) { }
            // A Smart folder that a user made (anyone can make folders in ProgramData before PatchVice does) may hold files the user
            // can still change after the folder is secured.
            string rootOwner = OwnerOf(Root);
            bool tainted = rootOwner != null && !ProgramDataAcl.IsTrustedOwner(rootOwner, me);
            SecureRoot(Root, warnings);
            SecureUsers(UsersFolder, warnings);
            SecureRun(RunFolder, warnings);
            if (tainted) RemoveUntrustedFiles(Root, me, warnings);
            return warnings;
        }

        // The owner of a file or folder as a SID, or null.
        public static string OwnerOf(string path)
        {
            if (Path.DirectorySeparatorChar != '\\') return null;
            try
            {
                IdentityReference o = Directory.Exists(path)
                    ? Directory.GetAccessControl(path, AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier))
                    : File.GetAccessControl(path, AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier));
                return o == null ? null : o.Value;
            }
            catch (Exception) { return null; }
        }

        // A choice file counts only when the user it is named after made it (or SYSTEM or the Administrators group did). A user may
        // make files in the Users folder, so without this user A could write the file of user B before B does.
        public static bool ChoiceOwnerOk(string ownerSid, string sid)
        {
            if (string.IsNullOrEmpty(ownerSid) || string.IsNullOrEmpty(sid)) return false;
            return string.Equals(ownerSid, sid, StringComparison.OrdinalIgnoreCase) || ownerSid == "S-1-5-18" || ownerSid == "S-1-5-32-544";
        }

        // Files (state, status, tonight) in a folder that a user made, and that someone else than an administrator owns: they keep
        // their own access after the folder is secured, so they are removed.
        static void RemoveUntrustedFiles(string dir, string me, List<string> warnings)
        {
            try
            {
                foreach (string f in Directory.GetFiles(dir))
                {
                    string owner = OwnerOf(f);
                    if (ProgramDataAcl.IsTrustedOwner(owner, me)) continue;
                    try
                    {
                        File.SetAttributes(f, FileAttributes.Normal);
                        File.Delete(f);
                        warnings.Add(f + " was not made by an administrator and was removed.");
                    }
                    catch (Exception ex) { warnings.Add("Could not remove " + f + ": " + ex.Message); }
                }
            }
            catch (Exception ex) { warnings.Add("Could not check the files in " + dir + ": " + ex.Message); }
        }

        static SecurityIdentifier Sid(WellKnownSidType t) { return new SecurityIdentifier(t, null); }

        static void SecureRoot(string dir, List<string> warnings)
        {
            try
            {
                DirectorySecurity ds = new DirectorySecurity();
                ds.SetAccessRuleProtection(true, false);
                InheritanceFlags inh = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
                ds.AddAccessRule(new FileSystemAccessRule(Sid(WellKnownSidType.LocalSystemSid), FileSystemRights.FullControl, inh, PropagationFlags.None, AccessControlType.Allow));
                ds.AddAccessRule(new FileSystemAccessRule(Sid(WellKnownSidType.BuiltinAdministratorsSid), FileSystemRights.FullControl, inh, PropagationFlags.None, AccessControlType.Allow));
                // Users may open the folder and list it, nothing more, and this does not flow to the files in it.
                ds.AddAccessRule(new FileSystemAccessRule(Sid(WellKnownSidType.BuiltinUsersSid), FileSystemRights.ReadAndExecute, InheritanceFlags.None, PropagationFlags.None, AccessControlType.Allow));
                Directory.SetAccessControl(dir, ds);
                DirectorySecurity o = new DirectorySecurity();
                o.SetOwner(Sid(WellKnownSidType.BuiltinAdministratorsSid));
                Directory.SetAccessControl(dir, o);
            }
            catch (Exception ex) { warnings.Add("Could not restrict access to " + dir + ": " + ex.Message); }
        }

        // SYSTEM and Administrators only: not even read access for users, so the copy that SYSTEM starts cannot be read or swapped.
        static void SecureRun(string dir, List<string> warnings)
        {
            try
            {
                DirectorySecurity ds = new DirectorySecurity();
                ds.SetAccessRuleProtection(true, false);
                InheritanceFlags inh = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
                ds.AddAccessRule(new FileSystemAccessRule(Sid(WellKnownSidType.LocalSystemSid), FileSystemRights.FullControl, inh, PropagationFlags.None, AccessControlType.Allow));
                ds.AddAccessRule(new FileSystemAccessRule(Sid(WellKnownSidType.BuiltinAdministratorsSid), FileSystemRights.FullControl, inh, PropagationFlags.None, AccessControlType.Allow));
                Directory.SetAccessControl(dir, ds);
                DirectorySecurity o = new DirectorySecurity();
                o.SetOwner(Sid(WellKnownSidType.BuiltinAdministratorsSid));
                Directory.SetAccessControl(dir, o);
            }
            catch (Exception ex) { warnings.Add("Could not restrict access to " + dir + ": " + ex.Message); }
        }

        static void SecureUsers(string dir, List<string> warnings)
        {
            try
            {
                DirectorySecurity ds = new DirectorySecurity();
                ds.SetAccessRuleProtection(true, false);
                InheritanceFlags inh = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
                ds.AddAccessRule(new FileSystemAccessRule(Sid(WellKnownSidType.LocalSystemSid), FileSystemRights.FullControl, inh, PropagationFlags.None, AccessControlType.Allow));
                ds.AddAccessRule(new FileSystemAccessRule(Sid(WellKnownSidType.BuiltinAdministratorsSid), FileSystemRights.FullControl, inh, PropagationFlags.None, AccessControlType.Allow));
                // Users: open the folder and make files in it. No delete, no change of the files of others.
                ds.AddAccessRule(new FileSystemAccessRule(Sid(WellKnownSidType.BuiltinUsersSid),
                    FileSystemRights.Traverse | FileSystemRights.ReadAttributes | FileSystemRights.CreateFiles, InheritanceFlags.None, PropagationFlags.None, AccessControlType.Allow));
                // The creator of a file may change that file only.
                ds.AddAccessRule(new FileSystemAccessRule(Sid(WellKnownSidType.CreatorOwnerSid), FileSystemRights.Modify,
                    InheritanceFlags.ObjectInherit, PropagationFlags.InheritOnly, AccessControlType.Allow));
                Directory.SetAccessControl(dir, ds);
                DirectorySecurity o = new DirectorySecurity();
                o.SetOwner(Sid(WellKnownSidType.BuiltinAdministratorsSid));
                Directory.SetAccessControl(dir, o);
            }
            catch (Exception ex) { warnings.Add("Could not restrict access to " + dir + ": " + ex.Message); }
        }

        // status.json is read by every user (the notifier and the page). Call after it was written.
        public static string MakeStatusReadable(string file)
        {
            if (Path.DirectorySeparatorChar != '\\' || !File.Exists(file)) return null;
            try
            {
                FileSecurity fs = File.GetAccessControl(file);
                fs.AddAccessRule(new FileSystemAccessRule(Sid(WellKnownSidType.BuiltinUsersSid), FileSystemRights.Read, AccessControlType.Allow));
                File.SetAccessControl(file, fs);
                return null;
            }
            catch (Exception ex) { return "Could not let users read " + file + ": " + ex.Message; }
        }
    }
}
