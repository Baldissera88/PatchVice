namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text.RegularExpressions;

    // Compares the version strings that Dell, HP, Lenovo and Windows use.
    public static class Versions
    {
        static readonly Regex Parts = new Regex(@"[0-9]+|[A-Za-z]+", RegexOptions.CultureInvariant);
        // HP "2.1 A 2", "1.2 Rev.A": a revision that only breaks a tie.
        static readonly Regex Revision = new Regex(@"\s+(?:A|Rev\.?)\s*([0-9A-Za-z]+)\s*$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        // The parts of a version: numbers and letter runs. "A13" -> A, 13. "1.15.0" -> 1, 15, 0.
        public static List<string> Split(string v)
        {
            List<string> l = new List<string>();
            if (string.IsNullOrEmpty(v)) return l;
            foreach (Match m in Parts.Matches(v)) l.Add(m.Value);
            return l;
        }

        // The shape of a version: N for a number part, A for a letter part. "1.15.0" -> NNN, "F.62" -> AN, "M4EKT28A" -> ANANA.
        static string Shape(List<string> parts)
        {
            System.Text.StringBuilder b = new System.Text.StringBuilder();
            foreach (string p in parts) b.Append(IsNumber(p) ? 'N' : 'A');
            return b.ToString();
        }

        // Negative when a is older than b, 0 when equal, positive when newer; null when the two cannot be compared:
        // one is empty, or they have different forms (a number against a letter at the same place, as "1.30" against
        // the Lenovo desktop id "M4EKT28A"). Numbers compare as numbers, letters case-insensitive; a missing number part
        // counts as 0 ("1.2" equals "1.2.0"). An HP revision suffix (" A 2", " Rev.B") breaks a tie only.
        public static int? TryCompare(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return null;
            string ra, rb;
            a = StripRevision(a.Trim(), out ra);
            b = StripRevision(b.Trim(), out rb);
            List<string> x = Split(a), y = Split(b);
            if (x.Count == 0 || y.Count == 0) return null;
            int n = Math.Max(x.Count, y.Count);
            for (int i = 0; i < n; i++)
            {
                bool hp = i < x.Count, hq = i < y.Count;
                string p = hp ? x[i] : null, q = hq ? y[i] : null;
                if (!hp) { if (!IsNumber(q)) return null; p = "0"; }
                if (!hq) { if (!IsNumber(p)) return null; q = "0"; }
                bool pn = IsNumber(p), qn = IsNumber(q);
                if (pn != qn) return null;
                int c = pn ? CompareNumbers(p, q) : string.Compare(p, q, StringComparison.OrdinalIgnoreCase);
                if (c != 0) return c < 0 ? -1 : 1;
            }
            if (ra == null && rb == null) return 0;
            if (ra == null) return -1;
            if (rb == null) return 1;
            int? r = TryCompare(ra, rb);
            return r ?? string.Compare(ra, rb, StringComparison.OrdinalIgnoreCase);
        }

        // As TryCompare, but a version that cannot be compared sorts as older (for sorting only, never for decisions).
        public static int Compare(string a, string b)
        {
            int? c = TryCompare(a, b);
            if (c.HasValue) return c.Value;
            if (string.IsNullOrEmpty(a)) return string.IsNullOrEmpty(b) ? 0 : -1;
            if (string.IsNullOrEmpty(b)) return 1;
            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase) < 0 ? -1 : 1;
        }

        // True only when both are known and the candidate is newer. Use TryCompare to tell "not newer" from "not known".
        public static bool IsNewer(string candidate, string installed)
        {
            int? c = TryCompare(candidate, installed);
            return c.HasValue && c.Value > 0;
        }

        // True when the two versions have the same form and can be compared.
        public static bool Comparable(string a, string b) { return TryCompare(a, b).HasValue; }

        static string StripRevision(string v, out string revision)
        {
            revision = null;
            Match m = Revision.Match(v);
            if (m.Success && m.Index > 0)
            {
                revision = m.Groups[1].Value;
                return v.Substring(0, m.Index);
            }
            return v;
        }

        static bool IsNumber(string s) { return s.Length > 0 && s[0] >= '0' && s[0] <= '9'; }

        static int CompareNumbers(string p, string q)
        {
            p = p.TrimStart('0'); q = q.TrimStart('0');
            if (p.Length != q.Length) return p.Length < q.Length ? -1 : 1;
            return string.CompareOrdinal(p, q);
        }

        // The comparable BIOS version from SMBIOSBIOSVersion.
        // Dell "1.15.0" -> "1.15.0"; HP "T76 Ver. 01.15.00" -> "01.15.00"; old HP "68ICF Ver. F.62" -> "F.62";
        // Lenovo "N3QET43W (1.43 )" -> "1.43"; Lenovo desktop "M4EKT28A" -> "M4EKT28A" (no dotted part).
        public static string BiosComparable(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return raw;
            Match paren = Regex.Match(raw, @"\(\s*([0-9]+(?:\.[0-9]+)+)\s*\)");
            if (paren.Success) return paren.Groups[1].Value;
            Match ver = Regex.Match(raw, @"Ver\.?\s*([A-Za-z]?\.?[0-9]+(?:\.[0-9]+)*)", RegexOptions.IgnoreCase);
            if (ver.Success) return ver.Groups[1].Value;
            Match dotted = Regex.Match(raw, @"[0-9]+(?:\.[0-9]+)+");
            if (dotted.Success) return dotted.Value;
            return raw.Trim();
        }

        // A date without its time zone shift: "2026-03-12T00:00:00+00:00" is 12 March everywhere.
        public static DateTime? ParseDate(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            s = s.Trim();
            DateTime d;
            // ISO with or without time: the date part as written.
            Match iso = Regex.Match(s, @"^([0-9]{4})-([0-9]{2})-([0-9]{2})");
            if (iso.Success && DateTime.TryParseExact(iso.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return d;
            // WMI CIM_DATETIME (yyyyMMddHHmmss.ffffff+UUU) or yyyyMMdd.
            if (s.Length >= 8 && Regex.IsMatch(s, @"^[0-9]{8}") && DateTime.TryParseExact(s.Substring(0, 8), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return d;
            string[] formats = { "MM/dd/yyyy", "M/d/yyyy", "MM-dd-yyyy", "M/d/yyyy h:mm:ss tt", "MM/dd/yyyy HH:mm:ss" };
            if (DateTime.TryParseExact(s, formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out d)) return d.Date;
            if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.RoundtripKind, out d)) return d.Date;
            return null;
        }
    }
}
