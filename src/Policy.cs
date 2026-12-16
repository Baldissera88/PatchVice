namespace PatchVice
{
    using System;
    using System.Collections.Generic;

    // The policies of PatchVice as typed properties, read from HKLM\SOFTWARE\Policies\PatchVice, and for a policy set for the
    // user from HKCU\SOFTWARE\Policies\PatchVice (the machine value wins). The ADMX is policy/PatchVice.admx.
    // Nothing is cached: every call reads the registry again, so a change takes effect at once. Tests set Policy.Source.
    public static partial class Policy
    {
        // The kinds of update a policy can name, in the words of AllowedKinds.
        public static readonly string[] KindNames = { "bios", "driver", "firmware", "software", "dock" };

        // No installs and no publishing: scan, show and report only.
        public static bool ReadOnly { get { return IsOn(PolicyNames.ReadOnly); } }

        // BIOS updates are not offered and not installed.
        public static bool DisableBiosUpdates { get { return IsOn(PolicyNames.DisableBiosUpdates); } }

        // No install on battery. A BIOS update needs AC power whatever this says.
        public static bool RequireAcPower { get { return IsOn(PolicyNames.RequireAcPower); } }

        public static bool DisableUpdateCheck { get { return IsOn(PolicyNames.DisableUpdateCheck); } }

        public static bool DisableUsageData { get { return IsOn(PolicyNames.DisableUsageData); } }

        public static bool DisableGraphSignIn { get { return IsOn(PolicyNames.DisableGraphSignIn); } }

        // The text of AllowedKinds as the administrator wrote it, or null when it is not set.
        public static string AllowedKinds { get { return Text(PolicyNames.AllowedKinds); } }

        // The kinds AllowedKinds names, lower case, in the order written, without duplicates and without words that are not a kind.
        // Null when the policy is not set. An empty list (a policy with only unknown words) means nothing is allowed.
        public static string[] AllowedKindList
        {
            get { return ParseKinds(AllowedKinds); }
        }

        public static string[] ParseKinds(string text)
        {
            if (text == null) return null;
            List<string> l = new List<string>();
            foreach (string part in text.Split(',', ';', ' '))
            {
                string k = part.Trim().ToLowerInvariant();
                if (k == "drivers") k = "driver";
                if (k == "docks") k = "dock";
                if (Array.IndexOf(KindNames, k) >= 0 && !l.Contains(k)) l.Add(k);
            }
            return l.ToArray();
        }

        // Whether updates of a kind ("bios", "driver", "firmware", "software", "dock") may be offered and installed. A kind that
        // is not one of the five (Other) is allowed only when AllowedKinds is not set.
        public static bool AllowsKind(string kind)
        {
            string k = (kind ?? "").Trim().ToLowerInvariant();
            if (k == "bios" && DisableBiosUpdates) return false;
            string[] list = AllowedKindList;
            if (list == null) return true;
            return Array.IndexOf(list, k) >= 0;
        }

        public static bool AllowsKind(UpdateKind kind)
        {
            return AllowsKind(kind.ToString());
        }

        // An https mirror of the catalog of a vendor, or null when none is set or the value is not an https address.
        public static string DellCatalogUrl { get { return Https(PolicyNames.DellCatalogUrl); } }
        public static string HpCatalogUrl { get { return Https(PolicyNames.HpCatalogUrl); } }
        public static string LenovoCatalogUrl { get { return Https(PolicyNames.LenovoCatalogUrl); } }

        public static string CatalogUrl(Vendor vendor)
        {
            switch (vendor)
            {
                case Vendor.Dell: return DellCatalogUrl;
                case Vendor.HP: return HpCatalogUrl;
                case Vendor.Lenovo: return LenovoCatalogUrl;
            }
            return null;
        }

        // The host names of the three mirror addresses, lower case. WebHttp trusts them besides the vendor hosts.
        public static List<string> MirrorHosts()
        {
            List<string> l = new List<string>();
            foreach (string url in new string[] { DellCatalogUrl, HpCatalogUrl, LenovoCatalogUrl })
            {
                if (url == null) continue;
                Uri u;
                if (Uri.TryCreate(url, UriKind.Absolute, out u) && !l.Contains(u.Host.ToLowerInvariant())) l.Add(u.Host.ToLowerInvariant());
            }
            return l;
        }

        static string Https(string name)
        {
            string s = Text(name);
            if (s == null) return null;
            Uri u;
            if (!Uri.TryCreate(s, UriKind.Absolute, out u)) return null;
            if (u.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(u.UserInfo)) return null;
            return u.AbsoluteUri;
        }
    }
}
