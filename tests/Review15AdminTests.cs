namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Reflection;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Threading;
    using System.Windows.Forms;

    // 1.5 review: one test for every finding of the review of the administrator side. Each fails without its fix.
    public static class Review15AdminTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);

        static FleetReport Pc(string name, string ring, string mode)
        {
            FleetReport r = new FleetReport();
            r.Device = name;
            r.Ring = ring;
            r.Mode = mode;
            r.Written = DemoFleet.Now.ToUniversalTime();
            return r;
        }

        static MemoryCentralStore StoreWith(params FleetReport[] reports)
        {
            MemoryCentralStore s = new MemoryCentralStore();
            foreach (FleetReport r in reports) s.Put(CentralPart.Status, r.Device + ".json", r.ToJson());
            return s;
        }

        static bool NoDisplay()
        {
            if (Type.GetType("Mono.Runtime") != null && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
            {
                T.Skip("Review15AdminTests: no display, the page is not made");
                return true;
            }
            if (Fonts.Ui == null) Fonts.Init();
            return false;
        }

        // The Central page on a store of the test, as an admin. The demo switch keeps settings and policies of this PC out.
        static void OnPage(MemoryCentralStore store, Action<CentralPage> test)
        {
            if (NoDisplay()) return;
            bool? was = DemoMode.Force;
            DemoMode.Force = true;
            try
            {
                using (CentralPage p = new CentralPage())
                {
                    p.Activate(null, null);
                    p.OpenStore(store, "Test");
                    p.ReadNow();
                    test(p);
                }
            }
            finally { DemoMode.Force = was; }
        }

        static CentralSettings SettingsIn(MemoryCentralStore store)
        {
            string error;
            CentralFile f = store.Read(CentralPart.Config, CentralNames.Settings);
            return f == null ? null : CentralSettings.Parse(f.Text, out error);
        }

        // C1: the other person turns a group on while PCs are moved into it here. "Save my changes on top" has to ask for the
        // typed number again, for what the two changes make together.
        public static void TestSettingsConflictAsksAgainBeforeSavingOnTop()
        {
            MemoryCentralStore store = StoreWith(Pc("PC-1", "Broad", "Off"), Pc("PC-2", "Broad", "Off"));
            SettingsDraft first = new SettingsDraft();
            first.Load(store, false);
            CentralSettingsEdit.AddGroup(first.Work, "Office");
            first.Save(store, "sam@contoso.example", Now);
            OnPage(store, delegate (CentralPage p)
            {
                p.Tab = CentralPage.TabSettings;
                p.Scope = "Office";
                p.AddPc("PC-1");
                T.Equal("", p.SettingsWarning, "moving a PC into a group that is off warns of nothing");

                SettingsDraft theirs = new SettingsDraft();
                theirs.Load(store, false);
                CentralSettingsEdit.Set(theirs.Work, "Office", "SmartMode", "On");
                theirs.Save(store, "sam@contoso.example", Now);

                List<string> asked = new List<string>();
                p.Ask = delegate (string title, string text, string[] buttons) { asked.Add(title); return 0; };
                int typedAsked = 0;
                p.TypedAnswer = delegate (string text) { typedAsked++; return null; };
                p.SaveSettings();
                T.Check(asked.Contains("Someone else saved first"), "the conflict is shown");
                T.Equal(1, typedAsked, "saving on top asks for the typed number");
                CentralSettings inStore = SettingsIn(store);
                T.Check(inStore != null && !inStore.Devices.ContainsKey("PC-1"), "and without it PC-1 is not turned on");

                p.TypedAnswer = delegate (string text) { return "1"; };
                p.SaveSettings();
                inStore = SettingsIn(store);
                T.Check(inStore != null && inStore.Devices.ContainsKey("PC-1") && !p.SettingsOfStore.Changed, "with the number it is saved");
            });
        }

        static FleetHoldDecision Decision(string key)
        {
            FleetHoldDecision d = new FleetHoldDecision();
            d.Key = key;
            return d;
        }

        // C1: a hold that another person saved is not taken away by "Save my changes on top" without the question.
        public static void TestHoldConflictAsksBeforeTakingAHoldAway()
        {
            MemoryCentralStore store = StoreWith(Pc("PC-1", "Pilot", "On"));
            OnPage(store, delegate (CentralPage p)
            {
                p.Holds.Set(Decision("dell:x"), FleetHoldOverride.Release, Now);

                HoldDraft theirs = new HoldDraft();
                theirs.Load(store);
                theirs.Set(Decision("dell:x"), FleetHoldOverride.Hold, Now);
                FleetHoldOptions o = new FleetHoldOptions();
                o.Now = DemoFleet.Now;
                theirs.Save(store, theirs.Decide(new List<FleetHoldDevice>(), o, null), null, DemoFleet.Now.ToUniversalTime());

                List<string> asked = new List<string>();
                p.Ask = delegate (string title, string text, string[] buttons)
                {
                    asked.Add(title);
                    return title.StartsWith("Take away", StringComparison.Ordinal) ? 1 : 0;
                };
                p.SaveHolds();
                T.Check(asked.Contains("Someone else saved first"), "the conflict is shown");
                T.Check(asked.Exists(delegate (string s) { return s.StartsWith("Take away 1 hold", StringComparison.Ordinal); }), "saving on top asks before it takes the hold away: " + string.Join(" | ", asked.ToArray()));
                CentralFile f = store.Read(CentralPart.Control, CentralNames.Holds);
                T.Check(f != null && f.Text.Contains("dell:x"), "and the hold of the other person is still there");
            });
        }

        // I4: no PC that reports is hit, so there is no number to type: the name of the settings is asked for.
        public static void TestTurningOnWithoutKnownPcsNeedsTheNameTyped()
        {
            MemoryCentralStore store = new MemoryCentralStore();
            OnPage(store, delegate (CentralPage p)
            {
                p.Tab = CentralPage.TabSettings;
                p.Change("SmartMode", "On");
                T.Check(p.SettingsWarning.Contains("every PC that reads these settings"), "warning: " + p.SettingsWarning);
                int plain = 0;
                string shown = null;
                p.Ask = delegate (string title, string text, string[] buttons) { plain++; return 0; };
                p.TypedAnswer = delegate (string text) { shown = text; return "0"; };
                p.SaveSettings();
                T.Check(p.SettingsOfStore.Changed && SettingsIn(store) == null, "a number does not save it");
                T.Check(shown != null && shown.Contains("Type \"All PCs\""), "the name is asked for: " + shown);
                T.Equal(0, plain, "a plain Save question is not enough");
                p.TypedAnswer = delegate (string text) { return "all pcs"; };
                p.SaveSettings();
                T.Check(!p.SettingsOfStore.Changed && SettingsIn(store) != null, "the name saves it");

                p.AddGroup("Office");
                p.Scope = "Office";
                p.Change("RestartDeadlineHours", 12L);
                p.TypedAnswer = delegate (string text) { shown = text; return "All PCs"; };
                p.SaveSettings();
                T.Check(p.SettingsOfStore.Changed && shown.Contains("Type \"Office\""), "a group asks for its own name");
            });
        }

        public static void TestWarningCountsOnlyPcsThatReport()
        {
            CentralSettings before = CentralSettingsEdit.Empty(), after = CentralSettingsEdit.Empty();
            CentralSettingsEdit.Set(after, null, "SmartMode", "On");
            List<FleetReport> reports = new List<FleetReport> { Pc("PC-1", "Broad", "Off"), Pc("PC-2", "Broad", "On") };
            SettingsImpact x = CentralSettingsEdit.Impact(before, after, reports);
            T.Check(x.Warning().Contains("at least 1 PC that reports"), "the number is a lower bound: " + x.Warning());
            T.Equal("All PCs", x.Scopes[0], "the settings that change are named");
        }

        // I5: "This version only" on an update whose version no report gives must not write an approval of every version.
        public static void TestThisVersionOnlyNeedsAVersion()
        {
            FleetReport pc = Pc("PC-1", "Pilot", "On");
            FleetReportRecent e = new FleetReportRecent();
            e.Key = "dell:noversion";
            e.Title = "Update without a version";
            e.When = DemoFleet.Now.ToUniversalTime().AddDays(-1);
            e.Result = FleetReportRecent.Installed;
            pc.Recent.Add(e);
            MemoryCentralStore store = StoreWith(pc);
            OnPage(store, delegate (CentralPage p)
            {
                p.Tab = CentralPage.TabApprovals;
                int at = p.ApprovalRows.FindIndex(delegate (ApprovalRow r) { return r.Key == "dell:noversion"; });
                T.Check(at >= 0 && p.ApprovalRows[at].Version == null, "the row has no version");
                p.SelectApproval(at);
                p.ApproveSelected();
                T.Check(!p.Approvals.Changed, "no approval of every version is made");
                Label note = (Label)typeof(CentralPage).GetField("lblApprovalNote", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(p);
                T.Check(note.Text.Contains("policy ApprovalRings on this PC"), "M5: the tab says where the test rings come from");
            });
        }

        // M6: the preview of approving many at once names the PCs behind the number.
        public static void TestBulkPreviewNamesThePcs()
        {
            List<FleetReport> reports = new List<FleetReport>();
            for (int n = 1; n <= 7; n++)
            {
                FleetReport pc = Pc("PC-" + n, "Pilot", "On");
                FleetReportRecent e = new FleetReportRecent();
                e.Key = "dell:good";
                e.Version = "2.0";
                e.When = Now.AddDays(-1);
                e.Result = FleetReportRecent.Installed;
                pc.Recent.Add(e);
                reports.Add(pc);
            }
            List<ApprovalRow> rows = CentralApprovals.Rows(reports, new ApprovalFeed(), null, new List<Ring> { Ring.Early, Ring.Broad }, Now);
            T.Equal(7, rows[0].InstalledOn.Count, "the PCs are kept by name");
            T.Equal("PC-1, PC-2, PC-3, PC-4, PC-5 and 2 more", CentralApprovals.PcNames(rows[0].InstalledOn, 5), "cut to a few");
            MemoryCentralStore store = StoreWith(reports.ToArray());
            OnPage(store, delegate (CentralPage p)
            {
                string shown = null;
                p.Ask = delegate (string title, string text, string[] buttons) { shown = text; return 1; };
                p.ApproveBulk();
                T.Check(shown != null && shown.Contains("PC-1, PC-2") && shown.Contains("and 2 more"), "the question names them: " + shown);
            });
        }

        static FolderRule Rule(string sid, int rights)
        {
            FolderRule r = new FolderRule();
            r.Sid = sid;
            r.Allow = true;
            r.Rights = rights;
            return r;
        }

        sealed class Rights : IFolderRights
        {
            public FolderAccess Control = new FolderAccess(), Config = new FolderAccess();
            public FolderAccess Of(string folder) { return Path.GetFileName(folder) == "config" ? Config : Control; }
        }

        // I1: Administrators of the file server is not Administrators of this PC.
        public static void TestBuiltinGroupsOfAFileServerGiveNoRole()
        {
            const int Full = 0x1F01FF, ReadOnly = 0x1200A9;
            string me = "S-1-5-21-1-2-3-1001", readers = "S-1-5-21-1-2-3-2001", admins = "S-1-5-32-544";
            List<FolderRule> rules = new List<FolderRule> { Rule(admins, Full), Rule(readers, ReadOnly) };
            List<string> token = new List<string> { me, readers, admins };
            FolderAccess a = FolderRules.EvaluateRemote(rules, token);
            T.Check(a.Read && !a.Write, "a reader who is a local administrator of the own PC is a reader on the share");
            T.Check(FolderRules.Evaluate(rules, token).Write, "on a local folder the same rule does count");
            FolderAccess none = FolderRules.EvaluateRemote(rules, new List<string> { me, admins });
            T.Check(!none.Read && !none.Write && none.Unsure, "only the built-in group: nothing is claimed, and that is said");
            T.Check(FolderRules.IsRemotePath(@"\\files.contoso.example\PatchViceCentral\config") && !FolderRules.IsRemotePath(@"D:\PatchViceCentral\config"), "which folders are on another computer");

            string root = Path.Combine(Path.GetTempPath(), "pv-rev-" + Guid.NewGuid().ToString("N"));
            foreach (string n in new string[] { "status", "control", "config" }) Directory.CreateDirectory(Path.Combine(root, n));
            try
            {
                Rights r = new Rights();
                r.Control.Unsure = r.Config.Unsure = true;
                CentralRoleResult found = CentralRoles.Detect(new FolderCentralStore(root), null, r, CancellationToken.None);
                T.Check(found.Assumed && found.Role != CentralRole.Admin && found.HowFound.Contains("built-in groups of the file server"), "no role is claimed from the built-in group: " + found.HowFound);
                r.Control.Read = r.Config.Read = true;
                found = CentralRoles.Detect(new FolderCentralStore(root), null, r, CancellationToken.None);
                T.Check(found.Role == CentralRole.Reader && !found.Assumed, "the PatchVice group decides");
            }
            finally { Directory.Delete(root, true); }
        }

        // I2: the groups of the Intune sign-in only count for the same person.
        public static void TestRoleLookupNeedsTheSameAccount()
        {
            string t = "11111111-2222-3333-4444-555555555555";
            T.Check(CentralAuth.SamePerson("Anna@contoso.example", t, "anna@contoso.example", t.ToUpperInvariant()), "the same person");
            T.Check(!CentralAuth.SamePerson("adm-anna@contoso.example", t, "anna@contoso.example", t), "another account of the same tenant");
            T.Check(!CentralAuth.SamePerson("anna@contoso.example", t, "anna@contoso.example", "99999999-2222-3333-4444-555555555555"), "another tenant");
            T.Check(!CentralAuth.SamePerson(null, t, null, t) && !CentralAuth.SamePerson((Account)null, null), "an unknown account is not the same");
        }

        // M1: after a save that could not be read back, the next save reads again instead of sending a version no store has.
        public static void TestUnknownVersionIsAConflictBeforeAnythingIsSent()
        {
            CountingStore store = new CountingStore(new MemoryCentralStore());
            ApprovalDraft a = new ApprovalDraft();
            a.Exists = true;
            a.ETag = CentralNames.UnknownTag;
            ApprovalChange c = new ApprovalChange();
            c.Approve = true;
            c.Key = "dell:x";
            c.Version = "1.0";
            a.Changes.Add(c);
            bool conflict = false;
            try { a.Save(store, "alex@contoso.example", Now); }
            catch (CentralConflictException) { conflict = true; }
            T.Check(conflict && store.Writes == 0, "approvals");

            SettingsDraft s = new SettingsDraft();
            s.Exists = true;
            s.ETag = CentralNames.UnknownTag;
            conflict = false;
            try { s.Save(store, "alex@contoso.example", Now); }
            catch (CentralConflictException) { conflict = true; }
            T.Check(conflict && store.Writes == 0, "settings");

            HoldDraft h = new HoldDraft();
            h.Exists = true;
            h.ETag = CentralNames.UnknownTag;
            conflict = false;
            try { h.Save(store, new List<FleetHoldDecision>(), null, Now); }
            catch (CentralConflictException) { conflict = true; }
            T.Check(conflict && store.Writes == 0, "holds");
        }

        sealed class CountingStore : ICentralStore
        {
            readonly ICentralStore inner;
            public int Reads, Writes;
            public List<CentralEntry> Listing;

            public CountingStore(ICentralStore inner) { this.inner = inner; }
            public string Describe() { return inner.Describe(); }
            public CentralFile Read(CentralPart part, string name) { Reads++; return inner.Read(part, name); }
            public void Write(CentralPart part, string name, string text, string ifMatch) { Writes++; inner.Write(part, name, text, ifMatch); }
            public List<CentralEntry> List(CentralPart part) { return Listing ?? inner.List(part); }
            public void Delete(CentralPart part, string name) { inner.Delete(part, name); }
        }

        // M7: a file that the list says is too large for a report is not fetched.
        public static void TestOversizedReportIsNotFetched()
        {
            CountingStore store = new CountingStore(new MemoryCentralStore());
            CentralEntry big = new CentralEntry();
            big.Name = "PC-BIG.json";
            big.Size = FleetReport.MaxBytes + 1;
            store.Listing = new List<CentralEntry> { big };
            CentralReportSet set = CentralReports.Load(store, null, CentralReports.MaxReports, null, CancellationToken.None);
            T.Check(store.Reads == 0 && set.Skipped == 1 && set.Reports.Count == 0, "skipped without a read");
        }

        // M8: a hold whose key is an id alone has no row on the Holds tab; a save keeps it.
        public static void TestHoldWithAnIdAloneSurvivesASave()
        {
            MemoryCentralStore store = new MemoryCentralStore();
            store.Put(CentralPart.Control, CentralNames.Holds, "{\"schema\":1,\"generated\":\"2026-12-18T09:30:00Z\",\"holds\":[{\"key\":\"n3xgt12w\",\"reason\":\"by hand\"}]}");
            HoldDraft h = new HoldDraft();
            h.Load(store);
            T.Check(h.Problem == null && h.Base.Holds.Count == 1, "the feed is read");
            FleetHoldOptions o = new FleetHoldOptions();
            o.Now = Now;
            h.Set(Decision("dell:mine"), FleetHoldOverride.Hold, Now);
            List<FleetHoldDecision> l = h.Decide(new List<FleetHoldDevice>(), o, null);
            T.Equal(0, h.Removed(l, Now).Count, "it is not listed as taken away");
            h.Save(store, l, null, Now);
            string text = store.Read(CentralPart.Control, CentralNames.Holds).Text;
            T.Check(text.Contains("n3xgt12w") && text.Contains("by hand") && text.Contains("dell:mine"), "both are in the feed: " + text);
        }

        // I8: an old report says what to do for a PC that was set up again.
        public static void TestOldReportSaysWhatToDo()
        {
            FleetReport r = Pc("PC-1", "Broad", "On");
            r.Written = Now.AddDays(-9);
            string note = CentralPage.StaleNote(r, Now);
            T.Check(note != null && note.Contains("9 days") && note.Contains("joined the domain again") && note.Contains("remove the report"), "note: " + note);
            r.Written = Now.AddDays(-6);
            T.Check(CentralPage.StaleNote(r, Now) == null, "a report of this week has no note");
            SmartDevice d = Pc("PC-2", "Broad", "On").ToSmartDevice();
            d.LastReport = Now.AddDays(-9);
            T.Check(SmartFleet.IsStale(d, Now), "and the list counts it as not reporting");
        }

        // M2: Enter in the address box while the store is read must not swap the store under the read.
        public static void TestStoreIsNotChangedWhileBusy()
        {
            MemoryCentralStore store = new MemoryCentralStore();
            OnPage(store, delegate (CentralPage p)
            {
                FieldInfo busy = typeof(ToolPage).GetField("busy", BindingFlags.NonPublic | BindingFlags.Instance);
                busy.SetValue(p, true);
                try { p.UseStore(Path.GetTempPath()); }
                finally { busy.SetValue(p, false); }
                T.Check(ReferenceEquals(store, p.Store), "the store stays while a read runs");
            });
        }

        // M10: the version of a file on a share is its content, and /approvals takes the lock of the store.
        public static void TestFolderStoreVersionIsTheContent()
        {
            string root = Path.Combine(Path.GetTempPath(), "pv-rev-" + Guid.NewGuid().ToString("N"));
            foreach (string n in new string[] { "status", "control", "config" }) Directory.CreateDirectory(Path.Combine(root, n));
            try
            {
                FolderCentralStore s = new FolderCentralStore(root);
                string a = "{\"schema\":1,\"generated\":\"2026-12-18T09:30:00Z\",\"approved\":[{\"key\":\"dell:aaaa\"}]}";
                string b = a.Replace("dell:aaaa", "dell:bbbb");
                s.Write(CentralPart.Control, CentralNames.Approvals, a, null);
                string file = Path.Combine(Path.Combine(root, "control"), CentralNames.Approvals);
                CentralFile mine = s.Read(CentralPart.Control, CentralNames.Approvals);
                DateTime stamp = File.GetLastWriteTimeUtc(file);
                // Another person saves a file of the same size, and the time of the file stays what it was.
                s.Write(CentralPart.Control, CentralNames.Approvals, b, mine.ETag);
                File.SetLastWriteTimeUtc(file, stamp);
                bool conflict = false;
                try { s.Write(CentralPart.Control, CentralNames.Approvals, a, mine.ETag); }
                catch (CentralConflictException) { conflict = true; }
                T.Check(conflict, "same size and same time is still seen as changed");
                T.Equal(b, File.ReadAllText(file), "and nothing was written over it");

                List<string> said = new List<string>();
                int code;
                using (FolderCentralStore.TakeLock(file))
                    code = ApprovalCli.Run(new string[] { "/approvals", "/feed", file, "/add", "dell:cccc" }, said.Add, Now, "alex");
                T.Check(code != PatchCli.ExitOk && File.ReadAllText(file) == b, "/approvals waits for the lock of the store: " + string.Join(" ", said.ToArray()));
                code = ApprovalCli.Run(new string[] { "/approvals", "/feed", file, "/add", "dell:cccc" }, said.Add, Now, "alex");
                T.Check(code == PatchCli.ExitOk && File.ReadAllText(file).Contains("dell:cccc"), "and writes when it is free");
                T.Check(!File.Exists(file + ".lock"), "the lock file is gone afterwards");
            }
            finally { Directory.Delete(root, true); }
        }

        // I3, I7, M3, M4: the setup scripts.
        public static void TestSetupScriptsAskAndCheck()
        {
            string azure = CentralSetup.AzureScript(null), share = CentralSetup.ShareScript(null);
            foreach (string script in new string[] { azure, share })
            {
                int all = Regex.Matches(script, @"SupportsShouldProcess = \$true").Count;
                int high = Regex.Matches(script, @"SupportsShouldProcess = \$true, ConfirmImpact = 'High'\)\]").Count;
                T.Check(all > 3 && all == high, "every part that changes something asks (" + high + " of " + all + ")");
                // A function that calls ShouldProcess without the binding would never ask.
                foreach (Match f in Regex.Matches(script, @"(?ms)^function [A-Za-z-]+ \{\r?\n(.*?)^\}"))
                    if (f.Value.Contains("$PSCmdlet.ShouldProcess")) T.Check(f.Value.Contains("ConfirmImpact = 'High'"), "asks: " + f.Value.Substring(0, 40));
            }
            T.Check(azure.Contains("[string]$SasEndDate") && !azure.Contains("[datetime]$SasEndDate"), "the end date is text in one form");
            T.Check(azure.Contains("[ValidatePattern('^[0-9]{4}-[0-9]{2}-[0-9]{2}$')]") && azure.Contains("TryParseExact($SasEndDate, 'yyyy-MM-dd'"), "read as year-month-day");
            T.Check(azure.Contains("if ($end -le [DateTime]::UtcNow)") && !azure.Contains("$SasEndDate.Date"), "and has to be in the future as it is used");
            T.Check(azure.Contains("-RequiredResourceAccess $merged") && !azure.Contains("Update-MgApplication -ApplicationId $app.Id -IsFallbackPublicClient -PublicClient @{ RedirectUris = $uris } -RequiredResourceAccess $required"), "permissions of the app are added to, not replaced");
            T.Check(azure.Contains("AuthorizationFailed") && azure.Contains("may not assign roles"), "no waiting when roles may not be assigned");
            T.Check(Regex.Matches(azure, "-Scope Process").Count >= 2 && azure.Contains("Your other windows are not changed"), "the saved context is left alone");
            T.Check(azure.Contains("AllowSharedKeyAccess") && azure.Contains("Shared key access is turned off"), "stops when the account refuses its key");
            T.Check(azure.IndexOf("AllowSharedKeyAccess", StringComparison.Ordinal) < azure.IndexOf("foreach ($name in 'pv-status'", StringComparison.Ordinal), "before the containers are made");

            T.Check(share.Contains("holds other things than a PatchVice store"), "a folder with other content is refused");
            T.Check(share.IndexOf("holds other things", StringComparison.Ordinal) < share.IndexOf("Resolve-PatchViceGroup -Name $AdminsGroupName", StringComparison.Ordinal), "before anything is made");
            T.Check(share.Contains("[string]$UncRoot = ''") && share.Contains("if ($UncRoot) { $unc = $UncRoot.TrimEnd('\\') }"), "the address of the share can be given");
            Match pattern = Regex.Match(share, @"\[ValidatePattern\('([^']+)'\)\]\r?\n\s*\[string\]\$UncRoot");
            T.Check(pattern.Success && Regex.IsMatch(@"\\files.contoso.example\PatchViceCentral", pattern.Groups[1].Value) && Regex.IsMatch("", pattern.Groups[1].Value)
                && !Regex.IsMatch(@"\\files\share\more", pattern.Groups[1].Value) && !Regex.IsMatch("https://files", pattern.Groups[1].Value), "and only a share address is taken");
            CentralSetupOptions o = new CentralSetupOptions();
            o.SasEndDate = new DateTime(2027, 6, 30);
            T.Check(CentralSetup.AzureScript(o).Contains("[string]$SasEndDate = '2027-06-30'"), "a date from the page is written the same way");
        }
    }
}
