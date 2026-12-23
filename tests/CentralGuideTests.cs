namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Windows.Forms;

    // 1.6 (W): the guided set-up of a central store.
    public static class CentralGuideTests
    {
        static readonly DateTime Today = new DateTime(2026, 12, 23);

        sealed class Refusing : ICentralStore
        {
            public CentralException Error;
            public string Describe() { return "test"; }
            public CentralFile Read(CentralPart part, string name) { throw Error; }
            public void Write(CentralPart part, string name, string text, string ifMatch) { throw new InvalidOperationException("the check never writes"); }
            public List<CentralEntry> List(CentralPart part) { throw Error; }
            public void Delete(CentralPart part, string name) { throw new InvalidOperationException("the check never writes"); }
        }

        sealed class Rights : IFolderRights
        {
            public bool Write, Read = true;
            public FolderAccess Of(string folder) { FolderAccess a = new FolderAccess(); a.Read = Read; a.Write = Write; return a; }
        }

        const string Azure = "https://contosopatchvice.blob.core.windows.net";

        static List<GuideCheck> Check(string address, ICentralStore store)
        {
            return CentralGuide.Check(address, delegate { return store; }, null, new Rights(), CancellationToken.None);
        }

        static GuideCheck Named(List<GuideCheck> l, string name)
        {
            foreach (GuideCheck c in l) if (c.Name == name) return c;
            return null;
        }

        static void Fails(List<GuideCheck> l, string name, string next, string what)
        {
            GuideCheck c = Named(l, name);
            T.Check(c != null && c.Result == GuideResult.Failed && c.Next.Contains(next), what + ": " + (c == null ? "no line" : c.Line));
        }

        public static void TestCheckStopsWhereItMust()
        {
            List<GuideCheck> l = Check("https://x.blob.core.windows.net/?sig=KEY", null);
            T.Equal(1, l.Count, "only the address");
            Fails(l, "Address", "Enter a folder", "an address with a key");
            T.Check(!l[0].Line.Contains("KEY"), "the key is not repeated");

            l = Check(Azure, null);
            Fails(l, "Sign-in", "Choose Sign in", "not signed in");
            T.Equal(2, l.Count, "nothing more is asked");

            Refusing r = new Refusing();
            r.Error = new CentralNotSetUpException("Not there.");
            l = Check(Azure, r);
            Fails(l, "Store", "setup script", "not set up");
            T.Equal(3, l.Count, "stops");

            r.Error = new CentralException("The host was not reached.");
            Fails(Check(Azure, r), "Store", "network", "not reached");

            r.Error = new CentralDeniedException("No right.");
            l = Check(Azure, r);
            foreach (string name in new string[] { "Store", "Reports of the PCs", "Approvals and holds", "Central settings" })
                Fails(l, name, "PatchVice groups", "denied " + name);
        }

        public static void TestCheckFolder()
        {
            string root = Path.Combine(Path.GetTempPath(), "pv-guide-" + Guid.NewGuid().ToString("N"));
            try
            {
                foreach (string part in new string[] { "status", "control", "config" }) Directory.CreateDirectory(Path.Combine(root, part));
                FolderCentralStore store = new FolderCentralStore(root);
                List<GuideCheck> l = Check(root, store);
                Fails(l, "Store", "setup script", "no description yet");
                CentralDescription d = new CentralDescription();
                d.Name = "PatchVice";
                File.WriteAllText(Path.Combine(root, "config", CentralNames.Description), d.ToJson());
                Rights rights = new Rights();
                rights.Write = true;
                l = CentralGuide.Check(root, delegate { return store; }, null, rights, CancellationToken.None);
                foreach (GuideCheck c in l) T.Check(c.Result == GuideResult.Ok, c.Line);
                T.Check(Named(l, "Your role").Text.StartsWith("Admin", StringComparison.Ordinal), "role");

                rights.Write = rights.Read = false;
                Fails(CentralGuide.Check(root, delegate { return store; }, null, rights, CancellationToken.None), "Your role", "PatchVice groups", "no role");

                File.WriteAllText(Path.Combine(root, "control", CentralNames.Holds), "{broken");
                Fails(Check(root, store), "Approvals and holds", "save that tab", "a broken hold file");
                Directory.Delete(Path.Combine(root, "status"), true);
                Fails(Check(root, store), "Reports of the PCs", "setup script", "a part is missing");

                Directory.CreateDirectory(Path.Combine(root, "status"));
                T.Check(CentralGuide.Reports(store).StartsWith("No report yet", StringComparison.Ordinal), "waiting for the first PC");
                File.WriteAllText(Path.Combine(root, "status", "PC-0123.json"), "{}");
                T.Check(CentralGuide.Reports(store).Contains("is not a report") && !CentralGuide.Reports(store).Contains("works"), "a file is not yet a report"); // 1.6 review
                File.WriteAllText(Path.Combine(root, "status", "PC-0123.json"), new FleetReport { Device = "PC-0123", Ring = "Pilot", Mode = "On", On = true, Written = DateTime.UtcNow }.ToJson());
                T.Check(CentralGuide.Reports(store).Contains("1 report has arrived") && CentralGuide.Reports(store).Contains("PC-0123"), "arrived");
            }
            finally
            {
                try { Directory.Delete(root, true); } catch (Exception) { }
            }
        }

        public static void TestCheckCancel()
        {
            CancellationTokenSource s = new CancellationTokenSource();
            s.Cancel();
            try { CentralGuide.Check(Azure, delegate { return new MemoryCentralStore(); }, null, null, s.Token); T.Check(false, "not cancelled"); }
            catch (OperationCanceledException) { T.Check(true, "cancelled"); }
        }

        public static void TestKeptAndNeverAKey()
        {
            MemorySettingStore p = new MemorySettingStore();
            CentralGuideData g = CentralGuideData.Load(p, Today);
            T.Equal("2027-12-23", g.Setup.KeysEnd, "a year ahead");
            T.Equal(GuideStep.Where, g.Step, "from the start");
            g.Setup.Azure = false;
            g.Setup.Server = "files01";
            g.Step = GuideStep.Connect;
            g.Address = Path.Combine(Path.GetTempPath(), "PatchViceCentral");
            g.ScriptPath = "C:\\Temp\\Set-PatchViceCentralShare.ps1";
            g.Save(p);
            CentralGuideData r = CentralGuideData.Load(p, Today);
            T.Check(!r.Setup.Azure && r.Setup.Server == "files01" && r.Step == GuideStep.Connect && r.Address == g.Address && r.ScriptPath == g.ScriptPath, "resumed");

            const string key = "sv=2021&sig=AbCdSECRET%3D";
            g.Address = Azure + "/pv-status?" + key;
            g.Setup.Account = key;
            g.Setup.TenantId = key;
            g.ClientId = key;
            g.Tenant = key;
            g.Setup.ResourceGroup = key;
            g.ScriptPath = Azure + "?" + key + ".ps1";
            g.Save(p);
            foreach (string v in p.Values.Values) T.Check(!v.Contains("SECRET"), "no key kept: " + v);
        }

        public static void TestDetailsAndScriptShared()
        {
            CentralGuideData g = CentralGuideData.Load(new MemorySettingStore(), Today);
            T.Check(CentralGuide.Problem(GuideStep.Details, g, Today) == null, "empty values are asked by the script");
            g.Setup.KeysEnd = "2020-01-01";
            T.Check(CentralGuide.Problem(GuideStep.Details, g, Today).Contains("future"), "past date");
            g.Setup.KeysEnd = "";
            g.Setup.Account = "Not Valid";
            T.Check(CentralGuide.Problem(GuideStep.Details, g, Today) != null, "bad account name");
            g.Setup.Account = "contosopatchvice";
            T.Equal(Azure, g.Setup.SuggestedAddress(), "address");
            T.Check(g.Setup.Script(Today).Contains("contosopatchvice"), "script");
            g.Setup.Azure = false;
            g.Setup.Server = "files01";
            T.Equal("\\\\files01\\PatchViceCentral", g.Setup.SuggestedAddress(), "share address");
        }

        public static void TestCommands()
        {
            string[] c = CentralGuide.Commands(null, "Set-PatchViceCentralAzure.ps1");
            T.Equal("& '.\\Set-PatchViceCentralAzure.ps1' -WhatIf", c[0], "before saving");
            c = CentralGuide.Commands("C:\\Anna's files\\s.ps1", "s.ps1");
            T.Equal("& 'C:\\Anna''s files\\s.ps1' -WhatIf", c[0], "quoted, with -WhatIf");
            T.Equal("& 'C:\\Anna''s files\\s.ps1'", c[1], "and without");
        }

        public static void TestValuesFile()
        {
            string path = Path.GetTempFileName();
            try
            {
                string error;
                File.WriteAllText(path, "PatchVice central store: the policy values to set.\r\nCentralClientId = 11111111-2222-3333-4444-555555555555\r\nCentralTenant = nonsense\r\n");
                string text = CentralGuide.ReadValuesFile(path, out error);
                T.Check(text != null && error == null, "read");
                T.Equal("11111111-2222-3333-4444-555555555555", CentralGuide.ValueIn(text, "CentralClientId"), "client id");
                T.Equal("", CentralGuide.ValueIn(text, "CentralTenant"), "not an id");
                File.WriteAllText(path, "something else");
                T.Check(CentralGuide.ReadValuesFile(path, out error) == null && error != null, "another file");
                File.WriteAllText(path, "PatchVice central store" + new string('x', CentralGuide.MaxValuesFile));
                T.Check(CentralGuide.ReadValuesFile(path, out error) == null && error.Contains("too large"), "capped");
            }
            finally { File.Delete(path); }
        }

        static bool NoDisplay()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")) && Path.DirectorySeparatorChar == '/')
            {
                T.Skip("no display");
                return true;
            }
            if (Fonts.Ui == null) Fonts.Init();
            return false;
        }

        public static void TestDialog()
        {
            if (NoDisplay()) return;
            MemorySettingStore p = new MemorySettingStore();
            using (CentralGuideDialog d = new CentralGuideDialog(p, true))
            {
                T.Check(d.HeadingText.StartsWith("Step 1 of 6", StringComparison.Ordinal), d.HeadingText);
                d.Data.Setup.Account = "contosopatchvice";
                d.Next();
                for (int step = 2; step <= 6; step++)
                {
                    T.Check(d.HeadingText.StartsWith("Step " + step + " of 6", StringComparison.Ordinal), d.HeadingText);
                    if (d.Step == GuideStep.Connect)
                    {
                        d.RunCheck();
                        T.Check(d.ResultText.Contains("OK: Store. Found.") && d.ResultText.Contains("Your role"), d.ResultText);
                    }
                    if (d.Step == GuideStep.FirstPc)
                    {
                        d.LookForReports();
                        T.Check(d.ResultText.Contains("have arrived"), d.ResultText);
                        break;
                    }
                    d.Next();
                    if (d.Step == GuideStep.Connect) T.Equal(Azure, d.Data.Address, "the address is filled in from the name");
                }
                T.Equal("Use this store", d.NextText, "the last button");
                d.Back();
                T.Equal(GuideStep.PcValues, d.Step, "back");
                d.Next();
                d.Next();
                T.Equal(Azure, d.UseAddress, "the address to use");
            }
            using (CentralGuideDialog again = new CentralGuideDialog(p, true))
                T.Check(again.Step == GuideStep.FirstPc && again.Data.Setup.Account == "contosopatchvice", "resumed where it was left");
        }

        public static void TestAlertsTab()
        {
            if (NoDisplay()) return;
            bool? was = DemoMode.Force;
            DemoMode.Force = true;
            try
            {
                using (CentralPage page = new CentralPage())
                {
                    MemorySettingStore p = new MemorySettingStore();
                    page.AlertPrefs = p;
                    page.AlertProtector = new Plain();
                    page.Activate(null, null);
                    page.Tab = CentralPage.TabAlerts;
                    T.Check(page.SaveAlerts(), "the defaults can be saved");
                    T.Check(!AlertOptions.Load(p).Teams && !AlertOptions.Load(p).Mail, "no channel is on by itself");
                    page.Tab = CentralPage.TabSetup;
                    T.Check(page.PolicyValuesText.Length > 0, "the Setup tab still works");
                }
            }
            finally { DemoMode.Force = was; }
        }

        sealed class Plain : ISecretProtector
        {
            public byte[] Protect(byte[] d) { return d; }
            public byte[] Unprotect(byte[] d) { return d; }
        }
    }
}
