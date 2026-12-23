namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Threading;

    public sealed class ApprovalFeedResult
    {
        // What the list approves. Never null; empty when nothing could be read.
        public List<ApprovalEntry> Approved = new List<ApprovalEntry>();
        // "none" (no feed policy, or nothing usable), "fresh" (read now) or "cache" (the last good copy).
        public string Source = "none";
        // Plain words for the log and the status; null when all is well.
        public string Note;
        public DateTime? FetchedUtc;
    }

    // Reads the approval list of the policy ApprovalFeed (an https address, or a UNC or local path of the file or its folder) once per run.
    // A failure never stops a run: the last good copy (approvals.cache.json in the Smart folder) is used for ApprovalFeedMaxAgeDays.
    // Without a list and without a copy that is young enough nothing is approved. The copy keeps only a hash of the address, so a
    // SAS in it is not written to a second place.
    public sealed class ApprovalFeedClient
    {
        public const string CacheName = "approvals.cache.json";
        const string DownloadName = "approvals.download.tmp";
        const long MaxCacheBytes = 8L * ApprovalFeed.MaxBytes;

        readonly string cachePath;
        readonly Func<DateTime> nowUtc;
        readonly Func<string, IFileFetcher> newHttp;
        readonly Action<string> log;
        // 1.5 review: false when the copy was not made by an administrator or SYSTEM, so it is not used. Null in tests.
        public Func<string, bool> Trusted;

        public ApprovalFeedClient(string cachePath, Func<DateTime> nowUtc, Func<string, IFileFetcher> newHttp, Action<string> log)
        {
            this.cachePath = cachePath;
            this.nowUtc = nowUtc ?? delegate { return DateTime.UtcNow; };
            this.newHttp = newHttp;
            this.log = log;
        }

        // The client of this PC: the Smart folder, the real clock, the real https.
        public static ApprovalFeedClient ForThisPc(Action<string> log)
        {
            ApprovalFeedClient c = new ApprovalFeedClient(Path.Combine(SmartPaths.Root, CacheName), null, delegate (string url)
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

        // The list as the policies say. source null or empty: no list, nothing is approved.
        public ApprovalFeedResult Read(string source, int maxAgeDays)
        {
            ApprovalFeedResult r = new ApprovalFeedResult();
            if (string.IsNullOrWhiteSpace(source)) { r.Note = "No approval list is set (policy ApprovalFeed)."; return r; }
            DateTime now = nowUtc();
            string error = null, text = null;
            ApprovalFeed feed = null;
            try
            {
                text = Fetch(source.Trim(), out error);
                if (text != null) feed = ApprovalFeed.Parse(text, out error);
            }
            catch (Exception ex) { error = Plain(ex); feed = null; }
            if (feed != null)
            {
                r.Source = "fresh";
                r.FetchedUtc = now;
                r.Approved = feed.Approved;
                SaveCache(source.Trim(), now, text);
                return r;
            }
            string why = error ?? "It could not be read.";
            DateTime fetched;
            ApprovalFeed cached = LoadCache(source.Trim(), now, Math.Max(1, maxAgeDays), out fetched);
            if (cached != null)
            {
                r.Source = "cache";
                r.FetchedUtc = fetched;
                r.Approved = cached.Approved;
                r.Note = "The approval list could not be read: " + why + " The copy from " + fetched.ToLocalTime().ToString("d MMM", CultureInfo.InvariantCulture) + " is used.";
            }
            else r.Note = "The approval list could not be read: " + why + " There is no copy from the last " + Math.Max(1, maxAgeDays) + " days, so nothing is approved.";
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
            string m = ex == null ? "" : ex.Message;
            m = WithoutQuery(m);
            if (m.Length > 160) m = m.Substring(0, 160);
            return m.Length == 0 ? "It could not be read." : m.TrimEnd('.') + ".";
        }

        // An error text of the downloader may repeat the address; its query (a SAS) is never shown.
        static string WithoutQuery(string text)
        {
            return System.Text.RegularExpressions.Regex.Replace(text ?? "", "(https?://[^\\s?\"']*)\\?[^\\s\"']*", "$1");
        }

        static string Hash(string source)
        {
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(FeedCache.KeyOf(source)))); // 1.5 review: without the query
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
                string tmp = Path.Combine(Path.GetDirectoryName(cachePath), DownloadName);
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(cachePath));
                    newHttp(source).Fetch(source, tmp, ApprovalFeed.MaxBytes, null, CancellationToken.None);
                    return ReadFile(tmp, out error);
                }
                finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { } }
            }
            if (!WinPath.IsValid(source) || !WinPath.IsPathRooted(source)) { error = "The path is not a full path or an https address."; return null; }
            string file = source;
            if (Directory.Exists(source)) file = WinPath.Combine(source, ApprovalFeed.FileName);
            else if (!string.Equals(WinPath.GetExtension(source), ".json", StringComparison.OrdinalIgnoreCase)) { error = "The file is not a .json file."; return null; }
            if (!File.Exists(file)) { error = "The file " + WinPath.GetFileName(file) + " was not found."; return null; }
            return ReadFile(file, out error);
        }

        static string ReadFile(string file, out string error)
        {
            error = null;
            FileInfo fi = new FileInfo(file);
            if (fi.Length > ApprovalFeed.MaxBytes) { error = "The file is larger than " + ApprovalFeed.MaxBytes / 1024 + " KB."; return null; }
            // Read at most one byte more than allowed, so a file that grows after the check above is never read whole.
            byte[] b;
            using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (MemoryStream ms = new MemoryStream())
            {
                byte[] buf = new byte[8192];
                int n;
                while (ms.Length <= ApprovalFeed.MaxBytes && (n = fs.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
                b = ms.ToArray();
            }
            if (b.Length > ApprovalFeed.MaxBytes) { error = "The file is larger than " + ApprovalFeed.MaxBytes / 1024 + " KB."; return null; }
            try { return new UTF8Encoding(false, true).GetString(b); }
            catch (Exception) { error = "The file is not text."; return null; }
        }

        void SaveCache(string source, DateTime now, string text)
        {
            try
            {
                JsonWriter w = new JsonWriter();
                w.Begin(null).Num("schema", 1).Str("fetched", now.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)).Str("source", Hash(source)).Str("feed", text).End();
                SafeIo.WriteAtomic(cachePath, w.ToString() + "\n", new UTF8Encoding(false));
                FeedCache.OwnByAdministrators(cachePath);
            }
            catch (Exception ex) { Say("The approval list copy could not be saved: " + Plain(ex)); }
        }

        // The last good copy when it is for the same source and not older than maxAgeDays; else null.
        ApprovalFeed LoadCache(string source, DateTime now, int maxAgeDays, out DateTime fetched)
        {
            fetched = DateTime.MinValue;
            try
            {
                if (!File.Exists(cachePath) || (Trusted != null && !Trusted(cachePath))) return null;
                string raw = new UTF8Encoding(false).GetString(SafeIo.ReadLimited(cachePath, MaxCacheBytes));
                bool complete;
                Dictionary<string, object> d = Json.Parse(raw, out complete) as Dictionary<string, object>;
                if (d == null || !complete) return null;
                if (!string.Equals(Json.Get(d, "source") as string, Hash(source), StringComparison.Ordinal)) return null;
                DateTime f;
                string fs = Json.Get(d, "fetched") as string;
                if (fs == null || !DateTime.TryParseExact(fs, "yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out f)) return null;
                // A copy from the future (a clock that jumped) is not trusted.
                if (f > now.AddMinutes(10) || now - f > TimeSpan.FromDays(maxAgeDays)) return null;
                string err;
                ApprovalFeed feed = ApprovalFeed.Parse(Json.Get(d, "feed") as string, out err);
                if (feed == null) return null;
                fetched = f;
                return feed;
            }
            catch (Exception) { return null; }
        }
    }
}
