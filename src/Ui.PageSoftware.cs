namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Windows.Forms;

    // Software: the vendor's utilities for this PC with their updates, and the apps installed on it.
    public sealed class SoftwarePage : PcListPage
    {
        readonly ListBar bar;
        readonly ListView vendor, apps;
        readonly NoticeBar note, notScanned;
        readonly Label vendorTitle = new Label(), appsTitle = new Label();
        readonly FlatButton copy, export, show;
        List<InstalledApp> shownApps = new List<InstalledApp>();

        public override string Id { get { return PageIds.Software; } }
        public override string Title { get { return "Software"; } }
        public override string Hint { get { return "Vendor software and utilities for this PC, with their versions."; } }

        public SoftwarePage()
        {
            bar = new ListBar("Filter software (Ctrl+F)", null);
            bar.Search.Box.TextChanged += delegate { Fill(); };
            copy = bar.Add(LocalUi.Head("Copy rows", Glyph.Copy, false, delegate { CopyRows(); }));
            export = bar.Add(LocalUi.Head("Export apps to CSV", Glyph.Save, false, delegate { ExportCsv("PatchVice-apps", delegate (string sep) { return PcReport.AppsCsv(shownApps, sep); }); }));
            show = bar.Add(LocalUi.Head("Show the update", Glyph.Forward, false, delegate { ShowUpdate(); }));
            copy.AccessibleName = "Copy the selected rows";
            export.AccessibleName = "Export the installed apps to a CSV file";
            show.AccessibleName = "Show the selected update";
            note = new NoticeBar("Updates for other apps, such as browsers and tools, through winget are planned. Today PatchVice updates the software that the PC maker provides.", Chips.Accent, Glyph.Info, null, null);
            notScanned = new NoticeBar("This PC has not been read yet.", Chips.Accent, Glyph.Info, "Scan now", delegate { ScanNow(false, null); });
            notScanned.Visible = false;

            vendorTitle.Font = Fonts.UiSemibold;
            vendorTitle.AutoSize = false;
            appsTitle.Font = Fonts.UiSemibold;
            appsTitle.AutoSize = false;

            vendor = PcLists.Make("Vendor software", 5, "Name|290", "Installed|100", "New|100", "Size|80", "Status|90", "Why|300");
            vendor.Dock = DockStyle.Top;
            vendor.Height = Dpi.S(30) + Dpi.S(28) * 3 + Dpi.S(6);
            vendor.SelectedIndexChanged += delegate { UpdateButtons(); };
            vendor.DoubleClick += delegate { ShowUpdate(); };
            apps = PcLists.Make("Installed apps", 2, "Name|340", "Version|150", "Publisher|260");
            apps.Dock = DockStyle.Fill;
            apps.SelectedIndexChanged += delegate { UpdateButtons(); };

            Body.Controls.Add(apps);
            Body.Controls.Add(appsTitle);
            Body.Controls.Add(vendor);
            Body.Controls.Add(vendorTitle);
            vendorTitle.Dock = DockStyle.Top;
            vendorTitle.Height = Dpi.S(30);
            vendorTitle.TextAlign = ContentAlignment.BottomLeft;
            appsTitle.Dock = DockStyle.Top;
            appsTitle.Height = Dpi.S(36);
            appsTitle.TextAlign = ContentAlignment.BottomLeft;
            // Fill is first, then the tops from the lowest to the highest.
            apps.BringToFront();
            Stack.Add(notScanned);
            Stack.Add(bar);
            Stack.Add(note);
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

        public override void FocusFirst() { (vendor.Items.Count > 0 ? vendor : apps).Focus(); }

        public override bool FocusSearch()
        {
            bar.Search.Box.Focus();
            bar.Search.Box.SelectAll();
            return true;
        }

        List<UpdateFinding> VendorItems()
        {
            List<UpdateFinding> l = new List<UpdateFinding>();
            ScanResult r = Scan;
            if (r == null) return l;
            string q = bar.Search.Text;
            foreach (UpdateFinding f in r.Findings)
            {
                if (f.Update.Kind != UpdateKind.Software && f.Update.Kind != UpdateKind.Dock && f.Update.Kind != UpdateKind.Other) continue;
                if (f.State == UpdateState.NotApplicable) continue;
                if (PcText.Matches(f, q)) l.Add(f);
            }
            return l;
        }

        void Fill()
        {
            DeviceInfo d = ScanState.Device;
            List<UpdateFinding> items = VendorItems();
            List<ListViewItem> rows = new List<ListViewItem>();
            foreach (UpdateFinding f in items)
            {
                string vc = f.State == UpdateState.Available ? f.Update.Version : "";
                string size = PcText.FormatSize(f.Update.Size);
                ListViewItem it = PcLists.Row(f, f.Update.Title, f.InstalledVersion ?? "", vc, size + (size.Length > 0 ? "\u0001" + f.Update.Size.ToString("D15") : ""), PcText.StateText(f.State), PcText.WhyText(f));
                if (f.State == UpdateState.Available) it.ForeColor = Dlg.Cur.Accent;
                rows.Add(it);
            }
            PcLists.Fill(vendor, rows);
            vendor.Height = Dpi.S(30) + Dpi.S(28) * Math.Max(2, Math.Min(6, rows.Count)) + Dpi.S(6);
            int news = items.FindAll(delegate (UpdateFinding f) { return f.State == UpdateState.Available; }).Count;
            vendorTitle.Text = "From the PC maker" + (items.Count > 0 ? "  (" + news + " new)" : "");

            shownApps = PcFilters.Apps(d != null ? d.Apps : null, bar.Search.Text);
            List<ListViewItem> arows = new List<ListViewItem>();
            foreach (InstalledApp a in shownApps) arows.Add(PcLists.Row(a, a.Name, a.Version, a.Publisher));
            PcLists.Fill(apps, arows);
            int total = d != null ? d.Apps.Count : 0;
            appsTitle.Text = "Installed on this PC  (" + (shownApps.Count == total ? total.ToString() : shownApps.Count + " of " + total) + ")";
            bar.Count = d == null ? (ScanState.Scanning ? "Reading this PC..." : "") : news + (news == 1 ? " update" : " updates") + " for the PC maker's software";
            notScanned.Visible = d == null && !ScanState.Scanning;
            export.Enabled = shownApps.Count > 0;
            UpdateButtons();
            Stack.Place();
        }

        UpdateFinding SelectedUpdate()
        {
            if (vendor.SelectedItems.Count == 0) return null;
            return vendor.SelectedItems[0].Tag as UpdateFinding;
        }

        void UpdateButtons()
        {
            copy.Enabled = vendor.SelectedItems.Count > 0 || apps.SelectedItems.Count > 0;
            show.Enabled = SelectedUpdate() != null;
        }

        void CopyRows()
        {
            ListView lv = apps.Focused || vendor.SelectedItems.Count == 0 ? apps : vendor;
            PcLists.CopySelection(lv);
        }

        void ShowUpdate()
        {
            UpdateFinding f = SelectedUpdate();
            if (f == null) return;
            Go(PageIds.Updates, Hand(PcHandoff.ShowUpdate, f.Update.Id));
        }

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            l.Add(new PageCommand("Filter the software", "Ctrl+F", delegate { FocusSearch(); }));
            l.Add(new PageCommand("Export the installed apps to CSV", "A file for Excel", delegate { if (export.Enabled) ExportCsv("PatchVice-apps", delegate (string sep) { return PcReport.AppsCsv(shownApps, sep); }); }));
            l.Add(new PageCommand("Scan this PC", "Read the apps again", delegate { ScanNow(false, null); }));
            return l;
        }

        public override void Shot(ShotRequest r)
        {
            PreloadDemo();
            Fill();
            if (vendor.Items.Count > 0) vendor.Items[0].Selected = true;
        }
    }
}
