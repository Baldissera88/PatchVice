namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Xml;

    public static class SmartTasksTests
    {
        sealed class FakeRunner : IProcessRunner
        {
            public List<string> Calls = new List<string>();
            public List<string> Xml = new List<string>();
            public int ExitCode;
            public HashSet<string> Existing = new HashSet<string>();

            public ProcessResult Run(string fileName, string arguments, string workDir, int timeoutMs, CancellationToken cancel, Action<string> outputLine)
            {
                Calls.Add(arguments);
                ProcessResult r = new ProcessResult();
                r.Started = true;
                r.ExitCode = ExitCode;
                int i = arguments.IndexOf("/xml \"", StringComparison.Ordinal);
                if (i >= 0)
                {
                    string f = arguments.Substring(i + 6);
                    f = f.Substring(0, f.IndexOf('"'));
                    Xml.Add(File.ReadAllText(f));
                }
                if (arguments.StartsWith("/query", StringComparison.Ordinal))
                {
                    bool found = false;
                    foreach (string e in Existing) if (arguments.Contains("\"" + e + "\"")) found = true;
                    r.ExitCode = found ? 0 : 1;
                }
                return r;
            }
        }

        static string Temp()
        {
            string d = Path.Combine(Path.GetTempPath(), "pv-smart-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            return d;
        }

        static XmlDocument Load(string xml)
        {
            XmlDocument d = new XmlDocument();
            d.LoadXml(xml.Substring(xml.IndexOf("<Task", StringComparison.Ordinal)));
            return d;
        }

        static XmlNamespaceManager Ns(XmlDocument d)
        {
            XmlNamespaceManager m = new XmlNamespaceManager(d.NameTable);
            m.AddNamespace("t", "http://schemas.microsoft.com/windows/2004/02/mit/task");
            return m;
        }

        public static void TestAgentXml()
        {
            string exe = "C:\\Program Files\\PatchVice\\PatchVice.exe";
            string xml = SmartTasks.AgentXml(exe, 95, new DateTime(2026, 12, 16));
            XmlDocument d = Load(xml);
            XmlNamespaceManager m = Ns(d);
            T.Equal("S-1-5-18", d.SelectSingleNode("//t:Principal/t:UserId", m).InnerText, "SYSTEM");
            T.Equal("HighestAvailable", d.SelectSingleNode("//t:Principal/t:RunLevel", m).InnerText, "highest");
            T.Equal("2026-12-16T11:35:00", d.SelectSingleNode("//t:CalendarTrigger/t:StartBoundary", m).InnerText, "daily time");
            T.Equal("PT30M", d.SelectSingleNode("//t:CalendarTrigger/t:RandomDelay", m).InnerText, "random delay");
            T.Equal("PT5M", d.SelectSingleNode("//t:BootTrigger/t:Delay", m).InnerText, "boot delay");
            T.Equal("PT2H", d.SelectSingleNode("//t:TimeTrigger/t:Repetition/t:Interval", m).InnerText, "every 2 hours");
            T.Equal("true", d.SelectSingleNode("//t:StartWhenAvailable", m).InnerText, "start when available");
            T.Equal("false", d.SelectSingleNode("//t:DisallowStartIfOnBatteries", m).InnerText, "on battery");
            T.Equal("false", d.SelectSingleNode("//t:StopIfGoingOnBatteries", m).InnerText, "stop on battery");
            T.Equal("PT4H", d.SelectSingleNode("//t:ExecutionTimeLimit", m).InnerText, "limit");
            T.Equal("IgnoreNew", d.SelectSingleNode("//t:MultipleInstancesPolicy", m).InnerText, "no overlap");
            T.Equal("\"" + exe + "\"", d.SelectSingleNode("//t:Exec/t:Command", m).InnerText, "quoted path");
            T.Equal("/agent", d.SelectSingleNode("//t:Exec/t:Arguments", m).InnerText, "arguments");
            T.Check(xml.Contains("S-1-5-18"), "SID in text");
        }

        public static void TestRandomMinuteIsKeptInRange()
        {
            T.Check(SmartTasks.AgentXml("C:\\x.exe", -5, new DateTime(2026, 1, 1)).Contains("T10:00:00"), "low end");
            T.Check(SmartTasks.AgentXml("C:\\x.exe", 9000, new DateTime(2026, 1, 1)).Contains("T15:00:00"), "high end");
        }

        public static void TestNoticesXml()
        {
            XmlDocument d = Load(SmartTasks.NoticesXml("C:\\Program Files\\PatchVice\\PatchVice.exe"));
            XmlNamespaceManager m = Ns(d);
            T.Equal("S-1-5-32-545", d.SelectSingleNode("//t:Principal/t:GroupId", m).InnerText, "Users group");
            T.Equal("LeastPrivilege", d.SelectSingleNode("//t:Principal/t:RunLevel", m).InnerText, "least privilege");
            T.Check(d.SelectSingleNode("//t:LogonTrigger", m) != null, "logon trigger");
            T.Check(d.SelectSingleNode("//t:LogonTrigger/t:UserId", m) == null, "any user");
            T.Equal("PT0S", d.SelectSingleNode("//t:ExecutionTimeLimit", m).InnerText, "no time limit");
            T.Equal("/notify", d.SelectSingleNode("//t:Exec/t:Arguments", m).InnerText, "arguments");
            T.Equal("Parallel", d.SelectSingleNode("//t:MultipleInstancesPolicy", m).InnerText, "one copy per user (the notifier keeps one per session)");
        }

        public static void TestPathIsEscaped()
        {
            string exe = "C:\\Program Files\\A&B <x>\\PatchVice.exe";
            XmlDocument d = Load(SmartTasks.NoticesXml(exe));
            T.Equal("\"" + exe + "\"", d.SelectSingleNode("//t:Exec/t:Command", Ns(d)).InnerText, "escaped and read back");
        }

        public static void TestOneShotXml()
        {
            XmlDocument d = Load(SmartTasks.OneShotXml("C:\\Program Files\\PatchVice\\PatchVice.exe", new DateTime(2026, 12, 16, 22, 0, 0)));
            XmlNamespaceManager m = Ns(d);
            T.Equal("2026-12-16T22:00:00", d.SelectSingleNode("//t:TimeTrigger/t:StartBoundary", m).InnerText, "time");
            T.Check(d.SelectSingleNode("//t:TimeTrigger/t:EndBoundary", m) != null, "end boundary for the self-delete");
            T.Equal("PT1H", d.SelectSingleNode("//t:DeleteExpiredTaskAfter", m).InnerText, "removes itself");
            T.Equal("/agent", d.SelectSingleNode("//t:Exec/t:Arguments", m).InnerText, "agent");
        }

        public static void TestSafePath()
        {
            string pf = Path.Combine(Path.GetTempPath(), "ProgramFilesX");
            string[] roots = { pf };
            T.Check(SmartTasks.IsSafeExePath(Path.Combine(Path.Combine(pf, "PatchVice"), "PatchVice.exe"), roots), "under Program Files");
            T.Check(!SmartTasks.IsSafeExePath(Path.Combine(Path.GetTempPath(), "PatchVice.exe"), roots), "temp is refused");
            T.Check(!SmartTasks.IsSafeExePath(pf + "Evil" + Path.DirectorySeparatorChar + "x.exe", roots), "a folder that only starts the same");
            T.Check(!SmartTasks.IsSafeExePath(Path.Combine(pf, "..") + Path.DirectorySeparatorChar + "x.exe", roots), "dot dot");
            T.Check(!SmartTasks.IsSafeExePath(null, roots), "null");
            T.Check(!SmartTasks.IsSafeExePath("x.exe", new string[0]), "no roots");
        }

        public static void TestRegisterMakesTwoTasks()
        {
            string work = Temp();
            string pf = Path.Combine(work, "pf");
            FakeRunner r = new FakeRunner();
            SmartTasks t = new SmartTasks(r, delegate { return Path.Combine(pf, "PatchVice.exe"); }, new string[] { pf }, work, null, new Random(1));
            int prepared = 0;
            t.Prepare = delegate { prepared++; };
            string err = t.Register();
            T.Equal(null, err, "no error");
            T.Equal(1, prepared, "folders prepared");
            T.Equal(2, r.Xml.Count, "two XML files given to schtasks");
            T.Check(r.Calls[0].Contains("/create /xml") && r.Calls[0].Contains("\"\\PatchVice\\Smart updates\"") && r.Calls[0].EndsWith("/f"), "agent call: " + r.Calls[0]);
            T.Check(r.Calls[1].Contains("\"\\PatchVice\\Smart updates notices\""), "notices call");
            T.Equal(0, Directory.GetFiles(work, "task-*.xml").Length, "temporary files are removed");
            Directory.Delete(work, true);
        }

        public static void TestRegisterRefusesAUserFolder()
        {
            string work = Temp();
            FakeRunner r = new FakeRunner();
            SmartTasks t = new SmartTasks(r, delegate { return Path.Combine(work, "Downloads" + Path.DirectorySeparatorChar + "PatchVice.exe"); }, new string[] { Path.Combine(work, "pf") }, work, null, null);
            string err = t.Register();
            T.Check(err != null && err.Contains("Program Files"), "plain error: " + err);
            T.Equal(0, r.Calls.Count, "schtasks was not called");
            Directory.Delete(work, true);
        }

        public static void TestRegisterReportsSchtasksFailure()
        {
            string work = Temp();
            string pf = Path.Combine(work, "pf");
            FakeRunner r = new FakeRunner();
            r.ExitCode = 1;
            SmartTasks t = new SmartTasks(r, delegate { return Path.Combine(pf, "PatchVice.exe"); }, new string[] { pf }, work, null, null);
            string err = t.Register();
            T.Check(err != null && err.Contains("exit code 1"), "failure is told: " + err);
            Directory.Delete(work, true);
        }

        public static void TestUnregisterAndStatus()
        {
            string work = Temp();
            FakeRunner r = new FakeRunner();
            r.Existing.Add(SmartTasks.AgentName);
            r.Existing.Add(SmartTasks.TonightName);
            SmartTasks t = new SmartTasks(r, delegate { return "x"; }, null, work, null, null);
            SmartTaskStatus s = t.Status();
            T.Check(s.Agent && !s.Notices && s.Tonight, "status");
            r.Calls.Clear();
            r.ExitCode = 0;
            T.Equal(null, t.Unregister(), "unregister works");
            int deletes = 0;
            foreach (string c in r.Calls) if (c.StartsWith("/delete", StringComparison.Ordinal)) deletes++;
            T.Equal(2, deletes, "only the tasks that exist are deleted");
            Directory.Delete(work, true);
        }
    }
}
