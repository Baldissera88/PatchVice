namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Text;

    public static class BiosSettingsProviderTests
    {
        static readonly string DellNs = DellBiosProvider.AttrNs;

        // "Name|Current|A,B|readonly" lines from a fixture.
        static void AddEnum(FakeBiosWmi w, string ns, string cls, string nameProp, string valueProp, string allowedProp, string roProp, string fixture, bool dellArrays)
        {
            foreach (string raw in BiosSettingsMapTests.Fixture(fixture).Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                string[] p = line.Split('|');
                object cur = dellArrays ? (object)new string[] { p[1] } : p[1];
                w.Add(ns, cls, FakeBiosWmi.Row(nameProp, p[0], valueProp, cur, allowedProp, p[2].Split(','), roProp, p[3] == "1"));
            }
        }

        static FakeBiosWmi DellWmi()
        {
            FakeBiosWmi w = new FakeBiosWmi();
            AddEnum(w, DellNs, "EnumerationAttribute", "AttributeName", "CurrentValue", "PossibleValue", "IsReadOnly", "dell-enumeration.txt", true);
            w.Add(DellBiosProvider.SecurityNs, "PasswordObject", FakeBiosWmi.Row("NameId", "Admin", "IsPasswordSet", true));
            w.Add(DellBiosProvider.SecurityNs, "PasswordObject", FakeBiosWmi.Row("NameId", "System", "IsPasswordSet", false));
            return w;
        }

        public static void TestDellRead()
        {
            BiosReadResult r = new DellBiosProvider(DellWmi()).Read();
            T.Check(r.Error == null && !r.NotSupported, "dell read: ok");
            BiosRawSetting sb = r.Find("SecureBoot");
            T.Equal("Disabled", sb.Current, "dell read: current value from the array");
            T.Equal("Enabled,Disabled", string.Join(",", sb.Allowed.ToArray()), "dell read: possible values");
            T.Check(r.Find("UsbBootSupport").ReadOnly, "dell read: read only flag");
            T.Check(r.AdminPasswordSet == true, "dell read: the admin password is set");
            T.Equal("Yes", r.Find(BiosSettingsMap.AdminPasswordRaw).Current, "dell read: pseudo setting");
        }

        public static void TestDellNotSupported()
        {
            FakeBiosWmi w = new FakeBiosWmi();
            w.MissingNamespaces.Add(DellNs);
            BiosReadResult r = new DellBiosProvider(w).Read();
            T.Check(r.NotSupported && r.Error == null, "dell: an absent namespace is not supported");
            w = new FakeBiosWmi();
            w.FailAll = BiosWmiProblem.AccessDenied;
            r = new DellBiosProvider(w).Read();
            T.Check(!r.NotSupported && r.Error != null && r.Error.Contains("administrator"), "dell: access denied is an error: " + r.Error);
            BiosApplyResult a = new DellBiosProvider(new FakeBiosWmi { MissingNamespaces = { DellNs } }).Apply("SecureBoot", "Enabled", null);
            T.Equal(BiosCode.NotSupported, a.Code, "dell apply: absent namespace is not supported");
        }

        public static void TestDellApplyPasswordAndCodes()
        {
            FakeBiosWmi w = DellWmi();
            w.OnCall = delegate (string c, string m, Dictionary<string, object> a) { return FakeBiosWmi.Row("Status", 0u); };
            DellBiosProvider p = new DellBiosProvider(w);
            BiosApplyResult r = p.Apply("Virtualization", "Enabled", "pass");
            T.Equal(BiosCode.Ok, r.Code, "dell apply: ok");
            T.Equal("BIOSAttributeInterface.SetAttribute", w.Calls[0], "dell apply: the method");
            T.Equal(1u, w.LastArgs["SecType"], "dell apply: SecType 1 with a password");
            T.Equal(4u, w.LastArgs["SecHndCount"], "dell apply: the handle length");
            T.Equal("pass", Encoding.UTF8.GetString((byte[])w.LastArgs["SecHandle"]), "dell apply: the handle holds the password bytes");
            T.Equal("Virtualization", w.LastArgs["AttributeName"], "dell apply: name");
            T.Equal("Enabled", w.LastArgs["AttributeValue"], "dell apply: value");
            p.Apply("Virtualization", "Enabled", null);
            T.Equal(0u, w.LastArgs["SecType"], "dell apply: SecType 0 without a password");
            T.Equal(0u, w.LastArgs["SecHndCount"], "dell apply: no handle");
            BiosCode[] expect = { BiosCode.Ok, BiosCode.Failed, BiosCode.Invalid, BiosCode.AccessDenied, BiosCode.NotSupported, BiosCode.Unknown };
            for (int i = 0; i < expect.Length; i++)
            {
                int code = i;
                w.OnCall = delegate (string c, string m, Dictionary<string, object> a) { return FakeBiosWmi.Row("Status", (uint)code); };
                T.Equal(expect[i], p.Apply("Virtualization", "Enabled", null).Code, "dell apply: return code " + i);
            }
            w.OnCall = delegate (string c, string m, Dictionary<string, object> a) { return FakeBiosWmi.Row("ReturnValue", 0); };
            T.Equal(BiosCode.Ok, p.Apply("Virtualization", "Enabled", null).Code, "dell apply: ReturnValue is read when there is no Status");
        }

        static FakeBiosWmi HpWmi(bool sureAdmin)
        {
            FakeBiosWmi w = new FakeBiosWmi();
            AddEnum(w, HpBiosProvider.Ns, "HP_BIOSEnumeration", "Name", "Value", "PossibleValues", "IsReadOnly", "hp-enumeration.txt", false);
            if (sureAdmin)
            {
                foreach (Dictionary<string, object> row in w.Rows[HpBiosProvider.Ns + "|HP_BIOSEnumeration"])
                    if ((string)row["Name"] == "Enhanced BIOS Authentication Mode") row["Value"] = "Enable";
            }
            w.Add(HpBiosProvider.Ns, "HP_BIOSOrderedList", FakeBiosWmi.Row("Name", "UEFI Boot Order", "Value", new string[] { "USB", "NVMe" }));
            w.Add(HpBiosProvider.Ns, "HP_BIOSPassword", FakeBiosWmi.Row("Name", "Setup Password", "IsSet", 1u));
            return w;
        }

        public static void TestHpRead()
        {
            BiosReadResult r = new HpBiosProvider(HpWmi(false)).Read();
            T.Check(r.Error == null && !r.NotSupported && !r.ManagedBySureAdmin, "hp read: ok, no Sure Admin");
            T.Equal("Disable", r.Find("Secure Boot").Current, "hp read: value");
            T.Equal("USB > NVMe", r.Find("UEFI Boot Order").Current, "hp read: boot order");
            T.Check(r.Find("UEFI Boot Order").ReadOnly, "hp read: boot order is read only");
            T.Check(r.AdminPasswordSet == true, "hp read: setup password is set");
            // The enumeration can give the index instead of the value.
            FakeBiosWmi w = new FakeBiosWmi();
            w.Add(HpBiosProvider.Ns, "HP_BIOSEnumeration", FakeBiosWmi.Row("Name", "Secure Boot", "PossibleValues", new string[] { "Enable", "Disable" }, "CurrentValue", 1));
            T.Equal("Disable", new HpBiosProvider(w).Read().Find("Secure Boot").Current, "hp read: current by index");
        }

        public static void TestHpNotSupported()
        {
            FakeBiosWmi w = new FakeBiosWmi();
            w.MissingNamespaces.Add(HpBiosProvider.Ns);
            T.Check(new HpBiosProvider(w).Read().NotSupported, "hp: absent namespace is not supported");
        }

        public static void TestHpSureAdmin()
        {
            FakeBiosWmi w = HpWmi(true);
            HpBiosProvider p = new HpBiosProvider(w);
            BiosReadResult r = p.Read();
            T.Check(r.ManagedBySureAdmin, "hp sure admin: detected");
            BiosApplyResult a = p.Apply("Secure Boot", "Enable", "pw");
            T.Equal(BiosCode.ManagedBySureAdmin, a.Code, "hp sure admin: refused");
            T.Check(a.Text.Contains("Sure Admin"), "hp sure admin: text");
            T.Equal(0, w.Calls.Count, "hp sure admin: no write was tried");
            List<BiosSettingState> l = BiosSettingsEngine.Compare(r, Vendor.HP, BiosKit.Want(BiosNames.SecureBoot, "On"), BiosKit.Ctx(true, true));
            T.Equal(BiosSettingStatus.Refused, BiosKit.State(l, BiosNames.SecureBoot).Status, "hp sure admin: the engine refuses");
        }

        public static void TestHpApplyPasswordAndCodes()
        {
            FakeBiosWmi w = HpWmi(false);
            w.OnCall = delegate (string c, string m, Dictionary<string, object> a) { return FakeBiosWmi.Row("Return", 0u); };
            HpBiosProvider p = new HpBiosProvider(w);
            BiosApplyResult r = p.Apply("Virtualization Technology (VTx)", "Enable", "pw1");
            T.Equal(BiosCode.Ok, r.Code, "hp apply: ok");
            T.Equal("HP_BIOSSettingInterface.SetBIOSSetting", w.Calls[0], "hp apply: method");
            T.Equal("<utf-16/>pw1", w.LastArgs["Password"], "hp apply: the password with the utf-16 tag");
            T.Equal("Virtualization Technology (VTx)", w.LastArgs["Name"], "hp apply: name");
            p.Apply("Secure Boot", "Enable", null);
            T.Equal("", w.LastArgs["Password"], "hp apply: no password is an empty string");
            BiosCode[] expect = { BiosCode.Ok, BiosCode.NotSupported, BiosCode.Unknown, BiosCode.Timeout, BiosCode.Failed, BiosCode.Invalid, BiosCode.AccessDenied, BiosCode.Unknown };
            for (int i = 0; i < expect.Length; i++)
            {
                uint code = (uint)i;
                w.OnCall = delegate (string c, string m, Dictionary<string, object> a) { return FakeBiosWmi.Row("Return", code); };
                T.Equal(expect[i], p.Apply("Secure Boot", "Enable", null).Code, "hp apply: return code " + i);
            }
        }

        static FakeBiosWmi LenovoWmi(bool opcode, uint passwordState)
        {
            FakeBiosWmi w = new FakeBiosWmi();
            foreach (string line in BiosSettingsMapTests.Fixture("lenovo-currentsettings.txt").Split('\n'))
                if (line.Trim().Length > 0) w.Add("root\\wmi", "Lenovo_BiosSetting", FakeBiosWmi.Row("CurrentSetting", line.Trim()));
            w.Add("root\\wmi", "Lenovo_BiosPasswordSettings", FakeBiosWmi.Row("PasswordState", passwordState));
            if (opcode) w.Add("root\\wmi", "Lenovo_WmiOpcodeInterface", FakeBiosWmi.Row("InstanceName", "x"));
            w.OnCall = delegate (string c, string m, Dictionary<string, object> a)
            {
                if (m == "GetBiosSelections") return FakeBiosWmi.Row("Selections", (string)a["parameter"] == "WakeOnLAN" ? "Disable,ACOnly,ACandBattery" : "Disable,Enable");
                return FakeBiosWmi.Row("return", "Success");
            };
            return w;
        }

        public static void TestLenovoRead()
        {
            BiosReadResult r = new LenovoBiosProvider(LenovoWmi(true, 2)).Read();
            T.Check(r.Error == null && !r.NotSupported, "lenovo read: ok");
            T.Equal("Disable", r.Find("SecureBoot").Current, "lenovo read: value");
            T.Equal("Disable,ACOnly,ACandBattery", string.Join(",", r.Find("WakeOnLAN").Allowed.ToArray()), "lenovo read: allowed values from GetBiosSelections");
            T.Check(r.Find("VTdFeature").ReadOnly, "lenovo read: show only is read only");
            T.Check(r.AdminPasswordSet == true, "lenovo read: supervisor password bit");
            r = new LenovoBiosProvider(LenovoWmi(true, 0)).Read();
            T.Check(r.AdminPasswordSet == false, "lenovo read: no password");
            FakeBiosWmi w = new FakeBiosWmi();
            w.MissingNamespaces.Add("root\\wmi");
            T.Check(new LenovoBiosProvider(w).Read().NotSupported, "lenovo: no namespace is not supported");
        }

        public static void TestLenovoApplyNewForm()
        {
            FakeBiosWmi w = LenovoWmi(true, 2);
            List<string> sent = new List<string>();
            Func<string, string, Dictionary<string, object>, Dictionary<string, object>> inner = w.OnCall;
            w.OnCall = delegate (string c, string m, Dictionary<string, object> a) { sent.Add(m + "(" + a["parameter"] + ")"); return inner(c, m, a); };
            BiosApplyResult r = new LenovoBiosProvider(w).Apply("SecureBoot", "Enable", "pw");
            T.Equal(BiosCode.Ok, r.Code, "lenovo new: ok");
            T.Equal("WmiOpcodeInterface(WmiOpcodePasswordAdmin:pw)|SetBiosSetting(SecureBoot,Enable)|SaveBiosSettings()", string.Join("|", sent.ToArray()), "lenovo new: opcode login, then set and save without the password");
            sent.Clear();
            new LenovoBiosProvider(w).Apply("SecureBoot", "Enable", null);
            T.Equal("SetBiosSetting(SecureBoot,Enable)|SaveBiosSettings()", string.Join("|", sent.ToArray()), "lenovo new: no password, no login");
        }

        public static void TestLenovoApplyOldForm()
        {
            FakeBiosWmi w = LenovoWmi(false, 2);
            List<string> sent = new List<string>();
            Func<string, string, Dictionary<string, object>, Dictionary<string, object>> inner = w.OnCall;
            w.OnCall = delegate (string c, string m, Dictionary<string, object> a) { sent.Add(m + "(" + a["parameter"] + ")"); return inner(c, m, a); };
            BiosApplyResult r = new LenovoBiosProvider(w).Apply("SecureBoot", "Enable", "pw");
            T.Equal(BiosCode.Ok, r.Code, "lenovo old: ok");
            T.Equal("SetBiosSetting(SecureBoot,Enable,pw,ascii,us)|SaveBiosSettings(pw,ascii,us)", string.Join("|", sent.ToArray()), "lenovo old: the password inside the strings");
            sent.Clear();
            new LenovoBiosProvider(w).Apply("SecureBoot", "Enable", null);
            T.Equal("SetBiosSetting(SecureBoot,Enable)|SaveBiosSettings()", string.Join("|", sent.ToArray()), "lenovo old: no password");
            sent.Clear();
            T.Equal(BiosCode.Invalid, new LenovoBiosProvider(w).Apply("SecureBoot", "Enable", "a,b").Code, "lenovo old: a comma in the password cannot be passed");
            T.Equal(0, sent.Count, "lenovo old: and nothing is sent");
            T.Equal(BiosCode.Invalid, new LenovoBiosProvider(w).Apply("Secure,Boot", "Enable", null).Code, "lenovo: a comma in a name is refused");
        }

        public static void TestLenovoResultStrings()
        {
            T.Equal(BiosCode.Ok, LenovoBiosProvider.Map("Success"), "lenovo result: Success");
            T.Equal(BiosCode.NotSupported, LenovoBiosProvider.Map("Not Supported"), "lenovo result: Not Supported");
            T.Equal(BiosCode.Invalid, LenovoBiosProvider.Map("Invalid Parameter"), "lenovo result: Invalid Parameter");
            T.Equal(BiosCode.AccessDenied, LenovoBiosProvider.Map("Access Denied"), "lenovo result: Access Denied");
            T.Equal(BiosCode.Busy, LenovoBiosProvider.Map("System Busy"), "lenovo result: System Busy");
            T.Equal(BiosCode.Unknown, LenovoBiosProvider.Map("Whatever"), "lenovo result: unknown text");
            // A wrong password: the login fails and nothing is set.
            FakeBiosWmi w = LenovoWmi(true, 2);
            List<string> sent = new List<string>();
            w.OnCall = delegate (string c, string m, Dictionary<string, object> a) { sent.Add(m); return FakeBiosWmi.Row("return", m == "WmiOpcodeInterface" ? "Access Denied" : "Success"); };
            BiosApplyResult r = new LenovoBiosProvider(w).Apply("SecureBoot", "Enable", "bad");
            T.Equal(BiosCode.AccessDenied, r.Code, "lenovo login: access denied");
            T.Equal("WmiOpcodeInterface", string.Join("|", sent.ToArray()), "lenovo login: nothing is set after a failed login");
            // The set works but the save is busy.
            w.OnCall = delegate (string c, string m, Dictionary<string, object> a) { return FakeBiosWmi.Row("return", m == "SaveBiosSettings" ? "System Busy" : "Success"); };
            T.Equal(BiosCode.Busy, new LenovoBiosProvider(w).Apply("SecureBoot", "Enable", null).Code, "lenovo save: busy is reported");
        }

        public static void TestPasswordNeverInWmiErrors()
        {
            const string pw = "Hunter2-secret";
            foreach (IBiosSettingsProvider p in new IBiosSettingsProvider[] {
                new DellBiosProvider(new FakeBiosWmi { ThrowOnCall = "the call with " + pw + " failed" }),
                new HpBiosProvider(new FakeBiosWmi { ThrowOnCall = "the call with <utf-16/>" + pw + " failed" }),
                new LenovoBiosProvider(new FakeBiosWmi { ThrowOnCall = "SetBiosSetting(a,b," + pw + ",ascii,us) failed" }) })
            {
                BiosApplyResult r = p.Apply("SecureBoot", "Enabled", pw);
                T.Check(r.Text != null && !r.Text.Contains(pw), "secrets: " + p.Vendor + " error text has no password: " + r.Text);
                T.Check(!r.Ok, "secrets: " + p.Vendor + " failed");
            }
        }

        public static void TestProviderFactory()
        {
            T.Check(BiosSettingsService.DefaultProvider(Vendor.Dell) is DellBiosProvider, "factory: Dell");
            T.Check(BiosSettingsService.DefaultProvider(Vendor.HP) is HpBiosProvider, "factory: HP");
            T.Check(BiosSettingsService.DefaultProvider(Vendor.Lenovo) is LenovoBiosProvider, "factory: Lenovo");
            T.Check(BiosSettingsService.DefaultProvider(Vendor.Unknown) == null, "factory: unknown");
            T.Equal(true, BiosPlatform.FromType(2), "platform: 2 is UEFI");
            T.Equal(false, BiosPlatform.FromType(1), "platform: 1 is legacy");
            T.Equal(null, BiosPlatform.FromType(0), "platform: 0 is not known");
        }
    }
}
