namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Xml;

    public enum RuleValue { True, False, Unsupported }

    // The answer of one Lenovo rule: true, false, or "PatchVice cannot tell", with the reason in plain words.
    public sealed class RuleResult
    {
        public RuleValue Value;
        public string Explanation;
        // True when the rule is false because this PC has no such device at all (not because something is not installed).
        public bool NoDevice;

        public RuleResult(RuleValue value, string explanation)
        {
            Value = value;
            Explanation = explanation ?? "";
        }
    }

    // Evaluates the <DetectInstall> and <Dependencies> rules of a Lenovo package XML against this PC, the way
    // Lenovo System Update and the LSUClient module do. A container that is not And/Not counts as Or of its children.
    // Anything PatchVice cannot check is Unsupported, never a guess. Vendor detection programs are not run.
    public static class LenovoRules
    {
        public static RuleResult Evaluate(string xml, DeviceInfo device, IDeviceProbe probe)
        {
            return Evaluate(xml, device, probe, null);
        }

        // 1.4 D: ext runs the detection program of an _ExternalDetection (null: it is not run).
        public static RuleResult Evaluate(string xml, DeviceInfo device, IDeviceProbe probe, IExternalDetector ext)
        {
            if (string.IsNullOrEmpty(xml)) return new RuleResult(RuleValue.Unsupported, "No rule given.");
            try
            {
                XmlDocument doc = new XmlDocument();
                doc.XmlResolver = null;
                doc.LoadXml(xml);
                return Evaluate(doc.DocumentElement, device, probe, ext);
            }
            catch (XmlException)
            {
                return new RuleResult(RuleValue.Unsupported, "The rule in the catalog could not be read.");
            }
        }

        public static RuleResult Evaluate(XmlElement root, DeviceInfo device, IDeviceProbe probe)
        {
            return Evaluate(root, device, probe, null);
        }

        public static RuleResult Evaluate(XmlElement root, DeviceInfo device, IDeviceProbe probe, IExternalDetector ext)
        {
            if (root == null) return new RuleResult(RuleValue.Unsupported, "No rule given.");
            Ctx c = new Ctx();
            c.External = ext;
            c.Device = device ?? new DeviceInfo();
            c.Probe = probe;
            try { return c.Eval(root); }
            catch (Exception ex)
            {
                if (ex is OutOfMemoryException) throw;
                return new RuleResult(RuleValue.Unsupported, "A rule could not be checked on this PC.");
            }
        }

        // The hardware ids that a rule names (_Driver HardwareID and _PnPID), upper case, without those under a Not.
        public static List<string> HardwareIds(XmlElement root)
        {
            List<string> ids = new List<string>();
            if (root != null) CollectIds(root, ids);
            return ids;
        }

        static void CollectIds(XmlElement e, List<string> ids)
        {
            string n = e.LocalName.ToLowerInvariant();
            if (n == "not") return;
            if (n == "_driver")
            {
                foreach (string id in Ctx.IdsOf(e, "HardwareID")) AddId(ids, id);
                return;
            }
            if (n == "_firmware")
            {
                foreach (XmlNode ch in e.ChildNodes)
                {
                    XmlElement ce = ch as XmlElement;
                    if (ce != null && (ce.LocalName.Equals("HardwareIDs", StringComparison.OrdinalIgnoreCase) || ce.LocalName.Equals("HardwareID", StringComparison.OrdinalIgnoreCase)))
                        foreach (string id in Regex.Split(ce.InnerText, @"[\s;]+")) if (id.Length > 0) AddId(ids, id);
                }
                return;
            }
            if (n == "_pnpid")
            {
                foreach (string id in Ctx.IdsOf(e, "HardwareID")) AddId(ids, id);
                return;
            }
            foreach (XmlNode ch in e.ChildNodes)
            {
                XmlElement ce = ch as XmlElement;
                if (ce != null) CollectIds(ce, ids);
            }
        }

        static void AddId(List<string> ids, string id)
        {
            string u = id.Trim().ToUpperInvariant();
            if (u.Length > 0 && !ids.Contains(u)) ids.Add(u);
        }

        // The version of the first _Driver rule that has one, without ^ (what the package installs), or null.
        public static string DriverVersion(XmlElement root)
        {
            if (root == null) return null;
            if (root.LocalName.Equals("_Driver", StringComparison.OrdinalIgnoreCase))
            {
                string v = Ctx.FirstText(root, "Version");
                if (!string.IsNullOrEmpty(v)) { v = v.Replace("^", "").Trim(); if (v.Length > 0) return v; }
                return null;
            }
            if (root.LocalName.Equals("Not", StringComparison.OrdinalIgnoreCase)) return null;
            foreach (XmlNode ch in root.ChildNodes)
            {
                XmlElement ce = ch as XmlElement;
                if (ce == null) continue;
                string r = DriverVersion(ce);
                if (r != null) return r;
            }
            return null;
        }

        // 1.4 D: what to tell about a package with an empty DetectInstall.
        public const string NoCheckNote = " Lenovo System Update has nothing to test either: it offers such a package whenever its conditions fit the PC. PatchVice cannot tell whether it is installed, so it shows \"Can't check\" and never installs it on its own.";

        // Words for a version rule: "^1.2" -> "1.2 or older", "1.2^" -> "1.2 or newer", "1.2" -> "exactly 1.2".
        public static string DescribeSpec(string spec)
        {
            string s = (spec ?? "").Trim();
            int mid = s.IndexOf('^');
            if (mid > 0 && mid < s.Length - 1 && s.IndexOf('^', mid + 1) < 0) return s.Substring(0, mid).Trim() + " or newer, and " + s.Substring(mid + 1).Trim() + " or older";
            if (s.StartsWith("^")) return s.Substring(1).Trim() + " or older";
            if (s.EndsWith("^")) return s.Substring(0, s.Length - 1).Trim() + " or newer";
            return "exactly " + s;
        }

        // Words for a date rule: a plain date means that day or newer.
        public static string DescribeDate(string spec)
        {
            string s = (spec ?? "").Trim();
            if (s.IndexOf('^') < 0) return s + " or newer";
            return DescribeSpec(s);
        }

        sealed class Ctx
        {
            public DeviceInfo Device;
            public IDeviceProbe Probe;
            public IExternalDetector External;

            public RuleResult Eval(XmlElement e)
            {
                string n = e.LocalName.ToLowerInvariant();
                switch (n)
                {
                    case "and": return And(Kids(e));
                    case "or": return Or(Kids(e));
                    case "not": return Not(Kids(e));
                    case "_bios": return Bios(e);
                    case "_embeddedcontrollerversion": return Ec(e);
                    case "_driver": return Driver(e);
                    case "_pnpid": return PnP(e);
                    case "_os": return Os(e);
                    case "_oslang": return OsLang(e);
                    case "_cpuaddresswidth": return Width(e);
                    case "_fileexists": return FileExists(e);
                    case "_fileversion": return FileVersion(e);
                    case "_registrykey": return RegKey(e);
                    case "_registrykeyvalue": return RegValue(e);
                    case "_windowsbuildversion": return BuildVersion(e);
                    case "_firmware": return Firmware(e);
                    case "_externaldetection": return External_(e); // 1.4 D
                }
                List<XmlElement> kids = Kids(e);
                if (kids.Count > 0 && !n.StartsWith("_")) return Or(kids);
                if (kids.Count == 0 && n == "detectinstall") return new RuleResult(RuleValue.Unsupported, "Lenovo gives no install check for this package." + NoCheckNote);
                if (kids.Count == 0 && n == "dependencies") return new RuleResult(RuleValue.Unsupported, "Lenovo gives no conditions for this package.");
                return new RuleResult(RuleValue.Unsupported, "A check named " + e.LocalName + " is not known to PatchVice.");
            }

            // 1.4 D: Lenovo's own detection program, run (safely) only when a detector is given.
            RuleResult External_(XmlElement e)
            {
                if (External == null)
                    return new RuleResult(RuleValue.Unsupported, "Lenovo uses its own detection program here, and PatchVice does not run vendor programs.");
                string cmd = FirstText(e, "Command");
                if (cmd == null && e.ChildNodes.Count == 1 && e.FirstChild is XmlText) cmd = e.InnerText.Trim();
                List<int> codes = LenovoExternalDetection.ReturnCodes(e);
                if (codes == null) return LenovoExternalDetector.Fail("its ReturnCode is not a number");
                return External.Detect(cmd, codes);
            }

            static List<XmlElement> Kids(XmlElement e)
            {
                List<XmlElement> l = new List<XmlElement>();
                foreach (XmlNode ch in e.ChildNodes)
                {
                    XmlElement ce = ch as XmlElement;
                    if (ce != null) l.Add(ce);
                }
                return l;
            }

            RuleResult And(List<XmlElement> kids)
            {
                if (kids.Count == 0) return new RuleResult(RuleValue.Unsupported, "An empty rule group.");
                RuleResult unsupported = null;
                List<string> ok = new List<string>();
                foreach (XmlElement k in kids)
                {
                    RuleResult r = Eval(k);
                    if (r.Value == RuleValue.False) return r;
                    if (r.Value == RuleValue.Unsupported) { if (unsupported == null) unsupported = r; }
                    else if (ok.Count < 2) ok.Add(r.Explanation);
                }
                if (unsupported != null) return unsupported;
                return new RuleResult(RuleValue.True, string.Join(" ", ok.ToArray()));
            }

            RuleResult Or(List<XmlElement> kids)
            {
                if (kids.Count == 0) return new RuleResult(RuleValue.Unsupported, "An empty rule group.");
                RuleResult unsupported = null, falseOne = null;
                bool allNoDevice = true;
                foreach (XmlElement k in kids)
                {
                    RuleResult r = Eval(k);
                    if (r.Value == RuleValue.True) return r;
                    if (r.Value == RuleValue.Unsupported) { if (unsupported == null) unsupported = r; }
                    else
                    {
                        if (falseOne == null) falseOne = r;
                        if (!r.NoDevice) allNoDevice = false;
                    }
                }
                if (unsupported != null) return unsupported;
                if (kids.Count > 1 && falseOne != null)
                {
                    RuleResult none = new RuleResult(RuleValue.False, "None of the checks match. " + falseOne.Explanation);
                    none.NoDevice = allNoDevice;
                    return none;
                }
                return falseOne;
            }

            RuleResult Not(List<XmlElement> kids)
            {
                RuleResult inner = kids.Count == 1 ? Eval(kids[0]) : Or(kids);
                if (inner.Value == RuleValue.Unsupported) return inner;
                bool v = inner.Value == RuleValue.False;
                return new RuleResult(v ? RuleValue.True : RuleValue.False, (v ? "Not the case: " : "The opposite holds: ") + inner.Explanation);
            }

            // ---------- text helpers ----------

            public static string FirstText(XmlElement e, string name)
            {
                foreach (XmlNode ch in e.ChildNodes)
                {
                    XmlElement ce = ch as XmlElement;
                    if (ce != null && ce.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))
                    {
                        string t = ce.InnerText.Trim();
                        if (t.Length > 0) return t;
                    }
                }
                string a = e.GetAttribute(name);
                return a.Length > 0 ? a.Trim() : null;
            }

            // The texts of the named child elements; when there are no child elements at all, the text of the element itself.
            static List<string> Values(XmlElement e, string childName)
            {
                List<string> l = new List<string>();
                bool anyElement = false;
                foreach (XmlNode ch in e.ChildNodes)
                {
                    XmlElement ce = ch as XmlElement;
                    if (ce == null) continue;
                    anyElement = true;
                    if (ce.LocalName.Equals(childName, StringComparison.OrdinalIgnoreCase))
                    {
                        string t = ce.InnerText.Trim();
                        if (t.Length > 0) l.Add(t);
                    }
                }
                if (!anyElement)
                {
                    string t = e.InnerText.Trim();
                    if (t.Length > 0) l.Add(t);
                }
                return l;
            }

            public static List<string> IdsOf(XmlElement e, string childName)
            {
                List<string> ids = new List<string>();
                foreach (string v in Values(e, childName))
                    foreach (string p in Regex.Split(v, @"[\s;]+"))
                        if (p.Length > 0) ids.Add(p);
                return ids;
            }

            // ---------- tests ----------

            static string Wild(string pattern)
            {
                return "^" + Regex.Escape(pattern.Trim()).Replace("\\*", ".*").Replace("\\?", ".") + "$";
            }

            RuleResult Bios(XmlElement e)
            {
                List<string> levels = Values(e, "Level");
                if (levels.Count == 0) return new RuleResult(RuleValue.Unsupported, "A BIOS check without a level.");
                Match m = Regex.Match((Device.BiosVersionRaw ?? "").Trim(), "^[A-Za-z0-9]+");
                if (!m.Success) return new RuleResult(RuleValue.Unsupported, "The BIOS version of this PC is not known.");
                string id = m.Value;
                foreach (string lv in levels)
                    if (Regex.IsMatch(id, Wild(lv), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                        return new RuleResult(RuleValue.True, "BIOS " + id + " matches " + lv + ".");
                return new RuleResult(RuleValue.False, "BIOS " + id + " does not match " + string.Join(", ", levels.ToArray()) + ".");
            }

            RuleResult Ec(XmlElement e)
            {
                string spec = FirstText(e, "Version") ?? (Kids(e).Count == 0 ? e.InnerText.Trim() : null);
                if (string.IsNullOrEmpty(spec)) return new RuleResult(RuleValue.Unsupported, "An embedded controller check without a version.");
                if (string.IsNullOrEmpty(Device.EcVersion)) return new RuleResult(RuleValue.Unsupported, "The embedded controller version of this PC is not known.");
                return Version("Embedded controller", Device.EcVersion, spec);
            }

            static RuleResult Version(string what, string installed, string spec)
            {
                RuleValue v = CheckVersion(installed, spec);
                if (v == RuleValue.Unsupported)
                    return new RuleResult(v, what + " " + installed + " cannot be compared with " + spec.Replace("^", "").Trim() + ".");
                return new RuleResult(v, what + " " + installed + (v == RuleValue.True ? " is " : " is not ") + LenovoRules.DescribeSpec(spec) + ".");
            }

            // As LSUClient (Test-VersionPattern): "a" is exactly a, "a^" at least a, "^b" at most b, "a^b" from a to b.
            // Not comparable: Unsupported.
            static RuleValue CheckVersion(string installed, string spec)
            {
                string s = (spec ?? "").Trim().Replace(" ", "");
                string lo, hi;
                bool range;
                if (!SplitSpec(s, out lo, out hi, out range)) return RuleValue.Unsupported;
                if (!range)
                {
                    int? e = Versions.TryCompare(installed, lo);
                    return !e.HasValue ? RuleValue.Unsupported : e.Value == 0 ? RuleValue.True : RuleValue.False;
                }
                bool ok = true;
                if (lo.Length > 0)
                {
                    int? c = Versions.TryCompare(installed, lo);
                    if (!c.HasValue) return RuleValue.Unsupported;
                    if (c.Value < 0) ok = false;
                }
                if (hi.Length > 0)
                {
                    int? c = Versions.TryCompare(installed, hi);
                    if (!c.HasValue) return RuleValue.Unsupported;
                    if (c.Value > 0) ok = false;
                }
                return ok ? RuleValue.True : RuleValue.False;
            }

            // lo and hi are the parts around the one caret; a spec with two carets or nothing but a caret cannot be read.
            static bool SplitSpec(string s, out string lo, out string hi, out bool range)
            {
                lo = s; hi = ""; range = false;
                int i = s.IndexOf('^');
                if (i < 0) return s.Length > 0;
                if (s.IndexOf('^', i + 1) >= 0) return false;
                lo = s.Substring(0, i); hi = s.Substring(i + 1); range = true;
                return lo.Length > 0 || hi.Length > 0;
            }

            // Lenovo date checks: a plain date means the installed driver is that day or newer (LSUClient: DriverDate -ge Date).
            // "d^" the same, "^d" at most that day, "a^b" between.
            static RuleValue CheckDate(DateTime installed, string spec)
            {
                string s = (spec ?? "").Trim().Replace(" ", "");
                string lo, hi;
                bool range;
                if (!SplitSpec(s, out lo, out hi, out range)) return RuleValue.Unsupported;
                DateTime? dl = null, dh = null;
                if (!range) { dl = Versions.ParseDate(lo); if (!dl.HasValue) return RuleValue.Unsupported; }
                else
                {
                    if (lo.Length > 0) { dl = Versions.ParseDate(lo); if (!dl.HasValue) return RuleValue.Unsupported; }
                    if (hi.Length > 0) { dh = Versions.ParseDate(hi); if (!dh.HasValue) return RuleValue.Unsupported; }
                }
                bool ok = true;
                if (dl.HasValue && installed.Date < dl.Value.Date) ok = false;
                if (dh.HasValue && installed.Date > dh.Value.Date) ok = false;
                return ok ? RuleValue.True : RuleValue.False;
            }

            static string Day(DateTime d) { return d.ToString("d MMM yyyy", CultureInfo.InvariantCulture); }

            RuleResult Driver(XmlElement e)
            {
                List<string> ids = IdsOf(e, "HardwareID");
                if (ids.Count == 0) return new RuleResult(RuleValue.Unsupported, "A driver check without a hardware id.");
                if (Device.Drivers == null || Device.Drivers.Count == 0) return new RuleResult(RuleValue.Unsupported, "The driver list of this PC could not be read.");
                string vspec = FirstText(e, "Version"), dspec = FirstText(e, "Date");
                List<InstalledDriver> found = HardwareMatch.All(ids, Device.Drivers, 1);
                if (found.Count == 0) { RuleResult nd = new RuleResult(RuleValue.False, "This PC has no device with the hardware id " + ids[0] + "."); nd.NoDevice = true; return nd; }
                bool anyUnsupported = false;
                RuleResult firstFalse = null, firstUnsupported = null;
                foreach (InstalledDriver d in found)
                {
                    if (vspec == null && dspec == null)
                        return new RuleResult(RuleValue.True, "The device " + Name(d) + " is present.");
                    RuleValue vv = RuleValue.True, dv = RuleValue.True;
                    string why = null;
                    if (vspec != null)
                    {
                        if (string.IsNullOrEmpty(d.DriverVersion)) { vv = RuleValue.Unsupported; why = "The driver version of " + Name(d) + " is not known."; }
                        else
                        {
                            RuleResult r = Version("Driver", d.DriverVersion, vspec);
                            vv = r.Value; why = r.Explanation;
                        }
                    }
                    if (dspec != null && vv != RuleValue.False)
                    {
                        if (!d.DriverDate.HasValue) { dv = RuleValue.Unsupported; why = "The driver date of " + Name(d) + " is not known."; }
                        else
                        {
                            dv = CheckDate(d.DriverDate.Value, dspec);
                            why = dv == RuleValue.Unsupported ? "The driver date rule " + dspec + " cannot be read."
                                : "Driver date " + Day(d.DriverDate.Value) + (dv == RuleValue.True ? " is " : " is not ") + LenovoRules.DescribeDate(dspec) + ".";
                        }
                    }
                    RuleValue all = (vv == RuleValue.False || dv == RuleValue.False) ? RuleValue.False
                        : (vv == RuleValue.Unsupported || dv == RuleValue.Unsupported) ? RuleValue.Unsupported : RuleValue.True;
                    if (all == RuleValue.True) return new RuleResult(RuleValue.True, why);
                    if (all == RuleValue.False) { if (firstFalse == null) firstFalse = new RuleResult(RuleValue.False, why); }
                    else { anyUnsupported = true; if (firstUnsupported == null) firstUnsupported = new RuleResult(RuleValue.Unsupported, why); }
                }
                if (anyUnsupported) return firstUnsupported;
                return firstFalse;
            }

            static string Name(InstalledDriver d)
            {
                return string.IsNullOrEmpty(d.DeviceName) ? "a device" : d.DeviceName;
            }

            RuleResult PnP(XmlElement e)
            {
                List<string> ids = IdsOf(e, "HardwareID");
                if (ids.Count == 0) return new RuleResult(RuleValue.Unsupported, "A device check without a hardware id.");
                if (Device.Drivers == null || Device.Drivers.Count == 0) return new RuleResult(RuleValue.Unsupported, "The device list of this PC could not be read.");
                int rank; string matched;
                InstalledDriver d = HardwareMatch.Best(ids, Device.Drivers, out rank, out matched);
                if (d != null && rank >= 2) return new RuleResult(RuleValue.True, "This PC has the device " + Name(d) + ".");
                RuleResult nd = new RuleResult(RuleValue.False, "This PC has no device with the hardware id " + ids[0] + ".");
                nd.NoDevice = true;
                return nd;
            }

            string DeviceFamily()
            {
                if (Device.IsWindows11 || Device.OsBuild >= 22000) return "WIN11";
                if (Device.OsBuild >= 10240) return "WIN10";
                string cap = Device.OsCaption ?? "";
                if (cap.IndexOf("Windows 11", StringComparison.OrdinalIgnoreCase) >= 0) return "WIN11";
                if (cap.IndexOf("Windows 10", StringComparison.OrdinalIgnoreCase) >= 0) return "WIN10";
                return null;
            }

            RuleResult Os(XmlElement e)
            {
                List<string> tokens = new List<string>();
                foreach (string v in Values(e, "OS"))
                    foreach (string p in Regex.Split(v, @"[\s,;]+"))
                        if (p.Length > 0) tokens.Add(p.ToUpperInvariant());
                if (tokens.Count == 0) return new RuleResult(RuleValue.Unsupported, "An operating system check without a system.");
                string fam = DeviceFamily();
                if (fam == null) return new RuleResult(RuleValue.Unsupported, "The Windows version of this PC is not known.");
                bool unknown = false;
                foreach (string t in tokens)
                {
                    // WIN10-ENT, WIN10-64: the family is what counts here.
                    string f = Regex.Match(t, "^[A-Z0-9]+").Value;
                    if (f != "WIN7" && f != "WIN8" && f != "WIN81" && f != "WIN10" && f != "WIN11") { unknown = true; continue; }
                    if (f == fam) return new RuleResult(RuleValue.True, "This PC runs " + Pretty(fam) + ".");
                }
                if (unknown) return new RuleResult(RuleValue.Unsupported, "The system " + tokens[0] + " is not known to PatchVice.");
                return new RuleResult(RuleValue.False, "Only for " + string.Join(" or ", tokens.ConvertAll<string>(delegate (string t) { return Pretty(Regex.Match(t, "^[A-Z0-9]+").Value); }).ToArray()) + ", this PC runs " + Pretty(fam) + ".");
            }

            static string Pretty(string fam)
            {
                if (fam == "WIN11") return "Windows 11";
                if (fam == "WIN10") return "Windows 10";
                if (fam == "WIN81") return "Windows 8.1";
                if (fam == "WIN8") return "Windows 8";
                if (fam == "WIN7") return "Windows 7";
                return fam;
            }

            RuleResult OsLang(XmlElement e)
            {
                List<string> langs = Values(e, "OSLang");
                if (langs.Count == 0) langs = Values(e, "Language");
                if (langs.Count == 0) return new RuleResult(RuleValue.Unsupported, "A language check without a language.");
                string lang = Device.OsLanguage;
                if (string.IsNullOrEmpty(lang)) return new RuleResult(RuleValue.Unsupported, "The Windows language of this PC is not known.");
                string neutral = lang.Split('-')[0];
                foreach (string l in langs)
                    foreach (string p in Regex.Split(l, @"[\s,;]+"))
                        if (p.Length > 0 && (p.Equals(lang, StringComparison.OrdinalIgnoreCase) || p.Equals(neutral, StringComparison.OrdinalIgnoreCase)))
                            return new RuleResult(RuleValue.True, "Windows language is " + lang + ".");
                return new RuleResult(RuleValue.False, "Windows language is " + lang + ", not " + string.Join(", ", langs.ToArray()) + ".");
            }

            // LSUClient: the version of Windows is 10.0.<build>.<UBR>. A spec that starts with 10 and has three parts or more
            // is compared as such; a shorter one (or one starting at 1000 or more) is a build number.
            RuleResult BuildVersion(XmlElement e)
            {
                List<string> specs = Values(e, "Version");
                if (specs.Count == 0) return new RuleResult(RuleValue.Unsupported, "A Windows build check without a version.");
                if (Device.OsBuild <= 0) return new RuleResult(RuleValue.Unsupported, "The Windows build of this PC is not known.");
                bool anyUnsupported = false;
                string firstFalse = null;
                foreach (string raw in specs)
                {
                    string spec = raw.Replace(" ", "");
                    string lo, hi; bool range;
                    if (!SplitSpec(spec, out lo, out hi, out range)) { anyUnsupported = true; continue; }
                    bool unknown = false;
                    bool ok = true;
                    if (!range) ok = BuildCmp(lo, ref unknown) == 0;
                    else
                    {
                        if (lo.Length > 0) { int c = BuildCmp(lo, ref unknown); if (c < 0) ok = false; }
                        if (hi.Length > 0) { int c = BuildCmp(hi, ref unknown); if (c > 0) ok = false; }
                    }
                    if (unknown && ok) { anyUnsupported = true; continue; }
                    if (ok) return new RuleResult(RuleValue.True, "Windows build " + Device.OsBuild + " is " + LenovoRules.DescribeSpec(raw) + ".");
                    if (firstFalse == null) firstFalse = "Windows build " + Device.OsBuild + " is not " + LenovoRules.DescribeSpec(raw) + ".";
                }
                if (anyUnsupported) return new RuleResult(RuleValue.Unsupported, "The Windows build rule " + specs[0] + " cannot be checked fully on this PC.");
                return new RuleResult(RuleValue.False, firstFalse ?? "Windows build does not match.");
            }

            // Windows against one part of a build rule: negative, 0, positive. Without the update revision a tie on the
            // build number alone is "unknown" when the rule asks for a revision above 0; then unknown is set and 0 returned.
            int BuildCmp(string rule, ref bool unknown)
            {
                List<long> want = new List<long>();
                foreach (string p in rule.Split('.'))
                {
                    long n;
                    if (!long.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out n)) { unknown = true; return 0; }
                    want.Add(n);
                }
                bool full = want.Count >= 3 && want[0] == 10;
                if (!full)
                {
                    if (want.Count > 1 && want[0] < 1000) { unknown = true; return 0; }
                    return Device.OsBuild.CompareTo((int)Math.Min(want[0], int.MaxValue));
                }
                long[] have = new long[] { 10, 0, Device.OsBuild, Device.OsRevision.HasValue ? Device.OsRevision.Value : 0 };
                for (int i = 0; i < 4; i++)
                {
                    long w = i < want.Count ? want[i] : 0;
                    if (i == 3 && !Device.OsRevision.HasValue)
                    {
                        // Revision not known: only a rule of "revision 0 or more" is certain.
                        if (w != 0) unknown = true;
                        return 0;
                    }
                    if (have[i] != w) return have[i] < w ? -1 : 1;
                }
                return 0;
            }

            // LSUClient: the firmware revision is what follows &REV_ in the first hardware id of the device whose ids contain one
            // of the ids of the rule exactly. Hex2dec says the numbers are hexadecimal.
            RuleResult Firmware(XmlElement e)
            {
                List<string> ids = new List<string>();
                foreach (XmlElement k in Kids(e))
                    if (k.LocalName.Equals("HardwareIDs", StringComparison.OrdinalIgnoreCase) || k.LocalName.Equals("HardwareID", StringComparison.OrdinalIgnoreCase))
                        foreach (string p in Regex.Split(k.InnerText, @"[\s;]+")) if (p.Length > 0) ids.Add(HardwareMatch.Normalize(p));
                XmlElement ve = null;
                foreach (XmlElement k in Kids(e)) if (k.LocalName.Equals("Version", StringComparison.OrdinalIgnoreCase)) { ve = k; break; }
                if (ids.Count == 0 || ve == null || ve.InnerText.Trim().Length == 0) return new RuleResult(RuleValue.Unsupported, "A firmware check without a hardware id or version.");
                if (Device.Drivers == null || Device.Drivers.Count == 0) return new RuleResult(RuleValue.Unsupported, "The device list of this PC could not be read.");
                bool hex = string.Equals(ve.GetAttribute("hex2dec"), "True", StringComparison.OrdinalIgnoreCase);
                string spec = ve.InnerText.Trim();
                foreach (InstalledDriver d in Device.Drivers)
                {
                    bool match = false;
                    foreach (string h in d.HardwareIds) if (ids.Contains(HardwareMatch.Normalize(h))) match = true;
                    if (!match) continue;
                    string first = d.HardwareIds.Count > 0 ? HardwareMatch.Normalize(d.HardwareIds[0]) : "";
                    int r = first.IndexOf("&REV_", StringComparison.Ordinal);
                    if (r < 0) return new RuleResult(RuleValue.Unsupported, "Lenovo checks the " + Name(d) + " firmware version, which PatchVice can't read yet.");
                    string rev = first.Substring(r + 5);
                    int amp = rev.IndexOf('&'); if (amp >= 0) rev = rev.Substring(0, amp);
                    int bs = rev.IndexOf('\\'); if (bs >= 0) rev = rev.Substring(0, bs);
                    RuleValue v = FirmwareCheck(rev, spec, hex);
                    if (v == RuleValue.Unsupported) return new RuleResult(v, "Lenovo checks the " + Name(d) + " firmware version, which PatchVice can't read yet.");
                    return new RuleResult(v, "Firmware revision " + rev + (v == RuleValue.True ? " is " : " is not ") + LenovoRules.DescribeSpec(spec) + ".");
                }
                RuleResult nd = new RuleResult(RuleValue.False, "This PC has no device with the hardware id " + ids[0] + ".");
                nd.NoDevice = true;
                return nd;
            }

            // The device revision is hexadecimal; Lenovo's version is decimal unless hex2dec is set or it has hex letters.
            static RuleValue FirmwareCheck(string revHex, string spec, bool hexSpec)
            {
                string s = spec.Replace(" ", "");
                string lo, hi; bool range;
                if (!SplitSpec(s, out lo, out hi, out range)) return RuleValue.Unsupported;
                uint have;
                if (!uint.TryParse(revHex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out have)) return RuleValue.Unsupported;
                bool dec = !hexSpec && Regex.IsMatch(s, @"^[0-9.]*\^?[0-9.]*$");
                long wl = -1, wh = -1;
                if (lo.Length > 0 && !FwNumber(lo, dec, out wl)) return RuleValue.Unsupported;
                if (hi.Length > 0 && !FwNumber(hi, dec, out wh)) return RuleValue.Unsupported;
                if (!range) return have == wl ? RuleValue.True : RuleValue.False;
                if (lo.Length > 0 && have < wl) return RuleValue.False;
                if (hi.Length > 0 && have > wh) return RuleValue.False;
                return RuleValue.True;
            }

            static bool FwNumber(string part, bool dec, out long n)
            {
                n = 0;
                if (dec) return part.IndexOf('.') < 0 && long.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out n);
                uint w;
                if (!uint.TryParse(part, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out w)) return false;
                n = w;
                return true;
            }

            RuleResult Width(XmlElement e)
            {
                List<string> w = Values(e, "AddressWidth");
                if (w.Count == 0) return new RuleResult(RuleValue.Unsupported, "A check without a width.");
                int want;
                if (!int.TryParse(w[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out want)) return new RuleResult(RuleValue.Unsupported, "The width " + w[0] + " cannot be read.");
                int have = Device.Is64BitOs ? 64 : 32;
                return new RuleResult(have == want ? RuleValue.True : RuleValue.False, "This PC runs " + have + "-bit Windows" + (have == want ? "." : ", not " + want + "-bit."));
            }

            RuleResult FileExists(XmlElement e)
            {
                List<string> files = Values(e, "File");
                if (files.Count == 0) return new RuleResult(RuleValue.Unsupported, "A file check without a file.");
                if (Probe == null) return new RuleResult(RuleValue.Unsupported, "Files cannot be checked here.");
                foreach (string f in files)
                    if (!Probe.FileExists(f)) return new RuleResult(RuleValue.False, "The file " + f + " is not there.");
                return new RuleResult(RuleValue.True, "The file " + files[0] + " is there.");
            }

            RuleResult FileVersion(XmlElement e)
            {
                string file = FirstText(e, "File");
                string spec = FirstText(e, "Version");
                if (file == null || spec == null) return new RuleResult(RuleValue.Unsupported, "A file version check without a file or version.");
                if (Probe == null) return new RuleResult(RuleValue.Unsupported, "Files cannot be checked here.");
                if (!Probe.FileExists(file)) return new RuleResult(RuleValue.False, "The file " + file + " is not there.");
                string v = Probe.FileVersion(file);
                if (string.IsNullOrEmpty(v)) return new RuleResult(RuleValue.Unsupported, "The version of " + file + " cannot be read.");
                return Version("File " + file, v, spec);
            }

            static string Hive(string key)
            {
                string k = (key ?? "").Trim().TrimEnd('\\');
                k = Regex.Replace(k, "^HKEY_LOCAL_MACHINE", "HKLM", RegexOptions.IgnoreCase);
                k = Regex.Replace(k, "^HKEY_CURRENT_USER", "HKCU", RegexOptions.IgnoreCase);
                return k;
            }

            RuleResult RegKey(XmlElement e)
            {
                string key = FirstText(e, "Key") ?? (Kids(e).Count == 0 ? e.InnerText.Trim() : null);
                if (string.IsNullOrEmpty(key)) return new RuleResult(RuleValue.Unsupported, "A registry check without a key.");
                if (Probe == null) return new RuleResult(RuleValue.Unsupported, "The registry cannot be checked here.");
                key = Hive(key);
                bool ex = Probe.RegistryKeyExists(key, true) || Probe.RegistryKeyExists(key, false);
                return new RuleResult(ex ? RuleValue.True : RuleValue.False, "The registry key " + key + (ex ? " exists." : " is not there."));
            }

            RuleResult RegValue(XmlElement e)
            {
                string key = FirstText(e, "Key");
                string name = FirstText(e, "KeyName");
                string spec = FirstText(e, "KeyValue") ?? FirstText(e, "Version");
                if (string.IsNullOrEmpty(key) || name == null) return new RuleResult(RuleValue.Unsupported, "A registry value check without a key or name.");
                if (Probe == null) return new RuleResult(RuleValue.Unsupported, "The registry cannot be checked here.");
                key = Hive(key);
                string v = Probe.RegistryValue(key, name, true) ?? Probe.RegistryValue(key, name, false);
                if (v == null) return new RuleResult(RuleValue.False, "The registry value " + name + " in " + key + " is not there.");
                if (spec == null) return new RuleResult(RuleValue.True, "The registry value " + name + " exists.");
                if (spec.StartsWith("^") || spec.EndsWith("^")) return Version("Registry value " + name, v, spec);
                bool eq = v.Trim().Equals(spec.Trim(), StringComparison.OrdinalIgnoreCase);
                if (!eq) { int? c = Versions.TryCompare(v, spec); eq = c.HasValue && c.Value == 0; }
                return new RuleResult(eq ? RuleValue.True : RuleValue.False, "Registry value " + name + " is " + v + (eq ? "." : ", not " + spec + "."));
            }
        }
    }
}
