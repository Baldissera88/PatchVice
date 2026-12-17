namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;

    public sealed class HashMismatchException : Exception
    {
        public string File;
        public string Algorithm;
        public string Expected;
        public string Actual;

        public HashMismatchException(string file, string algorithm, string expected, string actual)
            : base("The downloaded file " + WinPath.GetFileName(file) + " does not match the checksum of the catalog (" + algorithm + "). It was deleted and not run.")
        {
            File = file; Algorithm = algorithm; Expected = expected; Actual = actual;
        }
    }

    public sealed class DownloadProgress
    {
        public string FileName;
        public long Done;
        public long Total;
        // 1-based position of the file and the number of files.
        public int Index;
        public int Count;
        public int Percent { get { return Total > 0 ? (int)Math.Min(100, Done * 100 / Total) : 0; } }
    }

    public sealed class DownloadResult
    {
        // The folder of the package.
        public string Dir;
        // The main installer.
        public string MainFile;
        public List<string> Files = new List<string>();
        // True when every file was already there and matched.
        public bool Reused;
    }

    // Downloads the files of an update into <downloads>\<vendor>\<id>\ and checks them against the catalog hash.
    public sealed class Downloader
    {
        readonly IFileFetcher fetcher;
        readonly string baseFolder;
        // A package without any checksum is refused. Only a test or a trusted mirror setting turns this off.
        public bool RequireHash = true;

        public Downloader(IFileFetcher fetcher, string baseFolder)
        {
            if (fetcher == null) throw new ArgumentNullException("fetcher");
            this.fetcher = fetcher;
            this.baseFolder = baseFolder;
        }

        public string BaseFolder { get { return baseFolder; } }

        public static string SafeName(string s, string fallback)
        {
            string n = s ?? "";
            StringBuilder sb = new StringBuilder();
            foreach (char c in n)
            {
                if (char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.') sb.Append(c);
                else sb.Append('_');
            }
            string r = sb.ToString().Trim('.', ' ');
            if (r.Length == 0 || r == "." || r == "..") return fallback;
            return r.Length > 80 ? r.Substring(0, 80) : r;
        }

        public string DirFor(CatalogUpdate u)
        {
            return WinPath.Combine(WinPath.Combine(baseFolder, Vendors.Name(u.Vendor)), SafeName(u.Id, "update"));
        }

        // The file name of the main installer: the catalog's name, else the end of the address.
        public static string FileNameFor(string fileName, string url)
        {
            string n = fileName;
            if (string.IsNullOrEmpty(n))
            {
                Uri u = CatalogSourceRules.ParseHttps(url);
                if (u != null) n = Uri.UnescapeDataString(u.AbsolutePath);
            }
            n = n ?? "";
            int cut = Math.Max(n.LastIndexOf('\\'), n.LastIndexOf('/'));
            if (cut >= 0) n = n.Substring(cut + 1);
            return SafeName(n, "package.bin");
        }

        public DownloadResult Download(CatalogUpdate u, Action<DownloadProgress> progress, CancellationToken cancel)
        {
            if (u == null) throw new ArgumentNullException("u");
            if (string.IsNullOrEmpty(u.DownloadUrl)) throw new InvalidOperationException("The catalog gives no download address for this update.");
            string dir = DirFor(u);
            Directory.CreateDirectory(dir);
            DownloadResult r = new DownloadResult();
            r.Dir = dir;
            List<PackageFile> all = new List<PackageFile>();
            PackageFile main = new PackageFile();
            main.Url = u.DownloadUrl;
            main.FileName = FileNameFor(u.FileName, u.DownloadUrl);
            main.Size = u.Size;
            main.Sha256 = u.Sha256;
            main.Md5 = u.Md5;
            all.Add(main);
            foreach (PackageFile f in u.Files)
                if (f != null && !string.IsNullOrEmpty(f.Url)) all.Add(f);
            bool allReused = true;
            for (int i = 0; i < all.Count; i++)
            {
                cancel.ThrowIfCancellationRequested();
                PackageFile f = all[i];
                string name = FileNameFor(f.FileName, f.Url);
                string dest = WinPath.Combine(dir, name);
                bool needHash = i == 0 || !f.External;
                bool reused = One(f, dest, needHash, i + 1, all.Count, progress, cancel);
                if (!reused) allReused = false;
                r.Files.Add(dest);
                if (i == 0) r.MainFile = dest;
            }
            r.Reused = allReused;
            return r;
        }

        bool One(PackageFile f, string dest, bool needHash, int index, int count, Action<DownloadProgress> progress, CancellationToken cancel)
        {
            bool hasHash = !string.IsNullOrEmpty(f.Sha256) || !string.IsNullOrEmpty(f.Md5);
            if (!hasHash && needHash && RequireHash)
                throw new InvalidOperationException("The catalog gives no checksum for " + WinPath.GetFileName(dest) + ", so it will not be run.");
            if (File.Exists(dest) && hasHash && Matches(dest, f.Sha256, f.Md5, cancel)) return true;
            if (File.Exists(dest)) { try { File.Delete(dest); } catch (Exception) { } }
            string part = dest + ".part";
            try
            {
                long max = f.Size > 0 ? f.Size + 1024 * 1024 : 4L * 1024 * 1024 * 1024;
                DownloadProgress p = new DownloadProgress();
                p.FileName = WinPath.GetFileName(dest); p.Index = index; p.Count = count; p.Total = f.Size;
                Action<long, long> report = delegate (long done, long total)
                {
                    if (progress == null) return;
                    p.Done = done;
                    if (total > 0) p.Total = total;
                    progress(p);
                };
                fetcher.Fetch(f.Url, part, max, report, cancel);
                if (hasHash) Verify(part, f.Sha256, f.Md5, cancel);
                if (File.Exists(dest)) File.Delete(dest);
                File.Move(part, dest);
                return false;
            }
            catch (Exception)
            {
                try { if (File.Exists(part)) File.Delete(part); } catch (Exception) { }
                throw;
            }
        }

        // Hashes the file again right before it runs. Throws HashMismatchException (and deletes the file) on a difference.
        public void VerifyAgain(string file, CatalogUpdate u)
        {
            if (!File.Exists(file)) throw new FileNotFoundException("The downloaded file is missing.", file);
            if (string.IsNullOrEmpty(u.Sha256) && string.IsNullOrEmpty(u.Md5))
            {
                if (RequireHash) throw new InvalidOperationException("The catalog gives no checksum for " + WinPath.GetFileName(file) + ", so it will not be run.");
                return;
            }
            Verify(file, u.Sha256, u.Md5, CancellationToken.None);
        }

        // Opens the file so that nobody can change, rename or delete it while it is open, then checks it through that handle.
        // The caller keeps the stream open until the installer has ended. Throws HashMismatchException (and deletes the file).
        public FileStream OpenVerified(string file, CatalogUpdate u)
        {
            if (!File.Exists(file)) throw new FileNotFoundException("The downloaded file is missing.", file);
            FileStream s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            try
            {
                string alg, expected;
                if (!string.IsNullOrEmpty(u.Sha256)) { alg = "SHA-256"; expected = Clean(u.Sha256); }
                else if (!string.IsNullOrEmpty(u.Md5)) { alg = "MD5"; expected = Clean(u.Md5); }
                else
                {
                    if (RequireHash) throw new InvalidOperationException("The catalog gives no checksum for " + WinPath.GetFileName(file) + ", so it will not be run.");
                    return s;
                }
                string actual = Hash(s, alg == "MD5", CancellationToken.None);
                if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
                {
                    s.Dispose();
                    try { File.Delete(file); } catch (Exception) { }
                    throw new HashMismatchException(file, alg, expected, actual);
                }
                return s;
            }
            catch (Exception)
            {
                s.Dispose();
                throw;
            }
        }

        public static bool Matches(string file, string sha256, string md5, CancellationToken cancel)
        {
            try { Verify(file, sha256, md5, cancel, false); return true; }
            catch (HashMismatchException) { return false; }
            catch (IOException) { return false; }
        }

        public static void Verify(string file, string sha256, string md5, CancellationToken cancel)
        {
            Verify(file, sha256, md5, cancel, true);
        }

        // SHA-256 when the catalog gives one, else MD5. A mismatch deletes the file (when deleteOnMismatch) and throws.
        static void Verify(string file, string sha256, string md5, CancellationToken cancel, bool deleteOnMismatch)
        {
            string alg, expected;
            if (!string.IsNullOrEmpty(sha256)) { alg = "SHA-256"; expected = Clean(sha256); }
            else if (!string.IsNullOrEmpty(md5)) { alg = "MD5"; expected = Clean(md5); }
            else throw new InvalidOperationException("No checksum to verify against.");
            string actual = Hash(file, alg == "MD5", cancel);
            if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
            {
                if (deleteOnMismatch) { try { File.Delete(file); } catch (Exception) { } }
                throw new HashMismatchException(file, alg, expected, actual);
            }
        }

        static string Clean(string h)
        {
            return (h ?? "").Replace(" ", "").Replace("-", "").Replace(":", "").Trim().ToUpperInvariant();
        }

        public static string Hash(string file, bool md5, CancellationToken cancel)
        {
            using (FileStream s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                return Hash(s, md5, cancel);
        }

        static string Hash(Stream s, bool md5, CancellationToken cancel)
        {
            using (HashAlgorithm h = md5 ? (HashAlgorithm)MD5.Create() : SHA256.Create())
            {
                byte[] buf = new byte[1024 * 1024];
                int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    h.TransformBlock(buf, 0, n, null, 0);
                }
                h.TransformFinalBlock(new byte[0], 0, 0);
                StringBuilder sb = new StringBuilder();
                foreach (byte b in h.Hash) sb.Append(b.ToString("X2"));
                return sb.ToString();
            }
        }
    }
}
