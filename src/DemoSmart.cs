namespace PatchVice
{
    using System;
    using System.Collections.Generic;

    // Made-up Smart updates data for --demo and --shot: a status with an item for every reason, a pending restart with a deadline
    // and one health finding. Dates are relative to the "now" that is given, so the picture is always current.
    public static class DemoSmart
    {
        public static SmartSettings Settings()
        {
            SmartSettings s = new SmartSettings();
            s.Enabled = true;
            s.Ring = Ring.Early;
            s.Schedule = RestartSchedule.Weekly;
            s.RestartDay = DayOfWeek.Wednesday;
            s.MonthlyWeek = 2;
            s.RestartWindowStartMinutes = 17 * 60;
            s.RestartDeadlineHours = 48;
            s.DeadlineGraceHours = SmartSettingsReader.DefaultGraceHours;
            s.IncludeOptional = false;
            s.AllowBios = true;
            s.HealthCheck = true;
            return s;
        }

        // 1.5.1: made-up policy values for the picture of the read only settings. The address holds a made-up secret, which is never shown.
        public static Dictionary<string, object> PolicyValues()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["SmartMode"] = "On";
            d["Ring"] = "Early";
            d["RestartSchedule"] = "Weekly";
            d["RestartDay"] = "Wednesday";
            d["RestartWindowStart"] = "17:00";
            d["RestartDeadlineHours"] = 48;
            d["AllowBios"] = 1;
            d["IncludeOptional"] = 0;
            d["StatusDrop"] = "https://contoso.example/reports?sv=1&sig=made-up";
            return d;
        }

        // The next day (today or later) that is the given weekday, at the time.
        public static DateTime NextWeekday(DateTime now, DayOfWeek day, int minutes)
        {
            DateTime d = now.Date;
            while (d.DayOfWeek != day) d = d.AddDays(1);
            DateTime t = d.AddMinutes(minutes);
            return t <= now ? t.AddDays(7) : t;
        }

        static PlannedUpdate Item(string id, string title, UpdateKind kind, WaitReason reason, DateTime? notBefore, string text, bool restart, bool disruptive, DateTime now)
        {
            PlannedUpdate p = new PlannedUpdate();
            CatalogUpdate u = new CatalogUpdate();
            u.Vendor = DemoMode.Vendor;
            u.Id = id;
            u.Title = title;
            u.Kind = kind;
            u.Version = "1.0";
            // 1.5.1: each update has its own release date, as in a real catalog.
            int n = int.Parse(id.Substring(2), System.Globalization.CultureInfo.InvariantCulture);
            u.ReleaseDate = now.Date.AddDays(n == 1 ? -1 : -5 - n * 3);
            p.Finding = new UpdateFinding();
            p.Finding.Update = u;
            p.Finding.State = UpdateState.Available;
            p.Action = reason == WaitReason.None ? SmartAction.InstallNow : SmartAction.Wait;
            p.Reason = reason;
            p.NotBefore = notBefore;
            p.Text = text;
            p.NeedsRestart = restart;
            p.Disruptive = disruptive;
            return p;
        }

        public static SmartStatus Status(DateTime now)
        {
            SmartStatus st = new SmartStatus();
            DateTime window = NextWeekday(now, DayOfWeek.Wednesday, 17 * 60);
            st.WrittenAt = now.AddMinutes(-20);
            st.Enabled = true;
            st.Ring = Ring.Early;
            st.Summary = "3 updates were installed. A restart finishes 2 of them.";
            st.Installed = 3;
            st.NextWindowStart = window;
            st.RestartDeadline = now.AddHours(31);
            st.Notice = NoticeLevel.RestartNeeded;
            st.NoticeText = "2 updates are installed and finish with a restart. Please restart when it suits you.";
            string win = " on " + SmartText.Day(window, now);
            st.Items.Add(Item("sp1", "Intel Graphics driver 31.0.101.5186", UpdateKind.Driver, WaitReason.RingWait, now.Date.AddDays(2), "Waits until " + SmartText.Day(now.Date.AddDays(2), now) + " (Early ring: 3 days after the release on " + now.Date.AddDays(-1).ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture) + ").", false, true, now));
            st.Items.Add(Item("sp2", "System BIOS 1.21.0", UpdateKind.Bios, WaitReason.RestartWindow, window, "Waits for the restart window" + win + " at " + SmartText.Clock(window) + ".", true, false, now));
            st.Items.Add(Item("sp3", "Thunderbolt dock firmware 1.0.32", UpdateKind.Dock, WaitReason.Disruptive, window, "Can interrupt your work, so it waits until the PC is locked, signed out or idle for 15 minutes, or until the restart window" + win + ".", false, true, now));
            st.Items.Add(Item("sp4", "Intel Wi-Fi 6E AX211 driver 23.60", UpdateKind.Driver, WaitReason.UserBusy, null, "Waits because you are busy (in a call). Tries again later.", false, true, now));
            st.Items.Add(Item("sp5", "Intel Management Engine firmware", UpdateKind.Firmware, WaitReason.Power, null, "Waits for AC power. BIOS and firmware are never installed on battery.", true, false, now));
            st.Items.Add(Item("sp6", "Command Update 5.4 (310 MB)", UpdateKind.Software, WaitReason.Metered, null, "Waits for a connection that is not metered (310 MB).", false, false, now));
            st.Items.Add(Item("sp7", "Realtek audio driver 6.0.9", UpdateKind.Driver, WaitReason.Held, null, "Your administrator holds this update on all PCs.", false, true, now));
            st.Items.Add(Item("sp8", "Touchpad driver 19.5.2", UpdateKind.Driver, WaitReason.Optional, null, "Optional updates are not installed by Smart updates.", false, false, now));
            st.Items.Add(Item("sp9", "Dell Optimizer 4.1", UpdateKind.Software, WaitReason.KindNotIncluded, null, "This kind of update is not part of Smart updates.", false, false, now));
            st.Items.Add(Item("sp10", "Storage controller driver 19.5.1", UpdateKind.Driver, WaitReason.RestartAlreadyPending, window, "Waits for the restart that is already needed. It goes in the next restart window" + win + ".", true, false, now));
            st.Items.Add(Item("sp11", "SD card reader driver 10.0.22", UpdateKind.Driver, WaitReason.NotSure, null, "PatchVice is not sure this update fits this PC, so it waits for you to decide on the Updates page.", false, false, now));
            st.Items.Add(Item("sp12", "Chipset driver 10.1.19", UpdateKind.Driver, WaitReason.Failed, now.AddDays(1), "Failed 1 time. Tries again tomorrow.", false, false, now));
            st.Items.Add(Item("sp13", "Fingerprint reader driver 6.2.1", UpdateKind.Driver, WaitReason.NeedsApproval, null, ApprovalMerge.WaitText, false, false, now)); // 1.5 (A)
            st.Conflicts = Conflicts();
            st.Waiting = st.Items.Count - 3;
            st.Held = 1;
            HealthFinding h = new HealthFinding();
            h.CheckedAt = now.AddHours(-3);
            h.Device = new ProblemDevice();
            h.Device.Name = "Intel(R) Ethernet Connection I219-LM";
            h.Device.Code = 43;
            h.Update = new TouchedUpdate();
            h.Update.Vendor = DemoMode.Vendor;
            h.Update.Id = "sp40";
            h.Update.Title = "Intel Ethernet driver 12.19.2.45";
            h.Update.InstalledAt = now.AddDays(-1);
            h.Text = "After the restart, Intel(R) Ethernet Connection I219-LM has a problem (code 43). Intel Ethernet driver 12.19.2.45 was installed for it, so it is held on this PC.";
            st.Health.Add(h);
            return st;
        }

        // Other update tools on the demo PC: Windows Update drivers and the vendor's own tool.
        public static List<UpdateSourceConflict> Conflicts()
        {
            List<UpdateSourceConflict> l = new List<UpdateSourceConflict>();
            UpdateSourceConflict a = new UpdateSourceConflict();
            a.Source = SmartConflicts.WindowsUpdateDrivers;
            a.Text = "Windows Update also installs drivers on this PC.";
            a.Fix = "Turn on 'Do not include drivers with Windows quality updates' (Intune: Settings catalog > Windows Update for Business; Group Policy: Windows Update > Manage updates offered from Windows Update), or use a driver update policy with manual approval and approve nothing.";
            a.Evidence = "registry HKLM\\SOFTWARE\\Policies\\Microsoft\\Windows\\WindowsUpdate\\ExcludeWUDriversInQualityUpdate is not set to 1";
            l.Add(a);
            UpdateSourceConflict b = new UpdateSourceConflict();
            b.Source = SmartConflicts.DellCommandUpdate;
            b.Text = "Dell Command | Update also installs updates on a schedule.";
            b.Fix = "Set its update setting to 'Manual updates' (dcu-cli /configure -scheduleManual), or by its ADMX policy.";
            b.Evidence = "registry HKLM\\SOFTWARE\\Dell\\UpdateService\\Clients\\CommandUpdate\\Preferences\\Settings\\Schedule\\ScheduleMode = Weekly; installed: Dell Command | Update 5.4";
            l.Add(b);
            return l;
        }

        public static List<HistoryEntry> History(DateTime now)
        {
            List<HistoryEntry> l = new List<HistoryEntry>();
            l.Add(Entry(now.AddHours(-20), "Intel Ethernet driver 12.19.2.45", "Driver", "SuccessReboot"));
            l.Add(Entry(now.AddHours(-20), "Dell Command Update 5.3", "Software", "Success"));
            l.Add(Entry(now.AddDays(-2), "Intel Bluetooth driver 23.60.0", "Driver", "Success"));
            l.Add(Entry(now.AddDays(-3), "Realtek card reader driver 10.0.22", "Driver", "Failed"));
            l.Add(Entry(now.AddDays(-12), "Intel Chipset driver 10.1.18", "Driver", "Success"));
            return l;
        }

        static HistoryEntry Entry(DateTime t, string title, string kind, string result)
        {
            HistoryEntry e = new HistoryEntry();
            e.Time = t;
            e.Title = title;
            e.Kind = kind;
            e.Result = result;
            e.Vendor = Vendors.Name(DemoMode.Vendor);
            return e;
        }

        // For the screenshots of the notice: the made-up status as the notice of one kind.
        public static NoticeModel Notice(string kind, DateTime now)
        {
            SmartStatus st = Status(now);
            NoticeModel m = new NoticeModel();
            m.Deadline = st.RestartDeadline;
            m.StatusWrittenAt = st.WrittenAt;
            if (kind == "countdown")
            {
                m.Level = NoticeLevel.Countdown;
                m.Ends = now.AddMinutes(12).AddSeconds(34);
                m.Title = "Your PC restarts at " + SmartNotifyText.Clock(m.Ends.Value);
                m.Text = "Save your work. Windows restarts to finish the updates.";
            }
            else if (kind == "info")
            {
                m.Level = NoticeLevel.Info;
                m.Title = "Updates installed";
                m.Text = SmartNotifyText.UpdatesInstalled(3);
                m.AutoHideSeconds = SmartNoticeRules.InfoSeconds;
            }
            else
            {
                m.Level = kind == "deadline" ? NoticeLevel.DeadlineSoon : NoticeLevel.RestartNeeded;
                m.Title = SmartNoticeRules.RestartTitle;
                m.Text = st.NoticeText;
                SmartNoticeRules.Offer(m, Settings(), now);
            }
            return m;
        }
    }
}
