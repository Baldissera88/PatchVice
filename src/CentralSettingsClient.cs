namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Threading;

    public sealed class CentralSettingsResult
    {
        // Null when there is nothing to use: the PC then keeps its local settings.
        public CentralSettings Settings;
        // "none", "fresh" (read now) or "cache" (the last good copy).
        public string Source = "none";
        public DateTime? FetchedUtc;
        // True when the last try to read the file did not work.
        public bool Failed;
        // Where the file is, without a user name or a query, so that no secret is shown or logged.
        public string FeedName;
        // Plain words for the log; null when all is well.
        public string Note;
        // 1.5 review: a SettingsFeed is set, and there is neither a fresh file nor a copy young enough. The PC then only reports.
        public bool Missing;
        // 1.5 review: the copy that is too old to be used. Only its holds are still kept: a hold only blocks.
        public CentralSettings Stale;
        public DateTime? StaleFetchedUtc;
    }

    // The central settings of the policy SettingsFeed (an https address, or a UNC or local path of the file or its folder).
    // Read fetches the file and is for the agent, once per run. Cached only looks at the copy on this PC and is for everyone else,
    // so no page or notice ever waits for the network. The copy (settings.cache.json in the Smart folder) is written by SYSTEM or
    // an administrator, can be read by users, and holds no address and no other computer's name.
    public sealed class CentralSettingsClient
    {
        public const string CacheName = "settings.cache.json";
        public const string ViewName = "settings.view.json";
        public const string ReportOnlyWhy = "so this PC only reports until they can be read: nothing is installed and nothing restarts.";
        const string DownloadName = "settings.download.tmp";
        // The copy holds the file as one JSON text, so it can be a good deal longer than the file.
        const int MaxCopyText = 4 * CentralSettings.MaxBytes;
        const long MaxCacheBytes = 8 * CentralSettings.MaxBytes;
        const string Stamp = "yyyy-MM-ddTHH:mm:ssZ";

        readonly string cachePath;
        readonly Func<DateTime> nowUtc;
        readonly Func<string, IFileFetcher> newHttp;
        readonly Action<string> log;

        // The computer name, to keep only this PC's entry of the devices list in the copy.
        public Func<string> DeviceName = delegate { return Environment.MachineName; };
        // Lets users read the copy for the page and the tray. Null in tests.
        public Action<string> Protect;
        // 1.5 review: the second copy, which users can read. SYSTEM and administrators read the first one (cachePath), which
        // users cannot open, so nobody can block or replace what the agent and the service decide on. Null: no second copy.
        public string ViewPath;
        // True for a process without administrator rights (the page, the tray): it reads the second copy.
        public bool ReadView;
        // How often a copy was read from disk (for the test of the quick read).
        public static int CopyReads;
        // False when the copy was not made by an administrator or SYSTEM, so it is not used.
        public Func<string, bool> Trusted;

        public CentralSettingsClient(string cachePath, Func<DateTime> nowUtc, Func<string, IFileFetcher> newHttp, Action<string> log)
        {
            this.cachePath = cachePath;
            this.nowUtc = nowUtc ?? delegate { return DateTime.UtcNow; };
            this.newHttp = newHttp;
            this.log = log;
        }

        // The client of this PC: the Smart folder, the real clock, the real https.
        public static CentralSettingsClient ForThisPc(Action<string> log)
        {
            CentralSettingsClient c = new CentralSettingsClient(Path.Combine(SmartPaths.Root, CacheName), null, delegate (string url)
            {
                Uri u = CatalogSourceRules.ParseHttps(url);
                PatchHttp http = new PatchHttp(new string[] { u == null ? "" : u.Host }, PcSettings.ProxyUrl);
                http.TotalSeconds = PatchHttp.FeedSeconds; // 1.5 review: one feed read never holds a run for long
                http.TimeoutMs = 20000;
                return http;
            }, log);
            c.Protect = delegate (string file)
            {
                string warning = SmartPaths.MakeStatusReadable(file);
                if (warning != null && log != null) log(warning);
            };
            c.Trusted = FeedCache.TrustedOnThisPc; // 1.5 review
            c.ViewPath = Path.Combine(SmartPaths.Root, ViewName);
            c.ReadView = Path.DirectorySeparatorChar == '\\' && !ProgramDataAcl.IsAdmin();
            return c;
        }

        // The address as it may be shown: no user name, no query, no fragment.
        public static string Display(string source)
        {
            if (source == null) return "";
            string s = source.Trim();
            if (s.IndexOf("://", StringComparison.Ordinal) < 0) return s;
            Uri u;
            if (Uri.TryCreate(s, UriKind.Absolute, out u) && !string.IsNullOrEmpty(u.Host)) return u.Host + u.AbsolutePath;
            return "the address in the policy";
        }

        // Fetches the file. source null or empty: nothing is done.
        public CentralSettingsResult Read(string source, int maxAgeDays)
        {
            CentralSettingsResult r = new CentralSettingsResult();
            if (string.IsNullOrWhiteSpace(source)) return r;
            source = source.Trim();
            int days = Math.Max(1, maxAgeDays);
            DateTime now = nowUtc();
            string error = null;
            CentralSettings feed = null;
            try
            {
                string text = Fetch(source, out error);
                if (text != null) feed = CentralSettings.Parse(text, out error);
            }
            catch (Exception ex) { error = Plain(source, ex); feed = null; }
            if (feed != null)
            {
                r.Source = "fresh";
                r.FetchedUtc = now;
                r.Settings = feed;
                r.FeedName = Display(source);
                SaveCache(source, now, false, feed);
                return r;
            }
            r = Cached(source, days);
            r.Failed = true;
            string why = error ?? "It could not be read.";
            r.Note = "The central settings could not be read: " + why + (r.Settings != null
                ? " The copy from " + r.FetchedUtc.Value.ToLocalTime().ToString("d MMM", CultureInfo.InvariantCulture) + " is used."
                : " There is no copy from the last " + days + " days, " + ReportOnlyWhy);
            // 1.5 review: a failed read never overwrites a good copy. The copy of this address is kept as it is and only marked;
            // a copy of another address is left alone.
            CentralSettings kept = r.Settings ?? r.Stale;
            if (kept != null) SaveCache(source, r.Settings != null ? r.FetchedUtc : r.StaleFetchedUtc, true, kept);
            else if (!File.Exists(cachePath)) SaveCache(source, null, true, null);
            Say(r.Note);
            return r;
        }

        // The last good copy when it is for the same source and not older than maxAgeDays. Never asks the network.
        public CentralSettingsResult Cached(string source, int maxAgeDays)
        {
            CentralSettingsResult r = new CentralSettingsResult();
            if (string.IsNullOrWhiteSpace(source)) return r;
            source = source.Trim();
            r.FeedName = Display(source);
            r.Missing = true; // 1.5 review: until a copy that can be used is found
            string path = ReadView && ViewPath != null ? ViewPath : cachePath;
            try
            {
                if (!File.Exists(path) || (Trusted != null && !Trusted(path))) return r;
                CopyReads++;
                string raw = new UTF8Encoding(false).GetString(SafeIo.ReadLimited(path, MaxCacheBytes));
                bool complete;
                Dictionary<string, object> d = Json.Parse(raw, out complete) as Dictionary<string, object>;
                if (d == null || !complete) return r;
                if (!string.Equals(Json.Get(d, "source") as string, Hash(source), StringComparison.Ordinal)) return r;
                r.Failed = Json.Get(d, "failed") is bool && (bool)Json.Get(d, "failed");
                DateTime f, now = nowUtc();
                string fs = Json.Get(d, "fetched") as string;
                if (fs == null || !DateTime.TryParseExact(fs, Stamp, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out f)) return r;
                string err;
                CentralSettings c = CentralSettings.Parse(Json.Get(d, "feed") as string, MaxCopyText, out err);
                if (c == null) return r;
                // A copy from the future (a clock that jumped) is not trusted, and one that is too old is not used: only its holds stay.
                if (f > now.AddMinutes(10) || now - f > TimeSpan.FromDays(Math.Max(1, maxAgeDays))) { r.Stale = c; r.StaleFetchedUtc = f; return r; }
                r.Missing = false;
                r.Settings = c;
                r.Source = "cache";
                r.FetchedUtc = f;
            }
            catch (Exception) { }
            return r;
        }

        // 1.5 review: the copy as Cached gives it, read from disk again only when the file changed or a minute went by. For the
        // service and the tray, which ask every few seconds.
        static readonly object quickGate = new object();
        static string quickStamp;
        static DateTime quickAt;
        static CentralSettingsResult quick;

        public CentralSettingsResult CachedQuick(string source, int maxAgeDays)
        {
            string path = ReadView && ViewPath != null ? ViewPath : cachePath;
            string stamp = path + "|" + (source ?? "") + "|" + maxAgeDays + "|";
            try
            {
                FileInfo fi = new FileInfo(path);
                stamp += fi.Exists ? fi.LastWriteTimeUtc.Ticks + "|" + fi.Length : "none";
            }
            catch (Exception) { stamp += "unknown"; }
            DateTime now = nowUtc();
            lock (quickGate)
            {
                if (quick != null && quickStamp == stamp && now >= quickAt && (now - quickAt).TotalSeconds < 60) return quick;
            }
            CentralSettingsResult r = Cached(source, maxAgeDays);
            lock (quickGate) { quick = r; quickStamp = stamp; quickAt = now; }
            return r;
        }

        void SaveCache(string source, DateTime? fetched, bool failed, CentralSettings c)
        {
            try
            {
                JsonWriter w = new JsonWriter();
                w.Begin(null).Num("schema", 1).Str("source", Hash(source)).Bool("failed", failed);
                if (c != null && fetched.HasValue) w.Str("fetched", fetched.Value.ToString(Stamp, CultureInfo.InvariantCulture)).Str("feed", OwnPart(c).Render(true));
                w.End();
                SafeIo.WriteAtomic(cachePath, w.ToString() + "\n", new UTF8Encoding(false));
                FeedCache.OwnByAdministrators(cachePath);
                // 1.5 review: users read the second copy only; the first one stays for SYSTEM and administrators.
                if (ViewPath != null)
                {
                    SafeIo.WriteAtomic(ViewPath, w.ToString() + "\n", new UTF8Encoding(false));
                    FeedCache.OwnByAdministrators(ViewPath);
                    if (Protect != null) Protect(ViewPath);
                }
            }
            catch (Exception ex) { Say("The copy of the central settings could not be saved: " + Plain(source, ex)); }
        }

        // The file without the other computers of the devices list.
        CentralSettings OwnPart(CentralSettings all)
        {
            CentralSettings c = new CentralSettings();
            c.Generated = all.Generated;
            c.By = all.By;
            foreach (KeyValuePair<string, object> kv in all.Default) c.Default[kv.Key] = kv.Value;
            foreach (KeyValuePair<string, Dictionary<string, object>> g in all.Groups) c.Groups[g.Key] = g.Value;
            string device = DeviceName == null ? null : DeviceName();
            string group;
            if (!string.IsNullOrEmpty(device) && all.Devices.TryGetValue(device, out group)) c.Devices[device] = group;
            return c;
        }

        static string Hash(string source)
        {
            using (SHA256 sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(FeedCache.KeyOf(source)))).Replace("-", "").ToLowerInvariant(); // 1.5 review: without the query
        }

        void Say(string t)
        {
            if (log == null) return;
            try { log(t); } catch (Exception) { }
        }

        // The message of an error without the address or a query in it.
        static string Plain(string source, Exception ex)
        {
            string m = ex == null ? "" : ex.Message;
            if (!string.IsNullOrEmpty(source) && source.IndexOf("://", StringComparison.Ordinal) >= 0)
            {
                m = m.Replace(source, Display(source));
                m = Regex.Replace(m, "\\?\\S*", "");
            }
            m = ReportScrub.Addresses(m);   // 1.5 (I): any other address an error repeats
            if (m.Length > 160) m = m.Substring(0, 160);
            return m.Length == 0 ? "It could not be read." : m.TrimEnd('.') + ".";
        }

        // The text of the file, or null and the reason. https goes through the safe downloader; a path is read with a size cap.
        string Fetch(string source, out string error)
        {
            error = null;
            if (source.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) { error = "Only https addresses are used, not http."; return null; }
            if (source.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                if (CatalogSourceRules.ParseHttps(source) == null) { error = "The address is not an https address on the normal port."; return null; }
                if (newHttp == null) { error = "There is no way to reach the address."; return null; }
                string tmp = Path.Combine(Path.GetDirectoryName(cachePath), DownloadName);
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(cachePath));
                    newHttp(source).Fetch(source, tmp, CentralSettings.MaxBytes, null, CancellationToken.None);
                    return ReadFile(tmp, out error);
                }
                finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { } }
            }
            if (!WinPath.IsValid(source) || !WinPath.IsPathRooted(source)) { error = "The path is not a full path or an https address."; return null; }
            string file = source;
            if (Directory.Exists(source)) file = WinPath.Combine(source, CentralSettings.FileName);
            else if (!string.Equals(WinPath.GetExtension(source), ".json", StringComparison.OrdinalIgnoreCase)) { error = "The file is not a .json file."; return null; }
            if (!File.Exists(file)) { error = "The file " + WinPath.GetFileName(file) + " was not found."; return null; }
            return ReadFile(file, out error);
        }

        static string ReadFile(string file, out string error)
        {
            error = null;
            string tooBig = "The file is larger than " + CentralSettings.MaxBytes / 1024 + " KB.";
            if (new FileInfo(file).Length > CentralSettings.MaxBytes) { error = tooBig; return null; }
            // Read at most one byte more than allowed, so a file that grows after the check above is never read whole.
            byte[] b = new byte[CentralSettings.MaxBytes + 1];
            int total = 0, n;
            using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                while (total < b.Length && (n = fs.Read(b, total, b.Length - total)) > 0) total += n;
            if (total > CentralSettings.MaxBytes) { error = tooBig; return null; }
            try { return new UTF8Encoding(false, true).GetString(b, 0, total); }
            catch (Exception) { error = "The file is not text."; return null; }
        }
    }
}
