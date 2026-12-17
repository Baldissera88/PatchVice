namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Security;
    using System.Text;
    using System.Threading;

    public sealed class SmartTaskStatus
    {
        public bool Agent;
        public bool Notices;
        public bool Tonight;
    }

    // The scheduled tasks of Smart updates: the SYSTEM agent, the notices for users, and a one-shot for "restart tonight".
    public sealed class SmartTasks
    {
        public const string AgentName = @"\PatchVice\Smart updates";
        public const string NoticesName = @"\PatchVice\Smart updates notices";
        public const string TonightName = @"\PatchVice\Smart restart tonight";

        readonly IProcessRunner runner;
        readonly Func<string> exePath;
        readonly string[] programFiles;
        readonly string workFolder;
        readonly Func<string, string> resolveTool;
        readonly Random random;
        // Runs before the tasks are made (the folders and their access). The real one is set in ForThisPc.
        public Action Prepare;
        // True when PatchVice Service is installed: it runs the schedule and the tray, so no tasks are made. Set in ForThisPc.
        public Func<bool> ServiceInstalled;
        public const string ServiceInstead = "PatchVice Service runs Smart updates on this PC, so no scheduled tasks are made. Old tasks of PatchVice were removed.";

        public SmartTasks(IProcessRunner runner, Func<string> exePath, string[] programFiles, string workFolder, Func<string, string> resolveTool, Random random)
        {
            this.runner = runner;
            this.exePath = exePath;
            this.programFiles = programFiles ?? new string[0];
            this.workFolder = workFolder;
            this.resolveTool = resolveTool ?? delegate (string s) { return s; };
            this.random = random ?? new Random();
        }

        public static SmartTasks ForThisPc()
        {
            SmartTasks t = new SmartTasks(new PatchProcess(), delegate { return AppInfo.Location; }, AppShadow.ProgramFilesFolders(), SmartPaths.Root,
                delegate (string s) { return PatchProcessRules.ResolveSystemTool(s); }, null);
            t.Prepare = delegate { SmartPaths.Ensure(); };
            t.ServiceInstalled = SvcInstall.IsInstalled;
            return t;
        }

        // ---------- pure rules ----------

        // A task that runs as SYSTEM must point at a file a user cannot replace: only under Program Files.
        public static bool IsSafeExePath(string exe, string[] programFiles)
        {
            if (string.IsNullOrWhiteSpace(exe) || programFiles == null) return false;
            string full;
            try { full = Path.GetFullPath(exe); }
            catch (Exception) { return false; }
            if (full.IndexOf("..", StringComparison.Ordinal) >= 0) return false;
            foreach (string pf in programFiles)
            {
                if (string.IsNullOrWhiteSpace(pf)) continue;
                string root = pf.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
                if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        static string X(string s) { return SecurityElement.Escape(s ?? ""); }

        const string Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

        // Daily at a minute between 10:00 and 15:00 (minutesAfterTen 0..300) with a random delay, at startup + 5 minutes, and every 2 hours.
        public static string AgentXml(string exe, int minutesAfterTen, DateTime today)
        {
            if (minutesAfterTen < 0) minutesAfterTen = 0;
            if (minutesAfterTen > 300) minutesAfterTen = 300;
            DateTime daily = today.Date.AddHours(10).AddMinutes(minutesAfterTen);
            StringBuilder b = Head("Keeps drivers, firmware, BIOS and software up to date without a restart every day.");
            b.Append("  <Triggers>\n");
            b.Append("    <CalendarTrigger>\n      <StartBoundary>").Append(Iso(daily)).Append("</StartBoundary>\n      <Enabled>true</Enabled>\n");
            b.Append("      <RandomDelay>PT30M</RandomDelay>\n      <ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay>\n    </CalendarTrigger>\n");
            b.Append("    <BootTrigger>\n      <Enabled>true</Enabled>\n      <Delay>PT5M</Delay>\n    </BootTrigger>\n");
            b.Append("    <TimeTrigger>\n      <Repetition><Interval>PT2H</Interval><StopAtDurationEnd>false</StopAtDurationEnd></Repetition>\n");
            b.Append("      <StartBoundary>").Append(Iso(today.Date.AddMinutes(7))).Append("</StartBoundary>\n      <Enabled>true</Enabled>\n    </TimeTrigger>\n");
            b.Append("  </Triggers>\n");
            b.Append("  <Principals>\n    <Principal id=\"Author\">\n      <UserId>S-1-5-18</UserId>\n      <RunLevel>HighestAvailable</RunLevel>\n    </Principal>\n  </Principals>\n");
            Settings(b, "PT4H", true, false);
            Action(b, exe, "/agent");
            return b.ToString();
        }

        // Starts for every user who signs in; runs as that user.
        public static string NoticesXml(string exe)
        {
            StringBuilder b = Head("Shows PatchVice notices for restarts, and tells the agent when you are busy.");
            b.Append("  <Triggers>\n    <LogonTrigger>\n      <Enabled>true</Enabled>\n    </LogonTrigger>\n  </Triggers>\n");
            b.Append("  <Principals>\n    <Principal id=\"Author\">\n      <GroupId>S-1-5-32-545</GroupId>\n      <RunLevel>LeastPrivilege</RunLevel>\n    </Principal>\n  </Principals>\n");
            // Parallel: the policy counts for the task, not per user, so IgnoreNew would keep the notices from a second user who signs in
            // while the first one's are running. /notify allows one copy per session itself.
            Settings(b, "PT0S", false, false, "Parallel");
            Action(b, exe, "/notify");
            return b.ToString();
        }

        // Runs the agent once at a time, for "Restart tonight". The task removes itself an hour after.
        public static string OneShotXml(string exe, DateTime at)
        {
            StringBuilder b = Head("Restart chosen by the user: runs the Smart updates agent once.");
            b.Append("  <Triggers>\n    <TimeTrigger>\n      <StartBoundary>").Append(Iso(at)).Append("</StartBoundary>\n");
            b.Append("      <EndBoundary>").Append(Iso(at.AddHours(1))).Append("</EndBoundary>\n      <Enabled>true</Enabled>\n    </TimeTrigger>\n  </Triggers>\n");
            b.Append("  <Principals>\n    <Principal id=\"Author\">\n      <UserId>S-1-5-18</UserId>\n      <RunLevel>HighestAvailable</RunLevel>\n    </Principal>\n  </Principals>\n");
            Settings(b, "PT4H", true, true);
            Action(b, exe, "/agent");
            return b.ToString();
        }

        static string Iso(DateTime t) { return t.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture); }

        static StringBuilder Head(string description)
        {
            StringBuilder b = new StringBuilder();
            b.Append("<?xml version=\"1.0\" encoding=\"UTF-16\"?>\n");
            b.Append("<Task version=\"1.4\" xmlns=\"").Append(Ns).Append("\">\n");
            b.Append("  <RegistrationInfo>\n    <Author>PatchVice</Author>\n    <Description>").Append(X(description)).Append("</Description>\n  </RegistrationInfo>\n");
            return b;
        }

        static void Settings(StringBuilder b, string limit, bool startWhenAvailable, bool deleteAfter)
        {
            Settings(b, limit, startWhenAvailable, deleteAfter, "IgnoreNew");
        }

        static void Settings(StringBuilder b, string limit, bool startWhenAvailable, bool deleteAfter, string instances)
        {
            b.Append("  <Settings>\n");
            b.Append("    <MultipleInstancesPolicy>").Append(instances).Append("</MultipleInstancesPolicy>\n");
            b.Append("    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\n");
            b.Append("    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\n");
            b.Append("    <AllowHardTerminate>true</AllowHardTerminate>\n");
            b.Append("    <StartWhenAvailable>").Append(startWhenAvailable ? "true" : "false").Append("</StartWhenAvailable>\n");
            b.Append("    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>\n");
            b.Append("    <AllowStartOnDemand>true</AllowStartOnDemand>\n");
            b.Append("    <Enabled>true</Enabled>\n");
            if (deleteAfter) b.Append("    <DeleteExpiredTaskAfter>PT1H</DeleteExpiredTaskAfter>\n");
            b.Append("    <ExecutionTimeLimit>").Append(limit).Append("</ExecutionTimeLimit>\n");
            b.Append("    <Priority>7</Priority>\n");
            b.Append("  </Settings>\n");
        }

        static void Action(StringBuilder b, string exe, string args)
        {
            b.Append("  <Actions Context=\"Author\">\n    <Exec>\n      <Command>\"").Append(X(exe)).Append("\"</Command>\n      <Arguments>").Append(X(args)).Append("</Arguments>\n    </Exec>\n  </Actions>\n");
            b.Append("</Task>\n");
        }

        // ---------- the work ----------

        string Schtasks { get { return resolveTool("schtasks.exe"); } }

        ProcessResult Run(string args)
        {
            return runner.Run(Schtasks, args, null, 60000, CancellationToken.None, null);
        }

        // Makes both tasks. Returns null when it worked, else a sentence.
        public string Register()
        {
            // With the service, /register refuses and takes the old tasks away (a task and the service would both run the agent).
            if (ServiceInstalled != null && ServiceInstalled())
            {
                string left = Unregister();
                return left == null ? ServiceInstead : ServiceInstead + " " + left;
            }
            string exe = exePath == null ? null : exePath();
            if (!IsSafeExePath(exe, programFiles))
                return "PatchVice must be installed under Program Files before the scheduled tasks can be made (a task that runs as SYSTEM must not point at a folder that users can change). This copy runs from: " + (exe ?? "unknown") + ".";
            if (Prepare != null) Prepare();
            string err = Create(AgentName, AgentXml(exe, random.Next(0, 301), DateTime.Today));
            if (err != null) return err;
            return Create(NoticesName, NoticesXml(exe));
        }

        string Create(string name, string xml)
        {
            string file = Path.Combine(workFolder ?? Path.GetTempPath(), "task-" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllText(file, xml, Encoding.Unicode);
                ProcessResult r = Run("/create /xml \"" + file + "\" /tn \"" + name + "\" /f");
                if (!r.Started) return "The task " + name + " could not be made: " + r.Error;
                if (r.ExitCode != 0) return "The task " + name + " could not be made (schtasks exit code " + r.ExitCode + "). " + Last(r.Output);
                return null;
            }
            catch (Exception ex) { return "The task " + name + " could not be made: " + ex.Message; }
            finally { try { File.Delete(file); } catch (Exception) { } }
        }

        static string Last(string output)
        {
            if (string.IsNullOrWhiteSpace(output)) return "";
            string t = output.Trim();
            int n = t.LastIndexOf('\n');
            return n >= 0 ? t.Substring(n + 1).Trim() : t;
        }

        // Removes all three tasks. A task that is not there is fine. Returns null, or a sentence for a task that stayed.
        public string Unregister()
        {
            string problem = null;
            foreach (string name in new string[] { AgentName, NoticesName, TonightName })
            {
                if (!Exists(name)) continue;
                ProcessResult r = Run("/delete /tn \"" + name + "\" /f");
                if (!r.Started || r.ExitCode != 0) problem = "The task " + name + " could not be removed. " + (r.Started ? Last(r.Output) : r.Error);
            }
            return problem;
        }

        bool Exists(string name)
        {
            ProcessResult r = Run("/query /tn \"" + name + "\"");
            return r.Started && r.ExitCode == 0;
        }

        public SmartTaskStatus Status()
        {
            SmartTaskStatus s = new SmartTaskStatus();
            s.Agent = Exists(AgentName);
            s.Notices = Exists(NoticesName);
            s.Tonight = Exists(TonightName);
            return s;
        }

        // The one-shot for "Restart tonight". Returns null or a sentence.
        public string ScheduleOnce(DateTime at)
        {
            string exe = exePath == null ? null : exePath();
            if (!IsSafeExePath(exe, programFiles)) return "The restart task needs PatchVice under Program Files.";
            return Create(TonightName, OneShotXml(exe, at));
        }

        public void RemoveOnce()
        {
            try { if (Exists(TonightName)) Run("/delete /tn \"" + TonightName + "\" /f"); }
            catch (Exception) { }
        }
    }
}
