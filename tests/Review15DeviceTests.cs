namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Text;
    using System.Threading;

    // 1.5 review: one test for every fix of the review of the device side. Each fails without its fix.
    public static class Review15DeviceTests
    {
        const string Gen = "\"schema\":1,\"generated\":\"2026-12-23T09:30:00Z\"";
        static readonly DateTime Noon = new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);

        static string Approvals(string entries) { return "{" + Gen + ",\"approved\":[" + entries + "]}"; }
        static string Holds(string key) { return "{" + Gen + ",\"holds\":[{\"key\":\"" + key + "\",\"reason\":\"failed on 3 of 12 Pilot PCs\"}]}"; }

        sealed class Fetch : IFileFetcher
        {
            public string Text;
            public Exception Fail;
            public int Calls;
            public void Fetch_(string dest) { File.WriteAllBytes(dest, new UTF8Encoding(false).GetBytes(Text)); }
            void IFileFetcher.Fetch(string url, string destFile, long maxBytes, Action<long, long> progress, CancellationToken cancel)
            {
                Calls++;
                if (Fail != null) throw Fail;
                Fetch_(destFile);
            }
        }

        sealed class Folder : IDisposable
        {
            public string Dir = Path.Combine(Path.GetTempPath(), "pv-review-" + Guid.NewGuid().ToString("N"));
            public Folder() { Directory.CreateDirectory(Dir); }
            public string At(string name) { return Path.Combine(Dir, name); }
            public void Dispose() { try { Directory.Delete(Dir, true); } catch (Exception) { } }
        }

        static void WithSmartPolicy(Dictionary<string, object> v, Action body)
        {
            Func<string, object> saved = Policy.SmartSource;
            try
            {
                Policy.SmartSource = delegate (string n) { object o; return v.TryGetValue(n, out o) ? o : null; };
                body();
            }
            finally { Policy.SmartSource = saved; }
        }

        // ---------- 1: RequireApproval never fails open on a wrong value ----------

        public static void TestRequireApprovalValues()
        {
            Dictionary<string, object> v = new Dictionary<string, object>();
            WithSmartPolicy(v, delegate
            {
                T.Check(!Policy.RequireApproval && Policy.RequireApprovalNote == null, "review 1: not set is off, nothing to say");
                foreach (object clean in new object[] { 1, "1", 1L, (uint)1, " 1 " })
                {
                    v["RequireApproval"] = clean;
                    T.Check(Policy.RequireApproval && Policy.RequireApprovalNote == null, "review 1: a clean 1 is on: " + clean);
                }
                foreach (object clean in new object[] { 0, "0", 0L })
                {
                    v["RequireApproval"] = clean;
                    T.Check(!Policy.RequireApproval && Policy.RequireApprovalNote == null, "review 1: a clean 0 is off: " + clean);
                }
                foreach (object odd in new object[] { 2, -1, "true", "yes", "on", "enabled", "", "01", new byte[] { 1 }, new string[] { "1" } })
                {
                    v["RequireApproval"] = odd;
                    T.Check(Policy.RequireApproval, "review 1: a value that is not a plain no keeps approve first on: " + odd);
                    T.Check(Policy.RequireApprovalNote != null && Policy.RequireApprovalNote.Contains("read as 1"), "review 1: and the log says so: " + odd);
                }
                foreach (string no in new string[] { "false", "No", "OFF" })
                {
                    v["RequireApproval"] = no;
                    T.Check(!Policy.RequireApproval && Policy.RequireApprovalNote != null && Policy.RequireApprovalNote.Contains("read as 0"), "review 1: a worded no is off, and said: " + no);
                }
                v["SettingsFeedMaxAgeDays"] = 0;
                T.Equal(1, Policy.SettingsFeedMaxAgeDays, "review 1: settings copy age 0 is 1");
                v["SettingsFeedMaxAgeDays"] = 9999;
                T.Equal(365, Policy.SettingsFeedMaxAgeDays, "review 1: settings copy age above the range is 365");
                v["SettingsFeedMaxAgeDays"] = "x";
                T.Equal(30, Policy.SettingsFeedMaxAgeDays, "review 1: no number is the default");
                v["ApprovalFeedMaxAgeDays"] = -5;
                T.Equal(1, Policy.ApprovalFeedMaxAgeDays, "review 1: approval copy age below the range is 1");
            });
        }

        // ---------- 2: the agent itself applies approve first ----------

        sealed class Store : ISmartStore
        {
            public SmartStatus Status;
            public SmartState Load() { return new SmartState(); }
            public void Save(SmartState s) { }
            public SmartStatus LoadStatus() { return null; }
            public void SaveStatus(SmartStatus s) { Status = s; }
            public TonightRequest LoadTonight() { return null; }
            public void SaveTonight(TonightRequest t) { }
        }

        sealed class Signals : ISmartSignalsSource
        {
            public SmartSignals Read() { SmartSignals g = new SmartSignals(); g.OnAc = true; g.HasBattery = false; return g; }
            public List<UserChoice> Choices { get { return new List<UserChoice>(); } }
        }

        sealed class Devices : ISmartDevices { public List<ProblemDevice> ReadProblems() { return new List<ProblemDevice>(); } }

        sealed class Sys : ISmartSystem
        {
            public DateTime Now { get { return new DateTime(2026, 12, 16, 17, 30, 0); } }
            public string StartRestart(int seconds, string comment) { return null; }
            public void ClearRebootMarker() { }
            public void AddHistory(string title, string message) { }
            public string CancelRestart() { return null; }
            public string ScheduleTonight(DateTime at) { return null; }
            public void RemoveTonight() { }
        }

        sealed class Reg : ISmartRegistry { public void Write(Dictionary<string, object> v) { } }
        sealed class Lock : ISmartLock { public bool TryEnter() { return true; } public void Release() { } }

        sealed class Installer : IInstallRunner
        {
            public List<string> Ids = new List<string>();
            public List<InstallOutcome> Run(List<UpdateFinding> items, InstallOptions o, Action<InstallProgress> progress, CancellationToken cancel)
            {
                List<InstallOutcome> l = new List<InstallOutcome>();
                foreach (UpdateFinding f in items)
                {
                    Ids.Add(f.Update.Id);
                    InstallOutcome oc = new InstallOutcome();
                    oc.Finding = f; oc.Result = InstallResult.Success; oc.Message = "ok";
                    l.Add(oc);
                }
                return l;
            }
        }

        // The real planner, two driver updates that are ready to install, a Broad PC.
        static SmartAgentDeps Agent(SmartSettings s, Installer installer, List<string> log)
        {
            SmartAgentDeps d = new SmartAgentDeps();
            d.Settings = delegate { return s; };
            d.Store = new Store();
            d.Planner = new SmartPlannerAdapter();
            d.Health = new SmartHealthAdapter();
            d.Signals = new Signals();
            d.Devices = new Devices();
            d.System = new Sys();
            d.Registry = new Reg();
            d.Lock = new Lock();
            d.Installer = installer;
            d.Options = delegate { return new InstallOptions(); };
            d.Log = log.Add;
            d.Scan = delegate
            {
                ScanResult r = new ScanResult();
                r.Device = new DeviceInfo { ComputerName = "PC-0123", Model = "Latitude 7440", Vendor = Vendor.Dell };
                r.Findings.Add(SmartTestKit.Drv("aaa", new DateTime(2026, 10, 1)));
                r.Findings.Add(SmartTestKit.Drv("bbb", new DateTime(2026, 10, 1)));
                return r;
            };
            return d;
        }

        static SmartSettings BroadOn()
        {
            SmartSettings s = SmartTestKit.S(Ring.Broad);
            s.Mode = SmartMode.On;
            return s;
        }

        static ApprovalFeedResult Approved(string key)
        {
            ApprovalFeedResult r = new ApprovalFeedResult();
            r.Source = "fresh";
            ApprovalEntry e = new ApprovalEntry();
            e.Key = key;
            r.Approved.Add(e);
            return r;
        }

        public static void TestAgentAppliesApproveFirst()
        {
            Dictionary<string, object> v = new Dictionary<string, object>();
            WithSmartPolicy(v, delegate
            {
                List<string> log = new List<string>();
                Installer i = new Installer();
                SmartAgent.RunCycle(Agent(BroadOn(), i, log));
                T.Equal("aaa,bbb", string.Join(",", i.Ids.ToArray()), "review 2: without approve first both updates install (the rig installs)");

                v["RequireApproval"] = 1;
                i = new Installer();
                SmartAgentDeps d = Agent(BroadOn(), i, log);
                d.ApprovalFeed = null;
                SmartAgent.RunCycle(d);
                T.Equal(0, i.Ids.Count, "review 2: approval required and no list: the agent installs nothing");
                T.Equal(2, ApprovalMerge.CountWaiting(((Store)d.Store).Status.Items), "review 2: both wait for approval in the status");

                i = new Installer();
                d = Agent(BroadOn(), i, log);
                d.ApprovalFeed = delegate { return Approved("dell:aaa"); };
                SmartAgent.RunCycle(d);
                T.Equal("aaa", string.Join(",", i.Ids.ToArray()), "review 2: only the approved update is given to the installer");

                i = new Installer();
                d = Agent(BroadOn(), i, log);
                d.ApprovalFeed = delegate { throw new IOException("boom"); };
                SmartAgent.RunCycle(d);
                T.Equal(0, i.Ids.Count, "review 2: a list reader that throws installs nothing");

                v["RequireApproval"] = "yes";
                log.Clear();
                i = new Installer();
                d = Agent(BroadOn(), i, log);
                SmartAgent.RunCycle(d);
                T.Equal(0, i.Ids.Count, "review 1: a wrong value still gates in the agent");
                T.Equal(1, log.FindAll(delegate (string l) { return l.Contains("RequireApproval is not 0 or 1"); }).Count, "review 1: one log line about the value");
            });
        }

        // ---------- 3 and 4: holds add up, and without the file and a copy the PC only reports ----------

        static void WithReader(Dictionary<string, string> local, CentralSettingsResult central, Action body)
        {
            Func<string, object> s0 = Policy.SmartSource, g0 = Policy.Source;
            Func<string, string> lg = SmartSettingsReader.LocalGet;
            Action<string, string> ls = SmartSettingsReader.LocalSet;
            Func<CentralSettingsResult> cs = SmartSettingsReader.CentralSource;
            Func<string> dn = SmartSettingsReader.DeviceName;
            try
            {
                Policy.SmartSource = delegate { return null; };
                Policy.Source = delegate { return null; };
                SmartSettingsReader.LocalGet = delegate (string n) { string x; return local.TryGetValue(n, out x) ? x : null; };
                SmartSettingsReader.LocalSet = delegate (string n, string x) { if (x == null) local.Remove(n); else local[n] = x; };
                SmartSettingsReader.CentralSource = delegate { return central; };
                SmartSettingsReader.DeviceName = delegate { return "PC-0123"; };
                body();
            }
            finally
            {
                Policy.SmartSource = s0; Policy.Source = g0; SmartSettingsReader.LocalGet = lg; SmartSettingsReader.LocalSet = ls;
                SmartSettingsReader.CentralSource = cs; SmartSettingsReader.DeviceName = dn;
            }
        }

        static CentralSettings File_(string def, string groups, string devices)
        {
            string e;
            CentralSettings c = CentralSettings.Parse("{" + Gen + ",\"default\":{" + def + "},\"groups\":{" + groups + "},\"devices\":{" + devices + "}}", out e);
            T.Check(c != null, "review: the test file parses: " + e);
            return c;
        }

        static string Sorted(List<string> l)
        {
            List<string> c = new List<string>(l);
            c.Sort(StringComparer.Ordinal);
            return string.Join(",", c.ToArray());
        }

        public static void TestHoldsAddUp()
        {
            Dictionary<string, string> local = new Dictionary<string, string>();
            local["SmartHold"] = "lenovo:localheld";
            local["SmartMode"] = "On";
            CentralSettingsResult feed = new CentralSettingsResult();
            feed.Source = "fresh";
            feed.FetchedUtc = Noon;
            feed.Settings = File_("\"Holds\":[\"dell:fleetwide\"]", "\"Office\":{\"Holds\":[]},\"Lab\":{\"Holds\":[\"hp:lab\",\"DELL:FLEETWIDE\"]}", "\"PC-0123\":\"Office\"");
            T.Equal("dell:fleetwide", string.Join(",", (string[])feed.Settings.For("Office")["Holds"]), "review 3: an empty group list does not take the default hold away");
            T.Equal("dell:fleetwide,hp:lab", string.Join(",", (string[])feed.Settings.For("Lab")["Holds"]), "review 3: default and group holds add up, each once");
            WithReader(local, feed, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Equal("dell:fleetwide,lenovo:localheld", Sorted(s.Holds), "review 3: local, default and group holds are all in force");
                s.Holds.Add("hp:new");
                SmartSettingsReader.Write(s);
                T.Equal("lenovo:localheld\nhp:new", local["SmartHold"], "review 3: saving keeps the local holds and never copies a central one");
            });
            // The other names still replace: the group value wins over the default, the central value over the local one.
            feed.Settings = File_("\"RestartDeadlineHours\":48", "\"Office\":{\"RestartDeadlineHours\":24}", "\"PC-0123\":\"Office\"");
            local["SmartRestartDeadlineHours"] = "100";
            WithReader(local, feed, delegate { T.Equal(24, SmartSettingsReader.Read().RestartDeadlineHours, "review 3: every other name replaces as before"); });
        }

        public static void TestNoFileAndNoCopyMeansReportOnly()
        {
            foreach (string localMode in new string[] { "On", "Off" })
            {
                Dictionary<string, string> local = new Dictionary<string, string>();
                local["SmartMode"] = localMode;
                local["SmartEnabled"] = localMode == "On" ? "1" : "0";
                local["SmartHold"] = "lenovo:localheld";
                local["SmartRing"] = "Pilot";
                CentralSettingsResult missing = new CentralSettingsResult();
                missing.Missing = true;
                missing.Failed = true;
                missing.FeedName = "feeds.contoso.example/PatchVice-settings.json";
                missing.Stale = File_("\"Holds\":[\"dell:oldhold\"],\"SmartMode\":\"On\",\"AllowBios\":true", "", "");
                WithReader(local, missing, delegate
                {
                    SmartSettings s = SmartSettingsReader.Read();
                    T.Check(s.Enabled && s.Mode == SmartMode.ReportOnly, "review 4: no file and no copy young enough: report only, not the local " + localMode);
                    T.Equal("dell:oldhold,lenovo:localheld", Sorted(s.Holds), "review 4: the holds of the old copy and the local ones stay");
                    SmartSettingsOrigin o = SmartSettingsOrigin.Of(s);
                    T.Equal(SmartSettingsOrigin.ReportOnlyText, o.ReportOnlyBecause, "review 4: the reason in one sentence");
                    string line = o.FeedLine(new DateTime(2026, 12, 23, 13, 0, 0));
                    T.Check(line != null && line.Contains("too old") && line.Contains("only reports") && line.Contains("nothing is installed and nothing restarts"), "review 4: the page says why: " + line);
                    SmartSettingsReader.Write(s);
                    T.Equal(localMode, local["SmartMode"], "review 4: the local mode is not overwritten while the PC waits");

                    List<string> log = new List<string>();
                    Installer i = new Installer();
                    s.WaitDays[UpdateKind.Driver] = 0;
                    SmartAgentDeps d = Agent(s, i, log);
                    SmartAgent.RunCycle(d);
                    T.Equal(0, i.Ids.Count, "review 4: nothing is installed");
                    SmartStatus st = ((Store)d.Store).Status;
                    T.Check(st.Mode == SmartMode.ReportOnly && st.Summary.StartsWith(SmartSettingsOrigin.ReportOnlyText, StringComparison.Ordinal), "review 4: the status says why: " + st.Summary);
                });
                // A PC that has never read the feed is the same case.
                CentralSettingsResult never = new CentralSettingsResult();
                never.Missing = true;
                never.FeedName = "feeds.contoso.example/PatchVice-settings.json";
                WithReader(local, never, delegate
                {
                    SmartSettings s = SmartSettingsReader.Read();
                    T.Equal(SmartMode.ReportOnly, s.Mode, "review 4: never read: report only");
                    T.Check(SmartSettingsOrigin.Of(s).FeedLine(DateTime.Now).Contains("have not been read yet, so this PC only reports"), "review 4: never read: the page says so");
                });
            }
            // A copy that can be used is used as before, and says nothing about report only.
            CentralSettingsResult good = new CentralSettingsResult();
            good.Source = "cache"; good.FetchedUtc = Noon; good.Settings = File_("\"SmartMode\":\"On\"", "", "");
            WithReader(new Dictionary<string, string>(), good, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Check(s.Mode == SmartMode.On && SmartSettingsOrigin.Of(s).ReportOnlyBecause == null, "review 4: a good copy is not report only");
            });
        }

        sealed class CentralRig : IDisposable
        {
            public Folder F = new Folder();
            public DateTime Now = Noon;
            public Fetch Http = new Fetch();
            public List<string> Logs = new List<string>(), Opened = new List<string>();
            public bool Trust = true, View;
            public string Cache { get { return F.At(CentralSettingsClient.CacheName); } }
            public string ViewFile { get { return F.At(CentralSettingsClient.ViewName); } }
            public CentralSettingsClient Client()
            {
                CentralSettingsClient c = new CentralSettingsClient(Cache, delegate { return Now; }, delegate (string u) { return Http; }, Logs.Add);
                c.DeviceName = delegate { return "PC-0123"; };
                c.Protect = Opened.Add;
                c.Trusted = delegate { return Trust; };
                c.ViewPath = ViewFile;
                c.ReadView = View;
                return c;
            }
            public CentralRig() { Http.Text = "{" + Gen + ",\"default\":{\"Ring\":\"Early\",\"Holds\":[\"dell:central\"]}}"; }
            public void Dispose() { F.Dispose(); }
        }

        const string SettingsUrl = "https://feeds.contoso.example/pv-config/PatchVice-settings.json";

        public static void TestCentralCopyRules()
        {
            using (CentralRig r = new CentralRig())
            {
                T.Check(r.Client().Cached(SettingsUrl + "?sig=ONE", 30).Missing, "review 4: a feed that was never read is missing");
                T.Check(!r.Client().Cached(null, 30).Missing, "review 4: no feed set is not missing");
                T.Equal("fresh", r.Client().Read(SettingsUrl + "?sv=1&sig=ONE", 30).Source, "review 4: read");
                r.Http.Fail = new IOException("down");
                // A new SAS for the same file keeps the copy.
                CentralSettingsResult x = r.Client().Read(SettingsUrl + "?sv=2&sig=TWO#frag", 30);
                T.Check(x.Source == "cache" && !x.Missing, "review 4: the copy is kept under a new query");
                // A failed read of another address never overwrites the good copy.
                string before = File.ReadAllText(r.Cache);
                x = r.Client().Read("https://feeds.contoso.example/other/PatchVice-settings.json?sig=ONE", 30);
                T.Check(x.Source == "none" && x.Missing, "review 4: another address has no copy");
                T.Equal(before, File.ReadAllText(r.Cache), "review 4: a failed read of another address leaves the copy as it is");
                T.Equal("cache", r.Client().Read(SettingsUrl + "?sig=ONE", 30).Source, "review 4: so the first address still has its copy");
                // Too old: not used, but its holds are still there, and the file is not emptied.
                r.Now = r.Now.AddDays(45);
                x = r.Client().Read(SettingsUrl + "?sig=ONE", 30);
                T.Check(x.Settings == null && x.Missing && x.Stale != null && x.Note.Contains("only reports"), "review 4: a copy that is too old is not used: " + x.Note);
                T.Equal("dell:central", string.Join(",", (string[])x.Stale.For(null)["Holds"]), "review 4: the holds of the old copy are kept");
                x = r.Client().Cached(SettingsUrl, 30);
                T.Check(x.Stale != null && x.Failed, "review 4: the old copy is still on the PC after the failed read");
                T.Check(r.Client().Cached(SettingsUrl, 60).Settings != null, "review 4: a longer age policy uses it again");
            }
        }

        public static void TestTwoCopiesOfTheCentralSettings()
        {
            using (CentralRig r = new CentralRig())
            {
                r.Client().Read(SettingsUrl, 30);
                T.Check(File.Exists(r.Cache) && File.Exists(r.ViewFile), "review 6: two copies are written");
                T.Equal(r.ViewFile, string.Join(",", r.Opened.ToArray()), "review 6: only the second copy is opened to users");
                // The agent and the service (administrator rights) never read the copy users can read.
                File.WriteAllText(r.ViewFile, "{ broken");
                T.Equal("cache", r.Client().Cached(SettingsUrl, 30).Source, "review 6: a broken second copy does not matter to SYSTEM");
                File.Delete(r.ViewFile);
                T.Equal("cache", r.Client().Cached(SettingsUrl, 30).Source, "review 6: nor a missing one");
                // The page and the tray (no administrator rights) read only the second copy.
                r.View = true;
                T.Check(r.Client().Cached(SettingsUrl, 30).Missing, "review 6: a user process does not read the first copy");
                r.View = false;
                r.Client().Read(SettingsUrl, 30);
                r.View = true;
                CentralSettingsResult x = r.Client().Cached(SettingsUrl, 30);
                T.Check(x.Source == "cache" && x.Settings != null, "review 6: a user process reads the second copy");
                r.Trust = false;
                T.Check(r.Client().Cached(SettingsUrl, 30).Settings == null, "review 6: a second copy of another owner is not used");
            }
        }

        public static void TestQuickReadOfTheCopy()
        {
            using (CentralRig r = new CentralRig())
            {
                r.Client().Read(SettingsUrl, 30);
                int n = CentralSettingsClient.CopyReads;
                CentralSettingsResult a = r.Client().CachedQuick(SettingsUrl, 30);
                CentralSettingsResult b = r.Client().CachedQuick(SettingsUrl, 30);
                r.Client().CachedQuick(SettingsUrl, 30);
                T.Check(a.Settings != null && ReferenceEquals(a, b), "review 15: the same answer");
                T.Equal(n + 1, CentralSettingsClient.CopyReads, "review 15: three asks, one read of the file");
                r.Now = r.Now.AddSeconds(61);
                r.Client().CachedQuick(SettingsUrl, 30);
                T.Equal(n + 2, CentralSettingsClient.CopyReads, "review 15: read again after a minute");
                r.Http.Text = "{" + Gen + ",\"default\":{\"Ring\":\"Pilot\",\"RestartDeadlineHours\":24}}";
                r.Client().Read(SettingsUrl, 30);
                n = CentralSettingsClient.CopyReads;
                CentralSettingsResult c = r.Client().CachedQuick(SettingsUrl, 30);
                T.Check(CentralSettingsClient.CopyReads == n + 1 && (string)c.Settings.Default["Ring"] == "Pilot", "review 15: a changed file is read at once");
            }
        }

        public static void TestApprovalAndHoldCopies()
        {
            using (Folder f = new Folder())
            {
                // The approval copy: keyed without the query, and not read when its owner is not trusted.
                Fetch http = new Fetch();
                http.Text = Approvals("{\"key\":\"dell:abc\"}");
                bool trust = true;
                DateTime now = Noon;
                Func<ApprovalFeedClient> approvals = delegate
                {
                    ApprovalFeedClient c = new ApprovalFeedClient(f.At("approvals.cache.json"), delegate { return now; }, delegate (string u) { return http; }, null);
                    c.Trusted = delegate { return trust; };
                    return c;
                };
                const string url = "https://feeds.contoso.example/pv-control/PatchVice-approvals.json";
                approvals().Read(url + "?sig=ONE", 14);
                http.Fail = new IOException("down");
                T.Equal("cache", approvals().Read(url + "?sig=TWO", 14).Source, "review 4: the approval copy is kept under a new query");
                T.Equal("none", approvals().Read(url.Replace("pv-control", "x") + "?sig=ONE", 14).Source, "review 4: not for another file");
                trust = false;
                ApprovalFeedResult a = approvals().Read(url + "?sig=ONE", 14);
                T.Check(a.Source == "none" && a.Approved.Count == 0, "review 7: an approval copy of another owner approves nothing");
                trust = true;
                now = now.AddDays(15);
                T.Equal("none", approvals().Read(url, 14).Source, "review 4: approvals still run out with the age of the copy");

                // The hold copy: the same, and its holds never run out.
                Fetch hh = new Fetch();
                hh.Text = Holds("dell:abc");
                now = Noon;
                Func<HoldFeedClient> holds = delegate
                {
                    HoldFeedClient c = new HoldFeedClient(f.At("holdfeed.json"), delegate { return now; }, delegate (string u) { return hh; }, null);
                    c.Trusted = delegate { return trust; };
                    return c;
                };
                const string hurl = "https://feeds.contoso.example/pv-control/PatchVice-holds.json";
                holds().Read(hurl + "?sig=ONE", 14);
                hh.Fail = new IOException("down");
                now = now.AddDays(400);
                HoldFeedResult h = holds().Read(hurl + "?sig=TWO", 14);
                T.Check(h.Source == "cache" && h.Holds.Count == 1, "review 4: the holds of the copy stay after 400 days and a new query");
                trust = false;
                T.Equal(0, holds().Read(hurl, 14).Holds.Count, "review 7: a hold copy of another owner is not read");
                trust = true;
                // 16: no feed any more, no copy any more.
                T.Check(File.Exists(f.At("holdfeed.json")), "review 16: the copy is there");
                holds().Read(null, 14);
                T.Check(!File.Exists(f.At("holdfeed.json")), "review 16: without a HoldFeed the copy is removed");
            }
        }

        // ---------- 5 and 17: the report ----------

        public static void TestReportKeepsThePcName()
        {
            DeviceInfo d = new DeviceInfo();
            d.ComputerName = "PC-PF4XYZ99"; d.Vendor = Vendor.Lenovo; d.Model = "21HD"; d.SerialNumber = "PF4XYZ99";
            SmartStatus s = new SmartStatus();
            s.Enabled = true;
            s.Summary = "The update failed on pc-pf4xyz99 (CONTOSO\\PC-PF4XYZ99$), serial PF4XYZ99.";
            s.LastError = "PC-PF4XYZ99 could not reach the share as CONTOSO\\anna.berg.";
            FleetReport r = FleetReport.From(s, new SmartState(), d, null, new DateTime(2026, 12, 23, 10, 0, 0));
            T.Equal("The update failed on PC-PF4XYZ99 (CONTOSO\\PC-PF4XYZ99$), serial (removed).", r.Summary, "review 5: the PC's own name stays, the serial on its own goes");
            T.Equal("PC-PF4XYZ99 could not reach the share as (user)", r.Error, "review 5: an account is still removed");
            T.Equal("x (removed) y", ReportScrub.Text("x PF4XYZ99 y", 100, "PF4XYZ99"), "review 5: without a PC name nothing changed");
            T.Equal("ab", ReportScrub.TextOf("ab PC-0123 cd", 2, null, "PC-0123", null), "review 5: the cut still holds");
        }

        // What the scrubber does with texts of a German and a Danish Windows. The last block states its limits: these pass, and
        // PRIVACY.md says so.
        public static void TestReportPrivacyInOtherLanguages()
        {
            const string serial = "PF4XYZ99";
            string[][] removed =
            {
                new string[] { "Der Zugriff auf den Pfad \"C:\\Users\\anna.berg\\AppData\\x.log\" wurde verweigert.", "anna.berg" },
                new string[] { "Adgang til stien 'C:\\Users\\anna.berg\\AppData' blev n\u00e6gtet.", "anna.berg" },
                new string[] { "Anmeldung von anna.berg@contoso.example fehlgeschlagen.", "anna.berg" },
                new string[] { "Der Benutzer CONTOSO\\anna.berg hat keinen Zugriff.", "anna.berg" },
                new string[] { "Die Verbindung mit 10.20.30.40:8080 wurde abgelehnt.", "10.20.30.40" },
                new string[] { "Seriennummer: PF4XYZ99 wurde nicht gefunden.", serial },
                new string[] { "serienummer pf4xyz99 blev ikke fundet.", "pf4xyz99" },
                new string[] { "Fehler bei https://acct.blob.core.windows.net/pv-status?sv=1&sig=GEHEIM", "GEHEIM" },
            };
            foreach (string[] c in removed)
                T.Check(ReportScrub.Text(c[0], 400, serial).IndexOf(c[1], StringComparison.OrdinalIgnoreCase) < 0, "review 17: removed: " + c[1] + " in: " + c[0]);
            // Known limits, kept here so that a change is noticed.
            string[][] stays =
            {
                // A name that stands alone, without a domain, an @ or a profile path.
                new string[] { "Anmeldefehler f\u00fcr Benutzer anna.berg", "anna.berg" },
                // A home folder on a share.
                new string[] { "Adgang til stien '\\\\filsrv01\\home$\\anna.berg\\x' blev n\u00e6gtet.", "anna.berg" },
                // A serial number behind a word that is not English, when the scan failed and the serial of the PC is not known.
                new string[] { "Seriennummer: PF4XYZ99", "PF4XYZ99" },
            };
            foreach (string[] c in stays)
                T.Check(ReportScrub.Text(c[0], 400, null).IndexOf(c[1], StringComparison.OrdinalIgnoreCase) >= 0, "review 17: a known limit, this stays: " + c[0]);
        }

        // ---------- 9: the real PUT ----------

        // A server on this PC that takes one connection, reads the request and then does what the test says.
        static int Serve(Action<NetworkStream> answer, out TcpListener listener)
        {
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            TcpListener l = listener;
            Thread t = new Thread(delegate ()
            {
                try
                {
                    using (TcpClient c = l.AcceptTcpClient())
                    using (NetworkStream s = c.GetStream())
                    {
                        byte[] buf = new byte[65536];
                        s.ReadTimeout = 2000;
                        try { s.Read(buf, 0, buf.Length); } catch (Exception) { }
                        answer(s);
                    }
                }
                catch (Exception) { }
            });
            t.IsBackground = true;
            t.Start();
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }

        public static void TestRealPutHasATimeLimitAndReadsNoBody()
        {
            byte[] body = Encoding.UTF8.GetBytes("{\"schema\":1}");
            TcpListener a = null, b = null, c = null;
            try
            {
                int port;
                try { port = Serve(delegate (NetworkStream s) { Thread.Sleep(15000); }, out a); }
                catch (SocketException) { T.Skip("review 9: no local network in this environment, the real PUT was not run"); return; }
                DateTime start = DateTime.UtcNow;
                int status = StatusDropWriter.PutOnce("http://127.0.0.1:" + port + "/pv-status/PC-0123.json?sig=x", body, 1500, null, true);
                double took = (DateTime.UtcNow - start).TotalSeconds;
                T.Check(status == 0 && took < 8, "review 9: a server that never answers is given up after the limit: status " + status + " after " + took.ToString("0.0") + " s");

                // The status line comes at once, the body would take a minute: only the status counts.
                port = Serve(delegate (NetworkStream s)
                {
                    byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 201 Created\r\nContent-Type: text/plain\r\nContent-Length: 600\r\n\r\n");
                    s.Write(head, 0, head.Length);
                    s.Flush();
                    for (int i = 0; i < 600; i++) { Thread.Sleep(100); s.WriteByte((byte)'x'); s.Flush(); }
                }, out b);
                start = DateTime.UtcNow;
                status = StatusDropWriter.PutOnce("http://127.0.0.1:" + port + "/pv-status/PC-0123.json?sig=x", body, 5000, null, true);
                took = (DateTime.UtcNow - start).TotalSeconds;
                T.Check(status == 201 && took < 8, "review 9: the answer body is not read: status " + status + " after " + took.ToString("0.0") + " s");

                // A redirect is an answer, not followed.
                port = Serve(delegate (NetworkStream s)
                {
                    byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 307 Temporary Redirect\r\nLocation: http://127.0.0.1:1/elsewhere\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                    s.Write(head, 0, head.Length);
                    s.Flush();
                }, out c);
                T.Equal(307, StatusDropWriter.PutOnce("http://127.0.0.1:" + port + "/c/PC.json?sig=x", body, 5000, null, true), "review 9: a redirect is not followed");
            }
            finally
            {
                foreach (TcpListener l in new TcpListener[] { a, b, c })
                    try { if (l != null) l.Stop(); } catch (Exception) { }
            }
        }

        public static void TestFeedFetchersHaveATimeLimit()
        {
            // The limit itself needs an https server, which the build environment does not have: here only that it is set.
            T.Equal(60, PatchHttp.FeedSeconds, "review 9: about a minute for one feed read");
            PatchHttp h = new PatchHttp(null, null);
            T.Equal(0, h.TotalSeconds, "review 9: downloads of updates keep their own, longer limit");
        }

        // ---------- 11 and 12: the parsers ----------

        public static void TestParsersRefuseDoubleNamesAndHiddenMarks()
        {
            string e;
            T.Check(ApprovalFeed.Parse(Approvals("{\"key\":\"dell:abc\",\"key\":\"hp:sp1\"}"), out e) == null && e.Contains("twice"), "review 11: the same name twice in an approval: " + e);
            T.Check(ApprovalFeed.Parse(Approvals("{\"key\":\"dell:abc\",\"version\":\"1\",\"Version\":\"2\"}"), out e) == null, "review 11: also with other capitals");
            T.Check(ApprovalFeed.Parse("{" + Gen + ",\"approved\":[],\"approved\":[{\"key\":\"dell:abc\"}]}", out e) == null, "review 11: also at the top");
            T.Check(ApprovalFeed.Parse(Approvals("{\"key\":\"dell:abc\",\"note\":\"key: version\"},{\"key\":\"hp:sp1\"}"), out e) != null, "review 11: two entries and a colon in a text are fine: " + e);
            foreach (string mark in new string[] { "\\u2028", "\\u2029", "\\u202E", "\\u202A", "\\u2066", "\\u200F" })
            {
                T.Check(ApprovalFeed.Parse(Approvals("{\"key\":\"dell:abc\",\"note\":\"a" + mark + "b\"}"), out e) == null, "review 12: a hidden mark in a note: " + mark);
                T.Check(ApprovalFeed.Parse(Approvals("{\"key\":\"dell:a" + mark + "bc\"}"), out e) == null, "review 12: in a key: " + mark);
                T.Check(HoldFeed.Parse("{" + Gen + ",\"holds\":[{\"key\":\"dell:abc\",\"reason\":\"a" + mark + "b\"}]}", out e) == null, "review 12: in a hold reason: " + mark);
                T.Check(CentralSettings.Parse("{" + Gen + ",\"by\":\"a" + mark + "b\",\"default\":{}}", out e) == null, "review 12: in the by of the settings: " + mark);
                T.Check(CentralSettings.Parse("{" + Gen + ",\"default\":{\"Holds\":[\"x" + mark + "y\"]}}", out e) == null, "review 12: in a central hold: " + mark);
            }
            T.Check(ApprovalFeed.Parse(Approvals("{\"key\":\"dell:abc\",\"note\":\"R\u00f8d gr\u00f8d, \u00e6bler\"}"), out e) != null, "review 12: ordinary letters are fine");
        }

        // ---------- 13: the status after a run that broke ----------

        public static void TestBrokenRunKeepsOffAsOff()
        {
            List<string> log = new List<string>();
            SmartSettings s = SmartTestKit.S(Ring.Broad);
            s.Enabled = false;
            s.Mode = SmartMode.Off;
            SmartAgentDeps d = Agent(s, new Installer(), log);
            d.Registry = null;
            T.Equal(SmartAgent.ExitError, SmartAgent.RunCycle(d), "review 13: the run breaks");
            SmartStatus st = ((Store)d.Store).Status;
            T.Check(st.LastError != null && !st.Enabled && st.Mode == SmartMode.Off, "review 13: Smart updates that are off are not shown as on");
            d = Agent(BroadOn(), new Installer(), log);
            d.Signals = null;
            SmartAgent.RunCycle(d);
            T.Check(((Store)d.Store).Status.Enabled, "review 13: and on stays on");
        }

        // ---------- 8 and 14: the service ----------

        sealed class FakeAgent : ISvcAgent
        {
            public int Starts;
            public bool IsRunning() { return false; }
            public bool Start(out string error) { error = null; Starts++; return true; }
        }

        sealed class NoSessions : ISvcSessionApi
        {
            public List<SvcSession> Sessions() { return new List<SvcSession>(); }
            public List<SvcProc> Processes() { return new List<SvcProc>(); }
            public bool StartTray(int sessionId, string exe) { return false; }
        }

        static SvcWorker Worker(FakeAgent agent, Func<DateTime> now, bool smart, Func<bool> wanted, SvcRunNow runNow, List<string> log)
        {
            SvcWorkerDeps d = new SvcWorkerDeps();
            d.Now = now;
            d.SmartEnabled = delegate { return smart; };
            d.AgentWanted = wanted;
            d.TrayWanted = delegate { return false; };
            d.Agent = agent;
            d.Sessions = new NoSessions();
            d.Random = new Random(1);
            d.RunNow = runNow;
            d.Log = log.Add;
            return new SvcWorker(d);
        }

        public static void TestServiceRunsTheAgentForCentralSettings()
        {
            List<string> log = new List<string>();
            DateTime now = new DateTime(2026, 12, 23, 1, 0, 0);
            FakeAgent off = new FakeAgent();
            SvcWorker w = Worker(off, delegate { return now; }, false, delegate { return false; }, null, log);
            w.Step();
            now = now.AddHours(3);
            w.Step();
            T.Equal(0, off.Starts, "review 8: Smart updates off and no settings feed: the agent is not started");

            now = new DateTime(2026, 12, 23, 1, 0, 0);
            FakeAgent wanted = new FakeAgent();
            w = Worker(wanted, delegate { return now; }, false, delegate { return true; }, null, log);
            w.Step();
            now = now.AddHours(3);
            w.Step();
            T.Equal(1, wanted.Starts, "review 8: Smart updates off but a settings feed is set: the agent runs to fetch it");

            now = new DateTime(2026, 12, 23, 1, 0, 0);
            FakeAgent broken = new FakeAgent();
            w = Worker(broken, delegate { return now; }, false, delegate { throw new InvalidOperationException("x"); }, null, log);
            w.Step();
            T.Equal(0, broken.Starts, "review 8: a check that throws starts nothing and does not stop the service");
        }

        public static void TestCheckNowDetails()
        {
            List<string> log = new List<string>();
            DateTime now = new DateTime(2026, 12, 23, 1, 0, 0);
            // A PC that waits for its central settings can be asked to check too.
            bool there = true;
            SvcRunNow gate = new SvcRunNow("run-now.request");
            gate.Exists = delegate { return there; };
            gate.Delete = delegate { there = false; };
            FakeAgent agent = new FakeAgent();
            SvcWorker w = Worker(agent, delegate { return now; }, false, delegate { return true; }, gate, log);
            w.Step();
            T.Equal(1, agent.Starts, "review 14: check now starts the agent on a PC that waits for central settings");

            // A file marked read-only is unmarked and removed.
            there = true;
            bool readOnly = true;
            int unprotected = 0;
            gate = new SvcRunNow("run-now.request");
            gate.Exists = delegate { return there; };
            gate.Unprotect = delegate { unprotected++; readOnly = false; };
            gate.Delete = delegate { if (readOnly) throw new UnauthorizedAccessException("read-only"); there = false; };
            log.Clear();
            T.Check(gate.Check(now, true, false, log.Add) && unprotected == 1 && !there, "review 14: a read-only request is removed and followed");

            // A file that is still being written: nothing is said at the first try.
            there = true;
            int tries = 0;
            gate = new SvcRunNow("run-now.request");
            gate.Exists = delegate { return there; };
            gate.Unprotect = delegate { };
            gate.Delete = delegate { if (++tries <= 1) throw new IOException("in use"); there = false; };
            log.Clear();
            T.Check(!gate.Check(now, true, false, log.Add) && log.Count == 0, "review 14: the first failure is not logged");
            T.Check(gate.Check(now.AddSeconds(2), true, false, log.Add), "review 14: and the request is followed two seconds later");
            // A file that never goes away is said once in a while, not at every pass.
            there = true;
            gate = new SvcRunNow("run-now.request");
            gate.Exists = delegate { return there; };
            gate.Unprotect = delegate { };
            gate.Delete = delegate { throw new IOException("in use"); };
            log.Clear();
            for (int i = 0; i < 30; i++) gate.Check(now.AddSeconds(2 * i), true, false, log.Add);
            T.Equal(1, log.Count, "review 14: a file that stays is logged once in a minute, not thirty times");
        }

        // ---------- 17: what 1.4 gave, as literal values ----------

        public static void TestLiteral14Settings()
        {
            // No policy, no feed, nothing local: the 1.4 defaults.
            WithReader(new Dictionary<string, string>(), null, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Check(!s.Enabled && s.Mode == SmartMode.Off && !s.FromPolicy, "review 17: nothing set is off");
                T.Equal(Ring.Broad, s.Ring, "review 17: ring Broad");
                T.Equal("7,14,30,7", s.WaitDays[UpdateKind.Driver] + "," + s.WaitDays[UpdateKind.Firmware] + "," + s.WaitDays[UpdateKind.Bios] + "," + s.WaitDays[UpdateKind.Software], "review 17: the Broad waits");
                T.Equal(72, s.DeadlineGraceHours, "review 17: grace");
                T.Equal(7, s.RestartEveryDays, "review 17: weekly gap");
                T.Equal(0, s.Holds.Count, "review 17: no holds");
                T.Equal("Driver,Firmware,Software,Dock,Bios", string.Join(",", s.Kinds.ConvertAll(delegate (UpdateKind k) { return k.ToString(); }).ToArray()), "review 17: kinds");
            });
            Dictionary<string, string> local = new Dictionary<string, string>();
            local["SmartEnabled"] = "1"; local["SmartRing"] = "Early"; local["SmartWaitBiosDays"] = "3"; local["SmartHold"] = "x;y"; local["SmartRestartSchedule"] = "Daily";
            local["SmartRestartWindowStart"] = "7:05"; local["SmartAllowBios"] = "0"; local["SmartKinds"] = "driver,bios"; local["SmartRestartDeadlineHours"] = "1000";
            WithReader(local, null, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Check(s.Enabled && s.Mode == SmartMode.On, "review 17: the old switch alone is On");
                T.Equal(Ring.Early, s.Ring, "review 17: local ring");
                T.Equal("3,7,3,3", s.WaitDays[UpdateKind.Driver] + "," + s.WaitDays[UpdateKind.Firmware] + "," + s.WaitDays[UpdateKind.Bios] + "," + s.WaitDays[UpdateKind.Software], "review 17: Early waits with the own BIOS wait");
                T.Equal("x,y", string.Join(",", s.Holds.ToArray()), "review 17: local holds");
                T.Equal(RestartSchedule.Daily, s.Schedule, "review 17: schedule");
                T.Equal(1, s.RestartEveryDays, "review 17: daily gap");
                T.Equal(425, s.RestartWindowStartMinutes, "review 17: 7:05");
                T.Check(!s.AllowBios, "review 17: no BIOS");
                T.Equal("Driver,Bios", string.Join(",", s.Kinds.ConvertAll(delegate (UpdateKind k) { return k.ToString(); }).ToArray()), "review 17: local kinds");
                T.Equal(336, s.RestartDeadlineHours, "review 17: a number above the range is moved into it");
            });
            // SmartEnabled = 0 is a no that SmartMode cannot turn into a yes.
            local.Clear();
            local["SmartEnabled"] = "0"; local["SmartMode"] = "On";
            WithReader(local, null, delegate { T.Check(!SmartSettingsReader.Read().Enabled, "review 17: the old switch off wins over a local mode"); });
        }

        // ---------- the Central page under the policy ReadOnly ----------

        public static void TestCentralPageIsReadOnlyByPolicy()
        {
            foreach (CentralRole role in new CentralRole[] { CentralRole.Reader, CentralRole.Operator, CentralRole.Admin })
            {
                CentralActions a = CentralActions.For(role, false, true);
                T.Check(!a.ApproveAndHold && !a.ChangeSettings && !a.RemoveReports, "read only: nothing is offered to " + role);
                T.Check(CentralActions.Sentence(role, false, true).StartsWith(CentralActions.ReadOnlySentence, StringComparison.Ordinal), "read only: the head card says so for " + role);
            }
            CentralActions assumed = CentralActions.For(CentralRole.None, true, true);
            T.Check(!assumed.ApproveAndHold && !assumed.ChangeSettings && !assumed.RemoveReports, "read only: also when the role could not be checked");
            T.Check(CentralActions.For(CentralRole.Admin, false, false).ChangeSettings, "read only: without the policy an admin changes as before");
            T.Equal(CentralActions.Sentence(CentralRole.Admin, false), CentralActions.Sentence(CentralRole.Admin, false, false), "read only: and the sentence is as before");

            Func<bool> saved = CentralActions.ReadOnlyPolicy;
            try
            {
                MemoryCentralStore store = new MemoryCentralStore();
                int writes = 0;
                store.DenyWrite = delegate { writes++; return false; };
                CentralActions.ReadOnlyPolicy = delegate { return true; };
                SettingsDraft settings = new SettingsDraft();
                settings.Load(store, false);
                bool refused = false;
                try { settings.Save(store, "anna", Noon); } catch (CentralDeniedException ex) { refused = ex.Message == CentralActions.ReadOnlySentence; }
                T.Check(refused, "read only: the settings are not saved");
                ApprovalDraft approvals = new ApprovalDraft();
                approvals.Load(store);
                refused = false;
                try { approvals.Save(store, "anna", Noon); } catch (CentralDeniedException) { refused = true; }
                T.Check(refused, "read only: the approvals are not saved");
                HoldDraft holds = new HoldDraft();
                refused = false;
                try { holds.Save(store, new List<FleetHoldDecision>(), new FleetHoldOverrides(), Noon); } catch (CentralDeniedException) { refused = true; }
                T.Check(refused, "read only: the holds are not saved");
                T.Equal(0, writes, "read only: the store was never asked to write");
                T.Check(store.Read(CentralPart.Config, CentralNames.Settings) == null && store.Read(CentralPart.Control, CentralNames.Approvals) == null && store.Read(CentralPart.Control, CentralNames.Holds) == null,
                    "read only: nothing is in the store");
                CentralActions.ReadOnlyPolicy = delegate { throw new InvalidOperationException("x"); };
                T.Check(CentralActions.ReadOnlyNow(), "read only: a policy that cannot be read counts as read only");

                CentralActions.ReadOnlyPolicy = delegate { return false; };
                settings.Save(store, "anna", Noon);
                T.Check(store.Read(CentralPart.Config, CentralNames.Settings) != null, "read only: without the policy the save works");
            }
            finally { CentralActions.ReadOnlyPolicy = saved; }
        }

        public static void TestStatusScriptVersion()
        {
            T.Equal("1.5", SmartRollout.StatusVersion, "the status script says 1.5, as it writes apw=");
        }
    }
}
