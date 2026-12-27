namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Windows.Forms;

    // What the Fleet page read, for the Packages page to suggest models from.
    public static class AdminShare
    {
        public static FleetResult Fleet;
    }

    // Packages: a BIOS update as an Intune app, a driver pack for OS deployment, and remediation scripts. Three tabs:
    // Ui.PackagesBios.cs and Ui.PackagesPublish.cs (the BIOS app), Ui.PackagesDrivers.cs and Ui.PackagesScripts.cs.
    public sealed partial class PackagesPage : ToolPage
    {
        public override string Id { get { return PageIds.Packages; } }
        public override string Title { get { return "Packages"; } }
        public override string Hint { get { return "Make a BIOS update an Intune app, a driver pack for Configuration Manager, or a remediation script."; } }

        public const string KeyFolder = "PackagesFolder";

        readonly List<Label> wraps = new List<Label>();
        readonly TabStrip tabs = new TabStrip();
        readonly PageStack top = new PageStack();
        readonly PageStack biosView = new PageStack();
        readonly PageStack driversView = new PageStack();
        readonly PageStack scriptsView = new PageStack();
        bool started, demo;

        public PackagesPage()
        {
            MarkBeta(); // 1.6.3
            tabs.SetTabs("BIOS app for Intune", "Driver pack for OS deployment", "Remediation scripts", "Smart updates rollout", "Provisioning app for Intune");
            tabs.AccessibleName = "Package kinds";
            tabs.Dock = DockStyle.Fill;
            tabs.SelectedChanged += delegate { ShowTab(tabs.Selected); };
            top.Add(tabs);
            BuildBios();
            BuildPublish();
            BuildDrivers();
            BuildScripts();
            BuildSmartRollout();
            BuildProvision();
            Body.Controls.Add(provisionView);
            Body.Controls.Add(smartRolloutView);
            Body.Controls.Add(scriptsView);
            Body.Controls.Add(driversView);
            Body.Controls.Add(biosView);
            Body.Controls.Add(top);
            AdminUi.FollowWidth(Body, wraps);
            SignInState.Changed += OnSignIn;
            ShowTab(0);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) SignInState.Changed -= OnSignIn;
            base.Dispose(disposing);
        }

        void OnSignIn(object sender, EventArgs e)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke((MethodInvoker)SyncBios); }
            catch (Exception) { }
        }

        void ShowTab(int i)
        {
            biosView.Visible = i == 0;
            driversView.Visible = i == 1;
            scriptsView.Visible = i == 2;
            smartRolloutView.Visible = i == 3;
            provisionView.Visible = i == 4;
            SyncBios();
            SyncDrivers();
        }

        public override void Activate(ShellContext ctx, string state)
        {
            base.Activate(ctx, state);
            if (!started)
            {
                started = true;
                demo = Host != null && Host.IsShot;
                string saved = Settings.Get(KeyFolder);
                string root = !string.IsNullOrEmpty(saved) ? saved : AdminCatalogs.DefaultRoot;
                txtBiosRoot.Text = root;
                txtPackRoot.Text = root;
                FillVendorModels();
                RebuildScripts();
            }
            SyncBios();
            SyncDrivers();
        }

        public override void RefreshPage()
        {
            SyncBios();
            SyncDrivers();
        }

        public override bool FocusSearch()
        {
            if (tabs.Selected == 1) { txtPackModel.Focus(); return true; }
            return false;
        }

        // The Fleet page hands over a model: "bios-model" or "drivers-model" with vendor, model, system id and the newest BIOS.
        public override void Receive(Handoff h)
        {
            if (h == null || h.Paths == null || h.Paths.Length < 3 || (h.Action != "bios-model" && h.Action != "drivers-model")) { base.Receive(h); return; }
            Vendor v = Vendors.FromManufacturer(h.Paths[0]);
            if (v == Vendor.Unknown) return;
            if (h.Action == "bios-model")
            {
                tabs.Selected = 0;
                SetBiosModel(v, h.Paths[1], h.Paths[2]);
            }
            else
            {
                tabs.Selected = 1;
                SetPackModel(v, string.IsNullOrEmpty(h.Paths[2]) ? h.Paths[1] : h.Paths[2]);
            }
        }

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            l.Add(new PageCommand("Packages: BIOS app for Intune", "Make a BIOS update an Intune app", delegate { tabs.Selected = 0; }));
            l.Add(new PageCommand("Packages: build the BIOS package", "Download the chosen BIOS and make the .intunewin file", delegate { StartBuildBios(); }));
            l.Add(new PageCommand("Packages: publish the BIOS app to Intune", "Upload the built BIOS package as a Win32 app", delegate { StartPublish(); }));
            l.Add(new PageCommand("Packages: driver pack for OS deployment", "Download and unpack a driver pack for Configuration Manager", delegate { tabs.Selected = 1; }));
            l.Add(new PageCommand("Packages: remediation scripts", "Make the Intune remediation scripts that run PatchVice", delegate { tabs.Selected = 2; }));
            l.Add(new PageCommand("Packages: Smart updates rollout", "Make the scripts, ring settings and policy files that roll Smart updates out", delegate { tabs.Selected = 3; }));
            l.Add(new PageCommand("Packages: provisioning app for Intune", "Make the Win32 app that brings BIOS, firmware and drivers current during Autopilot", delegate { tabs.Selected = 4; }));
            return l;
        }

        // Runs a job and says in plain words what a download, a checksum or an Intune error means.
        void RunPkg(string what, Action<IJob> work, Action done)
        {
            string problem = null;
            Run(what, delegate (IJob job)
            {
                try { work(job); }
                catch (HashMismatchException ex) { problem = "The file does not match its checksum from the vendor (" + ex.Algorithm + "), so it was deleted and not used. Try again; if it happens again, the vendor's download or a proxy is changing the file."; }
                catch (AdminGraphException ex) { problem = AdminGraphException.Explain(ex); }
            }, delegate
            {
                if (problem != null)
                {
                    ShowResult(ResultKind.Failed, BusyHints.Failed(what), problem);
                    Log("Error: " + problem);
                    return;
                }
                done();
            });
        }

        void Post(Action a)
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                if (InvokeRequired) BeginInvoke(a); else a();
            }
            catch (Exception) { }
        }

        void RememberRoot(TextBox t)
        {
            string v = t.Text.Trim();
            if (v.Length > 0 && !demo) Settings.Set(KeyFolder, v);
            if (t == txtBiosRoot) txtPackRoot.Text = v; else txtBiosRoot.Text = v;
        }

        static string CleanRoot(string t)
        {
            string v = (t ?? "").Trim().Trim('"');
            if (v.Length == 0) return null;
            try { return Path.GetFullPath(v); }
            catch (Exception) { return null; }
        }

        // The work folder for a build; in the demo a temporary one, so nothing lands in the profile.
        string WorkRoot(TextBox t)
        {
            if (demo) return Path.Combine(Path.GetTempPath(), "PatchViceDemo");
            return CleanRoot(t.Text);
        }

        // ---------- screenshots ----------

        // --select: bios (default), built, publishing, published, drivers, exported, scripts, scripts-bios, smart-rollout.
        public override void Shot(ShotRequest r)
        {
            string sel = r == null ? null : r.Select;
            SignInState.UseShotAccount();
            demo = true;
            started = true;
            txtBiosRoot.Text = @"C:\Users\alex\AppData\Local\PatchVice\Packages";
            txtPackRoot.Text = txtBiosRoot.Text;
            ShotBios(sel);
            if (sel == "drivers" || sel == "exported") { tabs.Selected = 1; ShotDrivers(sel); }
            else if (sel == "smart-rollout") ShotSmartRollout();
            else if (sel == "provision") ShotProvision();
            else if (sel == "scripts" || sel == "scripts-bios") { tabs.Selected = 2; ShotScripts(sel == "scripts-bios"); }
        }
    }
}
