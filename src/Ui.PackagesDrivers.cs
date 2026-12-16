namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Windows.Forms;

    // The driver pack tab: find the packs of a model, download them (verified), unpack them and write the import script.
    public sealed partial class PackagesPage
    {
        ComboBox cmbPackVendor, cmbPackOs;
        TextBox txtPackModel, txtPackRoot, txtImport, txtReadme, txtPackFolder;
        Button btnFindPacks, btnExportPack, btnOpenPack;
        ListView lvPacks;
        Label lblPackNote, lblExported;
        List<DriverPackInfo> packsShown = new List<DriverPackInfo>();
        readonly Dictionary<Vendor, List<DriverPackInfo>> packCache = new Dictionary<Vendor, List<DriverPackInfo>>();
        DriverPackExportResult exported;

        void BuildDrivers()
        {
            cmbPackVendor = AdminUi.Combo("Vendor of the driver pack", VendorNames);
            cmbPackVendor.Width = Dpi.S(140);
            txtPackModel = AdminUi.Text("Model or system id of the driver pack", "", 0);
            cmbPackOs = AdminUi.Combo("Windows of the driver pack", "Any Windows", "Windows 11", "Windows 10");
            cmbPackOs.Width = Dpi.S(160);
            btnFindPacks = AdminUi.Primary("Find driver packs", "Find the driver packs of the model", delegate { StartFindPacks(); });
            txtPackModel.KeyDown += delegate (object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; StartFindPacks(); } };
            lvPacks = AdminUi.List("Driver packs", 190, 0, false, "Model|280", "Windows|130", "Version|110", "Released|110", "Size|90|r", "System ids|120");
            lvPacks.SelectedIndexChanged += delegate { SyncDrivers(); };
            lblPackNote = AdminUi.Note("", wraps);
            FieldGrid g = Parts.Grid();
            g.Add("Vendor", Ui.Row(cmbPackVendor));
            g.Add("Model or system id", txtPackModel);
            g.Note("Type the model name (Latitude 7440, EliteBook 840 G10, ThinkPad T14 Gen 4) or the system id (0BDA, 8B41, 21HD).");
            g.Add("Windows", Ui.Row(cmbPackOs));
            g.Full(Parts.Wrap(btnFindPacks));
            g.Full(lvPacks);
            g.Full(lblPackNote);
            driversView.Add(new Card("1. Find the driver pack", g));

            txtPackRoot = AdminUi.Text("Folder to export to", "", 0);
            txtPackRoot.Leave += delegate { RememberRoot(txtPackRoot); };
            Button browse = Ui.BrowseFolder(txtPackRoot);
            browse.AccessibleName = "Choose the folder to export to";
            btnExportPack = AdminUi.Primary("Download and unpack", "Download the driver pack, check it and unpack it", delegate { StartExportPack(); });
            btnOpenPack = AdminUi.Button("Open folder", "Open the folder with the drivers", delegate { if (exported != null) OpenPath(exported.Folder); });
            lblExported = AdminUi.Line("", null, wraps);
            txtPackFolder = LocalUi.ReadOnlyBox();
            txtPackFolder.AccessibleName = "Folder with the drivers";
            txtImport = Ui.Report();
            txtImport.Dock = DockStyle.Fill;
            txtImport.Height = Dpi.S(170);
            txtImport.AccessibleName = "Import script";
            txtReadme = Ui.Report();
            txtReadme.Dock = DockStyle.Fill;
            txtReadme.Height = Dpi.S(150);
            txtReadme.AccessibleName = "README";
            FieldGrid x = Parts.Grid();
            x.Add("Export to", txtPackRoot, browse);
            x.Note("The pack goes to <folder>\\DriverPacks\\<vendor>\\<model>\\<Windows>\\<version>. PatchVice checks the download against the vendor's checksum before it unpacks it.");
            x.Full(Parts.Wrap(btnExportPack, btnOpenPack));
            x.Full(lblExported);
            x.Add("Drivers folder", txtPackFolder, LocalUi.CopyButton(txtPackFolder));
            x.Heading("Import script for Configuration Manager");
            x.Full(txtImport);
            x.Full(Parts.Wrap(AdminUi.Button("Copy script", "Copy the import script", delegate { if (txtImport.Text.Length > 0) Menus.Copy(txtImport.Text); })));
            x.Heading("README: how to use the pack in a task sequence or with Intune");
            x.Full(txtReadme);
            x.Full(Parts.Wrap(AdminUi.Button("Copy README", "Copy the README", delegate { if (txtReadme.Text.Length > 0) Menus.Copy(txtReadme.Text); })));
            driversView.Add(new Card("2. Download and unpack", x));
        }

        Vendor PackVendor { get { return Vendors.FromManufacturer(cmbPackVendor.Text); } }

        DriverPackInfo SelectedPack
        {
            get { return lvPacks.SelectedItems.Count > 0 ? lvPacks.SelectedItems[0].Tag as DriverPackInfo : null; }
        }

        void SyncDrivers()
        {
            if (btnFindPacks == null) return;
            btnFindPacks.Enabled = !IsBusy;
            btnExportPack.Enabled = SelectedPack != null && !IsBusy;
            btnOpenPack.Enabled = exported != null;
        }

        public void SetPackModel(Vendor v, string modelOrId)
        {
            cmbPackVendor.SelectedIndex = Math.Max(0, Array.IndexOf(VendorNames, Vendors.Name(v)));
            txtPackModel.Text = modelOrId;
            if (!IsBusy) StartFindPacks();
        }

        void StartFindPacks()
        {
            if (IsBusy) return;
            Vendor v = PackVendor;
            string query = txtPackModel.Text.Trim();
            string os = PackageWork.OsWord(cmbPackOs.Text);
            if (query.Length == 0) { ShowResult(ResultKind.Info, "Type a model name or a system id.", "For example Latitude 7440 or 0BDA."); return; }
            List<DriverPackInfo> all = null;
            List<string> warnings = new List<string>();
            bool isDemo = demo;
            lock (packCache) { if (packCache.ContainsKey(v)) all = packCache[v]; }
            RunPkg("Loading the " + Vendors.Name(v) + " driver packs", delegate (IJob job)
            {
                if (all != null) return;
                job.Progress(-1, "Loading the " + Vendors.Name(v) + " driver pack list");
                all = isDemo ? DemoFleet.DriverPacks(v) : AdminCatalogs.LoadPacks(v, job.Cancel, warnings);
                lock (packCache) packCache[v] = all;
            }, delegate
            {
                packsShown = PackageWork.MatchPacks(all, query, os);
                FillPacks();
                lblPackNote.Text = warnings.Count > 0 ? warnings[0] : "";
                if (packsShown.Count == 0) ShowResult(ResultKind.Info, "No " + Vendors.Name(v) + " driver pack matches \"" + query + "\".", "Try the system id, or a shorter model name.");
                else ShowDone(packsShown.Count + (packsShown.Count == 1 ? " driver pack found." : " driver packs found."));
            });
        }

        void FillPacks()
        {
            lvPacks.BeginUpdate();
            lvPacks.Items.Clear();
            foreach (DriverPackInfo p in packsShown)
                lvPacks.Items.Add(AdminUi.Row(p, p.Model ?? "", p.Os ?? "", p.Version ?? "", FleetView.DateOnly(p.ReleaseDate), p.Size > 0 ? BusyHints.Size(p.Size) : "", string.Join(", ", p.SystemIds.ToArray())));
            lvPacks.EndUpdate();
            if (lvPacks.Items.Count > 0) lvPacks.Items[0].Selected = true;
            SyncDrivers();
        }

        void StartExportPack()
        {
            if (IsBusy) return;
            DriverPackInfo p = SelectedPack;
            if (p == null) { ShowResult(ResultKind.Info, "Choose a driver pack in the list first.", ""); return; }
            string root = WorkRoot(txtPackRoot);
            if (root == null) { ShowResult(ResultKind.Info, "Choose a folder to export to.", "A short path such as C:\\DriverPacks works best."); return; }
            DriverPackPlan plan = new DriverPackPlan();
            plan.Pack = p;
            plan.Root = root;
            bool isDemo = demo;
            DriverPackExportResult res = null;
            RunPkg("Downloading and unpacking " + p.Model + " " + p.Os, delegate (IJob job)
            {
                IFileFetcher f = isDemo ? (IFileFetcher)new DemoFetcher() : AdminCatalogs.Fetcher();
                IExtractRunner runner = isDemo ? (IExtractRunner)new DemoExtractRunner(DriverPackExporter.TargetFolder(Path.Combine(root, "DriverPacks"), p)) : new ProcessExtractRunner(job.Cancel, job.Log);
                if (isDemo) plan.Pack = DemoFetcher.PackWithHash(p);
                res = PackageBuilds.ExportDriverPack(plan, f, runner, delegate (int percent, string text) { job.Progress(percent, text); }, job.Cancel);
            }, delegate
            {
                if (res == null) return;
                ShowExported(res, p);
            });
        }

        void ShowExported(DriverPackExportResult res, DriverPackInfo p)
        {
            exported = res;
            txtPackFolder.Text = res.Folder;
            lblExported.Text = FleetView.N(res.FileCount) + " files, " + FleetView.N(res.InfCount) + " drivers (.inf)." + (res.Warnings.Count > 0 ? " " + string.Join(" ", res.Warnings.ToArray()) : "");
            lblExported.Tag = res.Warnings.Count > 0 ? "warn" : null;
            UiStyle.Apply(lblExported, Theme);
            try { txtImport.Text = File.ReadAllText(res.ImportScriptPath); } catch (Exception) { txtImport.Text = DriverPackExporter.ImportScript(p); }
            try { txtReadme.Text = File.ReadAllText(res.ReadmePath); } catch (Exception) { txtReadme.Text = ""; }
            SyncDrivers();
            ShowDone(p.Model + " " + p.Os + " is unpacked.", OpenFolderAction(res.Folder, "Open folder"));
        }

        void ShotDrivers(string sel)
        {
            cmbPackVendor.SelectedIndex = 0;
            txtPackModel.Text = "Latitude 7440";
            packsShown = PackageWork.MatchPacks(DemoFleet.DriverPacks(Vendor.Dell), "Latitude 7440", null);
            FillPacks();
            if (sel != "exported" || packsShown.Count == 0) return;
            DriverPackInfo p = packsShown[0];
            DriverPackPlan plan = new DriverPackPlan();
            plan.Pack = DemoFetcher.PackWithHash(p);
            plan.Root = Path.Combine(Path.GetTempPath(), "PatchViceShot" + Guid.NewGuid().ToString("N").Substring(0, 6));
            try
            {
                DriverPackExportResult r = PackageBuilds.ExportDriverPack(plan, new DemoFetcher(), new DemoExtractRunner(DriverPackExporter.TargetFolder(Path.Combine(plan.Root, "DriverPacks"), p)), null, CancellationToken.None);
                ShowExported(r, p);
                txtPackFolder.Text = @"C:\Users\alex\AppData\Local\PatchVice\Packages\DriverPacks\Dell\Latitude 7440\Windows 11\A07";
            }
            catch (Exception ex) { Log("Demo export failed: " + ex.Message); }
        }
    }

    // The demo "unpacks" a pack by writing a few driver files.
    sealed class DemoExtractRunner : IExtractRunner
    {
        readonly string folder;
        public DemoExtractRunner(string folder) { this.folder = folder; }

        public int Run(string exe, string args, string workDir, int timeoutMs)
        {
            string[] names = { "Network\\intel_wifi\\netwtw08.inf", "Network\\realtek_lan\\rtcx21x64.inf", "Audio\\realtek\\hdxrt.inf", "Chipset\\intel\\iaLPSS2_I2C_ADL.inf", "Graphics\\intel\\iigd_dch.inf", "Storage\\intel_rst\\iaStorVD.inf" };
            foreach (string n in names)
            {
                string path = Path.Combine(folder, n.Replace('\\', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, "; demo driver file\r\n");
            }
            return 0;
        }
    }
}
