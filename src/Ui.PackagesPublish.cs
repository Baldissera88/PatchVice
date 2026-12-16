namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.IO;
    using System.Threading;
    using System.Windows.Forms;

    // The BIOS app tab, step 3: create the Win32 app in Intune with the existing publisher, and assign it when asked.
    public sealed partial class PackagesPage
    {
        TextBox txtAppName, txtAppDesc;
        ListView lvAssign;
        Button btnAddAssign, btnRemoveAssign;
        FlatButton btnPublishNow;
        StepList stepList;
        PercentBar pubBar;
        Label lblPubStatus, lblPublishNote;
        readonly List<AppAssignment> assignments = new List<AppAssignment>();
        IntunePublisher lastPublisher;
        string halfMadeId;
        bool publishing;

        // Forwards the job of the page and also shows the progress in the step list.
        sealed class RelayJob : IJob
        {
            readonly IJob inner;
            readonly Action<int, string> show;
            public RelayJob(IJob inner, Action<int, string> show) { this.inner = inner; this.show = show; }
            public CancellationToken Cancel { get { return inner.Cancel; } }
            public void Log(string text) { inner.Log(text); }
            public void Progress(int percent, string text)
            {
                inner.Progress(percent, text);
                show(percent, text);
            }
        }

        void BuildPublish()
        {
            txtAppName = AdminUi.Text("App name in Intune", "", 0);
            txtAppDesc = AdminUi.Text("App description", "", 0);
            txtAppDesc.Multiline = true;
            txtAppDesc.ScrollBars = ScrollBars.Vertical;
            txtAppDesc.Height = Dpi.S(64);
            lvAssign = AdminUi.List("Assignments of the app", 80, 0, false, "Assign to|300", "Intent|140");
            btnAddAssign = AdminUi.Button("Add assignment...", "Add an assignment", delegate { AddAssignment(); });
            btnRemoveAssign = AdminUi.Button("Remove", "Remove the chosen assignment", delegate { RemoveAssignment(); });
            btnPublishNow = new FlatButton("Publish to Intune", Glyph.Upload);
            btnPublishNow.Primary = true;
            btnPublishNow.AccessibleName = "Publish the BIOS app to Intune";
            btnPublishNow.Click += delegate { StartPublish(); };
            lblPublishNote = AdminUi.Line("", "warn", wraps);
            lblPublishNote.Visible = false;
            stepList = new StepList();
            stepList.Dock = DockStyle.Fill;
            stepList.Visible = false;
            pubBar = new PercentBar();
            pubBar.Dock = DockStyle.Fill;
            pubBar.Margin = new Padding(0, 6, 0, 6);
            pubBar.Visible = false;
            lblPubStatus = AdminUi.Line("", null, wraps);

            FieldGrid g = Parts.Grid();
            g.Full(new SignInStrip());
            g.Full(lblPublishNote);
            g.Add("App name", txtAppName);
            g.Add("Description", txtAppDesc);
            g.Heading("Assign the app (optional)");
            g.Note("Without an assignment the app is in Intune but nobody receives it. A Required assignment flashes the BIOS on every matching PC. Start with a small pilot group.");
            g.Full(lvAssign);
            g.Full(Parts.Wrap(btnAddAssign, btnRemoveAssign));
            g.Full(Parts.Wrap(btnPublishNow));
            g.Full(stepList);
            g.Full(pubBar);
            g.Full(lblPubStatus);
            biosView.Add(new Card("3. Publish to Intune", g));
        }

        void SyncPublish()
        {
            if (btnPublishNow == null) return;
            bool ro = Policy.ReadOnly;
            bool off = SignInConfig.Disabled;
            lblPublishNote.Visible = ro || off || BiosBlocked;
            lblPublishNote.Text = ro ? "Read only mode is on (policy): nothing is published from this PC. You can still build the package and give the .intunewin file to someone who may."
                : off ? "Signing in to Intune is turned off by your administrator, so the app cannot be published from here."
                : BiosBlocked ? "BIOS updates are turned off by your organization (policy)." : "";
            btnPublishNow.Enabled = !ro && !off && !BiosBlocked && built != null && !publishing && !IsBusy;
            btnAddAssign.Enabled = !publishing;
            btnRemoveAssign.Enabled = !publishing && lvAssign.SelectedItems.Count > 0;
        }

        Func<string, List<GroupInfo>> GroupFinder()
        {
            if (!SignInConfig.GroupsWanted || !SignInState.SignedIn || demo) return null;
            Account acc = Account.Current;
            return delegate (string text)
            {
                GraphClient gc = new GraphClient(acc);
                gc.Log = SafeLog;
                return new IntuneApps(gc).FindGroups(text, CancellationToken.None);
            };
        }

        void AddAssignment()
        {
            AppAssignment a = AssignmentForm.Edit(FindForm(), null, GroupFinder());
            if (a == null) return;
            assignments.Add(a);
            FillAssignments();
        }

        void RemoveAssignment()
        {
            if (lvAssign.SelectedItems.Count == 0) return;
            int i = lvAssign.SelectedIndices[0];
            if (i >= 0 && i < assignments.Count) assignments.RemoveAt(i);
            FillAssignments();
        }

        void FillAssignments()
        {
            lvAssign.Items.Clear();
            foreach (AppAssignment a in assignments)
                lvAssign.Items.Add(AdminUi.Row(a, Labels.Assignment(a) + (a.Exclude ? " (excluded)" : ""), Labels.Intents[(int)a.Intent]));
            SyncPublish();
        }

        // What the administrator is asked to confirm before the app is created.
        public static string PublishQuestion(AppPackage app, string tenant)
        {
            string text = "Create the app \"" + app.Name + "\" in your Intune tenant" + (string.IsNullOrEmpty(tenant) ? "" : " (" + tenant + ")") + "?\r\n\r\n";
            if (app.Assignments.Count == 0) text += "It is not assigned, so no device receives it until you assign it.";
            else
            {
                text += "It is assigned to " + app.Assignments.Count + (app.Assignments.Count == 1 ? " target." : " targets.");
                foreach (AppAssignment a in app.Assignments)
                    if (a.Intent == AssignmentIntent.Required) { text += "\r\n\r\nRequired means every matching PC installs the BIOS update as soon as it checks in, and then needs a restart."; break; }
            }
            return text;
        }

        void StartPublish()
        {
            if (IsBusy || publishing) return;
            if (Policy.ReadOnly) { ShowResult(ResultKind.Info, "Read only mode is on, so nothing is published.", "An administrator turned publishing off with a policy."); return; }
            if (BiosBlocked) { ShowResult(ResultKind.Info, "BIOS updates are turned off by your organization.", ""); return; }
            if (built == null) { ShowResult(ResultKind.Info, "Build the package first.", "Choose Build package in step 2."); return; }
            if (SignInConfig.Disabled) { ShowResult(ResultKind.Info, "Signing in to Intune is turned off by your administrator.", ""); return; }
            if (!demo && !SignInState.SignedIn)
            {
                SignInDialog.Show(FindForm(), false);
                if (!SignInState.SignedIn) return;
            }
            AppPackage app = PackageWork.ToApp(built.Package, built.SourceFolder, built.IntuneWinPath);
            if (txtAppName.Text.Trim().Length > 0) app.Name = txtAppName.Text.Trim();
            app.Description = txtAppDesc.Text.Trim();
            foreach (AppAssignment a in assignments) app.Assignments.Add(a.Clone());
            IntuneWinInfo info;
            try { info = IntuneWinFile.Read(built.IntuneWinPath); }
            catch (Exception ex) { ShowFailed("Reading the .intunewin file", ex); return; }
            List<string> problems = IntuneAppJson.Problems(app, info);
            if (problems.Count > 0) { ShowResult(ResultKind.Info, problems[0], ""); return; }
            string tenant = demo ? DemoFleet.TenantName : (Account.Current != null ? (Account.Current.TenantId ?? Account.Current.Tenant) : null);
            if (Dlg.Choose(FindForm(), "Publish to Intune", PublishQuestion(app, tenant), "Publish", "Cancel") != 0) return;

            bool assign = app.Assignments.Count > 0;
            stepList.Setup(HandoffActions.PublishNew, assign);
            stepList.Visible = true;
            pubBar.Visible = true;
            pubBar.Value = -1;
            lblPubStatus.Text = "Keep PatchVice open until this is done. You can cancel at any time.";
            lblPubStatus.Tag = null;
            UiStyle.Apply(lblPubStatus, Theme);
            if (demo) { SimulatePublish(assign); return; }

            PublishRequest req = new PublishRequest();
            req.Package = app;
            req.Info = info;
            req.Mode = HandoffActions.PublishNew;
            req.Assign = assign;
            GraphClient gc = new GraphClient(Account.Current);
            gc.Log = SafeLog;
            IntunePublisher pub = new IntunePublisher(gc, new HttpBlobTransport(), null, null);
            pub.StepChanged = delegate (PublishStep s, PublishStepState st) { Post(delegate { stepList.Set(s, st); }); };
            lastPublisher = pub;
            PublishResult result = null;
            PublishException failure = null;
            halfMadeId = null;
            publishing = true;
            string what = app.Name;
            Run("Publishing " + what, delegate (IJob job)
            {
                RelayJob relay = new RelayJob(job, delegate (int percent, string text)
                {
                    Post(delegate { stepList.Progress(percent, text); pubBar.Value = percent; });
                });
                try { result = pub.Publish(req, relay); }
                catch (PublishException ex) { failure = ex; }
            }, delegate
            {
                publishing = false;
                pubBar.Stop();
                if (failure != null) { PublishFailed(failure, pub, what); return; }
                if (result == null) return;
                pubBar.Value = 100;
                string id = result.AppId;
                lblPubStatus.Text = "The app id is " + id + ". Intune can take a few minutes to show the new content to devices.";
                Usage.Count(UsageCounters.PublishNew);
                if (assign) Usage.Count(UsageCounters.PublishAssign);
                AppEvents.RaisePublished(result);
                if (Host != null) Host.Note(what + " is in Intune.");
                Log("Published " + what + " (" + id + ").");
                ShowDone(what + " is in Intune.", "The app id is " + id + ". Intune can take a few minutes to show the new content to devices.",
                    new ResultAction("Open in Intune", Glyph.Cloud, delegate { SignInState.OpenLink(IntuneApps.OpenInIntuneUrl(id)); }));
                SyncBios();
            });
        }

        void PublishFailed(PublishException ex, IntunePublisher pub, string what)
        {
            string id = pub.CreatedAppId;
            if (id == null && ex.CanDelete) id = ex.AppId;
            halfMadeId = id;
            lblPubStatus.Tag = "warn";
            lblPubStatus.Text = ex.Message + (id != null ? " A half-made app is in Intune." : "");
            UiStyle.Apply(lblPubStatus, Theme);
            Log("Publish stopped: " + ex.Message);
            ResultAction[] actions = id == null ? new ResultAction[0] : new ResultAction[] { new ResultAction("Delete the half-made app", Glyph.Trash, delegate { DeleteHalfMade(); }) };
            if (ex.Cancelled) ShowResult(ResultKind.Info, BusyHints.Cancelled("Publishing " + what), ex.Message, actions);
            else ShowResult(ResultKind.Failed, BusyHints.Failed("Publishing " + what), ex.Message + (id != null ? " A half-made app is in Intune." : ""), actions);
            SyncBios();
        }

        void DeleteHalfMade()
        {
            string id = halfMadeId;
            IntunePublisher pub = lastPublisher;
            if (id == null || pub == null || IsBusy) return;
            if (Dlg.Choose(FindForm(), "Delete the half-made app", "Delete the half-made app from Intune? This cannot be undone.", "Delete the app", "Keep it") != 0) return;
            Run("Deleting the half-made app", delegate () { pub.DeleteApp(id); }, delegate
            {
                halfMadeId = null;
                lblPubStatus.Tag = null;
                lblPubStatus.Text = "The half-made app was deleted from Intune.";
                UiStyle.Apply(lblPubStatus, Theme);
                Log("Deleted the half-made app " + id + ".");
                ShowDone("The half-made app was deleted from Intune.");
            });
        }

        // The demo: the steps run through one after the other and nothing is sent.
        void SimulatePublish(bool assign)
        {
            List<PublishStep> steps = IntunePublisher.StepsFor(HandoffActions.PublishNew, assign);
            foreach (PublishStep s in steps) if (s != PublishStep.Done) stepList.Set(s, PublishStepState.Done);
            pubBar.Value = 100;
            lblPubStatus.Text = "This is the demo: nothing was sent to Intune.";
            ShowResult(ResultKind.Info, "This is the demo, so nothing was sent to Intune.", "With a real sign-in the app is created, the file is uploaded and the app is assigned as listed.");
        }

        void ShotPublish(bool done)
        {
            txtAppName.Text = built != null ? built.Package.DisplayName : txtAppName.Text;
            AppAssignment a = new AppAssignment();
            a.Intent = AssignmentIntent.Required;
            a.Target = AssignmentTarget.Group;
            a.GroupName = "PatchVice pilot - Latitude 7440";
            a.GroupId = "5d3c0b52-1111-4222-8333-444455556666";
            assignments.Clear();
            assignments.Add(a);
            FillAssignments();
            stepList.Setup(HandoffActions.PublishNew, true);
            stepList.Visible = true;
            pubBar.Visible = true;
            List<PublishStep> steps = IntunePublisher.StepsFor(HandoffActions.PublishNew, true);
            if (done)
            {
                foreach (PublishStep s in steps) if (s != PublishStep.Done) stepList.Set(s, PublishStepState.Done);
                pubBar.Value = 100;
                lblPubStatus.Text = "The app id is 9a8b7c6d-5e4f-4a3b-8c2d-1e0f9a8b7c6d. Intune can take a few minutes to show the new content to devices.";
                ShowDone((built != null ? built.Package.DisplayName : "The BIOS app") + " is in Intune.", "The app id is 9a8b7c6d-5e4f-4a3b-8c2d-1e0f9a8b7c6d. Intune can take a few minutes to show the new content to devices.",
                    new ResultAction("Open in Intune", Glyph.Cloud, null));
            }
            else
            {
                foreach (PublishStep s in steps)
                {
                    if (s == PublishStep.Upload) break;
                    if (s != PublishStep.Done) stepList.Set(s, PublishStepState.Done);
                }
                stepList.Set(PublishStep.Upload, PublishStepState.Running);
                stepList.Progress(64, "9.4 MB of 14.7 MB");
                pubBar.Value = 64;
                lblPubStatus.Text = "Keep PatchVice open until this is done. You can cancel at any time.";
            }
        }
    }
}
