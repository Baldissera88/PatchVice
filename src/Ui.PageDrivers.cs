namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Windows.Forms;

    // Drivers: every device of this PC with its driver, and which of them the vendor has a newer driver for.
    public sealed class DriversPage : PcListPage
    {
        readonly ListBar bar;
        readonly ListView list;
        readonly NoticeBar notScanned;
        readonly FlatButton copy, export, show;
        List<InstalledDriver> shown = new List<InstalledDriver>();

        public override string Id { get { return PageIds.Drivers; } }
        public override string Title { get { return "Drivers"; } }
        public override string Hint { get { return "The drivers installed on this PC, and which ones the vendor has a newer version of."; } }

        public DriversPage()
        {
            bar = new ListBar("Filter drivers (Ctrl+F)", "Only with an update");
            bar.Search.Box.TextChanged += delegate { Fill(); };
            bar.Toggle.CheckedChanged += delegate { Fill(); };
            copy = bar.Add(LocalUi.Head("Copy rows", Glyph.Copy, false, delegate { PcLists.CopySelection(list); }));
            export = bar.Add(LocalUi.Head("Export CSV", Glyph.Save, false, delegate { ExportCsv("PatchVice-drivers", delegate (string sep) { return PcReport.DriversCsv(shown, sep); }); }));
            show = bar.Add(LocalUi.Head("Show the update", Glyph.Forward, false, delegate { ShowUpdate(); }));
            copy.AccessibleName = "Copy the selected drivers";
            export.AccessibleName = "Export the drivers to a CSV file";
            show.AccessibleName = "Show the update for the selected driver";
            notScanned = new NoticeBar("This PC has not been read yet.", Chips.Accent, Glyph.Info, "Scan now", delegate { ScanNow(false, null); });
            notScanned.Visible = false;

            list = PcLists.Make("Drivers", 7, "Device|250", "Class|80", "Provider|125", "Version|105", "Date|100", "Update|125", "INF|85", "Hardware id|200");
            list.Dock = DockStyle.Fill;
            list.SelectedIndexChanged += delegate { UpdateButtons(); };
            list.DoubleClick += delegate { ShowUpdate(); };
            list.KeyDown += delegate (object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { ShowUpdate(); e.Handled = true; e.SuppressKeyPress = true; } };
            Body.Controls.Add(list);
            Stack.Add(notScanned);
            Stack.Add(bar);
            Stack.Gap = Dpi.S(10);
            Finish();
            Fill();
        }

        public override void Activate(ShellContext ctx, string state)
        {
            base.Activate(ctx, state);
            PreloadDemo();
            Fill();
        }

        protected override void OnScanChanged() { Fill(); }

        public override void RefreshPage() { Fill(); }

        public override void FocusFirst() { list.Focus(); }

        public override bool FocusSearch()
        {
            bar.Search.Box.Focus();
            bar.Search.Box.SelectAll();
            return true;
        }

        void Fill()
        {
            DeviceInfo d = ScanState.Device;
            ScanResult r = Scan;
            IEnumerable<UpdateFinding> findings = r != null ? r.Findings : null;
            shown = PcFilters.Drivers(d != null ? d.Drivers : null, findings, bar.Search.Text, bar.Toggle.Checked);
            List<ListViewItem> items = new List<ListViewItem>();
            int withUpdate = 0;
            foreach (InstalledDriver x in shown)
            {
                UpdateFinding f = PcFilters.UpdateFor(x, findings);
                if (f != null) withUpdate++;
                string hw = x.HardwareIds != null && x.HardwareIds.Count > 0 ? x.HardwareIds[0] : "";
                string upd = f != null ? "New " + f.Update.Version : "";
                ListViewItem it = PcLists.Row(x, x.DeviceName, x.DeviceClass, x.Provider, x.DriverVersion, PcLists.DateCell(x.DriverDate), upd, x.InfName, hw);
                if (f != null) it.ForeColor = Dlg.Cur.Accent;
                items.Add(it);
            }
            PcLists.Fill(list, items);
            int all = d != null ? d.Drivers.Count : 0;
            bar.Count = d == null ? (ScanState.Scanning ? "Reading this PC..." : "") : shown.Count == all
                ? all + (all == 1 ? " driver" : " drivers") + ", " + withUpdate + " with an update"
                : shown.Count + " of " + all + " drivers, " + withUpdate + " with an update";
            notScanned.Visible = d == null && !ScanState.Scanning;
            export.Enabled = shown.Count > 0;
            UpdateButtons();
            Stack.Place();
        }

        UpdateFinding Selected()
        {
            if (list.SelectedItems.Count == 0) return null;
            ScanResult r = Scan;
            return r == null ? null : PcFilters.UpdateFor(list.SelectedItems[0].Tag as InstalledDriver, r.Findings);
        }

        void UpdateButtons()
        {
            copy.Enabled = list.SelectedItems.Count > 0;
            show.Enabled = Selected() != null;
        }

        void ShowUpdate()
        {
            UpdateFinding f = Selected();
            if (f == null) return;
            Go(PageIds.Updates, Hand(PcHandoff.ShowUpdate, f.Update.Id));
        }

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            l.Add(new PageCommand("Filter the drivers", "Ctrl+F", delegate { FocusSearch(); }));
            l.Add(new PageCommand("Show only drivers with an update", "Toggle", delegate { bar.Toggle.Checked = !bar.Toggle.Checked; }));
            l.Add(new PageCommand("Export the drivers to CSV", "A file for Excel", delegate { if (export.Enabled) ExportCsv("PatchVice-drivers", delegate (string sep) { return PcReport.DriversCsv(shown, sep); }); }));
            l.Add(new PageCommand("Scan this PC", "Read the drivers again", delegate { ScanNow(false, null); }));
            return l;
        }

        public override void Shot(ShotRequest r)
        {
            PreloadDemo();
            if (r != null && r.Select == "updates") bar.Toggle.Checked = true;
            Fill();
            if (list.Items.Count > 0 && (r == null || r.Select != "updates")) { list.Items[0].Selected = true; }
        }
    }
}
