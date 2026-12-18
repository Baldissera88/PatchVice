namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Text;

    // The version card of the start page: when PatchVice checks, what the card says, how it was installed, the notes as they are shown.
    public static class VersionTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

        static VersionFacts Facts()
        {
            VersionFacts f = new VersionFacts();
            f.AppName = "PatchVice";
            f.Installed = "1.2.4";
            f.Folder = @"C:\Program Files\PatchVice";
            f.InstallKind = VersionInstallKind.Msi;
            f.LastTriedUtc = Now;
            return f;
        }

        public static void TestSchedule()
        {
            DateTime now = Now;
            T.Check(VersionCheckSchedule.DueOnOpen(true, true, false, null, now), "schedule: never checked is due");
            T.Check(!VersionCheckSchedule.DueOnOpen(true, true, false, now.AddHours(-3).AddMinutes(-59), now), "schedule: 3 h 59 min ago is not due");
            T.Check(VersionCheckSchedule.DueOnOpen(true, true, false, now.AddHours(-4), now), "schedule: 4 hours ago is due");
            T.Check(VersionCheckSchedule.DueOnOpen(true, true, false, now.AddDays(-2), now), "schedule: two days ago is due");
            T.Check(VersionCheckSchedule.DueOnOpen(true, true, false, now.AddHours(2), now), "schedule: a clock set back is due");
            T.Check(!VersionCheckSchedule.DueOnOpen(true, false, false, null, now), "schedule: the setting off means no check");
            T.Check(!VersionCheckSchedule.DueOnOpen(true, true, true, null, now), "schedule: the policy off means no check");
            T.Check(!VersionCheckSchedule.DueOnOpen(true, false, true, now.AddDays(-9), now), "schedule: policy and setting off");
            T.Check(!VersionCheckSchedule.DueOnOpen(false, true, false, null, now), "schedule: a command line mode never checks");
            T.Check(!VersionCheckSchedule.DueOnOpen(false, true, false, now.AddDays(-9), now), "schedule: a command line mode never checks, however old the last check");
            T.Equal(TimeSpan.FromHours(4), VersionCheckSchedule.MinGap, "schedule: the gap is 4 hours");
        }

        public static void TestStatusText()
        {
            VersionFacts f = Facts();
            f.Outcome = "ok";
            f.Latest = "1.2.4";
            VersionStatus s = VersionStatus.Build(f);
            T.Equal(VersionKind.UpToDate, s.Kind, "status: same version is up to date");
            T.Equal("Up to date", s.StatusText, "status: up to date text");
            T.Equal(null, s.ButtonText, "status: no button when up to date");

            f.Latest = "1.3.0";
            f.LatestIsNewer = true;
            f.Notes = "- A new thing";
            s = VersionStatus.Build(f);
            T.Equal(VersionKind.Available, s.Kind, "status: newer version is available");
            T.Equal("PatchVice 1.3.0 is available", s.StatusText, "status: available text");
            T.Equal("Update", s.ButtonText, "status: Update button");
            T.Check(s.Notes.Contains("A new thing"), "status: notes kept");
            f.CanUpdate = false;
            T.Equal("Release page", VersionStatus.Build(f).ButtonText, "status: no files means the release page");
            f.CanUpdate = true;

            f.Outcome = "failed";
            s = VersionStatus.Build(f);
            T.Equal(VersionKind.CouldNotCheck, s.Kind, "status: a failed check");
            T.Equal("Could not check for updates (no connection or GitHub not reachable)", s.StatusText, "status: could not check text");
            T.Equal("Try again", s.ButtonText, "status: Try again button");
            T.Equal("", s.Notes, "status: no notes when the check failed");

            f.PolicyOff = true;
            s = VersionStatus.Build(f);
            T.Equal(VersionKind.OffByPolicy, s.Kind, "status: policy off wins over everything");
            T.Equal("Update check is turned off by your administrator", s.StatusText, "status: policy off text");
            T.Equal(null, s.ButtonText, "status: no button when the policy is on");
            T.Check(s.Spoken(Now).IndexOf("Last checked", StringComparison.Ordinal) < 0, "status: policy off does not claim a check");
            f.PolicyOff = false;

            f = Facts();
            f.LastTriedUtc = null;
            T.Equal("Not checked yet", VersionStatus.Build(f).StatusText, "status: nothing yet");
            f.SettingOn = false;
            s = VersionStatus.Build(f);
            T.Equal(VersionKind.OffInSettings, s.Kind, "status: setting off and no check");
            T.Check(s.StatusText.Contains("Settings") && s.ButtonText == "Check now", "status: setting off says so and offers Check now");
            f.Checking = true;
            T.Equal(VersionKind.Checking, VersionStatus.Build(f).Kind, "status: checking");
            f.Checking = false;
            f.BlockedReason = "No update check in Windows PE.";
            s = VersionStatus.Build(f);
            T.Check(s.Kind == VersionKind.Blocked && s.StatusText == "No update check in Windows PE.", "status: the device may not check");

            f = Facts();
            f.Outcome = "ok";
            f.Latest = "1.0.0";
            f.LatestIsNewer = false;
            T.Equal(VersionKind.UpToDate, VersionStatus.Build(f).Kind, "status: an older release is not an update");
            T.Equal("PatchVice 1.2.4", VersionStatus.Build(f).Title, "status: title");
        }

        public static void TestTextLines()
        {
            VersionStatus s = VersionStatus.Build(Facts());
            T.Equal(@"Installed with the MSI in C:\Program Files\PatchVice", s.InstallText, "text: MSI install");
            VersionFacts f = Facts();
            f.InstallKind = VersionInstallKind.Portable;
            f.Folder = @"D:\Tools\PatchVice";
            T.Equal(@"Portable, running from D:\Tools\PatchVice", VersionStatus.Build(f).InstallText, "text: portable");
            DateTime local = new DateTime(2026, 12, 17, 8, 59, 0);
            T.Equal("today at 08:59", VersionStatus.When(local, local.AddHours(1)), "text: today");
            T.Equal("yesterday at 08:59", VersionStatus.When(local, local.AddDays(1)), "text: yesterday");
            T.Equal("17 December 2026 at 08:59", VersionStatus.When(local, local.AddDays(7)), "text: older date");
            f.LastTriedUtc = null;
            T.Equal("Not checked for updates yet", VersionStatus.Build(f).LastCheckedText(local), "text: never checked");
            f.LastTriedUtc = DateTime.UtcNow;
            T.Check(VersionStatus.Build(f).LastCheckedText(DateTime.Now).StartsWith("Last checked for updates: today at ", StringComparison.Ordinal), "text: last checked line");
        }

        public static void TestInstallKind()
        {
            string pf = @"C:\Program Files", pf86 = @"C:\Program Files (x86)";
            T.Equal(VersionInstallKind.Msi, VersionInstall.Detect(@"C:\Program Files\PatchVice\", @"C:\Program Files\PatchVice", pf, pf86), "install: registry InstallDir is this folder");
            T.Equal(VersionInstallKind.Msi, VersionInstall.Detect(@"c:\program files\patchvice", @"C:\Program Files\PatchVice\", pf, pf86), "install: case and slash do not matter");
            T.Equal(VersionInstallKind.Portable, VersionInstall.Detect(@"C:\Program Files\PatchVice", @"D:\Tools\PatchVice", pf, pf86), "install: an MSI install elsewhere, this copy is portable");
            T.Equal(VersionInstallKind.Portable, VersionInstall.Detect(null, @"D:\Tools\PatchVice", pf, pf86), "install: no key and a tools folder is portable");
            T.Equal(VersionInstallKind.Msi, VersionInstall.Detect(null, @"C:\Program Files\PatchVice", pf, pf86), "install: no key but Program Files is the MSI");
            T.Equal(VersionInstallKind.Portable, VersionInstall.Detect(null, @"C:\Program Files Tools\PatchVice", pf, pf86), "install: a folder that only starts like Program Files");
            T.Equal(VersionInstallKind.Portable, VersionInstall.Detect(null, @"C:\Users\x\Downloads", null), "install: no Program Files given");
        }

        public static void TestNotes()
        {
            string raw = "## PatchVice 1.3.0\r\n\r\n| a | b |\r\n|---|---|\r\n- **Signed**: files are [signed](https://example.org/x) now.\r\n* Second `item` <b>bold</b> https://evil.example/x?y=1\r\n\r\n---\r\nPlain line";
            string n = VersionNotes.Short(raw);
            T.Check(n.Contains("\u2022 Signed: files are signed now."), "notes: markdown and links become text: " + n);
            T.Check(n.Contains("\u2022 Second item bold"), "notes: code marks and tags go");
            T.Check(n.IndexOf("http", StringComparison.Ordinal) < 0 && n.IndexOf('<') < 0 && n.IndexOf('|') < 0 && n.IndexOf('#') < 0 && n.IndexOf('`') < 0, "notes: no address, tag, table or heading mark");
            T.Check(n.IndexOf('\r') < 0, "notes: no carriage return");

            string bad = "Fine\u0000\u0007 text\u202E gnirts\u200B here\u001B[31m";
            string c = VersionNotes.Short(bad);
            bool control = false;
            foreach (char ch in c) if (char.IsControl(ch) && ch != '\n') control = true;
            T.Check(!control && c.IndexOf('\u202E') < 0 && c.IndexOf('\u200B') < 0, "notes: control and direction characters are removed");

            StringBuilder big = new StringBuilder();
            for (int i = 0; i < 400; i++) big.Append("- Line ").Append(i).Append(" with some words that make it longer\n");
            string capped = VersionNotes.Short(big.ToString());
            T.Check(capped.Length <= VersionNotes.MaxChars + 4, "notes: length cap, got " + capped.Length);
            int lines = capped.Split('\n').Length;
            T.Check(lines <= VersionNotes.MaxLines + 1 && capped.EndsWith("\u2026", StringComparison.Ordinal), "notes: line cap with an ellipsis, " + lines + " lines");
            string oneLong = VersionNotes.Short(new string('x', 5000));
            T.Check(oneLong.Length <= VersionNotes.MaxChars && oneLong.EndsWith("\u2026", StringComparison.Ordinal), "notes: one huge line is cut");
            T.Equal("", VersionNotes.Short(null), "notes: null is empty");
            T.Equal("", VersionNotes.Short(new string('A', 3) == "AAA" ? "\n\n   \n" : ""), "notes: blank is empty");
            T.Check(VersionNotes.Short(new string('y', 3000000)).Length <= VersionNotes.MaxChars, "notes: a huge text is cut at once");
        }

        sealed class Mem : IDisposable
        {
            public readonly Dictionary<string, string> Data = new Dictionary<string, string>();
            readonly Func<string, string> oldRead = VersionGlue.Read;
            readonly Action<string, string> oldWrite = VersionGlue.Write;
            readonly Func<string> gate = Updates.Gate;
            readonly Func<string, string> fetch = Updates.Fetch;
            readonly Func<string, object> policy = Policy.Source;
            readonly bool ro = Settings.ReadOnly;

            public Mem()
            {
                Settings.ReadOnly = true;
                VersionGlue.Read = delegate (string n) { string v; return Data.TryGetValue(n, out v) ? v : null; };
                VersionGlue.Write = delegate (string n, string v) { if (v == null) Data.Remove(n); else Data[n] = v; };
                Updates.Gate = delegate { return null; };
                VersionGlue.Demo = null;
            }

            public void Dispose()
            {
                VersionGlue.Read = oldRead;
                VersionGlue.Write = oldWrite;
                Updates.Gate = gate;
                Updates.Fetch = fetch;
                Policy.Source = policy;
                Settings.ReadOnly = ro;
                VersionGlue.Demo = null;
            }
        }

        public static void TestCheckRecordsAnswer()
        {
            using (Mem m = new Mem())
            {
                Policy.Source = delegate (string n) { return null; };
                int calls = 0;
                string json = "{\"tag_name\":\"v99.0.0\",\"prerelease\":false,\"assets\":[{\"browser_download_url\":\"https://github.com/Baldissera88/PatchVice/releases/download/v99.0.0/SHA256SUMS.txt\"}],\"body\":\"- **Fast** release\\n\\nSee https://example.org\"}";
                Updates.Fetch = delegate { calls++; return json; };
                UpdateInfo r = Updates.Check();
                T.Check(r.Error == null && r.Newer && calls == 1, "check: asked GitHub once");
                T.Equal("ok", m.Data[VersionGlue.OutcomeKey], "check: outcome ok remembered");
                T.Equal("99.0.0", m.Data[VersionGlue.LatestKey], "check: latest remembered");
                T.Check(m.Data[VersionGlue.NotesKey].Contains("Fast release") && m.Data[VersionGlue.NotesKey].IndexOf("http", StringComparison.Ordinal) < 0, "check: short notes remembered, no address");
                T.Check(VersionGlue.LastTriedUtc.HasValue && (DateTime.UtcNow - VersionGlue.LastTriedUtc.Value).TotalMinutes < 1, "check: time remembered");
                T.Check(!VersionGlue.DueOnOpen(true), "check: a second open right after does not ask again");
                T.Check(!VersionGlue.DueOnOpen(false), "check: command line never asks");
                UpdateInfo mem = VersionGlue.Remembered();
                T.Check(mem != null && mem.Newer && mem.FromMemory && mem.Latest == "99.0.0" && !mem.CanInstallWith(true), "check: what was found is shown again without asking, but cannot install without the files");
                VersionStatus s = VersionStatus.Build(VersionGlue.Facts());
                T.Check(s.Kind == VersionKind.Available && s.StatusText == "PatchVice 99.0.0 is available", "check: the card says the update is available");

                m.Data[VersionGlue.TriedKey] = DateTime.UtcNow.AddHours(-5).Ticks.ToString();
                T.Check(VersionGlue.DueOnOpen(true), "check: five hours later it asks again");
                m.Data["UpdateCheck"] = "0";
                T.Check(!VersionGlue.DueOnOpen(true), "check: setting off, no check");
                m.Data.Remove("UpdateCheck");

                // no answer: could not check, and the Latest of before is not claimed as news
                calls = 0;
                Updates.Fetch = delegate { calls++; throw new System.Net.WebException("offline"); };
                UpdateInfo f = Updates.Check();
                T.Check(f.Error != null && calls == 1, "check: no network gives an error text, not an exception");
                T.Equal("failed", m.Data[VersionGlue.OutcomeKey], "check: failed remembered");
                T.Equal(VersionKind.CouldNotCheck, VersionStatus.Build(VersionGlue.Facts()).Kind, "check: no network is could-not-check");
                T.Equal(null, VersionGlue.Remembered(), "check: nothing is claimed after a failed check");

                Updates.Fetch = delegate { throw new System.Net.WebException("The remote server returned an error: (404) Not Found."); };
                f = Updates.Check();
                T.Check(f.Error != null && VersionStatus.Build(VersionGlue.Facts()).Kind == VersionKind.CouldNotCheck, "check: 404 is could-not-check, quietly");
                Updates.Fetch = delegate { throw new InvalidOperationException("boom"); };
                T.Check(Updates.Check().Error != null && VersionStatus.Build(VersionGlue.Facts()).Kind == VersionKind.CouldNotCheck, "check: any other failure is could-not-check");

                Updates.Fetch = delegate { return "{\"tag_name\":\"v1.0.0\",\"assets\":[]}"; };
                f = Updates.Check();
                T.Check(f.Error == null && !f.Newer && VersionStatus.Build(VersionGlue.Facts()).Kind == VersionKind.UpToDate, "check: an older release is up to date");
            }
        }

        public static void TestPolicyMakesNoCall()
        {
            using (Mem m = new Mem())
            {
                int calls = 0;
                Updates.Fetch = delegate { calls++; return "{\"tag_name\":\"v99.0.0\"}"; };
                Policy.Source = delegate (string n) { return n == PolicyNames.DisableUpdateCheck ? (object)1 : null; };
                UpdateInfo r = Updates.Check();
                T.Check(calls == 0 && r.Error != null, "policy: the check makes no network call");
                T.Check(!VersionGlue.DueOnOpen(true), "policy: not due on open");
                T.Check(m.Data.Count == 0, "policy: nothing is remembered");
                VersionStatus s = VersionStatus.Build(VersionGlue.Facts());
                T.Equal(VersionKind.OffByPolicy, s.Kind, "policy: the card says it is off");
                T.Check(!Updates.Enabled, "policy: the updater is off");
            }
        }

        public static void TestDefaultGateBlocksWithoutWindow()
        {
            Func<string> gate = Updates.Gate;
            Func<string, string> fetch = Updates.Fetch;
            try
            {
                Updates.Gate = delegate { return UpdateGate.NoWindow; };
                int calls = 0;
                Updates.Fetch = delegate { calls++; return null; };
                T.Check(Updates.Check().Error == UpdateGate.NoWindow && calls == 0, "gate: a command line run never asks GitHub");
            }
            finally { Updates.Gate = gate; Updates.Fetch = fetch; }
        }

        public static void TestCardAndHome()
        {
            if (Type.GetType("Mono.Runtime") != null && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))) { T.Skip("VersionTests card: no display"); return; }
            if (Fonts.Ui == null) Fonts.Init();
            using (Mem m = new Mem())
            {
                string[] states = { "version-uptodate", "version-available", "version-offline", "version-off" };
                VersionKind[] kinds = { VersionKind.UpToDate, VersionKind.Available, VersionKind.CouldNotCheck, VersionKind.OffByPolicy };
                for (int i = 0; i < states.Length; i++)
                {
                    VersionBar bar = new VersionBar();
                    VersionStatus s = VersionGlue.DemoState(states[i]);
                    T.Equal(kinds[i], s.Kind, "bar: demo " + states[i]);
                    VersionGlue.Demo = s;
                    bar.Show(s);
                    bool want = states[i] == "version-available";
                    T.Check(bar.Visible == want, "bar: only shown when an update is ready, " + states[i]);
                    T.Check(VersionBar.Wanted(s) == want, "bar: Wanted follows the state, " + states[i]);
                    if (want)
                    {
                        T.Equal(s.AppName + " " + s.Latest + " is ready", bar.Message, "bar: the words");
                        T.Check(bar.Measure(900) >= Dpi.S(46) && bar.Measure(500) > bar.Measure(900), "bar: slim at 900, taller when narrow");
                        T.Check(bar.Button.Text == "Update" && bar.WhatsNewButton.Visible, "bar: What's new and Update");
                        T.Check(!string.IsNullOrEmpty(bar.AccessibleName) && !string.IsNullOrEmpty(bar.Button.AccessibleName) && !string.IsNullOrEmpty(bar.WhatsNewButton.AccessibleName), "bar: names for a screen reader");
                    }
                    else T.Equal(0, bar.Measure(900), "bar: no height when nothing is ready, " + states[i]);
                    int[] tones = { Chips.Good, Chips.Accent, Chips.Warn, Chips.Neutral };
                    T.Equal(tones[i], VersionChip.Tone(s), "chip: tone, " + states[i]);
                    T.Equal(s.Installed, VersionChip.Text(s), "chip: the installed version, " + states[i]);
                    bar.Dispose();
                }
                VersionStatus rs = new VersionStatus();
                rs.AppName = "PatchVice"; rs.Installed = "1.4.1"; rs.Kind = VersionKind.RestartNeeded; rs.RestartTo = "1.4.2";
                VersionBar rb = new VersionBar();
                rb.Show(rs);
                T.Check(rb.Visible && rb.Button.Text == "Restart PatchVice" && !rb.WhatsNewButton.Visible, "bar: restart shows one button");
                rb.Dispose();
                VersionGlue.Demo = null;
                DemoMode.Force = true;
                try
                {
                    HomePage h = new HomePage();
                    h.Activate(null, null);
                    ShotRequest req = new ShotRequest();
                    req.Select = "version-offline";
                    h.Shot(req);
                    T.Equal(VersionKind.CouldNotCheck, VersionGlue.Current().Kind, "home: --select version-offline");
                    req.Select = null;
                    h.Shot(req);
                    T.Equal(VersionKind.Available, VersionGlue.Current().Kind, "home: the shot shows an update by default");
                    h.Dispose();
                }
                finally { DemoMode.Force = null; }
            }
        }
    }
}
