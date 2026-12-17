namespace PatchVice
{
    using System;
    using System.Collections.Generic;

    // BIOS settings of PatchVice 1.3: the raw values a vendor interface gives, the result codes, and the provider interface.
    // The policy, the compare and the plan (BiosSettingsEngine) work on these types and never see WMI.

    // One setting as the BIOS reports it.
    public sealed class BiosRawSetting
    {
        // The vendor's own name (case as the BIOS gives it; Lenovo names are case sensitive).
        public string Name;
        public string Current;
        public List<string> Allowed = new List<string>();
        public bool ReadOnly;
        // The BIOS says changing it can raise a physical presence prompt (HP RequiresPhysicalPresence).
        public bool NeedsPresence;

        public BiosRawSetting() { }

        public BiosRawSetting(string name, string current, params string[] allowed)
        {
            Name = name;
            Current = current;
            if (allowed != null) Allowed.AddRange(allowed);
        }
    }

    // What came back from a write, in the same words for every vendor.
    public enum BiosCode { Ok, Failed, Invalid, AccessDenied, NotSupported, Busy, Timeout, Unknown, ManagedBySureAdmin, Refused }

    public sealed class BiosApplyResult
    {
        public BiosCode Code;
        // Plain words, never with a password in them.
        public string Text;
        public bool Ok { get { return Code == BiosCode.Ok; } }

        public static BiosApplyResult Of(BiosCode code, string text)
        {
            BiosApplyResult r = new BiosApplyResult();
            r.Code = code;
            r.Text = text;
            return r;
        }
    }

    // The result of reading the BIOS of this PC.
    public sealed class BiosReadResult
    {
        public Vendor Vendor;
        public List<BiosRawSetting> Settings = new List<BiosRawSetting>();
        // The vendor interface is not there (old model, driver missing, virtual machine).
        public bool NotSupported;
        // HP Sure Admin is on: the settings can only be changed with its signed payloads.
        public bool ManagedBySureAdmin;
        // Null when it could not be read.
        public bool? AdminPasswordSet;
        // Plain words when the read failed; null when it worked.
        public string Error;
        public List<string> Warnings = new List<string>();

        public BiosRawSetting Find(string vendorName)
        {
            if (vendorName == null) return null;
            foreach (BiosRawSetting s in Settings)
                if (string.Equals(s.Name, vendorName, StringComparison.OrdinalIgnoreCase)) return s;
            return null;
        }
    }

    // One vendor. Read never throws for a missing interface (it says NotSupported); Apply writes one setting and never throws.
    // The password is only passed through, never kept, logged or put in a result text.
    public interface IBiosSettingsProvider
    {
        Vendor Vendor { get; }
        BiosReadResult Read();
        // vendorName and vendorValue are exactly as Read gave them. password may be null (the BIOS has none).
        BiosApplyResult Apply(string vendorName, string vendorValue, string password);
    }

    // Where this PC stands about starting from UEFI.
    public interface IBiosPlatform
    {
        // True: Windows started in UEFI mode. False: legacy BIOS mode. Null: not known.
        bool? BootedUefi();
    }

    // BitLocker of the system drive, as far as BIOS settings need it.
    public interface IBiosBitLocker
    {
        // True on, false off, null not known.
        bool? ProtectionOn();
        // Suspends protection for one restart. Null when done, else a plain sentence.
        string SuspendOneRestart();
        // Turns protection on again (when nothing was changed after all). Null when done.
        string Resume();
    }

    // Replaces a password in a text, so that no message can carry it.
    public static class BiosSecrets
    {
        public static string Scrub(string text, string password)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(password)) return text;
            return text.Replace(password, "****");
        }

        public static string Message(Exception ex, string password)
        {
            if (ex == null) return "";
            string m = ex.Message ?? ex.GetType().Name;
            return Scrub(m, password);
        }
    }

    // The WMI calls the providers need, so that tests give rows instead of a BIOS.
    public enum BiosWmiProblem { None, NamespaceMissing, ClassMissing, AccessDenied, Other }

    public sealed class BiosWmiException : Exception
    {
        public readonly BiosWmiProblem Problem;

        public BiosWmiException(BiosWmiProblem problem, string message) : base(message)
        {
            Problem = problem;
        }
    }

    public interface IBiosWmi
    {
        // The instances of a class as property bags. Throws BiosWmiException.
        List<Dictionary<string, object>> Query(string ns, string className);
        // Calls a method on the first instance of a class and returns the out parameters (and ReturnValue). Throws BiosWmiException.
        Dictionary<string, object> Call(string ns, string className, string method, Dictionary<string, object> args);
    }

    // Small helpers for WMI values.
    public static class BiosWmiValue
    {
        public static string Str(Dictionary<string, object> row, params string[] names)
        {
            foreach (string n in names)
            {
                object o = Get(row, n);
                if (o == null) continue;
                Array a = o as Array;
                if (a != null) { if (a.Length == 0) continue; o = a.GetValue(0); if (o == null) continue; }
                string s = Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture);
                if (s != null) return s;
            }
            return null;
        }

        public static List<string> List(Dictionary<string, object> row, string name)
        {
            List<string> l = new List<string>();
            object o = Get(row, name);
            Array a = o as Array;
            if (a != null) { foreach (object x in a) if (x != null) l.Add(Convert.ToString(x, System.Globalization.CultureInfo.InvariantCulture)); }
            else if (o != null && !(o is string)) l.Add(Convert.ToString(o, System.Globalization.CultureInfo.InvariantCulture));
            else if (o != null && ((string)o).Length > 0) l.Add((string)o);
            return l;
        }

        public static bool? Bool(Dictionary<string, object> row, params string[] names)
        {
            foreach (string n in names)
            {
                object o = Get(row, n);
                if (o == null) continue;
                if (o is bool) return (bool)o;
                try { return Convert.ToInt64(o, System.Globalization.CultureInfo.InvariantCulture) != 0; }
                catch (Exception) { string s = Convert.ToString(o); if (string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)) return true; if (string.Equals(s, "false", StringComparison.OrdinalIgnoreCase)) return false; }
            }
            return null;
        }

        public static long? Number(Dictionary<string, object> row, params string[] names)
        {
            foreach (string n in names)
            {
                object o = Get(row, n);
                if (o == null) continue;
                try { return Convert.ToInt64(o, System.Globalization.CultureInfo.InvariantCulture); }
                catch (Exception) { }
            }
            return null;
        }

        static object Get(Dictionary<string, object> row, string name)
        {
            if (row == null) return null;
            object o;
            if (row.TryGetValue(name, out o)) return o;
            foreach (KeyValuePair<string, object> kv in row)
                if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)) return kv.Value;
            return null;
        }
    }
}
