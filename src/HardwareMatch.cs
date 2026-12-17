namespace PatchVice
{
    using System;
    using System.Collections.Generic;

    // Matches catalog hardware ids against the ids of the installed devices, on '&' and '\' boundaries.
    public static class HardwareMatch
    {
        // Rank of a catalog id against one device: 0 none, 1 matches a compatible id, 2 VEN&DEV (or the id is a
        // prefix of a hardware id at a boundary), 3 includes SUBSYS, 4 includes REV or is exactly a hardware id.
        public static int Rank(string catalogId, InstalledDriver d)
        {
            if (string.IsNullOrEmpty(catalogId) || d == null) return 0;
            string c = Normalize(catalogId);
            int best = 0;
            foreach (string h in d.HardwareIds)
            {
                string n = Normalize(h);
                if (n == c) return 4;
                // Lenovo often writes an id without its bus ("VEN_8086&DEV_51CA&SUBSYS_231417AA" for "PCI\VEN_8086&DEV_51CA&...",
                // "VEN_10EC&DEV_0257" for "HDAUDIO\FUNC_01&VEN_10EC&DEV_0257&..."), as Lenovo's own tools match it inside the id.
                if (StartsAtBoundary(n, c) || (c.IndexOf('\\') < 0 && ContainsAtBoundary(n, c)))
                {
                    // A prefix that names only the maker ("PCI\VEN_8086", "USB\VID_0BDA") is no device: every Intel device would match.
                    int r = !NamesDevice(c) ? 1 : c.Contains("&REV_") ? 4 : c.Contains("&SUBSYS_") ? 3 : 2;
                    if (r > best) best = r;
                }
            }
            if (best > 0) return best;
            foreach (string h in d.CompatibleIds)
            {
                string n = Normalize(h);
                if (n == c || StartsAtBoundary(n, c)) return 1;
            }
            return 0;
        }

        // The device with the best rank for any of the ids, or null. rank and matchedId tell how.
        public static InstalledDriver Best(IEnumerable<string> catalogIds, IEnumerable<InstalledDriver> drivers, out int rank, out string matchedId)
        {
            rank = 0; matchedId = null;
            InstalledDriver best = null;
            foreach (string id in catalogIds)
                foreach (InstalledDriver d in drivers)
                {
                    int r = Rank(id, d);
                    if (r > rank) { rank = r; best = d; matchedId = id; }
                }
            return best;
        }

        // All devices that match one of the ids with at least minRank.
        public static List<InstalledDriver> All(IEnumerable<string> catalogIds, IEnumerable<InstalledDriver> drivers, int minRank)
        {
            List<InstalledDriver> l = new List<InstalledDriver>();
            foreach (InstalledDriver d in drivers)
                foreach (string id in catalogIds)
                    if (Rank(id, d) >= minRank) { l.Add(d); break; }
            return l;
        }

        // Upper case, trimmed, '/' as '\', no trailing '\' or '&'.
        public static string Normalize(string id)
        {
            if (id == null) return "";
            string s = id.Trim().ToUpperInvariant().Replace('/', '\\');
            while (s.EndsWith("\\") || s.EndsWith("&")) s = s.Substring(0, s.Length - 1);
            return s;
        }

        // Dell PCIInfo: PCI\VEN_<vendorID>&DEV_<deviceID>[&SUBSYS_<subDeviceID><subVendorID>].
        public static string FromPci(string vendorId, string deviceId, string subVendorId, string subDeviceId)
        {
            if (string.IsNullOrEmpty(vendorId) || string.IsNullOrEmpty(deviceId)) return null;
            string s = "PCI\\VEN_" + vendorId.ToUpperInvariant() + "&DEV_" + deviceId.ToUpperInvariant();
            if (!string.IsNullOrEmpty(subVendorId) && !string.IsNullOrEmpty(subDeviceId))
                s += "&SUBSYS_" + subDeviceId.ToUpperInvariant() + subVendorId.ToUpperInvariant();
            return s;
        }

        // True when the id has a part after the maker: "PCI\VEN_8086&DEV_A0F0", not "PCI\VEN_8086".
        static bool NamesDevice(string id)
        {
            int slash = id.IndexOf('\\');
            string rest = slash >= 0 ? id.Substring(slash + 1) : id;
            return rest.IndexOf('&') > 0;
        }

        // The id without a bus appears inside a full id, after the bus ('\\') or after '&', and ends at '&', '\\' or the end.
        static bool ContainsAtBoundary(string full, string part)
        {
            if (part.Length == 0) return false;
            int from = 0;
            while (true)
            {
                int i = full.IndexOf(part, from, StringComparison.Ordinal);
                if (i < 0) return false;
                bool before = i > 0 && (full[i - 1] == '\\' || full[i - 1] == '&');
                int end = i + part.Length;
                bool after = end == full.Length || full[end] == '&' || full[end] == '\\';
                if (before && after) return true;
                from = i + 1;
            }
        }

        static bool StartsAtBoundary(string full, string prefix)
        {
            if (!full.StartsWith(prefix, StringComparison.Ordinal)) return false;
            if (full.Length == prefix.Length) return true;
            char next = full[prefix.Length];
            return next == '&' || next == '\\';
        }
    }
}
