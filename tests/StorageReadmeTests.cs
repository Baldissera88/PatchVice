namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    public static class StorageReadmeTests
    {
        sealed class Fake : IFileFetcher
        {
            public int Calls;
            public string Text = "Supported drives: Samsung PM9A1, SK hynix PC801";
            public bool Fail;
            public void Fetch(string url, string destFile, long maxBytes, Action<long, long> progress, CancellationToken cancel)
            {
                Calls++;
                if (Fail) throw new System.Net.WebException("offline");
                File.WriteAllBytes(destFile, new UTF8Encoding(false).GetBytes(Text));
            }
        }

        static string Temp()
        {
            string d = Path.Combine(Path.GetTempPath(), "pv-readme-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(d);
            return d;
        }

        public static void TestReadmeIsReadKeptAndNotAskedAgain()
        {
            StorageReadme.Reset();
            string dir = Temp();
            try
            {
                Fake f = new Fake();
                DateTime now = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
                string url = "https://download.lenovo.com/pccbbs/mobiles/n3zqs04w.txt";
                string t = StorageReadme.Read(url, f, dir, delegate { return now; });
                T.Check(t != null && t.Contains("Samsung PM9A1"), "the readme text");
                StorageReadme.Read(url, f, dir, delegate { return now.AddDays(1); });
                T.Equal(1, f.Calls, "the second time it comes from the cache folder");
                T.Check(StorageModels.Brands(t).Contains("Samsung"), "the drives in it are found");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }

        public static void TestOnlyVendorHostsAndNoFailureStorm()
        {
            StorageReadme.Reset();
            string dir = Temp();
            try
            {
                Fake f = new Fake();
                DateTime now = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
                T.Check(StorageReadme.Read("https://evil.example.com/a.txt", f, dir, delegate { return now; }) == null, "another host is refused");
                T.Check(StorageReadme.Read("http://download.lenovo.com/a.txt", f, dir, delegate { return now; }) == null, "http is refused");
                T.Equal(0, f.Calls, "nothing was asked");
                f.Fail = true;
                T.Check(StorageReadme.Read("https://download.lenovo.com/a.txt", f, dir, delegate { return now; }) == null, "offline: null");
                T.Check(StorageReadme.Read("https://download.lenovo.com/b.txt", f, dir, delegate { return now.AddMinutes(1); }) == null, "the next one is not tried");
                T.Equal(1, f.Calls, "one failure stops the others for a while");
                f.Fail = false;
                T.Check(StorageReadme.Read("https://download.lenovo.com/b.txt", f, dir, delegate { return now.AddMinutes(11); }) != null, "later it is tried again");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }

        public static void TestBinaryIsNotTakenAsText()
        {
            StorageReadme.Reset();
            string dir = Temp();
            try
            {
                Fake f = new Fake();
                f.Text = "abc\0\0\0def";
                DateTime now = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
                T.Check(StorageReadme.Read("https://download.lenovo.com/c.txt", f, dir, delegate { return now; }) == null, "a file with zero bytes is not text");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }
    }
}
