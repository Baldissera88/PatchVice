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

    // The BIOS app tab: choose a model and its BIOS, build the package and the .intunewin.
    public sealed partial class PackagesPage
    {
        ComboBox cmbVendor, cmbModel, cmbOs, cmbPassword;
        TextBox txtIds, txtPwFile, txtBiosRoot, txtInstallCmd, txtUninstallCmd, txtPackagePath;
        Button btnLoadBios, btnBuild, btnOpenBuilt, btnPwBrowse;
        ListView lvBios;
        Label lblIdsNote, lblBiosNote, lblBuilt, lblPolicy;
        List<CatalogUpdate> biosList = new List<CatalogUpdate>();
        BiosBuildResult built;
        bool settingModel;

        static readonly string[] VendorNames = { "Dell", "HP", "Lenovo" };

        void BuildBios()
        {
            lblPolicy = AdminUi.Line("BIOS updates are turned off by your organization (policy), so no BIOS app is made here.", "warn", wraps);
            lblPolicy.Visible = false;
            cmbVendor = AdminUi.Combo("Vendor", VendorNames);
            cmbVendor.Width = Dpi.S(140);
            cmbModel = new ComboBox();
            cmbModel.DropDownStyle = ComboBoxStyle.DropDown;
            cmbModel.Width = Dpi.S(320);
            cmbModel.AccessibleName = "Model";
            txtIds = AdminUi.Text("System ids", "", 0);
            lblIdsNote = AdminUi.Note("", wraps);
            cmbOs = AdminUi.Combo("Windows to look up the catalog for", "Windows 11 24H2", "Windows 11 25H2", "Windows 11 23H2", "Windows 10 22H2");
            cmbOs.Width = Dpi.S(160);
            btnLoadBios = AdminUi.Primary("Load the BIOS list", "Load the BIOS list of the model from the vendor catalog", delegate { StartLoadBios(); });
            lvBios = AdminUi.List("BIOS updates of the model", 150, 4, false, "Version|110", "Released|110", "Size|90|r", "Severity|110", "File|240");
            lvBios.SelectedIndexChanged += delegate { SyncBios(); };
            lblBiosNote = AdminUi.Note("", wraps);
            cmbPassword = AdminUi.Combo("BIOS password", "The PCs have no BIOS password", "The PCs have a BIOS password");
            cmbPassword.Width = Dpi.S(260);
            txtPwFile = AdminUi.Text("BIOS password file", "", 0);
            btnPwBrowse = Ui.BrowseFile(txtPwFile, "All files (*.*)|*.*", false);
            btnPwBrowse.AccessibleName = "Choose the BIOS password file";
            cmbVendor.SelectedIndexChanged += delegate { VendorChanged(); };
            cmbModel.TextChanged += delegate { if (!settingModel) ModelTyped(); };
            cmbModel.SelectedIndexChanged += delegate { if (!settingModel) ModelTyped(); };
            cmbPassword.SelectedIndexChanged += delegate { SyncBios(); };

            FieldGrid g = Parts.Grid();
            g.Full(lblPolicy);
            g.Add("Vendor", Ui.Row(cmbVendor));
            g.Add("Model", Ui.Row(cmbModel));
            g.Add("System id", txtIds);
            g.Full(lblIdsNote);
            g.Add("Windows", Ui.Row(cmbOs));
            g.Full(Parts.Wrap(btnLoadBios));
            g.Full(lvBios);
            g.Full(lblBiosNote);
            g.Add("BIOS password", Ui.Row(cmbPassword));
            g.Add("Password file", txtPwFile, btnPwBrowse);
            g.Note("The package installs only on the model that matches the system id, only on AC power, suspends BitLocker when needed and asks Intune for the restart. Dell passwords are a plain text file inside the package; HP passwords are the .bin file that HP's tool makes.");
            biosView.Add(new Card("1. Choose the BIOS", g));

            txtBiosRoot = AdminUi.Text("Work folder", "", 0);
            txtBiosRoot.Leave += delegate { RememberRoot(txtBiosRoot); };
            Button browse = Ui.BrowseFolder(txtBiosRoot);
            browse.AccessibleName = "Choose the work folder";
            btnBuild = AdminUi.Primary("Build package", "Download the BIOS and build the .intunewin package", delegate { StartBuildBios(); });
            btnOpenBuilt = AdminUi.Button("Open folder", "Open the folder with the package", delegate { if (built != null) OpenPath(built.OutputFolder); });
            lblBuilt = AdminUi.Line("", null, wraps);
            txtInstallCmd = LocalUi.ReadOnlyBox();
            txtInstallCmd.AccessibleName = "Install command";
            txtUninstallCmd = LocalUi.ReadOnlyBox();
            txtUninstallCmd.AccessibleName = "Uninstall command";
            txtPackagePath = LocalUi.ReadOnlyBox();
            txtPackagePath.AccessibleName = "The .intunewin file";
            FieldGrid b = Parts.Grid();
            b.Add("Work folder", txtBiosRoot, browse);
            b.Note("PatchVice downloads the vendor file here, checks it against the vendor's checksum, builds the package folder and packs it as an .intunewin file.");
            b.Full(Parts.Wrap(btnBuild, btnOpenBuilt));
            b.Full(lblBuilt);
            b.Add(".intunewin file", txtPackagePath, LocalUi.CopyButton(txtPackagePath));
            b.Add("Install command", txtInstallCmd, LocalUi.CopyButton(txtInstallCmd));
            b.Add("Uninstall command", txtUninstallCmd, LocalUi.CopyButton(txtUninstallCmd));
            biosView.Add(new Card("2. Build the package", b));
        }

        void OpenPath(string path)
        {
            string err = ResultActions.Reveal(path);
            if (err != null) ShowResult(ResultKind.Failed, "The folder could not be opened.", err);
        }

        Vendor SelectedVendor { get { return Vendors.FromManufacturer(cmbVendor.Text); } }

        // The models of the fleet that was read, for the chosen vendor.
        void FillVendorModels()
        {
            string keep = cmbModel.Text;
            settingModel = true;
            cmbModel.Items.Clear();
            FleetResult f = AdminShare.Fleet;
            if (f != null)
                foreach (FleetModel m in f.Models)
                {
                    if (m.Vendor != SelectedVendor) continue;
                    string name = m.Vendor == Vendor.Lenovo && m.ModelNames.Count > 0 ? m.ModelNames[0] : m.Model;
                    if (!cmbModel.Items.Contains(name)) cmbModel.Items.Add(name);
                }
            cmbModel.Text = keep;
            settingModel = false;
        }

        void VendorChanged()
        {
            Vendor v = SelectedVendor;
            FillVendorModels();
            lblIdsNote.Text = IdsNote(v);
            cmbPassword.Enabled = v != Vendor.Lenovo;
            if (v == Vendor.Lenovo) cmbPassword.SelectedIndex = 0;
            if (!settingModel) txtIds.Text = GuessId(v, cmbModel.Text.Trim());
            ClearBiosList();
            SyncBios();
        }

        static string IdsNote(Vendor v)
        {
            switch (v)
            {
                case Vendor.Dell: return "The Dell system id (SystemSKU), 4 characters like 0BDA. Several models can share a package: separate the ids with commas. Find it with (Get-CimInstance Win32_ComputerSystem).SystemSKUNumber.";
                case Vendor.HP: return "The HP platform id, 4 characters like 8B41 (Win32_BaseBoard Product). Separate several ids with commas.";
                default: return "The Lenovo machine type: the first 4 characters of the model, like 21HD. It is filled in from the model name.";
            }
        }

        // A model that was typed or picked: Lenovo ids come from the name, Dell and HP ids from what was typed before.
        void ModelTyped()
        {
            Vendor v = SelectedVendor;
            string model = cmbModel.Text.Trim();
            if (model.Length == 0) return;
            string id = GuessId(v, model);
            if (!string.IsNullOrEmpty(id)) txtIds.Text = id;
            ClearBiosList();
            SyncBios();
        }

        static string GuessId(Vendor v, string model)
        {
            if (v == Vendor.Lenovo) return model.Length >= 4 && System.Text.RegularExpressions.Regex.IsMatch(model.Substring(0, 4), "^[0-9A-Za-z]{4}$") ? model.Substring(0, 4).ToUpperInvariant() : "";
            string saved = SystemIdStore.Get(v, model);
            if (!string.IsNullOrEmpty(saved)) return saved;
            return "";
        }

        public void SetBiosModel(Vendor v, string model, string id)
        {
            cmbVendor.SelectedIndex = Math.Max(0, Array.IndexOf(VendorNames, Vendors.Name(v)));
            settingModel = true;
            cmbModel.Text = model;
            settingModel = false;
            txtIds.Text = string.IsNullOrEmpty(id) ? GuessId(v, model) : id;
            ClearBiosList();
            SyncBios();
            if (!string.IsNullOrEmpty(txtIds.Text) && !IsBusy) StartLoadBios();
        }

        void ClearBiosList()
        {
            biosList = new List<CatalogUpdate>();
            lvBios.Items.Clear();
            lblBiosNote.Text = "";
        }

        bool BiosBlocked { get { return Policy.DisableBiosUpdates || !Policy.AllowsKind(UpdateKind.Bios); } }

        CatalogUpdate SelectedBios
        {
            get { return lvBios.SelectedItems.Count > 0 ? lvBios.SelectedItems[0].Tag as CatalogUpdate : null; }
        }

        void SyncBios()
        {
            if (btnLoadBios == null) return;
            bool blocked = BiosBlocked;
            lblPolicy.Visible = blocked;
            btnLoadBios.Enabled = !blocked && !IsBusy;
            btnBuild.Enabled = !blocked && SelectedBios != null && !IsBusy;
            btnOpenBuilt.Enabled = built != null;
            bool pw = cmbPassword.Enabled && cmbPassword.SelectedIndex == 1;
            txtPwFile.Enabled = pw;
            btnPwBrowse.Enabled = pw;
            if (lblIdsNote.Text.Length == 0) lblIdsNote.Text = IdsNote(SelectedVendor);
            SyncPublish();
        }

        // Null when the choices are complete, else the words to say what is missing.
        string BiosProblem(out List<string> ids)
        {
            ids = PackageWork.SplitIds(txtIds.Text);
            if (cmbModel.Text.Trim().Length == 0) return "Type or choose the model.";
            if (ids.Count == 0) return "Type the system id of the model.";
            foreach (string id in ids)
            {
                string bad = SystemIdStore.Problem(SelectedVendor, id);
                if (bad != null) return id + ": " + bad;
            }
            return null;
        }

        // ---------- load the list ----------

        void StartLoadBios()
        {
            if (IsBusy) return;
            List<string> ids;
            string problem = BiosProblem(out ids);
            if (problem != null) { ShowResult(ResultKind.Info, problem, ""); return; }
            Vendor v = SelectedVendor;
            string model = cmbModel.Text.Trim();
            OsChoice os = OsChoice.All[Math.Max(0, cmbOs.SelectedIndex)];
            bool isDemo = demo;
            List<CatalogUpdate> found = new List<CatalogUpdate>();
            List<string> warnings = new List<string>();
            RunPkg("Loading the " + Vendors.Name(v) + " BIOS list for " + model, delegate (IJob job)
            {
                if (isDemo) { found.AddRange(DemoFleet.BiosUpdates(v, model)); return; }
                IVendorCatalog cat = AdminCatalogs.For(v);
                foreach (string id in ids)
                {
                    job.Progress(-1, "Loading the " + Vendors.Name(v) + " catalog for " + id);
                    CatalogResult r = cat.Load(BiosLookup.Synthetic(v, model, id, os), AdminCatalogs.Source(), job.Cancel);
                    foreach (CatalogUpdate u in PackageWork.BiosList(r.Updates))
                    {
                        bool have = false;
                        foreach (CatalogUpdate x in found) if (x.Id == u.Id) { have = true; break; }
                        if (!have) found.Add(u);
                    }
                    warnings.AddRange(r.Warnings);
                }
            }, delegate
            {
                biosList = PackageWork.BiosList(found);
                FillBios(warnings);
                if (biosList.Count == 0) ShowResult(ResultKind.Info, "The " + Vendors.Name(v) + " catalog lists no BIOS for " + model + ".", "Check the system id, or choose another Windows.");
                else ShowDone(biosList.Count + (biosList.Count == 1 ? " BIOS" : " BIOS updates") + " found. The newest, " + biosList[0].Version + ", is chosen.");
            });
        }

        void FillBios(List<string> warnings)
        {
            lvBios.BeginUpdate();
            lvBios.Items.Clear();
            foreach (CatalogUpdate u in biosList)
                lvBios.Items.Add(AdminUi.Row(u, u.Version ?? "", FleetView.DateOnly(u.ReleaseDate), u.Size > 0 ? BusyHints.Size(u.Size) : "", PackageWork.SeverityWord(u.Severity), u.FileName ?? ""));
            lvBios.EndUpdate();
            if (lvBios.Items.Count > 0) lvBios.Items[0].Selected = true;
            StringBuilder w = new StringBuilder();
            foreach (string s in warnings) { if (w.Length > 0) w.Append(' '); w.Append(s); if (w.Length > 400) break; }
            lblBiosNote.Text = w.ToString();
            SyncBios();
        }

        // ---------- build ----------

        void StartBuildBios()
        {
            if (IsBusy) return;
            if (BiosBlocked) return;
            List<string> ids;
            string problem = BiosProblem(out ids);
            if (problem != null) { ShowResult(ResultKind.Info, problem, ""); return; }
            CatalogUpdate u = SelectedBios;
            if (u == null) { ShowResult(ResultKind.Info, "Choose a BIOS in the list first.", "Choose Load the BIOS list."); return; }
            string root = WorkRoot(txtBiosRoot);
            if (root == null) { ShowResult(ResultKind.Info, "Choose a work folder.", "A short path such as C:\\Packages works best."); return; }
            BiosBuildPlan plan = new BiosBuildPlan();
            plan.Vendor = SelectedVendor;
            plan.Model = cmbModel.Text.Trim();
            plan.SystemIds = ids;
            plan.Update = u;
            plan.Root = root;
            if (cmbPassword.Enabled && cmbPassword.SelectedIndex == 1)
            {
                plan.PasswordMode = plan.Vendor == Vendor.Dell ? BiosPasswordMode.DellPlain : BiosPasswordMode.HpBin;
                plan.PasswordFile = CleanRoot(txtPwFile.Text);
                if (plan.PasswordFile != null && !File.Exists(plan.PasswordFile)) { ShowResult(ResultKind.Info, "The BIOS password file was not found.", plan.PasswordFile); return; }
            }
            bool isDemo = demo;
            BiosBuildResult result = null;
            RunPkg("Building the BIOS package for " + plan.Model, delegate (IJob job)
            {
                IFileFetcher f = isDemo ? (IFileFetcher)new DemoFetcher() : AdminCatalogs.Fetcher();
                BiosBuildPlan p = plan;
                if (isDemo) p.Update = DemoFetcher.WithHash(plan.Update);
                result = PackageBuilds.BuildBios(p, f, delegate (int percent, string text) { job.Progress(percent, text); }, job.Cancel);
            }, delegate
            {
                if (result == null) return;
                ShowBuilt(result, plan);
            });
        }

        void ShowBuilt(BiosBuildResult r, BiosBuildPlan plan)
        {
            built = r;
            BiosPackageResult b = r.Package;
            txtPackagePath.Text = r.IntuneWinPath;
            txtInstallCmd.Text = b.InstallCommand;
            txtUninstallCmd.Text = b.UninstallCommand;
            lblBuilt.Text = b.DisplayName + " is ready." + (b.Warnings.Count > 0 ? " " + string.Join(" ", b.Warnings.ToArray()) : "");
            lblBuilt.Tag = b.Warnings.Count > 0 ? "warn" : null;
            UiStyle.Apply(lblBuilt, Theme);
            txtAppName.Text = b.DisplayName;
            txtAppDesc.Text = b.Description;
            SyncBios();
            ShowDone(b.DisplayName + " is built as " + Path.GetFileName(r.IntuneWinPath) + ".",
                OpenFolderAction(r.OutputFolder, "Open folder"),
                new ResultAction("Publish to Intune", Glyph.Upload, delegate { StartPublish(); }));
        }

        // ---------- screenshots ----------

        void ShotBios(string sel)
        {
            cmbVendor.SelectedIndex = 0;
            settingModel = true;
            cmbModel.Text = "Latitude 7440";
            settingModel = false;
            txtIds.Text = "0BDA";
            lblIdsNote.Text = IdsNote(Vendor.Dell);
            biosList = PackageWork.BiosList(DemoFleet.BiosUpdates(Vendor.Dell, "Latitude 7440"));
            FillBios(new List<string>());
            if (sel == "built" || sel == "publishing" || sel == "published")
            {
                BiosBuildPlan plan = new BiosBuildPlan();
                plan.Vendor = Vendor.Dell;
                plan.Model = "Latitude 7440";
                plan.SystemIds = new List<string>(new string[] { "0BDA" });
                plan.Update = DemoFetcher.WithHash(SelectedBios);
                plan.Root = Path.Combine(Path.GetTempPath(), "PatchViceShot" + Guid.NewGuid().ToString("N").Substring(0, 6));
                try
                {
                    BiosBuildResult r = PackageBuilds.BuildBios(plan, new DemoFetcher(), null, CancellationToken.None);
                    // Show the folders as on a PC of the administrator.
                    ShowBuilt(r, plan);
                    txtPackagePath.Text = @"C:\Users\alex\AppData\Local\PatchVice\Packages\BIOS\Dell-Latitude_7440-BIOS-1.15.0\Intunewin\Install-PatchViceBios.intunewin";
                }
                catch (Exception ex) { Log("Demo build failed: " + ex.Message); }
                if (sel == "publishing" || sel == "published") ShotPublish(sel == "published");
            }
        }
    }

    // Gives the demo a download without a network: 64 KB of made-up bytes.
    sealed class DemoFetcher : IFileFetcher
    {
        public static byte[] Content()
        {
            byte[] b = new byte[64 * 1024];
            for (int i = 0; i < b.Length; i++) b[i] = (byte)(i * 31 + 7);
            return b;
        }

        public static CatalogUpdate WithHash(CatalogUpdate u)
        {
            CatalogUpdate c = new CatalogUpdate();
            c.Vendor = u.Vendor; c.Id = u.Id; c.Title = u.Title; c.Kind = u.Kind; c.Version = u.Version; c.ReleaseDate = u.ReleaseDate;
            c.Severity = u.Severity; c.DownloadUrl = u.DownloadUrl; c.FileName = u.FileName; c.Size = Content().Length; c.RebootRequired = u.RebootRequired;
            c.PasswordArgument = u.PasswordArgument; c.CompareVersion = u.CompareVersion;
            using (SHA256 h = SHA256.Create())
            {
                StringBuilder sb = new StringBuilder();
                foreach (byte x in h.ComputeHash(Content())) sb.Append(x.ToString("X2"));
                c.Sha256 = sb.ToString();
            }
            return c;
        }

        public static DriverPackInfo PackWithHash(DriverPackInfo p)
        {
            DriverPackInfo c = new DriverPackInfo();
            c.Vendor = p.Vendor; c.Model = p.Model; c.SystemIds = new List<string>(p.SystemIds); c.Os = p.Os; c.Arch = p.Arch; c.Version = p.Version;
            c.ReleaseDate = p.ReleaseDate; c.Url = p.Url; c.FileName = p.FileName; c.Size = Content().Length; c.ExtractCommand = p.ExtractCommand; c.PackType = p.PackType;
            using (SHA256 h = SHA256.Create())
            {
                StringBuilder sb = new StringBuilder();
                foreach (byte x in h.ComputeHash(Content())) sb.Append(x.ToString("X2"));
                c.Sha256 = sb.ToString();
            }
            return c;
        }

        public void Fetch(string url, string destFile, long maxBytes, Action<long, long> progress, CancellationToken cancel)
        {
            byte[] b = Content();
            File.WriteAllBytes(destFile, b);
            if (progress != null) progress(b.Length, b.Length);
        }
    }
}
