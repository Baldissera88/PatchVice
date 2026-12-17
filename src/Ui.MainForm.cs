namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.IO;
    using System.Text;
    using System.Windows.Forms;

    // The window: sidebar, top bar, the page that shows, the busy strip and the Activity panel. It is what every page
    // sees as its host.
    public sealed partial class MainForm : Form, IAppHost, IBusyDisplay, IHomeHost, IWindowActions
    {
        readonly StartOptions options;
        readonly Dictionary<string, ToolPage> pages = new Dictionary<string, ToolPage>();
        readonly List<ToolPage> made = new List<ToolPage>();
        readonly PlaceHistory places = new PlaceHistory();
        readonly ShellContext shellCtx = new ShellContext();
        readonly ToolTip tips = new ToolTip();
        readonly MenuRenderer renderer = new MenuRenderer();
        readonly Panel content = new Panel();
        readonly ShellSidebar sidebar = new ShellSidebar();
        readonly ShellTopBar topBar = new ShellTopBar();
        readonly BusyStrip busy = new BusyStrip();
        readonly ActivityPanel activity = new ActivityPanel();
        readonly DropOverlay drop = new DropOverlay();
        Theme theme;
        ToolPage active;
        string lastFile = "", lastFilePage = "", lastFilePath = "";
        bool navigating, openedNarrow, foldSaved, closing;

        public MainForm(StartOptions options)
        {
            this.options = options ?? new StartOptions();
            Text = AppInfo.Name;
            Font = Fonts.Ui;
            Size = this.options.Size.IsEmpty ? new Size(Dpi.S(1280), Dpi.S(820)) : this.options.Size;
            MinimumSize = new Size(Dpi.S(900), Dpi.S(600));
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = false;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            theme = Theme.Chosen();
            theme.Activate();
            UiStyle.Current = theme;
            foldSaved = this.options.Fold || (!IsShot && Settings.GetBool(PrefKeys.SidebarFolded, false));

            content.Dock = DockStyle.Fill;
            drop.Dock = DockStyle.Fill;
            drop.Visible = false;
            content.Controls.Add(drop);
            // Added last are docked first: the sidebar over the full height, then the top bar, the busy strip, the Activity panel.
            Controls.Add(content);
            Controls.Add(activity);
            Controls.Add(busy);
            Controls.Add(topBar);
            Controls.Add(sidebar);

            shellCtx.Theme = delegate { return theme; };
            shellCtx.Go = delegate (string id, string state) { ShowPage(id, state, true, null); };
            shellCtx.Note = delegate (string text) { Note(text); };
            shellCtx.IsShot = delegate { return IsShot; };

            Safe.Reporter = delegate (Exception ex) { Log("Error: " + ex.Message); Note(ex.Message); };
            Safe.Status = delegate (string text) { Note(text); };

            sidebar.Picked += delegate (string id) { Safe.Run(delegate { SidebarPicked(id); }); };
            topBar.Back.Click += Safe.Wrap(delegate { NavGo(false); });
            topBar.Forward.Click += Safe.Wrap(delegate { NavGo(true); });
            topBar.OpenButton.Click += Safe.Wrap(delegate { OpenDialog(); });
            topBar.ThemeButton.Click += Safe.Wrap(delegate { CycleTheme(); });
            topBar.ThemeButton.MouseUp += delegate (object s, MouseEventArgs e) { if (e.Button == MouseButtons.Right) Safe.Run(delegate { ShowThemePicker(); }); };
            topBar.Search.OpenRequested += delegate (string text) { Safe.Run(delegate { OpenPalette(text); }); };
            activity.OpenChanged += delegate { Settings.SetBool(PrefKeys.ActivityOpen, activity.IsOpen); };
            Resize += delegate { FitSidebar(); };
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnUserPreference;

            BuildPalette();
            HookDropTree(this);
            ApplyTheme(theme);
            activity.SetOpen(!IsShot && Settings.GetBool(PrefKeys.ActivityOpen, false));
            FitSidebar();

            Log(AppInfo.Name + " " + AppInfo.Version + ". Press Ctrl+K to find a page or a command.");
            foreach (string failed in StartupHooks.Run()) Log("A start-up step failed: " + failed);
            foreach (string ignored in this.options.Ignored) Log("Ignored: " + ignored);

            options.Page = ResolvePage(options.Page);
            string start = StartPage();
            Shown += delegate
            {
                if (IsShot) { StartShot(); return; }
                if (!ShowPage(start, null, true, null) && start != PageIds.Home) ShowPage(PageIds.Home, null, true, null);
                if (this.options.Paths.Length > 0) OpenPath(this.options.Paths[0]);
                CheckUpgraded();
                StartUpdateCheck();
                StartAppWatch();
                if (active != null && active.Id == PageIds.Home) active.RefreshPage();
                BeginInvoke((MethodInvoker)delegate { FirstRun(); });
            };
        }

        // The page the window opens on: --page, a file on the command line, the page used last (when Settings says so), or Home.
        string StartPage()
        {
            if (PageRegistry.Find(options.Page) != null) return options.Page;
            if (options.Paths.Length > 0) return PageIds.Home;
            if (!IsShot && Settings.Get(PrefKeys.StartPage, "home") == "last")
            {
                string last = Settings.Get(PrefKeys.LastPage);
                if (PageRegistry.Find(last) != null && PageRegistry.Problem(PageRegistry.Find(last)) == null) return last;
            }
            return PageIds.Home;
        }

        // Runs the action on the window's thread, and does nothing when the window is gone.
        void SafeInvoke(MethodInvoker m)
        {
            if (IsDisposed || closing) return;
            try
            {
                if (InvokeRequired) BeginInvoke(m);
                else m();
            }
            catch (Exception) { }
        }

        // ---------- IAppHost ----------

        IWin32Window IAppHost.Owner { get { return this; } }

        public string ActivePageId { get { return active != null ? active.Id : null; } }

        // A screenshot run (--shot): pages show made-up data and nothing is saved or read from the network.
        public bool IsShot { get { return options.Shot != null; } }

        public void Log(string text)
        {
            if (IsDisposed || closing) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<string>(Log), text); } catch (Exception) { }
                return;
            }
            activity.Add(text);
        }

        public void SetBusy(string text)
        {
            if (InvokeRequired) { try { BeginInvoke(new Action<string>(SetBusy), text); } catch (Exception) { } return; }
            SetBusy(text, -1, null);
        }

        public void SetBusy(string text, int percent, Action cancel)
        {
            if (InvokeRequired) { try { BeginInvoke(new Action<string, int, Action>(SetBusy), text, percent, cancel); } catch (Exception) { } return; }
            if (IsShot) busy.Immediate = true;
            busy.Set(text, percent, cancel);
            if (IsShot && text != null) busy.ShotStarted(72);
            Cursor = text == null ? Cursors.Default : Cursors.AppStarting;
            sidebar.SetBusyPages(ToolPage.BusyPageIds());
            Text = text == null ? AppInfo.Name : AppInfo.Name + " \u2014 working\u2026";
        }

        public void Note(string text)
        {
            if (IsDisposed || closing) return;
            if (InvokeRequired) { try { BeginInvoke(new Action<string>(Note), text); } catch (Exception) { } return; }
            if (string.IsNullOrEmpty(text)) return;
            topBar.Crumb.Say(text);
            activity.Add(text);
        }

        public bool Go(string pageId, Handoff handoff)
        {
            if (InvokeRequired)
            {
                bool result = false;
                Invoke((MethodInvoker)delegate { result = ShowPage(pageId, null, true, handoff); });
                return result;
            }
            return ShowPage(pageId, null, true, handoff);
        }

        public void AddRecent(string path, string pageId)
        {
            if (IsShot || string.IsNullOrEmpty(path)) return;
            if (InvokeRequired) { try { BeginInvoke(new Action<string, string>(AddRecent), path, pageId); } catch (Exception) { } return; }
            try
            {
                RecentFiles.Add(path, pageId);
                // The path is there, as far as the window knows: the background check looks again later.
                RecentCheck.Reset();
            }
            catch (Exception) { }
        }

        // ---------- pages ----------

        ToolPage PageFor(PageInfo info, out string problem)
        {
            problem = null;
            ToolPage p;
            if (pages.TryGetValue(info.Id, out p)) return p;
            p = PageRegistry.Create(info, this, out problem);
            if (p == null) return null;
            pages[info.Id] = p;
            made.Add(p);
            Control head = p.Head;
            p.Visible = false;
            content.Controls.Add(p);
            if (head != null)
            {
                head.Dock = DockStyle.Top;
                head.Visible = false;
                content.Controls.Add(head);
            }
            HookDropTree(p);
            if (head != null) HookDropTree(head);
            p.ApplyTheme(theme);
            return p;
        }

        // Shows a page and hands it something. record: Back comes here. False when the page is not there or says no.
        bool ShowPage(string id, string state, bool record, Handoff handoff)
        {
            PageInfo info = PageRegistry.Find(id);
            if (info == null) return false;
            string problem;
            ToolPage page = PageFor(info, out problem);
            if (page == null)
            {
                string text = problem ?? (info.Title + ": Not available in this build.");
                Note(text);
                sidebar.Build();
                return false;
            }
            if (active != page)
            {
                SaveActiveState();
                ToolPage old = active;
                SuspendLayout();
                try
                {
                    if (old != null)
                    {
                        try { old.Deactivate(); } catch (Exception ex) { Safe.Report(ex); }
                        if (old.Head != null) old.Head.Visible = false;
                        old.Visible = false;
                    }
                    active = page;
                    if (page.Head != null) page.Head.Visible = true;
                    page.Visible = true;
                }
                finally { ResumeLayout(true); }
                Safe.Run(delegate { page.Activate(shellCtx, state); });
                Usage.Count(UsageNames.PageCounter(id));
            }
            if (handoff != null) Safe.Run(delegate { page.Receive(handoff); });
            if (record && !navigating) places.Visit(PlaceEntry.ForPage(id, SafeState(page)));
            if (handoff != null && handoff.Path != null && handoff.Action == HandoffActions.Open)
            {
                lastFile = Path.GetFileName(handoff.Path.TrimEnd('\\', '/'));
                lastFilePath = handoff.Path;
                lastFilePage = id;
            }
            SyncShell();
            if (options.Page == null || IsHandleCreated) FocusPage();
            return true;
        }

        static string SafeState(ToolPage p)
        {
            try { return p.SaveState(); }
            catch (Exception) { return null; }
        }

        void SaveActiveState()
        {
            PlaceEntry e = places.Current;
            if (active == null || e == null || e.PageId != active.Id) return;
            e.State = SafeState(active);
        }

        void FocusPage()
        {
            try
            {
                if (active != null) active.FocusFirst();
            }
            catch (Exception) { }
        }

        void SyncShell()
        {
            sidebar.Selected = active != null ? active.Id : PageIds.Home;
            topBar.Back.Enabled = places.CanBack;
            topBar.Forward.Enabled = places.CanForward;
            topBar.Back.Invalidate();
            topBar.Forward.Invalidate();
            SyncCrumb();
        }

        void SyncCrumb()
        {
            if (active == null) { topBar.SetCrumb("", ""); return; }
            topBar.SetCrumb(active.Title, lastFilePage == active.Id ? lastFile : "");
        }

        void NavGo(bool forward)
        {
            SaveActiveState();
            PlaceEntry e = forward ? places.Forward() : places.Back();
            if (e == null) { SyncShell(); return; }
            navigating = true;
            try { ShowPage(e.PageId, e.State, false, null); }
            finally { navigating = false; SyncShell(); }
        }

        void SidebarPicked(string id)
        {
            if (id == ShellSidebar.FoldId) { ToggleSidebar(); return; }
            if (id == ShellSidebar.HelpId) { ShowHelpMenu(); return; }
            ShowPage(id, null, true, null);
        }

        // ---------- opening files ----------

        public void OpenPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                string route = FileRoutes.PageFor(path);
                if (ShowPage(route, null, true, Handoff.ForPath(path))) AddRecent(path, route);
            }
            catch (Exception ex)
            {
                Log("Error: " + ex.Message);
            }
        }

        void OpenDialog()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = "Open";
                d.Filter = "Intune packages|*.intunewin|All files|*.*";
                if (d.ShowDialog(this) == DialogResult.OK) OpenPath(d.FileName);
            }
        }

        // ---------- the sidebar and the search ----------

        // Narrower than 1200 px, the sidebar folds by itself. Wider, it follows the saved choice.
        void FitSidebar()
        {
            sidebar.Folded = ShellFold.ShouldFold(ClientSize.Width, foldSaved, Dpi.Scale, openedNarrow);
            sidebar.FitHeight();
            topBar.Place();
        }

        // Ctrl+B and Fold to icons work at every width: in a narrow window they open or close the folded sidebar for this
        // session, in a wide one they change the saved choice.
        void ToggleSidebar()
        {
            if (ShellFold.IsNarrow(ClientSize.Width, Dpi.Scale)) openedNarrow = !openedNarrow;
            else
            {
                foldSaved = !sidebar.Folded;
                Settings.SetBool(PrefKeys.SidebarFolded, foldSaved);
            }
            FitSidebar();
        }

        // ---------- theme ----------

        void CycleTheme()
        {
            List<string> order = new List<string>();
            foreach (string c in Palettes.Choices) if (c != "System") order.Add(c);
            string next = order[(order.IndexOf(theme.Name) + 1) % order.Count];
            SetThemeName(next);
            Note("Theme: " + next + ".");
        }

        void SetThemeName(string name)
        {
            Theme.Override = null;
            Settings.Set(PrefKeys.Theme, name);
            Theme t = Theme.Chosen();
            if (t.Name != theme.Name) ApplyTheme(t);
        }

        void ShowThemePicker()
        {
            ToolStripDropDown dd = new ToolStripDropDown();
            dd.BackColor = theme.Card;
            dd.Renderer = renderer;
            dd.Padding = new Padding(Dpi.S(6));
            ThemePicker picker = new ThemePicker(Palettes.Choices);
            picker.SelectedName = Theme.SavedName();
            picker.ApplyTheme(theme);
            picker.Changed += delegate { SetThemeName(picker.SelectedName); dd.Close(); };
            ToolStripControlHost host = new ToolStripControlHost(picker);
            host.Margin = Padding.Empty;
            host.Padding = Padding.Empty;
            dd.Items.Add(host);
            dd.Show(topBar.ThemeButton, new Point(topBar.ThemeButton.Width - dd.PreferredSize.Width, topBar.ThemeButton.Height));
        }

        void OnUserPreference(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
        {
            if (e.Category != Microsoft.Win32.UserPreferenceCategory.General || IsDisposed) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (Theme.SavedName() != "System") return;
                    Theme t = Theme.Chosen();
                    if (t.IsDark != theme.IsDark) ApplyTheme(t);
                });
            }
            catch (Exception) { }
        }

        void ApplyTheme(Theme t)
        {
            theme = t;
            t.Activate();
            UiStyle.Current = t;
            renderer.Theme = t;
            SuspendLayout();
            BackColor = t.Bg;
            ForeColor = t.Text;
            content.BackColor = t.Bg;
            sidebar.ApplyTheme(t);
            topBar.ApplyTheme(t);
            topBar.SetTheme(t.Name);
            busy.ApplyTheme(t);
            activity.ApplyTheme(t);
            drop.ApplyTheme(t);
            if (palette != null) palette.ApplyTheme(t);
            foreach (ToolPage p in made)
            {
                p.ApplyTheme(t);
                IThemed h = p.Head as IThemed;
                if (h != null) h.ApplyTheme(t);
            }
            ResumeLayout(true);
            if (IsHandleCreated) NativeMethods.StyleWindow(Handle, t);
            Invalidate(true);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            NativeMethods.StyleWindow(Handle, theme);
        }

        // ---------- keys ----------

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            try
            {
                if (palette != null && palette.IsOpen && PaletteKey(keyData)) return true;
                if (active != null && active.HandleKey(keyData)) return true;
                string pk = ShellKeys.PageKey((int)keyData);
                if (pk != null)
                {
                    PageInfo p = PageRegistry.ForKey(pk);
                    if (p != null) { ShowPage(p.Id, null, true, null); return true; }
                }
                switch (keyData)
                {
                    case Keys.Control | Keys.K: TogglePalette(); return true;
                    case Keys.Control | Keys.P: TogglePalette(); return true;
                    case Keys.Control | Keys.O: OpenDialog(); return true;
                    case Keys.Control | Keys.B: ToggleSidebar(); return true;
                    case Keys.Control | Keys.J: activity.Toggle(); return true;
                    case Keys.Alt | Keys.Left: NavGo(false); return true;
                    case Keys.Alt | Keys.Right: NavGo(true); return true;
                    case Keys.F1: ShowHelpMenu(); return true;
                }
            }
            catch (Exception ex) { Safe.Report(ex); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ---------- Home and Settings ask the window ----------

        string IHomeHost.NoticeText
        {
            get
            {
                if (pendingUpdate != null) return AppInfo.Name + " " + pendingUpdate.Latest + " is out. You have " + AppInfo.Version + ".";
                return UpgradeMessage;
            }
        }

        string IHomeHost.NoticeAction
        {
            get
            {
                if (pendingUpdate != null) return pendingUpdate.CanInstall || pendingUpdate.FromMemory ? "Install" : "Release page";
                return UpgradeMessage != null ? "What's new" : null;
            }
        }

        void IHomeHost.NoticeClicked()
        {
            if (pendingUpdate != null)
            {
                if (pendingUpdate.CanInstall || pendingUpdate.FromMemory) UpdateFromCard();
                else UpdatesUi.OpenUrl(pendingUpdate.Url);
                return;
            }
            ShowWhatsNew();
        }

        void IHomeHost.OpenRecent(RecentItem item) { OpenRecent(item); }

        bool IHomeHost.ShotData { get { return IsShot; } }

        string IWindowActions.ThemeName { get { return Theme.SavedName(); } }

        void IWindowActions.SetThemeName(string name) { SetThemeName(name); }

        void IWindowActions.FoldChanged()
        {
            foldSaved = Settings.GetBool(PrefKeys.SidebarFolded, false);
            FitSidebar();
        }

        void IWindowActions.ShowUsage() { ShowUsage(); }
        void IWindowActions.ShowAllNotes() { ShowAllNotes(); }
        void IWindowActions.ReportProblem() { OpenProblem(); }
        void IWindowActions.CheckForUpdates() { CheckForUpdates(); }

        void IWindowActions.SettingsReset()
        {
            foldSaved = false;
            openedNarrow = false;
            Theme.Override = null;
            ApplyTheme(Theme.Chosen());
            FitSidebar();
        }

        // ---------- the first start ----------

        // Welcome shows once for 1.0.0: three steps, and the usage data question. A start with a file on the command line waits.
        void FirstRun()
        {
            if (IsShot || closing || IsDisposed) return;
            if (options.Paths.Length > 0) return;
            string seen = Settings.Get(PrefKeys.WelcomeSeen);
            if (seen != null && !Updates.IsNewer("1.0.0", seen)) return;
            ShowWelcome(Telemetry.CanAsk);
            Settings.Set(PrefKeys.WelcomeSeen, AppInfo.Version);
        }

        void ShowWelcome(bool askUsage)
        {
            using (WelcomeForm f = new WelcomeForm(theme, Theme.SavedName(), askUsage))
            {
                f.ThemePicked += delegate (string name) { SetThemeName(name); f.Retheme(theme); };
                f.ShowDialog(this);
                if (f.Answered) Telemetry.Data.SetOn(f.UsageOn);
                if (askUsage) Telemetry.Count("welcome_done");
            }
        }

        // ---------- drag and drop ----------

        void HookDropTree(Control c)
        {
            HookDrop(c);
            c.ControlAdded += delegate (object s, ControlEventArgs e) { HookDropTree(e.Control); };
            foreach (Control k in c.Controls) HookDropTree(k);
        }

        void HookDrop(Control c)
        {
            if (c is ThemedScroll) return;
            c.AllowDrop = true;
            c.DragEnter += OnDragEnterAny;
            c.DragOver += OnDragOverAny;
            c.DragLeave += OnDragLeaveAny;
            c.DragDrop += OnDragDropAny;
        }

        static bool HasFiles(DragEventArgs e)
        {
            return e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop);
        }

        void OnDragEnterAny(object sender, DragEventArgs e)
        {
            if (!HasFiles(e)) { e.Effect = DragDropEffects.None; return; }
            e.Effect = DragDropEffects.Copy;
            if (!drop.Visible)
            {
                drop.Visible = true;
                drop.BringToFront();
            }
        }

        void OnDragOverAny(object sender, DragEventArgs e)
        {
            e.Effect = HasFiles(e) ? DragDropEffects.Copy : DragDropEffects.None;
        }

        void OnDragLeaveAny(object sender, EventArgs e)
        {
            if (!drop.Visible) return;
            Point p = drop.PointToClient(MousePosition);
            if (sender != drop && drop.ClientRectangle.Contains(p)) return;
            Point f = PointToClient(MousePosition);
            if (sender == drop && ClientRectangle.Contains(f) && !drop.ClientRectangle.Contains(p)) return;
            drop.Visible = false;
        }

        void OnDragDropAny(object sender, DragEventArgs e)
        {
            drop.Visible = false;
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0) return;
            string first = files[0];
            BeginInvoke((MethodInvoker)delegate { OpenPath(first); });
        }

        // ---------- closing ----------

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.Cancel) return;
            // Windows closes the program for an update (Restart Manager) or ends the session: no question, nothing may hold that back.
            if (e.CloseReason == CloseReason.WindowsShutDown)
            {
                closing = true;
                Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnUserPreference;
                return;
            }
            foreach (ToolPage p in made)
            {
                bool ok = true;
                try { ok = p.ConfirmLeave(); }
                catch (Exception) { }
                if (!ok)
                {
                    e.Cancel = true;
                    ShowPage(p.Id, null, true, null);
                    return;
                }
            }
            if (!IsShot)
            {
                foreach (ToolPage p in made)
                {
                    if (!p.IsBusy) continue;
                    int c = Dlg.Choose(this, AppInfo.Name, "A task is still running: " + p.BusyText + " Close anyway?", "Keep working", "Close anyway");
                    if (c != 1)
                    {
                        e.Cancel = true;
                        ShowPage(p.Id, null, true, null);
                        return;
                    }
                    break;
                }
            }
            closing = true;
            if (!IsShot && active != null && active.Id != PageIds.Settings) Settings.Set(PrefKeys.LastPage, active.Id);
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnUserPreference;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (IsShot) return;
            try { RestartRegistration.RegisterMain(RestartRegistration.Real, active == null ? null : active.Id); }
            catch (Exception) { }
        }

        // Registers the restart: after Windows closed the program for an update it comes back on the page it showed. WinForms answers
        // WM_QUERYENDSESSION and WM_ENDSESSION itself (FormClosing with WindowsShutDown, see OnFormClosing).
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == EndSessionRules.WM_QUERYENDSESSION && !IsShot)
            {
                try { RestartRegistration.RegisterMain(RestartRegistration.Real, active == null ? null : active.Id); }
                catch (Exception) { }
            }
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                tips.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
