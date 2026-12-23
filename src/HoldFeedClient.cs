namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Threading;

    public sealed class HoldFeedResult
    {
        // The holds that are in force now (an ended "until" is left out). Never null.
        public List<HoldFeedEntry> Holds = new List<HoldFeedEntry>();
        // "none" (no feed policy, or nothing usable), "fresh" (read now) or "cache" (the last good copy).
        public string Source = "none";
        // Plain words for the log and the status; null when all is well.
        public string Note;
        public DateTime? FetchedUtc;
        // 1.6 (P): the pause of the feed (any ring) that has not ended; null when there is none.
        public HoldPause Pause;
    }

    // Reads the hold feed of the policy HoldFeed (an https address, or a UNC or local path of the file or its folder) once per run.
    // A failure never stops a run: the last good copy (holdfeed.json in the Smart folder, admin only) is used for HoldFeedMaxAgeDays.
    // 1.5 (I): the copy keeps only a hash of the address, so a SAS in it is not written to a second place.
    public sealed class HoldFeedClient
    {
        public const string CacheName = "holdfeed.json";
        const long MaxCacheBytes = 4 * HoldFeed.MaxBytes;

        readonly string cachePath;
        readonly Func<DateTime> nowUtc;
        readonly Func<string, IFileFetcher> newHttp;
        readonly Action<string> log;
        // 1.5 review: false when the copy was not made by an administrator or SYSTEM, so it is not used. Null in tests.
        public Func<string, bool> Trusted;
        // 1.6 (P): true for the pages: they only look, and never write, rewrite or remove the copy.
        public bool LookOnly;

        public HoldFeedClient(string cachePath, Func<DateTime> nowUtc, Func<string, IFileFetcher> newHttp, Action<string> log)
        {
            this.cachePath = cachePath;
            this.nowUtc = nowUtc ?? delegate { return DateTime.UtcNow; };
            this.newHttp = newHttp;
            this.log = log;
        }

        // The client of this PC: the Smart folder, the real clock, the real https.
        public static HoldFeedClient ForThisPc(Action<string> log)
        {
            HoldFeedClient c = new HoldFeedClient(Path.Combine(SmartPaths.Root, CacheName), null, delegate (string url)
            {
                Uri u = CatalogSourceRules.ParseHttps(url);
                PatchHttp http = new PatchHttp(new string[] { u == null ? "" : u.Host }, PcSettings.ProxyUrl);
                http.TotalSeconds = PatchHttp.FeedSeconds; // 1.5 review: one feed read never holds a run for long
                http.TimeoutMs = 20000;
                return http;
            }, log);
            c.Trusted = FeedCache.TrustedOnThisPc;
            return c;
        }

        // The feed as the policies say. source null or empty: no feed, no work.
        public HoldFeedResult Read(string source, int maxAgeDays)
        {
            HoldFeedResult r = new HoldFeedResult();
            if (string.IsNullOrWhiteSpace(source))
            {
                // 1.5 review: no feed any more, so no copy is kept (a copy of 1.4 holds the address in clear).
                try { if (!LookOnly && File.Exists(cachePath)) File.Delete(cachePath); } catch (Exception) { }
                return r;
            }
            DateTime now = nowUtc();
            string error = null, text = null;
            HoldFeed feed = null;
            try
            {
                text = Fetch(source.Trim(), out error);
                if (text != null) feed = HoldFeed.Parse(text, out error);
            }
            catch (Exception ex) { error = Plain(ex); feed = null; }
            if (feed != null)
            {
                r.Source = "fresh";
                r.FetchedUtc = now;
                r.Holds = feed.Active(now);
                r.Pause = HoldPause.At(feed.Pause, now); // 1.6 (P)
                if (!LookOnly) SaveCache(source.Trim(), now, text);
                return r;
            }
            string why = error ?? "It could not be read.";
            DateTime fetched;
            HoldFeed cached = LoadCache(source.Trim(), now, Math.Max(1, maxAgeDays), out fetched);
            if (cached != null)
            {
                r.Source = "cache";
                r.FetchedUtc = fetched;
                r.Holds = cached.Active(now);
                r.Pause = HoldPause.At(cached.Pause, now); // 1.6 (P): "until" ends it even when the feed cannot be read
                // 1.5 review: the holds of a copy never run out with the age of the copy. A hold only blocks.
                bool old = now - fetched > TimeSpan.FromDays(Math.Max(1, maxAgeDays));
                r.Note = "The hold feed could not be read: " + why + " The copy from " + fetched.ToLocalTime().ToString("d MMM", CultureInfo.InvariantCulture) + " is used." +
                    (old ? " It is older than " + Math.Max(1, maxAgeDays) + " days: its holds stay until the feed can be read again." : "");
            }
            else r.Note = "The hold feed could not be read: " + why + " There is no copy of it on this PC, so no holds come from the feed.";
            Say(r.Note);
            return r;
        }

        void Say(string t)
        {
            if (log == null) return;
            try { log(t); } catch (Exception) { }
        }

        static string Plain(Exception ex)
        {
            // 1.5 (I): an error text of the downloader may repeat the address; its query (a SAS) is never shown.
            string m = ex == null ? "" : ReportScrub.Addresses(ex.Message);
            if (m.Length > 160) m = m.Substring(0, 160);
            return m.Length == 0 ? "It could not be read." : m.TrimEnd('.') + ".";
        }

        // The text of the feed, or null and the reason. https goes through the safe downloader (https only, size cap); a path is read with a size cap.
        string Fetch(string source, out string error)
        {
            error = null;
            if (source.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) { error = "Only https addresses are used, not http."; return null; }
            if (source.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                if (CatalogSourceRules.ParseHttps(source) == null) { error = "The address is not an https address on the normal port."; return null; }
                if (newHttp == null) { error = "There is no way to reach the address."; return null; }
                string tmp = Path.Combine(Path.GetDirectoryName(cachePath), "holdfeed.download.tmp");
                if (LookOnly) tmp = Path.Combine(Path.GetTempPath(), "PatchVice-holds." + Guid.NewGuid().ToString("N") + ".tmp"); // 1.6 (P): no admin folder
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(tmp));
                    newHttp(source).Fetch(source, tmp, HoldFeed.MaxBytes, null, CancellationToken.None);
                    return ReadFile(tmp, out error);
                }
                finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { } }
            }
            if (!WinPath.IsValid(source) || !WinPath.IsPathRooted(source)) { error = "The path is not a full path or an https address."; return null; }
            string file = source;
            if (Directory.Exists(source)) file = WinPath.Combine(source, HoldFeed.FileName);
            else if (!string.Equals(WinPath.GetExtension(source), ".json", StringComparison.OrdinalIgnoreCase)) { error = "The file is not a .json file."; return null; }
            if (!File.Exists(file)) { error = "The file " + WinPath.GetFileName(file) + " was not found."; return null; }
            return ReadFile(file, out error);
        }

        static string ReadFile(string file, out string error)
        {
            error = null;
            FileInfo fi = new FileInfo(file);
            if (fi.Length > HoldFeed.MaxBytes) { error = "The file is larger than " + HoldFeed.MaxBytes / 1024 + " KB."; return null; }
            // Read at most one byte more than allowed, so a file that grows after the check above is never read whole.
            byte[] b;
            using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (MemoryStream ms = new MemoryStream())
            {
                byte[] buf = new byte[8192];
                int n;
                while (ms.Length <= HoldFeed.MaxBytes && (n = fs.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
                b = ms.ToArray();
            }
            if (b.Length > HoldFeed.MaxBytes) { error = "The file is larger than " + HoldFeed.MaxBytes / 1024 + " KB."; return null; }
            try { return new UTF8Encoding(false, true).GetString(b); }
            catch (Exception) { error = "The file is not text."; return null; }
        }

        // 1.5 (I)
        static string Hash(string source)
        {
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(FeedCache.KeyOf(source)))); // 1.5 review: without the query
        }

        // A SHA-256 in base64: 44 characters ending in "=". No path or address looks like that.
        static bool IsHash(string s)
        {
            return s.Length == 44 && s[43] == '=' && s.IndexOf(':') < 0 && s.IndexOf('\\') < 0 && s.IndexOf('.') < 0;
        }

        void SaveCache(string source, DateTime now, string text)
        {
            try
            {
                JsonWriter w = new JsonWriter();
                w.Begin(null).Num("schema", 1).Str("fetched", now.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)).Str("source", Hash(source)).Str("feed", text).End(); // 1.5 (I)
                SafeIo.WriteAtomic(cachePath, w.ToString() + "\n", new UTF8Encoding(false));
                FeedCache.OwnByAdministrators(cachePath);
            }
            catch (Exception ex) { Say("The hold feed copy could not be saved: " + Plain(ex)); }
        }

        // The last good copy when it is for the same address; else null.
        HoldFeed LoadCache(string source, DateTime now, int maxAgeDays, out DateTime fetched)
        {
            fetched = DateTime.MinValue;
            try
            {
                if (!File.Exists(cachePath) || (Trusted != null && !Trusted(cachePath))) return null;
                string raw = new UTF8Encoding(false).GetString(SafeIo.ReadLimited(cachePath, MaxCacheBytes));
                bool complete;
                Dictionary<string, object> d = Json.Parse(raw, out complete) as Dictionary<string, object>;
                if (d == null || !complete) return null;
                // 1.5 (I): a copy of 1.4 holds the address in clear. It is rewritten with the hash at once, whatever becomes of it.
                string stored = Json.Get(d, "source") as string;
                if (stored == null) return null;
                if (!IsHash(stored) && LookOnly) stored = Hash(stored); // 1.6 (P)
                if (!IsHash(stored))
                {
                    stored = Hash(stored);
                    JsonWriter w = new JsonWriter();
                    w.Begin(null).Num("schema", 1).Str("fetched", Json.Get(d, "fetched") as string ?? "").Str("source", stored).Str("feed", Json.Get(d, "feed") as string ?? "").End();
                    try { SafeIo.WriteAtomic(cachePath, w.ToString() + "\n", new UTF8Encoding(false)); }
                    catch (Exception ex) { Say("The hold feed copy could not be saved: " + Plain(ex)); }
                }
                if (!string.Equals(stored, Hash(source), StringComparison.Ordinal)) return null;
                DateTime f;
                string fs = Json.Get(d, "fetched") as string;
                if (fs == null || !DateTime.TryParseExact(fs, "yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out f)) return null;
                // 1.5 review: no age rule here. A hold only blocks, so the holds of the last good copy stay however old it is.
                string err;
                HoldFeed feed = HoldFeed.Parse(Json.Get(d, "feed") as string, out err);
                if (feed == null) return null;
                fetched = f;
                return feed;
            }
            catch (Exception) { return null; }
        }
    }
}
