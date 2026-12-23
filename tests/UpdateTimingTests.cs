namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;

    public static class UpdateTimingTests
    {
        static string Log(params string[] lines)
        {
            return "=== Verbose logging started: 12/23/2026  9:45:00  Build type: SHIP UNICODE ===\r\n" + string.Join("\r\n", lines) + "\r\n";
        }

        static string Op(string time, string op)
        {
            return "MSI (s) (5C:10) [" + time + ":123]: Executing op: " + op;
        }

        static string Sample()
        {
            return Log(
                "Action start 9:45:00: INSTALL.",
                "MSI (c) (A4:B0) [09:45:00:123]: Switching to server: ALLUSERS=\"1\"",
                "Action start 9:45:02: InstallValidate.",
                "MSI (s) (5C:10) [09:45:18:123]: Note: 1: 2205 2:  3: Error",
                "Action ended 9:45:03: InstallValidate. Return value 1.",
                "Action start 9:45:03: RemoveExistingProducts.",
                "Action start 9:45:04: InstallFinalize.",
                Op("09:45:04", "ActionStart(Name=StopServices,Description=Stopping services,Template=Service: [1])"),
                "MSI (s) (5C:10) [09:45:20:000]: Executing op: ServiceControl(,Name=PatchViceSvc,Action=2,Wait=1,)",
                Op("09:45:36", "ActionStart(Name=RemoveFiles,Description=Removing files,)"),
                Op("09:45:38", "End(Checksum=0,ProgressTotalHDWord=0)"),
                "Action ended 9:45:40: InstallFinalize. Return value 1.",
                "Action ended 9:45:41: RemoveExistingProducts. Return value 1.",
                "Action start 9:45:41: StopServices.",
                "Action ended 9:45:41: StopServices. Return value 1.",
                "Action start 9:45:41: InstallFinalize.",
                Op("09:45:41", "ActionStart(Name=InstallFiles,Description=Copying new files,)"),
                Op("09:45:55", "ActionStart(Name=RestartNotices,,)"),
                "Action ended 9:46:02: InstallFinalize. Return value 1.",
                "Action ended 9:46:02: INSTALL. Return value 1.");
        }

        static int Seconds(UpdateTimingResult r, string name)
        {
            foreach (UpdateTimingStep s in r.Steps) if (s.Name == name) return s.Seconds;
            return -1;
        }

        public static void TestStepsAndTotalDoNotCountNestedTwice()
        {
            UpdateTimingResult r = UpdateTiming.Parse(Sample());
            T.Equal(62, r.Total, "total");
            T.Equal(32, Seconds(r, "StopServices"), "stop services from the script");
            T.Equal(14, Seconds(r, "InstallFiles"), "files from the script");
            T.Equal(7, Seconds(r, "RestartNotices"), "last script step ends with InstallFinalize");
            T.Equal(2, Seconds(r, "RemoveFiles"), "step ends at End");
            T.Equal(2, Seconds(r, "InstallFinalize"), "own time only");
            T.Equal(38, r.RemovingOld, "all of the removal");
            int sum = 0;
            foreach (UpdateTimingStep s in r.Steps) sum += s.Seconds;
            T.Equal(62, sum, "own times add up to the total");
            T.Check(!r.Unfinished, "finished");
            T.Equal("The update took 62 seconds. Longest steps: stopping PatchVice Service 32 s, copying the new files 14 s, starting the PatchVice tray 7 s.", UpdateTiming.Sentence(r), "sentence");
            string table = string.Join("\n", UpdateTiming.Table(r).ToArray());
            T.Check(table.Contains("StopServices") && table.Contains("62  in all"), "table");
        }

        public static void TestMidnightTruncatedEmptyAndJunk()
        {
            UpdateTimingResult r = UpdateTiming.Parse(Log("Action start 23:59:50: InstallFiles.", "Action ended 0:00:05: InstallFiles. Return value 1."));
            T.Equal(15, r.Total, "over midnight");
            r = UpdateTiming.Parse(Log("Action start 10:00:00: INSTALL.", "Action start 10:00:01: InstallValidate.",
                "Action ended 10:00:09: NeverStarted. Return value 1.", "Action start 10:00:11: StopServ"));
            T.Check(r.Unfinished, "cut off");
            T.Equal(9, r.Total, "closed at the last full time");
            T.Check(UpdateTiming.Sentence(UpdateTiming.Parse("")) == null, "empty says nothing");
            T.Check(UpdateTiming.Sentence(UpdateTiming.Parse(null)) == null, "null");
            r = UpdateTiming.Parse("Action start 99:99:99: X.\n\0\u0001 junk\nAction start : .\n" + new string('a', 100000) + "\nAction ended 1:00:00: Y. Return value 1.");
            T.Equal(0, r.Steps.Count, "junk");
            T.Equal(1, UpdateTiming.Table(r).Count, "one line for no actions");
        }

        public static void TestEncodings()
        {
            byte[] bom = { 0xFF, 0xFE };
            List<byte> u16 = new List<byte>(bom);
            u16.AddRange(Encoding.Unicode.GetBytes(Sample()));
            T.Equal(62, UpdateTiming.Parse(UpdateTiming.Decode(u16.ToArray(), u16.Count)).Total, "UTF-16 with a mark");
            byte[] bare = Encoding.Unicode.GetBytes(Sample());
            T.Equal(62, UpdateTiming.Parse(UpdateTiming.Decode(bare, bare.Length - 1)).Total, "UTF-16 without, odd length");
            byte[] u8 = Encoding.UTF8.GetBytes(Sample());
            T.Equal(62, UpdateTiming.Parse(UpdateTiming.Decode(u8, u8.Length)).Total, "UTF-8");
        }

        public static void TestAfterUpdateAndCommandLine()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pv-timing-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(dir);
                List<string> said = new List<string>();
                Action<string> say = delegate (string s) { said.Add(s); };
                T.Check(UpdateTiming.AfterUpdate(dir, dir, DateTime.UtcNow) == null, "no log");
                T.Equal(PatchCli.ExitFailed, UpdateTimingCli.Run(new string[] { "/updatetiming" }, say, dir), "no log to show");
                string log = Path.Combine(dir, "PatchVice-update-20261223-094500.log");
                File.WriteAllText(log, Sample(), Encoding.Unicode);
                T.Check(UpdateTiming.AfterUpdate(dir, dir, DateTime.UtcNow.AddMinutes(20)) == null, "an old log is not this update");
                string text = UpdateTiming.AfterUpdate(dir, dir, DateTime.UtcNow);
                T.Check(text != null && text.StartsWith("The update took 62 seconds."), "sentence after an update");
                string file = Path.Combine(dir, "PatchVice-update-20261223-094500.timing.txt");
                T.Check(File.Exists(file) && File.ReadAllText(file).StartsWith(text), "kept next to the log");
                T.Equal(PatchCli.ExitOk, UpdateTimingCli.Run(new string[] { "/updatetiming" }, say, dir), "newest log");
                T.Equal(PatchCli.ExitOk, UpdateTimingCli.Run(new string[] { "-updatetiming", log }, say, "nowhere"), "a given log");
                T.Equal(PatchCli.ExitFailed, UpdateTimingCli.Run(new string[] { "/updatetiming", Path.Combine(dir, "none.log") }, say, dir), "missing file");
                T.Check(Cli.Handles(new string[] { "/updatetiming" }), "the command line knows it");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }
    }
}
