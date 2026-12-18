namespace PatchVice
{
    using System;
    using System.Drawing;
    using System.Globalization;
    using System.IO;
    using System.Windows.Forms;

    // The PatchVice side of the version card (ViceVersion.cs): where the facts come from, what is remembered between starts, and what
    // the card's buttons do. The window sets CheckNow and UpdateNow when it starts.
    public static class VersionGlue
    {
        public const string TriedKey = "UpdateTried";
        public const string OutcomeKey = "UpdateOutcome";
        public const string LatestKey = "UpdateLatest";
        public const string NotesKey = "UpdateNotes";

        // Where the remembered values live. Replaced in the tests.
        public static Func<string, string> Read = delegate (string n) { return Settings.Get(n); };
        public static Action<string, string> Write = delegate (string n, string v) { Settings.Set(n, v); };

        // Set by the window: Try again / Check now, and Update.
        public static Action CheckNow;
        public static Action UpdateNow;
        // Restart PatchVice to use the version that was installed while this window runs from a copy.
        public static Action RestartNow;

        // The window runs from a copy; the installed version when it is newer (the window shows the restart); the installed file is gone.
        public static bool FromCopy;
        public static string RestartTo = "";
        public static bool Uninstalled;

        // A made-up state for a screenshot (--select version-available and the like).
        public static VersionStatus Demo;

        static volatile bool checking;
        public static bool IsChecking { get { return checking; } }

        // Raised from any thread when the facts changed. The card marshals it to the window.
        public static event EventHandler Changed;

        public static void RaiseChanged() { Raise(); }

        static void Raise()
        {
            EventHandler h = Changed;
            if (h != null) h(null, EventArgs.Empty);
        }

        public static void Begin()
        {
            checking = true;
            Raise();
        }

        // Remembers what a check found. Called by Updates.Check after it asked GitHub (not when it was not allowed to).
        public static void Record(UpdateInfo r)
        {
            checking = false;
            if (r == null) { Raise(); return; }
            try
            {
                Write(TriedKey, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
                if (r.Error != null) Write(OutcomeKey, "failed");
                else
                {
                    Write(OutcomeKey, "ok");
                    Write(LatestKey, r.Latest ?? "");
                    Write(NotesKey, r.Newer ? VersionNotes.Short(r.Notes) : "");
                }
            }
            catch (Exception) { }
            Raise();
        }

        public static DateTime? LastTriedUtc
        {
            get
            {
                long ticks;
                string s = Read(TriedKey);
                if (!string.IsNullOrEmpty(s) && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks))
                {
                    try { return new DateTime(ticks, DateTimeKind.Utc); }
                    catch (ArgumentException) { }
                }
                return Updates.LastChecked;
            }
        }

        public static bool SettingOn
        {
            get
            {
                string v = Read(PrefKeys.UpdateCheck);
                if (string.IsNullOrEmpty(v)) return true;
                return v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
            }
        }

        // Whether PatchVice may look for updates when it opens now (the window is shown, not a command line mode).
        public static bool DueOnOpen(bool gui)
        {
            return VersionCheckSchedule.DueOnOpen(gui, SettingOn, Updates.BlockedByPolicy, LastTriedUtc, DateTime.UtcNow);
        }

        // What an earlier check found, as an update that is out, or null when it found none or the version is not newer than this one.
        // It has no download addresses: the Update button asks GitHub again for them.
        public static UpdateInfo Remembered()
        {
            if (Read(OutcomeKey) != "ok") return null;
            string latest = (Read(LatestKey) ?? "").Trim();
            if (latest.Length == 0 || latest.Length > 64 || !Updates.IsNewer(latest, AppInfo.Version)) return null;
            UpdateInfo r = new UpdateInfo();
            r.Latest = latest;
            r.Newer = true;
            r.FromMemory = true;
            r.Url = Updates.ReleasesUrl + "/latest";
            r.Notes = Read(NotesKey);
            return r;
        }

        public static VersionFacts Facts()
        {
            VersionFacts f = new VersionFacts();
            f.AppName = AppInfo.Name;
            f.Installed = AppInfo.Version;
            string folder = "";
            try { folder = Path.GetDirectoryName(AppInfo.Location) ?? ""; }
            catch (Exception) { }
            f.Folder = folder;
            f.RunningFromCopy = FromCopy;
            f.RestartTo = RestartTo ?? "";
            f.Uninstalled = Uninstalled;
            f.InstallKind = VersionInstall.Detect(Updates.RegisteredInstallDir, folder,
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
            f.PolicyOff = Updates.BlockedByPolicy;
            if (!f.PolicyOff) f.BlockedReason = Updates.Blocked;
            f.SettingOn = SettingOn;
            f.Checking = checking;
            f.Outcome = Read(OutcomeKey);
            f.Latest = Read(LatestKey) ?? "";
            f.Notes = Read(NotesKey) ?? "";
            f.LatestIsNewer = f.Latest.Length > 0 && f.Latest.Length <= 64 && Updates.IsNewer(f.Latest, AppInfo.Version);
            f.LastTriedUtc = LastTriedUtc;
            return f;
        }

        public static VersionStatus Current()
        {
            if (Demo != null) return Demo;
            return VersionStatus.Build(Facts());
        }

        // A made-up newer version for the screenshot: the next minor version of the one that runs.
        static string DemoNextVersion()
        {
            string[] p = (AppInfo.Version ?? "1.0.0").Split('.');
            int major, minor;
            if (p.Length < 2 || !int.TryParse(p[0], out major) || !int.TryParse(p[1], out minor)) return "9.9.9";
            return major + "." + (minor + 1) + ".0";
        }

        // The made-up states of a screenshot: version-uptodate, version-available, version-offline, version-off.
        public static VersionStatus DemoState(string select)
        {
            VersionFacts f = new VersionFacts();
            f.AppName = AppInfo.Name;
            f.Installed = AppInfo.Version;
            f.InstallKind = VersionInstallKind.Msi;
            f.Folder = @"C:\Program Files\PatchVice";
            f.LastTriedUtc = DateTime.UtcNow.AddMinutes(-12);
            f.Outcome = "ok";
            f.Latest = AppInfo.Version;
            switch (select)
            {
                case "version-uptodate": break;
                case "version-offline": f.Outcome = "failed"; break;
                case "version-off": f.PolicyOff = true; f.LastTriedUtc = null; break;
                default:
                    f.Latest = DemoNextVersion();
                    f.LatestIsNewer = true;
                    f.Notes = "## PatchVice " + f.Latest + "\n\n- **Signed files**: PatchVice.exe and PatchVice.msi are signed, and the updater checks the signature as well as the checksum.\n- Software updates from winget next to the vendor software.\n- Fixes for the Lenovo catalog on ThinkPad P16s.";
                    break;
            }
            return VersionStatus.Build(f);
        }
    }

    // The chip by the title of Home: the version in use, green when up to date, blue when an update is ready, amber when the check failed.
    public static class VersionChip
    {
        public static string Text(VersionStatus s)
        {
            return s == null || string.IsNullOrEmpty(s.Installed) ? "" : s.Installed;
        }

        public static int Tone(VersionStatus s)
        {
            if (s == null) return Chips.Neutral;
            switch (s.Kind)
            {
                case VersionKind.UpToDate: return Chips.Good;
                case VersionKind.Available: return Chips.Accent;
                case VersionKind.RestartNeeded: return Chips.Accent;
                case VersionKind.CouldNotCheck: return Chips.Warn;
                case VersionKind.Uninstalled: return Chips.Warn;
                default: return Chips.Neutral;
            }
        }

        // The words a screen reader hears for the chip.
        public static string Spoken(VersionStatus s)
        {
            return s == null ? "" : s.Title + ". " + s.StatusText + ".";
        }
    }

    // The slim bar of Home, shown only when an update is ready (or a restart to use one): "PatchVice 1.5.0 is ready", What's new and Update.
    public sealed class VersionBar : FluentControl, IMeasured
    {
        VersionStatus st = new VersionStatus();
        readonly FlatButton whatsNew, main;
        readonly EventHandler changed;

        public VersionBar()
        {
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
            AccessibleRole = AccessibleRole.StaticText;
            whatsNew = new FlatButton("What's new", Glyph.None);
            whatsNew.Outline = true;
            whatsNew.Compact = true;
            whatsNew.AutoWidth();
            whatsNew.Click += delegate { OpenNotes(); };
            main = new FlatButton("Update", Glyph.None);
            main.Primary = true;
            main.Compact = true;
            main.Click += delegate { Pressed(); };
            Controls.Add(whatsNew);
            Controls.Add(main);
            changed = delegate
            {
                try
                {
                    if (IsDisposed) return;
                    // A hidden control has no handle yet, so the bar cannot wait for one before it shows itself.
                    if (IsHandleCreated && InvokeRequired) BeginInvoke((MethodInvoker)delegate { if (!IsDisposed) Reload(); });
                    else Reload();
                }
                catch (InvalidOperationException) { }
            };
            VersionGlue.Changed += changed;
            HandleCreated += delegate { Reload(); };
            Reload();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) VersionGlue.Changed -= changed;
            base.Dispose(disposing);
        }

        public VersionStatus Status { get { return st; } }
        public FlatButton Button { get { return main; } }
        public FlatButton WhatsNewButton { get { return whatsNew; } }

        // True when the bar has something to say.
        public static bool Wanted(VersionStatus s)
        {
            return s != null && (s.Kind == VersionKind.Available || s.Kind == VersionKind.RestartNeeded);
        }

        public string Message
        {
            get
            {
                if (st.Kind == VersionKind.RestartNeeded) return st.StatusText;
                return st.AppName + " " + st.Latest + " is ready";
            }
        }

        public void Reload()
        {
            Show(VersionGlue.Current());
        }

        public void Show(VersionStatus s)
        {
            st = s ?? new VersionStatus();
            bool want = Wanted(st);
            if (want)
            {
                AccessibleName = Message;
                main.Text = st.ButtonText ?? "Update";
                main.Glyph = st.Kind == VersionKind.Available && st.CanUpdate ? Glyph.Download : Glyph.Reload;
                main.AccessibleName = st.Kind == VersionKind.Available ? "Update " + st.AppName + " to " + st.Latest
                    : "Restart " + st.AppName + " to use " + st.RestartTo;
                main.AutoWidth();
                // The release page is the same place What's new goes to, so a second button for it adds nothing.
                whatsNew.Visible = st.Kind == VersionKind.Available && st.CanUpdate;
                whatsNew.AccessibleName = "What is new in " + st.AppName + " " + st.Latest;
            }
            Visible = want;
            Invalidate();
            if (Parent != null) Parent.PerformLayout();
            PerformLayout();
            PcColumn c = Parent as PcColumn;
            if (c != null) c.Place();
        }

        void OpenNotes()
        {
            if (VersionGlue.Demo != null) return;
            string url = Updates.ReleasesUrl + "/latest";
            try { UpdateInfo r = VersionGlue.Remembered(); if (r != null && !string.IsNullOrEmpty(r.Url)) url = r.Url; } catch (Exception) { }
            Safe.Run(delegate { System.Diagnostics.Process.Start(url); });
        }

        void Pressed()
        {
            if (VersionGlue.Demo != null) return;
            Action go = st.Kind == VersionKind.RestartNeeded ? VersionGlue.RestartNow : VersionGlue.UpdateNow;
            if (go != null) Safe.Run(delegate { go(); });
        }

        public override void ApplyTheme(Theme t)
        {
            base.ApplyTheme(t);
            whatsNew.ApplyTheme(t);
            main.ApplyTheme(t);
        }

        bool Below(int width)
        {
            return width < Dpi.S(620);
        }

        int ButtonsWidth()
        {
            int w = main.Width;
            if (whatsNew.Visible) w += whatsNew.Width + Dpi.S(8);
            return w;
        }

        int TextWidth(int width)
        {
            int w = width - Dpi.S(54) - Dpi.S(16);
            if (!Below(width)) w -= ButtonsWidth() + Dpi.S(12);
            return Math.Max(Dpi.S(120), w);
        }

        public int Measure(int width)
        {
            if (!Wanted(st)) return 0;
            int h = Dpi.S(14) + Math.Max(Fonts.UiSemibold.Height, Draw.WrapHeight(Message, Fonts.UiSemibold, TextWidth(width))) + Dpi.S(14);
            if (Below(width)) h += main.Height + Dpi.S(8);
            return Math.Max(Dpi.S(46), h);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Below(Width))
            {
                int x = Dpi.S(54);
                int y = Height - main.Height - Dpi.S(10);
                if (whatsNew.Visible) { whatsNew.Location = new Point(x, y); x += whatsNew.Width + Dpi.S(8); }
                main.Location = new Point(x, y);
            }
            else
            {
                int x = Width - Dpi.S(12) - main.Width;
                main.Location = new Point(x, (Height - main.Height) / 2);
                if (whatsNew.Visible) whatsNew.Location = new Point(x - Dpi.S(8) - whatsNew.Width, (Height - whatsNew.Height) / 2);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Surface);
            Draw.Fill(g, new RectangleF(0, 0, Width, Height), Dpi.F(7), theme.AccentSoft);
            Draw.Icon(g, st.Kind == VersionKind.RestartNeeded ? Glyph.Reload : Glyph.Download, new RectangleF(Dpi.S(18), Dpi.S(13), Dpi.S(20), Dpi.S(20)), theme.Accent);
            int tw = TextWidth(Width);
            int th = Math.Max(Fonts.UiSemibold.Height, Draw.WrapHeight(Message, Fonts.UiSemibold, tw));
            Draw.Text(g, Message, Fonts.UiSemibold, new Rectangle(Dpi.S(54), Dpi.S(14), tw, th + 2), theme.Text, Draw.Wrap);
        }
    }

    // A screenshot shows the version chip and bar in one of four made-up states. The card with an update waiting is the default.
    public static class VersionShot
    {
        public static void Apply(string select)
        {
            bool own = select != null && select.StartsWith("version-", StringComparison.Ordinal);
            VersionGlue.Demo = VersionGlue.DemoState(own ? select : "version-available");
            VersionGlue.RaiseChanged();
        }
    }
}
