namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;

    // One install that is waiting for a restart to take effect (a driver Windows binds after a restart, a BIOS).
    public sealed class PendingEntry
    {
        // The vendor name as Vendors.Name gives it.
        public string Vendor;
        public string Id;
        // The version the install brings, in the form that can be compared with what is installed.
        public string Version;
        public string DeviceId;
        public DateTime InstalledAt;
        // The boot time of the PC when it was installed; the entry ends when the PC has started again after it.
        public DateTime? BootAt;
    }

    // %ProgramData%\PatchVice\Pending.json: what PatchVice installed that waits for a restart. A scan reads it so the same update is
    // not offered and installed again before the restart. Only administrators write it (the folder allows users to read).
    // Reading is strict: a file that is not exactly what PatchVice writes is set aside and treated as empty.
    public sealed class PendingStore
    {
        public const int MaxEntries = 500;
        const int MaxText = 300;
        // An entry that was never cleared (no boot time can be read) ends after this long.
        public static readonly TimeSpan MaxAge = TimeSpan.FromDays(60);
        // The boot time read from Windows can differ by a few seconds from one read to the next.
        static readonly TimeSpan BootTolerance = TimeSpan.FromMinutes(2);

        readonly string path;
        public PendingStore(string path)
        {
            if (!string.IsNullOrEmpty(path)) WinPath.Check(path);
            this.path = path;
        }
        public string FilePath { get { return path; } }

        public static bool Matches(PendingEntry e, CatalogUpdate u)
        {
            return e != null && u != null && string.Equals(e.Vendor, Vendors.Name(u.Vendor), StringComparison.OrdinalIgnoreCase) &&
                string.Equals(e.Id, u.Id, StringComparison.OrdinalIgnoreCase);
        }

        public static PendingEntry For(UpdateFinding f, DateTime installedAt, DateTime? bootAt)
        {
            PendingEntry e = new PendingEntry();
            e.Vendor = Vendors.Name(f.Update.Vendor);
            e.Id = f.Update.Id ?? "";
            e.Version = NeverOlder.Offered(f.Update) ?? f.Update.Version ?? "";
            e.DeviceId = f.MatchedDriver != null ? f.MatchedDriver.DeviceId : null;
            e.InstalledAt = installedAt;
            e.BootAt = bootAt;
            return e;
        }

        // True when the PC has started again after the install.
        public static bool Restarted(PendingEntry e, DateTime? lastBoot)
        {
            if (e == null || !lastBoot.HasValue) return false;
            DateTime reference = e.BootAt.HasValue ? e.BootAt.Value : e.InstalledAt;
            return lastBoot.Value > reference.Add(BootTolerance);
        }

        // "Installed at 08:57 - finishes after a restart." (with the day when it was not today).
        public static string ReasonText(DateTime installedAt, DateTime now)
        {
            string when = installedAt.Date == now.Date
                ? "at " + installedAt.ToString("HH:mm", CultureInfo.InvariantCulture)
                : installedAt.ToString("d MMM", CultureInfo.InvariantCulture) + " at " + installedAt.ToString("HH:mm", CultureInfo.InvariantCulture);
            return "Installed " + when + ". It finishes after a restart.";
        }

        // ---------- file ----------

        // The entries in the file. A file that is not valid is moved aside; warning says so. Never throws.
        public List<PendingEntry> Load(out string warning)
        {
            warning = null;
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return new List<PendingEntry>();
                string text = Encoding.UTF8.GetString(SafeIo.ReadLimited(path, 1024 * 1024)).TrimStart('\uFEFF');
                List<PendingEntry> l = Parse(text);
                if (l != null) return l;
                SafeIo.Quarantine(path);
                warning = "The list of installs that wait for a restart could not be read. It was set aside and a new one is started.";
            }
            catch (Exception ex)
            {
                warning = "The list of installs that wait for a restart could not be read (" + ex.Message + ").";
                try { SafeIo.Quarantine(path); } catch (Exception) { }
            }
            return new List<PendingEntry>();
        }

        public string Save(List<PendingEntry> l)
        {
            try
            {
                if (l == null || l.Count == 0)
                {
                    if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path);
                    return null;
                }
                SafeIo.WriteAtomic(path, Write(l), new UTF8Encoding(false));
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        // Adds the entry (one per vendor and id; a newer install replaces the older). Returns null or why it failed.
        public string Add(PendingEntry e)
        {
            string w;
            List<PendingEntry> l = Load(out w);
            l.RemoveAll(delegate (PendingEntry x) { return string.Equals(x.Vendor, e.Vendor, StringComparison.OrdinalIgnoreCase) && string.Equals(x.Id, e.Id, StringComparison.OrdinalIgnoreCase); });
            l.Add(e);
            while (l.Count > MaxEntries) l.RemoveAt(0);
            return Save(l);
        }

        // The entries that still wait: the ones after a restart, the ones whose version is reached, and the very old ones are dropped
        // from the file. findings: the result of a scan (an update that is no longer Available, or whose installed version is the
        // offered one or higher, has reached its version). An entry with no finding stays (the scan may have left its kind out).
        public List<PendingEntry> Refresh(DateTime? lastBoot, DateTime now, List<UpdateFinding> findings)
        {
            string w;
            List<PendingEntry> all = Load(out w);
            List<PendingEntry> keep = new List<PendingEntry>();
            foreach (PendingEntry e in all)
            {
                if (Restarted(e, lastBoot)) continue;
                if (now - e.InstalledAt > MaxAge) continue;
                bool reached = false;
                if (findings != null)
                    foreach (UpdateFinding f in findings)
                    {
                        if (f == null || f.Update == null || !Matches(e, f.Update)) continue;
                        if (f.State == UpdateState.UpToDate) reached = true;
                        else if (f.State == UpdateState.Available && !string.IsNullOrEmpty(f.InstalledVersion))
                        {
                            int? c = Versions.TryCompare(f.InstalledVersion, e.Version);
                            if (c.HasValue && c.Value >= 0) reached = true;
                        }
                    }
                if (!reached) keep.Add(e);
            }
            if (keep.Count != all.Count) Save(keep);
            return keep;
        }

        // ---------- JSON ----------

        public static string Write(List<PendingEntry> l)
        {
            JsonWriter w = new JsonWriter();
            w.Begin(null);
            w.Num("schema", 1);
            w.BeginArray("items");
            foreach (PendingEntry e in l)
            {
                w.Begin(null);
                w.Str("vendor", e.Vendor);
                w.Str("id", e.Id);
                w.Str("version", e.Version);
                w.Str("deviceId", e.DeviceId);
                w.Str("installedAt", SmartJson.Iso(e.InstalledAt));
                if (e.BootAt.HasValue) w.Str("bootAt", SmartJson.Iso(e.BootAt.Value)); else w.Null("bootAt");
                w.End();
            }
            w.End();
            w.End();
            return w.ToString();
        }

        // Null when the text is not exactly a Pending.json: no schema 1, a missing or wrong field, a long text, too many entries.
        public static List<PendingEntry> Parse(string text)
        {
            bool complete;
            Dictionary<string, object> d = Json.Parse(text, out complete) as Dictionary<string, object>;
            if (d == null || !complete) return null;
            long? schema = Json.Get(d, "schema") is long ? (long?)(long)Json.Get(d, "schema") : null;
            if (!schema.HasValue || schema.Value != 1) return null;
            List<object> items = Json.Get(d, "items") as List<object>;
            if (items == null || items.Count > MaxEntries) return null;
            List<PendingEntry> l = new List<PendingEntry>();
            foreach (object o in items)
            {
                Dictionary<string, object> x = o as Dictionary<string, object>;
                if (x == null) return null;
                PendingEntry e = new PendingEntry();
                e.Vendor = Json.Get(x, "vendor") as string;
                e.Id = Json.Get(x, "id") as string;
                e.Version = Json.Get(x, "version") as string;
                object dev = Json.Get(x, "deviceId");
                if (dev != null && !(dev is string)) return null;
                e.DeviceId = dev as string;
                DateTime? at = SmartJson.ParseDate(Json.Get(x, "installedAt"));
                if (e.Vendor == null || e.Id == null || e.Version == null || !at.HasValue) return null;
                if (e.Id.Length == 0 || e.Vendor.Length == 0 || e.Version.Length == 0) return null;
                if (e.Vendor.Length > MaxText || e.Id.Length > MaxText || e.Version.Length > MaxText || (e.DeviceId != null && e.DeviceId.Length > 2 * MaxText)) return null;
                e.InstalledAt = at.Value;
                object boot = Json.Get(x, "bootAt");
                if (boot != null)
                {
                    DateTime? b = SmartJson.ParseDate(boot);
                    if (!b.HasValue) return null;
                    e.BootAt = b;
                }
                l.Add(e);
            }
            return l;
        }
    }
}
