namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Windows.Forms;

    // The Provisioning app tab: a Win32 app that runs PatchVice /provision in the Autopilot device phase, and the text of the same
    // step for a Configuration Manager task sequence.
    public sealed partial class PackagesPage
    {
        readonly PageStack provisionView = new PageStack();
        CheckBox chkProvBios, chkProvDriver, chkProvFirmware, chkProvDock, chkProvSoftware;
        TextBox txtProvTimeout, txtProvMaxSize, txtProvPackage, txtProvInstallCmd, txtProvInstallScript, txtProvDetect, txtProvTs, txtProvAppName;
        Label lblProvBuilt, lblProvNote, lblProvStatus;
        Button btnProvBuild, btnProvAdd, btnProvRemove;
        ListView lvProvAssign;
        FlatButton btnProvPublish;
        StepList provSteps;
        PercentBar provBar;
        readonly List<AppAssignment> provAssignments = new List<AppAssignment>();
        ProvisionPackageResult provBuilt;
        string provIntuneWin;
        bool provPublishing;

        void BuildProvision()
        {
            chkProvBios = Ui.Check("BIOS", true);
            chkProvDriver = Ui.Check("Drivers", true);
            chkProvFirmware = Ui.Check("Firmware", true);
            chkProvDock = Ui.Check("Docks", true);
            chkProvSoftware = Ui.Check("Vendor software", false);
            foreach (CheckBox c in new CheckBox[] { chkProvBios, chkProvDriver, chkProvFirmware, chkProvDock, chkProvSoftware })
            {
                c.AccessibleName = c.Text;
                c.CheckedChanged += delegate { RebuildProvision(); };
            }
            txtProvTimeout = AdminUi.Text("Time budget in minutes", Policy.ProvisionTimeoutDefault.ToString(), 0);
            txtProvTimeout.Width = Dpi.S(70);
            txtProvMaxSize = AdminUi.Text("Size cap of one item in MB", Policy.ProvisionMaxSizeDefault.ToString(), 0);
            txtProvMaxSize.Width = Dpi.S(90);
            txtProvTimeout.TextChanged += delegate { RebuildProvision(); };
            txtProvMaxSize.TextChanged += delegate { RebuildProvision(); };
            lblProvNote = AdminUi.Line("", "warn", wraps);
            lblProvNote.Visible = false;
            FieldGrid g = Parts.Grid();
            g.Full(lblProvNote);
            g.Add("Install", Ui.Row(chkProvBios, chkProvDriver, chkProvFirmware, chkProvDock, chkProvSoftware));
            g.Add("Time budget", Ui.Row(txtProvTimeout));
            g.Add("Size cap", Ui.Row(txtProvMaxSize));
            g.Note("The app runs PatchVice.exe /provision as the system account while Windows is being set up. It installs what the vendor catalog offers for the model, BIOS last, with no notices and no questions. It stops cleanly after the current item when the time budget is used, and skips items over the size cap. A restart is never made by PatchVice: the app returns 3010, and Intune restarts at the end of the device phase.");
            provisionView.Add(new Card("1. Choose what the app installs", g));

            btnProvBuild = AdminUi.Primary("Build package", "Make the provisioning package and the .intunewin file", delegate { StartBuildProvision(); });
            lblProvBuilt = AdminUi.Line("", null, wraps);
            txtProvPackage = LocalUi.ReadOnlyBox();
            txtProvPackage.AccessibleName = "The .intunewin file";
            txtProvInstallCmd = LocalUi.ReadOnlyBox();
            txtProvInstallCmd.AccessibleName = "Install command";
            FieldGrid b = Parts.Grid();
            b.Note("PatchVice.exe is the file you are running now. The package is made in the work folder of the BIOS tab.");
            b.Full(Parts.Wrap(btnProvBuild));
            b.Full(lblProvBuilt);
            b.Add(".intunewin file", txtProvPackage, LocalUi.CopyButton(txtProvPackage));
            b.Add("Install command", txtProvInstallCmd, LocalUi.CopyButton(txtProvInstallCmd));
            b.Note("Uninstall command: " + ProvisionPackageBuilder.UninstallCommand + ". Return codes: 0 success, 3010 soft reboot, 1 failed. Detection: the script below.");
            provisionView.Add(new Card("2. Build the package", b));

            txtProvAppName = AdminUi.Text("App name in Intune", "", 0);
            lvProvAssign = AdminUi.List("Assignments of the app", 80, 0, false, "Assign to|300", "Intent|140");
            btnProvAdd = AdminUi.Button("Add assignment...", "Add an assignment", delegate { AddProvAssignment(); });
            btnProvRemove = AdminUi.Button("Remove", "Remove the chosen assignment", delegate { RemoveProvAssignment(); });
            lvProvAssign.SelectedIndexChanged += delegate { SyncProvision(); };
            btnProvPublish = new FlatButton("Publish to Intune", Glyph.Upload);
            btnProvPublish.Primary = true;
            btnProvPublish.AccessibleName = "Publish the provisioning app to Intune";
            btnProvPublish.Click += delegate { StartPublishProvision(); };
            provSteps = new StepList();
            provSteps.Dock = DockStyle.Fill;
            provSteps.Visible = false;
            provBar = new PercentBar();
            provBar.Dock = DockStyle.Fill;
            provBar.Margin = new Padding(0, 6, 0, 6);
            provBar.Visible = false;
            lblProvStatus = AdminUi.Line("", null, wraps);
            FieldGrid p = Parts.Grid();
            p.Full(new SignInStrip());
            p.Add("App name", txtProvAppName);
            p.Heading("Assign the app");
            p.Note("Assign it as Required to a device group (or All devices), not to users: the device phase of the Enrollment Status Page only waits for device assigned apps. Then add the app to the Blocking apps of the Enrollment Status Page profile, and set the ESP timeout above the run time of the app.");
            p.Full(lvProvAssign);
            p.Full(Parts.Wrap(btnProvAdd, btnProvRemove));
            p.Full(Parts.Wrap(btnProvPublish));
            p.Full(provSteps);
            p.Full(provBar);
            p.Full(lblProvStatus);
            provisionView.Add(new Card("3. Publish to Intune", p));

            txtProvInstallScript = ScriptBox("Install script");
            txtProvDetect = ScriptBox("Detection script");
            txtProvTs = ScriptBox("Configuration Manager task sequence step");
            provisionView.Add(ScriptCard("Install script: " + ProvisionPackageBuilder.InstallName, "Runs PatchVice.exe /provision from the package with the 64-bit PowerShell, and passes on 0, 3010 or 1.", txtProvInstallScript));
            provisionView.Add(ScriptCard("Detection script: " + ProvisionPackageBuilder.DetectName, "True after any finished pass (Done, RestartNeeded or Partial in HKLM\\SOFTWARE\\PatchVice\\Provision). What is left over goes to Smart updates.", txtProvDetect));
            provisionView.Add(ScriptCard("Configuration Manager task sequence", "The same run as a Run Command Line step, followed by a Restart Computer step.", txtProvTs));
            RebuildProvision();
        }

        ProvisionPackageRequest ProvisionRequest(out string problem)
        {
            problem = null;
            ProvisionPackageRequest r = new ProvisionPackageRequest();
            if (chkProvBios.Checked) r.Kinds.Add(UpdateKind.Bios);
            if (chkProvDriver.Checked) r.Kinds.Add(UpdateKind.Driver);
            if (chkProvFirmware.Checked) r.Kinds.Add(UpdateKind.Firmware);
            if (chkProvDock.Checked) r.Kinds.Add(UpdateKind.Dock);
            if (chkProvSoftware.Checked) r.Kinds.Add(UpdateKind.Software);
            if (r.Kinds.Count == 0) { problem = "Choose at least one kind of update."; return r; }
            int n;
            if (!int.TryParse(txtProvTimeout.Text.Trim(), out n) || n < 1 || n > 720) { problem = "The time budget is 1 to 720 minutes."; return r; }
            r.TimeoutMinutes = n;
            if (!int.TryParse(txtProvMaxSize.Text.Trim(), out n) || n < 1 || n > 102400) { problem = "The size cap is 1 to 102400 MB."; return r; }
            r.MaxSizeMb = n;
            return r;
        }

        // The previews follow the choices at once.
        void RebuildProvision()
        {
            if (txtProvTs == null) return;
            string problem;
            ProvisionPackageRequest r = ProvisionRequest(out problem);
            lblProvNote.Visible = problem != null || (Policy.DisableBiosUpdates && chkProvBios.Checked);
            lblProvNote.Text = problem ?? "BIOS updates are turned off by your organization (policy): the app skips the BIOS on every PC.";
            btnProvBuild.Enabled = problem == null && !provPublishing;
            if (problem != null) { txtProvInstallScript.Text = txtProvDetect.Text = txtProvTs.Text = ""; return; }
            string args = ProvisionPackageBuilder.Arguments(r);
            txtProvInstallScript.Text = ProvisionPackageBuilder.InstallScript(args);
            txtProvDetect.Text = ProvisionPackageBuilder.DetectScript();
            txtProvTs.Text = ProvisionPackageBuilder.TaskSequenceText(args);
            SyncProvision();
        }

        void SyncProvision()
        {
            if (btnProvPublish == null) return;
            bool ro = Policy.ReadOnly;
            bool off = SignInConfig.Disabled;
            btnProvPublish.Enabled = !ro && !off && provBuilt != null && !provPublishing && !IsBusy;
            btnProvAdd.Enabled = !provPublishing;
            btnProvRemove.Enabled = !provPublishing && lvProvAssign.SelectedItems.Count > 0;
        }

        void StartBuildProvision()
        {
            if (IsBusy) return;
            string problem;
            ProvisionPackageRequest req = ProvisionRequest(out problem);
            if (problem != null) { ShowResult(ResultKind.Info, problem, ""); return; }
            string root = WorkRoot(txtBiosRoot);
            if (root == null) { ShowResult(ResultKind.Info, "Choose a work folder.", "Use the work folder of the BIOS app tab. A short path such as C:\\Packages works best."); return; }
            string exe = AppInfo.Location;
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) { ShowResult(ResultKind.Failed, "PatchVice.exe was not found.", exe ?? ""); return; }
            string baseDir = PackageWork.FreeFolder(Path.Combine(root, "Provisioning"), "PatchVice-provisioning");
            req.ExePath = exe;
            req.OutputFolder = Path.Combine(baseDir, "Package");
            string outFolder = Path.Combine(baseDir, "Intunewin");
            ProvisionPackageResult result = null;
            string win = null;
            RunPkg("Building the provisioning package", delegate (IJob job)
            {
                job.Progress(-1, "Building the package folder");
                result = ProvisionPackageBuilder.Build(req);
                job.Progress(-1, "Making the .intunewin file");
                win = IntuneWin.Create(result.Folder, Path.GetFileName(result.SetupFile), outFolder, delegate (string line) { job.Progress(-1, line); });
            }, delegate
            {
                if (result == null || win == null) return;
                provBuilt = result;
                provIntuneWin = win;
                txtProvPackage.Text = win;
                txtProvInstallCmd.Text = result.InstallCommand;
                txtProvAppName.Text = result.DisplayName;
                lblProvBuilt.Text = result.DisplayName + " is ready." + (result.Warnings.Count > 0 ? " " + string.Join(" ", result.Warnings.ToArray()) : "");
                lblProvBuilt.Tag = result.Warnings.Count > 0 ? "warn" : null;
                UiStyle.Apply(lblProvBuilt, Theme);
                SyncProvision();
                ShowDone(result.DisplayName + " is built as " + Path.GetFileName(win) + ".", OpenFolderAction(outFolder, "Open folder"),
                    new ResultAction("Publish to Intune", Glyph.Upload, delegate { StartPublishProvision(); }));
            });
        }

        void AddProvAssignment()
        {
            AppAssignment a = AssignmentForm.Edit(FindForm(), null, GroupFinder());
            if (a == null) return;
            provAssignments.Add(a);
            FillProvAssignments();
        }

        void RemoveProvAssignment()
        {
            if (lvProvAssign.SelectedItems.Count == 0) return;
            int i = lvProvAssign.SelectedIndices[0];
            if (i >= 0 && i < provAssignments.Count) provAssignments.RemoveAt(i);
            FillProvAssignments();
        }

        void FillProvAssignments()
        {
            lvProvAssign.Items.Clear();
            foreach (AppAssignment a in provAssignments)
                lvProvAssign.Items.Add(AdminUi.Row(a, Labels.Assignment(a) + (a.Exclude ? " (excluded)" : ""), Labels.Intents[(int)a.Intent]));
            SyncProvision();
        }

        public static string ProvisionPublishQuestion(AppPackage app, string tenant)
        {
            string text = "Create the app \"" + app.Name + "\" in your Intune tenant" + (string.IsNullOrEmpty(tenant) ? "" : " (" + tenant + ")") + "?\r\n\r\n";
            if (app.Assignments.Count == 0) return text + "It is not assigned, so no device receives it until you assign it.";
            text += "It is assigned to " + app.Assignments.Count + (app.Assignments.Count == 1 ? " target." : " targets.");
            foreach (AppAssignment a in app.Assignments)
                if (a.Intent == AssignmentIntent.Required) { text += "\r\n\r\nRequired means every matching PC installs BIOS, firmware and driver updates when it enrolls, and may restart at the end of the device phase."; break; }
            return text;
        }

        void StartPublishProvision()
        {
            if (IsBusy || provPublishing) return;
            if (Policy.ReadOnly) { ShowResult(ResultKind.Info, "Read only mode is on, so nothing is published.", "An administrator turned publishing off with a policy."); return; }
            if (provBuilt == null) { ShowResult(ResultKind.Info, "Build the package first.", "Choose Build package in step 2."); return; }
            if (SignInConfig.Disabled) { ShowResult(ResultKind.Info, "Signing in to Intune is turned off by your administrator.", ""); return; }
            if (!demo && !SignInState.SignedIn)
            {
                SignInDialog.Show(FindForm(), false);
                if (!SignInState.SignedIn) return;
            }
            AppPackage app = ProvisionPackageBuilder.ToApp(provBuilt, provIntuneWin);
            if (txtProvAppName.Text.Trim().Length > 0) app.Name = txtProvAppName.Text.Trim();
            foreach (AppAssignment a in provAssignments) app.Assignments.Add(a.Clone());
            IntuneWinInfo info;
            try { info = IntuneWinFile.Read(provIntuneWin); }
            catch (Exception ex) { ShowFailed("Reading the .intunewin file", ex); return; }
            List<string> problems = IntuneAppJson.Problems(app, info);
            if (problems.Count > 0) { ShowResult(ResultKind.Info, problems[0], ""); return; }
            string tenant = demo ? DemoFleet.TenantName : (Account.Current != null ? (Account.Current.TenantId ?? Account.Current.Tenant) : null);
            if (Dlg.Choose(FindForm(), "Publish to Intune", ProvisionPublishQuestion(app, tenant), "Publish", "Cancel") != 0) return;

            bool assign = app.Assignments.Count > 0;
            provSteps.Setup(HandoffActions.PublishNew, assign);
            provSteps.Visible = true;
            provBar.Visible = true;
            provBar.Value = -1;
            lblProvStatus.Text = "Keep PatchVice open until this is done. You can cancel at any time.";
            if (demo)
            {
                foreach (PublishStep s in IntunePublisher.StepsFor(HandoffActions.PublishNew, assign)) if (s != PublishStep.Done) provSteps.Set(s, PublishStepState.Done);
                provBar.Value = 100;
                lblProvStatus.Text = "This is the demo: nothing was sent to Intune.";
                ShowResult(ResultKind.Info, "This is the demo, so nothing was sent to Intune.", "");
                return;
            }
            PublishRequest req = new PublishRequest();
            req.Package = app;
            req.Info = info;
            req.Mode = HandoffActions.PublishNew;
            req.Assign = assign;
            GraphClient gc = new GraphClient(Account.Current);
            gc.Log = SafeLog;
            IntunePublisher pub = new IntunePublisher(gc, new HttpBlobTransport(), null, null);
            pub.StepChanged = delegate (PublishStep s, PublishStepState st) { Post(delegate { provSteps.Set(s, st); }); };
            PublishResult result = null;
            PublishException failure = null;
            provPublishing = true;
            string what = app.Name;
            Run("Publishing " + what, delegate (IJob job)
            {
                RelayJob relay = new RelayJob(job, delegate (int percent, string text)
                {
                    Post(delegate { provSteps.Progress(percent, text); provBar.Value = percent; });
                });
                try { result = pub.Publish(req, relay); }
                catch (PublishException ex) { failure = ex; }
            }, delegate
            {
                provPublishing = false;
                provBar.Stop();
                if (failure != null)
                {
                    lblProvStatus.Text = failure.Message;
                    Log("Publish stopped: " + failure.Message);
                    if (failure.Cancelled) ShowResult(ResultKind.Info, BusyHints.Cancelled("Publishing " + what), failure.Message);
                    else ShowResult(ResultKind.Failed, BusyHints.Failed("Publishing " + what), failure.Message);
                    SyncProvision();
                    return;
                }
                if (result == null) return;
                provBar.Value = 100;
                lblProvStatus.Text = "The app id is " + result.AppId + ". Intune can take a few minutes to show the new content to devices.";
                Usage.Count(UsageCounters.PublishNew);
                AppEvents.RaisePublished(result);
                if (Host != null) Host.Note(what + " is in Intune.");
                Log("Published " + what + " (" + result.AppId + ").");
                string id = result.AppId;
                ShowDone(what + " is in Intune.", lblProvStatus.Text, new ResultAction("Open in Intune", Glyph.Cloud, delegate { SignInState.OpenLink(IntuneApps.OpenInIntuneUrl(id)); }));
                SyncProvision();
            });
        }

        void ShotProvision()
        {
            tabs.Selected = 4;
            RebuildProvision();
        }
    }
}
