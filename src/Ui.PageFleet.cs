namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Windows.Forms;

    // Fleet: the Windows devices of an Intune tenant by vendor and model, with the BIOS version against the newest one in the
    // vendor catalog, and (second tab) the driver approvals of Windows Update for Business. The page is in four files:
    // this one (page, sign-in, reading, models, devices), Ui.FleetBios.cs (the newest BIOS and the system id), Ui.Approvals.cs
    // (driver approvals) and Ui.FleetDemo.cs (made-up data for screenshots).
    public sealed partial class FleetPage : ToolPage
    {
        public override string Id { get { return PageIds.Fleet; } }
        public override string Title { get { return "Fleet"; } }
        public override string Hint { get { return "Intune devices by vendor and model, with their BIOS version against the newest one."; } }

        readonly List<Label> wraps = new List<Label>();
        readonly PageStack top = new PageStack();
        readonly PageStack devicesView = new PageStack();
        readonly TabStrip tabs = new TabStrip();
        Card signCard;
        CheckBox chkAdmin;
        FlatButton btnRead;

        // the fleet
        Label lblSummary, lblWarn, lblModelNote, lblDevicesHead, lblCount, lblWhy;
        StatChip chipDevices, chipModels, chipBehind, chipUpToDate, chipUnknown;
        ListView lvModels, lvDevices;
        TextBox txtSearch;
        ComboBox cmbOs;
        Button btnFind, btnFindAll, btnSystemId, btnBiosApp, btnDriverPack, btnExportDevices, btnExportModels, btnExportOne;

        bool started, demo;
        FleetResult fleet;
        bool allFromCache;
        string fleetTenant;
        FleetModel current;
        int deviceSort;
        bool deviceDescending;
        List<FleetDevice> shownDevices = new List<FleetDevice>();
        // model key -> newest comparable BIOS, and why a model has none
        readonly Dictionary<string, string> newest = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> lookupNotes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        EventHandler signInChanged;

        public FleetPage()
        {
            MarkBeta(); // 1.6.3
            BuildTop();
            BuildDevices();
            BuildApprovals();
            BuildSmart();
            BuildSecurity();
            BuildHolds();
            Body.Controls.Add(holdsView);
            Body.Controls.Add(securityView);
            Body.Controls.Add(smartView);
            Body.Controls.Add(approvalsView);
            Body.Controls.Add(devicesView);
            Body.Controls.Add(top);
            AdminUi.FollowWidth(Body, wraps);
            btnRead = Parts.Head("Read the fleet", Glyph.Cloud, delegate { ReadFleet(); });
            btnRead.AccessibleName = "Read the fleet";
            AddHeadButton(btnRead);
            signInChanged = delegate { if (IsHandleCreated) BeginInvoke((MethodInvoker)OnSignInChanged); else OnSignInChanged(); };
            SignInState.Changed += signInChanged;
            ShowTab(0);
            SyncAll();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) SignInState.Changed -= signInChanged;
            base.Dispose(disposing);
        }

        public static string ModelKey(FleetModel m) { return Vendors.Name(m.Vendor) + "|" + m.Model; }

        // ---------- building ----------

        void BuildTop()
        {
            chkAdmin = Ui.Check("Ask for the Fleet and driver approval permissions when I sign in", SignInConfig.AdminWanted);
            chkAdmin.AccessibleName = "Ask for the Fleet and driver approval permissions";
            chkAdmin.CheckedChanged += delegate { Settings.SetBool(SignInConfig.AdminPermissionsKey, chkAdmin.Checked); };
            Label why = AdminUi.Line("Sign in with an Intune administrator account to read your devices. PatchVice only reads the device list and the BIOS version of each device. The driver approvals tab can also change driver profiles of Windows Update for Business.", null, wraps);
            Label perm = AdminUi.Note("The sign-in asks for DeviceManagementManagedDevices.Read.All (devices) and DeviceManagementConfiguration.ReadWrite.All (driver approvals). An administrator may have to consent to them once. Turn the box off to ask only for what publishing apps needs. It takes effect at the next sign-in.", wraps);
            signCard = Parts.CardOf("Sign in to Intune", why, new SignInStrip(), chkAdmin, perm);
            top.Add(signCard);
            tabs.SetTabs("Devices by model", "Driver approvals", "Smart updates", "Security", "Holds");
            tabs.AccessibleName = "Fleet sections";
            tabs.Dock = DockStyle.Fill;
            tabs.SelectedChanged += delegate { ShowTab(tabs.Selected); if (tabs.Selected == 1) MaybeReadProfiles(); if (tabs.Selected == 2) MaybeReadSmart(); if (tabs.Selected == 3) FillSecurity(); if (tabs.Selected == 4) FillHolds(); };
            top.Add(tabs);
        }

        Control Chips()
        {
            chipDevices = new StatChip("Devices", 0);
            chipModels = new StatChip("Models", 0);
            chipBehind = new StatChip("Behind", 1);
            chipUpToDate = new StatChip("Up to date", 0);
            chipUnknown = new StatChip("Unknown", 3);
            StatChip[] all = { chipDevices, chipModels, chipBehind, chipUpToDate, chipUnknown };
            foreach (StatChip c in all)
            {
                c.TabStop = false;
                c.Cursor = Cursors.Default;
                c.Emphasis = c == chipBehind || c == chipUnknown;
                c.AccessibleName = c.Label;
                c.AccessibleRole = AccessibleRole.StaticText;
            }
            chipDevices.Selected = false;
            chipModels.Selected = false;
            return Parts.Wrap(chipDevices, chipModels, chipBehind, chipUpToDate, chipUnknown);
        }

        void BuildDevices()
        {
            lblSummary = AdminUi.Line("", null, wraps);
            lblSummary.Font = Fonts.UiSemibold;
            lblWarn = AdminUi.Line("", "warn", wraps);
            btnExportModels = AdminUi.Button("Export models...", "Export the models to a CSV file", delegate { ExportModels(); });
            btnExportDevices = AdminUi.Button("Export all devices...", "Export all devices to a CSV file", delegate { ExportDevices(null); });
            Control note = AdminUi.Note("PatchVice reads the Windows devices of Intune and the BIOS version each one reports. It only reads: nothing is changed in your tenant from this tab. The BIOS versions are kept on this PC so the next read is fast.", wraps);
            devicesView.Add(Parts.CardOf("Your fleet", lblSummary, Chips(), lblWarn, Parts.Wrap(btnExportModels, btnExportDevices), note));

            cmbOs = AdminUi.Combo("Windows to look up the catalog for", "Windows 11 24H2", "Windows 11 25H2", "Windows 11 23H2", "Windows 10 22H2");
            cmbOs.Width = Dpi.S(160);
            btnFind = AdminUi.Primary("Find the newest BIOS", "Find the newest BIOS of the chosen model", delegate { FindNewest(SelectedModels(false)); });
            btnFindAll = AdminUi.Button("Find for all models", "Find the newest BIOS of every model", delegate { FindNewest(AllModels()); });
            btnSystemId = AdminUi.Button("System id...", "Type the system id of the chosen model", delegate { ChangeSystemId(); });
            btnBiosApp = AdminUi.Button("Make a BIOS app", "Make an Intune app for the BIOS of the chosen model", delegate { HandToPackages("bios-model"); });
            btnDriverPack = AdminUi.Button("Driver pack", "Make a driver pack for the chosen model", delegate { HandToPackages("drivers-model"); });
            Label osLabel = AdminUi.Caption("Windows");
            lvModels = AdminUi.List("Models", 225, 1, false, "Vendor|70", "Model|230", "Devices|70|r", "BIOS versions in use|250", "Newest BIOS|100", "Where they stand|190");
            lvModels.SelectedIndexChanged += delegate { OnModelSelected(); };
            lvModels.DoubleClick += delegate { if (btnFind.Enabled) FindNewest(SelectedModels(false)); };
            lblModelNote = AdminUi.Note("", wraps);
            Control modelNote = AdminUi.Note("Select a model to see its devices. The newest BIOS comes from the vendor catalog: Lenovo by machine type, HP by platform name, Dell by a system id that you type once (Intune does not tell it).", wraps);
            devicesView.Add(Parts.CardOf("Models", modelNote, Parts.Wrap(osLabel, cmbOs, btnFind, btnFindAll, btnSystemId, btnBiosApp, btnDriverPack), lvModels, lblModelNote));

            lblDevicesHead = AdminUi.Line("Devices", null, wraps);
            lblDevicesHead.Font = Fonts.UiSemibold;
            txtSearch = AdminUi.Text("Search the devices", "", 240);
            txtSearch.TextChanged += delegate { FillDevices(); };
            btnExportOne = AdminUi.Button("Export these...", "Export the devices shown to a CSV file", delegate { ExportDevices(shownDevices); });
            lblCount = AdminUi.Note("", wraps);
            lblCount.Margin = new Padding(8, 6, 0, 0);
            lvDevices = AdminUi.List("Devices of the chosen model", 300, 2, false, "Device|150", "Serial|110", "User|200", "BIOS|120", "Last sync|130", "Status|100");
            lvDevices.ColumnClick += delegate (object s, ColumnClickEventArgs e)
            {
                if (deviceSort == e.Column) deviceDescending = !deviceDescending; else { deviceSort = e.Column; deviceDescending = false; }
                FillDevices();
            };
            lvDevices.SelectedIndexChanged += delegate { ShowWhy(); };
            lblWhy = AdminUi.Note("", wraps);
            Label find = AdminUi.Caption("Search");
            devicesView.Add(Parts.CardOf("Devices", lblDevicesHead, Parts.Wrap(find, txtSearch, btnExportOne, lblCount), lvDevices, lblWhy));
        }

        // ---------- shell ----------

        public override void Activate(ShellContext ctx, string state)
        {
            base.Activate(ctx, state);
            if (!started)
            {
                started = true;
                demo = Host != null && Host.IsShot;
                if (demo) LoadDemo();
                else
                {
                    LoadCache();
                    SignInState.RestoreQuietly(this);
                }
            }
            SyncAll();
        }

        public override bool FocusSearch()
        {
            if (tabs.Selected == 1) { txtApprovalSearch.Focus(); return true; }
            if (tabs.Selected == 2) { smartList.Search.Focus(); return true; }
            txtSearch.Focus();
            return true;
        }

        public override void RefreshPage()
        {
            SyncAll();
        }

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            l.Add(new PageCommand("Fleet: read the fleet", "Read the Windows devices and their BIOS versions from Intune", delegate { ReadFleet(); }));
            l.Add(new PageCommand("Fleet: find the newest BIOS for all models", "Look every model up in the vendor catalog", delegate { FindNewest(AllModels()); }));
            l.Add(new PageCommand("Fleet: export all devices to CSV", "Save the device list as a CSV file", delegate { ExportDevices(null); }));
            l.Add(new PageCommand("Fleet: devices by model", "Show the models and their devices", delegate { tabs.Selected = 0; }));
            l.Add(new PageCommand("Fleet: driver approvals", "Approve, decline or pause drivers of Windows Update for Business", delegate { tabs.Selected = 1; }));
            l.Add(new PageCommand("Fleet: Smart updates status", "Read the Smart updates status of every PC from the Intune remediation", delegate { tabs.Selected = 2; ReadSmartScripts(true); }));
            l.Add(new PageCommand("Fleet: security advisories", "Show which advisories may still reach the PCs of the fleet (at most)", delegate { tabs.Selected = 3; }));
            l.Add(new PageCommand("Fleet: read the driver profiles", "Read the driver update profiles of Intune", delegate { tabs.Selected = 1; ReadProfiles(); }));
            return l;
        }

        void ShowTab(int i)
        {
            devicesView.Visible = i == 0;
            approvalsView.Visible = i == 1;
            smartView.Visible = i == 2;
            securityView.Visible = i == 3;
            holdsView.Visible = i == 4;
            SyncAll();
        }

        void OnSignInChanged()
        {
            if (IsDisposed) return;
            if (!demo)
            {
                string t = TenantKey();
                if (t != null && t != fleetTenant && !busyReading)
                {
                    fleet = null;
                    current = null;
                    profiles = null;
                    inventory = null;
                    smartScripts = null;
                    smartScript = null;
                    if (!UseCentral) smartDevices = null; // 1.5 (I)
                    FillSmartAll();
                    LoadCache();
                }
            }
            SyncAll();
        }

        bool signedIn { get { return demo || SignInState.SignedIn; } }

        // The cache and the buttons follow the sign-in and what has been read.
        void SyncAll()
        {
            if (signCard == null) return;
            // 1.5 (I): the reports of the central store need no Intune sign-in.
            signCard.Visible = !signedIn && !(UseCentral && (tabs.Selected == 2 || tabs.Selected == 4));
            bool has = fleet != null;
            btnRead.Text = has ? "Read again" : "Read the fleet";
            btnRead.AutoWidth();
            btnRead.Enabled = !IsBusy && !SignInConfig.Disabled;
            FleetModel m = current;
            btnFind.Enabled = m != null && m.Vendor != Vendor.Unknown;
            btnFindAll.Enabled = has;
            btnSystemId.Enabled = m != null && m.Vendor != Vendor.Lenovo && m.Vendor != Vendor.Unknown;
            btnBiosApp.Enabled = m != null && m.Vendor != Vendor.Unknown;
            btnDriverPack.Enabled = btnBiosApp.Enabled;
            btnExportDevices.Enabled = has;
            btnExportModels.Enabled = has;
            btnExportOne.Enabled = shownDevices.Count > 0;
            SyncApprovals();
            SyncSmart();
            Invalidate(true);
        }

        // ---------- the cache and the read ----------

        // The tenant the cache file belongs to: the signed in tenant, else the one of Settings or the last sign-in.
        string TenantKey()
        {
            string t = AdminGraphClient.CurrentTenantId();
            if (!string.IsNullOrEmpty(t)) return t;
            try
            {
                string s = SignInConfig.CurrentTenant();
                if (s != null && s != "organizations") return s;
                return AccountStore.Default().LatestTenant();
            }
            catch (Exception) { return null; }
        }

        void LoadCache()
        {
            try
            {
                string t = TenantKey();
                fleetTenant = t;
                if (t == null) return;
                FleetResult r = FleetCache.Load(FleetView.CachePath(t));
                if (r == null || r.Devices.Count == 0) return;
                fleet = r;
                allFromCache = true;
                ApplyMarks();
                FillAll();
            }
            catch (Exception ex) { Log("The fleet cache could not be read: " + ex.Message); }
        }

        volatile bool busyReading;

        void ReadFleet()
        {
            if (IsBusy) return;
            if (demo)
            {
                fleet = DemoFleet.Fleet();
                allFromCache = false;
                fleet.FromCacheCount = 0;
                fleet.ReadAt = DemoFleet.Now.ToUniversalTime();
                ApplyMarks();
                FillAll();
                ShowDone("Read " + FleetView.N(fleet.Devices.Count) + " devices in " + fleet.Models.Count + " models (demo data).");
                return;
            }
            if (SignInConfig.Disabled) { ShowResult(ResultKind.Info, "Signing in is turned off by your administrator.", ""); return; }
            if (!SignInState.SignedIn)
            {
                SignInDialog.Show(FindForm(), false);
                if (!SignInState.SignedIn) return;
            }
            string tenant = AdminGraphClient.CurrentTenantId() ?? TenantKey();
            bool again = fleet != null;
            FleetOptions o = new FleetOptions();
            o.CacheFile = FleetView.CachePath(tenant);
            // Read again asks Intune for every BIOS version; the first read reuses what is younger than a day.
            o.CacheHours = again ? 0 : 24;
            o.Concurrency = 1;
            FleetResult result = null;
            busyReading = true;
            RunAdmin("Reading the fleet", delegate (IJob job)
            {
                try
                {
                    IAdminGraph g = AdminGraphClient.ForSignedInAccount(job.Log);
                    job.Progress(-1, "Reading the device list");
                    result = FleetReader.Read(g, o, delegate (int done, int total)
                    {
                        job.Progress(FleetView.Percent(done, total), FleetView.ProgressText(done, total));
                    }, job.Cancel);
                }
                finally { busyReading = false; }
            }, delegate
            {
                if (result == null) return;
                fleet = result;
                fleetTenant = tenant;
                allFromCache = result.FromCacheCount >= result.Devices.Count && result.Devices.Count > 0;
                Usage.Count(UsageCounters.FleetLoad);
                ApplyMarks();
                FillAll();
                string detail = result.Warnings.Count > 0 ? result.Warnings[0] : "";
                ShowDone("Read " + FleetView.N(result.Devices.Count) + " devices in " + result.Models.Count + (result.Models.Count == 1 ? " model." : " models."), detail);
            });
        }

        // Runs a job that talks to Intune. An error from Intune is shown in plain words, with what to do.
        void RunAdmin(string what, Action<IJob> work, Action done)
        {
            string problem = null;
            Run(what, delegate (IJob job)
            {
                try { work(job); }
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

        void ApplyMarks()
        {
            if (fleet == null) return;
            FleetCompare.Mark(fleet, delegate (FleetModel m)
            {
                string v;
                return newest.TryGetValue(ModelKey(m), out v) ? v : null;
            });
        }

        // ---------- filling the lists ----------

        void FillAll()
        {
            AdminShare.Fleet = fleet;
            FillSummary();
            FillModels();
            if (tabs.Selected == 3) FillSecurity();
            if (tabs.Selected == 4) FillHolds();
            SyncAll();
        }

        void FillSummary()
        {
            if (fleet == null)
            {
                lblSummary.Text = signedIn ? "Nothing read yet. Choose Read the fleet." : "Sign in, then choose Read the fleet.";
                lblWarn.Text = "";
                lblWarn.Visible = false;
                chipDevices.SetCount(0, false); chipModels.SetCount(0, false); chipBehind.SetCount(0, false); chipUpToDate.SetCount(0, false); chipUnknown.SetCount(0, false);
                return;
            }
            int behind = 0, ok = 0, unknown = 0, notChecked = 0;
            foreach (FleetDevice d in fleet.Devices)
            {
                if (d.Status == FleetStatus.Behind) behind++;
                else if (d.Status == FleetStatus.UpToDate) ok++;
                else if (d.Status == FleetStatus.Unknown) unknown++;
                else notChecked++;
            }
            string note = FleetView.ReadNote(fleet, demo ? DemoFleet.Now : DateTime.Now, allFromCache);
            lblSummary.Text = FleetView.N(fleet.Devices.Count) + " Windows devices in " + fleet.Models.Count + (fleet.Models.Count == 1 ? " model. " : " models. ") + note + ".";
            chipDevices.SetCount(fleet.Devices.Count, false);
            chipModels.SetCount(fleet.Models.Count, false);
            chipBehind.SetCount(behind, behind > 0);
            chipUpToDate.SetCount(ok, false);
            chipUnknown.SetCount(unknown, unknown > 0);
            chipUnknown.Label = notChecked > 0 ? "Unknown or not checked" : "Unknown";
            chipUnknown.SetCount(unknown + notChecked, unknown > 0);
            chipUnknown.Fit();
            StringBuilder w = new StringBuilder();
            foreach (string s in fleet.Warnings) { if (w.Length > 0) w.Append(' '); w.Append(s); }
            if (notChecked > 0 && newest.Count == 0) { if (w.Length > 0) w.Append(' '); w.Append("Choose Find for all models to compare the BIOS versions with the newest ones."); }
            lblWarn.Text = w.ToString();
            lblWarn.Visible = w.Length > 0;
            lblWarn.Tag = "warn";
            UiStyle.Apply(lblWarn, Theme);
        }

        static string ModelText(FleetModel m)
        {
            if (m.Vendor == Vendor.Lenovo && m.ModelNames.Count > 0)
                return m.Model + " (" + m.ModelNames[0] + (m.ModelNames.Count > 1 ? ", +" + (m.ModelNames.Count - 1) : "") + ")";
            return m.Model;
        }

        void FillModels()
        {
            string keep = current == null ? null : ModelKey(current);
            lvModels.BeginUpdate();
            lvModels.Items.Clear();
            ListViewItem pick = null;
            if (fleet != null)
            {
                foreach (FleetModel m in fleet.Models)
                {
                    string newestText = m.NewestBios ?? (lookupNotes.ContainsKey(ModelKey(m)) ? "Not found" : "");
                    string stand = FleetView.ModelSummary(m);
                    if (m.NewestBios == null && lookupNotes.ContainsKey(ModelKey(m))) stand = "Not found, see below";
                    ListViewItem i = AdminUi.Row(m, Vendors.Name(m.Vendor), ModelText(m), FleetView.N(m.DeviceCount), FleetView.BiosSpread(m, 3), newestText, stand);
                    lvModels.Items.Add(i);
                    if (keep != null && ModelKey(m) == keep) pick = i;
                }
            }
            lvModels.EndUpdate();
            if (pick != null) pick.Selected = true;
            else if (lvModels.Items.Count > 0 && keep == null) lvModels.Items[0].Selected = true;
            else { current = null; FillDevices(); }
            if (fleet == null) { current = null; FillDevices(); }
        }

        List<FleetModel> SelectedModels(bool all)
        {
            List<FleetModel> l = new List<FleetModel>();
            if (all) return AllModels();
            if (current != null) l.Add(current);
            return l;
        }

        List<FleetModel> AllModels()
        {
            List<FleetModel> l = new List<FleetModel>();
            if (fleet != null) foreach (FleetModel m in fleet.Models) if (m.Vendor != Vendor.Unknown) l.Add(m);
            return l;
        }

        void OnModelSelected()
        {
            current = lvModels.SelectedItems.Count > 0 ? lvModels.SelectedItems[0].Tag as FleetModel : null;
            ShowModelNote();
            FillDevices();
            SyncAll();
        }

        void ShowModelNote()
        {
            FleetModel m = current;
            if (m == null) { lblModelNote.Text = ""; return; }
            StringBuilder sb = new StringBuilder();
            string id = SystemIdOf(m);
            if (id != null) sb.Append("System id " + id + ". ");
            else if (m.Vendor == Vendor.Dell) sb.Append("Dell system id not set: choose System id.... ");
            string n;
            if (lookupNotes.TryGetValue(ModelKey(m), out n) && !string.IsNullOrEmpty(n)) sb.Append(n);
            lblModelNote.Text = sb.ToString().Trim();
        }

        void FillDevices()
        {
            lvDevices.BeginUpdate();
            lvDevices.Items.Clear();
            shownDevices = new List<FleetDevice>();
            if (current != null)
            {
                shownDevices = FleetView.Filter(current.Devices, txtSearch.Text);
                int col = deviceSort;
                bool desc = deviceDescending;
                shownDevices.Sort(delegate (FleetDevice a, FleetDevice b) { return FleetView.CompareDevices(a, b, col, desc); });
                foreach (FleetDevice d in shownDevices)
                    lvDevices.Items.Add(AdminUi.Row(d, d.Name ?? "", InventoryRules.CleanSerial(d.Serial) ?? "", d.User ?? "", string.IsNullOrEmpty(d.BiosRaw) ? "Not reported" : d.BiosRaw, FleetView.When(d.LastSync), FleetView.StatusName(d.Status)));
            }
            lvDevices.EndUpdate();
            lblDevicesHead.Text = current == null ? "Devices" : "Devices of " + ModelText(current) + (current.NewestBios != null ? " (newest BIOS " + current.NewestBios + ")" : "");
            lblCount.Text = current == null ? "" : (shownDevices.Count == current.Devices.Count ? FleetView.N(shownDevices.Count) + " devices" : FleetView.N(shownDevices.Count) + " of " + FleetView.N(current.Devices.Count) + " devices");
            ShowWhy();
            btnExportOne.Enabled = shownDevices.Count > 0;
        }

        void ShowWhy()
        {
            FleetDevice d = lvDevices.SelectedItems.Count > 0 ? lvDevices.SelectedItems[0].Tag as FleetDevice : null;
            lblWhy.Text = d == null ? "" : d.Name + ": " + (d.StatusText ?? "") + (string.IsNullOrEmpty(d.BiosRaw) ? "" : " Intune reports \"" + d.BiosRaw + "\".");
        }

        // ---------- export and hand-over ----------

        void ExportModels()
        {
            if (fleet == null) return;
            string path = AdminUi.SaveCsvPath(FindForm(), "fleet-models.csv");
            if (path == null) return;
            WriteCsv(path, FleetCsv.Models(fleet, AdminUi.ListSeparator()), fleet.Models.Count + " models");
        }

        void ExportDevices(List<FleetDevice> only)
        {
            if (fleet == null) return;
            FleetResult r = fleet;
            string name = "fleet-devices.csv";
            if (only != null && current != null)
            {
                r = new FleetResult();
                r.Devices = only;
                r.Models.Add(current);
                name = "fleet-" + Downloader.SafeName(current.Model, "model") + ".csv";
            }
            string path = AdminUi.SaveCsvPath(FindForm(), name);
            if (path == null) return;
            WriteCsv(path, FleetCsv.Devices(r, AdminUi.ListSeparator()), FleetView.N(r.Devices.Count) + " devices");
        }

        void WriteCsv(string path, string text, string what)
        {
            try
            {
                File.WriteAllText(path, text, new UTF8Encoding(true));
                Usage.Count(UsageCounters.ReportExport);
                ShowDone("Saved " + what + " to " + Path.GetFileName(path) + ".", OpenFolderAction(path, "Show in folder"));
            }
            catch (Exception ex) { ShowFailed("Saving the CSV file", ex); }
        }

        void HandToPackages(string action)
        {
            FleetModel m = current;
            if (m == null) return;
            string id = SystemIdOf(m) ?? "";
            string[] data = { Vendors.Name(m.Vendor), m.Vendor == Vendor.Lenovo && m.ModelNames.Count > 0 ? m.ModelNames[0] : m.Model, id, m.NewestBios ?? "" };
            if (!Go(PageIds.Packages, Handoff.ForPaths(action, data))) Log("The Packages page is not available in this build.");
        }

        // The id that the lookup will use for a model, or null: typed, else Lenovo's machine type.
        string SystemIdOf(FleetModel m)
        {
            if (demo) return DemoFleet.SystemIdOf(m);
            string typed = SystemIdStore.Get(m.Vendor, m.Model);
            if (!string.IsNullOrEmpty(typed)) return typed;
            return m.Vendor == Vendor.Lenovo ? m.SystemIdGuess : null;
        }

        // For a screenshot and for tests: the text of the summary line.
        public string SummaryText { get { return lblSummary == null ? "" : lblSummary.Text; } }
    }
}
