namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    // The real ICatalogSource: https to the vendor hosts (and mirrors), a cache of 24 hours, signed cabs checked, cabs unpacked.
    public sealed class CatalogSource : ICatalogSource, IFileFetcher
    {
        readonly string cacheFolder;
        readonly IFileFetcher transport;
        readonly List<string> extraHosts = new List<string>();
        readonly object gate = new object();

        public TimeSpan Ttl = TimeSpan.FromHours(24);
        // Ignore the cache for the next answers.
        public bool ForceRefresh;
        // A mirror may serve an unsigned cab (the administrator's own copy). Vendor hosts never may.
        public bool AllowUnsignedMirror;
        public long MaxTextBytes = 64L * 1024 * 1024;
        public long MaxCabBytes = 256L * 1024 * 1024;
        public int ExtractTimeoutMs = 180000;
        // Extra signer names to accept besides the vendor (Trust.DefaultExtra otherwise).
        public List<string> ExtraSigners;

        bool lastFromCache, lastSignatureChecked, lastStale;
        string lastWarning;

        public CatalogSource(string cacheFolder, IEnumerable<string> extraHosts, string proxyUrl)
            : this(cacheFolder, extraHosts, new PatchHttp(extraHosts, proxyUrl))
        {
        }

        // With another transport (tests, or a fetcher with special rules).
        public CatalogSource(string cacheFolder, IEnumerable<string> extraHosts, IFileFetcher transport)
        {
            if (string.IsNullOrEmpty(cacheFolder)) throw new ArgumentException("cacheFolder");
            if (transport == null) throw new ArgumentNullException("transport");
            this.cacheFolder = cacheFolder;
            this.transport = transport;
            if (extraHosts != null)
                foreach (string h in extraHosts)
                    if (!string.IsNullOrEmpty(h)) this.extraHosts.Add(h);
        }

        public bool LastFromCache { get { lock (gate) return lastFromCache; } }
        public bool LastSignatureChecked { get { lock (gate) return lastSignatureChecked; } }
        // The last answer came from an old cache copy because the network failed.
        public bool LastStale { get { lock (gate) return lastStale; } }
        // The plain-words warning of the last answer (stale cache, unsigned mirror), or null.
        public string LastWarning { get { lock (gate) return lastWarning; } }

        void Reset()
        {
            lock (gate) { lastFromCache = false; lastSignatureChecked = false; lastStale = false; lastWarning = null; }
        }

        public string GetText(string url, CancellationToken cancel)
        {
            Reset();
            string file = Ensure(url, ".txt", MaxTextBytes, cancel);
            return ReadText(file);
        }

        public string GetCabXml(string url, string innerName, bool checkSignature, CancellationToken cancel)
        {
            Reset();
            string file = Ensure(url, ".cab", MaxCabBytes, cancel);
            Uri u = CatalogSourceRules.ParseHttps(url);
            Vendor expected = u == null ? Vendor.Unknown : CatalogSourceRules.VendorForHost(u.Host);
            bool signed = false;
            if (checkSignature)
            {
                TrustResult t = expected == Vendor.Unknown ? Trust.Check(file) : Trust.CheckVendor(file, expected, ExtraSigners ?? new List<string>(TrustRules.DefaultExtra(expected)));
                if (t.Valid) signed = true;
                else if (expected == Vendor.Unknown && AllowUnsignedMirror)
                {
                    lock (gate) lastWarning = Append(lastWarning, "The catalog from the mirror is not signed (" + t.Message + ") and was accepted by setting.");
                }
                else
                {
                    // A bad file must not stay in the cache.
                    try { File.Delete(file); } catch (Exception) { }
                    throw new InvalidDataException("The catalog was refused: " + t.Message + " Address: " + url);
                }
            }
            lock (gate) lastSignatureChecked = signed;
            string dir = Path.Combine(cacheFolder, "x-" + Guid.NewGuid().ToString("N"));
            try
            {
                List<string> files = Cabinet.Extract(file, dir, ExtractTimeoutMs, cancel);
                string pick = Pick(files, innerName);
                if (pick == null) throw new InvalidDataException("The catalog cabinet holds no " + (innerName ?? "XML") + " file.");
                return ReadText(pick);
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        // The file named innerName (any folder, any case), or the only/first .xml.
        public static string Pick(List<string> files, string innerName)
        {
            if (files == null) return null;
            if (!string.IsNullOrEmpty(innerName))
            {
                foreach (string f in files)
                    if (string.Equals(Path.GetFileName(f), innerName, StringComparison.OrdinalIgnoreCase)) return f;
                return null;
            }
            foreach (string f in files)
                if (f.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) return f;
            return files.Count == 1 ? files[0] : null;
        }

        static string Append(string a, string b)
        {
            return string.IsNullOrEmpty(a) ? b : a + " " + b;
        }

        // The cached copy of the address, fetched first when missing or old (or ForceRefresh). On a network failure an old copy
        // is used and LastStale is set.
        string Ensure(string url, string ext, long max, CancellationToken cancel)
        {
            string refuse = CatalogSourceRules.Refusal(url, extraHosts);
            if (refuse != null) throw new InvalidOperationException(refuse);
            Directory.CreateDirectory(cacheFolder);
            string path = Path.Combine(cacheFolder, CatalogSourceRules.CacheKey(url) + ext);
            bool exists = File.Exists(path);
            if (exists && !ForceRefresh && CatalogSourceRules.IsFresh(File.GetLastWriteTimeUtc(path), DateTime.UtcNow, Ttl) && new FileInfo(path).Length > 0)
            {
                lock (gate) lastFromCache = true;
                return path;
            }
            string tmp = Path.Combine(cacheFolder, CatalogSourceRules.CacheKey(url) + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ext + ".tmp");
            try
            {
                transport.Fetch(url, tmp, max, null, cancel);
                FileInfo fi = new FileInfo(tmp);
                if (!fi.Exists || fi.Length == 0) throw new InvalidDataException("The server sent an empty file.");
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
                return path;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { }
                if (exists && new FileInfo(path).Length > 0)
                {
                    DateTime w = File.GetLastWriteTime(path);
                    lock (gate)
                    {
                        lastFromCache = true;
                        lastStale = true;
                        lastWarning = Append(lastWarning, "The vendor site could not be reached (" + ex.Message + "). Using the copy from " + w.ToString("d MMM yyyy HH:mm") + ".");
                    }
                    return path;
                }
                throw;
            }
        }

        static string ReadText(string file)
        {
            byte[] b = File.ReadAllBytes(file);
            return DecodeText(b);
        }

        // UTF-8 (with or without BOM) or UTF-16 with BOM.
        public static string DecodeText(byte[] b)
        {
            if (b == null || b.Length == 0) return "";
            Encoding enc = new UTF8Encoding(false);
            int skip = 0;
            if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) { enc = Encoding.Unicode; skip = 2; }
            else if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) { enc = Encoding.BigEndianUnicode; skip = 2; }
            else if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) { skip = 3; }
            return enc.GetString(b, skip, b.Length - skip);
        }

        // Download through the same address rules (used by the downloader).
        public void Fetch(string url, string destFile, long maxBytes, Action<long, long> progress, CancellationToken cancel)
        {
            string refuse = CatalogSourceRules.Refusal(url, extraHosts);
            if (refuse != null) throw new InvalidOperationException(refuse);
            transport.Fetch(url, destFile, maxBytes, progress, cancel);
        }

        // Deletes cache files older than the given age. Returns how many.
        public int Purge(TimeSpan olderThan)
        {
            int n = 0;
            try
            {
                if (!Directory.Exists(cacheFolder)) return 0;
                foreach (string f in Directory.GetFiles(cacheFolder))
                {
                    try
                    {
                        if (DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > olderThan) { File.Delete(f); n++; }
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
            return n;
        }
    }
}
