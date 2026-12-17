namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Text;

    // The three vendor providers. They talk to the vendors' WMI classes through IBiosWmi, in this process (never PowerShell), and
    // never put a password in a result, an exception text or a log line.

    public static class BiosProviderText
    {
        public static string ForCode(BiosCode c)
        {
            switch (c)
            {
                case BiosCode.Ok: return "Done.";
                case BiosCode.Failed: return "The BIOS could not make the change.";
                case BiosCode.Invalid: return "The BIOS did not accept that value.";
                case BiosCode.AccessDenied: return "The BIOS refused: the BIOS password is missing or wrong.";
                case BiosCode.NotSupported: return "This setting is not supported by this BIOS.";
                case BiosCode.Busy: return "The BIOS is busy. Try again later.";
                case BiosCode.Timeout: return "The BIOS did not answer in time.";
                case BiosCode.ManagedBySureAdmin: return "This BIOS is managed by Sure Admin, so PatchVice does not change it.";
                case BiosCode.Refused: return "PatchVice did not write this.";
            }
            return "The BIOS gave an answer that PatchVice does not know.";
        }

        public static BiosApplyResult Result(BiosCode c)
        {
            return BiosApplyResult.Of(c, ForCode(c));
        }

        public static void Problem(BiosReadResult r, BiosWmiException ex)
        {
            if (ex.Problem == BiosWmiProblem.NamespaceMissing || ex.Problem == BiosWmiProblem.ClassMissing) r.NotSupported = true;
            else if (ex.Problem == BiosWmiProblem.AccessDenied) r.Error = "Reading the BIOS settings needs administrator rights.";
            else r.Error = "The BIOS settings could not be read: " + ex.Message;
        }

        public static BiosApplyResult FromWmi(BiosWmiException ex, string password)
        {
            if (ex.Problem == BiosWmiProblem.AccessDenied) return Result(BiosCode.AccessDenied);
            if (ex.Problem == BiosWmiProblem.NamespaceMissing || ex.Problem == BiosWmiProblem.ClassMissing) return Result(BiosCode.NotSupported);
            return BiosApplyResult.Of(BiosCode.Failed, "The BIOS could not make the change: " + BiosSecrets.Scrub(ex.Message, password));
        }
    }

    // ---------------- Dell ----------------

    public sealed class DellBiosProvider : IBiosSettingsProvider
    {
        public const string AttrNs = @"root\dcim\sysman\biosattributes";
        public const string SecurityNs = @"root\dcim\sysman\wmisecurity";
        readonly IBiosWmi wmi;

        public DellBiosProvider(IBiosWmi wmi) { this.wmi = wmi; }

        public Vendor Vendor { get { return Vendor.Dell; } }

        public BiosReadResult Read()
        {
            BiosReadResult r = new BiosReadResult();
            r.Vendor = Vendor.Dell;
            List<Dictionary<string, object>> rows;
            try { rows = wmi.Query(AttrNs, "EnumerationAttribute"); }
            catch (BiosWmiException ex) { BiosProviderText.Problem(r, ex); return r; }
            foreach (Dictionary<string, object> row in rows)
            {
                string name = BiosWmiValue.Str(row, "AttributeName");
                if (string.IsNullOrEmpty(name)) continue;
                BiosRawSetting s = new BiosRawSetting();
                s.Name = name;
                s.Current = BiosWmiValue.Str(row, "CurrentValue");
                s.Allowed = BiosWmiValue.List(row, "PossibleValue");
                s.ReadOnly = BiosWmiValue.Bool(row, "IsReadOnly") == true;
                r.Settings.Add(s);
            }
            try
            {
                foreach (Dictionary<string, object> row in wmi.Query(SecurityNs, "PasswordObject"))
                {
                    if (!string.Equals(BiosWmiValue.Str(row, "NameId"), "Admin", StringComparison.OrdinalIgnoreCase)) continue;
                    bool? set = BiosWmiValue.Bool(row, "IsPasswordSet", "IsSet");
                    r.AdminPasswordSet = set;
                }
            }
            catch (BiosWmiException) { r.Warnings.Add("The BIOS password state could not be read."); }
            if (r.AdminPasswordSet.HasValue)
            {
                BiosRawSetting p = new BiosRawSetting(BiosSettingsMap.AdminPasswordRaw, r.AdminPasswordSet.Value ? "Yes" : "No", "Yes", "No");
                p.ReadOnly = true;
                r.Settings.Add(p);
            }
            return r;
        }

        public BiosApplyResult Apply(string vendorName, string vendorValue, string password)
        {
            if (string.IsNullOrEmpty(vendorName) || vendorValue == null) return BiosProviderText.Result(BiosCode.Invalid);
            Dictionary<string, object> a = new Dictionary<string, object>();
            byte[] handle = new byte[0];
            int type = 0;
            if (!string.IsNullOrEmpty(password)) { handle = Encoding.UTF8.GetBytes(password); type = 1; }
            a["SecType"] = (uint)type;
            a["SecHndCount"] = (uint)handle.Length;
            a["SecHandle"] = handle;
            a["AttributeName"] = vendorName;
            a["AttributeValue"] = vendorValue;
            try
            {
                Dictionary<string, object> o = wmi.Call(AttrNs, "BIOSAttributeInterface", "SetAttribute", a);
                long? code = BiosWmiValue.Number(o, "Status", "ReturnValue");
                return BiosProviderText.Result(Map(code));
            }
            catch (BiosWmiException ex) { return BiosProviderText.FromWmi(ex, password); }
        }

        // 0 ok, 1 failed, 2 invalid, 3 access denied, 4 not supported.
        public static BiosCode Map(long? code)
        {
            switch (code.HasValue ? code.Value : -1)
            {
                case 0: return BiosCode.Ok;
                case 1: return BiosCode.Failed;
                case 2: return BiosCode.Invalid;
                case 3: return BiosCode.AccessDenied;
                case 4: return BiosCode.NotSupported;
            }
            return BiosCode.Unknown;
        }
    }

    // ---------------- HP ----------------

    public sealed class HpBiosProvider : IBiosSettingsProvider
    {
        public const string Ns = @"root\HP\InstrumentedBIOS";
        static readonly string[] SureAdminNames = { "Enhanced BIOS Authentication Mode", "Sure Admin" };
        readonly IBiosWmi wmi;

        public HpBiosProvider(IBiosWmi wmi) { this.wmi = wmi; }

        public Vendor Vendor { get { return Vendor.HP; } }

        public BiosReadResult Read()
        {
            BiosReadResult r = new BiosReadResult();
            r.Vendor = Vendor.HP;
            List<Dictionary<string, object>> rows;
            try { rows = wmi.Query(Ns, "HP_BIOSEnumeration"); }
            catch (BiosWmiException ex) { BiosProviderText.Problem(r, ex); return r; }
            foreach (Dictionary<string, object> row in rows)
            {
                string name = BiosWmiValue.Str(row, "Name");
                if (string.IsNullOrEmpty(name)) continue;
                BiosRawSetting s = new BiosRawSetting();
                s.Name = name;
                s.Allowed = BiosWmiValue.List(row, "PossibleValues");
                s.Current = BiosWmiValue.Str(row, "Value");
                if (s.Current == null)
                {
                    long? idx = BiosWmiValue.Number(row, "CurrentValue");
                    if (idx.HasValue && idx.Value >= 0 && idx.Value < s.Allowed.Count) s.Current = s.Allowed[(int)idx.Value];
                }
                s.ReadOnly = BiosWmiValue.Bool(row, "IsReadOnly", "ReadOnly") == true;
                s.NeedsPresence = BiosWmiValue.Bool(row, "RequiresPhysicalPresence") == true;
                r.Settings.Add(s);
                if (IsSureAdmin(s)) r.ManagedBySureAdmin = true;
            }
            try
            {
                foreach (Dictionary<string, object> row in wmi.Query(Ns, "HP_BIOSOrderedList"))
                {
                    string name = BiosWmiValue.Str(row, "Name");
                    if (string.IsNullOrEmpty(name)) continue;
                    BiosRawSetting s = new BiosRawSetting();
                    s.Name = name;
                    s.Current = string.Join(" > ", BiosWmiValue.List(row, "Value").ToArray());
                    s.ReadOnly = true;
                    r.Settings.Add(s);
                }
            }
            catch (BiosWmiException) { }
            try
            {
                foreach (Dictionary<string, object> row in wmi.Query(Ns, "HP_BIOSPassword"))
                {
                    string name = BiosWmiValue.Str(row, "Name");
                    if (name == null || name.IndexOf("Setup", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    bool? set = BiosWmiValue.Bool(row, "IsSet");
                    if (set.HasValue) r.AdminPasswordSet = set;
                }
            }
            catch (BiosWmiException) { r.Warnings.Add("The BIOS password state could not be read."); }
            if (r.AdminPasswordSet.HasValue)
            {
                BiosRawSetting p = new BiosRawSetting(BiosSettingsMap.AdminPasswordRaw, r.AdminPasswordSet.Value ? "Yes" : "No", "Yes", "No");
                p.ReadOnly = true;
                r.Settings.Add(p);
            }
            return r;
        }

        static bool IsSureAdmin(BiosRawSetting s)
        {
            foreach (string n in SureAdminNames)
                if (string.Equals(s.Name, n, StringComparison.OrdinalIgnoreCase))
                {
                    string v = (s.Current ?? "").Trim();
                    return string.Equals(v, "Enable", StringComparison.OrdinalIgnoreCase) || string.Equals(v, "Enabled", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(v, "On", StringComparison.OrdinalIgnoreCase) || string.Equals(v, "True", StringComparison.OrdinalIgnoreCase);
                }
            return false;
        }

        public BiosApplyResult Apply(string vendorName, string vendorValue, string password)
        {
            if (string.IsNullOrEmpty(vendorName) || vendorValue == null) return BiosProviderText.Result(BiosCode.Invalid);
            // Sure Admin is checked again right before the write.
            try
            {
                BiosReadResult now = Read();
                if (now.ManagedBySureAdmin) return BiosProviderText.Result(BiosCode.ManagedBySureAdmin);
            }
            catch (Exception) { }
            Dictionary<string, object> a = new Dictionary<string, object>();
            a["Name"] = vendorName;
            a["Value"] = vendorValue;
            a["Password"] = string.IsNullOrEmpty(password) ? "" : "<utf-16/>" + password;
            try
            {
                Dictionary<string, object> o = wmi.Call(Ns, "HP_BIOSSettingInterface", "SetBIOSSetting", a);
                long? code = BiosWmiValue.Number(o, "Return", "ReturnValue");
                return BiosProviderText.Result(Map(code));
            }
            catch (BiosWmiException ex) { return BiosProviderText.FromWmi(ex, password); }
        }

        // 0 ok, 1 not supported, 2 unknown, 3 timeout, 4 failed, 5 invalid, 6 access denied.
        public static BiosCode Map(long? code)
        {
            switch (code.HasValue ? code.Value : -1)
            {
                case 0: return BiosCode.Ok;
                case 1: return BiosCode.NotSupported;
                case 2: return BiosCode.Unknown;
                case 3: return BiosCode.Timeout;
                case 4: return BiosCode.Failed;
                case 5: return BiosCode.Invalid;
                case 6: return BiosCode.AccessDenied;
            }
            return BiosCode.Unknown;
        }
    }

    // ---------------- Lenovo ----------------

    public sealed class LenovoBiosProvider : IBiosSettingsProvider
    {
        public const string Ns = @"root\wmi";
        readonly IBiosWmi wmi;

        public LenovoBiosProvider(IBiosWmi wmi) { this.wmi = wmi; }

        public Vendor Vendor { get { return Vendor.Lenovo; } }

        // "Item,Value;[Optional:a,b][Status:ShowOnly]": item, value, the options and the flags.
        public static bool ParseSetting(string text, out BiosRawSetting s)
        {
            s = null;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string head = text, tail = "";
            int cut = text.IndexOf(';');
            if (cut >= 0) { head = text.Substring(0, cut); tail = text.Substring(cut + 1); }
            int comma = head.IndexOf(',');
            if (comma <= 0) return false;
            s = new BiosRawSetting();
            s.Name = head.Substring(0, comma).Trim();
            s.Current = head.Substring(comma + 1).Trim();
            int opt = tail.IndexOf("[Optional:", StringComparison.OrdinalIgnoreCase);
            if (opt >= 0)
            {
                int end = tail.IndexOf(']', opt);
                string list = end > opt ? tail.Substring(opt + 10, end - opt - 10) : tail.Substring(opt + 10);
                foreach (string x in list.Split(',')) if (x.Trim().Length > 0) s.Allowed.Add(x.Trim());
            }
            if (tail.IndexOf("[Status:ShowOnly]", StringComparison.OrdinalIgnoreCase) >= 0 || tail.IndexOf("[Status:Hide]", StringComparison.OrdinalIgnoreCase) >= 0) s.ReadOnly = true;
            return s.Name.Length > 0;
        }

        public BiosReadResult Read()
        {
            BiosReadResult r = new BiosReadResult();
            r.Vendor = Vendor.Lenovo;
            List<Dictionary<string, object>> rows;
            try { rows = wmi.Query(Ns, "Lenovo_BiosSetting"); }
            catch (BiosWmiException ex) { BiosProviderText.Problem(r, ex); return r; }
            List<string> wanted = BiosSettingsMap.VendorNames(Vendor.Lenovo);
            foreach (Dictionary<string, object> row in rows)
            {
                BiosRawSetting s;
                if (!ParseSetting(BiosWmiValue.Str(row, "CurrentSetting"), out s)) continue;
                if (wanted.Contains(s.Name))
                {
                    // The allowed values come from Lenovo_GetBiosSelections; the Optional list of the setting is the fallback.
                    try
                    {
                        Dictionary<string, object> a = new Dictionary<string, object>();
                        a["parameter"] = s.Name;
                        Dictionary<string, object> o = wmi.Call(Ns, "Lenovo_GetBiosSelections", "GetBiosSelections", a);
                        string sel = BiosWmiValue.Str(o, "Selections", "return", "ReturnValue");
                        if (!string.IsNullOrWhiteSpace(sel))
                        {
                            List<string> l = new List<string>();
                            foreach (string x in sel.Split(',')) if (x.Trim().Length > 0) l.Add(x.Trim());
                            if (l.Count > 0) s.Allowed = l;
                        }
                    }
                    catch (BiosWmiException) { }
                }
                r.Settings.Add(s);
            }
            try
            {
                foreach (Dictionary<string, object> row in wmi.Query(Ns, "Lenovo_BiosPasswordSettings"))
                {
                    long? st = BiosWmiValue.Number(row, "PasswordState");
                    // Bit 2: supervisor password; bit 64: system management password.
                    if (st.HasValue) r.AdminPasswordSet = (st.Value & 2) != 0 || (st.Value & 64) != 0;
                    break;
                }
            }
            catch (BiosWmiException) { r.Warnings.Add("The BIOS password state could not be read."); }
            if (r.AdminPasswordSet.HasValue)
            {
                BiosRawSetting p = new BiosRawSetting(BiosSettingsMap.AdminPasswordRaw, r.AdminPasswordSet.Value ? "Yes" : "No", "Yes", "No");
                p.ReadOnly = true;
                r.Settings.Add(p);
            }
            return r;
        }

        bool HasOpcodeInterface()
        {
            try { return wmi.Query(Ns, "Lenovo_WmiOpcodeInterface").Count > 0; }
            catch (BiosWmiException) { return false; }
        }

        static BiosCode MapText(string t)
        {
            string s = (t ?? "").Trim();
            if (string.Equals(s, "Success", StringComparison.OrdinalIgnoreCase)) return BiosCode.Ok;
            if (string.Equals(s, "Not Supported", StringComparison.OrdinalIgnoreCase)) return BiosCode.NotSupported;
            if (string.Equals(s, "Invalid Parameter", StringComparison.OrdinalIgnoreCase)) return BiosCode.Invalid;
            if (string.Equals(s, "Access Denied", StringComparison.OrdinalIgnoreCase)) return BiosCode.AccessDenied;
            if (string.Equals(s, "System Busy", StringComparison.OrdinalIgnoreCase)) return BiosCode.Busy;
            return BiosCode.Unknown;
        }

        public static BiosCode Map(string text) { return MapText(text); }

        string Call(string cls, string method, string parameter)
        {
            Dictionary<string, object> a = new Dictionary<string, object>();
            a["parameter"] = parameter;
            Dictionary<string, object> o = wmi.Call(Ns, cls, method, a);
            return BiosWmiValue.Str(o, "return", "ReturnValue");
        }

        public BiosApplyResult Apply(string vendorName, string vendorValue, string password)
        {
            if (string.IsNullOrEmpty(vendorName) || vendorValue == null) return BiosProviderText.Result(BiosCode.Invalid);
            if (vendorName.IndexOfAny(new char[] { ',', ';' }) >= 0 || vendorValue.IndexOfAny(new char[] { ',', ';' }) >= 0) return BiosProviderText.Result(BiosCode.Invalid);
            bool hasPw = !string.IsNullOrEmpty(password);
            try
            {
                if (HasOpcodeInterface())
                {
                    // 2020 and newer: log in with the opcode, then set and save without a password in the strings.
                    if (hasPw)
                    {
                        BiosCode login = MapText(Call("Lenovo_WmiOpcodeInterface", "WmiOpcodeInterface", "WmiOpcodePasswordAdmin:" + password));
                        if (login != BiosCode.Ok) return BiosProviderText.Result(login == BiosCode.Unknown ? BiosCode.AccessDenied : login);
                    }
                    BiosCode set = MapText(Call("Lenovo_SetBiosSetting", "SetBiosSetting", vendorName + "," + vendorValue));
                    if (set != BiosCode.Ok) return BiosProviderText.Result(set);
                    return BiosProviderText.Result(MapText(Call("Lenovo_SaveBiosSettings", "SaveBiosSettings", "")));
                }
                // The old form: the password goes inside the string, with its encoding and keyboard.
                if (hasPw && password.IndexOfAny(new char[] { ',', ';' }) >= 0) return BiosApplyResult.Of(BiosCode.Invalid, "This BIOS cannot take a password with a comma or a semicolon.");
                string tail = hasPw ? "," + password + ",ascii,us" : "";
                BiosCode set2 = MapText(Call("Lenovo_SetBiosSetting", "SetBiosSetting", vendorName + "," + vendorValue + tail));
                if (set2 != BiosCode.Ok) return BiosProviderText.Result(set2);
                return BiosProviderText.Result(MapText(Call("Lenovo_SaveBiosSettings", "SaveBiosSettings", hasPw ? password + ",ascii,us" : "")));
            }
            catch (BiosWmiException ex) { return BiosProviderText.FromWmi(ex, password); }
        }
    }
}
