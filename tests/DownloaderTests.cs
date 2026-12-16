namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    public static class DownloaderTests
    {
        public static void TestVerifyShaMd5AndMismatch()
        {
            string t = TestKit.TempDir();
            try
            {
                byte[] data = Encoding.UTF8.GetBytes("hello driver");
                string f = Path.Combine(t, "a.exe");
                File.WriteAllBytes(f, data);
                Downloader.Verify(f, TestKit.Sha256(data), null, CancellationToken.None);
                Downloader.Verify(f, TestKit.Sha256(data).ToLowerInvariant(), null, CancellationToken.None);
                Downloader.Verify(f, null, TestKit.Md5(data), CancellationToken.None);
                // SHA-256 is preferred: a wrong MD5 next to a right SHA-256 passes, a wrong SHA-256 fails whatever the MD5 says.
                Downloader.Verify(f, TestKit.Sha256(data), "00", CancellationToken.None);
                bool threw = false;
                try { Downloader.Verify(f, "AB" + TestKit.Sha256(data).Substring(2), TestKit.Md5(data), CancellationToken.None); }
                catch (HashMismatchException ex) { threw = ex.Algorithm == "SHA-256"; }
                T.Check(threw, "wrong sha256 throws");
                T.Check(!File.Exists(f), "file deleted on mismatch");
                File.WriteAllBytes(f, data);
                threw = false;
                try { Downloader.Verify(f, null, "00112233445566778899AABBCCDDEEFF", CancellationToken.None); }
                catch (HashMismatchException ex) { threw = ex.Algorithm == "MD5"; }
                T.Check(threw, "wrong md5 throws");
                File.WriteAllBytes(f, data);
                T.Equal(TestKit.Sha256(data), Downloader.Hash(f, false, CancellationToken.None), "hash helper");
            }
            finally { TestKit.Delete(t); }
        }

        public static void TestDownloadVerifyAndReuse()
        {
            string t = TestKit.TempDir();
            try
            {
                FakeFetcher fe = new FakeFetcher();
                UpdateFinding f = TestKit.Update(fe, "ABC12", UpdateKind.Driver, "payload-1");
                Downloader d = new Downloader(fe, Path.Combine(t, "dl"));
                List<int> pct = new List<int>();
                DownloadResult r = d.Download(f.Update, delegate (DownloadProgress p) { pct.Add(p.Percent); }, CancellationToken.None);
                T.Check(File.Exists(r.MainFile), "file there");
                T.Check(r.MainFile.Replace('\\', '/').Contains("/Dell/ABC12/"), "folder per vendor and id");
                T.Check(!r.Reused, "first download is new");
                T.Check(pct.Count > 0 && pct[pct.Count - 1] == 100, "progress reached 100");
                T.Equal(1, fe.Fetched.Count, "one fetch");
                DownloadResult r2 = d.Download(f.Update, null, CancellationToken.None);
                T.Check(r2.Reused && fe.Fetched.Count == 1, "matching file is reused, no new fetch");
                // A changed file on disk is fetched again.
                File.WriteAllText(r.MainFile, "tampered");
                DownloadResult r3 = d.Download(f.Update, null, CancellationToken.None);
                T.Check(!r3.Reused && fe.Fetched.Count == 2, "tampered file fetched again");
                d.VerifyAgain(r3.MainFile, f.Update);
                File.WriteAllText(r3.MainFile, "tampered again");
                bool threw = false;
                try { d.VerifyAgain(r3.MainFile, f.Update); } catch (HashMismatchException) { threw = true; }
                T.Check(threw && !File.Exists(r3.MainFile), "verify again before running catches a swap and deletes");
            }
            finally { TestKit.Delete(t); }
        }

        public static void TestDownloadMismatchAndNoHash()
        {
            string t = TestKit.TempDir();
            try
            {
                FakeFetcher fe = new FakeFetcher();
                UpdateFinding f = TestKit.Update(fe, "BAD1", UpdateKind.Driver, "payload");
                f.Update.Sha256 = "AA" + f.Update.Sha256.Substring(2);
                Downloader d = new Downloader(fe, Path.Combine(t, "dl"));
                bool threw = false;
                try { d.Download(f.Update, null, CancellationToken.None); } catch (HashMismatchException) { threw = true; }
                T.Check(threw, "mismatch throws");
                string dir = d.DirFor(f.Update);
                T.Equal(0, Directory.GetFiles(dir).Length, "nothing left (no file, no .part)");

                UpdateFinding g = TestKit.Update(fe, "NOHASH", UpdateKind.Driver, "x");
                g.Update.Sha256 = null; g.Update.Md5 = null;
                threw = false;
                try { d.Download(g.Update, null, CancellationToken.None); } catch (InvalidOperationException) { threw = true; }
                T.Check(threw && fe.Fetched.Count == 1, "no checksum: refused before any download");
                d.RequireHash = false;
                d.Download(g.Update, null, CancellationToken.None);
                T.Check(fe.Fetched.Count == 2, "allowed when the setting says so");
            }
            finally { TestKit.Delete(t); }
        }

        public static void TestExtraFilesAndNames()
        {
            string t = TestKit.TempDir();
            try
            {
                FakeFetcher fe = new FakeFetcher();
                UpdateFinding f = TestKit.Update(fe, "LEN9", UpdateKind.Software, "main");
                byte[] det = Encoding.UTF8.GetBytes("detect");
                byte[] inf = Encoding.UTF8.GetBytes("driver.inf");
                fe.Files["https://download.lenovo.com/x/detect.txt"] = det;
                fe.Files["https://download.lenovo.com/x/a.inf"] = inf;
                PackageFile ext = new PackageFile(); ext.Url = "https://download.lenovo.com/x/detect.txt"; ext.FileName = "detect.txt"; ext.External = true;
                PackageFile more = new PackageFile(); more.Url = "https://download.lenovo.com/x/a.inf"; more.FileName = "..\\..\\a.inf"; more.Sha256 = TestKit.Sha256(inf);
                f.Update.Files.Add(ext); f.Update.Files.Add(more);
                Downloader d = new Downloader(fe, Path.Combine(t, "dl"));
                DownloadResult r = d.Download(f.Update, null, CancellationToken.None);
                T.Equal(3, r.Files.Count, "three files");
                foreach (string x in r.Files) T.Check(Path.GetFullPath(x).StartsWith(Path.GetFullPath(r.Dir)), "inside the package folder: " + x);
                T.Equal("a.inf", Downloader.FileNameFor("..\\..\\a.inf", null), "path part dropped");
                T.Equal("setup.exe", Downloader.FileNameFor(null, "https://downloads.dell.com/x/setup.exe?x=1"), "name from url");
                T.Equal("update", Downloader.SafeName("..", "update"), "dots only");
                T.Equal("a_b_c", Downloader.SafeName("a b/c", "x"), "unsafe chars");
            }
            finally { TestKit.Delete(t); }
        }

        public static void TestCancelAndFailure()
        {
            string t = TestKit.TempDir();
            try
            {
                FakeFetcher fe = new FakeFetcher();
                UpdateFinding f = TestKit.Update(fe, "C1", UpdateKind.Driver, "x");
                Downloader d = new Downloader(fe, Path.Combine(t, "dl"));
                CancellationTokenSource cts = new CancellationTokenSource();
                cts.Cancel();
                bool threw = false;
                try { d.Download(f.Update, null, cts.Token); } catch (OperationCanceledException) { threw = true; }
                T.Check(threw && fe.Fetched.Count == 0, "cancelled before the fetch");
                fe.Fail = true;
                threw = false;
                try { d.Download(f.Update, null, CancellationToken.None); } catch (IOException) { threw = true; }
                T.Check(threw, "network failure goes up");
            }
            finally { TestKit.Delete(t); }
        }
    }
}
