namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Runtime.CompilerServices;

    // What the 1.3 parts add to a Smart updates run: security advisories (skip the ring wait), BIOS settings (a restart item) and
    // AutoRollback. Kept in this file so the 1.2 model files stay as they are.

    // The facts the planner needs besides the settings. Null in Plan() means none of this (as in 1.2).
    public sealed class SmartSecurity
    {
        public AdvisoryMap Map;
        // Policy SecurityFixesSkipWait and SecuritySkipWaitCvss.
        public bool SkipWait;
        public double Cvss = 9;
        // BIOS settings that differ and can be written (the plan of BiosSettingsService), and whether the policy enforces them.
        public int BiosChanges;
        public bool BiosEnforce;
        // 1.4 (A): the PC needs a newer BIOS before the 2023 Secure Boot certificates can be added; an Available BIOS then counts as a
        // security fix (reason "Secure Boot certificates") under the same policy SecurityFixesSkipWait.
        public bool SecureBootNeedsBios;
    }

    // The planner with the 1.3 facts. The real planner implements it; a fake planner of a test need not.
    public interface ISmartPlannerSecurity : ISmartPlanner
    {
        SmartPlan Plan(List<UpdateFinding> findings, SmartSettings settings, SmartState state, SmartSignals signals, DeviceInfo device, SmartSecurity security);
    }

    // What the BIOS settings of this PC say, for one run. Null from the agent's hook: no interface, or no desired value in the policy.
    public sealed class SmartBiosInfo
    {
        // Some setting has a desired value in the policy.
        public bool HasPolicy;
        // BiosReport.Differing, for the PV1 field bios=.
        public int Differing;
        // Settings that can be written at the next restart.
        public int Changes;
        public bool Enforce;
        // The planned changes ("Name=Value;..."), so that the same changes that never take do not ask for a restart again and again.
        public string Signature;
    }

    // How often the same BIOS settings changes asked for a restart of their own (in the restart window). A change that does not take
    // (a wrong password, a BIOS that refuses, a confirmation at the PC that nobody gives) would otherwise ask for a restart in every
    // window. After MaxAsks the changes only ride along with restarts that PatchVice makes anyway. Kept in Smart\biossettings.json.
    public static class SmartBiosAsks
    {
        public const int MaxAsks = 2;
        public const string FileName = "biossettings.json";

        // Pure: may these changes ask (again)? count is the new number of asks to keep when the answer is yes.
        public static bool Decide(string lastSignature, int lastCount, string signature, out int count)
        {
            string sig = signature ?? "";
            if (!string.Equals(lastSignature ?? "", sig, StringComparison.Ordinal)) { count = 1; return true; }
            if (lastCount < MaxAsks) { count = lastCount + 1; return true; }
            count = lastCount;
            return false;
        }

        // Reads the file, decides and, when yes, writes the new count. A file that cannot be read counts as none.
        public static bool Take(string path, string signature)
        {
            string last = null;
            int n = 0;
            try
            {
                System.IO.FileInfo fi = new System.IO.FileInfo(path);
                if (fi.Exists && fi.Length <= 16384)
                {
                    bool complete;
                    Dictionary<string, object> d = Json.Parse(System.IO.File.ReadAllText(path), out complete) as Dictionary<string, object>;
                    if (d != null && complete)
                    {
                        last = Json.Get(d, "signature") as string;
                        long? c = Json.Long(Json.Get(d, "asks"));
                        n = c.HasValue && c.Value > 0 && c.Value < 1000 ? (int)c.Value : 0;
                    }
                }
            }
            catch (Exception) { last = null; n = 0; }
            int count;
            if (!Decide(last, n, signature, out count)) return false;
            try
            {
                JsonWriter w = new JsonWriter(true);
                w.Begin(null).Str("signature", signature ?? "").Num("asks", count).End();
                SafeIo.WriteAtomic(path, new System.Text.UTF8Encoding(false).GetBytes(w.ToString() + "\n"));
            }
            catch (Exception) { }
            return true;
        }

        public static string SignatureOf(BiosPlan plan)
        {
            if (plan == null) return "";
            List<string> l = new List<string>();
            foreach (BiosChange c in plan.Changes) l.Add((c.VendorName ?? c.Name) + "=" + (c.VendorValue ?? ""));
            l.Sort(StringComparer.Ordinal);
            return string.Join(";", l.ToArray());
        }
    }

    public static class SmartSecurityRules
    {
        public const string Marker = "Security fix (";

        // True when this update may skip (part of) its ring wait because of a security fix.
        public static bool Skips(SmartSecurity sec, CatalogUpdate u)
        {
            if (sec == null || !sec.SkipWait || u == null) return false;
            if (SecureBootBios(sec, u)) return true; // 1.4 (A)
            if (sec.Map == null) return false;
            return AdvisoryRules.MeetsSkipWait(sec.Map.For(u), sec.Cvss);
        }

        // 1.4 (A): a BIOS update for a PC whose Secure Boot certificates wait for it.
        public static bool SecureBootBios(SmartSecurity sec, CatalogUpdate u)
        {
            return sec != null && sec.SecureBootNeedsBios && u != null && u.Kind == UpdateKind.Bios;
        }

        // "Security fix (CVE-2026-1234, known exploited)" or "Security fix (CVE-2026-1234, CVSS 9.8)": the advisory that decides.
        public static string Label(SmartSecurity sec, CatalogUpdate u)
        {
            if (SecureBootBios(sec, u)) return Marker + "Secure Boot certificates)"; // 1.4 (A)
            if (sec == null || sec.Map == null || u == null) return Marker + "security advisory)";
            List<Advisory> l = new List<Advisory>(sec.Map.For(u));
            AdvisoryRules.Sort(l);
            foreach (Advisory a in l)
            {
                if (!(a.KnownExploited || (a.Cvss > 0 && a.Cvss >= sec.Cvss))) continue;
                string id = a.Cves != null && a.Cves.Count > 0 ? a.Cves[0] : a.Id;
                string why = a.KnownExploited ? "known exploited" : "CVSS " + a.Cvss.ToString("0.0", CultureInfo.InvariantCulture);
                return Marker + id + ", " + why + ")";
            }
            return Marker + "security advisory)";
        }

        // The wait in days after the security rule: 0 for everything but BIOS, and for BIOS at most the Early ring's wait.
        public static int ReducedDays(UpdateKind kind, int days)
        {
            if (days <= 0) return 0;
            if (kind != UpdateKind.Bios) return 0;
            int early = SmartSettings.EarlyDays[2];
            return days < early ? days : early;
        }

        // "BIOS settings: 2 changes at the next restart." Without the enforce policy they are only reported: "2 differ from the policy".
        public static string BiosLine(int changes, bool enforce)
        {
            if (changes <= 0) return null;
            if (!enforce) return "BIOS settings: " + changes + (changes == 1 ? " differs" : " differ") + " from the policy (report only).";
            return "BIOS settings: " + SmartText.Count(changes, "change") + " at the next restart.";
        }

        public static bool IsSecurityText(string text)
        {
            return text != null && text.IndexOf(Marker, StringComparison.Ordinal) >= 0;
        }
    }

    // What a run adds to its status besides the 1.2 fields: the number of open high advisories (cves=) and of differing BIOS
    // settings (bios=). A null number means "not known" and is left out of the PV1 line. SmartModel.cs is fixed, so they live here.
    public static class SmartSecurityStatus
    {
        sealed class Box { public int? Cves; public int? Bios; }
        static readonly ConditionalWeakTable<SmartStatus, Box> table = new ConditionalWeakTable<SmartStatus, Box>();

        public static void Set(SmartStatus s, int? cves, int? bios)
        {
            if (s == null) return;
            table.Remove(s);
            if (cves.HasValue || bios.HasValue) table.Add(s, new Box { Cves = cves, Bios = bios });
        }

        public static int? Cves(SmartStatus s)
        {
            Box b;
            return s != null && table.TryGetValue(s, out b) ? b.Cves : null;
        }

        public static int? Bios(SmartStatus s)
        {
            Box b;
            return s != null && table.TryGetValue(s, out b) ? b.Bios : null;
        }
    }
}
