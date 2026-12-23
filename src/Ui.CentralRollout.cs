namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Globalization;
    using System.IO;
    using System.Windows.Forms;

    // 1.6 (R): the Rollout tab: one row per update over all reports, the PCs of the chosen one, and the report for a customer.
    public sealed partial class CentralPage
    {
        readonly PageStack rolloutView = new PageStack();
        Label lblRolloutSummary, lblRolloutBasis, lblRolloutCount, lblRolloutChosen;
        ComboBox cmbRolloutState, cmbRolloutKind;
        TextBox txtRolloutSearch;
        Button btnRolloutCsv, btnCustomerReport, btnRolloutRemote;
        ListView lvRollout, lvRolloutPcs;
        RolloutData rollout = new RolloutData();
        List<RolloutRow> rolloutShown = new List<RolloutRow>();
        bool fillingRollout;
        string reportCustomer = "";

        static readonly UpdateKind[] RolloutKinds = { UpdateKind.Bios, UpdateKind.Firmware, UpdateKind.Driver, UpdateKind.Dock, UpdateKind.Software, UpdateKind.Other };

        void BuildRolloutTab()
        {
            lblRolloutSummary = AdminUi.Line("", null, wraps);
            lblRolloutSummary.Font = Fonts.UiSemibold;
            lblRolloutBasis = AdminUi.Note("", wraps);
            btnCustomerReport = AdminUi.Primary("Customer report...", "Make a report for a customer as an HTML file", delegate { AskCustomerReport(); });
            rolloutView.Add(Parts.CardOf("Rollout", lblRolloutSummary, lblRolloutBasis, Parts.Wrap(btnCustomerReport)));

            List<string> states = new List<string> { CentralRollout.AllStates, CentralRollout.WithFailures };
            states.AddRange(CentralRollout.States);
            cmbRolloutState = AdminUi.Combo("Show updates in this state", states.ToArray());
            cmbRolloutState.SelectedIndex = 0;
            cmbRolloutState.Width = Dpi.S(130);
            List<string> kinds = new List<string> { CentralRollout.AllKinds };
            foreach (UpdateKind k in RolloutKinds) kinds.Add(SmartPageText.KindLabel(k));
            cmbRolloutKind = AdminUi.Combo("Show updates of this kind", kinds.ToArray());
            cmbRolloutKind.SelectedIndex = 0;
            cmbRolloutKind.Width = Dpi.S(110);
            txtRolloutSearch = AdminUi.Text("Search the updates", "", 180);
            cmbRolloutState.SelectedIndexChanged += delegate { ShowRolloutRows(); };
            cmbRolloutKind.SelectedIndexChanged += delegate { ShowRolloutRows(); };
            txtRolloutSearch.TextChanged += delegate { ShowRolloutRows(); };
            btnRolloutCsv = AdminUi.Button("Export...", "Export the updates shown to a CSV file", delegate
            {
                if (rolloutShown.Count > 0)
                    SaveDevicesCsv(CentralRollout.Csv(rolloutShown, AdminUi.ListSeparator().ToString()), FleetView.N(rolloutShown.Count) + " updates|central-rollout.csv");
            });
            lblRolloutCount = AdminUi.Note("", wraps);
            lblRolloutCount.Margin = new Padding(8, 6, 0, 0);
            lvRollout = AdminUi.List("How each update goes out", 330, 0, false,
                "Update|180", "Kind|64", "Version|92", "Released|70", "Pilot|52|r", "Early|52|r", "Broad|52|r", "Failed|48|r", "Waiting and why|164", "First installed|90", "State|80");
            ListKit.FillColumn(lvRollout, 0, 120);
            ListKit.Compact(lvRollout);
            lvRollout.SelectedIndexChanged += delegate { if (!fillingRollout) ShowRolloutPcs(); };
            rolloutView.Add(Parts.CardOf("Updates", Parts.Wrap(AdminUi.Caption("Show"), cmbRolloutState, cmbRolloutKind, AdminUi.Caption("Search"), txtRolloutSearch, btnRolloutCsv, lblRolloutCount), lvRollout));

            lblRolloutChosen = AdminUi.Line("", null, wraps);
            lblRolloutChosen.Font = Fonts.UiSemibold;
            lvRolloutPcs = AdminUi.List("The PCs of the chosen update", 210, 5, false, "PC|100", "Ring|60", "Model|130", "Status|160", "When|110", "What the PC says|260");
            ListKit.Compact(lvRolloutPcs);
            lvRolloutPcs.SelectedIndexChanged += delegate { btnRolloutRemote.Enabled = lvRolloutPcs.SelectedItems.Count == 1; };
            lvRolloutPcs.ItemActivate += delegate { OpenRolloutPc(); };
            btnRolloutRemote = AdminUi.Button("Open in Remote PC", "Read the chosen PC over the network on the Remote PC page", delegate { OpenRolloutPc(); });
            rolloutView.Add(Parts.CardOf("PCs of the chosen update", lblRolloutChosen, lvRolloutPcs, Parts.Wrap(btnRolloutRemote)));
        }

        public RolloutData Rollout { get { return rollout; } }
        public List<RolloutRow> RolloutShown { get { return rolloutShown; } }

        public void FilterRollout(string state, string search)
        {
            cmbRolloutState.SelectedItem = state ?? CentralRollout.AllStates;
            txtRolloutSearch.Text = search ?? "";
        }

        public RolloutRow SelectedRollout
        {
            get { return lvRollout.SelectedItems.Count == 1 ? lvRollout.SelectedItems[0].Tag as RolloutRow : null; }
        }

        void FillRolloutTab()
        {
            if (lvRollout == null) return;
            string missing = Missing("reports");
            rollout = missing == null && reports != null
                ? CentralRollout.Build(reports.Reports, problems.ContainsKey("holds") ? null : holds.Base, NowUtc)
                : new RolloutData();
            Dictionary<string, int> count = new Dictionary<string, int>();
            foreach (RolloutRow r in rollout.Rows) { int n; count.TryGetValue(r.State, out n); count[r.State] = n + 1; }
            List<string> parts = new List<string>();
            foreach (string s in CentralRollout.States) if (count.ContainsKey(s)) parts.Add(FleetView.N(count[s]) + " " + s.ToLowerInvariant());
            lblRolloutSummary.Text = missing ?? (rollout.Rows.Count == 0 ? "The reports name no updates yet."
                : FleetView.N(rollout.Rows.Count) + (rollout.Rows.Count == 1 ? " update: " : " updates: ") + string.Join(", ", parts.ToArray()) + ".");
            lblRolloutBasis.Text = missing != null ? "" : rollout.Basis() +
                " Stuck: failed on " + CentralRollout.StuckFailures + " or more PCs, or PCs wait for the restart window and none installed it for " + CentralRollout.StuckDays + " days." +
                (problems.ContainsKey("holds") ? " The holds could not be read." : "");
            btnCustomerReport.Enabled = missing == null && reports != null;
            ShowRolloutRows();
        }

        void ShowRolloutRows()
        {
            if (lvRollout == null) return;
            RolloutRow had = SelectedRollout;
            rolloutShown = CentralRollout.Filter(rollout.Rows, cmbRolloutState.SelectedItem as string, cmbRolloutKind.SelectedItem as string, txtRolloutSearch.Text);
            fillingRollout = true;
            lvRollout.BeginUpdate();
            lvRollout.Items.Clear();
            foreach (RolloutRow r in rolloutShown)
            {
                ListViewItem i = AdminUi.Row(r, r.Title, CentralRollout.KindLabel(r.Kind), r.Version, DayText(r.Released), r.Pilot.Text, r.Early.Text, r.Broad.Text,
                    r.Failed == 0 ? "" : FleetView.N(r.Failed), r.WhyText, DayText(r.FirstInstalledUtc.HasValue ? (DateTime?)r.FirstInstalledUtc.Value.ToLocalTime() : null), r.State);
                if (r.State == RolloutRow.Stuck) i.ForeColor = Dlg.Cur.ErrFg;
                else if (r.State == RolloutRow.Held || r.State == RolloutRow.Paused || r.Failed > 0) i.ForeColor = Dlg.Cur.WarnFg;
                lvRollout.Items.Add(i);
                if (had != null && had.Key == r.Key && had.Version == r.Version) i.Selected = true;
            }
            lvRollout.EndUpdate();
            ListKit.Fit(lvRollout);
            fillingRollout = false;
            lblRolloutCount.Text = rolloutShown.Count == rollout.Rows.Count ? "" : FleetView.N(rolloutShown.Count) + " of " + FleetView.N(rollout.Rows.Count) + " updates";
            btnRolloutCsv.Enabled = rolloutShown.Count > 0;
            ShowRolloutPcs();
        }

        static string DayText(DateTime? d)
        {
            return d.HasValue ? d.Value.ToString("d MMM yy", CultureInfo.CurrentCulture) : "";
        }

        public void SelectRollout(int index)
        {
            foreach (ListViewItem i in lvRollout.Items) i.Selected = i.Index == index;
            if (index >= 0 && index < lvRollout.Items.Count) lvRollout.Items[index].EnsureVisible();
            ShowRolloutPcs();
        }

        void ShowRolloutPcs()
        {
            if (lvRolloutPcs == null) return;
            RolloutRow r = SelectedRollout;
            lvRolloutPcs.BeginUpdate();
            lvRolloutPcs.Items.Clear();
            if (r == null) lblRolloutChosen.Text = "Select an update above to see its PCs.";
            else
            {
                string s = r.Title + " " + r.Version + ": installed on " + FleetView.N(r.Installed) + " of " + FleetView.N(r.Total) + (r.Total == 1 ? " PC" : " PCs") + " that have or need it.";
                if (r.LeftOut > 0) s += " " + FleetView.N(r.LeftOut) + (r.LeftOut == 1 ? " PC leaves" : " PCs leave") + " it out by its settings.";
                if (r.HoldReason != null) s += " Held: " + (r.HoldReason.Length == 0 ? "no reason given" : r.HoldReason) + ".";
                lblRolloutChosen.Text = s;
                // Failures first, then what waits.
                List<RolloutPc> pcs = new List<RolloutPc>(r.Pcs);
                pcs.Sort(delegate (RolloutPc a, RolloutPc b)
                {
                    int c = PcRank(a).CompareTo(PcRank(b));
                    return c != 0 ? c : string.Compare(a.Device, b.Device, StringComparison.OrdinalIgnoreCase);
                });
                foreach (RolloutPc p in pcs)
                {
                    ListViewItem i = AdminUi.Row(p, p.Device, p.Ring ?? "", p.Model ?? "", p.StatusText,
                        p.When.HasValue ? p.When.Value.ToLocalTime().ToString("d MMM HH:mm", CultureInfo.CurrentCulture) : "", p.Text ?? "");
                    if (p.Status == RolloutPcStatus.Failed || p.Status == RolloutPcStatus.RolledBack) i.ForeColor = Dlg.Cur.ErrFg;
                    lvRolloutPcs.Items.Add(i);
                }
            }
            lvRolloutPcs.EndUpdate();
            ListKit.Fit(lvRolloutPcs);
            btnRolloutRemote.Enabled = lvRolloutPcs.SelectedItems.Count == 1;
        }

        static int PcRank(RolloutPc p)
        {
            return p.Status == RolloutPcStatus.Failed || p.Status == RolloutPcStatus.RolledBack ? 0 : p.Status == RolloutPcStatus.Waiting ? 1 : p.Status == RolloutPcStatus.Installed ? 2 : 3;
        }

        void OpenRolloutPc()
        {
            if (lvRolloutPcs.SelectedItems.Count != 1) return;
            Go(PageIds.Remote, Handoff.ForPath(((RolloutPc)lvRolloutPcs.SelectedItems[0].Tag).Device));
        }

        void ShotRollout()
        {
            // A stuck update shows the most.
            if (lvRollout.Items.Count > 0) SelectRollout(0);
        }

        // ---------- the report for a customer ----------

        // What the report is made of; also used by tests.
        public string CustomerReportHtml(CustomerReportOptions o)
        {
            if (reports == null) return null;
            o.Skipped = reports.Skipped;
            o.Capped = reports.Capped;
            return CustomerReport.Build(reports.Reports, problems.ContainsKey("holds") || holds.Problem != null ? null : holds.Base,
                problems.ContainsKey("approvals") || approvals.Problem != null ? null : approvals.Base, o);
        }

        void AskCustomerReport()
        {
            if (reports == null || IsBusy) return;
            CustomerReportOptions o = CustomerReportOptions.Last(Now);
            o.Customer = reportCustomer;
            using (Form f = Dlg.Make("Customer report"))
            {
                FieldGrid g = new FieldGrid();
                TextBox name = AdminUi.Text("Name of the customer", o.Customer, 280);
                name.MaxLength = CustomerReportOptions.MaxCustomerLength;
                DateTimePicker from = Picker("First day of the report", o.From), to = Picker("Last day of the report", o.To);
                CheckBox pcs = Ui.Check("Add an appendix with the PC names", true);
                Label note = AdminUi.Note("One HTML file that opens in a browser and prints on A4. Figures that the reports cannot support are marked.", null);
                note.MaximumSize = new Size(Dpi.S(420), 0);
                g.Full(note);
                g.Add("Customer", name);
                g.Add("From", from);
                g.Add("To", to);
                g.Full(pcs);
                Button save = Ui.Primary("Save...", delegate { f.DialogResult = DialogResult.OK; });
                Button cancel = Ui.Button("Cancel", delegate { f.DialogResult = DialogResult.Cancel; });
                f.AcceptButton = save;
                f.CancelButton = cancel;
                g.Full(Ui.Row(save, cancel));
                Dlg.Fit(f, g, 440);
                if (f.ShowDialog(FindForm()) != DialogResult.OK) return;
                reportCustomer = o.Customer = name.Text.Trim();
                o.From = from.Value.Date;
                o.To = to.Value.Date;
                o.IncludePcs = pcs.Checked;
            }
            if (o.From > o.To) { ShowResult(ResultKind.Failed, "The report was not made.", "The first day is after the last day."); return; }
            string path;
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Filter = "Web page (*.html)|*.html";
                d.DefaultExt = "html";
                d.AddExtension = true;
                d.FileName = "update-report-" + o.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".html";
                d.OverwritePrompt = true;
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                path = d.FileName;
            }
            SaveCustomerReport(o, path);
        }

        static DateTimePicker Picker(string name, DateTime value)
        {
            DateTimePicker p = new DateTimePicker();
            p.Format = DateTimePickerFormat.Long;
            p.MinDate = new DateTime(2000, 1, 1);
            p.MaxDate = new DateTime(2100, 12, 31);
            p.Value = value;
            p.Width = Dpi.S(280);
            p.AccessibleName = name;
            return p;
        }

        public void SaveCustomerReport(CustomerReportOptions o, string path)
        {
            try
            {
                string html = CustomerReportHtml(o);
                if (html == null) return;
                CustomerReport.Save(path, html);
                Usage.Count(UsageCounters.ReportExport);
                ShowDone("Saved the report to " + Path.GetFileName(path) + ".", OpenFolderAction(path, "Show in folder"));
            }
            catch (Exception ex) { ShowFailed("Saving the report", ex); }
        }
    }
}
