namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Text.RegularExpressions;

    // Maps an Intel CSAF fix ("Intel(R) Wireless Bluetooth(R) before version 23.60") to a finding of this PC. Conservative: the product
    // must clearly be the same kind of component (and the same model number when the advisory names one), the vendor must be Intel,
    // and the versions must compare: the update at or above the fixed version, the installed driver below it.
    public static class AdvisoryIntel
    {
        // Component families: a word list per family, matched on whole words of the normalized text.
        static readonly string[][] Families =
        {
            new string[] { "bluetooth", "bluetooth" },
            new string[] { "wifi", "wifi", "wi fi", "wlan", "proset wireless", "wireless lan", "wireless adapter", "wireless network" },
            new string[] { "graphics", "graphics", "iris", "uhd" },
            new string[] { "me", "management engine", "csme", "converged security", "trusted execution engine", "txe" },
            new string[] { "amt", "active management technology", "amt" },
            new string[] { "ethernet", "ethernet", "gigabit network", "i219", "i225", "i226", "i210" },
            new string[] { "thunderbolt", "thunderbolt" },
            new string[] { "rst", "rapid storage", "optane", "volume management", "vmd" },
            new string[] { "dptf", "dynamic platform and thermal", "dptf", "dynamic tuning", "dynamic application loader" },
            new string[] { "audio", "smart sound", "smartsound" },
            new string[] { "chipset", "chipset device software", "chipset inf" }
        };

        static readonly Regex RxModel = new Regex(@"^[a-z]{1,3}\d{3,4}[a-z]{0,2}$");

        public static string Normalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.ToLowerInvariant().Replace("(r)", " ").Replace("(tm)", " ").Replace("\u00AE", " ").Replace("\u2122", " ");
            StringBuilder b = new StringBuilder(" ");
            foreach (char c in s) b.Append(char.IsLetterOrDigit(c) ? c : ' ');
            return Regex.Replace(b.ToString(), @"\s+", " ") + " ";
        }

        // The component families a normalized text names. Wireless Bluetooth is Bluetooth, not Wi-Fi.
        public static List<string> FamiliesOf(string normalized)
        {
            List<string> l = new List<string>();
            foreach (string[] f in Families)
                for (int i = 1; i < f.Length; i++)
                    if (normalized.Contains(" " + f[i] + " "))
                    {
                        if (!l.Contains(f[0])) l.Add(f[0]);
                        break;
                    }
            if (l.Contains("bluetooth") && l.Contains("wifi") && !normalized.Contains(" wi fi ") && !normalized.Contains(" wifi ") && !normalized.Contains(" wlan "))
                l.Remove("wifi");
            return l;
        }

        // Model-like words of a name: "ax211", "i225", "be200".
        public static List<string> ModelTokens(string normalized)
        {
            List<string> l = new List<string>();
            foreach (string t in normalized.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (RxModel.IsMatch(t) && !l.Contains(t)) l.Add(t);
            return l;
        }

        // What the finding says about the component: title, category, the driver's name and provider (not the long text, which names other vendors' parts).
        public static string DeviceText(UpdateFinding f)
        {
            StringBuilder b = new StringBuilder();
            if (f == null || f.Update == null) return "";
            b.Append(f.Update.Title).Append(' ').Append(f.Update.Category);
            if (f.MatchedDriver != null)
                b.Append(' ').Append(f.MatchedDriver.DeviceName).Append(' ').Append(f.MatchedDriver.Provider).Append(' ').Append(f.MatchedDriver.Manufacturer);
            return b.ToString();
        }

        public static bool IsIntel(UpdateFinding f)
        {
            if (f == null || f.Update == null) return false;
            if (Normalize(DeviceText(f)).Contains(" intel ")) return true;
            foreach (string h in f.Update.HardwareIds)
                if (h != null && h.IndexOf("VEN_8086", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (f.MatchedDriver != null)
                foreach (string h in f.MatchedDriver.HardwareIds)
                    if (h != null && h.IndexOf("VEN_8086", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        // True when the advisory's fix is in this update for this PC: same component, update version at or above the fixed one,
        // installed version known and below it.
        public static bool Fixes(AdvisoryJson.CsafFix fix, UpdateFinding f)
        {
            if (fix == null || f == null || f.Update == null || f.State != UpdateState.Available) return false;
            if (!IsIntel(f)) return false;
            string pn = Normalize(fix.Product);
            string dn = Normalize(DeviceText(f));
            List<string> pf = FamiliesOf(pn);
            if (pf.Count == 0) return false;
            List<string> df = FamiliesOf(dn);
            bool same = false;
            foreach (string x in pf) if (df.Contains(x)) same = true;
            if (!same) return false;
            List<string> models = ModelTokens(pn);
            if (models.Count > 0)
            {
                bool any = false;
                foreach (string m in models) if (dn.Contains(" " + m + " ")) any = true;
                if (!any) return false;
            }
            int? upd = Versions.TryCompare(f.Update.CompareVersion ?? f.Update.Version, fix.FixedVersion);
            if (!upd.HasValue || upd.Value < 0) return false;
            int? inst = Versions.TryCompare(f.InstalledVersion, fix.FixedVersion);
            return inst.HasValue && inst.Value < 0;
        }
    }
}
