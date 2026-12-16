namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Threading;

    // A Windows release to look the vendor catalog up for (the catalogs are per Windows release).
    public sealed class OsChoice
    {
        public string Name;
        public int Build;
        public string Display;
        public bool Windows11;

        public OsChoice(string name, int build, string display, bool win11)
        {
            Name = name;
            Build = build;
            Display = display;
            Windows11 = win11;
        }

        public override string ToString() { return Name; }

        public static readonly OsChoice[] All =
        {
            new OsChoice("Windows 11 24H2", 26100, "24H2", true),
            new OsChoice("Windows 11 25H2", 26200, "25H2", true),
            new OsChoice("Windows 11 23H2", 22631, "23H2", true),
            new OsChoice("Windows 10 22H2", 19045, "22H2", false)
        };

        public static OsChoice Default { get { return All[0]; } }
    }

    // The words and the small calculations behind the Fleet page. No controls here, so the tests can run them.
    public static class FleetView
    {
        public static string N(long n) { return n.ToString("N0", CultureInfo.InvariantCulture); }

        // "Read 340 of 1,200 devices"
        public static string ProgressText(int done, int total)
        {
            return "Read " + N(done) + " of " + N(total) + " devices";
        }

        public static int Percent(int done, int total)
        {
            if (total <= 0) return -1;
            return Math.Max(0, Math.Min(100, (int)((long)done * 100 / total)));
        }

        // "1.15.0 x40, 1.13.1 x8": the most used first, "Not reported" last, and "+2 more" when there are many.
        public static string BiosSpread(FleetModel m, int maxShown)
        {
            if (m == null || m.BiosVersions.Count == 0) return "";
            List<KeyValuePair<string, int>> l = new List<KeyValuePair<string, int>>(m.BiosVersions);
            l.Sort(delegate (KeyValuePair<string, int> a, KeyValuePair<string, int> b)
            {
                bool na = a.Key == "Not reported", nb = b.Key == "Not reported";
                if (na != nb) return na ? 1 : -1;
                if (a.Value != b.Value) return b.Value.CompareTo(a.Value);
                return Versions.Compare(b.Key, a.Key);
            });
            StringBuilder sb = new StringBuilder();
            int shown = 0;
            foreach (KeyValuePair<string, int> p in l)
            {
                if (maxShown > 0 && shown >= maxShown) break;
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(p.Key).Append(" ×").Append(p.Value.ToString(CultureInfo.InvariantCulture));
                shown++;
            }
            if (shown < l.Count) sb.Append(", +").Append(l.Count - shown).Append(" more");
            return sb.ToString();
        }

        public static string StatusName(FleetStatus s)
        {
            switch (s)
            {
                case FleetStatus.Behind: return "Behind";
                case FleetStatus.UpToDate: return "Up to date";
                case FleetStatus.Unknown: return "Unknown";
                default: return "Not checked";
            }
        }

        // One line for a model: "12 behind, 28 up to date, 2 unknown", or why there is none.
        public static string ModelSummary(FleetModel m)
        {
            if (m == null) return "";
            if (string.IsNullOrEmpty(m.NewestBios)) return "Not checked yet";
            List<string> parts = new List<string>();
            if (m.Behind > 0) parts.Add(N(m.Behind) + " behind");
            if (m.UpToDate > 0) parts.Add(N(m.UpToDate) + " up to date");
            if (m.Unknown > 0) parts.Add(N(m.Unknown) + " unknown");
            if (parts.Count == 0) return "No devices";
            if (m.Behind == 0 && m.Unknown == 0) return "All up to date";
            return string.Join(", ", parts.ToArray());
        }

        // "From cache, read at 10:42", or "Read at 10:42" for a fresh read; another day shows the date too.
        public static string ReadNote(FleetResult r, DateTime nowLocal, bool allFromCache)
        {
            if (r == null) return "";
            DateTime t = r.ReadAt.Kind == DateTimeKind.Utc ? r.ReadAt.ToLocalTime() : r.ReadAt;
            string when = t.Date == nowLocal.Date ? t.ToString("HH:mm", CultureInfo.InvariantCulture) : t.ToString("d MMM HH:mm", CultureInfo.InvariantCulture);
            string head = allFromCache ? "From cache, read at " : "Read at ";
            string s = head + when;
            if (!allFromCache && r.FromCacheCount > 0) s += " (" + N(r.FromCacheCount) + " of " + N(r.Devices.Count) + " BIOS versions came from the cache)";
            return s;
        }

        // The devices whose name, user, serial, model or BIOS holds every word of the search text.
        public static List<FleetDevice> Filter(IList<FleetDevice> devices, string search)
        {
            List<FleetDevice> l = new List<FleetDevice>();
            if (devices == null) return l;
            string[] words = (search ?? "").Trim().ToLowerInvariant().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (FleetDevice d in devices)
            {
                if (words.Length == 0) { l.Add(d); continue; }
                string hay = ((d.Name ?? "") + " " + (d.User ?? "") + " " + (d.Serial ?? "") + " " + (d.Model ?? "") + " " + (d.BiosRaw ?? "") + " " + StatusName(d.Status)).ToLowerInvariant();
                bool all = true;
                foreach (string w in words) if (hay.IndexOf(w, StringComparison.Ordinal) < 0) { all = false; break; }
                if (all) l.Add(d);
            }
            return l;
        }

        public static int CompareDevices(FleetDevice a, FleetDevice b, int column, bool descending)
        {
            int c;
            switch (column)
            {
                case 1: c = string.Compare(a.Serial, b.Serial, StringComparison.OrdinalIgnoreCase); break;
                case 2: c = string.Compare(a.User, b.User, StringComparison.OrdinalIgnoreCase); break;
                case 3: c = Versions.Compare(a.BiosVersion ?? "", b.BiosVersion ?? ""); break;
                case 4: c = Nullable.Compare(a.LastSync, b.LastSync); break;
                case 5: c = ((int)a.Status).CompareTo((int)b.Status); break;
                default: c = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); break;
            }
            return descending ? -c : c;
        }

        // The cache file of a tenant: %LocalAppData%\PatchVice\fleet-<tenant>.json (the tenant made safe for a file name).
        public static string CachePath(string tenant)
        {
            return CachePath(tenant, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PatchVice"));
        }

        public static string CachePath(string tenant, string folder)
        {
            StringBuilder sb = new StringBuilder();
            foreach (char ch in tenant ?? "")
                if (char.IsLetterOrDigit(ch) || ch == '-' || ch == '.') sb.Append(char.ToLowerInvariant(ch));
            string t = sb.Length == 0 ? "tenant" : sb.ToString();
            if (t.Length > 64) t = t.Substring(0, 64);
            return Path.Combine(folder, "fleet-" + t + ".json");
        }

        // "Local time" of a UTC value for a list cell, or "".
        public static string When(DateTime? utc)
        {
            if (!utc.HasValue) return "";
            DateTime t = utc.Value.Kind == DateTimeKind.Utc ? utc.Value.ToLocalTime() : utc.Value;
            return t.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture);
        }

        public static string DateOnly(DateTime? utc)
        {
            return utc.HasValue ? utc.Value.ToString("d MMM yyyy", CultureInfo.InvariantCulture) : "";
        }
    }

    // The system ids an administrator typed for models where Intune does not give one (Dell, and HP when the model name is not in
    // HP's list). Kept per vendor and model in the settings.
    public static class SystemIdStore
    {
        public const string Key = "FleetSystemIds";

        static string Entry(Vendor v, string model) { return Vendors.Name(v) + "|" + (model ?? "").Trim().ToLowerInvariant() + "|"; }

        public static string Get(Vendor v, string model)
        {
            return Get(Settings.GetList(Key), v, model);
        }

        public static string Get(List<string> all, Vendor v, string model)
        {
            string head = Entry(v, model);
            foreach (string e in all) if (e.StartsWith(head, StringComparison.Ordinal)) return e.Substring(head.Length);
            return null;
        }

        public static void Set(Vendor v, string model, string id)
        {
            List<string> all = Settings.GetList(Key);
            Settings.SetList(Key, With(all, v, model, id));
        }

        public static List<string> With(List<string> all, Vendor v, string model, string id)
        {
            string head = Entry(v, model);
            List<string> l = new List<string>();
            foreach (string e in all) if (!e.StartsWith(head, StringComparison.Ordinal)) l.Add(e);
            if (!string.IsNullOrEmpty(id)) l.Add(head + id.Trim().ToUpperInvariant());
            return l;
        }

        // A Dell SystemSKU or HP platform id: 4 hexadecimal characters (Dell has a few longer ones). Null when fine, else why not.
        public static string Problem(Vendor v, string id)
        {
            string t = (id ?? "").Trim();
            if (t.Length == 0) return "Type the system id.";
            if (v == Vendor.HP)
                return System.Text.RegularExpressions.Regex.IsMatch(t, "^[0-9A-Fa-f]{4}$") ? null : "An HP platform id is 4 characters, like 8B41.";
            if (v == Vendor.Dell)
                return System.Text.RegularExpressions.Regex.IsMatch(t, "^[0-9A-Fa-f]{4,6}$") ? null : "A Dell system id (SystemSKU) is 4 characters, like 0BDA.";
            return System.Text.RegularExpressions.Regex.IsMatch(t, "^[0-9A-Za-z]{4}$") ? null : "A Lenovo machine type is 4 characters, like 21HD.";
        }
    }

    // The newest BIOS of a model, from the vendor catalog.
    public sealed class BiosLookupResult
    {
        public string Newest;
        public CatalogUpdate Update;
        public List<string> SystemIds = new List<string>();
        // In plain words, what to tell the person (why nothing was found, or that more than one platform matched).
        public string Note;
    }

    public static class BiosLookup
    {
        // A device that stands for a model, so a vendor engine can load its catalog without a real PC.
        public static DeviceInfo Synthetic(Vendor v, string model, string systemId, OsChoice os)
        {
            if (os == null) os = OsChoice.Default;
            DeviceInfo d = new DeviceInfo();
            d.Vendor = v;
            d.Manufacturer = v == Vendor.HP ? "HP" : Vendors.Name(v);
            d.Model = model;
            d.FriendlyModel = model;
            d.SystemId = systemId;
            if (v == Vendor.Dell) d.SystemSku = systemId;
            else if (v == Vendor.HP) d.BaseBoardProduct = systemId;
            else d.MachineType = systemId;
            d.IsWindows11 = os.Windows11;
            d.OsBuild = os.Build;
            d.OsDisplayVersion = os.Display;
            d.OsCaption = os.Windows11 ? "Microsoft Windows 11 Enterprise" : "Microsoft Windows 10 Enterprise";
            d.Is64BitOs = true;
            d.OsArchitecture = "x64";
            d.OsLanguage = "en-US";
            d.IsAdmin = true;
            d.ComputerName = "PATCHVICE-FLEET";
            return d;
        }

        // The newest BIOS in a list: the highest comparable version. Null when there is no BIOS.
        public static CatalogUpdate Newest(IEnumerable<CatalogUpdate> updates)
        {
            CatalogUpdate best = null;
            string bestV = null;
            if (updates == null) return null;
            foreach (CatalogUpdate u in updates)
            {
                if (u == null || u.Kind != UpdateKind.Bios) continue;
                string v = Versions.BiosComparable(string.IsNullOrEmpty(u.CompareVersion) ? u.Version : u.CompareVersion);
                if (string.IsNullOrEmpty(v)) continue;
                if (best == null) { best = u; bestV = v; continue; }
                int? c = Versions.TryCompare(v, bestV);
                if (c.HasValue ? c.Value > 0 : (u.ReleaseDate ?? DateTime.MinValue) > (best.ReleaseDate ?? DateTime.MinValue)) { best = u; bestV = v; }
            }
            return best;
        }

        public static string ComparableOf(CatalogUpdate u)
        {
            return u == null ? null : Versions.BiosComparable(string.IsNullOrEmpty(u.CompareVersion) ? u.Version : u.CompareVersion);
        }

        // The system ids to look up for a fleet model. Lenovo: the machine type. HP: the typed id, else the platforms whose
        // product name is the model name. Dell: the typed id only (Intune does not give one).
        public static List<string> SystemIdsFor(FleetModel m, string typedId, HpPlatforms hp, out string problem)
        {
            problem = null;
            List<string> ids = new List<string>();
            if (m == null) { problem = "Choose a model first."; return ids; }
            if (!string.IsNullOrEmpty(typedId))
            {
                string bad = SystemIdStore.Problem(m.Vendor, typedId);
                if (bad != null) { problem = bad; return ids; }
                ids.Add(typedId.Trim().ToUpperInvariant());
                return ids;
            }
            switch (m.Vendor)
            {
                case Vendor.Lenovo:
                    if (string.IsNullOrEmpty(m.SystemIdGuess)) problem = "The model name has no machine type (the first 4 characters).";
                    else ids.Add(m.SystemIdGuess.ToUpperInvariant());
                    break;
                case Vendor.HP:
                    if (hp == null) { problem = "HP's list of platforms could not be read."; break; }
                    foreach (HpPlatform p in hp.FindByProductName(m.Model))
                        if (!ids.Contains(p.SystemId) && ids.Count < 4) ids.Add(p.SystemId);
                    if (ids.Count == 0) problem = "HP's list has no platform named \"" + m.Model + "\". Type the platform id (4 characters, Win32_BaseBoard Product) for this model.";
                    break;
                case Vendor.Dell:
                    problem = "Intune does not tell the Dell system id (SystemSKU) of a model. Type it: run PatchVice on one " + m.Model + ", or run (Get-CimInstance Win32_ComputerSystem).SystemSKUNumber on one.";
                    break;
                default:
                    problem = "Only Dell, HP and Lenovo PCs have a vendor catalog.";
                    break;
            }
            return ids;
        }

        // Looks the model up in the vendor catalog (one load per system id) and keeps the newest BIOS.
        public static BiosLookupResult ForModel(FleetModel m, string typedId, HpPlatforms hp, OsChoice os, IVendorCatalog catalog, ICatalogSource source, CancellationToken cancel)
        {
            BiosLookupResult r = new BiosLookupResult();
            string problem;
            r.SystemIds = SystemIdsFor(m, typedId, hp, out problem);
            if (r.SystemIds.Count == 0) { r.Note = problem; return r; }
            List<string> errors = new List<string>();
            foreach (string id in r.SystemIds)
            {
                cancel.ThrowIfCancellationRequested();
                try
                {
                    CatalogResult res = catalog.Load(Synthetic(m.Vendor, m.ModelNames.Count > 0 ? m.ModelNames[0] : m.Model, id, os), source, cancel);
                    CatalogUpdate u = Newest(res.Updates);
                    if (u != null && (r.Update == null || Versions.Compare(ComparableOf(u), ComparableOf(r.Update)) > 0)) r.Update = u;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { errors.Add(id + ": " + ex.Message); }
            }
            if (r.Update == null)
            {
                r.Note = errors.Count > 0 ? "The " + Vendors.Name(m.Vendor) + " catalog could not be read for " + m.Model + " (" + errors[0] + ")" : "The " + Vendors.Name(m.Vendor) + " catalog lists no BIOS for " + m.Model + ".";
                return r;
            }
            r.Newest = ComparableOf(r.Update);
            if (r.SystemIds.Count > 1) r.Note = "More than one HP platform has this name (" + string.Join(", ", r.SystemIds.ToArray()) + "). The newest BIOS of them is used.";
            return r;
        }
    }
}
