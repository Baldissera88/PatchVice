namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Globalization;
    using System.Text;
    using System.Threading;
    using System.Windows.Forms;

    // The words and the filters of the driver approvals tab. No controls, so the tests can run them.
    public static class ApprovalView
    {
        public static readonly string[] StatusFilters = { "All drivers", "Needs review", "Approved", "Declined", "Paused" };
        public static readonly string[] KindFilters = { "Recommended and other", "Recommended only", "Other only" };

        // The day a deployment can start at the earliest: today, in the later of the local and the UTC calendar day.
        public static DateTime Today(DateTime localNow, DateTime utcNow)
        {
            return localNow.Date >= utcNow.Date ? localNow.Date : utcNow.Date;
        }

        public static List<string> DateChoices(DateTime today)
        {
            List<string> l = new List<string>();
            l.Add(Describe(today, today));
            l.Add(Describe(today.AddDays(1), today));
            l.Add(Describe(today.AddDays(7), today));
            l.Add(Describe(today.AddDays(14), today));
            l.Add(Describe(today.AddDays(30), today));
            return l;
        }

        static string Describe(DateTime d, DateTime today)
        {
            int n = (int)(d.Date - today.Date).TotalDays;
            string text = d.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
            if (n == 0) return "Today, " + text;
            if (n == 1) return "Tomorrow, " + text;
            return "In " + n + " days, " + text;
        }

        // "Today, 16 Dec 2026", "16 Dec 2026" or "2026-12-16" -> the day, or null.
        public static DateTime? ParseDate(string text)
        {
            string t = (text ?? "").Trim();
            int comma = t.IndexOf(',');
            if (comma > 0 && (t.StartsWith("Today", StringComparison.OrdinalIgnoreCase) || t.StartsWith("Tomorrow", StringComparison.OrdinalIgnoreCase) || t.StartsWith("In ", StringComparison.OrdinalIgnoreCase)))
                t = t.Substring(comma + 1).Trim();
            DateTime d;
            string[] formats = { "d MMM yyyy", "dd MMM yyyy", "yyyy-MM-dd", "d MMMM yyyy", "yyyy/MM/dd" };
            if (DateTime.TryParseExact(t, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return d.Date;
            return null;
        }

        public static bool Matches(DriverItem d, int status, int kind, string search)
        {
            switch (status)
            {
                case 1: if (d.Status != DriverApprovalStatus.NeedsReview) return false; break;
                case 2: if (d.Status != DriverApprovalStatus.Approved) return false; break;
                case 3: if (d.Status != DriverApprovalStatus.Declined) return false; break;
                case 4: if (d.Status != DriverApprovalStatus.Suspended) return false; break;
            }
            if (kind == 1 && d.Category != DriverCategory.Recommended) return false;
            if (kind == 2 && d.Category == DriverCategory.Recommended) return false;
            string[] words = (search ?? "").Trim().ToLowerInvariant().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return true;
            string hay = ((d.Name ?? "") + " " + (d.Version ?? "") + " " + (d.Manufacturer ?? "") + " " + (d.DriverClass ?? "")).ToLowerInvariant();
            foreach (string w in words) if (hay.IndexOf(w, StringComparison.Ordinal) < 0) return false;
            return true;
        }

        public static List<DriverItem> Filter(IList<DriverItem> all, int status, int kind, string search)
        {
            List<DriverItem> l = new List<DriverItem>();
            if (all == null) return l;
            foreach (DriverItem d in all) if (Matches(d, status, kind, search)) l.Add(d);
            return l;
        }

        // The question before a change: what will happen, to which drivers.
        public static string Confirmation(DriverAction a, DriverProfile p, IList<DriverItem> plan, IList<string> skipped, DateTime? date)
        {
            StringBuilder sb = new StringBuilder();
            string n = plan.Count + (plan.Count == 1 ? " driver" : " drivers");
            switch (a)
            {
                case DriverAction.Approve:
                    sb.Append("Approve " + n + " in \"" + p.Name + "\"");
                    if (date.HasValue) sb.Append(" from " + date.Value.ToString("d MMM yyyy", CultureInfo.InvariantCulture));
                    sb.Append("?\r\n\r\nWindows Update installs them on the devices that need them, after that day.");
                    break;
                case DriverAction.Decline:
                    sb.Append("Decline " + n + " in \"" + p.Name + "\"?\r\n\r\nDevices will not get them. You can approve them again later.");
                    break;
                default:
                    sb.Append("Pause " + n + " in \"" + p.Name + "\"?\r\n\r\nDevices that have not installed them yet will wait. Devices that did keep them. You can approve them again later.");
                    break;
            }
            List<string> names = new List<string>();
            foreach (DriverItem d in plan) names.Add(d.Name + " " + d.Version);
            sb.Append("\r\n\r\n").Append(AdminUi.NameList(names, 10));
            if (skipped != null && skipped.Count > 0)
                sb.Append("\r\n\r\nLeft out (" + skipped.Count + "): " + skipped[0]);
            return sb.ToString();
        }

        public static string SyncText(DriverProfile p)
        {
            if (p == null) return "";
            if (!string.IsNullOrEmpty(p.SyncText)) return p.SyncText;
            return p.LastSync.HasValue ? "Synced " + p.LastSync.Value.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture) : "Not synced yet";
        }

        public static string AutomaticNote(DriverProfile p)
        {
            return "\"" + p.Name + "\" approves drivers by itself" + (p.DeferralDays > 0 ? ", " + p.DeferralDays + " days after Microsoft offers them" : "") +
                ". Here you can decline or pause a driver, but not approve it. To approve drivers by hand, use a profile that is set to manual approval (Intune: Devices, Windows updates, Driver updates).";
        }
    }

    // A graph that takes every action and keeps nothing: the demo runs the real approval code against it.
    sealed class DemoAdminGraph : IAdminGraph
    {
        public string Get(string pathOrUrl, CancellationToken c) { throw new AdminGraphException(404, "There is no tenant in the demo."); }
        public string Post(string pathOrUrl, string json, CancellationToken c) { return ""; }
        public string Patch(string pathOrUrl, string json, CancellationToken c) { return ""; } // 1.5 (E)
    }

    // The driver approvals tab of the Fleet page.
    public sealed partial class FleetPage
    {
        readonly PageStack approvalsView = new PageStack();
        List<DriverProfile> profiles;
        List<DriverItem> inventory;
        DriverProfile profile;
        ListView lvProfiles, lvInventory;
        ComboBox cmbStatus, cmbKind, cmbStart;
        TextBox txtApprovalSearch;
        Label lblProfileNote, lblInventoryHead, lblSelected, lblApprovalNote;
        Button btnReadProfiles, btnSyncInventory, btnApprove, btnDecline, btnPause, btnSelectReview, btnRefreshInventory;
        List<DriverItem> shownDrivers = new List<DriverItem>();

        void BuildApprovals()
        {
            btnReadProfiles = AdminUi.Primary("Read the profiles", "Read the driver update profiles from Intune", delegate { ReadProfiles(); });
            btnSyncInventory = AdminUi.Button("Sync inventory", "Ask Intune to read the drivers of the devices again", delegate { SyncInventory(); });
            Control what = AdminUi.Note("A driver update profile of Windows Update for Business lists the drivers and firmware that Microsoft offers your devices. A profile with manual approval waits until you approve each driver. A profile with automatic approval approves them by itself after a wait.", wraps);
            lvProfiles = AdminUi.List("Driver update profiles", 140, 0, false, "Profile|270", "Approval|210", "New|60|r", "Devices|80|r", "Inventory|150");
            lvProfiles.SelectedIndexChanged += delegate { OnProfileSelected(); };
            lblProfileNote = AdminUi.Note("", wraps);
            approvalsView.Add(Parts.CardOf("Driver update profiles", what, Parts.Wrap(btnReadProfiles, btnSyncInventory), lvProfiles, lblProfileNote));

            lblInventoryHead = AdminUi.Line("Drivers", null, wraps);
            lblInventoryHead.Font = Fonts.UiSemibold;
            cmbStatus = AdminUi.Combo("Show drivers with this status", ApprovalView.StatusFilters);
            cmbStatus.Width = Dpi.S(140);
            cmbKind = AdminUi.Combo("Show recommended or other drivers", ApprovalView.KindFilters);
            cmbKind.Width = Dpi.S(190);
            txtApprovalSearch = AdminUi.Text("Search the drivers", "", 200);
            cmbStatus.SelectedIndexChanged += delegate { FillInventory(); };
            cmbKind.SelectedIndexChanged += delegate { FillInventory(); };
            txtApprovalSearch.TextChanged += delegate { FillInventory(); };
            btnSelectReview = AdminUi.Button("Select the ones to review", "Select the recommended drivers that need review", delegate { SelectReview(); });
            btnRefreshInventory = AdminUi.Button("Refresh", "Read the drivers of the profile again", delegate { ReadInventory(); });
            lvInventory = AdminUi.List("Drivers of the chosen profile", 330, 0, true, "Driver|270", "Version|110", "Maker|150", "Class|75", "Released|100", "Devices|70|r", "Kind|110", "Status|120", "Starts|110");
            lvInventory.SelectedIndexChanged += delegate { SyncApprovals(); };
            cmbStart = new ComboBox();
            cmbStart.DropDownStyle = ComboBoxStyle.DropDown;
            cmbStart.Width = Dpi.S(190);
            cmbStart.AccessibleName = "The day an approved driver may start to install";
            foreach (string s in ApprovalView.DateChoices(ApprovalView.Today(DateTime.Now, DateTime.UtcNow))) cmbStart.Items.Add(s);
            cmbStart.SelectedIndex = 0;
            btnApprove = AdminUi.Primary("Approve", "Approve the chosen drivers", delegate { ApplyAction(DriverAction.Approve); });
            btnDecline = AdminUi.Button("Decline", "Decline the chosen drivers", delegate { ApplyAction(DriverAction.Decline); });
            btnPause = AdminUi.Button("Pause", "Pause the chosen drivers", delegate { ApplyAction(DriverAction.Suspend); });
            lblSelected = AdminUi.Note("", wraps);
            lblSelected.Margin = new Padding(8, 6, 0, 0);
            lblApprovalNote = AdminUi.Note("", wraps);
            Label find = AdminUi.Caption("Search");
            Label startOn = AdminUi.Caption("Start on");
            approvalsView.Add(Parts.CardOf("Drivers", lblInventoryHead,
                Parts.Wrap(cmbStatus, cmbKind, find, txtApprovalSearch, btnSelectReview, btnRefreshInventory),
                lvInventory,
                Parts.Wrap(startOn, cmbStart, btnApprove, btnDecline, btnPause, lblSelected),
                lblApprovalNote));
        }

        bool ReadOnlyMode { get { return Policy.ReadOnly; } }

        void SyncApprovals()
        {
            if (btnApprove == null) return;
            bool has = profile != null;
            int sel = lvInventory.SelectedItems.Count;
            bool canChange = has && sel > 0 && !ReadOnlyMode;
            btnReadProfiles.Enabled = signedIn && !IsBusy;
            btnReadProfiles.Text = profiles == null ? "Read the profiles" : "Read again";
            btnSyncInventory.Enabled = has && !ReadOnlyMode && !IsBusy;
            btnRefreshInventory.Enabled = has && !IsBusy;
            btnSelectReview.Enabled = has && inventory != null;
            btnApprove.Enabled = canChange && profile.Manual;
            btnDecline.Enabled = canChange;
            btnPause.Enabled = canChange;
            cmbStart.Enabled = has && profile.Manual && !ReadOnlyMode;
            lblSelected.Text = !has ? "" : (sel == 0 ? "Select drivers to change them." : sel + (sel == 1 ? " driver selected" : " drivers selected"));
            string note = "";
            if (ReadOnlyMode) note = "Read only mode is on (policy): drivers cannot be approved, declined or paused from here.";
            else if (has && !profile.Manual) note = ApprovalView.AutomaticNote(profile);
            lblApprovalNote.Text = note;
            lblApprovalNote.Visible = note.Length > 0;
        }

        // ---------- reading ----------

        void MaybeReadProfiles()
        {
            if (profiles == null && signedIn && !demo && !IsBusy && !SignInConfig.Disabled) ReadProfiles();
        }

        void ReadProfiles()
        {
            if (IsBusy) return;
            if (demo) { profiles = DemoFleet.Profiles(); FillProfiles(); ShowDone("Read " + profiles.Count + " driver profiles (demo data)."); return; }
            if (!SignInState.SignedIn)
            {
                SignInDialog.Show(FindForm(), false);
                if (!SignInState.SignedIn) return;
            }
            List<DriverProfile> result = null;
            RunAdmin("Reading the driver profiles", delegate (IJob job)
            {
                job.Progress(-1, "Reading the driver profiles");
                result = DriverApprovals.ListProfiles(AdminGraphClient.ForSignedInAccount(job.Log), job.Cancel, null);
            }, delegate
            {
                if (result == null) return;
                profiles = result;
                FillProfiles();
                if (result.Count == 0) ShowResult(ResultKind.Info, "This tenant has no driver update profiles.", "Make one in Intune: Devices, Windows updates, Driver updates. Choose manual approval to approve drivers here.");
                else ShowDone("Read " + result.Count + (result.Count == 1 ? " driver profile." : " driver profiles."));
            });
        }

        void FillProfiles()
        {
            string keep = profile == null ? null : profile.Id;
            lvProfiles.BeginUpdate();
            lvProfiles.Items.Clear();
            ListViewItem pick = null;
            if (profiles != null)
                foreach (DriverProfile p in profiles)
                {
                    ListViewItem i = AdminUi.Row(p, p.Name ?? "", p.ApprovalText + (p.Manual || p.DeferralDays <= 0 ? "" : " (" + p.DeferralDays + " days)"), FleetView.N(p.NewUpdates), FleetView.N(p.DeviceReporting), ApprovalView.SyncText(p));
                    lvProfiles.Items.Add(i);
                    if (keep != null && p.Id == keep) pick = i;
                }
            lvProfiles.EndUpdate();
            if (pick != null) pick.Selected = true;
            else if (lvProfiles.Items.Count > 0) lvProfiles.Items[0].Selected = true;
            else { profile = null; inventory = null; FillInventory(); }
            lblProfileNote.Text = profiles == null ? "Choose Read the profiles to see them." : "";
            SyncApprovals();
        }

        void OnProfileSelected()
        {
            DriverProfile p = lvProfiles.SelectedItems.Count > 0 ? lvProfiles.SelectedItems[0].Tag as DriverProfile : null;
            if (p == profile) return;
            profile = p;
            inventory = null;
            FillInventory();
            if (p != null) ReadInventory();
            SyncApprovals();
        }

        void ReadInventory()
        {
            DriverProfile p = profile;
            if (p == null || IsBusy) return;
            if (demo) { inventory = DemoFleet.Inventory(p.Id); FillInventory(); return; }
            List<DriverItem> result = null;
            RunAdmin("Reading the drivers of " + p.Name, delegate (IJob job)
            {
                job.Progress(-1, "Reading the drivers of " + p.Name);
                result = DriverApprovals.ListInventory(AdminGraphClient.ForSignedInAccount(job.Log), p.Id, job.Cancel, null);
            }, delegate
            {
                if (result == null || p != profile) return;
                inventory = result;
                FillInventory();
                if (result.Count == 0) ShowResult(ResultKind.Info, "The profile has no drivers yet.", "Choose Sync inventory, wait a few minutes, then Refresh.");
            });
        }

        void FillInventory()
        {
            lvInventory.BeginUpdate();
            lvInventory.Items.Clear();
            shownDrivers = new List<DriverItem>();
            if (inventory != null)
            {
                shownDrivers = ApprovalView.Filter(inventory, cmbStatus.SelectedIndex, cmbKind.SelectedIndex, txtApprovalSearch.Text);
                foreach (DriverItem d in shownDrivers)
                    lvInventory.Items.Add(AdminUi.Row(d, d.Name ?? "", d.Version ?? "", d.Manufacturer ?? "", d.DriverClass ?? "", FleetView.DateOnly(d.ReleaseDate), FleetView.N(d.DeviceCount), d.CategoryText, d.StatusText, FleetView.DateOnly(d.DeployDate)));
            }
            lvInventory.EndUpdate();
            if (profile == null) lblInventoryHead.Text = "Drivers";
            else if (inventory == null) lblInventoryHead.Text = "Drivers in " + profile.Name;
            else
            {
                int review = 0;
                foreach (DriverItem d in inventory) if (d.Status == DriverApprovalStatus.NeedsReview) review++;
                lblInventoryHead.Text = "Drivers in " + profile.Name + ": " + FleetView.N(shownDrivers.Count) + (shownDrivers.Count == inventory.Count ? "" : " of " + FleetView.N(inventory.Count)) + " shown, " + FleetView.N(review) + " need review";
            }
            SyncApprovals();
        }

        void SelectReview()
        {
            lvInventory.BeginUpdate();
            lvInventory.SelectedItems.Clear();
            foreach (ListViewItem i in lvInventory.Items)
            {
                DriverItem d = i.Tag as DriverItem;
                if (d != null && d.Status == DriverApprovalStatus.NeedsReview && d.Category == DriverCategory.Recommended) i.Selected = true;
            }
            lvInventory.EndUpdate();
            if (lvInventory.SelectedItems.Count == 0) ShowResult(ResultKind.Info, "No recommended driver needs review.", "Change the filter to see the other drivers.");
            lvInventory.Focus();
        }

        // ---------- changing ----------

        List<DriverItem> SelectedDrivers()
        {
            List<DriverItem> l = new List<DriverItem>();
            foreach (ListViewItem i in lvInventory.SelectedItems)
            {
                DriverItem d = i.Tag as DriverItem;
                if (d != null) l.Add(d);
            }
            return l;
        }

        void ApplyAction(DriverAction a)
        {
            DriverProfile p = profile;
            if (p == null || IsBusy) return;
            if (ReadOnlyMode) { ShowResult(ResultKind.Info, "Read only mode is on, so nothing is changed.", "An administrator turned changes off with a policy."); return; }
            string no = DriverApprovals.CheckAllowed(p, a);
            if (no != null) { ShowResult(ResultKind.Info, no, ""); return; }
            DateTime? when = null;
            if (a == DriverAction.Approve)
            {
                when = ApprovalView.ParseDate(cmbStart.Text);
                if (!when.HasValue) { ShowResult(ResultKind.Info, "The start day is not a date.", "Choose one from the list, or type it like 18 Dec 2026."); return; }
                DateTime today = ApprovalView.Today(DateTime.Now, DateTime.UtcNow);
                if (when.Value < today) { ShowResult(ResultKind.Info, "The start day is in the past.", "Choose today or a later day."); return; }
            }
            List<DriverItem> selected = SelectedDrivers();
            List<string> skipped = new List<string>();
            List<DriverItem> plan = DriverApprovals.Plan(a, selected, skipped);
            if (plan.Count == 0)
            {
                ShowResult(ResultKind.Info, "Nothing to do.", skipped.Count > 0 ? skipped[0] : "Select at least one driver.");
                return;
            }
            string title = a == DriverAction.Approve ? "Approve drivers" : a == DriverAction.Decline ? "Decline drivers" : "Pause drivers";
            string verb = a == DriverAction.Approve ? "Approve" : a == DriverAction.Decline ? "Decline" : "Pause";
            if (Dlg.Choose(FindForm(), title, ApprovalView.Confirmation(a, p, plan, skipped, when), verb, "Cancel") != 0) return;
            DriverActionResult res = null;
            DateTime? deploy = when;
            bool isDemo = demo;
            RunAdmin(title + " in " + p.Name, delegate (IJob job)
            {
                job.Progress(-1, verb + " " + plan.Count + (plan.Count == 1 ? " driver" : " drivers"));
                IAdminGraph g = isDemo ? (IAdminGraph)new DemoAdminGraph() : AdminGraphClient.ForSignedInAccount(job.Log);
                res = DriverApprovals.Execute(g, p, a, plan, deploy, DateTime.UtcNow, job.Cancel, null);
            }, delegate
            {
                if (res == null) return;
                if (isDemo && res.Ok) ApplyDemo(a, plan, deploy);
                if (res.Ok)
                {
                    ShowDone(res.Message);
                    Usage.Count("driver_" + DriverApprovals.ActionName(a));
                    if (!isDemo) ReadInventory(); else FillInventory();
                }
                else ShowResult(ResultKind.Failed, "The drivers were not changed.", res.Message);
            });
        }

        void ApplyDemo(DriverAction a, List<DriverItem> plan, DateTime? when)
        {
            foreach (DriverItem d in plan)
            {
                d.Status = a == DriverAction.Approve ? DriverApprovalStatus.Approved : a == DriverAction.Decline ? DriverApprovalStatus.Declined : DriverApprovalStatus.Suspended;
                d.DeployDate = a == DriverAction.Approve ? when : d.DeployDate;
            }
        }

        void SyncInventory()
        {
            DriverProfile p = profile;
            if (p == null || IsBusy) return;
            if (ReadOnlyMode) { ShowResult(ResultKind.Info, "Read only mode is on, so nothing is changed.", ""); return; }
            if (Dlg.Choose(FindForm(), "Sync inventory", "Ask Intune to read the drivers of the devices in \"" + p.Name + "\" again?\r\n\r\nThis changes nothing on the devices. It can take a few minutes. Refresh the list after that.", "Sync", "Cancel") != 0) return;
            DriverActionResult res = null;
            bool isDemo = demo;
            RunAdmin("Syncing the inventory of " + p.Name, delegate (IJob job)
            {
                IAdminGraph g = isDemo ? (IAdminGraph)new DemoAdminGraph() : AdminGraphClient.ForSignedInAccount(job.Log);
                res = DriverApprovals.Sync(g, p, job.Cancel, null);
            }, delegate
            {
                if (res == null) return;
                if (res.Ok) ShowDone(res.Message); else ShowResult(ResultKind.Failed, "The sync was not started.", res.Message);
            });
        }
    }
}
