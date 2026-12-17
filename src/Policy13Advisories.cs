namespace PatchVice
{
    using System;
    using System.Globalization;

    // The policies of the security advisories (PatchVice 1.3).
    //   HKLM\SOFTWARE\Policies\PatchVice          Advisories (DWORD, default 1), AdvisoryOnline (DWORD, default 1)
    //   HKLM\SOFTWARE\Policies\PatchVice\Smart    SecurityFixesSkipWait (DWORD, default 0), SecuritySkipWaitCvss (DWORD 1-10, default 9)
    public static partial class Policy
    {
        public const string AdvisoriesName = "Advisories";
        public const string AdvisoryOnlineName = "AdvisoryOnline";
        public const string SecurityFixesSkipWaitName = "SecurityFixesSkipWait";
        public const string SecuritySkipWaitCvssName = "SecuritySkipWaitCvss";
        public const double DefaultSkipWaitCvss = 9.0;

        // Show which updates mention or fix security problems. Default on.
        public static bool Advisories { get { return FlagOn(Read(AdvisoriesName), true); } }

        // Fetch the Intel advisories, the CVE scores and the CISA list of known exploited vulnerabilities. Default on.
        // Off: only what the vendor's own update text says.
        public static bool AdvisoryOnline { get { return FlagOn(Read(AdvisoryOnlineName), true); } }

        // Smart updates: a security fix may skip the ring wait (KEV or CVSS at or above the threshold). Default off. Restart rules never change.
        public static bool SecurityFixesSkipWait { get { return FlagOn(SmartValue(SecurityFixesSkipWaitName), false); } }

        // The CVSS score from which a fix skips the wait. 1 to 10, default 9.
        public static double SecuritySkipWaitCvss
        {
            get
            {
                object v = SmartValue(SecuritySkipWaitCvssName);
                double d = DefaultSkipWaitCvss;
                if (v is int) d = (int)v;
                else if (v is uint) d = (uint)v;
                else if (v is long) d = (long)v;
                else
                {
                    string s = v as string;
                    double p;
                    if (s != null && double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out p)) d = p;
                }
                return d < 1 || d > 10 ? DefaultSkipWaitCvss : d;
            }
        }

        static bool FlagOn(object v, bool whenNotSet)
        {
            if (v is int) return (int)v != 0;
            if (v is uint) return (uint)v != 0;
            if (v is long) return (long)v != 0;
            return whenNotSet;
        }
    }
}
