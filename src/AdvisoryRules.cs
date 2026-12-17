namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    public enum AdvisoryBand { None, Low, Medium, High, Critical }

    // Pure rules and words for advisories: severity, the chip on the Updates page, the CLI text.
    public static class AdvisoryRules
    {
        public static AdvisoryBand BandOf(double cvss, bool kev)
        {
            if (kev || cvss >= 9.0) return AdvisoryBand.Critical;
            if (cvss >= 7.0) return AdvisoryBand.High;
            if (cvss >= 4.0) return AdvisoryBand.Medium;
            if (cvss > 0) return AdvisoryBand.Low;
            return AdvisoryBand.None;
        }

        public static AdvisoryBand BandOf(Advisory a)
        {
            return a == null ? AdvisoryBand.None : BandOf(a.Cvss, a.KnownExploited);
        }

        // The contract's Severity: Critical for KEV or CVSS 9 and up, Recommended from 4, Optional below; without a score the vendor's
        // rating of the update (Dell Criticality, Lenovo Severity) is kept.
        public static Severity SeverityOf(double cvss, bool kev, Severity vendor)
        {
            AdvisoryBand b = BandOf(cvss, kev);
            switch (b)
            {
                case AdvisoryBand.Critical: return Severity.Critical;
                case AdvisoryBand.High:
                case AdvisoryBand.Medium: return Severity.Recommended;
                case AdvisoryBand.Low: return Severity.Optional;
            }
            return vendor;
        }

        public static string BandWord(AdvisoryBand b)
        {
            switch (b)
            {
                case AdvisoryBand.Critical: return "critical";
                case AdvisoryBand.High: return "high";
                case AdvisoryBand.Medium: return "medium";
                case AdvisoryBand.Low: return "low";
            }
            return "";
        }

        public static string Score(double cvss)
        {
            return cvss > 0 ? cvss.ToString("0.0", CultureInfo.InvariantCulture) : null;
        }

        // The worst advisory first: known exploited, then score, then fixes before mentions, then id.
        public static void Sort(List<Advisory> l)
        {
            l.Sort(delegate (Advisory a, Advisory b)
            {
                if (a.KnownExploited != b.KnownExploited) return a.KnownExploited ? -1 : 1;
                if (a.Cvss != b.Cvss) return b.Cvss.CompareTo(a.Cvss);
                if (a.Confidence != b.Confidence) return a.Confidence == AdvisoryConfidence.Fixes ? -1 : 1;
                return string.CompareOrdinal(a.Id, b.Id);
            });
        }

        // The score to show: the highest one.
        public static double TopCvss(List<Advisory> l)
        {
            double m = 0;
            if (l != null) foreach (Advisory a in l) if (a.Cvss > m) m = a.Cvss;
            return m;
        }

        public static bool AnyKnownExploited(List<Advisory> l)
        {
            if (l != null) foreach (Advisory a in l) if (a.KnownExploited) return true;
            return false;
        }

        // For Smart updates (SecurityFixesSkipWait): known exploited, or a score at or above the threshold.
        public static bool MeetsSkipWait(List<Advisory> l, double threshold)
        {
            if (l == null) return false;
            foreach (Advisory a in l)
                if (a.KnownExploited || (a.Cvss > 0 && a.Cvss >= threshold)) return true;
            return false;
        }

        // Open (not yet installed) critical/high advisories of the available findings, for the PV1 field cves=.
        public static int CountOpenHigh(ScanResult scan, AdvisoryMap map)
        {
            int n = 0;
            if (scan == null || map == null) return 0;
            List<string> seen = new List<string>();
            foreach (UpdateFinding f in scan.Findings)
            {
                if (f.State != UpdateState.Available) continue;
                foreach (Advisory a in map.For(f.Update))
                {
                    AdvisoryBand b = BandOf(a);
                    if (b != AdvisoryBand.High && b != AdvisoryBand.Critical) continue;
                    if (seen.Contains(a.Id)) continue;
                    seen.Add(a.Id);
                    n++;
                }
            }
            return n;
        }

        // "CVE-2026-1234 \u00B7 8.1 \u00B7 known exploited"
        public static string ChipLine(Advisory a)
        {
            if (a == null) return "";
            StringBuilder b = new StringBuilder(a.Id);
            string sc = Score(a.Cvss);
            if (sc != null) b.Append(" \u00B7 ").Append(sc);
            if (a.KnownExploited) b.Append(" \u00B7 known exploited");
            return b.ToString();
        }

        // The text of the chip for one update, or null when there is nothing: the worst advisory and "+N" for the others.
        public static string Chip(List<Advisory> l)
        {
            if (l == null || l.Count == 0) return null;
            List<Advisory> s = new List<Advisory>(l);
            Sort(s);
            return "Security: " + ChipLine(s[0]) + (s.Count > 1 ? " (+" + (s.Count - 1) + ")" : "");
        }

        // True for the red chip (known exploited or critical score); the others are amber.
        public static bool ChipIsRed(List<Advisory> l)
        {
            if (l != null) foreach (Advisory a in l) if (BandOf(a) == AdvisoryBand.Critical) return true;
            return false;
        }

        // One line per advisory for the details: "Fixes INTEL-SA-01234 (CVE-2026-1, CVE-2026-2) \u00B7 8.1 high \u00B7 known exploited".
        public static string DetailLine(Advisory a)
        {
            if (a == null) return "";
            StringBuilder b = new StringBuilder(a.Confidence == AdvisoryConfidence.Fixes ? "Fixes " : "Mentions ");
            b.Append(a.Id);
            List<string> cves = new List<string>();
            foreach (string c in a.Cves) if (!string.Equals(c, a.Id, StringComparison.OrdinalIgnoreCase)) cves.Add(c);
            if (cves.Count > 0) b.Append(" (").Append(string.Join(", ", cves.ToArray())).Append(')');
            string sc = Score(a.Cvss);
            if (sc != null)
            {
                b.Append(" \u00B7 ").Append(sc);
                string w = BandWord(BandOf(a));
                if (w.Length > 0) b.Append(' ').Append(w);
            }
            if (a.KnownExploited) b.Append(" \u00B7 known exploited");
            return b.ToString();
        }

        // For the CLI scan text: "Fixes INTEL-SA-01234 (CVE-2026-1; 8.1); mentions CVE-2026-5678 (7.5, known exploited)". Null when none.
        public static string CliText(List<Advisory> l, int max)
        {
            if (l == null || l.Count == 0) return null;
            List<Advisory> s = new List<Advisory>(l);
            Sort(s);
            if (max < 1) max = 3;
            List<string> parts = new List<string>();
            for (int i = 0; i < s.Count && i < max; i++)
            {
                Advisory a = s[i];
                bool fix = a.Confidence == AdvisoryConfidence.Fixes;
                List<string> in1 = new List<string>();
                if (fix)
                    foreach (string c in a.Cves) if (!string.Equals(c, a.Id, StringComparison.OrdinalIgnoreCase) && in1.Count < 3) in1.Add(c);
                string sc = Score(a.Cvss);
                if (sc != null) in1.Add(sc);
                if (a.KnownExploited) in1.Add("known exploited");
                string inner = string.Join(", ", in1.ToArray());
                parts.Add((fix ? "Fixes " : "Mentions ") + a.Id + (inner.Length > 0 ? " (" + inner + ")" : ""));
            }
            string text = string.Join("; ", parts.ToArray());
            if (s.Count > max) text += " and " + (s.Count - max) + " more";
            return text;
        }
    }
}
