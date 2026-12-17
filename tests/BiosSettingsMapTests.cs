namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    public static class BiosSettingsMapTests
    {
        public static string Fixture(string name)
        {
            foreach (string start in new string[] { Directory.GetCurrentDirectory(), AppDomain.CurrentDomain.BaseDirectory })
            {
                string d = start;
                for (int i = 0; i < 6 && d != null; i++)
                {
                    string p = Path.Combine(Path.Combine(Path.Combine(Path.Combine(d, "tests"), "fixtures"), "biossettings"), name);
                    if (File.Exists(p)) return File.ReadAllText(p);
                    p = Path.Combine(Path.Combine(Path.Combine(d, "fixtures"), "biossettings"), name);
                    if (File.Exists(p)) return File.ReadAllText(p);
                    d = Path.GetDirectoryName(d);
                }
            }
            throw new FileNotFoundException("Fixture not found: " + name);
        }

        public static void TestEveryVendorHasEveryName()
        {
            foreach (Vendor v in new Vendor[] { Vendor.Dell, Vendor.HP, Vendor.Lenovo })
            {
                foreach (string n in BiosNames.All) T.Check(BiosSettingsMap.For(v, n) != null, "map: " + v + " has a row for " + n);
                T.Check(BiosSettingsMap.For(v, BiosNames.Csm) != null, "map: " + v + " has the legacy boot row");
                T.Check(BiosSettingsMap.For(v, BiosNames.SecureBoot).VendorNames.Length > 0, "map: " + v + " Secure Boot has a name");
            }
            T.Check(BiosSettingsMap.For(Vendor.Unknown, BiosNames.SecureBoot) == null, "map: an unknown vendor has no rows");
            T.Check(BiosSettingsMap.For(Vendor.Dell, "Nonsense") == null, "map: an unknown setting has no row");
        }

        public static void TestRealNames()
        {
            T.Equal("SecureBoot", BiosSettingsMap.For(Vendor.Dell, BiosNames.SecureBoot).VendorNames[0], "map: Dell Secure Boot");
            T.Equal("VtForDirectIo", BiosSettingsMap.For(Vendor.Dell, BiosNames.VtD).VendorNames[0], "map: Dell VT-d");
            T.Equal("Secure Boot", BiosSettingsMap.For(Vendor.HP, BiosNames.SecureBoot).VendorNames[0], "map: HP Secure Boot");
            T.Equal("USB Storage Boot", BiosSettingsMap.For(Vendor.HP, BiosNames.BootFromUsb).VendorNames[0], "map: HP USB boot");
            T.Equal("WakeOnLAN", BiosSettingsMap.For(Vendor.Lenovo, BiosNames.WakeOnLan).VendorNames[0], "map: Lenovo Wake on LAN (case sensitive)");
            bool anyUncertain = false;
            foreach (BiosMapEntry e in BiosSettingsMap.Table) if (e.Uncertain) anyUncertain = true;
            T.Check(anyUncertain, "map: the names from memory are marked");
        }

        public static void TestNormalizeAndWrite()
        {
            BiosMapEntry dell = BiosSettingsMap.For(Vendor.Dell, BiosNames.Virtualization);
            T.Equal("On", BiosSettingsMap.Normalize(dell, "Enabled"), "normalize: Enabled");
            T.Equal("Off", BiosSettingsMap.Normalize(dell, " disabled "), "normalize: disabled, any case");
            T.Equal("Other", BiosSettingsMap.Normalize(dell, "Other"), "normalize: an unknown value stays");
            BiosRawSetting raw = new BiosRawSetting("Virtualization", "Disabled", "Enabled", "Disabled");
            T.Equal("Enabled", BiosSettingsMap.ValueToWrite(dell, raw, "On"), "write: On is the BIOS's own spelling");
            T.Equal("Disabled", BiosSettingsMap.ValueToWrite(dell, raw, "off"), "write: off");
            T.Equal(null, BiosSettingsMap.ValueToWrite(dell, new BiosRawSetting("Virtualization", "Disabled", "Foo"), "On"), "write: nothing the BIOS does not list");
            T.Equal(null, BiosSettingsMap.ValueToWrite(dell, new BiosRawSetting("Virtualization", "Disabled"), "On"), "write: no list, no value");
            T.Equal("Enabled", BiosSettingsMap.ValueToWrite(dell, raw, "enabled"), "write: a vendor value in any case");
            T.Equal(null, BiosSettingsMap.ValueToWrite(dell, raw, "Maybe"), "write: an unlisted vendor value");
            BiosMapEntry hp = BiosSettingsMap.For(Vendor.HP, BiosNames.WakeOnLan);
            T.Equal("Boot to Network", BiosSettingsMap.ValueToWrite(hp, new BiosRawSetting("Wake On LAN", "Disable", "Disable", "Follow Boot Order", "Boot to Network"), "On"), "write: HP Wake on LAN prefers Boot to Network");
            T.Check(BiosSettingsMap.Same(hp, "Follow Boot Order", "On"), "same: a vendor on value is On");
        }

        public static void TestResolveUsesFirstNameTheBiosHas()
        {
            BiosReadResult r = new BiosReadResult();
            r.Settings.Add(new BiosRawSetting("Virtualization Technology (VTX)", "Enable", "Enable", "Disable"));
            BiosRawSetting s = BiosSettingsMap.Resolve(BiosSettingsMap.For(Vendor.HP, BiosNames.Virtualization), r);
            T.Check(s != null && s.Name == "Virtualization Technology (VTX)", "resolve: the second name is found");
            T.Check(BiosSettingsMap.Resolve(BiosSettingsMap.For(Vendor.HP, BiosNames.VtD), r) == null, "resolve: a missing name is not supported");
            T.Check(BiosSettingsMap.Resolve(BiosSettingsMap.For(Vendor.Lenovo, BiosNames.TpmActivation), r) == null, "resolve: a row without names is not supported");
        }

        public static void TestLenovoParse()
        {
            BiosRawSetting s;
            T.Check(LenovoBiosProvider.ParseSetting("SecureBoot,Disable;[Optional:Disable,Enable]", out s), "lenovo parse: ok");
            T.Equal("SecureBoot", s.Name, "lenovo parse: name");
            T.Equal("Disable", s.Current, "lenovo parse: the value is cut at the semicolon");
            T.Equal("Disable,Enable", string.Join(",", s.Allowed.ToArray()), "lenovo parse: options");
            T.Check(LenovoBiosProvider.ParseSetting("VTdFeature,Enable;[Status:ShowOnly]", out s) && s.ReadOnly, "lenovo parse: show only is read only");
            T.Check(!LenovoBiosProvider.ParseSetting("", out s), "lenovo parse: empty");
            T.Check(!LenovoBiosProvider.ParseSetting("nocomma", out s), "lenovo parse: no comma");
            int n = 0;
            foreach (string line in Fixture("lenovo-currentsettings.txt").Split('\n'))
                if (LenovoBiosProvider.ParseSetting(line.Trim(), out s)) n++;
            T.Equal(6, n, "lenovo parse: the fixture");
        }

        // ---- policy ----

        public static void TestPolicyParsing()
        {
            T.Equal("On", Policy.ParseBiosValue("On"), "policy: On");
            T.Equal("On", Policy.ParseBiosValue(" enabled "), "policy: enabled is On");
            T.Equal("Off", Policy.ParseBiosValue("Disable"), "policy: Disable is Off");
            T.Equal("On", Policy.ParseBiosValue(1), "policy: DWORD 1 is On");
            T.Equal("Off", Policy.ParseBiosValue(0), "policy: DWORD 0 is Off");
            T.Equal(null, Policy.ParseBiosValue(5), "policy: another number is not configured");
            T.Equal(null, Policy.ParseBiosValue(""), "policy: empty is not configured");
            T.Equal(null, Policy.ParseBiosValue("   "), "policy: blank is not configured");
            T.Equal(null, Policy.ParseBiosValue(null), "policy: missing");
            T.Equal("Secure Connect", Policy.ParseBiosValue("Secure Connect"), "policy: a vendor value stays as written");
            T.Equal(null, Policy.ParseBiosValue(new string('x', 100)), "policy: a very long value is dropped");
        }

        public static void TestPolicyReading()
        {
            Func<string, object> old = Policy.BiosSource;
            try
            {
                Dictionary<string, object> v = new Dictionary<string, object>();
                Policy.BiosSource = delegate (string n) { object o; return v.TryGetValue(n, out o) ? o : null; };
                T.Check(!Policy.BiosSettingsEnforce, "policy: report only by default");
                T.Equal(0, Policy.BiosWantedAll().Count, "policy: nothing configured");
                v["BiosSettingsEnforce"] = 1;
                v["SecureBoot"] = "On";
                v["Virtualization"] = "";
                v["BootFromUsb"] = "Off";
                v["ThunderboltSecurity"] = "No Security";
                v["Unknown"] = "On";
                v["BiosPasswordFile"] = @"C:\ProgramData\x\bios.txt";
                T.Check(Policy.BiosSettingsEnforce, "policy: enforce 1");
                Dictionary<string, string> all = Policy.BiosWantedAll();
                T.Equal(3, all.Count, "policy: three configured, an empty and an unknown name are skipped");
                T.Equal("On", all["SecureBoot"], "policy: SecureBoot");
                T.Equal("No Security", all["ThunderboltSecurity"], "policy: vendor value");
                T.Equal(@"C:\ProgramData\x\bios.txt", Policy.BiosPasswordFile, "policy: password file");
                v["BiosSettingsEnforce"] = 0;
                T.Check(!Policy.BiosSettingsEnforce, "policy: enforce 0");
                v["BiosSettingsEnforce"] = 2;
                T.Check(!Policy.BiosSettingsEnforce, "policy: only 1 enforces");
                v["BiosPasswordFile"] = "  ";
                T.Equal(null, Policy.BiosPasswordFile, "policy: blank password file");
                Policy.BiosSource = delegate (string n) { throw new InvalidOperationException(); };
                T.Check(!Policy.BiosSettingsEnforce && Policy.BiosWantedAll().Count == 0, "policy: a registry failure means not configured");
            }
            finally { Policy.BiosSource = old; }
        }

        // ---- the password file ----

        sealed class FakeAcl : IBiosFileAcl
        {
            public string OwnerSid = "S-1-5-32-544";
            public List<string> ReaderSids = new List<string> { "S-1-5-18", "S-1-5-32-544" };
            public string Owner(string path) { return OwnerSid; }
            public List<string> Readers(string path) { return ReaderSids; }
        }

        public static void TestPasswordFile()
        {
            string problem;
            FakeAcl acl = new FakeAcl();
            Func<string, string> content = delegate (string p) { return "\uFEFFMy-Pass 1\r\nsecond line\r\n"; };
            T.Equal("My-Pass 1", BiosPasswordFile.Read(@"C:\x\pw.txt", true, acl, content, out problem), "pwfile: the first line, without the mark");
            T.Equal(null, problem, "pwfile: no problem");
            acl.OwnerSid = "S-1-5-21-1-2-3-1001";
            T.Equal(null, BiosPasswordFile.Read(@"C:\x\pw.txt", true, acl, content, out problem), "pwfile: a file owned by a user is not used");
            T.Check(problem != null && !problem.Contains("My-Pass"), "pwfile: the reason has no content");
            acl.OwnerSid = null;
            T.Equal(null, BiosPasswordFile.Read(@"C:\x\pw.txt", true, acl, content, out problem), "pwfile: a policy file with an unknown owner is not used");
            acl.OwnerSid = "S-1-5-18";
            acl.ReaderSids.Add("S-1-5-32-545");
            T.Equal(null, BiosPasswordFile.Read(@"C:\x\pw.txt", true, acl, content, out problem), "pwfile: readable by Users is not used");
            T.Check(problem.Contains("Users"), "pwfile: says why");
            T.Equal("My-Pass 1", BiosPasswordFile.Read(@"C:\x\pw.txt", false, acl, content, out problem), "pwfile: the wide read check is for the policy file only");
            acl.ReaderSids.Clear();
            acl.ReaderSids.Add("S-1-5-21-111-222-333-513");
            T.Equal(null, BiosPasswordFile.Read(@"C:\x\pw.txt", true, acl, content, out problem), "pwfile: readable by Domain Users is not used");
            acl.ReaderSids.Clear();
            acl.ReaderSids.Add("S-1-5-4");
            T.Equal(null, BiosPasswordFile.Read(@"C:\x\pw.txt", true, acl, content, out problem), "pwfile: readable by Interactive is not used");
            T.Check(!BiosPasswordFile.IsWide("S-1-5-21-111-222-333-512") && !BiosPasswordFile.IsWide("S-1-5-32-544"), "pwfile: Domain Admins and Administrators are fine");
            acl.ReaderSids.Clear();
            T.Equal(null, BiosPasswordFile.Read(@"C:\x\pw.bin", true, acl, content, out problem), "pwfile: .bin is not used");
            T.Equal(null, BiosPasswordFile.Read("", true, acl, content, out problem), "pwfile: no path");
            T.Equal(null, BiosPasswordFile.Read(@"C:\x\pw.txt", true, acl, delegate (string p) { return "\r\n  \r\n"; }, out problem), "pwfile: empty");
            T.Equal(null, BiosPasswordFile.Read(@"C:\x\pw.txt", true, acl, delegate (string p) { throw new FileNotFoundException("secret path"); }, out problem), "pwfile: missing");
            T.Check(problem.Contains("not found"), "pwfile: missing text");
            T.Equal(null, BiosPasswordFile.Read(@"C:\x\pw.txt", true, acl, delegate (string p) { throw new IOException("x"); }, out problem), "pwfile: unreadable");
        }
    }
}
