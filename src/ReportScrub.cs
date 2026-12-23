namespace PatchVice
{
    using System;
    using System.Net;
    using System.Net.Sockets;
    using System.Text;
    using System.Text.RegularExpressions;

    // Takes out of a free text what a fleet report must never hold: user names, serial numbers, IP addresses and the secrets of
    // an address. Error messages of Windows and of the network carry these, so every text goes through here before it is written.
    public static class ReportScrub
    {
        static readonly Regex Url = new Regex("([A-Za-z][A-Za-z0-9+.-]*://)(?:[^\\s/?#@'\"<>]*@)?([^\\s?#'\"<>]*)(?:[?#][^\\s'\"<>]*)?", RegexOptions.CultureInvariant);
        static readonly Regex Secret = new Regex("\\b(sig|signature|token|secret|password|pwd|apikey|access_token)=[^&\\s;'\"]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex Profile = new Regex("([\\\\/](?:Users|Documents and Settings)[\\\\/])(?!Public\\b|Default\\b)[^\\\\/'\"<>|\\r\\n]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex Mail = new Regex("[^\\s@'\"<>,;:()\\[\\]=\\\\/]+@[A-Za-z0-9.-]*[A-Za-z0-9]", RegexOptions.CultureInvariant);
        static readonly Regex UserSid = new Regex("\\bS-1-(5-21|12-1)(-[0-9]+)+", RegexOptions.CultureInvariant);
        // DOMAIN\name standing on its own (not a part of a path or a registry key).
        static readonly Regex Account = new Regex("(?<![\\\\\\w:.-])([A-Za-z][A-Za-z0-9-]{1,14})\\\\([A-Za-z][A-Za-z0-9._-]{0,40}\\$?)(?![\\\\\\w$&])", RegexOptions.CultureInvariant);
        static readonly string[] NotDomains = { "HKLM", "HKCU", "SOFTWARE", "SYSTEM", "USB", "PCI", "ACPI", "HID", "ROOT", "HDAUDIO", "DISPLAY", "SWD", "SCSI", "AUTHORITY", "BUILTIN", "Windows", "System32", "Files", "Global", "Local" };
        static readonly string[] NotNames = { ".exe", ".dll", ".json", ".log", ".txt", ".msi", ".inf", ".sys", ".cab", ".xml" };
        static readonly Regex Ipv4 = new Regex("(?<![0-9]|[0-9]\\.|[Vv]ersion )(?:(?:25[0-5]|2[0-4][0-9]|1?[0-9]?[0-9])\\.){3}(?:25[0-5]|2[0-4][0-9]|1?[0-9]?[0-9])(?![0-9]|\\.[0-9])", RegexOptions.CultureInvariant);
        static readonly Regex Ipv6 = new Regex("[0-9A-Fa-f]*:[0-9A-Fa-f]*:[0-9A-Fa-f:.]*(?:%[0-9A-Za-z]+)?", RegexOptions.CultureInvariant);
        static readonly Regex Serial = new Regex("\\b(serial number|serial|service tag)(\\s*[:=#]?\\s*)(?=[A-Za-z0-9-]*[0-9])[A-Za-z0-9-]{5,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // The query, fragment and user name of every address are removed, and any secret that stands alone.
        public static string Addresses(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string t = Url.Replace(s, "$1$2");
            return Secret.Replace(t, "$1=(removed)");
        }

        // A free text. serial: the serial number of this PC (removed wherever it stands). versions: version numbers that may look
        // like an IP address and are kept.
        public static string Text(string s, int max, string serial, params string[] versions)
        {
            return TextOf(s, max, serial, null, versions);
        }

        // 1.5 review: computer is the name of this PC. It is in the report anyway (it names the report), so it stays in the texts
        // as it is, also when it holds the serial number or looks like an account.
        public static string TextOf(string s, int max, string serial, string computer, string[] versions)
        {
            if (string.IsNullOrEmpty(s)) return "";
            const string mark = "\uE000\uE001\uE000";
            string name = computer == null ? "" : computer.Trim();
            if (name.Length < 3 || s.IndexOf('\uE000') >= 0 || s.IndexOf(name, StringComparison.OrdinalIgnoreCase) < 0) return Scrub(s, max, serial, versions);
            if (s.Length > 4000) s = s.Substring(0, 4000);
            string kept = Regex.Replace(s, Regex.Escape(name), mark, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            // Twice the room for the scrubbing, so the marks are whole when they are put back; then the real cut.
            return Line(Scrub(kept, 8000, serial, versions).Replace(mark, name), max);
        }

        static string Scrub(string s, int max, string serial, string[] versions)
        {
            if (string.IsNullOrEmpty(s)) return "";
            // A very long text is cut first, so the patterns below stay quick.
            if (s.Length > 4000) s = s.Substring(0, 4000);
            string t = Addresses(s);
            t = Profile.Replace(t, "$1(user)");
            t = Mail.Replace(t, "(user)");
            t = UserSid.Replace(t, "(user)");
            t = Account.Replace(t, delegate (Match m)
            {
                foreach (string d in NotDomains) if (string.Equals(d, m.Groups[1].Value, StringComparison.OrdinalIgnoreCase)) return m.Value;
                foreach (string e in NotNames) if (m.Groups[2].Value.TrimEnd('.').EndsWith(e, StringComparison.OrdinalIgnoreCase)) return m.Value;
                return "(user)";
            });
            t = Serial.Replace(t, "$1$2(removed)");
            if (serial != null && serial.Trim().Length >= 4) t = Regex.Replace(t, Regex.Escape(serial.Trim()), "(removed)", RegexOptions.IgnoreCase);
            t = Ipv4.Replace(t, delegate (Match m)
            {
                if (versions != null) foreach (string v in versions) if (v != null && v.IndexOf(m.Value, StringComparison.Ordinal) >= 0) return m.Value;
                return "(address)";
            });
            t = Ipv6.Replace(t, delegate (Match m)
            {
                string tail = "";
                string a = m.Value;
                while (a.Length > 0 && (a[a.Length - 1] == '.' || (a[a.Length - 1] == ':' && !a.EndsWith("::", StringComparison.Ordinal))))
                {
                    tail = a[a.Length - 1] + tail;
                    a = a.Substring(0, a.Length - 1);
                }
                IPAddress ip;
                // A time (17:00:00) is not an address: a real one has "::" or all its eight parts.
                if ((a.IndexOf("::", StringComparison.Ordinal) >= 0 || a.Split(':').Length >= 8) && IPAddress.TryParse(a, out ip) && ip.AddressFamily == AddressFamily.InterNetworkV6)
                    return "(address)" + tail;
                return m.Value;
            });
            return Line(t, max);
        }

        // One line without control characters, at most max characters (never half of a surrogate pair).
        public static string Line(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder b = new StringBuilder(s.Length);
            bool space = false;
            foreach (char c in s)
            {
                if (c <= ' ' || char.IsControl(c) || c == '\u2028' || c == '\u2029') { space = b.Length > 0; continue; }
                if (space) b.Append(' ');
                space = false;
                b.Append(c);
            }
            string t = b.ToString();
            if (t.Length <= max) return t;
            int n = max > 0 && char.IsHighSurrogate(t[max - 1]) ? max - 1 : max;
            return t.Substring(0, n).TrimEnd();
        }
    }
}
