namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Drawing;
    using System.IO;
    using System.Reflection;
    using System.Runtime.InteropServices;
    using System.Text;
    using System.Threading;
    using System.Windows.Forms;

    // Reads status.json. The store of the agent is used when it is in the build; otherwise the fields are read here, strictly.
    public static class SmartNotifyIo
    {
        public const int MaxStatusBytes = 2 * 1024 * 1024;

        public static SmartStatus LoadStatus(string path)
        {
            try
            {
                Type t = typeof(SmartNotifyIo).Assembly.GetType("PatchVice.SmartStateStore", false);
                MethodInfo m = t != null ? t.GetMethod("LoadStatus", new Type[] { typeof(string) }) : null;
                if (m != null) return m.Invoke(null, new object[] { path }) as SmartStatus;
            }
            catch (Exception) { }
            return Parse(path);
        }

        static SmartStatus Parse(string path)
        {
            try
            {
                FileInfo fi = new FileInfo(path);
                if (!fi.Exists || fi.Length > MaxStatusBytes) return null;
                bool complete;
                Dictionary<string, object> d = Json.Parse(File.ReadAllText(path, Encoding.UTF8), out complete) as Dictionary<string, object>;
                if (d == null || !complete) return null;
                SmartStatus s = new SmartStatus();
                DateTime? at = Time(Json.Get(d, "writtenAt"));
                if (!at.HasValue) return null;
                s.WrittenAt = at.Value;
                s.Enabled = Json.Get(d, "enabled") is bool && (bool)Json.Get(d, "enabled");
                s.Summary = Json.Get(d, "summary") as string;
                s.Installed = (int)(Json.Long(Json.Get(d, "installed")) ?? 0);
                s.Waiting = (int)(Json.Long(Json.Get(d, "waiting")) ?? 0);
                s.Held = (int)(Json.Long(Json.Get(d, "held")) ?? 0);
                s.NextWindowStart = Time(Json.Get(d, "nextWindowStart"));
                s.RestartDeadline = Time(Json.Get(d, "restartDeadline"));
                s.NoticeText = Json.Get(d, "noticeText") as string;
                s.CountdownEnds = Time(Json.Get(d, "countdownEnds"));
                string n = Json.Get(d, "notice") as string;
                try { if (n != null) s.Notice = (NoticeLevel)Enum.Parse(typeof(NoticeLevel), n, true); } catch (ArgumentException) { }
                SmartStatusExtra.SetOtherUsers(s, SmartStatusExtra.ReadOtherUsers(d));
                SmartStatusExtra.SetAgentVersion(s, SmartStatusExtra.ReadAgentVersion(d));
                SmartStatusExtra.ReadPause(s, d); // 1.6 (P)
                return s;
            }
            catch (Exception) { return null; }
        }

        static DateTime? Time(object v)
        {
            string s = v as string;
            DateTime t;
            if (s != null && DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out t))
                return t.Kind == DateTimeKind.Utc ? t.ToLocalTime() : t;
            return null;
        }
    }

    // PatchVice.exe /notify: the resident part in the user's session. A tray icon, the notices, the user's presence.
    public static class SmartNotify
    {
        public const string MutexName = @"Local\PatchVice.Notify";

        [DllImport("kernel32.dll")]
        static extern ulong GetTickCount64();

        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        // Returns the exit code.
        // From the installed PatchVice.exe this only makes a copy in %LocalAppData%\PatchVice\Run and starts it (so that an update can
        // replace the installed file while the notifier runs all day), then leaves. If the copy cannot be made, the notifier runs in place.
        public static int Run(string[] args)
        {
            NotifyArgs a = NotifyArgs.Parse(args);
            string running = AppInfo.RunningLocation;
            bool isCopy = ShadowRules.IsRunningCopy(running);
            string origin = null;
            bool elevated = ShadowSafety.IsElevated();
            if (isCopy)
            {
                // A copy in the user's folder never runs as administrator or SYSTEM.
                if (ShadowSafety.IsMisplacedElevatedCopy(elevated, running, ShadowSafety.AdminFolder)) return 0;
                // A copy that Windows started again after an update has no /fromshadow: the registry says where PatchVice is installed.
                origin = ShadowRules.ResolveOrigin(running, a.Origin, AppShadow.ProgramFilesFolders(), NotifyProbe.InstalledFromRegistry());
                if (origin != null) AppInfo.OriginOverride = origin;
            }
            else
            {
                if (!a.Handoff && NotifyMutexGate.IsRunning()) return 0;
                // Elevated (an administrator started /notify by hand, or an elevated updater): in place, no copy in the user's folder.
                if (ShadowSafety.NotifierMayCopy(elevated) && NotifyShadow.TryStartHere(running, a.Handoff)) return 0;
            }
            bool created;
            using (Mutex mutex = new Mutex(false, MutexName, out created))
            {
                bool owned = NotifyMutexGate.Acquire(delegate (int wait)
                {
                    try { return mutex.WaitOne(wait); }
                    catch (AbandonedMutexException) { return true; }
                }, a.Handoff);
                if (!owned) return 0;
                try { return Loop(origin, running); }
                finally { try { mutex.ReleaseMutex(); } catch (ApplicationException) { } }
            }
        }

        static DateTime? LastBoot()
        {
            try { return DateTime.Now - TimeSpan.FromMilliseconds(GetTickCount64()); }
            catch (Exception) { return null; }
        }

        static int Loop(string origin, string running)
        {
            try { SetProcessDPIAware(); } catch (Exception) { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) Dpi.Scale = Math.Max(1f, g.DpiX / 96f);
            }
            catch (Exception) { }
            Fonts.Init();
            // The updater sets this event to ask the notifier to leave before Windows Installer runs. The mutex is ours here, so an old
            // signal from the last notifier is stale.
            EventWaitHandle exitSignal = null;
            try
            {
                exitSignal = new EventWaitHandle(false, EventResetMode.ManualReset, RealNotifierControl.ExitEventName);
                exitSignal.Reset();
            }
            catch (Exception) { exitSignal = null; }
            // Windows (Restart Manager, shutdown) asks the program to leave; and may start it again after an update.
            EndSessionWindow endSession = new EndSessionWindow(delegate { Application.ExitThread(); }, null);
            try { endSession.Open(); } catch (Exception) { }
            try { RestartRegistration.RegisterNotifier(RestartRegistration.Real); } catch (Exception) { }
            NotifyWatch watch = origin == null ? null : new NotifyWatch(NotifyProbe.VersionOf(running));
            // From a copy: the copies of other versions (the notifier's and the window's) in this folder go; one that runs stays.
            if (origin != null)
                try { ShadowCleanup.CleanOtherVersions(new RealShadowFs(), NotifyShadow.Folder, AppInfo.Version); }
                catch (Exception) { }
            string sid = SmartChoiceFile.OwnSid();
            if (!SmartChoiceFile.ValidSid(sid)) return 2;
            WindowsPresenceProbes probes = new WindowsPresenceProbes();
            SmartUserState user = new SmartUserState(SmartPaths.UsersFolder, sid, null);
            SmartNoticeHost host = new SmartNoticeHost();
            NoticeMemory memory = new NoticeMemory();
            SmartNotifyEngine engine = new SmartNotifyEngine(new SmartPresence(probes, null), user,
                delegate { return SmartNotifyIo.LoadStatus(SmartPaths.StatusFile); },
                delegate { return SmartSettingsReader.Read(); },
                host, new ShutdownRestarter(), null, LastBoot, memory);
            NotifyIcon tray = new NotifyIcon();
            tray.Icon = Program.AppIcon() ?? SystemIcons.Information;
            tray.Text = "PatchVice";
            ContextMenuStrip menu = Menus.New(Theme.Chosen());
            ToolStripMenuItem statusLine = new ToolStripMenuItem("Smart updates");
            statusLine.Enabled = false;
            // Every choice of the card is here too: the card never takes focus, the tray menu can be reached with the keyboard
            // (Windows+B, then the menu key or Shift+F10).
            ToolStripMenuItem othersLine = new ToolStripMenuItem("");
            othersLine.Enabled = false;
            ToolStripMenuItem restart = new ToolStripMenuItem("Restart now");
            ToolStripMenuItem restartYes = new ToolStripMenuItem("Yes, restart now (save your work first)");
            restartYes.Click += delegate { Safe(delegate { if (engine.RestartNow() == null) PipeRelay.Mirror(SmartChoiceRules.RestartNow, null); }); };
            restart.DropDownItems.Add(restartYes);
            ToolStripMenuItem cancelRestart = new ToolStripMenuItem("Cancel the restart");
            cancelRestart.Click += delegate { Safe(delegate { engine.CancelRestart(); }); };
            ToolStripMenuItem postpone = new ToolStripMenuItem("Postpone the restart 1 hour");
            postpone.Click += delegate { Safe(delegate { PipeRelay.Mirror(SmartChoiceRules.RestartLater, engine.PostponeCountdown()); }); };
            ToolStripMenuItem tonight = new ToolStripMenuItem("Restart tonight");
            tonight.Click += delegate { Safe(delegate { PipeRelay.Mirror(SmartChoiceRules.RestartTonight, engine.Tonight()); }); };
            ToolStripMenuItem later = new ToolStripMenuItem("Remind me later");
            ToolStripMenuItem open = new ToolStripMenuItem("Open PatchVice");
            open.Click += delegate { OpenPage(); };
            ToolStripMenuItem exit = new ToolStripMenuItem("Exit for this session");
            exit.Click += delegate { Application.ExitThread(); };
            // LockTray: on a managed PC the menu has no Exit, only a line that says why. The policy is read each time the menu opens.
            ToolStripMenuItem managed = new ToolStripMenuItem(TrayLockRules.ManagedLine);
            managed.Enabled = false;
            managed.Visible = false;
            menu.Items.Add(open);
            menu.Items.Add(statusLine);
            menu.Items.Add(othersLine);
            menu.Items.Add(restart);
            menu.Items.Add(cancelRestart);
            menu.Items.Add(postpone);
            menu.Items.Add(tonight);
            menu.Items.Add(later);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exit);
            menu.Items.Add(managed);
            menu.Opening += delegate
            {
                DateTime now = DateTime.Now;
                bool locked = false;
                try { locked = Policy.LockTray; }
                catch (Exception) { locked = false; }
                exit.Visible = TrayLockRules.ShowExit(locked);
                managed.Visible = TrayLockRules.ShowManagedLine(locked);
                statusLine.Text = SmartNotifyText.TrayLine(engine.Status, now);
                string others = engine.RestartPending ? SmartStatusExtra.OthersText(engine.Status, now) : null;
                othersLine.Visible = others != null;
                if (others != null) othersLine.Text = others;
                restart.Visible = engine.RestartPending && !engine.Restarting && !engine.OthersSignedIn;
                cancelRestart.Visible = engine.Restarting;
                postpone.Visible = !engine.Restarting && engine.CanPostpone;
                NoticeModel offer = null;
                try { offer = SmartNoticeRules.TrayOffer(engine.Status, SmartSettingsReader.Read(), now); }
                catch (Exception) { offer = null; }
                if (engine.Restarting) offer = null;
                tonight.Visible = offer != null && offer.TonightLabel != null;
                if (tonight.Visible) tonight.Text = "Restart " + offer.TonightLabel.Substring(0, 1).ToLowerInvariant() + offer.TonightLabel.Substring(1);
                later.DropDownItems.Clear();
                if (offer != null)
                    foreach (LaterOption o in offer.Later)
                    {
                        string key = o.Key;
                        ToolStripMenuItem item = new ToolStripMenuItem(o.Text);
                        item.Click += delegate { Safe(delegate { PipeRelay.Mirror(SmartChoiceRules.RestartLater, engine.Later(key)); }); };
                        later.DropDownItems.Add(item);
                    }
                later.Visible = later.DropDownItems.Count > 0;
            };
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { OpenPage(); };
            tray.Visible = true;

            host.Chosen += delegate (string key) { Choose(host, engine, key); };
            System.Windows.Forms.Timer minute = new System.Windows.Forms.Timer();
            minute.Interval = 60 * 1000;
            minute.Tick += delegate
            {
                try { engine.Tick(); }
                catch (Exception) { }
                tray.Text = Shorten("PatchVice: " + SmartNotifyText.TrayLine(engine.Status, DateTime.Now));
                try { if (watch != null && WatchInstalled(watch, origin)) Application.ExitThread(); }
                catch (Exception) { }
            };
            minute.Start();
            // Once a second: a notice that was on screen for 5 seconds counts as seen.
            System.Windows.Forms.Timer second = new System.Windows.Forms.Timer();
            second.Interval = 1000;
            second.Tick += delegate
            {
                try { engine.Observe(); } catch (Exception) { }
                try { if (exitSignal != null && exitSignal.WaitOne(0)) Application.ExitThread(); } catch (Exception) { }
            };
            second.Start();
            try { engine.Tick(); } catch (Exception) { }
            tray.Text = Shorten("PatchVice: " + SmartNotifyText.TrayLine(engine.Status, DateTime.Now));
            Application.Run();
            minute.Stop();
            second.Stop();
            tray.Visible = false;
            tray.Dispose();
            try { endSession.DestroyHandle(); } catch (Exception) { }
            if (exitSignal != null) exitSignal.Close();
            host.Dispose();
            probes.Dispose();
            return 0;
        }

        // Once a minute: true when this notifier should leave, because the installed PatchVice.exe is gone, or because a new version is
        // there and the new notifier was started (it waits for the mutex, which this one releases when it leaves).
        static bool WatchInstalled(NotifyWatch watch, string origin)
        {
            WatchAction a = watch.Check(DateTime.Now, NotifyProbe.Read(origin));
            if (a == WatchAction.Exit)
            {
                // PatchVice was removed: the copies in the user's folder are not needed any more.
                ShadowCleanup.AfterUninstallHere();
                return true;
            }
            if (a == WatchAction.Handoff) return NotifyShadow.StartInstalled(origin);
            return false;
        }

        // A choice from the tray menu: nothing may throw on the UI thread.
        static void Safe(Action a)
        {
            try { a(); }
            catch (Exception) { }
        }

        // The tray text holds 63 characters.
        static string Shorten(string s)
        {
            return s.Length <= 63 ? s : s.Substring(0, 60) + "...";
        }

        // A key from the card.
        static void Choose(SmartNoticeHost host, SmartNotifyEngine engine, string key)
        {
            if (key == SmartNoticeKeys.Restart) Confirm(host, engine);
            else if (key == SmartNoticeKeys.Confirm) { if (engine.RestartNow() == null) PipeRelay.Mirror(SmartChoiceRules.RestartNow, null); }
            else if (key == SmartNoticeKeys.Back) host.Back();
            else if (key == SmartNoticeKeys.StopRestart) engine.CancelRestart();
            else if (key == SmartNoticeKeys.Postpone) PipeRelay.Mirror(SmartChoiceRules.RestartLater, engine.PostponeCountdown());
            else if (key == SmartNoticeKeys.Tonight) PipeRelay.Mirror(SmartChoiceRules.RestartTonight, engine.Tonight());
            else if (key.StartsWith(SmartNoticeKeys.LaterPrefix, StringComparison.Ordinal)) PipeRelay.Mirror(SmartChoiceRules.RestartLater, engine.Later(key.Substring(SmartNoticeKeys.LaterPrefix.Length)));
            else if (key == SmartNoticeKeys.Close) engine.Dismissed();
        }

        // From the tray: put the card up with the question when no card shows.
        static void Confirm(SmartNoticeHost host, SmartNotifyEngine engine)
        {
            if (!((INoticeSurface)host).Visible)
            {
                NoticeModel m = new NoticeModel();
                m.Level = NoticeLevel.RestartNeeded;
                m.Title = SmartNoticeRules.RestartTitle;
                m.Text = SmartNoticeRules.DefaultRestartText;
                host.Show(m);
            }
            host.Confirm();
        }

        static void OpenPage()
        {
            try { Process.Start(AppInfo.Location, "--page smart"); }
            catch (Exception) { }
        }
    }
}
