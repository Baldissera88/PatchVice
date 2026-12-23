namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    public static class Polish151Tests
    {
        static List<DiskInfo> Disks(params string[] models)
        {
            List<DiskInfo> l = new List<DiskInfo>();
            foreach (string m in models) { DiskInfo d = new DiskInfo(); d.Model = m; d.FirmwareRevision = "3B2QJXD7"; l.Add(d); }
            return l;
        }

        static CatalogUpdate Package(string title)
        {
            CatalogUpdate u = new CatalogUpdate();
            u.Vendor = Vendor.Lenovo;
            u.Title = title;
            u.Category = "Storage";
            u.Kind = UpdateKind.Firmware;
            return u;
        }

        public static void TestShopDriveOfAnotherMakerGetsItsMakersTool()
        {
            CatalogUpdate u = Package("Solid State Drive Firmware Update Utility");
            StorageVerdict v = StorageFirmware.Check(u, Disks("Samsung SSD 990 PRO 2TB"), null);
            T.Equal(StorageResult.Unsure, v.Result, "the package names no drive");
            T.Equal("This is the PC maker's package, and the drive in this PC is a Samsung SSD 990 PRO. Use the drive maker's own tool for its firmware.", v.MakerTool, "the reason");

            UpdateFinding f = new UpdateFinding();
            f.Update = u;
            f.State = UpdateState.Unknown;
            f.Reason = "For this model, but PatchVice cannot tell what is installed.";
            StorageFirmware.Remember(u, v);
            StorageFirmware.ApplyMakerTool(f);
            T.Check(f.Reason.StartsWith(v.MakerTool), "it replaces the reason: " + f.Reason);
            T.Equal(f.Reason, PcText.ListWhy(f), "no Install manually in front of it");
            T.Equal(PcText.CannotTickText, PcText.CannotTickWhy(f), "why the box cannot be ticked");

            f.State = UpdateState.Available;
            f.Reason = "Newer.";
            StorageFirmware.ApplyMakerTool(f);
            T.Equal("Newer.", f.Reason, "a check that could tell is left alone");
            T.Check(PcText.CannotTickWhy(f) == null, "a row that can be ticked has no note");
        }

        public static void TestDrivesThePcMakersBuyAreLeftAlone()
        {
            T.Check(StorageFirmware.MakerToolText(Disks("SAMSUNG MZVL2512HDJD-00BL7")) == null, "an ordering code");
            T.Check(StorageFirmware.MakerToolText(Disks("PC801 NVMe SK hynix 512GB")) == null, "a product name of that kind");
            T.Check(StorageFirmware.MakerToolText(Disks("NVMe disk")) == null, "no maker known");
            T.Check(StorageFirmware.MakerToolText(Disks("Samsung SSD 990 PRO 2TB", "SAMSUNG MZVL2512HDJD-00BL7")) == null, "one of two could be meant");
            T.Check(StorageFirmware.MakerToolText(new List<DiskInfo>()) == null, "no disk");
            StorageVerdict v = StorageFirmware.Check(Package("Solid State Drive Firmware for Samsung PM9A1"), Disks("Samsung SSD 990 PRO 2TB"), null);
            T.Check(v.MakerTool == null, "a package that names a drive keeps its own answer: " + v.Reason);
        }

        public static void TestVendorPageIsOnlyAReadablePageOnAVendorHost()
        {
            CatalogUpdate u = new CatalogUpdate();
            u.DownloadUrl = "https://download.lenovo.com/pccbbs/mobiles/x.exe";
            foreach (string good in new string[] { "https://download.lenovo.com/pccbbs/mobiles/x.txt", "https://www.dell.com/support/home/drivers/driversdetails?driverid=abc", "https://ftp.hp.com/pub/softpaq/sp1/sp1.html" })
            {
                u.ReleaseNotesUrl = good;
                T.Check(VendorPage.Of(u) != null, "opens " + good);
            }
            foreach (string bad in new string[] { null, "", "http://download.lenovo.com/x.txt", "https://contoso.example/x.html", "https://download.lenovo.com/pccbbs/mobiles/x.exe", "https://dl.dell.com/a/setup.msi", "file:///c:/x.txt" })
            {
                u.ReleaseNotesUrl = bad;
                T.Check(VendorPage.Of(u) == null, "does not open " + bad);
            }
        }

        public static void TestEveryDemoPcHasOneCantCheckRow()
        {
            foreach (Vendor v in new Vendor[] { Vendor.Dell, Vendor.HP, Vendor.Lenovo })
            {
                int n = 0;
                foreach (UpdateFinding f in DemoDevice.Findings(DemoDevice.Device(v))) if (f.State == UpdateState.Unknown) n++;
                T.Equal(1, n, "can't check rows of " + v);
            }
        }

        public static void TestPolicyBarNamesTheSettingsAndThePlace()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            Func<string, object> get = delegate(string n) { object o; return d.TryGetValue(n, out o) ? o : null; };
            T.Equal(SmartPolicyText.ReadOnlyText, SmartPolicyText.BarText(get, null), "nothing set");
            d["WaitBiosDays"] = 3; d["Ring"] = "Pilot"; d["SmartMode"] = "On";
            T.Equal(SmartPolicyText.ReadOnlyText + "\nSet by policy: Smart updates, Ring, Waiting days for BIOS. Policies are in " + SmartPolicyText.MachinePlace + ", set by Group Policy or Intune.",
                SmartPolicyText.BarText(get, null), "page order first");
            foreach (string n in new string[] { "RestartDay", "AllowBios", "IncludeOptional", "Hold", "HealthCheck" }) d[n] = "1";
            string text = SmartPolicyText.BarText(get, delegate { return true; });
            T.Check(text.Contains(" and 2 more. "), "at most six names: " + text);
            T.Check(text.Contains(SmartPolicyText.UserPlace) && !text.Contains(SmartPolicyText.MachinePlace), "values of the user's hive name that place");
        }

        public static void TestCopiedPolicyValuesHaveNoAddressSecrets()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["Ring"] = "Pilot";
            d["Hold"] = new string[] { "n3abc", "Audio" };
            d["StatusDrop"] = "https://contoso.example/reports?sv=1&sig=SECRET1";
            d["HoldFeed"] = "https://contoso.example/holds.json?sig=SECRET2";
            d["ApprovalFeed"] = "https://contoso.example/approvals.json?sig=SECRET3#x";
            d["SettingsFeed"] = "\\\\server\\share\\settings.json";
            string t = SmartPolicyText.CopyText(delegate(string n) { object o; return d.TryGetValue(n, out o) ? o : null; }, null);
            T.Check(!t.Contains("SECRET") && !t.Contains("sig="), "no query: " + t);
            T.Check(t.Contains("\\Ring = Pilot") && t.Contains("\\Hold = n3abc; Audio") && t.Contains("/reports"), "names and values: " + t);
            T.Check(t.Contains("settings.json"), "a share path stays");
        }

        public static void TestWaitingRowSaysWhatItsDateIs()
        {
            DateTime now = new DateTime(2026, 12, 16, 9, 0, 0);
            PlannedUpdate p = new PlannedUpdate();
            p.Finding = new UpdateFinding();
            p.Finding.Update = new CatalogUpdate();
            p.Text = "Waits.";
            T.Check(SmartPageText.WhenText(p) == null, "no date");
            p.NotBefore = new DateTime(2026, 12, 22, 11, 0, 0);
            p.Reason = WaitReason.RestartWindow;
            T.Equal("next window Tue 22 Dec 11:00", SmartPageText.WhenText(p), "restart window");
            p.Reason = WaitReason.RingWait;
            T.Equal("waits until Tue 22 Dec", SmartPageText.WhenText(p), "ring wait");
            p.Reason = WaitReason.Failed;
            T.Equal("tries again Tue 22 Dec", SmartPageText.WhenText(p), "failed");
            T.Equal("Waits.", SmartPageText.WaitLine(p, now), "release date not known");
            p.Finding.Update.ReleaseDate = new DateTime(2026, 12, 2);
            T.Equal("Released 2 Dec. Waits.", SmartPageText.WaitLine(p, now), "release date");
            p.Finding.Update.ReleaseDate = new DateTime(2025, 12, 2);
            T.Equal("Released 2 Dec 2025. Waits.", SmartPageText.WaitLine(p, now), "another year");

            SmartStatus st = new SmartStatus();
            p.Action = SmartAction.Wait;
            st.Items.Add(p);
            SmartStatus back = SmartJson.ReadStatus(SmartJson.WriteStatus(st));
            T.Equal(p.Finding.Update.ReleaseDate, back.Items[0].Finding.Update.ReleaseDate, "the status file keeps the release date");
        }

        public static void TestOtherUpdateToolScripts()
        {
            string d = OtherToolScripts.Detection(), r = OtherToolScripts.Remediation();
            AdminKit.Plain(d, "other tools detection");
            AdminKit.Plain(r, "other tools remediation");
            foreach (string s in new string[] { d, r })
            {
                T.Check(s.Contains("Set-StrictMode -Version Latest"), "strict mode");
                T.Check(s.Contains(OtherToolScripts.WindowsSetting), "names the Windows setting");
                T.Check(!s.Contains("Uninstall-Package") && !s.Contains("msiexec") && !s.Contains("Set-ItemProperty") && !s.Contains("New-ItemProperty")
                    && !s.Contains(".SetValue(") && !s.Contains("Set-Service"), "never uninstalls and sets no policy");
            }
            T.Check(!d.Contains("Disable-ScheduledTask"), "detection changes nothing");
            T.Check(d.Contains("exit 1") && d.Contains("exit 0"), "exit codes");
            T.Check(r.Contains("Disable-ScheduledTask -TaskPath $task.Path -TaskName $task.Name"), "disables tasks");
            T.Check(r.Contains("if (-not $wanted[$task.Tool]) { continue }"), "only the switched on tools");
            T.Check(r.Contains("if ($failed.Count -gt 0) { exit 1 }"), "fails when a task could not be disabled");
            foreach (string[] w in OtherToolScripts.Switches)
            {
                T.Check(r.Contains("$" + w[1] + " = $false"), "off as delivered: " + w[1]);
                T.Check(r.Contains("'" + w[0] + "' = $" + w[1]), "mapped: " + w[0]);
                T.Check(r.Contains("return '" + w[0] + "'"), "has a task rule: " + w[0]);
            }
            // The same words as VendorSwitch.ToolOfTask knows.
            foreach (string word in new string[] { "tvsuupdatetask", "tvsu_admincommandline", "thininstaller", "vantage", "imcontroller", "commandupdate", "dcu", "hpia", "hp support assistant" })
                T.Check(r.Contains("Contains('" + word + "')"), "task rule: " + word);
        }

        public static void TestOtherUpdateToolScriptsAreWritten()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pv151-" + Guid.NewGuid().ToString("N"));
            try
            {
                List<string> files = OtherToolScripts.Write(dir);
                T.Equal(2, files.Count, "two files");
                T.Check(File.ReadAllText(files[0]).Contains("\r\n"), "Windows line ends");
                T.Equal(OtherToolScripts.RemediationName, Path.GetFileName(files[1]), "name");
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }
    }
}
