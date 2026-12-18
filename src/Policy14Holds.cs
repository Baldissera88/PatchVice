namespace PatchVice
{
    using System;
    using System.Globalization;

    // The policies of the fleet auto-hold (PatchVice 1.4).
    //   HKLM\SOFTWARE\Policies\PatchVice\Smart    HoldFeed (REG_SZ: https address or share path), HoldFeedMaxAgeDays (DWORD 1-365, default 14)
    //   HKLM\SOFTWARE\Policies\PatchVice          AutoHoldMinFailures (DWORD 1-100, default 2), AutoHoldFailRatePercent (DWORD 1-100, default 10)
    // The first two are read by the Smart updates agent on every PC. The last two are read by Fleet and /fleetholds on the administrator's PC.
    public static partial class Policy
    {
        public const string HoldFeedName = "HoldFeed";
        public const string HoldFeedMaxAgeDaysName = "HoldFeedMaxAgeDays";
        public const string AutoHoldMinFailuresName = "AutoHoldMinFailures";
        public const string AutoHoldFailRatePercentName = "AutoHoldFailRatePercent";
        public const int DefaultHoldFeedMaxAgeDays = 14;
        public const int DefaultAutoHoldMinFailures = 2;
        public const int DefaultAutoHoldFailRatePercent = 10;

        // Where the hold feed is: an https address, or a UNC or local path of the file (or of a folder with PatchVice-holds.json). Null: no feed.
        public static string HoldFeed
        {
            get
            {
                string s = SmartValue(HoldFeedName) as string;
                if (s == null) return null;
                s = s.Trim();
                return s.Length == 0 || s.Length > 1000 ? null : s;
            }
        }

        // How long the last good copy of the feed is used when the feed cannot be read. 1 to 365 days, default 14.
        public static int HoldFeedMaxAgeDays { get { return Clamp(SmartValue(HoldFeedMaxAgeDaysName), 1, 365, DefaultHoldFeedMaxAgeDays); } }

        // An update is held when it failed on at least this many PCs of the Pilot and Early rings. 1 to 100, default 2.
        public static int AutoHoldMinFailures { get { return Clamp(Read(AutoHoldMinFailuresName), 1, 100, DefaultAutoHoldMinFailures); } }

        // ... and failed on at least this part (percent) of the PCs that tried it. 1 to 100, default 10.
        public static int AutoHoldFailRatePercent { get { return Clamp(Read(AutoHoldFailRatePercentName), 1, 100, DefaultAutoHoldFailRatePercent); } }

        static int Clamp(object v, int min, int max, int fallback)
        {
            long n;
            if (v is int) n = (int)v;
            else if (v is uint) n = (uint)v;
            else if (v is long) n = (long)v;
            else
            {
                string s = v as string;
                if (s == null || !long.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return fallback;
            }
            return n < min || n > max ? fallback : (int)n;
        }
    }
}
