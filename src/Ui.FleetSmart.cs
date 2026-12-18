namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.IO;
    using System.Text;
    using System.Windows.Forms;

    // The Smart updates tab of the Fleet page: the status that the remediation "PatchVice Smart updates status" reports from
    // every PC (rings, waiting updates, restarts that are due, health problems). It only reads.
    public sealed partial class FleetPage
    {
        readonly PageStack smartView = new PageStack();
        List<SmartScript> smartScripts;
        SmartScript smartScript;
        List<SmartDevice> smartDevices;
        List<SmartDevice> smartShown = new List<SmartDevice>();
        DateTime smartReadAt;
        int smartSort;
        bool smartDescending;
        ComboBox cmbSmartScript, cmbSmartFilter, cmbSmartRing;
        TextBox txtSmartSearch;
        Button btnSmartScripts, btnSmartRead, btnSmartExport;
        Label lblSmartSummary, lblSmartNote, lblSmartCount;
        StatChip chipSmartReporting, chipSmartRestart, chipSmartOverdue, chipSmartHealth, chipSmartErrors, chipSmartSilent, chipSmartTools, chipSmartReportOnly, chipSmartSecureBoot;
        ListView lvSmart;
        bool smartFilling;

        DateTime SmartNow { get { return demo ? DemoFleet.Now : DateTime.Now; } }

        void BuildSmart()
        {
            lblSmartSummary = AdminUi.Line("", null, wraps);
            lblSmartSummary.Font = Fonts.UiSemibold;
            chipSmartReporting = new StatChip("Devices reporting", 0);
            chipSmartRestart = new StatChip("Restart pending", 1);
            chipSmartOverdue = new StatChip("Restart overdue", 2);
            chipSmartHealth = new StatChip("Health problems", 2);
            chipSmartErrors = new StatChip("Errors", 2);
            chipSmartSilent = new StatChip("Not reporting in 3 days", 1);
            chipSmartTools = new StatChip("Other update tools", 1);
            chipSmartReportOnly = new StatChip("Report only", 0);
            chipSmartSecureBoot = new StatChip("Secure Boot certificates not done", 1); // 1.4 (A)
            StatChip[] chips = { chipSmartReporting, chipSmartRestart, chipSmartOverdue, chipSmartHealth, chipSmartErrors, chipSmartSilent, chipSmartTools, chipSmartReportOnly, chipSmartSecureBoot };
            foreach (StatChip c in chips)
            {
                c.TabStop = false;
                c.Cursor = Cursors.Default;
                c.AccessibleName = c.Label;
                c.AccessibleRole = AccessibleRole.StaticText;
                c.Selected = false;
            }
            Control what = AdminUi.Note("Smart updates install drivers, firmware, BIOS and vendor software in rings and collect restarts into one window. Each PC reports its status to an Intune remediation that only reads (Report-PatchViceSmartStatus.ps1, made on the Packages page, Smart updates rollout). This tab reads those reports. Nothing is changed in your tenant from here.", wraps);
            cmbSmartScript = AdminUi.Combo("The remediation that reports the Smart updates status");
            cmbSmartScript.Width = Dpi.S(320);
            cmbSmartScript.SelectedIndexChanged += delegate
            {
                if (smartFilling) return;
                smartScript = cmbSmartScript.SelectedIndex >= 0 && smartScripts != null && cmbSmartScript.SelectedIndex < smartScripts.Count ? smartScripts[cmbSmartScript.SelectedIndex] : null;
                SyncSmart();
            };
            btnSmartScripts = AdminUi.Button("Find the remediations", "Read the remediations of the tenant", delegate { ReadSmartScripts(false); });
            btnSmartRead = AdminUi.Primary("Read the status", "Read the status of every PC from the chosen remediation", delegate { ReadSmartStatus(); });
            lblSmartNote = AdminUi.Note("", wraps);
            smartView.Add(Parts.CardOf("Smart updates in your fleet", what, lblSmartSummary, Parts.Wrap(chips),
                Parts.Wrap(AdminUi.Caption("Remediation"), cmbSmartScript, btnSmartScripts, btnSmartRead), lblSmartNote));

            cmbSmartFilter = AdminUi.Combo("Show these devices", SmartFleet.Filters);
            cmbSmartFilter.SelectedIndex = 0;
            cmbSmartFilter.Width = Dpi.S(190);
            cmbSmartRing = AdminUi.Combo("Show the devices of this ring", SmartFleet.RingFilters);
            cmbSmartRing.SelectedIndex = 0;
            cmbSmartRing.Width = Dpi.S(110);
            txtSmartSearch = AdminUi.Text("Search the devices", "", 200);
            cmbSmartFilter.SelectedIndexChanged += delegate { FillSmart(); };
            cmbSmartRing.SelectedIndexChanged += delegate { FillSmart(); };
            txtSmartSearch.TextChanged += delegate { FillSmart(); };
            btnSmartExport = AdminUi.Button("Export...", "Export the devices shown to a CSV file", delegate { ExportSmart(); });
            lblSmartCount = AdminUi.Note("", wraps);
            lblSmartCount.Margin = new Padding(8, 6, 0, 0);
            lvSmart = AdminUi.List("Smart updates status of the devices", 380, 0, false,
                "Device|150", "Model|170", "Ring|105", "Schedule|85", "Waiting|70|r", "Restart|170", "Health|70|r", "Other update tools|170", "BIOS settings|125|r", "Last run|110", "Secure Boot certificates|140", "Error|220");
            lvSmart.ColumnClick += delegate (object s, ColumnClickEventArgs e)
            {
                if (smartSort == e.Column) smartDescending = !smartDescending; else { smartSort = e.Column; smartDescending = false; }
                FillSmart();
            };
            smartView.Add(Parts.CardOf("Devices", Parts.Wrap(AdminUi.Caption("Show"), cmbSmartFilter, cmbSmartRing, AdminUi.Caption("Search"), txtSmartSearch, btnSmartExport, lblSmartCount), lvSmart));
        }

        void SyncSmart()
        {
            if (btnSmartRead == null) return;
            btnSmartScripts.Enabled = signedIn && !IsBusy && !SignInConfig.Disabled;
            btnSmartRead.Enabled = signedIn && smartScript != null && !IsBusy && !SignInConfig.Disabled;
            btnSmartRead.Text = smartDevices == null ? "Read the status" : "Read again";
            btnSmartExport.Enabled = smartShown.Count > 0;
        }

        void MaybeReadSmart()
        {
            if (smartScripts == null && signedIn && !demo && !IsBusy && !SignInConfig.Disabled) ReadSmartScripts(true);
        }

        void FillScriptCombo()
        {
            smartFilling = true;
            cmbSmartScript.Items.Clear();
            int pick = -1;
            if (smartScripts != null)
                for (int i = 0; i < smartScripts.Count; i++)
                {
                    cmbSmartScript.Items.Add(smartScripts[i].Name + (string.IsNullOrEmpty(smartScripts[i].Version) ? "" : " (version " + smartScripts[i].Version + ")"));
                    if (smartScript != null && smartScripts[i].Id == smartScript.Id) pick = i;
                }
            if (pick < 0 && smartScripts != null) pick = smartScripts.IndexOf(SmartFleet.AutoPick(smartScripts));
            if (pick >= 0) cmbSmartScript.SelectedIndex = pick;
            smartFilling = false;
            smartScript = pick >= 0 ? smartScripts[pick] : null;
        }

        void ReadSmartScripts(bool thenStatus)
        {
            if (IsBusy) return;
            if (demo)
            {
                smartScripts = DemoFleetSmart.Scripts();
                FillScriptCombo();
                SyncSmart();
                if (thenStatus) ReadSmartStatus();
                return;
            }
            if (!SignInState.SignedIn)
            {
                SignInDialog.Show(FindForm(), false);
                if (!SignInState.SignedIn) return;
            }
            List<SmartScript> result = null;
            RunAdmin("Reading the remediations", delegate (IJob job)
            {
                job.Progress(-1, "Reading the remediations");
                result = SmartFleet.ListScripts(AdminGraphClient.ForSignedInAccount(job.Log), job.Cancel);
            }, delegate
            {
                if (result == null) return;
                smartScripts = result;
                FillScriptCombo();
                SyncSmart();
                if (smartScript == null)
                {
                    lblSmartNote.Text = "No remediation with PatchVice in its name was found. Make it on the Packages page (Smart updates rollout), add it in Intune under Devices, Scripts and remediations, then choose Find the remediations. You can also pick another remediation from the list.";
                    ShowResult(ResultKind.Info, "The status remediation is not in this tenant yet.", "Save it on the Packages page, Smart updates rollout, and add it in Intune.");
                }
                else if (thenStatus) ReadSmartStatus();
            });
        }

        void ReadSmartStatus()
        {
            SmartScript sc = smartScript;
            if (sc == null || IsBusy) return;
            if (demo)
            {
                smartDevices = DemoFleetSmart.Devices();
                smartReadAt = DemoFleet.Now;
                FillSmartAll();
                ShowDone("Read the status of " + FleetView.N(smartDevices.Count) + " devices (demo data).");
                return;
            }
            if (!SignInState.SignedIn)
            {
                SignInDialog.Show(FindForm(), false);
                if (!SignInState.SignedIn) return;
            }
            List<SmartDevice> result = null;
            RunAdmin("Reading the Smart updates status", delegate (IJob job)
            {
                job.Progress(-1, "Reading the status of the devices");
                result = SmartFleet.ReadDevices(AdminGraphClient.ForSignedInAccount(job.Log), sc.Id, job.Cancel);
            }, delegate
            {
                if (result == null) return;
                smartDevices = result;
                smartReadAt = DateTime.Now;
                FillSmartAll();
                ShowDone("Read the status of " + FleetView.N(result.Count) + " devices.");
            });
        }

        void FillSmartAll()
        {
            SmartSummary s = SmartFleet.Summarize(smartDevices ?? new List<SmartDevice>(), SmartNow);
            if (smartDevices == null)
            {
                lblSmartSummary.Text = signedIn ? "Nothing read yet. Choose Read the status." : "Sign in, then choose Read the status.";
            }
            else
            {
                lblSmartSummary.Text = FleetView.N(s.Devices) + " devices in the remediation. Read " + FleetView.When(smartReadAt) + ".";
                int missing = 0;
                foreach (SmartDevice d in smartDevices) if (d.Status == null) missing++;
                lblSmartNote.Text = missing > 0 ? FleetView.N(missing) + (missing == 1 ? " device has" : " devices have") + " not sent a status line yet (PatchVice may not be installed, or the remediation has not run). They count as not reporting." : "";
            }
            chipSmartReporting.SetCount(s.Reporting, false);
            chipSmartRestart.SetCount(s.RestartPending, s.RestartPending > 0);
            chipSmartOverdue.SetCount(s.Overdue, s.Overdue > 0);
            chipSmartHealth.SetCount(s.Health, s.Health > 0);
            chipSmartErrors.SetCount(s.Errors, s.Errors > 0);
            chipSmartSilent.SetCount(s.NotReporting, s.NotReporting > 0);
            chipSmartTools.SetCount(s.Conflicts, s.Conflicts > 0);
            chipSmartReportOnly.SetCount(s.ReportOnly, false);
            chipSmartSecureBoot.SetCount(s.SecureBoot, s.SecureBoot > 0); // 1.4 (A)
            lblSmartNote.Visible = lblSmartNote.Text.Length > 0;
            FillSmart();
            if (tabs.Selected == 4) FillHolds();
        }

        void FillSmart()
        {
            if (lvSmart == null) return;
            DateTime now = SmartNow;
            smartShown = new List<SmartDevice>();
            lvSmart.BeginUpdate();
            lvSmart.Items.Clear();
            if (smartDevices != null)
            {
                smartShown = SmartFleet.Filter(smartDevices, cmbSmartFilter.SelectedIndex, cmbSmartRing.SelectedIndex, txtSmartSearch.Text, now);
                int col = smartSort;
                bool desc = smartDescending;
                smartShown.Sort(delegate (SmartDevice a, SmartDevice b) { return SmartFleet.Compare(a, b, col, desc); });
                foreach (SmartDevice d in smartShown)
                {
                    Pv1Status st = d.Status;
                    ListViewItem i = AdminUi.Row(d, d.Name, d.Model ?? "", SmartFleet.RingText(d), st == null ? "" : st.Schedule ?? "",
                        st == null ? "" : FleetView.N(st.Waiting.GetValueOrDefault()), SmartFleet.DeadlineText(d, now),
                        st == null ? "" : FleetView.N(st.Health.GetValueOrDefault()), SmartFleet.ConflictsText(d), SmartFleet.BiosText(d), SmartFleet.LastRunText(d), SmartFleet.SecureBootText(d), st == null ? "No status line" : st.Error ?? "");
                    if (SmartFleet.IsOverdue(d, now) || SmartFleet.HasHealth(d) || SmartFleet.HasError(d)) i.ForeColor = Theme.ErrFg;
                    else if (SmartFleet.IsStale(d, now.ToUniversalTime()) || SmartFleet.HasConflicts(d)) i.ForeColor = Theme.WarnFg;
                    lvSmart.Items.Add(i);
                }
            }
            lvSmart.EndUpdate();
            lblSmartCount.Text = smartDevices == null ? "" : (smartShown.Count == smartDevices.Count ? FleetView.N(smartShown.Count) + " devices" : FleetView.N(smartShown.Count) + " of " + FleetView.N(smartDevices.Count) + " devices");
            SyncSmart();
        }

        void ExportSmart()
        {
            if (smartShown.Count == 0) return;
            string path = AdminUi.SaveCsvPath(FindForm(), "fleet-smart-updates.csv");
            if (path == null) return;
            WriteCsv(path, SmartFleet.Csv(smartShown, AdminUi.ListSeparator().ToString(), SmartNow), FleetView.N(smartShown.Count) + " devices");
        }

        // --select smart: the demo status of 120 devices, the restart overdue filter off, sorted by name.
        void ShotSmart()
        {
            tabs.Selected = 2;
            smartScripts = DemoFleetSmart.Scripts();
            FillScriptCombo();
            smartDevices = DemoFleetSmart.Devices();
            smartReadAt = DemoFleet.Now;
            FillSmartAll();
        }
    }
}
