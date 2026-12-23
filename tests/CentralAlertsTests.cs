namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Net.Mail;
    using System.Text;

    // 1.6 (A): the alert rules, what is sent once, the channels and the task script.
    public static partial class CentralAlertsTests
    {
        static readonly DateTime Start = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
        const string Hook = "https://prod-01.westeurope.logic.contoso.example/workflows/abc?sig=SECRET123";

        sealed class FakeHttp : IAlertHttp
        {
            public readonly List<string> Bodies = new List<string>();
            public int Status = 202;
            public bool Throw;

            public int Post(string url, byte[] body)
            {
                if (Throw) throw new InvalidOperationException("Cannot reach " + url);
                if (Status < 300) Bodies.Add(Encoding.UTF8.GetString(body));
                return Status;
            }
        }

        sealed class FakeSmtp : IAlertSmtp
        {
            public readonly List<string> Bodies = new List<string>();
            public readonly List<string> Subjects = new List<string>();
            public bool Fail;

            public void Send(AlertMailSettings server, MailMessage m)
            {
                if (Fail) throw new SmtpException("relay says no");
                Bodies.Add(m.Body);
                Subjects.Add(m.Subject);
            }
        }

        // Not the identity, so that a test would see an address that was saved as it is.
        sealed class FakeProtector : ISecretProtector
        {
            public byte[] Protect(byte[] d) { byte[] r = (byte[])d.Clone(); for (int i = 0; i < r.Length; i++) r[i] ^= 0x5A; return r; }
            public byte[] Unprotect(byte[] d) { return Protect(d); }
        }

        // Counts what would change the store and can refuse to be read.
        sealed class Watched : ICentralStore
        {
            public readonly MemoryCentralStore Inner = new MemoryCentralStore();
            public int Changes;
            public string Broken;

            void Check() { if (Broken != null) throw new CentralException(Broken); }
            public string Describe() { return "test"; }
            public CentralFile Read(CentralPart part, string name) { Check(); return Inner.Read(part, name); }
            public void Write(CentralPart part, string name, string text, string ifMatch) { Changes++; }
            public List<CentralEntry> List(CentralPart part) { Check(); return Inner.List(part); }
            public void Delete(CentralPart part, string name) { Changes++; }
        }

        sealed class Rig : IDisposable
        {
            public readonly Watched Store = new Watched();
            public readonly FakeHttp Http = new FakeHttp();
            public readonly FakeSmtp Smtp = new FakeSmtp();
            public readonly MemorySettingStore Prefs = new MemorySettingStore();
            public readonly StringBuilder Said = new StringBuilder();
            public readonly AlertDeps Deps = new AlertDeps();
            public readonly string Folder = Path.Combine(Path.GetTempPath(), "pv-alerts-" + Guid.NewGuid().ToString("N"));
            public DateTime Now = Start;
            public readonly AlertOptions Options = new AlertOptions();

            public Rig(bool mail)
            {
                Options.Teams = true;
                Options.Mail = mail;
                Options.Smtp.Host = "smtp.contoso.example";
                Options.Smtp.From = "patchvice@contoso.example";
                Options.Smtp.To = "it@contoso.example; ops@contoso.example";
                Save();
                AlertOptions.SaveWebhook(Prefs, new FakeProtector(), Hook);
                Deps.Store = delegate { return Path.Combine(Path.GetTempPath(), "pv-central"); };
                Deps.Open = delegate { return Store; };
                Deps.Prefs = Prefs;
                Deps.Protector = new FakeProtector();
                Deps.Http = Http;
                Deps.Smtp = Smtp;
                Deps.StateFolder = Folder;
                Deps.NowUtc = delegate { return Now; };
            }

            public void Save() { Options.Save(Prefs); }
            public int Run() { return AlertRunner.Run(Deps, delegate (string s) { Said.AppendLine(s); }); }
            public string Last { get { return Http.Bodies[Http.Bodies.Count - 1]; } }
            public string StateText { get { return File.ReadAllText(AlertState.PathFor(Folder, Deps.Store())); } }

            public void Put(FleetReport r)
            {
                Store.Inner.Put(CentralPart.Status, r.Device + ".json", r.ToJson());
            }

            public void Dispose()
            {
                try { Directory.Delete(Folder, true); } catch (Exception) { }
            }
        }

        static FleetReport Pc(string name, DateTime written)
        {
            FleetReport r = new FleetReport();
            r.Device = name;
            r.Ring = "Broad";
            r.Written = written;
            return r;
        }

        static FleetReport Ran(FleetReport r, string key, string version, string result, DateTime when)
        {
            FleetReportRecent e = new FleetReportRecent();
            e.Key = key;
            e.Title = "Driver " + key;
            e.Version = version;
            e.When = when;
            e.Result = result;
            r.Recent.Add(e);
            return r;
        }

        static void Fail(Rig rig, string key, int pcs, DateTime when)
        {
            for (int i = 1; i <= pcs; i++) rig.Put(Ran(Pc("PC-000" + i, rig.Now), key, "2.0", FleetReportRecent.Failed, when));
        }

        static void Holds(Rig rig, params string[] keys)
        {
            HoldFeed h = new HoldFeed();
            h.Generated = rig.Now;
            foreach (string k in keys)
            {
                HoldFeedEntry e = new HoldFeedEntry();
                e.Key = k;
                e.Reason = "breaks docking";
                h.Holds.Add(e);
            }
            rig.Store.Inner.Put(CentralPart.Control, CentralNames.Holds, h.ToJson());
        }

        public static void TestFirstRunSendsOneSummaryThenNothing()
        {
            using (Rig rig = new Rig(true))
            {
                Fail(rig, "dell:bad", 3, Start.AddDays(-1));
                Holds(rig, "dell:held");
                T.Equal(PatchCli.ExitOk, rig.Run(), "first run");
                T.Equal(1, rig.Http.Bodies.Count, "one Teams message");
                T.Equal(1, rig.Smtp.Bodies.Count, "one mail");
                T.Check(rig.Smtp.Subjects[0] == "PatchVice alerts: summary", "summary subject");
                T.Check(rig.Smtp.Bodies[0].Contains("failed on 3 or more PCs: 1") && rig.Smtp.Bodies[0].Contains("Updates on hold: 1"), "summary numbers: " + rig.Smtp.Bodies[0]);
                T.Equal(PatchCli.ExitOk, rig.Run(), "second run");
                T.Equal(1, rig.Http.Bodies.Count, "nothing new for Teams");
                T.Equal(1, rig.Smtp.Bodies.Count, "nothing new for mail");
                T.Equal(0, rig.Store.Changes, "the store is never written");
            }
        }

        public static void TestFailureOnceAndAgainAfterItEnded()
        {
            using (Rig rig = new Rig(false))
            {
                Fail(rig, "dell:bad", 2, Start.AddDays(-1));
                rig.Run();
                rig.Run();
                T.Equal(1, rig.Http.Bodies.Count, "two PCs are below the number");
                Fail(rig, "dell:bad", 3, Start.AddDays(-1));
                rig.Run();
                T.Equal(2, rig.Http.Bodies.Count, "the third PC makes it an alert");
                T.Check(rig.Last.Contains("Failed on 3 PCs") && rig.Last.Contains("PC-0001, PC-0002, PC-0003"), "line: " + rig.Last);
                rig.Run();
                T.Equal(2, rig.Http.Bodies.Count, "once");
                for (int i = 1; i <= 3; i++) rig.Put(Ran(Pc("PC-000" + i, rig.Now), "dell:bad", "2.0", FleetReportRecent.Installed, Start));
                rig.Run();
                T.Equal(2, rig.Http.Bodies.Count, "an end is not a message");
                Fail(rig, "dell:bad", 3, Start);
                rig.Run();
                T.Equal(3, rig.Http.Bodies.Count, "it came back, so it is new");
            }
        }

        public static void TestANewerInstallEndsAFailure()
        {
            using (Rig rig = new Rig(false))
            {
                rig.Run();
                for (int i = 1; i <= 3; i++)
                    rig.Put(Ran(Ran(Pc("PC-000" + i, Start), "dell:bad", "2.0", FleetReportRecent.Failed, Start.AddDays(-3)), "dell:bad", "2.1", FleetReportRecent.Installed, Start.AddDays(-1)));
                rig.Run();
                T.Equal(1, rig.Http.Bodies.Count, "all three installed a newer one");
            }
        }

        public static void TestPartialSendIsNotRepeatedOnTheWorkingChannel()
        {
            using (Rig rig = new Rig(true))
            {
                rig.Put(Pc("PC-0001", Start));
                rig.Run();
                Holds(rig, "dell:one");
                rig.Smtp.Fail = true;
                T.Equal(PatchCli.ExitFailed, rig.Run(), "one channel failed");
                T.Equal(2, rig.Http.Bodies.Count, "Teams got it");
                rig.Smtp.Fail = false;
                T.Equal(PatchCli.ExitOk, rig.Run(), "mail works again");
                T.Equal(2, rig.Http.Bodies.Count, "Teams does not get it again");
                T.Equal(2, rig.Smtp.Bodies.Count, "mail gets it");
                T.Check(rig.Smtp.Bodies[1].Contains("Held: dell:one (breaks docking)"), "the hold: " + rig.Smtp.Bodies[1]);
                rig.Run();
                T.Equal(2, rig.Smtp.Bodies.Count, "then nothing");
            }
        }

        public static void TestNothingIsMarkedWhenTheSendFails()
        {
            using (Rig rig = new Rig(false))
            {
                Holds(rig, "dell:one");
                rig.Http.Status = 500;
                T.Equal(PatchCli.ExitFailed, rig.Run(), "failed");
                T.Check(!rig.StateText.Contains("dell:one"), "not marked");
                rig.Http.Status = 202;
                rig.Run();
                T.Equal(1, rig.Http.Bodies.Count, "the summary is sent by the next run");
                T.Check(rig.Last.Contains("Updates on hold: 1"), "summary: " + rig.Last);
            }
        }

        public static void TestUnreadableStoreOncePerDayAndNeverAllSilent()
        {
            using (Rig rig = new Rig(false))
            {
                for (int i = 1; i <= 3; i++) rig.Put(Pc("PC-000" + i, Start));
                rig.Run();
                rig.Store.Broken = "The share is gone.";
                rig.Now = Start.AddDays(10);
                T.Equal(PatchCli.ExitFailed, rig.Run(), "unreadable");
                T.Equal(2, rig.Http.Bodies.Count, "one notice");
                T.Check(rig.Last.Contains("could not be read") && !rig.Last.Contains("not reported"), "notice only: " + rig.Last);
                rig.Now = rig.Now.AddHours(2);
                rig.Run();
                T.Equal(2, rig.Http.Bodies.Count, "once a day");
                rig.Now = rig.Now.AddDays(1);
                rig.Run();
                T.Equal(3, rig.Http.Bodies.Count, "again the next day");
            }
        }

        public static void TestStoreUnreadableOnTheFirstRunKeepsTheSummaryForLater()
        {
            using (Rig rig = new Rig(false))
            {
                rig.Store.Broken = "Down.";
                rig.Run();
                T.Check(rig.Http.Bodies.Count == 1 && !rig.Last.Contains("summary"), "a notice, no summary");
                rig.Store.Broken = null;
                rig.Run();
                T.Check(rig.Last.Contains("PatchVice alerts: summary"), "then the summary");
            }
        }

        public static void TestSilentPcs()
        {
            using (Rig rig = new Rig(false))
            {
                rig.Put(Pc("PC-0001", Start));
                rig.Run();
                rig.Put(Pc("PC-0002", Start.AddDays(-8)));
                rig.Put(Pc("PC-0003", Start.AddDays(-9)));
                rig.Put(Pc("PC-0004", Start.AddDays(-61)));
                rig.Put(Pc("PC-0005", Start.AddDays(-6)));
                rig.Run();
                T.Check(rig.Last.Contains("2 PCs have not reported for 7 days or more: PC-0002, PC-0003"), "one line: " + rig.Last);
                T.Check(!rig.Last.Contains("PC-0004") && !rig.Last.Contains("PC-0005"), "not the gone and not the recent one");

                // A file that is not a report: only that PC is unknown, and nothing is forgotten.
                rig.Store.Inner.Put(CentralPart.Status, "PC-0009.json", "not json");
                rig.Put(Pc("PC-0005", Start.AddDays(-20)));
                int before = rig.Http.Bodies.Count;
                rig.Run();
                T.Equal(before + 1, rig.Http.Bodies.Count, "the bad file is told");
                T.Check(rig.Last.Contains("The report file of 1 PC cannot be read") && rig.Last.Contains("PC-0009") && rig.Last.Contains("1 PC has not reported for 7 days or more: PC-0005"), "the others are looked at: " + rig.Last);
                T.Check(rig.StateText.Contains("silent|PC-0002"), "kept");
                rig.Store.Inner.Delete(CentralPart.Status, "PC-0009.json");
                rig.Run();
                T.Equal(before + 1, rig.Http.Bodies.Count, "nothing new when the file is gone");
                rig.Put(Pc("PC-0002", Start));
                rig.Run();
                T.Check(!rig.StateText.Contains("silent|PC-0002"), "reported again, so forgotten");
            }
        }

        public static void TestApprovalWait()
        {
            using (Rig rig = new Rig(false))
            {
                rig.Put(Pc("PC-0001", Start));
                rig.Run();
                FleetReport r = Pc("PC-0002", Start);
                FleetReportItem i = new FleetReportItem();
                i.Key = "dell:wait";
                i.Title = "Audio driver";
                i.Version = "3.0";
                i.Action = SmartAction.Wait.ToString();
                i.Reason = WaitReason.NeedsApproval.ToString();
                r.Items.Add(i);
                rig.Put(r);
                rig.Run();
                T.Equal(1, rig.Http.Bodies.Count, "not yet");
                rig.Now = Start.AddDays(2);
                rig.Run();
                T.Equal(1, rig.Http.Bodies.Count, "two days");
                rig.Now = Start.AddDays(3).AddMinutes(1);
                rig.Run();
                T.Check(rig.Http.Bodies.Count == 2 && rig.Last.Contains("Waits for approval since 20 Dec or longer: Audio driver 3.0 (1 PC)"), "after three: " + rig.Last);
                rig.Run();
                T.Equal(2, rig.Http.Bodies.Count, "once");

                ApprovalFeed list = new ApprovalFeed();
                list.Generated = rig.Now;
                ApprovalEntry a = new ApprovalEntry();
                a.Key = "dell:wait";
                a.Version = "3.0";
                list.Approved.Add(a);
                rig.Store.Inner.Put(CentralPart.Control, CentralNames.Approvals, list.ToJson());
                rig.Run();
                T.Check(!rig.StateText.Contains("dell:wait"), "approved, so forgotten");
            }
        }

        public static void TestPauseStartedAndEnded()
        {
            Func<string, AlertPause> was = AlertHooks.PauseFromHoldText;
            AlertPause pause = null;
            AlertHooks.PauseFromHoldText = delegate { return pause; };
            try
            {
                using (Rig rig = new Rig(false))
                {
                    Holds(rig);
                    rig.Run();
                    pause = new AlertPause();
                    pause.SinceUtc = Start;
                    pause.By = "anna@contoso.example";
                    pause.Reason = "Wi-Fi driver breaks docking";
                    pause.UntilUtc = Start.AddDays(5);
                    pause.Rings = new List<string> { "Early", "Broad" };
                    rig.Run();
                    T.Check(rig.Http.Bodies.Count == 2 && rig.Last.Contains("paused since 20 Dec 12:00 UTC") && rig.Last.Contains("Early and Broad") && rig.Last.Contains("breaks docking"), "started: " + rig.Last);
                    rig.Run();
                    T.Equal(2, rig.Http.Bodies.Count, "once");
                    rig.Store.Broken = "Down.";
                    rig.Run();
                    T.Check(!rig.Last.Contains("has ended"), "an unreadable file does not end a pause");
                    rig.Store.Broken = null;
                    rig.Now = Start.AddDays(6);
                    rig.Run();
                    T.Check(rig.Last.Contains("that started 20 Dec 12:00 UTC has ended"), "ended by its own end: " + rig.Last);
                    int n = rig.Http.Bodies.Count;
                    rig.Run();
                    T.Equal(n, rig.Http.Bodies.Count, "the end once");
                    T.Check(!rig.StateText.Contains("pause"), "nothing of the pause is left");
                }
            }
            finally { AlertHooks.PauseFromHoldText = was; }
        }

        public static void TestPauseHookIsEmptyByDefault()
        {
            T.Check(AlertHooks.PauseFromHoldText("{\"pause\":{}}") == null, "the integration wires it");
        }

        public static void TestRulesCanBeTurnedOff()
        {
            using (Rig rig = new Rig(false))
            {
                rig.Run();
                rig.Options.HeldRule = rig.Options.FailedRule = rig.Options.SilentRule = false;
                rig.Save();
                Fail(rig, "dell:bad", 3, Start);
                rig.Put(Pc("PC-0009", Start.AddDays(-20)));
                Holds(rig, "dell:one");
                rig.Run();
                T.Equal(1, rig.Http.Bodies.Count, "nothing");
            }
        }

        public static void TestAtMostTwentyLines()
        {
            using (Rig rig = new Rig(false))
            {
                rig.Run();
                string[] keys = new string[30];
                for (int i = 0; i < keys.Length; i++) keys[i] = "dell:k" + i.ToString("00");
                Holds(rig, keys);
                rig.Run();
                Dictionary<string, object> m = (Dictionary<string, object>)Json.Parse(rig.Last);
                T.Check(rig.Last.Contains("11 more follow with the next run."), "the rest is named: " + rig.Last);
                T.Equal(1 + 20, Count(rig.Last, "\"TextBlock\""), "title and twenty lines");
                T.Check(m != null, "JSON");
                rig.Run();
                T.Check(rig.Last.Contains("dell:k29") && !rig.Last.Contains("dell:k00 "), "the rest follows");
                T.Equal(3, rig.Http.Bodies.Count, "one message per run");
            }
        }

        static int Count(string text, string part)
        {
            int n = 0;
            for (int i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + part.Length, StringComparison.Ordinal)) n++;
            return n;
        }

        public static void TestCardShapeAndEscaping()
        {
            AlertMessage m = new AlertMessage();
            m.Title = "PatchVice alerts";
            m.Lines.Add("[click](https://evil.example/x) <at>all</at> **bold** {{DATE(2026-01-01)}} www.evil.example\r\n# head \u202Egnp");
            m.Lines.Add(new string('x', 1000));
            m.Fact("Store", "files01");
            string json = TeamsChannel.Json(m);
            Dictionary<string, object> d = (Dictionary<string, object>)Json.Parse(json);
            T.Equal("message", d["type"], "type");
            Dictionary<string, object> a = (Dictionary<string, object>)((List<object>)d["attachments"])[0];
            T.Equal("application/vnd.microsoft.card.adaptive", a["contentType"], "content type");
            T.Check(a.ContainsKey("contentUrl") && a["contentUrl"] == null, "contentUrl is null");
            Dictionary<string, object> c = (Dictionary<string, object>)a["content"];
            T.Equal("1.4", c["version"], "version");
            List<object> body = (List<object>)c["body"];
            foreach (object o in body)
            {
                string type = (string)((Dictionary<string, object>)o)["type"];
                T.Check(type == "TextBlock" || type == "FactSet", "only TextBlocks and FactSet: " + type);
            }
            string line = (string)((Dictionary<string, object>)body[1])["text"];
            T.Check(line.IndexOf("](", StringComparison.Ordinal) < 0 && line.IndexOf('[') < 0, "no markdown link: " + line);
            T.Check(!line.Contains("://") && !line.Contains("www."), "no address that links: " + line);
            T.Check(line.IndexOf('<') < 0 && line.IndexOf('*') < 0 && !line.Contains("{{"), "no mention, bold or function: " + line);
            T.Check(line.IndexOf('\n') < 0 && line.IndexOf('\u202E') < 0, "one line, no marks");
            T.Check(((string)((Dictionary<string, object>)body[2])["text"]).Length <= AlertText.MaxLine, "cut");
        }

        public static void TestWebhookAddresses()
        {
            T.Check(AlertWebhook.Check(Hook) == null, "a workflow address");
            T.Check(AlertWebhook.Check("https://a.contoso.example:443/x?sp=%2Ftriggers&sig=a") == null, "the normal port written out");
            string[] bad =
            {
                null, "", "http://a.contoso.example/x", "https://a.contoso.example:8443/x", "https://user@a.contoso.example/x",
                "https://10.0.0.1/x", "https://2130706433/x", "https://127.1/x", "https://0x7f.0.0.1/x", "https://[::1]/x", "https://localhost/x",
                "https://app.localhost/x", "https://server/x", "https://a.contoso.example./x", "https://a.contoso.example\\@evil.example/x",
                "https://a.contoso.example/x y", "ftp://a.contoso.example/x", "https:/a.contoso.example"
            };
            foreach (string url in bad) T.Check(AlertWebhook.Check(url) != null, "refused: " + url);
            T.Equal("prod-01.westeurope.logic.contoso.example", AlertWebhook.Host(Hook), "host only");
        }

        public static void TestRedirectAndUnreachable()
        {
            FakeHttp http = new FakeHttp();
            foreach (int status in new int[] { 0, 302, 400 })
            {
                http.Status = status;
                try { new TeamsChannel(Hook, http).Send(AlertRunner.TestMessage(Start)); T.Check(false, "no error for " + status); }
                catch (AlertSendException ex) { T.Check(!ex.Message.Contains("SECRET") && !ex.Message.Contains("workflows"), "no address: " + ex.Message); }
            }
        }

        public static void TestSecretIsNowhere()
        {
            using (Rig rig = new Rig(false))
            {
                Fail(rig, "dell:bad", 3, Start);
                rig.Http.Throw = true;
                rig.Run();
                rig.Http.Throw = false;
                rig.Http.Status = 404;
                rig.Run();
                rig.Http.Status = 202;
                rig.Run();
                T.Check(!rig.Said.ToString().Contains("SECRET123"), "not in the output: " + rig.Said);
                T.Check(!rig.StateText.Contains("SECRET123") && !rig.StateText.Contains("contoso.example"), "not in the state file");
                T.Check(!rig.Last.Contains("SECRET123"), "not in the message");
                foreach (string v in rig.Prefs.Values.Values)
                    T.Check(!v.Contains("SECRET123") && !v.Contains(Convert.ToBase64String(Encoding.UTF8.GetBytes(Hook))), "not in the settings as text");
                T.Equal(Hook, AlertOptions.LoadWebhook(rig.Prefs, new FakeProtector()), "but it can be read back");
                T.Check(!AlertTaskScript.Build("C:\\Program Files\\PatchVice\\PatchVice.exe", false).Contains("SECRET123"), "not in the script");
            }
        }

        public static void TestMail()
        {
            FakeSmtp smtp = new FakeSmtp();
            AlertMailSettings s = new AlertMailSettings();
            s.Host = "smtp.contoso.example";
            s.From = "patchvice@contoso.example";
            s.To = "it@contoso.example";
            AlertMessage m = new AlertMessage();
            m.Title = "PatchVice\r\nBcc: x@evil.example";
            m.Lines.Add("see https://evil.example\r\nBcc: y@evil.example");
            new MailChannel(s, smtp).Send(m);
            T.Check(smtp.Subjects[0].IndexOf('\n') < 0 && smtp.Subjects[0].IndexOf('\r') < 0, "one line subject");
            T.Check(!smtp.Bodies[0].Contains("://") && !smtp.Bodies[0].Contains("\nBcc"), "no link, no extra line: " + smtp.Bodies[0]);
            T.Check(s.Problem() == null, "good settings");
            foreach (string bad in new string[] { "a@contoso.example\r\nBcc: x@y.example", "Anna <a@contoso.example>", "a@localhost", "", "a b@contoso.example", "a@contoso.example\n" })
            {
                T.Check(!AlertMailSettings.IsAddress(bad), "refused: " + bad);
                s.From = bad;
                T.Check(s.Problem() != null, "from refused");
            }
            s.From = "patchvice@contoso.example";
            s.Host = "smtp.contoso.example\r\nx";
            T.Check(s.Problem() != null, "host refused");
            s.Host = "10.1.2.3";
            T.Check(s.Problem() == null, "a relay by number is fine");
            s.To = "a@contoso.example; nope";
            T.Check(s.Problem() != null, "one bad recipient");
        }

        public static void TestOptionsRoundTrip()
        {
            MemorySettingStore p = new MemorySettingStore();
            AlertOptions o = new AlertOptions();
            o.FailedOn = 5;
            o.SilentDays = 10;
            o.HeldRule = false;
            o.Mail = true;
            o.Smtp.Port = 587;
            o.Smtp.Tls = true;
            o.Save(p);
            AlertOptions r = AlertOptions.Load(p);
            T.Check(r.FailedOn == 5 && r.SilentDays == 10 && !r.HeldRule && r.Mail && r.Smtp.Port == 587 && r.Smtp.Tls && !r.Teams, "kept");
            p.Set(AlertOptions.Key, "{\"failedOn\":0,\"silentDays\":500,\"teams\":\"yes\"}");
            r = AlertOptions.Load(p);
            T.Check(r.FailedOn == 3 && r.SilentDays == 7 && !r.Teams, "wrong values give the defaults");
        }

        public static void TestNoSignInNoChannelDemoAndLock()
        {
            using (Rig rig = new Rig(false))
            {
                rig.Deps.Open = delegate { return null; };
                T.Equal(PatchCli.ExitFailed, rig.Run(), "no sign-in");
                T.Equal(AlertRunner.SignInNeeded + Environment.NewLine, rig.Said.ToString(), "one sentence");
                T.Equal(0, rig.Http.Bodies.Count, "nothing sent");

                rig.Deps.Open = delegate { return rig.Store; };
                using (FolderCentralStore.TakeLock(AlertState.PathFor(rig.Folder, rig.Deps.Store())))
                    T.Equal(PatchCli.ExitFailed, rig.Run(), "locked");
                T.Check(rig.Said.ToString().Contains(AlertRunner.Busy) && rig.Http.Bodies.Count == 0, "the second run does nothing");

                rig.Deps.Demo = true;
                T.Equal(PatchCli.ExitOk, rig.Run(), "demo");
                T.Equal(0, rig.Http.Bodies.Count, "the demo sends nothing");

                rig.Deps.Demo = false;
                rig.Options.Teams = false;
                rig.Save();
                T.Equal(PatchCli.ExitFailed, rig.Run(), "no channel");
            }
        }

        public static void TestBrokenStateStartsWithASummary()
        {
            using (Rig rig = new Rig(false))
            {
                rig.Run();
                File.WriteAllText(AlertState.PathFor(rig.Folder, rig.Deps.Store()), "{half");
                rig.Run();
                T.Check(rig.Http.Bodies.Count == 2 && rig.Last.Contains("summary"), "a summary, not a flood");
                T.Check(AlertState.PathFor(rig.Folder, "\\\\server\\a") != AlertState.PathFor(rig.Folder, "\\\\server\\b"), "one file per store");
                T.Equal(AlertState.PathFor(rig.Folder, "\\\\Server\\A\\"), AlertState.PathFor(rig.Folder, "\\\\server\\a"), "the same store");
            }
        }

        public static void TestCommandLine()
        {
            CentralCli.Deps d = new CentralCli.Deps();
            int runs = 0;
            d.Alerts = delegate { runs++; return 7; };
            T.Equal(7, CentralCli.Run(new string[] { "/central", "/alerts" }, d, delegate { }), "runs");
            T.Equal(PatchCli.ExitFailed, CentralCli.Run(new string[] { "/central", "/alerts", "/now" }, d, delegate { }), "alone");
            T.Equal(1, runs, "once");
        }

        public static void TestTaskScript()
        {
            string share = AlertTaskScript.Build("D:\\Tools\\Anna's apps\\PatchVice.exe", false);
            T.Check(share.Contains("[CmdletBinding(SupportsShouldProcess = $true)]") && share.Contains("Register-ScheduledTask"), "shape");
            T.Check(share.Contains("[string]$Time = '07:00'") && share.Contains("$EveryHours"), "time parameters");
            T.Check(share.Contains("'D:\\Tools\\Anna''s apps\\PatchVice.exe'"), "quote doubled");
            T.Check(share.Contains("-Execute ('\"{0}\"' -f $ProgramPath) -Argument '/central /alerts'"), "the path is quoted");
            T.Check(share.Contains("[string]$Account = ''") && share.Contains("Get-Credential"), "another account for a share");
            T.Check(!share.Contains("@@") && !share.Replace("\r\n", "").Contains("\n"), "filled in, Windows line ends");
            string azure = AlertTaskScript.Build("C:\\x\u2019y\\PatchVice.exe", true);
            T.Check(!azure.Contains("$Account") && azure.Contains("-LogonType Interactive"), "Azure runs as you");
            T.Check(azure.Contains("'C:\\Program Files\\PatchVice\\PatchVice.exe'") && !azure.Contains("\u2019"), "a path that could end the literal is not used");
        }
    }
}
