namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    public static class CentralSettingsClientTests
    {
        const string Url = "https://feeds.contoso.example/pv-config/PatchVice-settings.json?sv=2021&sig=TOPSECRET";

        sealed class FakeHttp : IFileFetcher
        {
            public string Text;
            public Exception Fail;
            public int Calls;
            public long LastMax;
            public void Fetch(string url, string destFile, long maxBytes, Action<long, long> progress, CancellationToken cancel)
            {
                Calls++; LastMax = maxBytes;
                if (Fail != null) throw Fail;
                System.IO.File.WriteAllBytes(destFile, new UTF8Encoding(false).GetBytes(Text));
            }
        }

        sealed class Rig : IDisposable
        {
            public string Dir = Path.Combine(Path.GetTempPath(), "pv-central-" + Guid.NewGuid().ToString("N"));
            public DateTime Now = new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
            public FakeHttp Http = new FakeHttp();
            public List<string> Logs = new List<string>();
            public List<string> Protected = new List<string>();
            public bool Trust = true;
            public string Cache { get { return Path.Combine(Dir, "Smart", CentralSettingsClient.CacheName); } }
            public CentralSettingsClient Client()
            {
                CentralSettingsClient c = new CentralSettingsClient(Cache, delegate { return Now; }, delegate (string u) { return Http; }, delegate (string t) { Logs.Add(t); });
                c.DeviceName = delegate { return "PC-0123"; };
                c.Protect = delegate (string f) { Protected.Add(f); };
                c.Trusted = delegate { return Trust; };
                return c;
            }
            public Rig() { Http.Text = CentralSettingsTests.File("\"Ring\":\"Early\"", "\"Office\":{}", "\"PC-0123\":\"Office\",\"PC-0456\":\"Office\""); }
            public void Dispose() { try { Directory.Delete(Dir, true); } catch (Exception) { } }
        }

        public static void TestNoFeedNoWork()
        {
            using (Rig r = new Rig())
            {
                T.Equal("none", r.Client().Read(null, 30).Source, "central client: no policy");
                T.Equal(0, r.Http.Calls, "central client: nothing asked");
                T.Check(!System.IO.File.Exists(r.Cache), "central client: no copy");
            }
        }

        public static void TestReadCachesWithoutSecretsOrOtherPcs()
        {
            using (Rig r = new Rig())
            {
                CentralSettingsResult x = r.Client().Read(Url, 30);
                T.Equal("fresh", x.Source, "central client: read now");
                T.Equal((long)CentralSettings.MaxBytes, r.Http.LastMax, "central client: size cap");
                T.Equal("feeds.contoso.example/pv-config/PatchVice-settings.json", x.FeedName, "central client: name without query");
                string copy = System.IO.File.ReadAllText(r.Cache);
                T.Check(!copy.Contains("TOPSECRET") && !copy.Contains("feeds.contoso"), "central client: no address in the copy");
                T.Check(copy.Contains("PC-0123") && !copy.Contains("PC-0456"), "central client: only this PC in the copy");
                T.Equal(0, r.Protected.Count, "central client: the first copy is not opened to users");
                T.Check(!System.IO.File.Exists(Path.Combine(r.Dir, "Smart", "settings.download.tmp")), "central client: download removed");

                int calls = r.Http.Calls;
                CentralSettingsResult y = r.Client().Cached(Url, 30);
                T.Equal(calls, r.Http.Calls, "central client: Cached never asks the network");
                T.Equal("cache", y.Source, "central client: from the copy");
                T.Equal("Office", y.Settings.GroupOf("PC-0123", null), "central client: group kept");
                T.Equal("none", r.Client().Cached(Url.Replace("pv-config", "other"), 30).Source, "central client: copy of another source is not used");
                r.Trust = false;
                T.Equal("none", r.Client().Cached(Url, 30).Source, "central client: a copy of another owner is not used");
            }
        }

        public static void TestFailureUsesTheCopyUntilItIsTooOld()
        {
            using (Rig r = new Rig())
            {
                r.Client().Read(Url, 30);
                r.Http.Fail = new IOException("Not reached: " + Url);
                r.Now = r.Now.AddDays(10);
                CentralSettingsResult x = r.Client().Read(Url, 30);
                T.Check(x.Source == "cache" && x.Failed && x.Settings != null, "central client: the copy is used");
                T.Check(x.Note != null && !x.Note.Contains("TOPSECRET") && !x.Note.Contains("sig="), "central client: no secret in the note: " + x.Note);
                foreach (string l in r.Logs) T.Check(!l.Contains("TOPSECRET"), "central client: no secret in the log");
                T.Check(r.Client().Cached(Url, 30).Failed, "central client: the failure is remembered");
                T.Equal(r.Now.AddDays(-10), r.Client().Cached(Url, 30).FetchedUtc.Value, "central client: the age is of the last good read");
                r.Now = r.Now.AddDays(21);
                x = r.Client().Read(Url, 30);
                T.Check(x.Source == "none" && x.Settings == null && x.Failed, "central client: too old");
                T.Check(x.Note.Contains("only reports") && x.Missing && x.Stale != null, "central client: says that the PC only reports: " + x.Note);
                T.Check(r.Client().Cached(Url, 30).Failed, "central client: still says it failed");
            }
        }

        public static void TestBadFileAndBadAddresses()
        {
            using (Rig r = new Rig())
            {
                r.Client().Read(Url, 30);
                r.Http.Text = CentralSettingsTests.File("\"HoldFeed\":\"x\"", "", "");
                CentralSettingsResult x = r.Client().Read(Url, 30);
                T.Check(x.Source == "cache" && x.Settings.Default.Count == 1, "central client: a bad file is not used, the last good one is");
                r.Http.Text = new string(' ', CentralSettings.MaxBytes + 1);
                T.Equal("cache", r.Client().Read(Url, 30).Source, "central client: too large");
                int calls = r.Http.Calls;
                foreach (string bad in new string[] { "http://feeds.contoso.example/a.json", "https://u:p@feeds.contoso.example/a.json", "https://feeds.contoso.example:8443/a.json", "https://10.0.0.1/a.json", "a.json", "C:\\x\\run.exe" })
                {
                    CentralSettingsResult b = r.Client().Read(bad, 30);
                    T.Check(b.Settings == null && b.Failed, "central client: refused " + bad);
                    T.Check(b.FeedName.IndexOf("u:p", StringComparison.Ordinal) < 0, "central client: no user name shown");
                }
                T.Equal(calls, r.Http.Calls, "central client: nothing of those is asked");
            }
        }

        public static void TestFolderSource()
        {
            using (Rig r = new Rig())
            {
                Directory.CreateDirectory(r.Dir);
                if (!WinPath.IsPathRooted(r.Dir) || !WinPath.IsValid(r.Dir)) { T.Skip("CentralSettingsClientTests: temp folder is not a path the client takes"); return; }
                System.IO.File.WriteAllText(Path.Combine(r.Dir, CentralSettings.FileName), r.Http.Text);
                T.Equal("fresh", r.Client().Read(r.Dir, 30).Source, "central client: a folder");
            }
        }
    }
}
