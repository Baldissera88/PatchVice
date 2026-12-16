namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.IO;
    using System.Windows.Forms;

    // What the Settings and Home pages ask of the window. MainForm implements it.
    public interface IWindowActions
    {
        // The name of the theme that is saved (System follows Windows).
        string ThemeName { get; }
        void SetThemeName(string name);
        // The saved choice of the folded sidebar changed.
        void FoldChanged();
        void ShowUsage();
        void ShowAllNotes();
        void ReportProblem();
        void CheckForUpdates();
        // Called after Reset all settings, so the window follows the defaults.
        void SettingsReset();
    }

    // A column of cards. It sets the height of each card from IMeasured, so cards can be docked like any control.
    public sealed class CardColumn : Panel, IThemed
    {
        readonly List<Control> items = new List<Control>();
        bool placing;

        public CardColumn()
        {
            Dock = DockStyle.Top;
            Height = 0;
        }

        public void AddItem(Control c)
        {
            items.Add(c);
            Controls.Add(c);
            Place();
        }

        public List<Control> Items { get { return items; } }

        public void Place()
        {
            if (placing || Width <= 0) return;
            placing = true;
            try
            {
                int y = 0;
                foreach (Control c in items)
                {
                    if (!c.Visible) continue;
                    IMeasured m = c as IMeasured;
                    int h = m != null ? m.Measure(Width) : c.Height;
                    c.SetBounds(0, y, Width, h);
                    y += h + Dpi.S(6);
                }
                if (Height != y) Height = y;
            }
            finally { placing = false; }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Place();
        }

        public void ApplyTheme(Theme t)
        {
            BackColor = t.Bg;
            foreach (Control c in items)
            {
                IThemed th = c as IThemed;
                if (th != null) th.ApplyTheme(t);
            }
            Place();
        }
    }

    // Settings: Appearance, Files, Updates and Privacy, then the sections that the other pages bring, then Reset all.
    // A search at the top filters the rows with SettingsCatalog.
    public sealed class SettingsPage : ToolPage
    {
        sealed class Block
        {
            public SectionTitle Title;
            public CardColumn Column;
            public string Id;
            // Row by catalog id, or by section id for a section of another page.
            public readonly Dictionary<Control, string> Keys = new Dictionary<Control, string>();
            public ISettingsSection Section;
        }

        readonly TextBox search = new TextBox();
        readonly List<Block> blocks = new List<Block>();
        readonly Label none = new Label();
        string pendingSection, pendingSetting;
        bool built;

        public override string Id { get { return PageIds.Settings; } }
        public override string Title { get { return "Settings"; } }
        public override string Hint { get { return "Theme, files, updates, privacy and the settings of each page."; } }

        public SettingsPage()
        {
            search.Dock = DockStyle.Top;
            search.Font = Fonts.Ui;
            search.AccessibleName = "Search settings";
            search.TextChanged += delegate { Filter(); };
            none.Text = "No setting matches.";
            none.Tag = "muted";
            none.AutoSize = false;
            none.Height = Dpi.S(34);
            none.Dock = DockStyle.Top;
            none.Visible = false;
        }

        IWindowActions Actions { get { return Host as IWindowActions; } }

        public override void Activate(ShellContext ctx, string state)
        {
            base.Activate(ctx, state);
            pendingSection = PlaceState.Get(state, "section");
            pendingSetting = PlaceState.Get(state, "setting");
            // Built again each time, so it reads what is saved now.
            Rebuild();
            if (pendingSection != null || pendingSetting != null) ScrollToTarget();
        }

        public override bool FocusSearch()
        {
            search.Focus();
            return true;
        }

        public override void FocusFirst()
        {
            search.Focus();
        }

        public override bool HandleKey(Keys keyData)
        {
            if (keyData == Keys.Escape && search.Text.Length > 0) { search.Text = ""; return true; }
            return false;
        }

        public override string SaveState()
        {
            return search.Text.Length > 0 ? PlaceState.Make("q", search.Text) : null;
        }

        void Rebuild()
        {
            Body.SuspendLayout();
            foreach (Block b in blocks) { Body.Controls.Remove(b.Title); Body.Controls.Remove(b.Column); b.Column.Dispose(); b.Title.Dispose(); }
            blocks.Clear();
            Body.Controls.Clear();

            List<Block> made = new List<Block>();
            made.Add(Appearance());
            made.Add(Files());
            made.Add(UpdatesBlock());
            made.Add(Privacy());
            foreach (ISettingsSection s in SettingsRegistry.Create())
            {
                Block b = FromSection(s);
                if (b != null) made.Add(b);
            }
            made.Add(ResetBlock());
            blocks.AddRange(made);
            // Docked from the bottom up, so the first block ends up at the top.
            for (int i = made.Count - 1; i >= 0; i--)
            {
                Body.Controls.Add(made[i].Column);
                Body.Controls.Add(made[i].Title);
            }
            Body.Controls.Add(none);
            Body.Controls.Add(search);
            search.Margin = new Padding(0);
            built = true;
            ApplyTheme(Theme);
            Body.ResumeLayout(true);
            Filter();
        }

        // ---------- the blocks ----------

        static Block NewBlock(string id, string title)
        {
            Block b = new Block();
            b.Id = id;
            b.Title = new SectionTitle(title);
            b.Title.Dock = DockStyle.Top;
            b.Column = new CardColumn();
            return b;
        }

        SettingRow Row(Block b, string catalogId, Glyph glyph, string title, string desc, Control accessory)
        {
            SettingDef d = SettingsCatalog.Find(catalogId);
            SettingRow r = new SettingRow(glyph, title, desc, accessory);
            if (d != null)
            {
                r.More = d.More;
                r.Marked = d.Changed(new PrefsSettingStore());
                r.MoreToggled += delegate { b.Column.Place(); };
            }
            r.WrapAccessory = accessory is IFitWidth;
            b.Column.AddItem(r);
            b.Keys[r] = catalogId;
            return r;
        }

        FlatButton SmallButton(string text, EventHandler click)
        {
            FlatButton f = new FlatButton(text, Glyph.None);
            f.Compact = true;
            f.Outline = true;
            f.AutoWidth();
            f.Width += Dpi.S(8);
            f.Click += Safe.Wrap(click);
            return f;
        }

        Block Appearance()
        {
            Block b = NewBlock(SettingsCatalog.Appearance, "Appearance");
            ThemePicker picker = new ThemePicker(Palettes.Choices);
            picker.SelectedName = Theme.SavedName();
            picker.Changed += delegate
            {
                IWindowActions a = Actions;
                if (a != null) a.SetThemeName(picker.SelectedName);
            };
            Row(b, "theme", Glyph.Palette, "Theme", "The colours of PatchVice.", picker);

            FluentToggle fold = new FluentToggle();
            fold.SetSilently(Settings.GetBool(PrefKeys.SidebarFolded, false));
            fold.Changed += Safe.Wrap(delegate
            {
                Settings.SetBool(PrefKeys.SidebarFolded, fold.On);
                IWindowActions a = Actions;
                if (a != null) a.FoldChanged();
            });
            Row(b, "sidebar", Glyph.Rows, "Fold the sidebar", "Show only the icons of the sidebar. It also folds by itself when the window is narrower than 1200 pixels.", fold);

            FluentToggle last = new FluentToggle();
            last.SetSilently(Settings.Get(PrefKeys.StartPage, "home") == "last");
            last.Changed += Safe.Wrap(delegate { Settings.Set(PrefKeys.StartPage, last.On ? "last" : "home"); });
            Row(b, "startpage", Glyph.Home, "Start on the page I used last", "Off opens Home. A file on the command line opens on its own page either way.", last);
            return b;
        }

        Block Files()
        {
            Block b = NewBlock(SettingsCatalog.Files, "Files");
            Panel folder = new Panel();
            folder.Size = new Size(Dpi.S(380), Dpi.S(32));
            TextBox box = new TextBox();
            box.Text = Settings.Get(PrefKeys.OutputFolder, "");
            box.SetBounds(0, Dpi.S(3), Dpi.S(290), Dpi.S(26));
            box.Leave += Safe.Wrap(delegate { Settings.Set(PrefKeys.OutputFolder, box.Text.Trim().Length == 0 ? null : box.Text.Trim()); });
            FlatButton browse = SmallButton("Browse", delegate
            {
                using (FolderBrowserDialog d = new FolderBrowserDialog())
                {
                    d.Description = "Default output folder";
                    if (box.Text.Length > 0 && Directory.Exists(box.Text)) d.SelectedPath = box.Text;
                    if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                    box.Text = d.SelectedPath;
                    Settings.Set(PrefKeys.OutputFolder, d.SelectedPath);
                }
            });
            browse.Location = new Point(box.Right + Dpi.S(8), (folder.Height - browse.Height) / 2);
            folder.Controls.Add(box);
            folder.Controls.Add(browse);
            Row(b, "outputfolder", Glyph.Folder, "Default output folder", "Where reports, exports and .intunewin files go when you do not choose a folder. Empty means the Documents folder.", folder);

            FlatButton clear = SmallButton("Clear", delegate
            {
                RecentFiles.Clear();
                RecentCheck.Reset();
                if (Host != null) Host.Note("The recent files were cleared. Pinned files stay.");
            });
            Row(b, "recent", Glyph.Recent, "Recent files", "The files in the command palette. Clear keeps the ones you pinned.", clear);
            return b;
        }

        Block UpdatesBlock()
        {
            Block b = NewBlock(SettingsCatalog.Updates, "Updates");
            List<Control> rows = UpdatesUi.SettingRows(Theme, delegate { b.Column.Place(); });
            string[] ids = { "updatecheck", "updates" };
            for (int i = 0; i < rows.Count; i++)
            {
                b.Column.AddItem(rows[i]);
                b.Keys[rows[i]] = ids[Math.Min(i, ids.Length - 1)];
                SettingRow sr = rows[i] as SettingRow;
                if (sr != null) sr.MoreToggled += delegate { b.Column.Place(); };
            }
            SettingRow whatsNew = Row(b, "whatsnew", Glyph.Text, "What's new", "Read what changed in this version and the ones before it.", SmallButton("Show", delegate { Run(delegate (IWindowActions a) { a.ShowAllNotes(); }); }));
            whatsNew.More = null;
            SettingRow release = Row(b, "releasepage", Glyph.Github, "Release page", "The releases of PatchVice on GitHub.", SmallButton("Open", delegate { UpdatesUi.OpenUrl(Updates.ReleasesUrl); }));
            release.More = null;
            return b;
        }

        Block Privacy()
        {
            Block b = NewBlock(SettingsCatalog.Privacy, "Privacy");
            UsageData data = Telemetry.Data;
            if (data.Available)
            {
                if (data.PolicyOff)
                {
                    SettingRow pol = new SettingRow(Glyph.Shield, "Send anonymous usage data", "Managed by your organization: it is off for everyone with the policy value " + UsageData.PolicyValue + ".", null);
                    pol.Value = "Off";
                    b.Column.AddItem(pol);
                    b.Keys[pol] = "usagedata";
                }
                else
                {
                    FluentToggle tog = new FluentToggle();
                    tog.SetSilently(data.IsOn);
                    tog.Changed += Safe.Wrap(delegate { Telemetry.Data.SetOn(tog.On); });
                    SettingRow r = Row(b, "usagedata", Glyph.Shield, "Send anonymous usage data", UsageText.Setting, tog);
                    r.More = UsageText.SettingMore;
                }
                Row(b, "usagesent", Glyph.Code, "What is sent", "The exact text of the next message and your anonymous install ID.", SmallButton("Show", delegate { Run(delegate (IWindowActions a) { a.ShowUsage(); }); }));
            }
            Row(b, "settingsstore", Glyph.Gear, "Where settings are stored", Settings.Location + ". Nothing secret is kept there: tokens for Intune are kept encrypted for your Windows account.", null);
            Row(b, "sends", Glyph.Info, "What PatchVice sends", "Only what a feature you use needs, to the place it needs.", null);
            Row(b, "report", Glyph.Help, "Report a problem", "Fill in a short form that opens a GitHub issue. You look it through before it leaves.", SmallButton("Report", delegate { Run(delegate (IWindowActions a) { a.ReportProblem(); }); }));
            return b;
        }

        Block FromSection(ISettingsSection s)
        {
            try
            {
                Control c = s.Create(Host);
                if (c == null) return null;
                Block b = NewBlock(s.Id, s.Title);
                b.Section = s;
                c.Dock = DockStyle.Top;
                b.Column.Controls.Add(c);
                b.Column.Dock = DockStyle.Top;
                b.Column.AutoSize = true;
                b.Column.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                if (!string.IsNullOrEmpty(s.Summary))
                {
                    Label l = new Label();
                    l.Text = s.Summary;
                    l.Tag = "muted";
                    l.AutoSize = true;
                    l.MaximumSize = new Size(Dpi.S(760), 0);
                    l.Dock = DockStyle.Top;
                    l.Padding = new Padding(0, 0, 0, Dpi.S(6));
                    b.Column.Controls.Add(l);
                    l.SendToBack();
                    c.BringToFront();
                }
                return b;
            }
            catch (Exception ex)
            {
                // A section that fails to build is skipped, and the Activity panel says so.
                Log("The settings of " + s.Title + " could not be shown: " + ex.Message);
                return null;
            }
        }

        Block ResetBlock()
        {
            Block b = NewBlock("reset", "Reset");
            Row(b, "resetall", Glyph.Trash, "Reset all settings", "Put back every default. The recent files are removed too. Files on disk and the Intune sign-in are not touched.", SmallButton("Reset", delegate
            {
                if (MessageBox.Show(FindForm(), "Put back every setting of PatchVice to its default?", "Reset all settings", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                Settings.ResetAll();
                RecentCheck.Reset();
                IWindowActions a = Actions;
                if (a != null) a.SettingsReset();
                if (Host != null) Host.Note("All settings were reset.");
                Rebuild();
            }));
            return b;
        }

        void Run(Action<IWindowActions> what)
        {
            IWindowActions a = Actions;
            if (a != null) what(a);
        }

        // ---------- search and targets ----------

        void Filter()
        {
            if (!built) return;
            string q = search.Text.Trim();
            bool any = false;
            HashSet<string> hits = new HashSet<string>();
            if (q.Length > 0) foreach (SettingDef d in SettingsCatalog.Search(q)) hits.Add(d.Id);
            Body.SuspendLayout();
            foreach (Block b in blocks)
            {
                bool blockHit = false;
                if (b.Section != null)
                {
                    blockHit = q.Length == 0 || SectionMatches(b.Section, q);
                }
                else
                {
                    foreach (KeyValuePair<Control, string> kv in b.Keys)
                    {
                        bool show = q.Length == 0 || hits.Contains(kv.Value);
                        kv.Key.Visible = show;
                        if (show) blockHit = true;
                    }
                    b.Column.Place();
                }
                b.Title.Visible = b.Column.Visible = blockHit;
                if (blockHit) any = true;
            }
            none.Visible = !any;
            Body.ResumeLayout(true);
        }

        static bool SectionMatches(ISettingsSection s, string q)
        {
            string hay = ((s.Title ?? "") + " " + (s.Summary ?? "") + " " + (s.Keywords ?? "")).ToLowerInvariant();
            foreach (string w in q.ToLowerInvariant().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (hay.IndexOf(w, StringComparison.Ordinal) < 0) return false;
            return true;
        }

        // Scrolls to the section or setting the command palette or a link named, and marks the setting.
        void ScrollToTarget()
        {
            Control target = null;
            foreach (Block b in blocks)
            {
                if (pendingSection != null && string.Equals(b.Id, pendingSection, StringComparison.OrdinalIgnoreCase)) target = b.Title;
                if (pendingSetting != null)
                    foreach (KeyValuePair<Control, string> kv in b.Keys)
                        if (kv.Value == pendingSetting)
                        {
                            SettingRow r = kv.Key as SettingRow;
                            if (r != null) r.Highlight = true;
                            target = kv.Key;
                        }
            }
            pendingSection = pendingSetting = null;
            if (target == null) return;
            Control t = target;
            BeginInvoke((MethodInvoker)delegate
            {
                try
                {
                    int y = Body.PointToClient(t.PointToScreen(Point.Empty)).Y - Body.AutoScrollPosition.Y;
                    Body.AutoScrollPosition = new Point(0, Math.Max(0, y - Dpi.S(8)));
                }
                catch (Exception) { }
            });
        }

        protected override void OnThemeChanged(Theme t)
        {
            foreach (Block b in blocks) b.Column.ApplyTheme(t);
        }
    }
}
