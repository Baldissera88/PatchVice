namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Threading;

    // 1.6 (W): what the Setup tab and the guided set-up of a central store share, and the steps and checks of the guide.
    // No WinForms. Nothing here keeps or shows a key.

    // What a person typed for a store that is to be set up.
    public sealed class CentralSetupInput
    {
        const string Date = "yyyy-MM-dd";

        public bool Azure = true;
        public string Account = "", ResourceGroup = "rg-patchvice", Region = "westeurope", KeysEnd = "", TenantId = "", SubscriptionId = "";
        public string Server = "", SharePath = "D:\\PatchViceCentral", ShareName = "PatchViceCentral";

        public static string DefaultKeysEnd(DateTime today)
        {
            return today.AddYears(1).ToString(Date, CultureInfo.InvariantCulture);
        }

        static string T(string s) { return (s ?? "").Trim(); }

        // Throws ArgumentException with a plain sentence. A value left empty becomes a parameter the script asks for.
        public CentralSetupOptions Options(DateTime today)
        {
            CentralSetupOptions o = new CentralSetupOptions();
            if (Azure)
            {
                o.StorageAccount = T(Account);
                if (T(ResourceGroup).Length > 0) o.ResourceGroup = T(ResourceGroup);
                if (T(Region).Length > 0) o.Location = T(Region);
                o.TenantId = T(TenantId);
                o.SubscriptionId = T(SubscriptionId);
                string end = T(KeysEnd);
                DateTime day;
                if (end.Length > 0)
                {
                    if (!DateTime.TryParseExact(end, Date, CultureInfo.InvariantCulture, DateTimeStyles.None, out day) || day <= today.Date)
                        throw new ArgumentException("The end date of the keys must be a day in the future, written as year-month-day, for example " + DefaultKeysEnd(today) + ".");
                    o.SasEndDate = day;
                }
            }
            else
            {
                o.SharePath = T(SharePath);
                if (T(ShareName).Length > 0) o.ShareName = T(ShareName);
            }
            return o;
        }

        public string Script(DateTime today)
        {
            return Azure ? CentralSetup.AzureScript(Options(today)) : CentralSetup.ShareScript(Options(today));
        }

        public string ScriptName
        {
            get { return Azure ? "Set-PatchViceCentralAzure.ps1" : "Set-PatchViceCentralShare.ps1"; }
        }

        // The policy values as far as they are known before the script has run. No key is among them.
        public string PolicyValues()
        {
            return CentralText.PolicyValues(Azure, T(Azure ? Account : Server), T(ShareName)).TrimEnd();
        }

        // The address the store will have, or empty when the name is not typed yet.
        public string SuggestedAddress()
        {
            if (Azure) return Regex.IsMatch(T(Account), @"^[a-z0-9]{3,24}\z") ? "https://" + T(Account) + NetSafety.BlobSuffix : "";
            return T(Server).Length == 0 || T(ShareName).Length == 0 ? "" : "\\\\" + T(Server) + "\\" + T(ShareName);
        }
    }

    public enum GuideStep
    {
        Where,
        Details,
        Script,
        Connect,
        PcValues,
        FirstPc
    }

    // Where the person is in the guide and what was typed. Only values of a known form are saved, so that a key that was
    // pasted into a box by mistake is never kept.
    public sealed class CentralGuideData
    {
        public const string Key = "CentralGuide";
        const string Guid = @"^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\z";
        const string Domain = @"^[A-Za-z0-9-]{1,63}(\.[A-Za-z0-9-]{1,63})+\z";

        public CentralSetupInput Setup = new CentralSetupInput();
        public GuideStep Step;
        public string Address = "", ClientId = "", Tenant = "", ScriptPath = "";

        static readonly string[] Names = { "account", "resourceGroup", "region", "keysEnd", "tenantId", "subscriptionId", "server", "sharePath", "shareName", "address", "clientId", "tenant", "scriptPath" };
        static readonly string[] Patterns =
        {
            @"^[a-z0-9]{3,24}\z", @"^[A-Za-z0-9._()-]{1,90}\z", @"^[a-z0-9]{1,40}\z", @"^\d{4}-\d{2}-\d{2}\z", Guid, Guid,
            @"^[A-Za-z0-9.-]{1,253}\z", @"^[A-Za-z]:\\[\p{L}\p{Nd} ._\\-]{1,200}\z", @"^[A-Za-z0-9 ._-]{1,79}\$?\z",
            null, Guid, Guid + "|" + Domain, @"^[^\r\n""<>|?*]{1,252}\.ps1\z"
        };

        string[] Values()
        {
            CentralSetupInput s = Setup;
            return new string[] { s.Account, s.ResourceGroup, s.Region, s.KeysEnd, s.TenantId, s.SubscriptionId, s.Server, s.SharePath, s.ShareName, Address, ClientId, Tenant, ScriptPath };
        }

        static string Keep(int i, string v)
        {
            v = (v ?? "").Trim();
            if (v.Length == 0) return "";
            // The address: a folder, or a storage account without anything after its name.
            if (Patterns[i] == null) return CentralGuide.Address(v) ?? "";
            return Regex.IsMatch(v, Patterns[i]) ? v : null;
        }

        public void Save(ISettingStore prefs)
        {
            JsonWriter w = new JsonWriter(true);
            w.Begin(null).Str("kind", Setup.Azure ? "azure" : "share").Num("step", (int)Step);
            string[] values = Values();
            for (int i = 0; i < Names.Length; i++)
            {
                string v = Keep(i, values[i]);
                if (v != null) w.Str(Names[i], v);
            }
            w.End();
            prefs.Set(Key, w.ToString());
        }

        public static CentralGuideData Load(ISettingStore prefs, DateTime today)
        {
            CentralGuideData g = new CentralGuideData();
            g.Setup.KeysEnd = CentralSetupInput.DefaultKeysEnd(today);
            string text = prefs.Get(Key);
            Dictionary<string, object> d = string.IsNullOrEmpty(text) || text.Length > 8000 ? null : Json.Parse(text) as Dictionary<string, object>;
            if (d == null) return g;
            g.Setup.Azure = (Json.Get(d, "kind") as string) != "share";
            long? step = Json.Long(Json.Get(d, "step"));
            if (step.HasValue && step.Value >= 0 && step.Value <= (int)GuideStep.FirstPc) g.Step = (GuideStep)step.Value;
            string[] values = g.Values();
            for (int i = 0; i < Names.Length; i++)
            {
                string v = Json.Get(d, Names[i]) as string;
                if (v != null && Keep(i, v) != null) values[i] = Keep(i, v);
            }
            CentralSetupInput s = g.Setup;
            s.Account = values[0]; s.ResourceGroup = values[1]; s.Region = values[2]; s.KeysEnd = values[3]; s.TenantId = values[4];
            s.SubscriptionId = values[5]; s.Server = values[6]; s.SharePath = values[7]; s.ShareName = values[8];
            g.Address = values[9]; g.ClientId = values[10]; g.Tenant = values[11]; g.ScriptPath = values[12];
            return g;
        }
    }

    public enum GuideResult
    {
        Ok,
        Failed,
        NotRun
    }

    // One line of the check of a new store. Next says what to do when it failed.
    public sealed class GuideCheck
    {
        public string Name, Text, Next = "";
        public GuideResult Result;

        public string Line
        {
            get
            {
                string s = (Result == GuideResult.Ok ? "OK" : Result == GuideResult.Failed ? "Failed" : "Not checked") + ": " + Name + ". " + Text;
                return Next.Length > 0 ? s.TrimEnd() + " " + Next : s.TrimEnd();
            }
        }
    }

    public static class CentralGuide
    {
        public const int Steps = 6;
        public const int MaxValuesFile = 32 * 1024;
        public const string ValuesFileName = "PatchVice-central-values.txt";
        const string ValuesHeading = "PatchVice central store";

        public const string WhereText = "Choose Azure storage when your PCs are managed in the cloud or often work away from the office. Choose a file share when the PCs can always reach a file server in your network.";

        public static string Title(GuideStep step)
        {
            switch (step)
            {
                case GuideStep.Where: return "Where the store is";
                case GuideStep.Details: return "Details";
                case GuideStep.Script: return "Save and run the script";
                case GuideStep.Connect: return "Connect and check";
                case GuideStep.PcValues: return "Policy values for the PCs";
                default: return "The first PC";
            }
        }

        // Why the next step cannot be taken yet, or null.
        public static string Problem(GuideStep step, CentralGuideData data, DateTime today)
        {
            if (step != GuideStep.Details) return null;
            try { data.Setup.Script(today); }
            catch (ArgumentException ex) { return ex.Message; }
            return null;
        }

        // A single quoted PowerShell literal; the typographic quotes end one too.
        static string Quote(string s)
        {
            StringBuilder b = new StringBuilder("'");
            foreach (char c in s)
            {
                b.Append(c);
                if (c == '\'' || (c >= '\u2018' && c <= '\u201B')) b.Append(c);
            }
            return b.Append('\'').ToString();
        }

        // The command that only shows what would change, and the one that does it.
        public static string[] Commands(string scriptPath, string scriptName)
        {
            string run = "& " + Quote(string.IsNullOrEmpty(scriptPath) ? ".\\" + scriptName : scriptPath);
            return new string[] { run + " -WhatIf", run };
        }

        // With a byte order mark, so that Windows PowerShell reads it as UTF-8.
        public static void WriteScript(string path, string script)
        {
            UTF8Encoding enc = new UTF8Encoding(true);
            byte[] head = enc.GetPreamble(), body = enc.GetBytes(script);
            byte[] all = new byte[head.Length + body.Length];
            Buffer.BlockCopy(head, 0, all, 0, head.Length);
            Buffer.BlockCopy(body, 0, all, head.Length, body.Length);
            SafeIo.WriteAtomic(path, all);
        }

        // The address as it may be kept and used, or null.
        public static string Address(string given)
        {
            string s = (given ?? "").Trim();
            CentralLocationKind kind = CentralLocation.KindOf(s);
            if (kind == CentralLocationKind.Folder) return s;
            return kind == CentralLocationKind.Azure ? AzureAccountRules.Normalize(s) : null;
        }

        // The file of values the Azure script wrote. It holds keys: the text goes to the clipboard and nowhere else.
        // Null and why when it is not that file.
        public static string ReadValuesFile(string path, out string error)
        {
            error = null;
            try
            {
                byte[] buffer = new byte[MaxValuesFile + 1];
                int length = 0, n;
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    while (length < buffer.Length && (n = fs.Read(buffer, length, buffer.Length - length)) > 0) length += n;
                if (length > MaxValuesFile) { error = "That file is too large to be the file of policy values."; return null; }
                string text = Encoding.UTF8.GetString(buffer, 0, length).TrimStart('\uFEFF');
                if (!text.StartsWith(ValuesHeading, StringComparison.Ordinal)) { error = "That is not the file of policy values. Pick " + ValuesFileName + " from the folder of the script."; return null; }
                return text;
            }
            catch (Exception ex) { error = "The file could not be read. " + ex.Message; return null; }
        }

        // The client ID or tenant in the file of values: the value of a line "name = value", or empty.
        public static string ValueIn(string text, string name)
        {
            foreach (string line in (text ?? "").Split('\n'))
            {
                if (!line.StartsWith(name + " = ", StringComparison.Ordinal)) continue;
                string v = line.Substring(name.Length + 3).Trim();
                if (Guids.IsGuid(v)) return Guids.Clean(v);
            }
            return "";
        }

        static GuideCheck Add(List<GuideCheck> l, string name, GuideResult result, string text, string next)
        {
            GuideCheck c = new GuideCheck();
            c.Name = name;
            c.Result = result;
            c.Text = text ?? "";
            c.Next = next ?? "";
            l.Add(c);
            return c;
        }

        // Looks at a new store, one line per question. Reads and lists only. open gives null when nobody is signed in to
        // an Azure store; graph and rights may be null. each is called for every line as soon as it is known.
        public static List<GuideCheck> Check(string address, Func<string, ICentralStore> open, Func<IAdminGraph> graph, IFolderRights rights, CancellationToken cancel)
        {
            List<GuideCheck> l = new List<GuideCheck>();
            string where = Address(address);
            if (where == null)
            {
                Add(l, "Address", GuideResult.Failed, "That address cannot be used.", CentralLocation.WhatIsAllowed);
                return l;
            }
            bool azure = CentralLocation.KindOf(where) == CentralLocationKind.Azure;
            Add(l, "Address", GuideResult.Ok, azure ? "An Azure storage account." : "A folder.", null);
            ICentralStore store;
            try { store = open(where); }
            catch (CentralException ex) { Add(l, "Store", GuideResult.Failed, ex.Message, "Check the address."); return l; }
            if (azure)
            {
                if (store == null)
                {
                    Add(l, "Sign-in", GuideResult.Failed, "You are not signed in to the storage account.", "Choose Sign in, then Check again.");
                    return l;
                }
                Add(l, "Sign-in", GuideResult.Ok, "Signed in.", null);
            }
            cancel.ThrowIfCancellationRequested();
            const string access = "Ask to be added to one of the three PatchVice groups, sign out and in again, and check again. A new membership can take some minutes.";
            const string setUp = "Run the setup script to the end, or check the address.";
            try
            {
                CentralFile f = store.Read(CentralPart.Config, CentralNames.Description);
                string error = null;
                if (f == null) Add(l, "Store", GuideResult.Failed, "The description of the store is not there.", setUp);
                else if (CentralDescription.Parse(f.Text, out error) == null) Add(l, "Store", GuideResult.Failed, error, "Run the setup script again.");
                else Add(l, "Store", GuideResult.Ok, "Found.", null);
            }
            catch (CentralDeniedException ex) { Add(l, "Store", GuideResult.Failed, ex.Message, access); }
            catch (CentralNotSetUpException ex) { Add(l, "Store", GuideResult.Failed, ex.Message, setUp); return l; }
            catch (CentralException ex) { Add(l, "Store", GuideResult.Failed, ex.Message, "Check the address and the network, then check again."); return l; }

            Part(l, "Reports of the PCs", cancel, access, setUp, delegate
            {
                int n = store.List(CentralPart.Status).Count;
                return "Readable, " + n.ToString(CultureInfo.InvariantCulture) + (n == 1 ? " report." : " reports.");
            });
            Part(l, "Approvals and holds", cancel, access, setUp, delegate
            {
                string error = null;
                CentralFile f = store.Read(CentralPart.Control, CentralNames.Holds);
                if (f != null && HoldFeed.Parse(f.Text, out error) == null) throw new CentralException(error);
                f = store.Read(CentralPart.Control, CentralNames.Approvals);
                if (f != null && ApprovalFeed.Parse(f.Text, out error) == null) throw new CentralException(error);
                return "Readable.";
            });
            Part(l, "Central settings", cancel, access, setUp, delegate
            {
                string error = null;
                CentralFile f = store.Read(CentralPart.Config, CentralNames.Settings);
                if (f != null && CentralSettings.Parse(f.Text, out error) == null) throw new CentralException(error);
                return "Readable.";
            });

            cancel.ThrowIfCancellationRequested();
            try
            {
                CentralRoleResult r = CentralRoles.Detect(store, azure && graph != null ? graph() : null, rights, cancel);
                if (store is MemoryCentralStore) { r.Role = CentralRole.Admin; r.Assumed = false; r.HowFound = "Demo: nothing is sent or saved."; }
                if (r.Role == CentralRole.None) Add(l, "Your role", GuideResult.Failed, r.HowFound, access);
                else Add(l, "Your role", r.Assumed ? GuideResult.NotRun : GuideResult.Ok, (r.Assumed ? "Could not be checked. " : CentralRoleResult.Name(r.Role) + ". ") + r.HowFound, null);
            }
            catch (CentralException ex) { Add(l, "Your role", GuideResult.Failed, ex.Message, access); }
            catch (GraphException ex) { Add(l, "Your role", GuideResult.Failed, ex.Message, "Sign in again and check again."); }
            return l;
        }

        static void Part(List<GuideCheck> l, string name, CancellationToken cancel, string access, string setUp, Func<string> read)
        {
            cancel.ThrowIfCancellationRequested();
            try { Add(l, name, GuideResult.Ok, read(), null); }
            catch (CentralDeniedException ex) { Add(l, name, GuideResult.Failed, ex.Message, access); }
            catch (CentralNotSetUpException ex) { Add(l, name, GuideResult.Failed, ex.Message, setUp); }
            catch (CentralException ex) { Add(l, name, GuideResult.Failed, ex.Message, "Check the network and check again; a file that is not valid is replaced when you save that tab on the Central page."); }
        }

        // What "Look for reports" says.
        public static string Reports(ICentralStore store)
        {
            if (store == null) return "Not signed in. Go back to the step Connect and check, and sign in.";
            try
            {
                List<CentralEntry> l = store.List(CentralPart.Status);
                if (l.Count == 0) return "No report yet. A PC sends one after its next Smart updates run. Look again later.";
                CentralEntry newest = l[0];
                foreach (CentralEntry e in l) if (e.ModifiedUtc > newest.ModifiedUtc) newest = e;
                // 1.6 review: a file is not yet a report.
                string pc = newest.Name.Substring(0, newest.Name.Length - ".json".Length), error = null;
                CentralFile f = store.Read(CentralPart.Status, newest.Name);
                if (f == null || FleetReport.Parse(f.Text, out error) == null)
                    return "The newest file in the store, " + pc + ", is not a report that PatchVice can read. " + (error ?? "") + " Look again after the next Smart updates run of that PC.";
                return (l.Count == 1 ? "1 report has" : l.Count.ToString(CultureInfo.InvariantCulture) + " reports have") + " arrived. The newest is from " +
                    pc + ". The set-up works.";
            }
            catch (CentralException ex) { return ex.Message; }
        }
    }
}
