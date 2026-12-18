namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;

    // The readme of a Lenovo SSD firmware package, for the packages whose XML does not say which drive they are for. The readme
    // usually names the drives ("Samsung PM9A1, SK hynix PC801"), which is what PatchVice needs to tell "not for this PC" from "not sure".
    // Only the readme address of the package, only from the vendor hosts, small, kept in the cache folder.
    public static class StorageReadme
    {
        public const long MaxBytes = 128 * 1024;
        static readonly TimeSpan Keep = TimeSpan.FromDays(30);
        static readonly TimeSpan FailedFor = TimeSpan.FromMinutes(10);
        static readonly object gate = new object();
        static DateTime failedAt = DateTime.MinValue;

        // The real source for StorageFirmware.ReadmeSource. Null when the package has no readme or it cannot be read now.
        public static string ForUpdate(CatalogUpdate u)
        {
            if (u == null || string.IsNullOrEmpty(u.ReleaseNotesUrl) || DemoMode.Active) return null;
            PatchHttp http = new PatchHttp(Policy.MirrorHosts(), PcSettings.ProxyUrl);
            http.TimeoutMs = 8000;
            return Read(u.ReleaseNotesUrl, http, Path.Combine(Wiring.CacheFolder, "Readme"), delegate { return DateTime.UtcNow; });
        }

        public static string Read(string url, IFileFetcher fetcher, string folder, Func<DateTime> now)
        {
            try
            {
                if (fetcher == null || string.IsNullOrEmpty(url) || string.IsNullOrEmpty(folder)) return null;
                if (CatalogSourceRules.Refusal(url, null) != null) return null;
                string file = Path.Combine(folder, Hash(url) + ".txt");
                DateTime t = now();
                if (File.Exists(file) && t - File.GetLastWriteTimeUtc(file) < Keep) return Load(file);
                lock (gate)
                {
                    // After a failure (offline, blocked) the others of this scan are not tried: each would wait for its own time-out.
                    if (t - failedAt < FailedFor) return null;
                }
                Directory.CreateDirectory(folder);
                string tmp = file + "." + Guid.NewGuid().ToString("N").Substring(0, 6) + ".tmp";
                try
                {
                    fetcher.Fetch(url, tmp, MaxBytes, null, CancellationToken.None);
                    if (Load(tmp) == null) { File.Delete(tmp); return null; }
                    SafeIo.Commit(tmp, file);
                }
                catch (Exception ex)
                {
                    if (ex is OutOfMemoryException) throw;
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { }
                    lock (gate) failedAt = t;
                    return null;
                }
                return Load(file);
            }
            catch (Exception ex)
            {
                if (ex is OutOfMemoryException) throw;
                return null;
            }
        }

        // The text of the file, or null when it is too large or is not text.
        static string Load(string file)
        {
            FileInfo fi = new FileInfo(file);
            if (!fi.Exists || fi.Length > MaxBytes) return null;
            byte[] b = File.ReadAllBytes(file);
            int n = Math.Min(b.Length, 4096);
            for (int i = 0; i < n; i++) if (b[i] == 0 && !(i > 0 && i % 2 == 1)) return null;
            string s = b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE ? Encoding.Unicode.GetString(b, 2, b.Length - 2) : Encoding.UTF8.GetString(b);
            return s.Trim().Length == 0 ? null : s;
        }

        static string Hash(string url)
        {
            using (SHA256 h = SHA256.Create())
            {
                byte[] d = h.ComputeHash(Encoding.UTF8.GetBytes(url));
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < 8; i++) sb.Append(d[i].ToString("x2"));
                return sb.ToString();
            }
        }

        // For tests: forget the failure memory.
        public static void Reset()
        {
            lock (gate) failedAt = DateTime.MinValue;
        }
    }
}
