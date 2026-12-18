namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;

    // The fake PC of the tests: it reads a text file of tests/fixtures/secureboot (key=value lines) or is set up by code.
    internal sealed class SbcFakeSource : ISecureBootCertSource
    {
        public bool? Uefi = true;
        public bool Admin = true;
        public Dictionary<string, object> Registry = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        public List<SecureBootCertEvent> EventList = new List<SecureBootCertEvent>();
        public bool? TaskPresent, TaskEnabled;
        public byte[] Kek, Db;
        public bool EventsFail;

        public bool IsAdmin { get { return Admin; } }
        public bool? BootedUefi() { return Uefi; }

        public object RegistryValue(string subKey, string name)
        {
            object v;
            string key = (string.IsNullOrEmpty(subKey) ? "" : subKey + ".") + name;
            return Registry.TryGetValue(key, out v) ? v : null;
        }

        public List<SecureBootCertEvent> Events(int max)
        {
            if (EventsFail) return null;
            return new List<SecureBootCertEvent>(EventList);
        }

        public void Task(out bool? present, out bool? enabled) { present = TaskPresent; enabled = TaskEnabled; }

        public byte[] FirmwareVariable(string name, out string problem)
        {
            problem = null;
            if (!Admin) { problem = "reading them needs administrator rights"; return null; }
            byte[] b = name == "KEK" ? Kek : Db;
            if (b == null) problem = "not available";
            return b;
        }

        public static SbcFakeSource FromFixture(string name)
        {
            SbcFakeSource s = new SbcFakeSource();
            foreach (string raw in SbcFixtures.Read(name).Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                int eq = line.IndexOf('=');
                string k = line.Substring(0, eq), v = line.Substring(eq + 1);
                if (k == "uefi") s.Uefi = v == "1";
                else if (k == "secureboot") s.Registry["State.UEFISecureBootEnabled"] = int.Parse(v, CultureInfo.InvariantCulture);
                else if (k == "task")
                {
                    if (v == "enabled") { s.TaskPresent = true; s.TaskEnabled = true; }
                    else if (v == "disabled") { s.TaskPresent = true; s.TaskEnabled = false; }
                    else if (v == "missing") { s.TaskPresent = false; }
                }
                else if (k == "event")
                {
                    string[] p = v.Split('@');
                    s.EventList.Add(new SecureBootCertEvent(int.Parse(p[0], CultureInfo.InvariantCulture), DateTime.ParseExact(p[1], "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)));
                }
                else if (k == "Servicing.UEFICA2023Status") s.Registry[k] = v;
                else if (v.StartsWith("0x", StringComparison.Ordinal))
                {
                    // A DWORD as the registry gives it: a signed int.
                    s.Registry[k] = unchecked((int)uint.Parse(v.Substring(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture));
                }
                else s.Registry[k] = int.Parse(v, CultureInfo.InvariantCulture);
            }
            return s;
        }
    }

    internal static class SbcFixtures
    {
        public static string Read(string name)
        {
            foreach (string start in new string[] { Directory.GetCurrentDirectory(), AppDomain.CurrentDomain.BaseDirectory })
            {
                string d = start;
                for (int i = 0; i < 6 && d != null; i++)
                {
                    string p = Path.Combine(Path.Combine(Path.Combine(Path.Combine(d, "tests"), "fixtures"), "secureboot"), name);
                    if (File.Exists(p)) return File.ReadAllText(p);
                    p = Path.Combine(Path.Combine(Path.Combine(d, "fixtures"), "secureboot"), name);
                    if (File.Exists(p)) return File.ReadAllText(p);
                    d = Path.GetDirectoryName(d);
                }
            }
            throw new FileNotFoundException("Fixture not found: " + name);
        }

        public static SecureBootCertResult Check(string fixture)
        {
            return SecureBootCertService.Check(SbcFakeSource.FromFixture(fixture), false, null);
        }
    }

    internal sealed class SbcFakeWriter : ISecureBootCertWriter
    {
        public List<string> Calls = new List<string>();
        public string SetError, TaskError;
        public long Value;
        public string SetAvailableUpdates(long v) { Calls.Add("set"); Value = v; return SetError; }
        public string StartTask() { Calls.Add("task"); return TaskError; }
    }

    internal sealed class SbcFakeBitLocker : IBiosBitLocker
    {
        public bool? On = true;
        public string SuspendError;
        public List<string> Calls = new List<string>();
        public bool? ProtectionOn() { Calls.Add("on?"); return On; }
        public string SuspendOneRestart() { Calls.Add("suspend"); return SuspendError; }
        public string Resume() { Calls.Add("resume"); return null; }
    }

    // The rules: one fixture for each status, the steps, the texts.
    public static class SecureBootCertTests
    {
        static SecureBootCertState State(string fixture) { return SbcFixtures.Check(fixture).State; }

        public static void TestEveryFixtureHasItsStatus()
        {
            T.Equal(SecureBootCertStatus.Updated, State("updated.txt").Status, "updated");
            T.Equal(SecureBootCertStatus.InProgress, State("start-5944.txt").Status, "0x5944 start is in progress");
            T.Equal(SecureBootCertStatus.NeedsBios, State("stuck-4004.txt").Status, "0x4004 stuck needs a BIOS");
            T.Equal(SecureBootCertStatus.Error, State("error.txt").Status, "an error of Windows");
            T.Equal(SecureBootCertStatus.TaskMissing, State("task-missing.txt").Status, "task missing");
            T.Equal(SecureBootCertStatus.TaskMissing, State("task-disabled.txt").Status, "task turned off");
            T.Equal(SecureBootCertStatus.SecureBootOff, State("secureboot-off.txt").Status, "Secure Boot off");
            T.Equal(SecureBootCertStatus.NotUefi, State("legacy-bios.txt").Status, "legacy BIOS");
            T.Equal(SecureBootCertStatus.NotStarted, State("not-started.txt").Status, "not started");
            T.Equal(SecureBootCertStatus.NotStarted, State("not-started-optout.txt").Status, "not started, opted out");
            T.Equal(SecureBootCertStatus.NotStarted, State("not-started-policy.txt").Status, "not started, policy");
            T.Equal(SecureBootCertStatus.Unknown, State("old-windows.txt").Status, "a Windows without the keys");
            T.Equal(SecureBootCertStatus.InProgress, State("in-progress-restart.txt").Status, "DB done, restart waits");
        }

        public static void TestCodesOfTheStatuses()
        {
            T.Equal("upd", State("updated.txt").Code, "upd");
            T.Equal("prog", State("start-5944.txt").Code, "prog");
            T.Equal("bios", State("stuck-4004.txt").Code, "bios");
            T.Equal("err", State("error.txt").Code, "err");
            T.Equal("task", State("task-missing.txt").Code, "task");
            T.Equal("off", State("secureboot-off.txt").Code, "off");
            T.Equal("legacy", State("legacy-bios.txt").Code, "legacy");
            T.Equal("none", State("not-started.txt").Code, "none");
            T.Equal("unk", State("old-windows.txt").Code, "unk");
            foreach (SecureBootCertStatus s in Enum.GetValues(typeof(SecureBootCertStatus)))
            {
                string c = SecureBootCertRules.Code(s);
                T.Equal(s, SecureBootCertRules.FromCode(c), "round trip " + s);
                T.Check(Array.IndexOf(SecureBootCertRules.Codes, c) >= 0, "code in the list: " + c);
                T.Check(SecureBootCertRules.Label(s).Length > 0, "label " + s);
            }
            T.Equal(9, SecureBootCertRules.Codes.Length, "nine codes");
            T.Equal("upd", SecureBootCertRules.CleanCode(" UPD "), "clean code, case and spaces");
            T.Check(SecureBootCertRules.CleanCode("good") == null && SecureBootCertRules.CleanCode("") == null && SecureBootCertRules.CleanCode(null) == null, "not a code");
        }

        public static void TestNeedsBiosSaysItInPlainWords()
        {
            SecureBootCertState s = State("stuck-4004.txt");
            T.Equal("This PC needs a newer BIOS before the 2023 Secure Boot certificates can be added.", s.Text, "the sentence");
            T.Check(s.NextAction.Contains("newest BIOS"), "next action asks for the BIOS");
            T.Equal("NeedsBios", s.Status.ToString(), "name");
            T.Equal("Needs BIOS", s.Label, "label");
        }

        public static void TestSteps()
        {
            SecureBootCertState u = State("updated.txt");
            T.Check(u.Steps.Kek == SecureBootStepState.Done && u.Steps.Db == SecureBootStepState.Done && u.Steps.BootManager == SecureBootStepState.Done, "updated: all done");
            SecureBootCertState b = State("stuck-4004.txt");
            T.Equal(SecureBootStepState.Failed, b.Steps.Kek, "stuck: the KEK is the step that waits for the BIOS");
            T.Equal(SecureBootStepState.Done, b.Steps.Db, "stuck: DB done (capable 1, events)");
            T.Equal(SecureBootStepState.Done, b.Steps.BootManager, "stuck: boot manager done (event 1799)");
            SecureBootCertState p = State("start-5944.txt");
            T.Check(p.Steps.Kek == SecureBootStepState.Pending && p.Steps.Db == SecureBootStepState.Pending && p.Steps.BootManager == SecureBootStepState.Pending, "0x5944: all pending");
            SecureBootCertState r = State("in-progress-restart.txt");
            T.Equal(SecureBootStepState.Done, r.Steps.Db, "restart: DB done");
            T.Equal(SecureBootStepState.Pending, r.Steps.BootManager, "restart: boot manager pending");
            T.Equal(SecureBootStepState.Pending, r.Steps.Kek, "restart: KEK pending");
            SecureBootCertState e = State("error.txt");
            T.Equal(SecureBootStepState.Failed, e.Steps.Db, "error: the first step that is not done failed");
            T.Equal(SecureBootStepState.Pending, e.Steps.BootManager, "error: the next ones wait");
            SecureBootCertState n = State("not-started.txt");
            T.Check(n.Steps.Kek == SecureBootStepState.Pending && n.Steps.Db == SecureBootStepState.Pending, "not started: pending");
            foreach (string f in new string[] { "legacy-bios.txt", "secureboot-off.txt", "old-windows.txt" })
            {
                SecureBootCertState x = State(f);
                T.Check(x.Steps.Kek == SecureBootStepState.Unknown && x.Steps.Db == SecureBootStepState.Unknown && x.Steps.BootManager == SecureBootStepState.Unknown, f + ": steps not known");
            }
        }

        public static void TestPlainTextOfEveryStatus()
        {
            string[] files = { "updated.txt", "start-5944.txt", "stuck-4004.txt", "error.txt", "task-missing.txt", "task-disabled.txt", "secureboot-off.txt", "legacy-bios.txt", "not-started.txt", "not-started-optout.txt", "not-started-policy.txt", "old-windows.txt" };
            foreach (string f in files)
            {
                SecureBootCertState s = State(f);
                T.Check(s.Text.Length > 20 && s.NextAction.Length > 5, f + ": text and next action");
                T.Check(s.Text.EndsWith(".", StringComparison.Ordinal), f + ": a sentence");
                T.Check(!s.Text.Contains("0x4004") && !s.NextAction.Contains("0x"), f + ": no register words in the next step");
            }
            T.Check(State("error.txt").Text.Contains("0x80070005"), "the error is named");
            T.Check(State("task-disabled.txt").Text.Contains("turned off"), "task turned off");
            T.Check(State("task-missing.txt").Text.Contains("missing"), "task missing");
            T.Check(State("not-started-optout.txt").NextAction.Contains("administrator"), "opt out: ask the administrator");
            T.Check(State("not-started-policy.txt").NextAction.Contains("policy"), "policy: nothing to do here");
            T.Check(State("start-5944.txt").NextAction.Contains("policy"), "managed in progress says so");
        }

        public static void TestManagedAndOptOutFlags()
        {
            T.Check(State("start-5944.txt").ManagedByPolicy, "AvailableUpdatesPolicy present: managed");
            T.Check(State("not-started-policy.txt").ManagedByPolicy, "even a policy value of 0 is a policy");
            T.Check(!State("not-started.txt").ManagedByPolicy, "no policy value: not managed");
            T.Check(State("not-started-optout.txt").OptedOut, "HighConfidenceOptOut 1");
            T.Check(!State("not-started.txt").OptedOut, "no opt out");
            T.Equal(0x4004L, State("stuck-4004.txt").AvailableUpdates, "AvailableUpdates read as a number");
        }

        public static void TestUpdatedNeedsMoreThanOneSign()
        {
            // Status text Updated is enough.
            SecureBootCertSnapshot s = new SecureBootCertSnapshot();
            s.UefiBoot = true; s.SecureBootEnabled = true; s.ServicingStatus = "Updated";
            T.Equal(SecureBootCertStatus.Updated, SecureBootCertRules.Evaluate(s).Status, "status text");
            // Capable 2 alone (no KEK bit left) too.
            s = new SecureBootCertSnapshot();
            s.UefiBoot = true; s.SecureBootEnabled = true; s.Capable = 2;
            T.Equal(SecureBootCertStatus.Updated, SecureBootCertRules.Evaluate(s).Status, "capable 2");
            // Capable 2 with the KEK still waiting is not done.
            s.AvailableUpdates = 0x4004;
            T.Check(SecureBootCertRules.Evaluate(s).Status != SecureBootCertStatus.Updated, "capable 2 but the KEK waits");
            // Capable 2 while Windows says InProgress: not done yet.
            s = new SecureBootCertSnapshot();
            s.UefiBoot = true; s.SecureBootEnabled = true; s.Capable = 2; s.ServicingStatus = "InProgress";
            T.Check(SecureBootCertRules.Evaluate(s).Status == SecureBootCertStatus.InProgress, "capable 2 and in progress");
            // Event 1808 as the newest state event, nothing else said.
            s = new SecureBootCertSnapshot();
            s.UefiBoot = true; s.SecureBootEnabled = true;
            s.Events.Add(new SecureBootCertEvent(1808, new DateTime(2026, 12, 1)));
            s.Events.Add(new SecureBootCertEvent(1801, new DateTime(2026, 11, 1)));
            T.Equal(SecureBootCertStatus.Updated, SecureBootCertRules.Evaluate(s).Status, "1808 is the newest");
            // A newer 1801 than 1808 does not say done.
            s.Events.Add(new SecureBootCertEvent(1801, new DateTime(2026, 12, 5)));
            T.Check(SecureBootCertRules.Evaluate(s).Status != SecureBootCertStatus.Updated, "1801 after 1808");
        }

        public static void TestFirmwareEventsMeanNeedsBios()
        {
            foreach (int id in new int[] { 1795, 1796 })
            {
                SecureBootCertSnapshot s = new SecureBootCertSnapshot();
                s.UefiBoot = true; s.SecureBootEnabled = true; s.AvailableUpdates = 0x5944; s.ServicingStatus = "InProgress";
                s.Events.Add(new SecureBootCertEvent(id, new DateTime(2026, 12, 2)));
                T.Equal(SecureBootCertStatus.NeedsBios, SecureBootCertRules.Evaluate(s).Status, "event " + id);
            }
            // The error event number of Windows counts as well.
            SecureBootCertSnapshot e = new SecureBootCertSnapshot();
            e.UefiBoot = true; e.SecureBootEnabled = true; e.ServicingStatus = "InProgress"; e.ServicingError = 0x80070005; e.ServicingErrorEvent = 1795;
            T.Equal(SecureBootCertStatus.NeedsBios, SecureBootCertRules.Evaluate(e).Status, "UEFICA2023ErrorEvent 1795");
            // An old 1795 followed by 1808 is done.
            SecureBootCertSnapshot d = new SecureBootCertSnapshot();
            d.UefiBoot = true; d.SecureBootEnabled = true;
            d.Events.Add(new SecureBootCertEvent(1808, new DateTime(2026, 12, 8)));
            d.Events.Add(new SecureBootCertEvent(1795, new DateTime(2026, 12, 2)));
            T.Equal(SecureBootCertStatus.Updated, SecureBootCertRules.Evaluate(d).Status, "1795 then 1808");
        }

        public static void TestKekStuckBits()
        {
            T.Check(SecureBootCertRules.KekStuck(0x4004), "0x4004");
            T.Check(SecureBootCertRules.KekStuck(0x4), "0x4");
            T.Check(!SecureBootCertRules.KekStuck(0x5944), "0x5944 has the other steps left");
            T.Check(!SecureBootCertRules.KekStuck(0x4104), "boot manager left");
            T.Check(!SecureBootCertRules.KekStuck(0x4000), "no KEK bit");
            T.Check(!SecureBootCertRules.KekStuck(null) && !SecureBootCertRules.KekStuck(0), "nothing set");
        }

        public static void TestOrderOfTheStatuses()
        {
            // Legacy beats Secure Boot off; both beat everything else.
            SecureBootCertSnapshot s = SecureBootCertReader.Read(SbcFakeSource.FromFixture("stuck-4004.txt"), false);
            s.UefiBoot = false;
            T.Equal(SecureBootCertStatus.NotUefi, SecureBootCertRules.Evaluate(s).Status, "legacy first");
            s.UefiBoot = true; s.SecureBootEnabled = false;
            T.Equal(SecureBootCertStatus.SecureBootOff, SecureBootCertRules.Evaluate(s).Status, "off second");
            // NeedsBios beats Error and a missing task.
            s = SecureBootCertReader.Read(SbcFakeSource.FromFixture("stuck-4004.txt"), false);
            s.ServicingError = 0x80070005; s.TaskPresent = false;
            T.Equal(SecureBootCertStatus.NeedsBios, SecureBootCertRules.Evaluate(s).Status, "needs BIOS before error and task");
            // Error beats a missing task; a missing task beats in progress.
            s = SecureBootCertReader.Read(SbcFakeSource.FromFixture("error.txt"), false);
            s.TaskPresent = false;
            T.Equal(SecureBootCertStatus.Error, SecureBootCertRules.Evaluate(s).Status, "error before task");
            s = SecureBootCertReader.Read(SbcFakeSource.FromFixture("start-5944.txt"), false);
            s.TaskPresent = false;
            T.Equal(SecureBootCertStatus.TaskMissing, SecureBootCertRules.Evaluate(s).Status, "task before in progress");
            // Updated beats a missing task (nothing left to do).
            s = SecureBootCertReader.Read(SbcFakeSource.FromFixture("updated.txt"), false);
            s.TaskPresent = false;
            T.Equal(SecureBootCertStatus.Updated, SecureBootCertRules.Evaluate(s).Status, "updated even without the task");
            // A task that could not be read does not make it missing.
            s = SecureBootCertReader.Read(SbcFakeSource.FromFixture("not-started.txt"), false);
            s.TaskPresent = null; s.TaskEnabled = null;
            T.Equal(SecureBootCertStatus.NotStarted, SecureBootCertRules.Evaluate(s).Status, "task not known is not missing");
        }

        public static void TestNullSnapshotIsUnknown()
        {
            T.Equal(SecureBootCertStatus.Unknown, SecureBootCertRules.Evaluate(null).Status, "null");
            T.Equal(SecureBootCertStatus.Unknown, SecureBootCertRules.Evaluate(new SecureBootCertSnapshot()).Status, "empty");
        }

        public static void TestWithBiosNamesTheVersion()
        {
            SecureBootCertState s = State("stuck-4004.txt");
            SecureBootCertState w = SecureBootCertRules.WithBios(s, "1.18.0");
            T.Equal("Install BIOS 1.18.0, then the certificates can be applied.", w.NextAction, "the sentence");
            T.Equal("1.18.0", w.BiosVersion, "version kept");
            T.Check(s.BiosVersion == null && s.NextAction.Contains("newest BIOS"), "the original is not changed");
            T.Equal(w.Text, s.Text, "same text");
            T.Equal(SecureBootStepState.Failed, w.Steps.Kek, "steps are kept");
            T.Equal(s.NextAction, SecureBootCertRules.WithBios(s, null).NextAction, "no BIOS: unchanged");
            T.Equal(s.NextAction, SecureBootCertRules.WithBios(s, "  ").NextAction, "blank: unchanged");
            SecureBootCertState u = State("updated.txt");
            T.Equal(u.NextAction, SecureBootCertRules.WithBios(u, "1.0").NextAction, "only for NeedsBios");
            T.Check(!SecureBootCertRules.WithBios(s, "1.0|2\r\n3").NextAction.Contains("|"), "no bar or line break");
            T.Check(SecureBootCertRules.WithBios(null, "1.0") == null, "null");
        }

        public static void TestShowsCardAndAttention()
        {
            T.Check(!SecureBootCertRules.ShowsCard(State("updated.txt")), "no card when updated");
            T.Check(!SecureBootCertRules.ShowsCard(State("legacy-bios.txt")), "no card on a legacy PC (nothing can be done)");
            T.Check(SecureBootCertRules.ShowsCard(State("stuck-4004.txt")), "card: needs BIOS");
            T.Check(SecureBootCertRules.ShowsCard(State("not-started.txt")), "card: not started");
            T.Check(SecureBootCertRules.ShowsCard(State("secureboot-off.txt")), "card: Secure Boot off");
            T.Check(SecureBootCertRules.ShowsCard(State("old-windows.txt")), "card: unknown");
            T.Check(!SecureBootCertRules.ShowsCard(null), "no state, no card");
            T.Check(!SecureBootCertRules.NeedsAttention(SecureBootCertStatus.Updated), "updated needs nothing");
            T.Check(!SecureBootCertRules.NeedsAttention(SecureBootCertStatus.NotUefi) && !SecureBootCertRules.NeedsAttention(SecureBootCertStatus.SecureBootOff), "legacy and off need nothing");
            T.Check(SecureBootCertRules.NeedsAttention(SecureBootCertStatus.Error) && SecureBootCertRules.NeedsAttention(SecureBootCertStatus.Unknown), "error and unknown need a look");
        }

        // ---------- starting the update ----------

        static string Blocker(string fixture, bool admin)
        {
            SbcFakeSource src = SbcFakeSource.FromFixture(fixture);
            SecureBootCertSnapshot snap = SecureBootCertReader.Read(src, false);
            return SecureBootCertRules.StartBlocker(snap, SecureBootCertRules.Evaluate(snap), admin);
        }

        public static void TestStartBlockers()
        {
            T.Check(Blocker("not-started.txt", true) == null, "a PC that waits, an administrator: may start");
            T.Check(Blocker("not-started.txt", false) != null && Blocker("not-started.txt", false).Contains("administrator"), "needs an administrator");
            T.Check(Blocker("not-started-policy.txt", true).Contains("Intune or a group policy"), "a policy value: never");
            T.Check(Blocker("not-started-optout.txt", true).Contains("opted"), "opt out: never");
            T.Check(Blocker("start-5944.txt", true) != null, "already in progress");
            T.Check(Blocker("stuck-4004.txt", true) != null, "needs BIOS: nothing to start");
            T.Check(Blocker("updated.txt", true) != null, "updated");
            T.Check(Blocker("task-missing.txt", true) != null, "no task");
            T.Check(Blocker("secureboot-off.txt", true) != null && Blocker("legacy-bios.txt", true) != null, "off and legacy");
            // AvailableUpdates already set (to anything) blocks, even with status NotStarted.
            SbcFakeSource src = SbcFakeSource.FromFixture("not-started.txt");
            src.Registry["AvailableUpdates"] = 0x40;
            SecureBootCertSnapshot snap = SecureBootCertReader.Read(src, false);
            T.Check(SecureBootCertRules.StartBlocker(snap, SecureBootCertRules.Evaluate(snap), true) != null, "AvailableUpdates is set");
            // A task that could not be read is not enough.
            src = SbcFakeSource.FromFixture("not-started.txt");
            src.TaskPresent = null;
            snap = SecureBootCertReader.Read(src, false);
            T.Check(SecureBootCertRules.StartBlocker(snap, SecureBootCertRules.Evaluate(snap), true) != null, "task not known");
            T.Check(SecureBootCertRules.StartBlocker(null, null, true) != null, "nothing known");
        }

        public static void TestStartWritesAndSuspendsBitLockerFirst()
        {
            SbcFakeSource src = SbcFakeSource.FromFixture("not-started.txt");
            SbcFakeWriter w = new SbcFakeWriter();
            SbcFakeBitLocker bl = new SbcFakeBitLocker();
            List<string> said = new List<string>();
            SecureBootStartOutcome o = SecureBootCertService.Start(src, w, bl, delegate (string t) { said.Add(t); });
            T.Check(o.Started, "started");
            T.Equal(0x5944L, w.Value, "AvailableUpdates 0x5944");
            T.Equal("set,task", string.Join(",", w.Calls.ToArray()), "set, then the task");
            T.Equal("on?,suspend", string.Join(",", bl.Calls.ToArray()), "BitLocker suspended before");
            T.Check(o.Text.Contains("update started") && o.Text.Contains("0x5944"), "text: " + o.Text);
            T.Check(said.Count == 1 && said[0].Contains("BitLocker"), "BitLocker said");
        }

        public static void TestStartWithoutBitLocker()
        {
            SbcFakeSource src = SbcFakeSource.FromFixture("not-started.txt");
            SbcFakeWriter w = new SbcFakeWriter();
            SbcFakeBitLocker bl = new SbcFakeBitLocker();
            bl.On = false;
            T.Check(SecureBootCertService.Start(src, w, bl, null).Started, "BitLocker off: started");
            T.Equal("on?", string.Join(",", bl.Calls.ToArray()), "not suspended when protection is off");
            bl = new SbcFakeBitLocker();
            bl.On = null;
            w = new SbcFakeWriter();
            SecureBootCertService.Start(src, w, bl, null);
            T.Equal("on?,suspend", string.Join(",", bl.Calls.ToArray()), "not known counts as on");
            w = new SbcFakeWriter();
            T.Check(SecureBootCertService.Start(src, w, null, null).Started, "no BitLocker helper: started");
        }

        public static void TestStartStopsWhenBitLockerCannotBeSuspended()
        {
            SbcFakeSource src = SbcFakeSource.FromFixture("not-started.txt");
            SbcFakeWriter w = new SbcFakeWriter();
            SbcFakeBitLocker bl = new SbcFakeBitLocker();
            bl.SuspendError = "error code 0x80070005";
            SecureBootStartOutcome o = SecureBootCertService.Start(src, w, bl, null);
            T.Check(!o.Started, "not started");
            T.Equal(0, w.Calls.Count, "nothing written");
            T.Check(o.Text.Contains("BitLocker could not be suspended"), "plain words: " + o.Text);
        }

        public static void TestStartTurnsBitLockerBackOnWhenTheWriteFails()
        {
            SbcFakeSource src = SbcFakeSource.FromFixture("not-started.txt");
            SbcFakeWriter w = new SbcFakeWriter();
            w.SetError = "AvailableUpdates could not be set: access denied";
            SbcFakeBitLocker bl = new SbcFakeBitLocker();
            SecureBootStartOutcome o = SecureBootCertService.Start(src, w, bl, null);
            T.Check(!o.Started, "not started");
            T.Equal("on?,suspend,resume", string.Join(",", bl.Calls.ToArray()), "protection on again");
            T.Equal("set", string.Join(",", w.Calls.ToArray()), "the task is not started");
            T.Check(o.Text.Contains("access denied"), "reason");
        }

        public static void TestStartWhenOnlyTheTaskFails()
        {
            SbcFakeSource src = SbcFakeSource.FromFixture("not-started.txt");
            SbcFakeWriter w = new SbcFakeWriter();
            w.TaskError = "The task Secure-Boot-Update could not be started (exit code 1).";
            SecureBootStartOutcome o = SecureBootCertService.Start(src, w, new SbcFakeBitLocker(), null);
            T.Check(o.Started, "the value is set, Windows runs the task itself");
            T.Check(o.Text.Contains("exit code 1") && o.Text.Contains("within a few hours"), "said: " + o.Text);
        }

        public static void TestStartNeverTouchesManagedOrOptedOutPcs()
        {
            foreach (string f in new string[] { "not-started-policy.txt", "not-started-optout.txt", "start-5944.txt", "stuck-4004.txt", "updated.txt", "error.txt", "task-missing.txt" })
            {
                SbcFakeWriter w = new SbcFakeWriter();
                SbcFakeBitLocker bl = new SbcFakeBitLocker();
                SecureBootStartOutcome o = SecureBootCertService.Start(SbcFakeSource.FromFixture(f), w, bl, null);
                T.Check(!o.Started && w.Calls.Count == 0 && bl.Calls.Count == 0, f + ": nothing written, BitLocker untouched");
            }
            SbcFakeSource notAdmin = SbcFakeSource.FromFixture("not-started.txt");
            notAdmin.Admin = false;
            SbcFakeWriter w2 = new SbcFakeWriter();
            T.Check(!SecureBootCertService.Start(notAdmin, w2, new SbcFakeBitLocker(), null).Started && w2.Calls.Count == 0, "not an administrator");
        }

        public static void TestStartSaysNothingForPcsThatDoNotWait()
        {
            SecureBootStartOutcome o = SecureBootCertService.Start(SbcFakeSource.FromFixture("updated.txt"), new SbcFakeWriter(), new SbcFakeBitLocker(), null);
            T.Check(o.Text == null, "updated: no line in the log");
            o = SecureBootCertService.Start(SbcFakeSource.FromFixture("not-started-policy.txt"), new SbcFakeWriter(), new SbcFakeBitLocker(), null);
            T.Check(o.Text != null && o.Text.Contains("Intune or a group policy"), "a PC that waits and is blocked says why: " + o.Text);
        }

        // ---------- the policies ----------

        public static void TestPolicyGetters()
        {
            Func<string, object> oldSrc = Policy.Source, oldSmart = Policy.SmartSource;
            try
            {
                Policy.Source = delegate (string n) { return null; };
                Policy.SmartSource = delegate (string n) { return null; };
                T.Check(Policy.SecureBootCertCheck, "check: default on");
                T.Check(!Policy.SecureBootCertUpdate, "update: default off");
                Policy.Source = delegate (string n) { return n == "SecureBootCertCheck" ? (object)0 : null; };
                Policy.SmartSource = delegate (string n) { return n == "SecureBootCertUpdate" ? (object)1 : null; };
                T.Check(!Policy.SecureBootCertCheck, "check: 0 turns it off");
                T.Check(Policy.SecureBootCertUpdate, "update: 1 turns it on");
                Policy.Source = delegate (string n) { return n == "SecureBootCertCheck" ? (object)1 : null; };
                Policy.SmartSource = delegate (string n) { return n == "SecureBootCertUpdate" ? (object)0 : null; };
                T.Check(Policy.SecureBootCertCheck && !Policy.SecureBootCertUpdate, "explicit values");
                Policy.SmartSource = delegate (string n) { return n == "SecureBootCertUpdate" ? (object)"yes" : null; };
                T.Check(!Policy.SecureBootCertUpdate, "text is not on");
                T.Equal("SecureBootCertCheck", Policy.SecureBootCertCheckName, "name of the check");
                T.Equal("SecureBootCertUpdate", Policy.SecureBootCertUpdateName, "name of the update");
            }
            finally { Policy.Source = oldSrc; Policy.SmartSource = oldSmart; }
        }

        public static void TestStartForAgentFollowsThePolicy()
        {
            Func<string, object> oldSrc = Policy.Source, oldSmart = Policy.SmartSource;
            Func<ISecureBootCertSource> oldS = SecureBootCertService.SourceFactory;
            Func<ISecureBootCertWriter> oldW = SecureBootCertService.WriterFactory;
            Func<IBiosBitLocker> oldB = BiosSettingsService.BitLockerFactory;
            try
            {
                SbcFakeWriter w = new SbcFakeWriter();
                SecureBootCertService.SourceFactory = delegate { return SbcFakeSource.FromFixture("not-started.txt"); };
                SecureBootCertService.WriterFactory = delegate { return w; };
                BiosSettingsService.BitLockerFactory = delegate { return new SbcFakeBitLocker(); };
                Policy.Source = delegate (string n) { return null; };
                Policy.SmartSource = delegate (string n) { return null; };
                T.Check(SecureBootCertService.StartForAgent(null, null) == null && w.Calls.Count == 0, "policy off (default): nothing");
                Policy.SmartSource = delegate (string n) { return n == "SecureBootCertUpdate" ? (object)1 : null; };
                Policy.Source = delegate (string n) { return n == "ReadOnly" ? (object)1 : null; };
                T.Check(SecureBootCertService.StartForAgent(null, null) == null && w.Calls.Count == 0, "read only: nothing");
                Policy.Source = delegate (string n) { return null; };
                string t = SecureBootCertService.StartForAgent(null, null);
                T.Check(t != null && t.Contains("update started") && w.Calls.Count == 2, "policy on: started");
            }
            finally
            {
                Policy.Source = oldSrc; Policy.SmartSource = oldSmart;
                SecureBootCertService.SourceFactory = oldS; SecureBootCertService.WriterFactory = oldW; BiosSettingsService.BitLockerFactory = oldB;
            }
        }

        public static void TestAgentInfoFollowsTheCheckPolicy()
        {
            Func<string, object> oldSrc = Policy.Source;
            Func<ISecureBootCertSource> oldS = SecureBootCertService.SourceFactory;
            try
            {
                SecureBootCertService.SourceFactory = delegate { return SbcFakeSource.FromFixture("stuck-4004.txt"); };
                Policy.Source = delegate (string n) { return null; };
                SmartSecureBootInfo i = SecureBootCertService.AgentInfo(null);
                T.Equal("bios", i.Code, "code");
                T.Check(i.NeedsBios, "needs BIOS");
                Policy.Source = delegate (string n) { return n == "SecureBootCertCheck" ? (object)0 : null; };
                T.Check(SecureBootCertService.AgentInfo(null) == null, "check off: nothing");
                Policy.Source = delegate (string n) { return null; };
                SecureBootCertService.SourceFactory = delegate { return SbcFakeSource.FromFixture("updated.txt"); };
                i = SecureBootCertService.AgentInfo(null);
                T.Check(i.Code == "upd" && !i.NeedsBios, "updated");
            }
            finally { Policy.Source = oldSrc; SecureBootCertService.SourceFactory = oldS; }
        }

        // ---------- the AvailableBios of a scan ----------

        public static void TestAvailableBiosOfAScan()
        {
            ScanResult scan = new ScanResult();
            scan.Findings.Add(SmartTestKit.F(UpdateKind.Driver, "D1", "Driver", null, Severity.Recommended));
            UpdateFinding b = SmartTestKit.F(UpdateKind.Bios, "B1", "BIOS", null, Severity.Recommended);
            b.Update.Version = "1.18.0";
            scan.Findings.Add(b);
            T.Equal("1.18.0", SecureBootCertService.AvailableBios(scan), "the Available BIOS");
            b.State = UpdateState.UpToDate;
            T.Check(SecureBootCertService.AvailableBios(scan) == null, "an installed BIOS is not offered");
            T.Check(SecureBootCertService.AvailableBios(null) == null, "no scan");
        }

        public static void TestAvailableBiosFollowsThePolicyOfBios()
        {
            Func<string, object> old = Policy.Source;
            try
            {
                ScanResult scan = new ScanResult();
                UpdateFinding b = SmartTestKit.F(UpdateKind.Bios, "B1", "BIOS", null, Severity.Recommended);
                b.Update.Version = "1.18.0";
                scan.Findings.Add(b);
                Policy.Source = delegate (string n) { return n == "DisableBiosUpdates" ? (object)1 : null; };
                T.Check(SecureBootCertService.AvailableBios(scan) == null, "BIOS updates are off: no BIOS to name");
            }
            finally { Policy.Source = old; }
        }
    }
}
