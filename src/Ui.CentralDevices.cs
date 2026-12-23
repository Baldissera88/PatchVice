namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Windows.Forms;

    // The Devices tab: every report of the store, with the list of the Fleet page, and the plan of the chosen PC.
    public sealed partial class CentralPage
    {
        readonly PageStack devicesView = new PageStack();
        Label lblDeviceSummary, lblPcHead, lblPcDetail;
        SmartDeviceList deviceList;
        ListView lvPlan, lvRecent;
        Button btnOpenRemote, btnRemoveReport;

        void BuildDevicesTab()
        {
            lblDeviceSummary = AdminUi.Line("", null, wraps);
            lblDeviceSummary.Font = Fonts.UiSemibold;
            deviceList = new SmartDeviceList(delegate { return Now; }, wraps, "central-devices.csv", SaveDevicesCsv);
            devicesView.Add(Parts.CardOf("PCs that report to the store", lblDeviceSummary, deviceList.Chips));
            devicesView.Add(deviceList.Card);

            lblPcHead = AdminUi.Line("", null, wraps);
            lblPcHead.Font = Fonts.UiSemibold;
            lblPcDetail = AdminUi.Note("", wraps);
            btnOpenRemote = AdminUi.Button("Open in Remote PC", "Read this PC over the network on the Remote PC page", delegate { OpenInRemote(); });
            btnRemoveReport = AdminUi.Button("Remove the report", "Remove the report of a PC that is gone from the store", delegate { RemoveReport(); });
            lvPlan = AdminUi.List("What waits on the chosen PC and why", 210, 3, false, "Update|260", "Kind|80", "State|170", "Why|330", "From|90");
            lvRecent = AdminUi.List("Recent installs and failures of the chosen PC", 150, 0, false, "Update|300", "Version|150", "When|130", "Result|120");
            Label waits = AdminUi.Line("What waits and why", null, wraps);
            waits.Font = Fonts.UiSemibold;
            Label recent = AdminUi.Line("Installed and failed in the last 14 days", null, wraps);
            recent.Font = Fonts.UiSemibold;
            devicesView.Add(Parts.CardOf("The chosen PC", lblPcHead, lblPcDetail, Parts.Wrap(btnOpenRemote, btnRemoveReport), waits, lvPlan, recent, lvRecent));
            deviceList.SelectionChanged += ShowPlan;
        }

        void SaveDevicesCsv(string csv, string what)
        {
            string[] p = what.Split('|');
            string path = AdminUi.SaveCsvPath(FindForm(), p[1]);
            if (path == null) return;
            try
            {
                System.IO.File.WriteAllText(path, csv, new System.Text.UTF8Encoding(true));
                Usage.Count(UsageCounters.ReportExport);
                ShowDone("Saved " + p[0] + " to " + System.IO.Path.GetFileName(path) + ".", OpenFolderAction(path, "Show in folder"));
            }
            catch (Exception ex) { ShowFailed("Saving the CSV file", ex); }
        }

        void FillDevicesTab()
        {
            string missing = Missing("reports");
            lblDeviceSummary.Text = missing ?? (reports == null ? "" : reports.Summary());
            deviceList.Show(reports == null ? null : reports.Devices());
            ShowPlan();
        }

        FleetReport SelectedReport()
        {
            SmartDevice d = deviceList.Selected;
            return d == null || reports == null ? null : reports.Find(d.Name);
        }

        void ShowPlan()
        {
            if (lvPlan == null) return;
            FleetReport r = SelectedReport();
            DateTime now = Now;
            lvPlan.BeginUpdate();
            lvPlan.Items.Clear();
            lvRecent.BeginUpdate();
            lvRecent.Items.Clear();
            if (r == null)
            {
                lblPcHead.Text = "Select a PC above to see its plan.";
                lblPcDetail.Text = "";
            }
            else
            {
                lblPcHead.Text = r.Device + (string.IsNullOrEmpty(r.Model) ? "" : "  -  " + r.Model);
                string detail = "Report written " + FleetView.When(r.Written.ToLocalTime()) + ".";
                if (!string.IsNullOrEmpty(r.Summary)) detail += " " + r.Summary;
                if (!string.IsNullOrEmpty(r.Error)) detail += " Last problem: " + r.Error;
                string old = StaleNote(r, NowUtc);
                if (old != null) detail += " " + old;
                lblPcDetail.Text = detail;
                // The same groups and words as on the Smart updates page of the PC.
                foreach (KeyValuePair<WaitReason, List<PlannedUpdate>> g in SmartPageText.Groups(CentralReports.Plan(r)))
                    foreach (PlannedUpdate p in g.Value)
                        lvPlan.Items.Add(AdminUi.Row(p, p.Finding.Update.Title, SmartPageText.KindLabel(p.Finding.Update.Kind), SmartPageText.ReasonLabel(g.Key), p.Text ?? "",
                            p.NotBefore.HasValue ? p.NotBefore.Value.ToString("ddd d MMM", CultureInfo.InvariantCulture) : ""));
                foreach (FleetReportRecent e in r.Recent)
                {
                    ListViewItem i = AdminUi.Row(e, string.IsNullOrEmpty(e.Title) ? e.Key : e.Title, e.Version ?? "",
                        e.When.ToLocalTime().ToString("d MMM HH:mm", CultureInfo.InvariantCulture), CentralReports.ResultText(e.Result));
                    if (e.Result != FleetReportRecent.Installed) i.ForeColor = Dlg.Cur.ErrFg;
                    lvRecent.Items.Add(i);
                }
                if (lvPlan.Items.Count == 0) lblPcDetail.Text += " Nothing waits on this PC.";
            }
            lvPlan.EndUpdate();
            lvRecent.EndUpdate();
            ListKit.Fit(lvPlan);
            ListKit.Fit(lvRecent);
            btnOpenRemote.Enabled = r != null;
            btnRemoveReport.Enabled = r != null;
            btnRemoveReport.Visible = actions.RemoveReports;
        }

        public const int StaleReportDays = 7;

        // 1.5 review: on a file share a report can only be replaced by the computer account that wrote it. A PC that was set up
        // again or joined the domain again has a new account, so its old report stays until it is removed here.
        public static string StaleNote(FleetReport r, DateTime nowUtc)
        {
            if (r == null) return null;
            double days = (nowUtc - r.Written.ToUniversalTime()).TotalDays;
            if (days <= StaleReportDays) return null;
            return "This report has not changed for " + FleetView.N((int)days) + " days. The PC may be off or gone. If it was set up again or joined the domain again, remove the report here: on a file share the PC cannot replace a report that its old computer account wrote.";
        }

        public void SelectDevice(string name)
        {
            deviceList.Select(name);
            ShowPlan();
        }

        void OpenInRemote()
        {
            FleetReport r = SelectedReport();
            if (r != null) Go(PageIds.Remote, Handoff.ForPath(r.Device));
        }

        void RemoveReport()
        {
            FleetReport r = SelectedReport();
            if (r == null || store == null || IsBusy || !actions.RemoveReports) return;
            string name = r.Device;
            string text = "Remove the report of " + name + " from the central store? Do this for a PC that is gone, or for a PC that was set up again or joined the domain again and no longer updates its report. A PC that still runs PatchVice writes a new report at its next run.";
            if (Ask("Remove the report of " + name + "?", text, new string[] { "Remove the report", "Cancel" }) != 0) return;
            ICentralStore from = store;
            string problem = null;
            Action work = delegate
            {
                try { CentralActions.RefuseWhenReadOnly(); from.Delete(CentralPart.Status, name + ".json"); } // 1.5 review
                catch (CentralException ex) { problem = ex.Message; }
            };
            Action after = delegate
            {
                if (from != store) return;
                if (problem != null) { ShowResult(ResultKind.Failed, "The report was not removed.", problem); return; }
                if (reports != null)
                {
                    reports.Reports.RemoveAll(delegate (FleetReport x) { return x.Device == name; });
                    reports.Files.Remove(name);
                    reports.Listed = Math.Max(0, reports.Listed - 1);
                }
                FillAll();
                ShowDone("Removed the report of " + name + ".");
            };
            if (from is MemoryCentralStore) { work(); after(); }
            else Run("Removing the report of " + name, work, after);
        }

        void ShotDevices()
        {
            if (deviceList.List.Items.Count == 0) return;
            // The PC with the most to show.
            string best = null;
            int most = 0;
            foreach (SmartDevice d in deviceList.Shown)
            {
                FleetReport r = reports.Find(d.Name);
                if (r == null) continue;
                int score = Math.Min(3, r.Items.Count) * 2 + Math.Min(3, r.Recent.Count) + (r.Items.Count > 0 && r.Recent.Count > 0 ? 10 : 0);
                if (score > most) { most = score; best = d.Name; }
            }
            if (best != null) { SelectDevice(best); return; }
            deviceList.List.Items[0].Selected = true;
        }
    }
}
