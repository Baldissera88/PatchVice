namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Threading;
    using System.Threading.Tasks;
    using System.Windows.Forms;

    // BIOS settings: what the BIOS of this PC has against what your administrator wants (policy), and one button to write the changes.
    public sealed class BiosSettingsPage : PcListPage
    {
        readonly ListBar bar;
        readonly ListView list;
        readonly NoticeBar modeBar, adminBar, problemBar, secureBootBar; // 1.4 (A): secureBootBar
        readonly FlatButton copy, apply, reread;
        BiosReport report;
        List<BiosSettingState> shown = new List<BiosSettingState>();
        bool reading;
        SecureBootCertResult secureBoot; // 1.4 (A)

        public override string Id { get { return PageIds.BiosSettings; } }
        public override string Title { get { return "BIOS settings"; } }
        public override string Hint { get { return "The BIOS settings of this PC (Secure Boot, virtualization, USB and network boot) against what your administrator wants."; } }

        public BiosSettingsPage()
        {
            bar = new ListBar("Filter settings (Ctrl+F)", "Only the ones that differ");
            bar.Search.Box.TextChanged += delegate { Fill(); };
            bar.Toggle.CheckedChanged += delegate { Fill(); };
            copy = bar.Add(LocalUi.Head("Copy rows", Glyph.Copy, false, delegate { PcLists.CopySelection(list); }));
            reread = bar.Add(LocalUi.Head("Read again", Glyph.Reload, false, delegate { Load(); }));
            apply = bar.Add(LocalUi.Head("Apply at next restart", Glyph.Shield, true, delegate { Apply(); }));
            copy.AccessibleName = "Copy the selected settings";
            reread.AccessibleName = "Read the BIOS settings again";
            apply.AccessibleName = "Apply the BIOS settings at the next restart";
            modeBar = new NoticeBar("", Chips.Accent, Glyph.Shield, null, null);
            adminBar = new NoticeBar("Changing BIOS settings needs administrator rights. You can read everything here as you are.", Chips.Warn, Glyph.Shield, null, null);
            problemBar = new NoticeBar("", Chips.Warn, Glyph.Info, null, null);
            modeBar.Visible = false;
            adminBar.Visible = false;
            problemBar.Visible = false;
            // 1.4 (A): the section "Secure Boot certificates": the state of the 2023 certificates, the steps and what to do next.
            secureBootBar = new NoticeBar("", Chips.Accent, Glyph.Shield, null, null);
            secureBootBar.Visible = false;

            list = PcLists.Make("BIOS settings", 4, "Setting|215", "Current|120", "Wanted|100", "Status|165", "What it means|400");
            list.Dock = DockStyle.Fill;
            list.SelectedIndexChanged += delegate { UpdateButtons(); };
            Body.Controls.Add(list);
            Stack.Add(problemBar);
            Stack.Add(modeBar);
            Stack.Add(adminBar);
            Stack.Add(secureBootBar);
            Stack.Add(bar);
            Stack.Gap = Dpi.S(10);
            Finish();
            Fill();
        }

        public override void Activate(ShellContext ctx, string state)
        {
            base.Activate(ctx, state);
            if (report == null) Load();
            if (secureBoot == null) LoadSecureBoot();
        }

        // 1.4 (A): read in the background; the scan tells the BIOS that PatchVice has for this PC.
        void LoadSecureBoot()
        {
            PreloadDemo(); // the demo has a scan, so the BIOS can be named
            SecureBootCertUi.Load(this, ScanState.Current, delegate (SecureBootCertResult r)
            {
                secureBoot = r;
                ShowSecureBoot();
            });
        }

        void ShowSecureBoot()
        {
            if (secureBoot == null) { secureBootBar.Visible = false; Stack.Place(); return; }
            SecureBootCertState st = SecureBootCertRules.WithBios(secureBoot.State, SecureBootCertService.AvailableBios(ScanState.Current));
            secureBootBar.Message = SecureBootCertUi.Message(st, true);
            secureBootBar.Tone = SecureBootCertUi.Tone(st);
            secureBootBar.Visible = true;
            Stack.Place();
        }

        public override void RefreshPage() { Load(); LoadSecureBoot(); }

        public override void FocusFirst() { list.Focus(); }

        public override bool FocusSearch()
        {
            bar.Search.Box.Focus();
            bar.Search.Box.SelectAll();
            return true;
        }

        // ---------- reading ----------

        void Load()
        {
            if (reading) return;
            if (Demo)
            {
                DemoBiosSettings.Install(DemoMode.Vendor);
                report = BiosSettingsService.Report(DemoMode.Vendor, null);
                Fill();
                return;
            }
            reading = true;
            bar.Count = "Reading the BIOS settings...";
            Task.Run(delegate
            {
                BiosReport r = null;
                try
                {
                    DeviceInfo d = ScanState.Device ?? Inventory.Read(null);
                    r = BiosSettingsService.Report(d != null ? d.Vendor : Vendor.Unknown, null);
                }
                catch (Exception ex)
                {
                    r = new BiosReport();
                    r.Read = new BiosReadResult();
                    r.Read.Error = "The BIOS settings could not be read: " + ex.Message;
                }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (IsDisposed) return;
                        reading = false;
                        report = r;
                        Fill();
                    });
                }
                catch (Exception) { reading = false; }
            });
        }

        // ---------- the table ----------

        static int Tone(BiosSettingStatus s)
        {
            switch (s)
            {
                case BiosSettingStatus.Ok: return Chips.Good;
                case BiosSettingStatus.Differs: return Chips.Warn;
                case BiosSettingStatus.NeedsPassword: return Chips.Warn;
                case BiosSettingStatus.Refused: return Chips.Bad;
                default: return Chips.Neutral;
            }
        }

        void Fill()
        {
            Theme th = Dlg.Cur;
            shown = new List<BiosSettingState>();
            string filter = (bar.Search.Text ?? "").Trim();
            if (report != null && report.Error == null && !report.NotSupported)
                foreach (BiosSettingState s in report.States)
                {
                    if (bar.Toggle.Checked && s.Status != BiosSettingStatus.Differs && s.Status != BiosSettingStatus.NeedsPassword && s.Status != BiosSettingStatus.Refused) continue;
                    if (filter.Length > 0 && (BiosNames.Title(s.Name) + " " + s.Text + " " + (s.VendorName ?? "")).IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    shown.Add(s);
                }
            List<ListViewItem> items = new List<ListViewItem>();
            foreach (BiosSettingState s in shown)
            {
                ListViewItem it = PcLists.Row(s, BiosNames.Title(s.Name), s.CurrentNormalized ?? "", s.Desired ?? "", BiosSettingsCli.StatusWord(s.Status), s.Text ?? "");
                int tone = Tone(s.Status);
                it.SubItems[3].ForeColor = tone == Chips.Good ? th.OkFg : tone == Chips.Warn ? th.WarnFg : tone == Chips.Bad ? th.ErrFg : th.Text2;
                it.UseItemStyleForSubItems = false;
                items.Add(it);
            }
            PcLists.Fill(list, items);

            bool read = report != null;
            problemBar.Visible = false;
            modeBar.Visible = false;
            adminBar.Visible = false;
            if (read && report.Error != null) SetBar(problemBar, report.Error);
            else if (read && report.NotSupported) SetBar(problemBar, "This PC has no BIOS settings interface that PatchVice can use (Dell, HP and Lenovo PCs from about 2018 have one).");
            else if (read && report.Read != null && report.Read.ManagedBySureAdmin) SetBar(problemBar, "This BIOS is managed by Sure Admin. PatchVice shows the settings but does not change them.");
            if (read && report.Error == null && !report.NotSupported)
            {
                string text;
                if (!report.ConfiguredByPolicy) text = "Your administrator has not set any wanted values, so there is nothing to compare. The current values are shown.";
                else if (report.Enforce) text = "Set by your administrator: PatchVice writes the changes at the next restart it makes (BitLocker is suspended for that restart). You can also apply them now.";
                else text = "Report only, set by your administrator: PatchVice shows what differs and changes nothing by itself. You can apply the changes yourself.";
                SetBar(modeBar, text);
                adminBar.Visible = !Wiring.IsAdmin;
            }
            int total = report != null ? report.States.Count : 0;
            int diff = report != null ? report.Differing : 0;
            bar.Count = reading ? "Reading the BIOS settings..." : report == null ? "" : report.Error != null || report.NotSupported ? "" :
                shown.Count + " of " + total + " settings, " + diff + " that differ";
            UpdateButtons();
            Stack.Place();
        }

        void SetBar(NoticeBar b, string text)
        {
            b.Message = text;
            b.Visible = true;
        }

        void UpdateButtons()
        {
            copy.Enabled = list.SelectedItems.Count > 0;
            bool can = report != null && report.Error == null && !report.NotSupported && report.Plan.HasChanges && Wiring.IsAdmin && !Policy.ReadOnly
                && !(report.Read != null && report.Read.ManagedBySureAdmin);
            apply.Enabled = can && !IsBusy;
            reread.Enabled = !reading && !IsBusy;
        }

        // ---------- applying ----------

        sealed class Choice
        {
            public bool Confirmed;
            public string Password;
        }

        static string PlanText(BiosPlan plan)
        {
            List<string> l = new List<string>();
            foreach (BiosChange c in plan.Changes)
                l.Add("\u2022  " + BiosNames.Title(c.Name) + ": " + (c.From ?? "?") + " to " + c.VendorValue);
            return string.Join("\r\n", l.ToArray());
        }

        Choice Ask(BiosReport r)
        {
            Choice choice = new Choice();
            using (Form f = Dlg.Make("Apply BIOS settings"))
            {
                FieldGrid g = new FieldGrid();
                Label head = new Label();
                head.Text = "Change " + r.Plan.Changes.Count + (r.Plan.Changes.Count == 1 ? " BIOS setting?" : " BIOS settings?");
                head.Font = Fonts.UiSemibold;
                head.AutoSize = true;
                head.MaximumSize = new Size(Dpi.S(520), 0);
                head.Margin = new Padding(0, 0, 0, 8);
                g.Full(head);
                Label list2 = new Label();
                list2.Text = PlanText(r.Plan);
                list2.AutoSize = true;
                list2.MaximumSize = new Size(Dpi.S(520), 0);
                list2.Margin = new Padding(0, 0, 0, 10);
                list2.AccessibleName = "Settings to change";
                g.Full(list2);
                Label when = new Label();
                when.Text = "The change takes effect after a restart. BitLocker is suspended for that one restart, so that the PC does not ask for the recovery key. PatchVice does not restart the PC."
                    + (r.Plan.NeedsPresence ? " The BIOS may ask someone at the PC to confirm a change at the next start." : "");
                when.Tag = "muted";
                when.AutoSize = true;
                when.MaximumSize = new Size(Dpi.S(520), 0);
                when.Margin = new Padding(0, 0, 0, 6);
                g.Full(when);

                TextBox pass = null, file = null;
                if (r.Read != null && r.Read.AdminPasswordSet == true)
                {
                    pass = new TextBox();
                    pass.UseSystemPasswordChar = true;
                    pass.AccessibleName = "BIOS password";
                    g.Add("BIOS password", pass);
                    file = new TextBox();
                    file.ReadOnly = true;
                    file.AccessibleName = "BIOS password file, instead of typing it";
                    Button pick = Ui.Button("Choose...", delegate
                    {
                        using (OpenFileDialog d = new OpenFileDialog())
                        {
                            d.Title = "BIOS password file";
                            d.Filter = "Text file (*.txt)|*.txt|All files (*.*)|*.*";
                            if (d.ShowDialog(f) == DialogResult.OK) file.Text = d.FileName;
                        }
                    });
                    pick.AccessibleName = "Choose the BIOS password file";
                    g.Add("Or a file", file, pick);
                    Label pn = new Label();
                    pn.Text = "The first line of the file is the password. The password is used for this change only and is never saved or logged.";
                    pn.Tag = "muted";
                    pn.AutoSize = true;
                    pn.MaximumSize = new Size(Dpi.S(520), 0);
                    pn.Margin = new Padding(0, 0, 0, 6);
                    g.Full(pn);
                }
                CheckBox understand = Ui.Check("I understand: the change takes effect after a restart", false);
                understand.AccessibleName = "I understand the change takes effect after a restart";
                understand.Margin = new Padding(0, 6, 0, 6);
                g.Full(understand);
                Button ok = Ui.Primary("Apply", delegate { });
                ok.AccessibleName = "Apply the BIOS settings";
                Button cancel = Ui.Button("Cancel", delegate { f.DialogResult = DialogResult.Cancel; });
                ok.Enabled = false;
                understand.CheckedChanged += delegate { ok.Enabled = understand.Checked; };
                ok.Click += delegate
                {
                    string pw = pass != null && pass.Text.Length > 0 ? pass.Text : null;
                    if (pw == null && file != null && file.Text.Length > 0)
                    {
                        string problem;
                        pw = BiosPasswordFile.Read(file.Text, false, new BiosFileAcl(), null, out problem);
                        if (pw == null) { MessageBox.Show(f, problem, "BIOS password file"); return; }
                    }
                    choice.Password = pw;
                    choice.Confirmed = true;
                    f.DialogResult = DialogResult.OK;
                };
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                g.Full(Ui.Row(ok, cancel));
                Dlg.Fit(f, g, 460);
                f.ShowDialog(FindForm());
            }
            return choice;
        }

        async void Apply()
        {
            if (report == null || !report.Plan.HasChanges || IsBusy) return;
            if (Policy.ReadOnly) { ShowResult(ResultKind.Info, "Changing BIOS settings is switched off by your administrator (read only).", ""); return; }
            Choice c = Ask(report);
            if (!c.Confirmed) return;
            CancellationTokenSource cts = new CancellationTokenSource();
            Work w = BeginWork("Writing the BIOS settings", delegate { cts.Cancel(); }, apply, null);
            BiosApplyOutcome o = null;
            string password = c.Password;
            c.Password = null;
            Vendor v = report.Vendor;
            try
            {
                await Task.Run(delegate { o = BiosSettingsService.ApplyConfirmed(v, password, true, cts.Token, SafeLog); });
                password = null;
                EndWork(w);
                w = null;
                if (o.Ok && o.RestartNeeded) ShowDone(o.Text);
                else if (o.RestartNeeded) ShowResult(ResultKind.Info, o.Text, "");
                else ShowResult(ResultKind.Failed, o.Text, "");
                Load();
            }
            catch (Exception ex)
            {
                if (w != null) EndWork(w);
                ShowResult(ResultKind.Failed, "The BIOS settings were not changed.", BiosSecrets.Message(ex, password));
            }
        }

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            l.Add(new PageCommand("Filter the BIOS settings", "Ctrl+F", delegate { FocusSearch(); }));
            l.Add(new PageCommand("Read the BIOS settings again", "Reads the BIOS", delegate { Load(); }));
            l.Add(new PageCommand("Show only the settings that differ", "Toggle", delegate { bar.Toggle.Checked = !bar.Toggle.Checked; }));
            return l;
        }

        public override void Shot(ShotRequest r)
        {
            Load();
            Fill();
            if (secureBoot == null) LoadSecureBoot(); // 1.4 (A)
            if (list.Items.Count > 0) list.Items[0].Selected = true;
        }
    }
}
