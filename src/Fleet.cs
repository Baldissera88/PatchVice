namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Threading;

    public enum FleetStatus { NotChecked, UpToDate, Behind, Unknown }

    public sealed class FleetDevice
    {
        public string Id;
        public string Name;
        public string Manufacturer;
        public string Model;
        public string Serial;
        public string User;
        public string OsVersion;
        public DateTime? LastSync;
        public Vendor Vendor;
        // Win32_BIOS version as Intune reports it, and the comparable part of it.
        public string BiosRaw;
        public string BiosVersion;
        // When the BIOS version was read from Intune (UTC), and why it could not be, in plain words.
        public DateTime? BiosReadAt;
        public string BiosProblem;
        public FleetStatus Status;
        public string StatusText;
        // True when this value came from the cache and not from this run.
        public bool FromCache;
    }

    public sealed class FleetModel
    {
        public Vendor Vendor;
        // Dell and HP: the model name Intune reports. Lenovo: the machine type (first 4 characters), see ModelNames.
        public string Model;
        // Lenovo: the machine type. Dell and HP: null, the id needs a lookup in the vendor catalog.
        public string SystemIdGuess;
        public int DeviceCount;
        // Comparable BIOS version -> number of devices. Devices without a reading count under "Not reported".
        public Dictionary<string, int> BiosVersions = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public List<FleetDevice> Devices = new List<FleetDevice>();
        // The model strings as reported (Lenovo: the full machine type and model, like 21HD0043MD).
        public List<string> ModelNames = new List<string>();
        // Set by FleetCompare.
        public string NewestBios;
        public int Behind, UpToDate, Unknown;
    }

    public sealed class FleetResult
    {
        public List<FleetDevice> Devices = new List<FleetDevice>();
        public List<FleetModel> Models = new List<FleetModel>();
        public DateTime ReadAt = DateTime.UtcNow;
        // The Intune list had more Windows devices than MaxDevices; only the first MaxDevices are here.
        public bool Truncated;
        public int FromCacheCount;
        public List<string> Warnings = new List<string>();
    }

    public sealed class FleetOptions
    {
        public int MaxDevices = 2000;
        // Requests in one $batch (1 to 20).
        public int BatchSize = 20;
        // Batches at the same time. 1 is gentle; Graph throttles Intune quickly.
        public int Concurrency = 1;
        // A JSON file for the cache; null for none. Values younger than CacheHours are reused.
        public string CacheFile;
        public int CacheHours = 24;
        public bool ReadBios = true;
        // Test hook: seconds to wait on throttling.
        public Action<int> Sleep;
        // Test hook: the clock.
        public Func<DateTime> UtcNow;
    }

    public static class FleetReader
    {
        const string ListPath = "beta/deviceManagement/managedDevices?$filter=operatingSystem%20eq%20'Windows'&$select=id,deviceName,manufacturer,model,serialNumber,lastSyncDateTime,osVersion,userPrincipalName&$top=";
        static readonly Regex Guid36 = new Regex("^[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}$", RegexOptions.CultureInvariant);

        public static FleetResult Read(IAdminGraph g, FleetOptions o, Action<int, int> progress, CancellationToken c)
        {
            if (o == null) o = new FleetOptions();
            Func<DateTime> now = o.UtcNow ?? delegate { return DateTime.UtcNow; };
            AdminGraphSession s = new AdminGraphSession(g, o.Sleep);
            int max = o.MaxDevices <= 0 ? 2000 : o.MaxDevices;
            FleetResult r = new FleetResult();
            r.ReadAt = now();

            List<Dictionary<string, object>> raw = s.GetAll(ListPath + Math.Min(999, max + 1), c, max);
            if (raw.Count > max)
            {
                raw.RemoveRange(max, raw.Count - max);
                r.Truncated = true;
                r.Warnings.Add("Intune has more than " + max + " Windows devices. Only the first " + max + " are shown. Raise the limit in the options to see more.");
            }
            foreach (Dictionary<string, object> d in raw)
            {
                FleetDevice dev = new FleetDevice();
                dev.Id = AdminJson.Str(d, "id");
                if (string.IsNullOrEmpty(dev.Id)) continue;
                dev.Name = AdminJson.Str(d, "deviceName");
                dev.Manufacturer = AdminJson.Str(d, "manufacturer");
                dev.Model = AdminJson.Str(d, "model");
                dev.Serial = InventoryRules.CleanSerial(AdminJson.Str(d, "serialNumber"));
                dev.User = AdminJson.Str(d, "userPrincipalName");
                dev.OsVersion = AdminJson.Str(d, "osVersion");
                dev.LastSync = AdminJson.Date(d, "lastSyncDateTime");
                dev.Vendor = Vendors.FromManufacturer(dev.Manufacturer);
                r.Devices.Add(dev);
            }

            Dictionary<string, FleetDevice> cached = new Dictionary<string, FleetDevice>(StringComparer.OrdinalIgnoreCase);
            if (o.ReadBios && !string.IsNullOrEmpty(o.CacheFile) && o.CacheHours > 0)
            {
                FleetResult old = FleetCache.Load(o.CacheFile);
                if (old != null)
                    foreach (FleetDevice od in old.Devices)
                        if (od.Id != null) cached[od.Id] = od;
            }

            List<FleetDevice> todo = new List<FleetDevice>();
            if (o.ReadBios)
            {
                foreach (FleetDevice dev in r.Devices)
                {
                    if (dev.Vendor == Vendor.Unknown) continue;
                    FleetDevice old;
                    if (cached.TryGetValue(dev.Id, out old) && old.BiosReadAt.HasValue && string.IsNullOrEmpty(old.BiosProblem)
                        && (r.ReadAt - old.BiosReadAt.Value).TotalHours < o.CacheHours && (r.ReadAt - old.BiosReadAt.Value).TotalHours >= -1)
                    {
                        dev.BiosRaw = old.BiosRaw;
                        dev.BiosVersion = old.BiosVersion;
                        dev.BiosReadAt = old.BiosReadAt;
                        dev.FromCache = true;
                        r.FromCacheCount++;
                    }
                    else todo.Add(dev);
                }
            }

            try
            {
                if (todo.Count > 0) ReadBios(s, o, todo, now, progress, c, r);
            }
            finally
            {
                Group(r);
                if (!string.IsNullOrEmpty(o.CacheFile))
                {
                    try { FleetCache.Save(o.CacheFile, r); }
                    catch (IOException) { r.Warnings.Add("The cache file could not be written."); }
                    catch (UnauthorizedAccessException) { r.Warnings.Add("The cache file could not be written."); }
                }
            }
            return r;
        }

        static void ReadBios(AdminGraphSession s, FleetOptions o, List<FleetDevice> todo, Func<DateTime> now, Action<int, int> progress, CancellationToken c, FleetResult r)
        {
            int size = Math.Max(1, Math.Min(AdminGraphSession.MaxBatch, o.BatchSize <= 0 ? AdminGraphSession.MaxBatch : o.BatchSize));
            List<List<FleetDevice>> batches = new List<List<FleetDevice>>();
            for (int i = 0; i < todo.Count; i += size) batches.Add(todo.GetRange(i, Math.Min(size, todo.Count - i)));
            int total = todo.Count;
            int done = 0;
            int next = -1;
            object gate = new object();
            Exception fatal = null;
            int workers = Math.Max(1, Math.Min(o.Concurrency, batches.Count));

            ThreadStart work = delegate
            {
                while (true)
                {
                    int bi = Interlocked.Increment(ref next);
                    if (bi >= batches.Count) return;
                    lock (gate) { if (fatal != null) return; }
                    List<FleetDevice> part = batches[bi];
                    try { RunPart(s, part, now, c); }
                    catch (OperationCanceledException ex) { lock (gate) { if (fatal == null) fatal = ex; } return; }
                    catch (AdminGraphException ex)
                    {
                        if (ex.Status == 401 || ex.Status == 403) { lock (gate) { if (fatal == null) fatal = ex; } return; }
                        string why = AdminGraphException.Explain(ex);
                        foreach (FleetDevice d in part) d.BiosProblem = why;
                    }
                    catch (InvalidOperationException ex)
                    {
                        foreach (FleetDevice d in part) d.BiosProblem = ex.Message;
                    }
                    int doneNow;
                    lock (gate) { done += part.Count; doneNow = done; }
                    if (progress != null)
                    {
                        lock (gate) { progress(doneNow, total); }
                    }
                }
            };

            if (workers == 1) work();
            else
            {
                List<Thread> ts = new List<Thread>();
                for (int i = 0; i < workers; i++)
                {
                    Thread t = new Thread(work);
                    t.IsBackground = true;
                    t.Start();
                    ts.Add(t);
                }
                foreach (Thread t in ts) t.Join();
            }
            if (fatal != null)
            {
                OperationCanceledException oc = fatal as OperationCanceledException;
                if (oc != null) throw new OperationCanceledException(c);
                throw fatal;
            }
            int failed = 0;
            foreach (FleetDevice d in todo) if (!string.IsNullOrEmpty(d.BiosProblem)) failed++;
            if (failed > 0) r.Warnings.Add("The BIOS version could not be read for " + failed + " of " + total + " devices. The Status column says why.");
        }

        static void RunPart(AdminGraphSession s, List<FleetDevice> part, Func<DateTime> now, CancellationToken c)
        {
            List<KeyValuePair<string, string>> items = new List<KeyValuePair<string, string>>();
            Dictionary<string, FleetDevice> byId = new Dictionary<string, FleetDevice>(StringComparer.Ordinal);
            for (int i = 0; i < part.Count; i++)
            {
                FleetDevice d = part[i];
                if (!Guid36.IsMatch(d.Id)) { d.BiosProblem = "The device id is not valid."; continue; }
                string key = i.ToString(CultureInfo.InvariantCulture);
                items.Add(new KeyValuePair<string, string>(key, "/deviceManagement/managedDevices/" + d.Id + "?$select=id,hardwareInformation"));
                byId[key] = d;
            }
            if (items.Count == 0) return;
            Dictionary<string, AdminBatchItem> got = s.RunBatch(items, c);
            foreach (KeyValuePair<string, FleetDevice> p in byId)
            {
                FleetDevice d = p.Value;
                AdminBatchItem it;
                if (!got.TryGetValue(p.Key, out it) || it.Status == 0) { d.BiosProblem = "Intune gave no answer for this device."; continue; }
                if (!it.Ok)
                {
                    if (it.Status == 404) d.BiosProblem = "The device is no longer in Intune.";
                    else if (it.Status == 429 || it.Status == 503 || it.Status == 504) d.BiosProblem = "Intune was too busy. Read again later.";
                    else if (it.Status == 403) d.BiosProblem = "No permission to read this device.";
                    else d.BiosProblem = "Intune answered with error " + it.Status + (string.IsNullOrEmpty(it.Error) ? "." : " (" + it.Error + ").");
                    continue;
                }
                Dictionary<string, object> hw = it.Body == null ? null : AdminJson.Obj(AdminJson.Get(it.Body, "hardwareInformation"));
                string bios = hw == null ? null : AdminJson.Str(hw, "systemManagementBIOSVersion");
                d.BiosReadAt = now();
                if (string.IsNullOrEmpty(bios) || bios.Trim().Length == 0)
                {
                    d.BiosProblem = "Intune has no BIOS version for this device yet.";
                    d.BiosReadAt = null;
                    continue;
                }
                d.BiosRaw = bios.Trim();
                d.BiosVersion = Versions.BiosComparable(d.BiosRaw);
            }
        }

        // The model groups, largest first.
        public static void Group(FleetResult r)
        {
            Dictionary<string, FleetModel> map = new Dictionary<string, FleetModel>(StringComparer.OrdinalIgnoreCase);
            List<FleetModel> list = new List<FleetModel>();
            foreach (FleetDevice d in r.Devices)
            {
                string model = (d.Model ?? "").Trim();
                string shown = model.Length == 0 ? "(no model)" : model;
                string guess = null;
                if (d.Vendor == Vendor.Lenovo && model.Length >= 4)
                {
                    guess = model.Substring(0, 4).ToUpperInvariant();
                    shown = guess;
                }
                string key = Vendors.Name(d.Vendor) + "|" + shown;
                FleetModel m;
                if (!map.TryGetValue(key, out m))
                {
                    m = new FleetModel();
                    m.Vendor = d.Vendor;
                    m.Model = shown;
                    m.SystemIdGuess = guess;
                    map[key] = m;
                    list.Add(m);
                }
                m.DeviceCount++;
                m.Devices.Add(d);
                if (model.Length > 0 && !m.ModelNames.Contains(model)) m.ModelNames.Add(model);
                string ver = string.IsNullOrEmpty(d.BiosVersion) ? "Not reported" : d.BiosVersion;
                int n;
                m.BiosVersions.TryGetValue(ver, out n);
                m.BiosVersions[ver] = n + 1;
            }
            list.Sort(delegate (FleetModel a, FleetModel b)
            {
                if (a.DeviceCount != b.DeviceCount) return b.DeviceCount.CompareTo(a.DeviceCount);
                int v = string.CompareOrdinal(Vendors.Name(a.Vendor), Vendors.Name(b.Vendor));
                return v != 0 ? v : string.Compare(a.Model, b.Model, StringComparison.OrdinalIgnoreCase);
            });
            r.Models = list;
        }
    }

    public static class FleetCompare
    {
        // Marks every device against the newest BIOS the vendor lists for its model. The callback returns the newest
        // BIOS version for the model, or null/empty when the catalog has none (devices then stay Not checked).
        public static void Mark(FleetResult r, Func<FleetModel, string> newestBios)
        {
            foreach (FleetModel m in r.Models)
            {
                m.Behind = 0; m.UpToDate = 0; m.Unknown = 0;
                string newest = null;
                if (newestBios != null)
                {
                    try { newest = newestBios(m); }
                    catch (Exception) { newest = null; }
                }
                m.NewestBios = string.IsNullOrEmpty(newest) ? null : newest.Trim();
                foreach (FleetDevice d in m.Devices) Mark(d, m.NewestBios);
                foreach (FleetDevice d in m.Devices)
                {
                    if (d.Status == FleetStatus.Behind) m.Behind++;
                    else if (d.Status == FleetStatus.UpToDate) m.UpToDate++;
                    else m.Unknown++;
                }
            }
        }

        public static void Mark(FleetDevice d, string newest)
        {
            if (string.IsNullOrEmpty(newest))
            {
                d.Status = FleetStatus.NotChecked;
                d.StatusText = d.Vendor == Vendor.Unknown ? "Not a Dell, HP or Lenovo PC." : "No newer BIOS to compare with. The vendor catalog has none for this model.";
                return;
            }
            if (string.IsNullOrEmpty(d.BiosVersion))
            {
                d.Status = FleetStatus.Unknown;
                d.StatusText = string.IsNullOrEmpty(d.BiosProblem) ? "Intune does not report the BIOS version." : d.BiosProblem;
                return;
            }
            string want = Versions.BiosComparable(newest);
            int? c = Versions.TryCompare(d.BiosVersion, want);
            if (!c.HasValue)
            {
                d.Status = FleetStatus.Unknown;
                d.StatusText = "Cannot compare " + d.BiosVersion + " with " + want + ".";
            }
            else if (c.Value < 0)
            {
                d.Status = FleetStatus.Behind;
                d.StatusText = "BIOS " + d.BiosVersion + " is older than " + want + ".";
            }
            else
            {
                d.Status = FleetStatus.UpToDate;
                d.StatusText = c.Value == 0 ? "BIOS " + d.BiosVersion + " is the newest." : "BIOS " + d.BiosVersion + " is newer than " + want + " in the catalog.";
            }
        }
    }

    public static class FleetCache
    {
        const int Format = 1;

        static string Z(DateTime? t) { return t.HasValue ? t.Value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) : null; }

        // Writes the devices with the time their BIOS was read. The file holds device and user names: it is
        // written to the folder the caller picks, replaced in one step.
        public static void Save(string path, FleetResult r)
        {
            List<object> devs = new List<object>();
            foreach (FleetDevice d in r.Devices)
            {
                devs.Add(new AdminJsonObject()
                    .Add("id", d.Id).Add("name", d.Name).Add("manufacturer", d.Manufacturer).Add("model", d.Model)
                    .Add("serial", d.Serial).Add("user", d.User).Add("os", d.OsVersion).Add("lastSync", Z(d.LastSync))
                    .Add("bios", d.BiosRaw).Add("biosReadAt", Z(d.BiosReadAt)).Add("problem", d.BiosProblem));
            }
            string json = AdminJson.Write(new AdminJsonObject().Add("format", Format).Add("savedAt", Z(r.ReadAt)).Add("truncated", r.Truncated).Add("devices", devs));
            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        // The saved result, or null when there is no usable file. Never throws for a damaged file.
        public static FleetResult Load(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                Dictionary<string, object> root = AdminJson.Obj(AdminJson.Parse(File.ReadAllText(path, Encoding.UTF8)));
                if (root == null) return null;
                long? f = AdminJson.Int(root, "format");
                if (!f.HasValue || f.Value != Format) return null;
                FleetResult r = new FleetResult();
                r.ReadAt = AdminJson.Date(root, "savedAt") ?? DateTime.UtcNow;
                r.Truncated = AdminJson.Bool(root, "truncated") ?? false;
                List<object> list = AdminJson.Arr(AdminJson.Get(root, "devices"));
                if (list == null) return r;
                foreach (object o in list)
                {
                    Dictionary<string, object> d = AdminJson.Obj(o);
                    if (d == null) continue;
                    FleetDevice x = new FleetDevice();
                    x.Id = AdminJson.Str(d, "id");
                    if (string.IsNullOrEmpty(x.Id)) continue;
                    x.Name = AdminJson.Str(d, "name");
                    x.Manufacturer = AdminJson.Str(d, "manufacturer");
                    x.Model = AdminJson.Str(d, "model");
                    x.Serial = AdminJson.Str(d, "serial");
                    x.User = AdminJson.Str(d, "user");
                    x.OsVersion = AdminJson.Str(d, "os");
                    x.LastSync = AdminJson.Date(d, "lastSync");
                    x.Vendor = Vendors.FromManufacturer(x.Manufacturer);
                    x.BiosRaw = AdminJson.Str(d, "bios");
                    x.BiosVersion = string.IsNullOrEmpty(x.BiosRaw) ? null : Versions.BiosComparable(x.BiosRaw);
                    x.BiosReadAt = AdminJson.Date(d, "biosReadAt");
                    x.BiosProblem = AdminJson.Str(d, "problem");
                    x.FromCache = true;
                    r.Devices.Add(x);
                }
                FleetReader.Group(r);
                return r;
            }
            catch (FormatException) { return null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
    }

    public static class FleetCsv
    {
        // A cell that starts with = + - @ (or a tab or return) would be run as a formula by a spreadsheet: put ' in front.
        public static string Cell(string s, char sep)
        {
            if (s == null) return "";
            if (s.Length > 0 && (s[0] == '=' || s[0] == '+' || s[0] == '-' || s[0] == '@' || s[0] == '\t' || s[0] == '\r')) s = "'" + s;
            if (s.IndexOf(sep) >= 0 || s.IndexOf('"') >= 0 || s.IndexOf('\n') >= 0 || s.IndexOf('\r') >= 0)
                s = "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        static void Row(StringBuilder b, char sep, params string[] cells)
        {
            for (int i = 0; i < cells.Length; i++)
            {
                if (i > 0) b.Append(sep);
                b.Append(Cell(cells[i], sep));
            }
            b.Append("\r\n");
        }

        static string StatusName(FleetStatus s)
        {
            switch (s)
            {
                case FleetStatus.Behind: return "Behind";
                case FleetStatus.UpToDate: return "Up to date";
                case FleetStatus.Unknown: return "Unknown";
                default: return "Not checked";
            }
        }

        public static string Devices(FleetResult r, char sep)
        {
            StringBuilder b = new StringBuilder();
            Row(b, sep, "Device", "User", "Vendor", "Model", "Serial", "Windows", "BIOS reported", "BIOS version", "Newest BIOS", "Status", "Why", "Last sync (UTC)");
            Dictionary<string, string> newest = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (FleetModel m in r.Models)
                foreach (FleetDevice d in m.Devices) newest[d.Id] = m.NewestBios;
            foreach (FleetDevice d in r.Devices)
            {
                string nb;
                newest.TryGetValue(d.Id, out nb);
                Row(b, sep, d.Name, d.User, Vendors.Name(d.Vendor), d.Model, d.Serial, d.OsVersion, d.BiosRaw, d.BiosVersion, nb,
                    StatusName(d.Status), d.StatusText ?? d.BiosProblem, d.LastSync.HasValue ? d.LastSync.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : null);
            }
            return b.ToString();
        }

        public static string Models(FleetResult r, char sep)
        {
            StringBuilder b = new StringBuilder();
            Row(b, sep, "Vendor", "Model", "System id", "Devices", "Newest BIOS", "Behind", "Up to date", "Unknown", "BIOS versions in use");
            foreach (FleetModel m in r.Models)
            {
                List<string> vs = new List<string>();
                foreach (KeyValuePair<string, int> p in m.BiosVersions) vs.Add(p.Key + " x" + p.Value);
                vs.Sort(StringComparer.OrdinalIgnoreCase);
                Row(b, sep, Vendors.Name(m.Vendor), m.Model, m.SystemIdGuess, m.DeviceCount.ToString(CultureInfo.InvariantCulture), m.NewestBios,
                    m.Behind.ToString(CultureInfo.InvariantCulture), m.UpToDate.ToString(CultureInfo.InvariantCulture), m.Unknown.ToString(CultureInfo.InvariantCulture), string.Join("; ", vs.ToArray()));
            }
            return b.ToString();
        }
    }
}
