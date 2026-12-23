namespace PatchVice
{
    using System;
    using System.IO;
    using System.Security.AccessControl;
    using System.Security.Principal;

    // 1.5 review: what the three feed copies (holds, approvals, central settings) share.
    public static class FeedCache
    {
        // The address a copy belongs to: without query and fragment, so a new SAS for the same file keeps the copy.
        // A path is taken as it is.
        public static string KeyOf(string source)
        {
            string s = (source ?? "").Trim();
            if (s.IndexOf("://", StringComparison.Ordinal) < 0) return s;
            int cut = s.IndexOfAny(new char[] { '?', '#' });
            return cut < 0 ? s : s.Substring(0, cut);
        }

        // A copy counts only when SYSTEM or the Administrators group owns it (or the administrator who runs PatchVice now):
        // a file a user made before PatchVice was installed, and that could not be removed, is never read.
        public static bool TrustedOnThisPc(string file)
        {
            if (Path.DirectorySeparatorChar != '\\') return true;
            string me = null;
            try
            {
                if (ProgramDataAcl.IsAdmin())
                    using (WindowsIdentity id = WindowsIdentity.GetCurrent()) me = id.User == null ? null : id.User.Value;
            }
            catch (Exception) { me = null; }
            return ProgramDataAcl.IsTrustedOwner(SmartPaths.OwnerOf(file), me);
        }

        // After a copy is written: the Administrators group owns it, whoever wrote it. Best effort.
        public static void OwnByAdministrators(string file)
        {
            if (Path.DirectorySeparatorChar != '\\') return;
            try
            {
                FileSecurity o = new FileSecurity();
                o.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
                File.SetAccessControl(file, o);
            }
            catch (Exception) { }
        }
    }
}
