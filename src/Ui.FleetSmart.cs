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
        DateTime smartReadAt;
        ComboBox cmbSmartScript, cmbSmartSource;
        Button btnSmartScripts, btnSmartRead;
        Label lblSmartSummary, lblSmartNote, capSmartScript, capSmartSource, lblSmartWhat;
        SmartDeviceList smartList; // 1.5 (I): shared with the Central page
        Control smartRow;
        CentralReportSet smartCentral;
        bool smartFilling;

        const string IntuneWhat = "Smart updates install drivers, firmware, BIOS and vendor software in rings and collect restarts into one window. Each PC reports its status to an Intune remediation that only reads (Report-PatchViceSmartStatus.ps1, made on the Packages page, Smart updates rollout). This tab reads those reports. Nothing is changed in your tenant from here.";
        const string CentralWhat = "Smart updates install drivers, firmware, BIOS and vendor software in rings and collect restarts into one window. Each PC writes a report to your central store (policy StatusDrop). This tab reads those reports. Nothing is changed from here.";

        DateTime SmartNow { get { return demo ? DemoFleet.Now : DateTime.Now; } }

        // 1.5 (I): a central store is set, so the reports can come from there.
        bool HasCentral { get { return demo || CentralLocation.KindOf(CentralSettingsKeys.CurrentStore()) != CentralLocationKind.None; } }
        bool UseCentral { get { return cmbSmartSource != null && cmbSmartSource.SelectedIndex == 1; } }

        void BuildSmart()
        {
            lblSmartSummary = AdminUi.Line("", null, wraps);
            lblSmartSummary.Font = Fonts.UiSemibold;
            smartList = new SmartDeviceList(delegate { return SmartNow; }, wraps, "fleet-smart-updates.csv", SaveSmartCsv);
            lblSmartWhat = AdminUi.Note(IntuneWhat, wraps);
            capSmartSource = AdminUi.Caption("Source");
            cmbSmartSource = AdminUi.Combo("Where the status of the PCs comes from", "Intune remediation", "Central store");
            cmbSmartSource.SelectedIndex = 0;
            cmbSmartSource.Width = Dpi.S(190);
            cmbSmartSource.SelectedIndexChanged += delegate { OnSmartSource(); };
            capSmartScript = AdminUi.Caption("Remediation");
            cmbSmartScript = AdminUi.Combo("The remediation that reports the Smart updates status");
            cmbSmartScript.Width = Dpi.S(320);
            cmbSmartScript.SelectedIndexChanged += delegate
            {
                if (smartFilling) return;
                smartScript = cmbSmartScript.SelectedIndex >= 0 && smartScripts != null && cmbSmartScript.SelectedIndex < smartScripts.Count ? smartScripts[cmbSmartScript.SelectedIndex] : null;
                SyncSmart();
            };
            btnSmartScripts = AdminUi.Button("Find the remediations", "Read the remediations of the tenant", delegate { ReadSmartScripts(false); });
            btnSmartRead = AdminUi.Primary("Read the status", "Read the status of every PC", delegate { ReadSmartStatus(); });
            lblSmartNote = AdminUi.Note("", wraps);
            smartRow = Parts.Wrap(capSmartSource, cmbSmartSource, capSmartScript, cmbSmartScript, btnSmartScripts, btnSmartRead);
            smartView.Add(Parts.CardOf("Smart updates in your fleet", lblSmartWhat, lblSmartSummary, smartList.Chips, smartRow, lblSmartNote));
            smartView.Add(smartList.Card);
        }

        void OnSmartSource()
        {
            smartDevices = null;
            smartCentral = null;
            lblSmartNote.Text = "";
            lblSmartWhat.Text = UseCentral ? CentralWhat : IntuneWhat;
            SyncAll();
            FillSmartAll();
            if (tabs.Selected == 2 && !UseCentral) MaybeReadSmart();
        }

        void SaveSmartCsv(string csv, string what)
        {
            string[] p = what.Split('|');
            string path = AdminUi.SaveCsvPath(FindForm(), p[1]);
            if (path == null) return;
            WriteCsv(path, csv, p[0]);
        }

        void SyncSmart()
        {
            if (btnSmartRead == null) return;
            bool central = UseCentral;
            bool has = HasCentral;
            if (!has && central) cmbSmartSource.SelectedIndex = 0;
            capSmartSource.Visible = cmbSmartSource.Visible = has;
            capSmartScript.Visible = cmbSmartScript.Visible = btnSmartScripts.Visible = !central;
            smartRow.PerformLayout();
            btnSmartScripts.Enabled = signedIn && !IsBusy && !SignInConfig.Disabled;
            btnSmartRead.Enabled = !IsBusy && (central || (signedIn && smartScript != null && !SignInConfig.Disabled));
            btnSmartRead.Text = smartDevices == null ? "Read the status" : "Read again";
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

        // 1.5 (I): the reports of the central store; no Intune sign-in is needed.
        void ReadSmartCentral()
        {
            if (IsBusy) return;
            ICentralStore store;
            if (demo) store = DemoCentral.Store();
            else
            {
                try { store = CentralUi.OpenStore(); }
                catch (CentralException ex) { ShowResult(ResultKind.Failed, "The central store could not be opened.", ex.Message); return; }
            }
            // The demo store answers at once, as on the Central page.
            if (store is MemoryCentralStore)
            {
                smartCentral = CentralReports.Load(store, smartCentral, CentralReports.MaxReports, null, System.Threading.CancellationToken.None);
                smartDevices = smartCentral.Devices();
                smartReadAt = SmartNow;
                FillSmartAll();
                ShowDone(smartCentral.Summary());
                return;
            }
            CentralReportSet before = smartCentral, result = null;
            string problem = null;
            bool signIn = false;
            Run("Reading the reports", delegate (IJob job)
            {
                try
                {
                    if (store is AzureCentralStore && CentralAuth.Restore(null) == null) { signIn = true; return; }
                    result = CentralReports.Load(store, before, CentralReports.MaxReports, delegate (int done, int total)
                    {
                        job.Progress(FleetView.Percent(done, total), "Read " + FleetView.N(done) + " of " + FleetView.N(total) + " reports");
                    }, job.Cancel);
                }
                catch (CentralException ex) { problem = ex.Message; }
            }, delegate
            {
                // Signs in to the storage account and reads again.
                if (signIn)
                {
                    if (CentralUi.SignIn(FindForm(), false)) BeginInvoke((MethodInvoker)delegate { ReadSmartCentral(); });
                    return;
                }
                if (problem != null) { ShowResult(ResultKind.Failed, "The reports could not be read.", problem); return; }
                if (result == null || !UseCentral) return;
                smartCentral = result;
                smartDevices = result.Devices();
                smartReadAt = SmartNow;
                FillSmartAll();
                ShowDone(result.Summary());
            });
        }

        void ReadSmartStatus()
        {
            if (UseCentral) { ReadSmartCentral(); return; }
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
            if (smartDevices == null)
            {
                lblSmartSummary.Text = UseCentral ? "Nothing read yet. Choose Read the status." : signedIn ? "Nothing read yet. Choose Read the status." : "Sign in, then choose Read the status.";
            }
            else
            {
                lblSmartSummary.Text = FleetView.N(smartDevices.Count) + (UseCentral ? " devices in the central store. Read " : " devices in the remediation. Read ") + FleetView.When(smartReadAt) + ".";
                int missing = 0;
                foreach (SmartDevice d in smartDevices) if (d.Status == null) missing++;
                lblSmartNote.Text = missing > 0 ? FleetView.N(missing) + (missing == 1 ? " device has" : " devices have") + " not sent a status line yet (PatchVice may not be installed, or the remediation has not run). They count as not reporting." : "";
            }
            lblSmartNote.Visible = lblSmartNote.Text.Length > 0;
            smartList.Show(smartDevices);
            SyncSmart();
            if (tabs.Selected == 4) FillHolds();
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
