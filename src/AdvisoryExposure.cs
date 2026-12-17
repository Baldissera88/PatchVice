namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;

    // One remembered fact: this BIOS version of this model mentioned this advisory. The catalogs carry only the newest BIOS, so the
    // earliest version seen is the best known "first fixed" version (the real one may be older): exposure is "at most".
    public sealed class AdvisorySeen
    {
        public string Id;
        public List<string> Cves = new List<string>();
        public double Cvss;
        public bool KnownExploited;
        // Vendor name + "|" + the model as the fleet list shows it (Lenovo: the machine type).
        public string ModelKey;
        public string Version;
        public DateTime SeenOn;
    }

    // %ProgramData%\PatchVice\Cache\advisories-seen.json
    public sealed class AdvisorySeenStore
    {
        public const int MaxEntries = 5000;
        readonly string path;
        public List<AdvisorySeen> Items = new List<AdvisorySeen>();

        public AdvisorySeenStore(string path)
        {
            this.path = path;
        }

        public static string DefaultPath { get { return Path.Combine(ProgramDataAcl.Cache, "advisories-seen.json"); } }

        // The model as the fleet list names it: Lenovo by machine type, Dell and HP by model name.
        public static string ModelKey(DeviceInfo d)
        {
            if (d == null) return null;
            string m = d.Vendor == Vendor.Lenovo ? d.SystemId : (d.FriendlyModel ?? d.Model);
            return string.IsNullOrEmpty(m) ? null : Vendors.Name(d.Vendor) + "|" + m.Trim();
        }

        public bool Load()
        {
            Items = new List<AdvisorySeen>();
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return true;
            try
            {
                string text = System.Text.Encoding.UTF8.GetString(SafeIo.ReadLimited(path, SafeIo.MaxSmallFile));
                Dictionary<string, object> root = Json.Parse(text) as Dictionary<string, object>;
                List<object> list = root == null ? null : Json.Get(root, "items") as List<object>;
                if (list == null) throw new InvalidDataException("not an advisories-seen file");
                foreach (object o in list)
                {
                    Dictionary<string, object> d = o as Dictionary<string, object>;
                    if (d == null) continue;
                    AdvisorySeen s = new AdvisorySeen();
                    s.Id = AdvisoryJson.Str(Json.Get(d, "id"));
                    s.ModelKey = AdvisoryJson.Str(Json.Get(d, "model"));
                    s.Version = AdvisoryJson.Str(Json.Get(d, "version"));
                    if (s.Id == null || s.ModelKey == null || s.Version == null) continue;
                    s.Cvss = AdvisoryJson.Num(Json.Get(d, "cvss"));
                    s.KnownExploited = Json.Get(d, "kev") is bool && (bool)Json.Get(d, "kev");
                    s.SeenOn = AdvisoryJson.Date(Json.Get(d, "seen")) ?? DateTime.UtcNow.Date;
                    List<object> cl = Json.Get(d, "cves") as List<object>;
                    if (cl != null) foreach (object c in cl) { string cs = AdvisoryJson.Str(c); if (cs != null && AdvisoryExtractor.IsCveId(cs)) s.Cves.Add(cs.ToUpperInvariant()); }
                    Items.Add(s);
                }
                return true;
            }
            catch (Exception)
            {
                // A file that cannot be read is kept aside and the store starts empty.
                try { SafeIo.Quarantine(path); } catch (Exception) { }
                Items = new List<AdvisorySeen>();
                return false;
            }
        }

        public void Save()
        {
            if (string.IsNullOrEmpty(path)) return;
            JsonWriter w = new JsonWriter();
            w.Begin(null);
            w.Num("schema", 1);
            w.BeginArray("items");
            foreach (AdvisorySeen s in Items)
            {
                w.Begin(null);
                w.Str("id", s.Id);
                w.Str("model", s.ModelKey);
                w.Str("version", s.Version);
                w.Str("seen", s.SeenOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                w.Num("cvss", s.Cvss);
                w.Bool("kev", s.KnownExploited);
                w.BeginArray("cves");
                foreach (string c in s.Cves) w.Str(null, c);
                w.End();
                w.End();
            }
            w.End();
            w.End();
            SafeIo.WriteAtomic(path, w.ToString(), new UTF8Encoding(false));
        }

        // Remembers the version for an advisory and model; keeps the lowest version that compares. True when something changed.
        public bool Record(Advisory a, string modelKey, string version, DateTime today)
        {
            if (a == null || string.IsNullOrEmpty(a.Id) || string.IsNullOrEmpty(modelKey) || string.IsNullOrEmpty(version)) return false;
            foreach (AdvisorySeen s in Items)
            {
                if (!string.Equals(s.Id, a.Id, StringComparison.OrdinalIgnoreCase) || !string.Equals(s.ModelKey, modelKey, StringComparison.OrdinalIgnoreCase)) continue;
                bool changed = false;
                int? c = Versions.TryCompare(version, s.Version);
                if (c.HasValue && c.Value < 0) { s.Version = version; s.SeenOn = today; changed = true; }
                if (a.Cvss > s.Cvss) { s.Cvss = a.Cvss; changed = true; }
                if (a.KnownExploited && !s.KnownExploited) { s.KnownExploited = true; changed = true; }
                foreach (string cve in a.Cves) if (!s.Cves.Contains(cve)) { s.Cves.Add(cve); changed = true; }
                return changed;
            }
            if (Items.Count >= MaxEntries) return false;
            AdvisorySeen n = new AdvisorySeen();
            n.Id = a.Id;
            n.Cves.AddRange(a.Cves);
            n.Cvss = a.Cvss;
            n.KnownExploited = a.KnownExploited;
            n.ModelKey = modelKey;
            n.Version = version;
            n.SeenOn = today;
            Items.Add(n);
            return true;
        }

        // Records the advisories of the BIOS updates of a scan. Returns true when the store changed (then Save it).
        public bool RecordScan(ScanResult scan, AdvisoryMap map, DateTime today)
        {
            if (scan == null || map == null) return false;
            string key = ModelKey(scan.Device);
            if (key == null) return false;
            bool changed = false;
            foreach (UpdateFinding f in scan.Findings)
            {
                if (f.Update == null || f.Update.Kind != UpdateKind.Bios) continue;
                string ver = f.Update.CompareVersion ?? f.Update.Version;
                foreach (Advisory a in map.For(f.Update))
                    if (Record(a, key, ver, today)) changed = true;
            }
            return changed;
        }
    }

    public sealed class AdvisoryExposure
    {
        public string Id;
        public List<string> Cves = new List<string>();
        public double Cvss;
        public bool KnownExploited;
        // PCs of the models concerned.
        public int Total;
        // PCs whose BIOS is below the earliest version seen: at most this many are exposed.
        public int AtMostExposed;
        // PCs that do not report a BIOS version or whose version cannot be compared.
        public int Unknown;
        public List<string> Models = new List<string>();

        public string Text
        {
            get
            {
                string s = "At most " + AtMostExposed + " of " + Total + " PCs";
                if (Unknown > 0) s += ", " + Unknown + " unknown";
                return s;
            }
        }
    }

    // Pure: the fleet's BIOS versions per model against the earliest version seen for each advisory.
    public static class AdvisoryExposureCalc
    {
        public static bool ModelMatches(string modelKey, FleetModel m)
        {
            if (m == null || string.IsNullOrEmpty(modelKey)) return false;
            int bar = modelKey.IndexOf('|');
            if (bar < 0) return false;
            string vendor = modelKey.Substring(0, bar), model = modelKey.Substring(bar + 1);
            if (!string.Equals(vendor, Vendors.Name(m.Vendor), StringComparison.OrdinalIgnoreCase)) return false;
            if (string.Equals(model, m.Model, StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrEmpty(m.SystemIdGuess) && string.Equals(model, m.SystemIdGuess, StringComparison.OrdinalIgnoreCase)) return true;
            // Lenovo machine type against the full model strings ("21HD0043MD").
            foreach (string n in m.ModelNames)
                if (n != null && vendor.Equals("Lenovo", StringComparison.OrdinalIgnoreCase) && n.StartsWith(model, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static List<AdvisoryExposure> Compute(IEnumerable<FleetModel> models, AdvisorySeenStore store)
        {
            List<AdvisoryExposure> result = new List<AdvisoryExposure>();
            if (models == null || store == null) return result;
            List<FleetModel> fleet = new List<FleetModel>(models);
            Dictionary<string, AdvisoryExposure> byId = new Dictionary<string, AdvisoryExposure>(StringComparer.OrdinalIgnoreCase);
            foreach (AdvisorySeen s in store.Items)
            {
                foreach (FleetModel m in fleet)
                {
                    if (!ModelMatches(s.ModelKey, m)) continue;
                    AdvisoryExposure x;
                    if (!byId.TryGetValue(s.Id, out x))
                    {
                        x = new AdvisoryExposure();
                        x.Id = s.Id;
                        byId[s.Id] = x;
                        result.Add(x);
                    }
                    foreach (string c in s.Cves) if (!x.Cves.Contains(c)) x.Cves.Add(c);
                    if (s.Cvss > x.Cvss) x.Cvss = s.Cvss;
                    if (s.KnownExploited) x.KnownExploited = true;
                    if (!x.Models.Contains(m.Model)) x.Models.Add(m.Model);
                    x.Total += m.DeviceCount;
                    foreach (KeyValuePair<string, int> kv in m.BiosVersions)
                    {
                        int? c = Versions.TryCompare(kv.Key, s.Version);
                        if (!c.HasValue) x.Unknown += kv.Value;
                        else if (c.Value < 0) x.AtMostExposed += kv.Value;
                    }
                }
            }
            result.Sort(delegate (AdvisoryExposure a, AdvisoryExposure b)
            {
                if (a.KnownExploited != b.KnownExploited) return a.KnownExploited ? -1 : 1;
                if (a.AtMostExposed != b.AtMostExposed) return b.AtMostExposed.CompareTo(a.AtMostExposed);
                if (a.Cvss != b.Cvss) return b.Cvss.CompareTo(a.Cvss);
                return string.CompareOrdinal(a.Id, b.Id);
            });
            return result;
        }

        // Count of advisories with at least one exposed PC and a high or critical band (for a Fleet badge).
        public static int CountHigh(List<AdvisoryExposure> l)
        {
            int n = 0;
            if (l != null)
                foreach (AdvisoryExposure x in l)
                    if (x.AtMostExposed > 0 && AdvisoryRules.BandOf(x.Cvss, x.KnownExploited) >= AdvisoryBand.High) n++;
            return n;
        }
    }
}
