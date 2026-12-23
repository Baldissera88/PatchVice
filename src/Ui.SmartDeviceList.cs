namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Windows.Forms;

    // The chips, filters, search, list and export of the Smart updates status of many PCs. The Fleet page fills it from the Intune
    // remediation or the central store, the Central page from the central store.
    internal sealed class SmartDeviceList
    {
        public readonly Control Chips;
        public readonly Card Card;
        public readonly ListView List;
        public readonly ComboBox Filter, RingFilter;
        public readonly TextBox Search;
        public readonly Button Export;
        readonly Label count;
        readonly StatChip reporting, restart, overdue, health, errors, silent, tools, reportOnly, approval, secureBoot;
        readonly Func<DateTime> now;
        int sort;
        bool descending, filling;
        // null: nothing read yet.
        List<SmartDevice> all;
        public List<SmartDevice> Shown = new List<SmartDevice>();
        public event Action SelectionChanged;

        // save: asks where the CSV goes and writes it (the CSV text, then what was written in words).
        public SmartDeviceList(Func<DateTime> now, List<Label> wraps, string fileName, Action<string, string> save)
        {
            this.now = now;
            reporting = new StatChip("Devices reporting", 0);
            restart = new StatChip("Restart pending", 1);
            overdue = new StatChip("Restart overdue", 2);
            health = new StatChip("Health problems", 2);
            errors = new StatChip("Errors", 2);
            silent = new StatChip("Not reporting in 3 days", 1);
            tools = new StatChip("Other update tools", 1);
            reportOnly = new StatChip("Report only", 0);
            approval = new StatChip("Waits for approval", 1); // 1.5 (I)
            secureBoot = new StatChip("Secure Boot certificates not done", 1); // 1.4 (A)
            StatChip[] chips = { reporting, restart, overdue, health, errors, silent, tools, reportOnly, approval, secureBoot };
            foreach (StatChip c in chips)
            {
                c.TabStop = false;
                c.Cursor = Cursors.Default;
                c.AccessibleName = c.Label;
                c.AccessibleRole = AccessibleRole.StaticText;
                c.Selected = false;
            }
            Chips = Parts.Wrap(chips);

            Filter = AdminUi.Combo("Show these devices", SmartFleet.Filters);
            Filter.SelectedIndex = 0;
            Filter.Width = Dpi.S(190);
            RingFilter = AdminUi.Combo("Show the devices of this ring", SmartFleet.RingFilters);
            RingFilter.SelectedIndex = 0;
            RingFilter.Width = Dpi.S(110);
            Search = AdminUi.Text("Search the devices", "", 200);
            Filter.SelectedIndexChanged += delegate { Fill(); };
            RingFilter.SelectedIndexChanged += delegate { Fill(); };
            Search.TextChanged += delegate { Fill(); };
            Export = AdminUi.Button("Export...", "Export the devices shown to a CSV file", delegate
            {
                if (Shown.Count == 0) return;
                save(SmartFleet.Csv(Shown, AdminUi.ListSeparator().ToString(), now()), FleetView.N(Shown.Count) + " devices|" + fileName);
            });
            count = AdminUi.Note("", wraps);
            count.Margin = new Padding(8, 6, 0, 0);
            List = AdminUi.List("Smart updates status of the devices", 380, 0, false,
                "Device|72", "Model|84", "Ring|64", "Schedule|64", "Waiting|54|r", "For approval|80|r", "Restart|82", "Health|48|r", "Other update tools|116", "BIOS settings|84|r", "Last run|82", "Secure Boot|80", "Error|200");
            // Thirteen columns: the error text takes what is left, and all headers fit in a window 1300 wide.
            ListKit.FillColumn(List, 12, 46);
            ListKit.Compact(List);
            List.ColumnClick += delegate (object s, ColumnClickEventArgs e)
            {
                // The column "For approval" has no place in SmartFleet.Compare.
                int column = e.Column < 5 ? e.Column : e.Column == 5 ? -1 : e.Column - 1;
                if (sort == column) descending = !descending; else { sort = column; descending = false; }
                Fill();
            };
            List.SelectedIndexChanged += delegate { if (!filling && SelectionChanged != null) SelectionChanged(); };
            Card = Parts.CardOf("Devices", Parts.Wrap(AdminUi.Caption("Show"), Filter, RingFilter, AdminUi.Caption("Search"), Search, Export, count), List);
        }

        public List<SmartDevice> All { get { return all; } }

        public SmartDevice Selected
        {
            get { return List.SelectedItems.Count == 1 ? List.SelectedItems[0].Tag as SmartDevice : null; }
        }

        public void Select(string name)
        {
            foreach (ListViewItem i in List.Items)
                if (string.Equals(i.Text, name, StringComparison.OrdinalIgnoreCase))
                {
                    i.Selected = true;
                    i.EnsureVisible();
                    return;
                }
        }

        public void Show(List<SmartDevice> devices)
        {
            all = devices;
            SmartSummary s = SmartFleet.Summarize(devices ?? new List<SmartDevice>(), now());
            reporting.SetCount(s.Reporting, false);
            restart.SetCount(s.RestartPending, s.RestartPending > 0);
            overdue.SetCount(s.Overdue, s.Overdue > 0);
            health.SetCount(s.Health, s.Health > 0);
            errors.SetCount(s.Errors, s.Errors > 0);
            silent.SetCount(s.NotReporting, s.NotReporting > 0);
            tools.SetCount(s.Conflicts, s.Conflicts > 0);
            reportOnly.SetCount(s.ReportOnly, false);
            approval.SetCount(s.AwaitingApproval, s.AwaitingApproval > 0);
            secureBoot.SetCount(s.SecureBoot, s.SecureBoot > 0);
            Fill();
        }

        public void Fill()
        {
            DateTime at = now();
            SmartDevice had = Selected;
            Shown = new List<SmartDevice>();
            filling = true;
            List.BeginUpdate();
            List.Items.Clear();
            if (all != null)
            {
                Shown = SmartFleet.Filter(all, Filter.SelectedIndex, RingFilter.SelectedIndex, Search.Text, at);
                int col = sort;
                bool desc = descending;
                Shown.Sort(delegate (SmartDevice a, SmartDevice b)
                {
                    if (col >= 0) return SmartFleet.Compare(a, b, col, desc);
                    int c = Approval(a).CompareTo(Approval(b));
                    if (c == 0) return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                    return desc ? -c : c;
                });
                foreach (SmartDevice d in Shown)
                {
                    Pv1Status st = d.Status;
                    ListViewItem i = AdminUi.Row(d, d.Name, d.Model ?? "", SmartFleet.RingText(d), st == null ? "" : st.Schedule ?? "",
                        st == null ? "" : FleetView.N(st.Waiting.GetValueOrDefault()), st == null || !st.AwaitingApproval.HasValue ? "" : FleetView.N(st.AwaitingApproval.Value),
                        SmartFleet.DeadlineText(d, at), st == null ? "" : FleetView.N(st.Health.GetValueOrDefault()), SmartFleet.ConflictsText(d), SmartFleet.BiosText(d), SmartFleet.LastRunText(d),
                        SmartFleet.SecureBootText(d), st == null ? "No status line" : st.Error ?? "");
                    if (SmartFleet.IsOverdue(d, at) || SmartFleet.HasHealth(d) || SmartFleet.HasError(d)) i.ForeColor = Theme.ErrFg;
                    else if (SmartFleet.IsStale(d, at.ToUniversalTime()) || SmartFleet.HasConflicts(d)) i.ForeColor = Theme.WarnFg;
                    List.Items.Add(i);
                    if (had != null && had.Name == d.Name) i.Selected = true;
                }
            }
            List.EndUpdate();
            ListKit.Fit(List);
            filling = false;
            count.Text = all == null ? "" : (Shown.Count == all.Count ? FleetView.N(Shown.Count) + " devices" : FleetView.N(Shown.Count) + " of " + FleetView.N(all.Count) + " devices");
            Export.Enabled = Shown.Count > 0;
            if (SelectionChanged != null) SelectionChanged();
        }

        static int Approval(SmartDevice d) { return d.Status == null ? 0 : d.Status.AwaitingApproval.GetValueOrDefault(); }

        static Theme Theme { get { return Dlg.Cur; } }
    }
}
