namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Windows.Forms;

    // History: what PatchVice installed on this PC, when, and how it ended.
    public sealed class HistoryPage : PcListPage
    {
        readonly ListBar bar;
        readonly ListView list;
        readonly FlatButton openLog, logVice, export, ticket, copy, rollback;
        List<HistoryEntry> all = new List<HistoryEntry>();
        List<HistoryEntry> shown = new List<HistoryEntry>();

        public override string Id { get { return PageIds.History; } }
        public override string Title { get { return "History"; } }
        public override string Hint { get { return "What PatchVice installed on this PC, when, and how it ended."; } }

        public HistoryPage()
        {
            bar = new ListBar("Filter history (Ctrl+F)", "Only problems and restarts");
            bar.Search.Box.TextChanged += delegate { Fill(); };
            bar.Toggle.CheckedChanged += delegate { Fill(); };
            openLog = bar.Add(LocalUi.Head("Open the log", Glyph.Open, false, delegate { OpenSelectedLog(); }));
            logVice = bar.Add(LocalUi.Head("Open in LogVice", Glyph.Browse, false, delegate { OpenInLogVice(SelectedLog()); }));
            // 1.3 rollback (marked edit): put the earlier driver back.
            rollback = bar.Add(LocalUi.Head("Roll back", Glyph.Back, false, delegate { RollBackSelected(); }));
            rollback.AccessibleName = "Put the earlier driver back for the selected install";
            copy = bar.Add(LocalUi.Head("Copy rows", Glyph.Copy, false, delegate { PcLists.CopySelection(list); }));
            ticket = bar.Add(LocalUi.Head("Copy for ticket", Glyph.Text, false, delegate { CopyHistoryTicket(); }));
            export = bar.Add(LocalUi.Head("Export CSV", Glyph.Save, false, delegate { ExportCsv("PatchVice-history", delegate (string sep) { return PcReport.HistoryCsv(shown, sep); }); }));
            openLog.AccessibleName = "Open the log of the selected install";
            logVice.AccessibleName = "Open the log of the selected install in LogVice";
            copy.AccessibleName = "Copy the selected rows";
            ticket.AccessibleName = "Copy the history as text for a ticket";
            export.AccessibleName = "Export the history to a CSV file";

            list = PcLists.Make("Install history", 5, "When|140", "Update|260", "Kind|80", "Version|160", "Result|170", "Note|300");
            list.Dock = DockStyle.Fill;
            list.SelectedIndexChanged += delegate { UpdateButtons(); };
            list.DoubleClick += delegate { OpenSelectedLog(); };
            list.KeyDown += delegate (object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { OpenSelectedLog(); e.Handled = true; e.SuppressKeyPress = true; } };
            Body.Controls.Add(list);
            Stack.Add(bar);
            Stack.Gap = Dpi.S(10);
            Finish();
            Load();
        }

        public override void Activate(ShellContext ctx, string state)
        {
            base.Activate(ctx, state);
            PreloadDemo();
            Load();
        }

        // The scan ended or the install ended: the history may have a new line.
        protected override void OnScanChanged() { Load(); }

        public override void RefreshPage() { Load(); }

        public override void FocusFirst() { list.Focus(); }

        public override bool FocusSearch()
        {
            bar.Search.Box.Focus();
            bar.Search.Box.SelectAll();
            return true;
        }

        void Load()
        {
            all = PcService.ReadHistory(500);
            Fill();
        }

        void Fill()
        {
            shown = PcFilters.History(all, bar.Search.Text, bar.Toggle.Checked);
            List<ListViewItem> items = new List<ListViewItem>();
            foreach (HistoryEntry h in shown)
            {
                string ver = string.IsNullOrEmpty(h.FromVersion) ? (h.ToVersion ?? "") : h.FromVersion + " -> " + (h.ToVersion ?? "");
                string when = h.Time.ToString("d MMM yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture) + "\u0001" + h.Time.ToString("yyyyMMddHHmmss");
                ListViewItem it = PcLists.Row(h, when, h.Title, h.Kind, ver, PcText.ResultText(h.Result), h.Message);
                int tone = PcText.ResultTone(h.Result);
                Theme t = Dlg.Cur;
                if (tone == 2) it.ForeColor = t.ErrFg;
                else if (tone == 1) it.ForeColor = t.WarnFg;
                items.Add(it);
            }
            PcLists.Fill(list, items);
            bar.Count = all.Count == 0 ? "Nothing has been installed by PatchVice on this PC yet."
                : shown.Count == all.Count ? all.Count + (all.Count == 1 ? " install" : " installs") : shown.Count + " of " + all.Count + " installs";
            ticket.Enabled = shown.Count > 0;
            export.Enabled = shown.Count > 0;
            UpdateButtons();
            Stack.Place();
        }

        string SelectedLog()
        {
            if (list.SelectedItems.Count == 0) return null;
            HistoryEntry h = list.SelectedItems[0].Tag as HistoryEntry;
            return h != null ? h.LogFile : null;
        }

        void UpdateButtons()
        {
            bool one = list.SelectedItems.Count > 0;
            copy.Enabled = one;
            openLog.Enabled = one && !string.IsNullOrEmpty(SelectedLog());
            logVice.Enabled = openLog.Enabled;
            rollback.Enabled = one && RollbackService.HasUsableRecord(list.SelectedItems[0].Tag as HistoryEntry);
        }

        // 1.3 rollback (marked edit).
        void RollBackSelected()
        {
            if (list.SelectedItems.Count == 0) return;
            HistoryEntry h = list.SelectedItems[0].Tag as HistoryEntry;
            if (!RollbackService.HasUsableRecord(h)) return;
            if (Demo) { ShowResult(ResultKind.Info, "Rolling back is not available in the demo.", ""); return; }
            RollbackService svc = RollbackCli.NewService();
            RollbackPlan plan = svc.Plan(h);
            if (!plan.Can) { ShowResult(ResultKind.Failed, "This cannot be rolled back.", plan.Reason); return; }
            string text = "PatchVice puts driver " + plan.Record.Version + " back on this device, in place of " + (h.ToVersion ?? "the newer one") + ".\n\n" + string.Join("\n", plan.Warnings.ToArray());
            if (Dlg.Choose(FindForm(), "Roll back this driver?", text, "Roll back", "Cancel") != 0) return;
            Log("Rolling back " + (h.Title ?? h.Id) + ".");
            Dlg.Work(this, delegate { return svc.Execute(h, true); }, delegate (RollbackOutcome o)
            {
                Load();
                if (o.Success) ShowDone(o.Message, string.Join(" ", o.Warnings.ToArray()));
                else ShowResult(ResultKind.Failed, "The driver was not rolled back.", o.Message);
            }, delegate (Exception ex) { ShowFailed("Rolling back", ex); });
        }

        void OpenSelectedLog()
        {
            string log = SelectedLog();
            if (string.IsNullOrEmpty(log)) return;
            if (Demo) { OpenPath(log); return; }
            if (!File.Exists(log)) { ShowResult(ResultKind.Failed, "The log file is not there any more.", log, new ResultAction("Open log folder", Glyph.Folder, delegate { OpenLogFolder(); })); return; }
            OpenPath(log);
        }

        void CopyHistoryTicket()
        {
            DeviceInfo d = ScanState.Device;
            string pc = d != null && !string.IsNullOrEmpty(d.ComputerName) ? d.ComputerName : Environment.MachineName;
            if (Menus.Copy(PcReport.HistoryTicket(pc, shown))) { Log("Copied the history for a ticket."); if (Host != null) Host.Note("Copied for the ticket."); }
        }

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            l.Add(new PageCommand("Filter the history", "Ctrl+F", delegate { FocusSearch(); }));
            l.Add(new PageCommand("Export the history to CSV", "A file for Excel", delegate { if (export.Enabled) ExportCsv("PatchVice-history", delegate (string sep) { return PcReport.HistoryCsv(shown, sep); }); }));
            l.Add(new PageCommand("Copy the history for a ticket", "A short text", delegate { CopyHistoryTicket(); }));
            l.Add(new PageCommand("Open the log folder", "The logs of the installs", delegate { OpenLogFolder(); }));
            return l;
        }

        public override void Shot(ShotRequest r)
        {
            PreloadDemo();
            Load();
            if (list.Items.Count > 0) list.Items[0].Selected = true;
        }
    }
}
