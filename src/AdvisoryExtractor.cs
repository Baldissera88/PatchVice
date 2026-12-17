namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Text.RegularExpressions;

    // A vendor advisory id found in text, with the CVEs named in the same sentence.
    public sealed class FoundAdvisoryId
    {
        public string Id;
        public List<string> Cves = new List<string>();
    }

    public sealed class ExtractedAdvisories
    {
        // CVE ids found in text, upper case, in the order found, no duplicates (also the ones that belong to a vendor id).
        public List<string> Cves = new List<string>();
        public List<FoundAdvisoryId> VendorIds = new List<FoundAdvisoryId>();
        public bool Any { get { return Cves.Count > 0 || VendorIds.Count > 0; } }
    }

    // Pure: finds CVE and vendor advisory ids in the text a catalog carries (title, description, notes) and drops the ones that
    // are about earlier versions or say "not fixed" / "not affected". Works per sentence and per version heading.
    public static class AdvisoryExtractor
    {
        public const int MaxTextChars = 200000;
        public const int MaxIds = 60;

        static readonly Regex RxCve = new Regex(@"\bCVE-(\d{4})-(\d{4,7})\b", RegexOptions.IgnoreCase);
        static readonly Regex RxVendor = new Regex(@"\b(DSA-\d{4}-\d{3,}|HPSBHF\d+|HPSBPI\d+|LEN-\d+|INTEL-SA-\d{5})\b", RegexOptions.IgnoreCase);
        static readonly Regex RxSplit = new Regex(@"(?<=[.!?;])\s+|\r?\n", RegexOptions.None);
        static readonly Regex RxNegative = new Regex(
            @"previous\s+(?:version|release|bios|revision)|earlier\s+(?:version|release|bios|revision)|prior\s+(?:version|release)|older\s+(?:version|release)|"
            + @"(?:(?:does|do|did)\s+not|doesn't|don't|didn't)\s+(?:fix|address|resolve|include|contain)|\bnot\s+(?:fix|fixed|addressed|resolved|affected|vulnerable|applicable)\b|"
            + @"\bunaffected\b|\bno\s+longer\s+affected\b|\bis\s+not\s+(?:affected|vulnerable)\b",
            RegexOptions.IgnoreCase);
        // A heading about older releases: "[Important updates in earlier versions]".
        static readonly Regex RxOldHeading = new Regex(@"(?:earlier|previous|older|prior)\s+(?:versions?|releases?|revisions?)", RegexOptions.IgnoreCase);
        // A line that only names a version: "Version 1.14.0", "BIOS 1.13.0 (2025-11-02)", "1.12.0:", "Changes in 1.11.0".
        static readonly Regex RxHeading = new Regex(
            @"^\s*(?:[#=\-\*\[]+\s*)?(?:(?:version|ver\.?|rev\.?|bios|release|build|fixes and enhancements in|fixes in|changes in|new in|what's new in)\s*)?v?(\d+(?:\.\d+){1,3})\b[^\r\n]{0,40}$",
            RegexOptions.IgnoreCase);

        // All text of an update that may name advisories.
        public static List<string> TextsOf(CatalogUpdate u)
        {
            List<string> l = new List<string>();
            if (u == null) return l;
            Add(l, u.Title);
            Add(l, u.Description);
            Add(l, u.Category);
            if (u.Extra != null)
                foreach (KeyValuePair<string, string> kv in u.Extra)
                    Add(l, kv.Value);
            return l;
        }

        static void Add(List<string> l, string s)
        {
            if (!string.IsNullOrEmpty(s)) l.Add(s.Length > MaxTextChars ? s.Substring(0, MaxTextChars) : s);
        }

        public static ExtractedAdvisories Extract(CatalogUpdate u)
        {
            return Extract(TextsOf(u), u != null ? (u.CompareVersion ?? u.Version) : null);
        }

        public static ExtractedAdvisories Extract(IEnumerable<string> texts, string updateVersion)
        {
            ExtractedAdvisories r = new ExtractedAdvisories();
            if (texts == null) return r;
            foreach (string t in texts) ExtractOne(t, updateVersion, r);
            return r;
        }

        public static ExtractedAdvisories Extract(string text, string updateVersion)
        {
            return Extract(new string[] { text }, updateVersion);
        }

        static void ExtractOne(string text, string updateVersion, ExtractedAdvisories r)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (text.Length > MaxTextChars) text = text.Substring(0, MaxTextChars);
            bool oldSection = false;
            foreach (string line in text.Split('\n'))
            {
                string ln = line.TrimEnd('\r');
                if (ln.Length == 0) continue;
                if (!RxCve.IsMatch(ln) && !RxVendor.IsMatch(ln))
                {
                    Match h = RxHeading.Match(ln);
                    string tl = ln.Trim();
                    if (h.Success && tl.Length <= 70)
                    {
                        int? c = Versions.TryCompare(h.Groups[1].Value, updateVersion);
                        oldSection = c.HasValue && c.Value < 0;
                    }
                    else if (tl.Length <= 90 && RxOldHeading.IsMatch(tl) && (tl[0] == '[' || tl[0] == '#' || tl[0] == '=' || tl.EndsWith(":")))
                        oldSection = true;
                    else if (tl.Length <= 70 && (tl[0] == '[' || tl[0] == '#'))
                        oldSection = false;
                    continue;
                }
                if (oldSection) continue;
                foreach (string sentence in RxSplit.Split(ln))
                    Sentence(sentence, r);
            }
        }

        static void Sentence(string s, ExtractedAdvisories r)
        {
            if (string.IsNullOrEmpty(s) || RxNegative.IsMatch(s)) return;
            List<string> cves = new List<string>();
            foreach (Match m in RxCve.Matches(s))
            {
                string id = "CVE-" + m.Groups[1].Value + "-" + m.Groups[2].Value;
                if (!cves.Contains(id)) cves.Add(id);
            }
            foreach (Match m in RxVendor.Matches(s))
            {
                string id = m.Value.ToUpperInvariant();
                FoundAdvisoryId f = null;
                foreach (FoundAdvisoryId x in r.VendorIds) if (x.Id == id) { f = x; break; }
                if (f == null)
                {
                    if (r.VendorIds.Count >= MaxIds) continue;
                    f = new FoundAdvisoryId();
                    f.Id = id;
                    r.VendorIds.Add(f);
                }
                foreach (string c in cves) if (!f.Cves.Contains(c)) f.Cves.Add(c);
            }
            foreach (string c in cves)
                if (!r.Cves.Contains(c) && r.Cves.Count < MaxIds) r.Cves.Add(c);
        }

        // True for CVE-yyyy-nnnn (4 to 7 digits), as used before an id goes into a web address.
        public static bool IsCveId(string s)
        {
            return s != null && Regex.IsMatch(s, @"^CVE-\d{4}-\d{4,7}$", RegexOptions.IgnoreCase);
        }
    }
}
