namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Globalization;
    using System.Windows.Forms;

    // The Settings tab: the central settings of all PCs and of the groups, with the rows of the Smart updates page, and which PCs
    // are in which group. A value is either set or "not set here".
    public sealed partial class CentralPage
    {
        const string AllPcs = "All PCs";
        readonly PageStack settingsTop = new PageStack();
        readonly PcColumn settingsRows = new PcColumn();
        readonly PageStack settingsBottom = new PageStack();
        ComboBox cmbScope, cmbAddPc;
        Button btnAddGroup, btnRenameGroup, btnRemoveGroup, btnSaveSettings, btnDiscardSettings, btnAddPc, btnTakeOut;
        Label lblSettingsSummary, lblSettingsProblem, lblSettingsWarning, lblSettingsHint, lblPolicyNotes;
        ListView lvGroupPcs;
        readonly List<SettingField> fields = new List<SettingField>();
        bool fillingSettings;

        // One row: a box "Set here" and the control of the Smart updates page for the value.
        sealed class SettingField
        {
            public SmartSettingText Words;
            public SettingRow Row;
            public CheckBox SetHere;
            public Control Control;
            public Func<object> Value;
            public Action<object> Show;
        }

        // The box and the control side by side, as the accessory of a settings row.
        sealed class SetHereBox : Panel, IThemed
        {
            public SetHereBox(CheckBox box, Control value)
            {
                Controls.Add(box);
                Controls.Add(value);
                Size b = box.PreferredSize;
                int h = Math.Max(Math.Max(b.Height, value.Height), Dpi.S(32));
                box.Location = new Point(0, (h - b.Height) / 2);
                value.Location = new Point(b.Width + Dpi.S(10), (h - value.Height) / 2);
                Size = new Size(b.Width + Dpi.S(10) + value.Width, h);
            }

            public void ApplyTheme(Theme t)
            {
                BackColor = t.Card;
                foreach (Control c in Controls)
                {
                    IThemed th = c as IThemed;
                    if (th != null) th.ApplyTheme(t);
                    else { c.BackColor = t.Card; c.ForeColor = t.Text; }
                }
            }
        }

        public string Scope
        {
            get { return cmbScope == null || cmbScope.SelectedIndex <= 0 ? null : (string)cmbScope.SelectedItem; }
            set
            {
                int i = value == null ? 0 : cmbScope.Items.IndexOf(value);
                if (i >= 0) cmbScope.SelectedIndex = i;
            }
        }

        public string SettingsSummary { get { return lblSettingsSummary.Text; } }
        public string SettingsWarning { get { return lblSettingsWarning.Text; } }

        void BuildSettingsTab()
        {
            cmbScope = AdminUi.Combo("The PCs these settings are for", AllPcs);
            cmbScope.SelectedIndex = 0;
            cmbScope.Width = Dpi.S(200);
            cmbScope.SelectedIndexChanged += delegate { if (!fillingSettings) FillSettingsTab(); };
            btnAddGroup = AdminUi.Button("Add group...", "Add a group of PCs", delegate { AddGroup(); });
            btnRenameGroup = AdminUi.Button("Rename...", "Rename the chosen group", delegate { RenameGroup(); });
            btnRemoveGroup = AdminUi.Button("Remove group", "Remove the chosen group", delegate { RemoveGroup(); });
            lblSettingsSummary = AdminUi.Line("", null, wraps);
            lblSettingsSummary.Font = Fonts.UiSemibold;
            lblSettingsHint = AdminUi.Note("", wraps);
            lblSettingsWarning = AdminUi.Line("", "warn", wraps);
            lblSettingsProblem = AdminUi.Line("", "warn", wraps);
            btnSaveSettings = AdminUi.Primary("Save settings", "Save the central settings to the store", delegate { SaveSettings(); });
            btnDiscardSettings = AdminUi.Button("Discard changes", "Drop the settings that are not saved", delegate { settings.Discard(); FillSettingsTab(); });
            settingsTop.Add(Parts.CardOf("Settings for", Parts.Wrap(cmbScope, btnAddGroup, btnRenameGroup, btnRemoveGroup), lblSettingsSummary, lblSettingsHint,
                lblSettingsWarning, lblSettingsProblem, Parts.Wrap(btnSaveSettings, btnDiscardSettings)));

            Segmented mode = new Segmented("Off", "Report only", "On");
            Field("SmartMode", mode, delegate { return new string[] { "Off", "ReportOnly", "On" }[mode.Selected]; },
                delegate (object v) { mode.SetSilently(Math.Max(0, Array.IndexOf(new string[] { "Off", "ReportOnly", "On" }, v as string))); }, delegate (EventHandler h) { mode.Changed += h; });
            Choice("Ring", new string[] { "Pilot", "Early", "Broad" }, "Broad");
            Choice("RestartSchedule", new string[] { "Daily", "Weekly", "Monthly" }, "Weekly");
            Drop("RestartDay", new string[] { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday" }, "Wednesday", 150);

            ComboBox week = new ComboBox();
            week.DropDownStyle = ComboBoxStyle.DropDownList;
            week.FlatStyle = FlatStyle.Flat;
            week.Items.AddRange(SmartPageText.WeekWords);
            week.Width = Dpi.S(150);
            Field("MonthlyWeek", week, delegate { return (long)(Math.Max(0, week.SelectedIndex) + 1); },
                delegate (object v) { week.SelectedIndex = v is long ? Math.Max(0, Math.Min(4, (int)(long)v - 1)) : 1; }, delegate (EventHandler h) { week.SelectedIndexChanged += h; });

            ComboBox time = new ComboBox();
            time.FlatStyle = FlatStyle.Flat;
            time.Width = Dpi.S(100);
            for (int m = 0; m < 24 * 60; m += 30) time.Items.Add(SmartText.Clock(m));
            time.MaxLength = 5;
            Field("RestartWindowStart", time, delegate { return time.Text; },
                delegate (object v)
                {
                    string t = v as string ?? "17:00";
                    if (!time.Items.Contains(t)) time.Items.Add(t);
                    time.SelectedItem = t;
                },
                delegate (EventHandler h)
                {
                    // A time that is not in the list can be typed; it is taken when the box is left or with Enter.
                    time.SelectedIndexChanged += h;
                    time.Leave += h;
                    time.KeyDown += delegate (object o, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; e.Handled = true; h(o, EventArgs.Empty); } };
                });

            NumericUpDown hours = LocalUi.Number(4, 336, 48, 80);
            Field("RestartDeadlineHours", hours, delegate { return (long)hours.Value; },
                delegate (object v) { hours.Value = v is long ? Math.Max(4, Math.Min(336, (long)v)) : 48; }, delegate (EventHandler h) { hours.ValueChanged += h; });
            Switch("IncludeOptional", false);
            Switch("AllowBios", true);
            Choice("RestartEnforcement", new string[] { "Deadline", "Remind" }, "Deadline", new string[] { "Restart at the deadline", "Only remind" });
            Switch("ForceOutsideActiveHoursOnly", true);
            Switch("BlockVendorRestarts", true);

            lvGroupPcs = AdminUi.List("The PCs of the chosen group", 220, 1, true, "PC|220", "Model|230", "Group|150", "Group policy on the PC|220");
            lvGroupPcs.SelectedIndexChanged += delegate { if (!fillingSettings) SyncSettingsTab(); };
            cmbAddPc = new ComboBox();
            cmbAddPc.Width = Dpi.S(220);
            cmbAddPc.FlatStyle = FlatStyle.Flat;
            cmbAddPc.MaxLength = CentralSettings.MaxDeviceNameLength;
            cmbAddPc.AccessibleName = "PC to add to the group";
            cmbAddPc.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
            cmbAddPc.AutoCompleteSource = AutoCompleteSource.ListItems;
            btnAddPc = AdminUi.Button("Add to the group", "Add the PC to the chosen group", delegate { AddPc(cmbAddPc.Text); });
            btnTakeOut = AdminUi.Button("Take out of the group", "Take the chosen PCs out of the group", delegate { TakeOut(); });
            lblPolicyNotes = AdminUi.Note("", wraps);
            // The rows above end without a gap of their own.
            settingsBottom.Padding = new Padding(0, Dpi.S(12), 0, 0);
            settingsBottom.Add(Parts.CardOf("PCs", Parts.Wrap(cmbAddPc, btnAddPc, btnTakeOut), lvGroupPcs, lblPolicyNotes));
        }

        void AddSettingsViews()
        {
            Body.Controls.Add(settingsBottom);
            Body.Controls.Add(settingsRows);
            Body.Controls.Add(settingsTop);
        }

        void ShowSettingsTab(bool show)
        {
            settingsTop.Visible = settingsRows.Visible = settingsBottom.Visible = show;
            if (show) settingsRows.Place();
        }

        void Field(string name, Control control, Func<object> value, Action<object> show, Action<EventHandler> hook)
        {
            SettingField f = new SettingField();
            f.Words = SmartSettingText.Of(name);
            f.Control = control;
            f.Value = value;
            f.Show = show;
            f.SetHere = Ui.Check("Set here", false);
            f.SetHere.AccessibleName = f.Words.Title + ": set here";
            control.AccessibleName = f.Words.Title;
            f.Row = new SettingRow(f.Words.Glyph, f.Words.Title, f.Words.Text, new SetHereBox(f.SetHere, control));
            f.Row.WrapAccessory = false;
            settingsRows.Add(f.Row);
            fields.Add(f);
            f.SetHere.CheckedChanged += delegate
            {
                if (fillingSettings) return;
                Change(f.Words.Name, f.SetHere.Checked ? f.Value() : null);
            };
            hook(delegate
            {
                if (fillingSettings || !f.SetHere.Checked) return;
                Change(f.Words.Name, f.Value());
            });
        }

        void Choice(string name, string[] values, string usual)
        {
            Choice(name, values, usual, values);
        }

        void Choice(string name, string[] values, string usual, string[] words)
        {
            Segmented s = new Segmented(words);
            Field(name, s, delegate { return values[s.Selected]; },
                delegate (object v) { s.SetSilently(Math.Max(0, Array.IndexOf(values, v as string ?? usual))); }, delegate (EventHandler h) { s.Changed += h; });
        }

        void Drop(string name, string[] values, string usual, int width)
        {
            ComboBox c = new ComboBox();
            c.DropDownStyle = ComboBoxStyle.DropDownList;
            c.FlatStyle = FlatStyle.Flat;
            c.Items.AddRange(values);
            c.Width = Dpi.S(width);
            Field(name, c, delegate { return c.SelectedItem as string ?? usual; },
                delegate (object v) { c.SelectedItem = v as string ?? usual; }, delegate (EventHandler h) { c.SelectedIndexChanged += h; });
        }

        void Switch(string name, bool usual)
        {
            FluentToggle t = new FluentToggle();
            Field(name, t, delegate { return (long)(t.On ? 1 : 0); },
                delegate (object v) { t.SetSilently(v is long ? (long)v == 1 : usual); }, delegate (EventHandler h) { t.Changed += h; });
        }

        // A change of one value of the chosen scope. value null: not set here.
        public void Change(string name, object value)
        {
            if (!actions.ChangeSettings || IsBusy) return;
            if (!CentralSettingsEdit.Set(settings.Work, Scope, name, value))
                ShowResult(ResultKind.Failed, "That value cannot be used.", "Times are written as 17:00.");
            FillSettingsTab();
        }

        public void FillSettingsTab()
        {
            if (cmbScope == null) return;
            string missing = Missing("settings");
            fillingSettings = true;
            try
            {
                string scope = Scope;
                cmbScope.Items.Clear();
                foreach (string g in CentralSettingsEdit.Scopes(settings.Work)) cmbScope.Items.Add(g ?? AllPcs);
                int at = scope == null ? 0 : cmbScope.Items.IndexOf(scope);
                cmbScope.SelectedIndex = Math.Max(0, at);
                scope = Scope;

                IList<FleetReport> list = reports == null ? new List<FleetReport>() : (IList<FleetReport>)reports.Reports;
                List<string> pcs = CentralSettingsEdit.PcsOf(settings.Work, scope, list);
                bool edit = actions.ChangeSettings && missing == null;
                foreach (SettingField f in fields)
                {
                    object own = CentralSettingsEdit.Get(settings.Work, scope, f.Words.Name);
                    object inherited = scope == null ? null : CentralSettingsEdit.Get(settings.Work, null, f.Words.Name);
                    f.SetHere.Checked = own != null;
                    f.SetHere.Enabled = edit;
                    f.Show(own ?? inherited);
                    f.Control.Enabled = edit && own != null;
                    string prefix = own != null ? "" : inherited != null ? "Not set here: from All PCs. " : "Not set here: each PC keeps its own. ";
                    f.Row.Desc = prefix + f.Words.Text;
                    f.Row.Dim = own == null;
                    f.Row.Invalidate();
                }

                lblSettingsSummary.Text = missing ?? CentralSettingsEdit.Summary(settings.Work, scope, pcs.Count);
                lblSettingsHint.Text = (scope == null ? "These count for every PC that reads the store. A group changes only what it sets." : "This group changes only what it sets here; the rest comes from All PCs.") +
                    " Local settings give way to these, and policies win over them." + (actions.ChangeSettings ? "" : " Only a PatchVice admin can change them.");
                SettingsImpact impact = CentralSettingsEdit.Impact(settings.Base, settings.Work, list);
                lblSettingsWarning.Text = impact.NeedsWarning ? impact.Warning() : "";
                lblSettingsWarning.Visible = impact.NeedsWarning;
                string problem = settings.Problem != null ? "The settings file in the store is not valid: " + settings.Problem + " The PCs do not use it. Saving replaces it." : "";
                if (problem.Length == 0 && settings.Changed) problem = "Not saved yet.";
                lblSettingsProblem.Text = problem;
                lblSettingsProblem.Visible = problem.Length > 0;
                FillGroupPcs(scope, list, pcs);
            }
            finally { fillingSettings = false; }
            SyncSettingsTab();
            settingsRows.Place();
        }

        void FillGroupPcs(string scope, IList<FleetReport> list, List<string> pcs)
        {
            Dictionary<string, FleetReport> by = new Dictionary<string, FleetReport>(StringComparer.OrdinalIgnoreCase);
            foreach (FleetReport r in list) by[r.Device] = r;
            lvGroupPcs.BeginUpdate();
            lvGroupPcs.Items.Clear();
            foreach (string name in pcs)
            {
                FleetReport r;
                by.TryGetValue(name, out r);
                string group = CentralSettingsEdit.GroupOf(settings.Work, name, r);
                lvGroupPcs.Items.Add(AdminUi.Row(name, name, r == null ? "No report" : r.Model ?? "", group ?? "", r == null ? "" : r.PolicyGroup ?? ""));
            }
            lvGroupPcs.EndUpdate();
            ListKit.Fit(lvGroupPcs);
            string had = cmbAddPc.Text;
            cmbAddPc.Items.Clear();
            if (scope != null)
                foreach (string name in CentralSettingsEdit.KnownDevices(settings.Work, list))
                    if (!pcs.Contains(name)) cmbAddPc.Items.Add(name);
            cmbAddPc.Text = had;
            List<string> notes = CentralSettingsEdit.PolicyNotes(settings.Work, list);
            string text = scope == null ? "Choose a group above to put PCs in it. A PC in no group gets the settings of All PCs." :
                "Pick a PC that reports, or type a computer name. A PC whose policy CentralGroup is set uses that group, whatever is chosen here.";
            for (int i = 0; i < notes.Count && i < 8; i++) text += Environment.NewLine + notes[i];
            if (notes.Count > 8) text += Environment.NewLine + "and " + FleetView.N(notes.Count - 8) + " more";
            lblPolicyNotes.Text = text;
        }

        void SyncSettingsTab()
        {
            bool can = actions.ChangeSettings && loaded && !problems.ContainsKey("settings");
            bool group = Scope != null;
            foreach (Control c in new Control[] { btnAddGroup, btnRenameGroup, btnRemoveGroup, btnSaveSettings, btnDiscardSettings, cmbAddPc, btnAddPc, btnTakeOut })
                c.Visible = actions.ChangeSettings;
            btnAddGroup.Enabled = can;
            btnRenameGroup.Enabled = can && group;
            btnRemoveGroup.Enabled = can && group;
            btnSaveSettings.Enabled = can && (settings.Changed || settings.Problem != null);
            btnDiscardSettings.Enabled = settings.Changed;
            cmbAddPc.Enabled = can && group;
            btnAddPc.Enabled = can && group;
            btnTakeOut.Enabled = can && group && lvGroupPcs.SelectedItems.Count > 0;
        }

        void AddGroup()
        {
            string name = CentralUi.AskText(FindForm(), "Add a group", "Name of the group", "");
            if (name != null) AddGroup(name);
        }

        public void AddGroup(string name)
        {
            if (!actions.ChangeSettings || IsBusy) return;
            string why = CentralSettingsEdit.GroupProblem(settings.Work, name, null);
            if (why != null) { ShowResult(ResultKind.Failed, "The group was not added.", why); return; }
            CentralSettingsEdit.AddGroup(settings.Work, name);
            FillSettingsTab();
            Scope = name;
        }

        void RenameGroup()
        {
            string from = Scope;
            if (from == null || IsBusy) return;
            string to = CentralUi.AskText(FindForm(), "Rename the group", "Name of the group", from);
            if (to == null || to == from) return;
            string why = CentralSettingsEdit.GroupProblem(settings.Work, to, from);
            if (why != null) { ShowResult(ResultKind.Failed, "The group was not renamed.", why); return; }
            CentralSettingsEdit.RenameGroup(settings.Work, from, to);
            FillSettingsTab();
            Scope = to;
        }

        void RemoveGroup()
        {
            string name = Scope;
            if (name == null || !actions.ChangeSettings || IsBusy) return;
            if (Ask("Remove the group " + name + "?", "Its PCs get the settings of All PCs after you save.", new string[] { "Remove the group", "Cancel" }) != 0) return;
            CentralSettingsEdit.RemoveGroup(settings.Work, name);
            Scope = null;
            FillSettingsTab();
        }

        public void AddPc(string name)
        {
            string group = Scope;
            if (group == null || !actions.ChangeSettings || IsBusy) return;
            string n = (name ?? "").Trim().ToUpperInvariant();
            if (n.Length == 0) return;
            if (!CentralSettingsEdit.SetDevice(settings.Work, n, group)) { ShowResult(ResultKind.Failed, "That is not a computer name.", "Use letters, digits, - and _, for example PC-0123."); return; }
            cmbAddPc.Text = "";
            FillSettingsTab();
        }

        void TakeOut()
        {
            if (!actions.ChangeSettings || IsBusy) return;
            foreach (ListViewItem i in lvGroupPcs.SelectedItems) CentralSettingsEdit.SetDevice(settings.Work, (string)i.Tag, null);
            FillSettingsTab();
        }

        public void SaveSettings()
        {
            if (!actions.ChangeSettings || store == null || IsBusy || !loaded) return;
            IList<FleetReport> list = reports == null ? new List<FleetReport>() : (IList<FleetReport>)reports.Reports;
            SettingsImpact impact = CentralSettingsEdit.Impact(settings.Base, settings.Work, list);
            if (!ConfirmSettings(impact, list)) return;
            SettingsDraft draft = settings;
            string by = Me;
            DateTime now = NowUtc;
            SaveWithConflict("the settings",
                delegate (ICentralStore s) { draft.Save(s, by, now); return null; },
                delegate (ICentralStore s)
                {
                    CentralSettings before = draft.Base;
                    draft.Load(s, true);
                    return CentralSettingsEdit.Differences(before, draft.Base);
                },
                delegate { FillSettingsTab(); SyncHead(); },
                "Saved the settings. The PCs read them at their next run.", SaveSettings);
        }

        // A clear summary before saving; a change that turns Smart updates on or shortens the deadline also asks for the number
        // of PCs to be typed.
        bool ConfirmSettings(SettingsImpact impact, IList<FleetReport> list)
        {
            List<string> lines = new List<string>();
            foreach (string scope in CentralSettingsEdit.Scopes(settings.Work))
                lines.Add(CentralSettingsEdit.Summary(settings.Work, scope, CentralSettingsEdit.PcsOf(settings.Work, scope, list).Count));
            string text = AdminUi.NameList(lines, 12);
            // 1.5 review: the reports are what the number is counted from. Without them, or when none of them is hit, the number
            // would be 0 or wrong, so the name of the settings that change is typed instead.
            bool counted = reports != null && !problems.ContainsKey("reports") && impact.Count > 0;
            if (impact.NeedsWarning && counted)
            {
                string typed = AskTyped(impact.Warning() + "\n\n" + text + "\n\nPCs that do not report are not counted. Type the number of PCs (" + impact.Count.ToString(CultureInfo.InvariantCulture) + ") to save.", "Number of PCs");
                if (typed == null) return false;
                if (typed.Trim() != impact.Count.ToString(CultureInfo.InvariantCulture) && typed.Trim() != FleetView.N(impact.Count))
                {
                    ShowResult(ResultKind.Info, "Nothing was saved.", "The number did not match the number of PCs.");
                    return false;
                }
                return true;
            }
            if (impact.NeedsWarning)
            {
                string name = impact.Scopes.Count > 0 ? impact.Scopes[0] : Scope ?? AllPcs;
                string why = reports == null || problems.ContainsKey("reports")
                    ? "The reports of the PCs could not be read, so PatchVice cannot count the PCs this reaches."
                    : "No PC that reports is in these settings, so PatchVice cannot count the PCs this reaches.";
                string typed = AskTyped(impact.Warning() + " " + why + "\n\n" + text + "\n\nType \"" + name + "\" to save.", "Name of the settings");
                if (typed == null) return false;
                if (!string.Equals(typed.Trim(), name, StringComparison.OrdinalIgnoreCase))
                {
                    ShowResult(ResultKind.Info, "Nothing was saved.", "The name did not match \"" + name + "\".");
                    return false;
                }
                return true;
            }
            return Ask("Save the settings?", text, new string[] { "Save", "Cancel" }) == 0;
        }

        // Asks for the typed confirmation; tests answer it without a window.
        public Func<string, string> TypedAnswer;

        string AskTyped(string text, string label)
        {
            if (TypedAnswer != null) return TypedAnswer(text);
            using (Form f = Dlg.Make("Save the settings?"))
            {
                FieldGrid g = new FieldGrid();
                Label l = new Label();
                l.Text = text;
                l.AutoSize = true;
                l.MaximumSize = new Size(Dpi.S(480), 0);
                l.Margin = new Padding(0, 0, 0, 12);
                g.Full(l);
                TextBox box = g.Add(label, Ui.Text(""));
                box.AccessibleName = label;
                Button ok = Ui.Primary("Save", delegate { f.DialogResult = DialogResult.OK; });
                Button cancel = Ui.Button("Cancel", delegate { f.DialogResult = DialogResult.Cancel; });
                f.CancelButton = cancel;
                g.Full(Ui.Row(ok, cancel));
                Dlg.Fit(f, g, 420);
                return f.ShowDialog(FindForm()) == DialogResult.OK ? box.Text : null;
            }
        }

        void ShotSettings()
        {
            Scope = "Office";
            FillSettingsTab();
            // A change that shows the warning.
            CentralSettingsEdit.Set(settings.Work, "Office", "RestartDeadlineHours", 24L);
            FillSettingsTab();
        }
    }
}
