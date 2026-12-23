namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Security.AccessControl;
    using System.Security.Principal;
    using System.Threading;

    // The role of the signed-in person. It only decides what a page offers: the store still decides every write.
    public enum CentralRole
    {
        None,
        Reader,
        Operator,
        Admin
    }

    public sealed class CentralRoleResult
    {
        public CentralRole Role;
        // How the role was found, one plain sentence.
        public string HowFound = "";
        // True when only reading is known to work: the page lets writes be tried and the store decides.
        public bool Assumed;
        // The description of the store when it was read, else null.
        public CentralDescription Description;

        public static string Name(CentralRole role)
        {
            return role == CentralRole.Admin ? "Admin" : role == CentralRole.Operator ? "Operator" : role == CentralRole.Reader ? "Reader" : "No access";
        }
    }

    // What the signed-in Windows user may do in a folder, without trying it.
    public sealed class FolderAccess
    {
        public bool Read;
        public bool Write;
    }

    public interface IFolderRights
    {
        // Never creates or changes anything. A folder whose rights cannot be read gives neither right.
        FolderAccess Of(string folder);
    }

    // One access rule of a folder.
    public sealed class FolderRule
    {
        public string Sid;
        public bool Allow;
        public int Rights;
        public bool Inherited;
        // The rule is only handed down to what is in the folder and does not count for the folder itself.
        public bool InheritOnly;
    }

    // The access check of Windows over the rules of a folder, for a set of SIDs (the user and its groups).
    public static class FolderRules
    {
        const int ReadData = 0x1;       // list the folder, read a file
        const int WriteData = 0x2;      // create a file in the folder
        const int GenericAll = 0x10000000;
        const int GenericWrite = 0x40000000;
        const int GenericRead = unchecked((int)0x80000000);

        public static FolderAccess Evaluate(IEnumerable<FolderRule> rules, ICollection<string> sids)
        {
            // Windows takes the first rule that decides a right: own deny, own allow, inherited deny, inherited allow.
            List<FolderRule>[] order = { new List<FolderRule>(), new List<FolderRule>(), new List<FolderRule>(), new List<FolderRule>() };
            foreach (FolderRule r in rules)
            {
                if (r == null || r.InheritOnly || r.Sid == null || !sids.Contains(r.Sid)) continue;
                order[(r.Inherited ? 2 : 0) + (r.Allow ? 1 : 0)].Add(r);
            }
            int allowed = 0, denied = 0;
            foreach (List<FolderRule> group in order)
                foreach (FolderRule r in group)
                {
                    int bits = r.Rights;
                    if ((bits & GenericAll) != 0) bits |= ReadData | WriteData;
                    if ((bits & GenericRead) != 0) bits |= ReadData;
                    if ((bits & GenericWrite) != 0) bits |= WriteData;
                    if (r.Allow) allowed |= bits & ~denied;
                    else denied |= bits & ~allowed;
                }
            FolderAccess a = new FolderAccess();
            a.Read = (allowed & ReadData) != 0;
            a.Write = (allowed & WriteData) != 0;
            return a;
        }
    }

    // NTFS rights of the current Windows identity. Rights of the share itself cannot be seen from a client.
    public sealed class WindowsFolderRights : IFolderRights
    {
        public FolderAccess Of(string folder)
        {
            try
            {
                List<string> sids = new List<string>();
                using (WindowsIdentity me = WindowsIdentity.GetCurrent())
                {
                    if (me.User != null) sids.Add(me.User.Value);
                    if (me.Groups != null)
                        foreach (IdentityReference g in me.Groups) sids.Add(g.Value);
                }
                DirectorySecurity acl = Directory.GetAccessControl(folder, AccessControlSections.Access);
                List<FolderRule> rules = new List<FolderRule>();
                foreach (FileSystemAccessRule r in acl.GetAccessRules(true, true, typeof(SecurityIdentifier)))
                {
                    FolderRule f = new FolderRule();
                    f.Sid = r.IdentityReference.Value;
                    f.Allow = r.AccessControlType == AccessControlType.Allow;
                    f.Rights = (int)r.FileSystemRights;
                    f.Inherited = r.IsInherited;
                    f.InheritOnly = (r.PropagationFlags & PropagationFlags.InheritOnly) != 0;
                    rules.Add(f);
                }
                return FolderRules.Evaluate(rules, sids);
            }
            catch (Exception) { return new FolderAccess(); }
        }
    }

    public static class CentralRoles
    {
        public const string MemberCheckPath = "v1.0/me/checkMemberGroups";

        // Reads and asks only; nothing is written. graph is the Intune sign-in when there is one, else null (Azure only).
        // rights is null for the real folder rights (folder only). The description is read with the same store.
        public static CentralRoleResult Detect(ICentralStore store, IAdminGraph graph, IFolderRights rights, CancellationToken cancel)
        {
            if (store == null) throw new ArgumentNullException("store");
            CentralRoleResult result = new CentralRoleResult();
            string readError = null;
            bool denied = false;
            try
            {
                CentralFile f = store.Read(CentralPart.Config, CentralNames.Description);
                if (f == null) readError = "The store has no description file (" + CentralNames.Description + "). Run the setup script.";
                else result.Description = CentralDescription.Parse(f.Text, out readError);
            }
            catch (CentralDeniedException ex) { readError = ex.Message; denied = true; }
            catch (CentralException ex)
            {
                result.HowFound = ex.Message;
                return result;
            }

            FolderCentralStore folder = store as FolderCentralStore;
            if (folder != null) FromFolder(result, folder, rights ?? new WindowsFolderRights());
            else if (denied) result.HowFound = readError;
            else FromGroups(result, graph, readError, cancel);
            return result;
        }

        static void FromFolder(CentralRoleResult result, FolderCentralStore store, IFolderRights rights)
        {
            FolderAccess control = rights.Of(store.FolderOf(CentralPart.Control));
            FolderAccess config = rights.Of(store.FolderOf(CentralPart.Config));
            if (config.Write) result.Role = CentralRole.Admin;
            else if (control.Write) result.Role = CentralRole.Operator;
            else if (control.Read && config.Read) result.Role = CentralRole.Reader;
            result.HowFound = result.Role == CentralRole.None
                ? "Your Windows account has no rights on the folders control and config, or they cannot be read."
                : "From your rights on the folders control and config.";
        }

        // The store is an Azure account and reading it was not refused.
        static void FromGroups(CentralRoleResult result, IAdminGraph graph, string fileProblem, CancellationToken cancel)
        {
            result.Role = CentralRole.Reader;
            result.Assumed = true;
            CentralDescription d = result.Description;
            if (d == null)
            {
                result.HowFound = "Reading works. " + fileProblem;
                return;
            }
            string[] ids = { d.Admins.Id, d.Operators.Id, d.Readers.Id };
            if (graph == null)
            {
                result.HowFound = "Reading works. Sign in to Intune as well to see your role; changes are tried and the store decides.";
                return;
            }
            if (!Guids.IsGuid(ids[0]) || !Guids.IsGuid(ids[1]) || !Guids.IsGuid(ids[2]))
            {
                result.HowFound = "Reading works. The description of the store does not name the three groups.";
                return;
            }
            List<object> mine;
            try
            {
                string body = AdminJson.Write(new AdminJsonObject().Add("groupIds", new List<string>(ids)));
                Dictionary<string, object> answer = AdminJson.Obj(AdminJson.Parse(graph.Post(MemberCheckPath, body, cancel)));
                mine = answer == null ? null : AdminJson.Arr(AdminJson.Get(answer, "value"));
                if (mine == null) throw new FormatException();
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception)
            {
                result.HowFound = "Reading works. Your groups could not be looked up (turning on Look up groups in Settings and signing in again may help); changes are tried and the store decides.";
                return;
            }
            Predicate<string> member = delegate (string id)
            {
                return mine.Exists(delegate (object o) { return string.Equals(o as string, id, StringComparison.OrdinalIgnoreCase); });
            };
            CentralGroupRef g = member(ids[0]) ? d.Admins : member(ids[1]) ? d.Operators : member(ids[2]) ? d.Readers : null;
            if (g == null)
            {
                result.HowFound = "Reading works, but you are in none of the three groups. Your right may come from another role; the store decides.";
                return;
            }
            result.Role = g == d.Admins ? CentralRole.Admin : g == d.Operators ? CentralRole.Operator : CentralRole.Reader;
            result.Assumed = false;
            result.HowFound = "You are a member of " + (g.Name.Length > 0 ? g.Name : "the group of this role") + ".";
        }
    }
}
