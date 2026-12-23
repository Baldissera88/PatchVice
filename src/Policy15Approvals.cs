namespace PatchVice
{
    using System;
    using System.Collections.Generic;

    // The policies of approve first (PatchVice 1.5), under HKLM\SOFTWARE\Policies\PatchVice\Smart:
    //   RequireApproval (DWORD 0/1, default 0), ApprovalFeed (REG_SZ: https address or share path),
    //   ApprovalFeedMaxAgeDays (DWORD 1-365, default 14), ApprovalRings (REG_SZ: ring names, default Early,Broad)
    public static partial class Policy
    {
        public const string RequireApprovalName = "RequireApproval";
        public const string ApprovalFeedName = "ApprovalFeed";
        public const string ApprovalFeedMaxAgeDaysName = "ApprovalFeedMaxAgeDays";
        public const string ApprovalRingsName = "ApprovalRings";
        public const int DefaultApprovalFeedMaxAgeDays = 14;

        // Updates of the rings in ApprovalRings install only when the approval list names them.
        // 1.5 review: a value that is there and is not a plain "no" (0, "0", false, no, off) means required, so a typing mistake
        // never switches approve first off.
        public static bool RequireApproval { get { bool clean; return ApprovalRequired(SmartValue(RequireApprovalName), out clean); } }

        // One sentence for the log when RequireApproval is set to something else than 0 or 1; null when it is clean or not set.
        public static string RequireApprovalNote
        {
            get
            {
                bool clean;
                bool on = ApprovalRequired(SmartValue(RequireApprovalName), out clean);
                if (clean) return null;
                return "The policy RequireApproval is not 0 or 1. It is read as " + (on ? "1: updates need approval." : "0: updates need no approval.");
            }
        }

        public static bool ApprovalRequired(object v, out bool clean)
        {
            clean = true;
            if (v == null) return false;
            long n;
            if (v is int) n = (int)v;
            else if (v is uint) n = (uint)v;
            else if (v is long) n = (long)v;
            else
            {
                string s = v as string;
                if (s == null) { clean = false; return true; }
                s = s.Trim();
                if (s == "0") return false;
                if (s == "1") return true;
                clean = false;
                return !(string.Equals(s, "false", StringComparison.OrdinalIgnoreCase) || string.Equals(s, "no", StringComparison.OrdinalIgnoreCase) || string.Equals(s, "off", StringComparison.OrdinalIgnoreCase));
            }
            if (n == 0) return false;
            if (n == 1) return true;
            clean = false;
            return true;
        }

        // 1.5 review: a number outside the range goes to the nearest limit; only a value that is no number gives the default.
        static int Nearest(object v, int min, int max, int fallback)
        {
            long n;
            if (v is int) n = (int)v;
            else if (v is uint) n = (uint)v;
            else if (v is long) n = (long)v;
            else
            {
                string s = v as string;
                if (s == null || !long.TryParse(s.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out n)) return fallback;
            }
            return n < min ? min : n > max ? max : (int)n;
        }

        // Where the approval list is: an https address, or a UNC or local path of the file (or of a folder with PatchVice-approvals.json).
        public static string ApprovalFeed
        {
            get
            {
                string s = SmartValue(ApprovalFeedName) as string;
                if (s == null) return null;
                s = s.Trim();
                return s.Length == 0 || s.Length > 1000 ? null : s;
            }
        }

        // How long the last good copy of the list is used when the list cannot be read.
        public static int ApprovalFeedMaxAgeDays { get { return Nearest(SmartValue(ApprovalFeedMaxAgeDaysName), 1, 365, DefaultApprovalFeedMaxAgeDays); } }

        // The rings that need approval. A word that is not a ring is a typing mistake: Early and Broad are then kept as well, so a
        // mistake never lets a ring install without approval.
        public static List<Ring> ApprovalRings
        {
            get
            {
                object v = SmartValue(ApprovalRingsName);
                string[] many = v as string[];
                string text = many != null ? string.Join(",", many) : v as string;
                List<Ring> l = new List<Ring>();
                bool unknown = false;
                foreach (string raw in (text ?? "").Split(new char[] { ',', ';', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    bool found = false;
                    foreach (Ring r in new Ring[] { Ring.Pilot, Ring.Early, Ring.Broad })
                        if (string.Equals(raw, r.ToString(), StringComparison.OrdinalIgnoreCase))
                        {
                            found = true;
                            if (!l.Contains(r)) l.Add(r);
                        }
                    if (!found) unknown = true;
                }
                if (unknown || l.Count == 0)
                {
                    if (!l.Contains(Ring.Early)) l.Add(Ring.Early);
                    if (!l.Contains(Ring.Broad)) l.Add(Ring.Broad);
                }
                return l;
            }
        }
    }
}
