namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    public static class SmartStateTests
    {
        static string Dir()
        {
            string d = Path.Combine(Path.GetTempPath(), "pv-smart-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(d);
            return d;
        }

        static readonly DateTime Now = new DateTime(2026, 12, 16, 12, 0, 0);

        static SmartState Sample()
        {
            SmartState st = new SmartState();
            st.FirstSeen["Dell:a"] = new DateTime(2026, 12, 1, 10, 30, 15);
            st.FirstSeen["HP:sp1\"quote"] = new DateTime(2026, 12, 2, 0, 0, 0);
            st.LastRun = new DateTime(2026, 12, 16, 11, 0, 0);
            st.LastRestartRequested = new DateTime(2026, 12, 9, 17, 10, 0);
            st.RestartPendingSince = new DateTime(2026, 12, 16, 17, 20, 0);
            st.RestartDeadline = new DateTime(2026, 12, 18, 17, 20, 0);
            st.BootAtInstall = new DateTime(2026, 12, 10, 8, 0, 0);
            TouchedUpdate t = new TouchedUpdate();
            t.Vendor = Vendor.Lenovo; t.Id = "l1"; t.Title = "Wi-Fi æøå driver"; t.Family = "FAM"; t.NeedsRestart = true;
            t.HardwareIds.Add("PCI\\VEN_8086&DEV_51F0"); t.InstalledAt = new DateTime(2026, 12, 16, 17, 25, 0);
            st.AwaitingCheck.Add(t);
            ProblemDevice p = new ProblemDevice(); p.DeviceId = "USB\\X\\1"; p.Name = "Thing"; p.Code = 10; p.HardwareIds.Add("USB\\VID_1");
            st.ProblemsBefore.Add(p);
            st.LocalHolds.Add("Dell:bad"); st.LocalHolds.Add("FAM");
            HealthFinding h = new HealthFinding(); h.CheckedAt = new DateTime(2026, 12, 17, 8, 0, 0); h.Device = p; h.Update = t; h.Text = "text\nwith newline";
            st.Health.Add(h);
            st.Failures["Dell:f"] = 2; st.LastFailure["Dell:f"] = new DateTime(2026, 12, 15, 9, 0, 0);
            return st;
        }

        public static void TestStateRoundTrip()
        {
            string dir = Dir();
            string path = Path.Combine(dir, "Smart", "state.json");
            string warn;
            T.Check(SmartStateStore.Save(path, Sample()) == null, "saved");
            SmartState r = SmartStateStore.Load(path, out warn);
            T.Check(warn == null, "no warning");
            SmartState o = Sample();
            T.Check(r.FirstSeen["Dell:a"] == o.FirstSeen["Dell:a"] && r.FirstSeen.ContainsKey("HP:sp1\"quote"), "FirstSeen");
            T.Check(r.LastRun == o.LastRun && r.LastRestartRequested == o.LastRestartRequested, "dates");
            T.Check(r.RestartPendingSince == o.RestartPendingSince && r.RestartDeadline == o.RestartDeadline && r.BootAtInstall == o.BootAtInstall, "pending dates");
            T.Equal(1, r.AwaitingCheck.Count, "awaiting");
            TouchedUpdate t = r.AwaitingCheck[0];
            T.Check(t.Vendor == Vendor.Lenovo && t.Id == "l1" && t.Family == "FAM" && t.NeedsRestart && t.Title == o.AwaitingCheck[0].Title, "touched fields");
            T.Check(t.HardwareIds.Count == 1 && t.InstalledAt == o.AwaitingCheck[0].InstalledAt, "touched ids and time");
            T.Check(r.ProblemsBefore.Count == 1 && r.ProblemsBefore[0].Code == 10 && r.ProblemsBefore[0].DeviceId == "USB\\X\\1", "problems");
            T.Check(r.LocalHolds.Count == 2 && r.LocalHolds[1] == "FAM", "local holds");
            T.Check(r.Health.Count == 1 && r.Health[0].Text == "text\nwith newline" && r.Health[0].Update.Id == "l1" && r.Health[0].Device.Name == "Thing", "health");
            T.Check(r.Failures["Dell:f"] == 2 && r.LastFailure["Dell:f"] == o.LastFailure["Dell:f"], "failures");
            // Saved again over the old file.
            T.Check(SmartStateStore.Save(path, r) == null, "saved again");
            T.Check(Directory.GetFiles(Path.GetDirectoryName(path), "*.tmp").Length == 0, "no temporary file left");
            Directory.Delete(dir, true);
        }

        public static void TestEmptyAndMissing()
        {
            string dir = Dir();
            string w;
            SmartState st = SmartStateStore.Load(Path.Combine(dir, "none.json"), out w);
            T.Check(st != null && w == null && st.FirstSeen.Count == 0, "missing file is a new state");
            string path = Path.Combine(dir, "empty.json");
            SmartStateStore.Save(path, new SmartState());
            st = SmartStateStore.Load(path, out w);
            T.Check(st.LastRun == null && st.RestartPendingSince == null && w == null, "empty state round trip");
            Directory.Delete(dir, true);
        }

        public static void TestMissingFieldsAndUnknownFields()
        {
            string dir = Dir();
            string path = Path.Combine(dir, "s.json");
            File.WriteAllText(path, "{\"FirstSeen\":{\"Dell:a\":\"2026-12-01T10:00:00\",\"bad\":\"yesterday\",\"num\":5},\"Future\":[1,2],\"Failures\":{\"a\":\"x\",\"b\":3},\"LastRun\":\"nonsense\"}");
            string w;
            SmartState st = SmartStateStore.Load(path, out w);
            T.Check(w == null, "tolerant");
            T.Equal(1, st.FirstSeen.Count, "bad dates are dropped");
            T.Check(st.LastRun == null, "bad date is null");
            T.Equal(1, st.Failures.Count, "bad failure is dropped");
            T.Equal(3, st.Failures["b"], "good failure");
            Directory.Delete(dir, true);
        }

        public static void TestCorruptFileGivesNewState()
        {
            string dir = Dir();
            string[] bad = { "not json at all", "{\"FirstSeen\":", "[1,2,3]", "", "\0\0\0", "{\"a\":1} trailing" };
            int i = 0;
            foreach (string text in bad)
            {
                string path = Path.Combine(dir, "state" + (i++) + ".json");
                File.WriteAllText(path, text);
                string w;
                SmartState st = SmartStateStore.Load(path, out w);
                T.Check(st != null, "never null for " + i);
                T.Check(w != null && st.FirstSeen.Count == 0, "warning and a new state for " + i);
                T.Check(!File.Exists(path), "the broken file is set aside for " + i);
            }
            Directory.Delete(dir, true);
        }

        public static void TestSaveFailureIsReturned()
        {
            string dir = Dir();
            string blocker = Path.Combine(dir, "file");
            File.WriteAllText(blocker, "x");
            T.Check(SmartStateStore.Save(Path.Combine(blocker, "sub", "state.json"), new SmartState()) != null, "a path that cannot be created gives the reason");
            Directory.Delete(dir, true);
        }

        public static void TestStatusRoundTrip()
        {
            SmartStatus s = new SmartStatus();
            s.WrittenAt = Now; s.Enabled = true; s.Ring = Ring.Early; s.Summary = "2 updates install now."; s.Installed = 2; s.Waiting = 3; s.Held = 1;
            s.NextWindowStart = new DateTime(2026, 12, 23, 17, 0, 0); s.RestartDeadline = new DateTime(2026, 12, 18, 17, 0, 0);
            s.Notice = NoticeLevel.DeadlineSoon; s.NoticeText = "Restart soon"; s.CountdownStarted = true; s.CountdownEnds = Now.AddMinutes(15);
            s.LastError = "oops";
            PlannedUpdate p = new PlannedUpdate();
            p.Finding = SmartTestKit.F(UpdateKind.Bios, "b1", "BIOS 1.2", null, Severity.Critical);
            p.Action = SmartAction.Wait; p.Reason = WaitReason.RestartWindow; p.NotBefore = new DateTime(2026, 12, 23, 17, 0, 0);
            p.Text = "Waits."; p.NeedsRestart = true; p.Disruptive = false;
            s.Items.Add(p);
            string dir = Dir();
            string path = Path.Combine(dir, "status.json");
            T.Check(SmartStateStore.SaveStatus(path, s) == null, "saved");
            SmartStatus r = SmartStateStore.LoadStatus(path);
            T.Check(r != null && r.Enabled && r.Ring == Ring.Early && r.Summary == s.Summary && r.Installed == 2 && r.Waiting == 3 && r.Held == 1, "fields");
            T.Check(r.NextWindowStart == s.NextWindowStart && r.RestartDeadline == s.RestartDeadline && r.CountdownEnds == s.CountdownEnds && r.CountdownStarted, "dates");
            T.Check(r.Notice == NoticeLevel.DeadlineSoon && r.NoticeText == "Restart soon" && r.LastError == "oops", "notice");
            T.Equal(1, r.Items.Count, "items");
            PlannedUpdate q = r.Items[0];
            T.Check(q.Finding.Update.Id == "b1" && q.Finding.Update.Kind == UpdateKind.Bios && q.Finding.Update.Vendor == Vendor.Dell && q.Reason == WaitReason.RestartWindow
                && q.NotBefore == p.NotBefore && q.NeedsRestart && q.Text == "Waits.", "item");
            T.Check(SmartStateStore.LoadStatus(Path.Combine(dir, "none.json")) == null, "missing status");
            File.WriteAllText(path, "garbage");
            T.Check(SmartStateStore.LoadStatus(path) == null, "corrupt status");
            Directory.Delete(dir, true);
        }

        public static void TestStatusUnknownEnumWords()
        {
            SmartStatus r = SmartJson.ReadStatus("{\"Ring\":\"Slow\",\"Notice\":7,\"Items\":[{\"Kind\":\"Banana\",\"Reason\":\"Nope\",\"Action\":\"InstallNow\"}]}");
            T.Check(r != null && r.Ring == Ring.Broad && r.Notice == NoticeLevel.None, "unknown words give the defaults");
            T.Check(r.Items.Count == 1 && r.Items[0].Reason == WaitReason.None && r.Items[0].Action == SmartAction.InstallNow, "item defaults");
        }

        static string Good(string extra)
        {
            return "{\"Sid\":\"S-1-5-21-1-2-3-1001\",\"WrittenAt\":\"2026-12-16T11:59:00\"" + (extra.Length > 0 ? "," + extra : "") + "}";
        }

        static UserChoice Parse(string text, out string err)
        {
            return SmartJson.ReadChoice(text, Now, "S-1-5-21-1-2-3-1001", out err);
        }

        public static void TestChoiceRoundTripAndFields()
        {
            UserChoice c = new UserChoice();
            c.Sid = "S-1-5-21-1-2-3-1001"; c.WrittenAt = Now.AddMinutes(-1); c.Busy = true; c.BusyReason = "In a call"; c.IdleMinutes = 12; c.Locked = false;
            c.Restart = "tonight"; c.SnoozeUntil = Now.AddHours(4);
            string err;
            UserChoice r = Parse(SmartJson.WriteChoice(c), out err);
            T.Check(r != null && err == null, "round trip: " + err);
            T.Check(r.Busy == true && r.BusyReason == "In a call" && r.IdleMinutes == 12 && r.Locked == false && r.Restart == "tonight" && r.SnoozeUntil == c.SnoozeUntil && r.WrittenAt == c.WrittenAt, "fields");
            r = Parse(Good(""), out err);
            T.Check(r != null && r.Busy == null && r.Restart == null && r.IdleMinutes == null, "only the required fields");
            r = Parse(Good("\"Unknown\":{\"a\":1},\"Restart\":\"NOW\",\"Extra\":\"x\""), out err);
            T.Check(r != null && r.Restart == "now", "unknown fields are ignored, Restart is case free");
            // File on disk.
            string dir = Dir();
            string path = Path.Combine(dir, "S-1-5-21-1-2-3-1001.json");
            T.Check(SmartStateStore.SaveChoice(path, c) == null, "saved");
            r = SmartStateStore.LoadChoice(path, Now, c.Sid, out err);
            T.Check(r != null && r.Restart == "tonight", "loaded from disk");
            T.Check(SmartStateStore.LoadChoice(Path.Combine(dir, "none.json"), Now, null, out err) == null && err == null, "missing is not an error");
            Directory.Delete(dir, true);
        }

        public static void TestChoiceRejects()
        {
            string err;
            T.Check(Parse(null, out err) == null, "null");
            T.Check(Parse("", out err) == null, "empty");
            T.Check(Parse("[1]", out err) == null, "array");
            T.Check(Parse("{\"WrittenAt\":", out err) == null, "cut off");
            T.Check(Parse("{\"Sid\":\"S-1-5-21-1-2-3-1001\"}", out err) == null && err == "Bad WrittenAt.", "WrittenAt is required");
            T.Check(Parse(Good("\"Restart\":\"reboot\""), out err) == null, "Restart value");
            T.Check(Parse(Good("\"Restart\":5"), out err) == null, "Restart number");
            T.Check(Parse(Good("\"Busy\":\"yes\""), out err) == null, "Busy text");
            T.Check(Parse(Good("\"Busy\":1"), out err) == null, "Busy number");
            T.Check(Parse(Good("\"Locked\":\"true\""), out err) == null, "Locked text");
            T.Check(Parse(Good("\"IdleMinutes\":-1"), out err) == null, "negative idle");
            T.Check(Parse(Good("\"IdleMinutes\":999999"), out err) == null, "huge idle");
            T.Check(Parse(Good("\"IdleMinutes\":\"5\""), out err) == null, "idle as text");
            T.Check(Parse(Good("\"BusyReason\":5"), out err) == null, "reason number");
            T.Check(Parse(Good("\"BusyReason\":\"" + new string('a', 81) + "\""), out err) == null, "reason of 81 characters");
            T.Check(Parse(Good("\"BusyReason\":\"" + new string('a', 80) + "\""), out err) != null, "reason of 80 characters");
            T.Check(Parse(Good("\"BusyReason\":\"line\\nbreak\""), out err) == null, "reason with a line break");
            T.Check(Parse(Good("\"BusyReason\":\"bell\\u0007\""), out err) == null, "reason with a control character");
            T.Check(Parse(Good("\"SnoozeUntil\":\"2026-12-23T12:00:01\""), out err) == null, "snooze beyond 7 days");
            T.Check(Parse(Good("\"SnoozeUntil\":\"2026-12-23T12:00:00\""), out err) != null, "snooze at 7 days");
            T.Check(Parse(Good("\"SnoozeUntil\":\"tomorrow\""), out err) == null, "snooze text");
            T.Check(Parse("{\"Sid\":\"S-1-5-21-1-2-3-1001\",\"WrittenAt\":\"2026-12-16T12:06:00\"}", out err) == null, "written more than 5 minutes ahead");
            T.Check(Parse("{\"Sid\":\"S-1-5-21-1-2-3-1001\",\"WrittenAt\":\"2026-12-16T12:04:00\"}", out err) != null, "written 4 minutes ahead is fine");
            T.Check(Parse("{\"Sid\":\"S-1-5-21-1-2-3-9999\",\"WrittenAt\":\"2026-12-16T11:00:00\"}", out err) == null, "Sid of another user");
            T.Check(Parse("{\"Sid\":\"x; rm\",\"WrittenAt\":\"2026-12-16T11:00:00\"}", out err) == null, "bad Sid");
            T.Check(Parse("{\"Sid\":7,\"WrittenAt\":\"2026-12-16T11:00:00\"}", out err) == null, "Sid number");
            T.Check(SmartJson.ReadChoice("{\"Sid\":\"S-1-5-21-1-2-3-1001\",\"WrittenAt\":\"2026-12-16T11:00:00\"}", Now, null, out err) != null, "no expected Sid");
            // Size: 4 KB.
            string big = Good("\"Pad\":\"" + new string('x', 4200) + "\"");
            T.Check(Parse(big, out err) == null && err.Contains("4 KB"), "oversize text");
            string pad = Good("\"Pad\":\"" + new string('x', 3900) + "\"");
            T.Check(Parse(pad, out err) != null, "under 4 KB with an unknown field");
            // Multi byte text counts in bytes.
            string wide = Good("\"Pad\":\"" + new string('å', 2100) + "\"");
            T.Check(Parse(wide, out err) == null, "bytes, not characters");
            string dir = Dir();
            string path = Path.Combine(dir, "big.json");
            File.WriteAllText(path, big);
            T.Check(SmartStateStore.LoadChoice(path, Now, null, out err) == null && err != null, "oversize file");
            File.WriteAllText(path, "{{{");
            T.Check(SmartStateStore.LoadChoice(path, Now, null, out err) == null && err != null, "garbage file");
            Directory.Delete(dir, true);
        }

        public static void TestUtcDatesBecomeLocal()
        {
            string err;
            UserChoice r = SmartJson.ReadChoice("{\"Sid\":\"S-1-5-21-1-2-3-1001\",\"WrittenAt\":\"" + DateTime.UtcNow.AddMinutes(-1).ToString("o") + "\"}", new DateTime(2000, 1, 1), null, out err);
            T.Check(r == null, "a UTC time far ahead of the reader's clock is refused");
            DateTime nowLocal = DateTime.Now;
            r = SmartJson.ReadChoice("{\"WrittenAt\":\"" + DateTime.UtcNow.AddMinutes(-1).ToString("o") + "\"}", nowLocal, null, out err);
            T.Check(r != null && r.WrittenAt.Kind == DateTimeKind.Local, "UTC is read as local time: " + err);
        }
    }
}
