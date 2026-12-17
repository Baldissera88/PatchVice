namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Text.RegularExpressions;

    // The .cva file of an HP SoftPaq: an INI-like text with the title, version, silent install line, device ids,
    // the systems it is for and the hashes of the SoftPaq. Parsing never throws; what is missing stays null or empty.
    public sealed class HpCva
    {
        static readonly Regex HardwareId = new Regex(@"^(?:PCI|USB|HDAUDIO|ACPI|HID|SWD|INTELAUDIO|BTH[A-Z]*|ROOT|DISPLAY|SCSI|IDE)\\", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Section name (lower case) -> its lines in order. Key is the text before the first '=', Value the rest.
        readonly Dictionary<string, List<KeyValuePair<string, string>>> sections = new Dictionary<string, List<KeyValuePair<string, string>>>(StringComparer.OrdinalIgnoreCase);

        public string Title, Version, Category;
        // [Install Execution] SilentInstall and Install, as written (no folder added).
        public string SilentInstall, Install;
        public string Sha256, Md5;
        // Upper case hardware ids from [Devices].
        public List<string> DeviceIds = new List<string>();
        // 4 hex system ids from [System Information] (SysId0=0x8B41...), upper case.
        public List<string> SystemIds = new List<string>();
        // A driver/file version from [DetailFileInformation] when a line is named Version or DriverVersion.
        public string DriverVersion;
        // The lines of [DetailFileInformation] as written, for the log.
        public List<string> DetailLines = new List<string>();
        // The release notes of the CVA: the lines of [US.Enhancements] and then [US.Fixes], as written (version headings kept), one per
        // line. Null when there are none. Read by the security advisories.
        public string Notes;

        public static HpCva Parse(string text)
        {
            HpCva c = new HpCva();
            if (string.IsNullOrEmpty(text)) return c;
            string section = "";
            foreach (string raw in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                string line = raw.Trim().TrimStart('﻿').Trim();
                if (line.Length == 0 || line[0] == ';' || line[0] == '#') continue;
                if (line[0] == '[')
                {
                    int end = line.IndexOf(']');
                    if (end > 0) section = line.Substring(1, end - 1).Trim().ToLowerInvariant();
                    continue;
                }
                string key = line, value = "";
                int eq = line.IndexOf('=');
                if (eq >= 0) { key = line.Substring(0, eq).Trim(); value = line.Substring(eq + 1).Trim(); }
                List<KeyValuePair<string, string>> l;
                if (!c.sections.TryGetValue(section, out l)) { l = new List<KeyValuePair<string, string>>(); c.sections[section] = l; }
                l.Add(new KeyValuePair<string, string>(key, value));
            }
            c.Fill();
            return c;
        }

        public bool HasSection(string name) { return sections.ContainsKey(name); }

        // The first value of a key in a section, without case; null when missing or empty.
        public string Get(string section, string key)
        {
            List<KeyValuePair<string, string>> l;
            if (!sections.TryGetValue(section, out l)) return null;
            foreach (KeyValuePair<string, string> kv in l)
                if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase) && kv.Value.Length > 0) return Unquote(kv.Value);
            return null;
        }

        void Fill()
        {
            List<KeyValuePair<string, string>> l;
            if (sections.TryGetValue("software title", out l))
            {
                foreach (KeyValuePair<string, string> kv in l)
                    if (kv.Value.Length > 0 && kv.Key.StartsWith("title", StringComparison.OrdinalIgnoreCase)) { Title = Unquote(kv.Value); break; }
                if (Title == null)
                    foreach (KeyValuePair<string, string> kv in l)
                        if (kv.Value.Length > 0) { Title = Unquote(kv.Value); break; }
            }
            Version = Get("general", "Version");
            Category = Get("general", "Category");
            SilentInstall = Get("install execution", "SilentInstall");
            Install = Get("install execution", "Install");
            Sha256 = Hex(Get("softpaq", "SoftPaqSHA256"), 64);
            Md5 = Hex(Get("softpaq", "SoftPaqMD5"), 32);

            if (sections.TryGetValue("devices", out l))
                foreach (KeyValuePair<string, string> kv in l)
                {
                    string id = kv.Key.Trim();
                    if (!HardwareId.IsMatch(id)) continue;
                    id = HardwareMatch.Normalize(id);
                    if (!DeviceIds.Contains(id)) DeviceIds.Add(id);
                }

            if (sections.TryGetValue("system information", out l))
                foreach (KeyValuePair<string, string> kv in l)
                {
                    if (!kv.Key.StartsWith("SysId", StringComparison.OrdinalIgnoreCase)) continue;
                    MatchCollection m = Regex.Matches(kv.Value, @"0x([0-9A-Fa-f]{4})", RegexOptions.CultureInvariant);
                    if (m.Count == 0 && Regex.IsMatch(kv.Value.Trim(), @"^[0-9A-Fa-f]{4}$")) { AddSys(kv.Value.Trim()); continue; }
                    foreach (Match x in m) AddSys(x.Groups[1].Value);
                }

            System.Text.StringBuilder notes = new System.Text.StringBuilder();
            foreach (string name in new string[] { "us.enhancements", "us.fixes" })
                if (sections.TryGetValue(name, out l))
                    foreach (KeyValuePair<string, string> kv in l)
                        notes.Append(kv.Value.Length > 0 ? kv.Key + "=" + kv.Value : kv.Key).Append('\n');
            if (notes.Length > 0) Notes = notes.Length > 4000 ? notes.ToString(0, 4000) : notes.ToString().TrimEnd('\n');

            if (sections.TryGetValue("detailfileinformation", out l))
                foreach (KeyValuePair<string, string> kv in l)
                {
                    DetailLines.Add(kv.Value.Length > 0 ? kv.Key + "=" + kv.Value : kv.Key);
                    if (DriverVersion == null && kv.Value.Length > 0 &&
                        (string.Equals(kv.Key, "DriverVersion", StringComparison.OrdinalIgnoreCase) || string.Equals(kv.Key, "Version", StringComparison.OrdinalIgnoreCase)) &&
                        Regex.IsMatch(kv.Value, @"^[0-9]+(\.[0-9]+)+"))
                        DriverVersion = kv.Value.Trim();
                }
        }

        void AddSys(string hex)
        {
            hex = hex.ToUpperInvariant();
            if (!SystemIds.Contains(hex)) SystemIds.Add(hex);
        }

        public bool IsForSystem(string systemId)
        {
            if (SystemIds.Count == 0 || string.IsNullOrEmpty(systemId)) return true;
            return SystemIds.Contains(systemId.Trim().ToUpperInvariant());
        }

        static string Unquote(string s)
        {
            s = s.Trim();
            if (s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"' && s.IndexOf('"', 1) == s.Length - 1) s = s.Substring(1, s.Length - 2).Trim();
            return s;
        }

        internal static string Hex(string s, int length)
        {
            if (string.IsNullOrEmpty(s)) return null;
            s = s.Trim().Replace(" ", "").Replace("-", "").ToUpperInvariant();
            if (s.Length != length) return null;
            foreach (char ch in s) if (!((ch >= '0' && ch <= '9') || (ch >= 'A' && ch <= 'F'))) return null;
            return s;
        }
    }
}
