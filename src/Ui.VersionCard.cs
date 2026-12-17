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

    // The card on Home: the version in use, how it was installed, when it last checked, and what the check found.
    public sealed class VersionCard : FluentControl, IMeasured
    {
        VersionStatus st = new VersionStatus();
        readonly FlatButton button;
        readonly EventHandler changed;

        public VersionCard()
        {
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
            AccessibleRole = AccessibleRole.StaticText;
            button = new FlatButton("Update", Glyph.None);
            button.Compact = true;
            button.Click += delegate { Pressed(); };
            Controls.Add(button);
            changed = delegate
            {
                try
                {
                    if (IsDisposed) return;
                    if (IsHandleCreated && InvokeRequired) BeginInvoke((MethodInvoker)delegate { if (!IsDisposed) Reload(); });
                    else if (IsHandleCreated) Reload();
                }
                catch (InvalidOperationException) { }
            };
            VersionGlue.Changed += changed;
            VisibleChanged += delegate { if (Visible && IsHandleCreated) Reload(); };
            HandleCreated += delegate { Reload(); };
            Reload();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) VersionGlue.Changed -= changed;
            base.Dispose(disposing);
        }

        public VersionStatus Status { get { return st; } }

        public FlatButton Button { get { return button; } }

        // Reads the facts again. Runs on the window's thread.
        public void Reload()
        {
            Show(VersionGlue.Current());
        }

        public void Show(VersionStatus s)
        {
            st = s ?? new VersionStatus();
            AccessibleName = st.Spoken(DateTime.Now);
            string bt = st.ButtonText;
            button.Visible = bt != null;
            if (bt != null)
            {
                button.Text = bt;
                button.Primary = st.Kind == VersionKind.Available || st.Kind == VersionKind.RestartNeeded;
                button.Outline = !button.Primary;
                button.Glyph = st.Kind == VersionKind.Available ? Glyph.Download : Glyph.Reload;
                button.AccessibleName = st.Kind == VersionKind.Available ? "Update " + st.AppName + " to " + st.Latest
                    : st.Kind == VersionKind.RestartNeeded ? "Restart " + st.AppName + " to use " + st.RestartTo
                    : st.Kind == VersionKind.CouldNotCheck ? "Try again to check for updates" : "Check for updates now";
                button.AutoWidth();
            }
            Invalidate();
            if (Parent != null) Parent.PerformLayout();
            PerformLayout();
            PcColumnPlace();
        }

        void PcColumnPlace()
        {
            PcColumn c = Parent as PcColumn;
            if (c != null) c.Place();
        }

        void Pressed()
        {
            if (VersionGlue.Demo != null) return;
            Action go = st.Kind == VersionKind.RestartNeeded ? VersionGlue.RestartNow : st.Kind == VersionKind.Available ? VersionGlue.UpdateNow : VersionGlue.CheckNow;
            if (go != null) Safe.Run(delegate { go(); });
        }

        public override void ApplyTheme(Theme t)
        {
            base.ApplyTheme(t);
            button.ApplyTheme(t);
        }

        bool Below(int width)
        {
            return button.Visible && width < Dpi.S(620);
        }

        int StatusWidth(int width)
        {
            int w = width - Dpi.S(40) - Dpi.S(36);
            if (button.Visible && !Below(width)) w -= button.Width + Dpi.S(16);
            return Math.Max(Dpi.S(160), w);
        }

        int HeadH
        {
            get { return Math.Max(Dpi.S(48), Fonts.Title.Height + Dpi.S(4) + Fonts.Ui.Height * 2 + (st.CopyText.Length > 0 ? Fonts.Small.Height : 0) + Dpi.S(4)); }
        }

        int NotesH(int width)
        {
            return st.Notes.Length == 0 ? 0 : Dpi.S(6) + Draw.WrapHeight(st.Notes, Fonts.Small, StatusWidth(width));
        }

        int StatusH(int width)
        {
            return Math.Max(Fonts.UiSemibold.Height, Draw.WrapHeight(st.StatusText, Fonts.UiSemibold, StatusWidth(width)));
        }

        public int Measure(int width)
        {
            int h = Dpi.S(16) + HeadH + Dpi.S(14) + StatusH(width) + NotesH(width);
            if (button.Visible)
            {
                if (Below(width)) h += Dpi.S(10) + button.Height;
                else h = Math.Max(h, Dpi.S(16) + HeadH + Dpi.S(14) + button.Height);
            }
            return h + Dpi.S(14);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (!button.Visible) return;
            int top = Dpi.S(16) + HeadH + Dpi.S(14);
            if (Below(Width)) button.Location = new Point(Dpi.S(76), Height - button.Height - Dpi.S(14));
            else button.Location = new Point(Width - Dpi.S(20) - button.Width, top - Dpi.S(2));
        }

        Color ToneColor()
        {
            switch (st.Kind)
            {
                case VersionKind.UpToDate: return theme.OkFg;
                case VersionKind.Available: return theme.Accent;
                case VersionKind.RestartNeeded: return theme.Accent;
                case VersionKind.Uninstalled: return theme.WarnFg;
                case VersionKind.CouldNotCheck: return theme.WarnFg;
                default: return theme.Text2;
            }
        }

        Glyph ToneGlyph()
        {
            switch (st.Kind)
            {
                case VersionKind.UpToDate: return Glyph.Check;
                case VersionKind.Available: return Glyph.Download;
                case VersionKind.RestartNeeded: return Glyph.Reload;
                case VersionKind.Uninstalled: return Glyph.Warning;
                case VersionKind.CouldNotCheck: return Glyph.Warning;
                case VersionKind.OffByPolicy: return Glyph.Shield;
                default: return Glyph.Info;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Surface);
            Draw.Card(g, ClientRectangle, theme);
            int x = Dpi.S(20), y = Dpi.S(16), m = Dpi.S(48);
            Draw.Fill(g, new RectangleF(x, y, m, m), Dpi.F(9), theme.AccentSoft);
            Draw.Icon(g, Glyph.Package, new RectangleF(x + Dpi.S(12), y + Dpi.S(12), Dpi.S(24), Dpi.S(24)), theme.Accent);
            int tx = x + m + Dpi.S(16);
            int tw = Math.Max(Dpi.S(100), Width - tx - Dpi.S(20));
            Draw.Text(g, st.Title, Fonts.Title, new Rectangle(tx, y - Dpi.S(2), tw, Fonts.Title.Height + 4), theme.Text, Draw.Line);
            int ly = y + Fonts.Title.Height + Dpi.S(2);
            Draw.Text(g, st.InstallText, Fonts.Ui, new Rectangle(tx, ly, tw, Fonts.Ui.Height + 2), theme.Text2, Draw.Line);
            ly += Fonts.Ui.Height;
            if (st.CopyText.Length > 0)
            {
                Draw.Text(g, st.CopyText, Fonts.Small, new Rectangle(tx, ly, tw, Fonts.Small.Height + 2), theme.Text3, Draw.Line);
                ly += Fonts.Small.Height;
            }
            if (st.Kind != VersionKind.OffByPolicy && st.Kind != VersionKind.RestartNeeded && st.Kind != VersionKind.Uninstalled)
                Draw.Text(g, st.LastCheckedText(DateTime.Now), Fonts.Ui, new Rectangle(tx, ly, tw, Fonts.Ui.Height + 2), theme.Text2, Draw.Line);
            int top = y + HeadH + Dpi.S(14);
            using (Pen p = new Pen(theme.Divider)) g.DrawLine(p, x, top - Dpi.S(8), Width - x, top - Dpi.S(8));
            Color c = ToneColor();
            Draw.Icon(g, ToneGlyph(), new RectangleF(x + Dpi.S(14), top - Dpi.S(1), Dpi.S(20), Dpi.S(20)), c);
            int sx = tx;
            int sw = StatusWidth(Width);
            int sh = StatusH(Width);
            Draw.Text(g, st.StatusText, Fonts.UiSemibold, new Rectangle(sx, top, sw, sh + 2), c == theme.Text2 ? theme.Text : c, Draw.Wrap);
            if (st.Notes.Length > 0)
            {
                int ny = top + sh + Dpi.S(6);
                Draw.Text(g, st.Notes, Fonts.Small, new Rectangle(sx, ny, sw, Draw.WrapHeight(st.Notes, Fonts.Small, sw) + 2), theme.Text2, Draw.Wrap);
            }
        }
    }

    // A screenshot shows the version card in one of four made-up states. The card with an update waiting is the default.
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
