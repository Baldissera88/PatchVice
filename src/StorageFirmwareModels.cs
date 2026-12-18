namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Text.RegularExpressions;

    // One drive model named in a text: an ordering code ("MZVL2512HDJD") or a short product name ("PM9A1A", "PC801").
    public sealed class StorageModelRef
    {
        public string Brand;
        // Upper case letters and digits only.
        public string Key;
        // True for an ordering code (long), false for a product name (short).
        public bool Ordering;
    }

    // Finds SSD makers and model numbers in free text (a package title, description or readme, or the model Windows reports for a disk).
    public static class StorageModels
    {
        public const string Samsung = "Samsung", Hynix = "SK hynix", Kioxia = "KIOXIA", Micron = "Micron", Wd = "Western Digital", Intel = "Intel";

        static readonly Regex[] BrandWords =
        {
            new Regex(@"\bSAMSUNG\b", RegexOptions.IgnoreCase),
            new Regex(@"\b(?:SK\s*HYNIX|HYNIX)\b", RegexOptions.IgnoreCase),
            new Regex(@"\b(?:KIOXIA|TOSHIBA)\b", RegexOptions.IgnoreCase),
            new Regex(@"\b(?:MICRON|CRUCIAL)\b", RegexOptions.IgnoreCase),
            new Regex(@"\b(?:WDC|WD|WESTERN\s+DIGITAL|SANDISK)\b", RegexOptions.IgnoreCase),
            new Regex(@"\b(?:INTEL|SOLIDIGM)\b", RegexOptions.IgnoreCase)
        };
        static readonly string[] BrandNames = { Samsung, Hynix, Kioxia, Micron, Wd, Intel };

        // Ordering codes: brand, pattern.
        static readonly KeyValuePair<string, Regex>[] Codes =
        {
            new KeyValuePair<string, Regex>(Samsung, new Regex(@"\bMZ[A-Z0-9]{6,12}")),
            new KeyValuePair<string, Regex>(Hynix, new Regex(@"\bHFS[A-Z0-9]{8,14}")),
            new KeyValuePair<string, Regex>(Kioxia, new Regex(@"\bK[XB]G\d[A-Z0-9]{5,12}")),
            new KeyValuePair<string, Regex>(Micron, new Regex(@"\bMTFD[A-Z0-9]{6,12}")),
            new KeyValuePair<string, Regex>(Wd, new Regex(@"\bSDDPN[A-Z0-9]{5,12}")),
            new KeyValuePair<string, Regex>(Intel, new Regex(@"\bSSDPE[A-Z0-9]{5,12}"))
        };

        // Product names.
        static readonly KeyValuePair<string, Regex>[] Names =
        {
            new KeyValuePair<string, Regex>(Samsung, new Regex(@"\bPM\d[A-Z0-9]{2,3}\b")),
            new KeyValuePair<string, Regex>(Hynix, new Regex(@"\b(?:PC|BC)\d{3}[A-Z]?\b")),
            new KeyValuePair<string, Regex>(Kioxia, new Regex(@"\b(?:XG|BG|XD)\d{1,2}\b")),
            new KeyValuePair<string, Regex>(Wd, new Regex(@"\bSN\d{3}[A-Z]?\b"))
        };
        static readonly Regex MicronNames = new Regex(@"\b(?:2200|2210|2300|2400|2450|2500|2550|3400|3500)\b");

        // Separators that glue words together in hardware ids and file names become spaces, and the case is folded.
        static string Prepare(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string t = text.Length > 200000 ? text.Substring(0, 200000) : text;
            t = Regex.Replace(t, @"<[^>]*>", " ");
            t = Regex.Replace(t, @"[_\\/&;,()\[\]{}:=|]", " ");
            return t.ToUpperInvariant();
        }

        // The makers named in the text, in the order of the list above.
        public static List<string> Brands(string text)
        {
            List<string> l = new List<string>();
            string t = Prepare(text);
            for (int i = 0; i < BrandWords.Length; i++)
                if (BrandWords[i].IsMatch(t) && !l.Contains(BrandNames[i])) l.Add(BrandNames[i]);
            foreach (StorageModelRef r in Extract(text))
                if (r.Brand != null && !l.Contains(r.Brand)) l.Add(r.Brand);
            return l;
        }

        // The model numbers in the text (ordering codes first, then names), without repeats.
        public static List<StorageModelRef> Extract(string text)
        {
            List<StorageModelRef> l = new List<StorageModelRef>();
            string t = Prepare(text);
            if (t.Length == 0) return l;
            foreach (KeyValuePair<string, Regex> c in Codes)
                foreach (Match m in c.Value.Matches(t)) Add(l, c.Key, m.Value, true);
            foreach (KeyValuePair<string, Regex> c in Names)
                foreach (Match m in c.Value.Matches(t)) Add(l, c.Key, m.Value, false);
            if (BrandWords[3].IsMatch(t))
                foreach (Match m in MicronNames.Matches(t)) Add(l, Micron, m.Value, false);
            return l;
        }

        static void Add(List<StorageModelRef> l, string brand, string key, bool ordering)
        {
            foreach (StorageModelRef r in l) if (r.Key == key) return;
            StorageModelRef n = new StorageModelRef();
            n.Brand = brand; n.Key = key; n.Ordering = ordering;
            l.Add(n);
        }

        // Two keys of the same kind name the same drive: names must be equal; ordering codes may differ in a suffix (the drive adds
        // a revision after the code), when the shorter has at least 8 characters.
        public static bool Same(StorageModelRef a, StorageModelRef b)
        {
            if (a == null || b == null || a.Ordering != b.Ordering) return false;
            if (a.Key == b.Key) return true;
            if (!a.Ordering) return false;
            string s = a.Key.Length <= b.Key.Length ? a.Key : b.Key;
            string l = a.Key.Length <= b.Key.Length ? b.Key : a.Key;
            return s.Length >= 8 && l.StartsWith(s, StringComparison.Ordinal);
        }

        // "Samsung PM9A1a MZVL2512HDJD" as people read it, from a list of refs and brands.
        public static string Describe(List<string> brands, List<StorageModelRef> refs)
        {
            StringBuilder sb = new StringBuilder();
            if (brands != null && brands.Count > 0) sb.Append(string.Join(" or ", brands.ToArray()));
            if (refs != null && refs.Count > 0)
            {
                if (sb.Length > 0) sb.Append(" ");
                List<string> k = new List<string>();
                foreach (StorageModelRef r in refs) if (k.Count < 3) k.Add(r.Key);
                sb.Append(string.Join("/", k.ToArray()));
            }
            return sb.ToString();
        }
    }
}
