namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Windows.Forms;

    // Central: the store where the PCs report and where updates are approved and held and the settings of the fleet are made.
    // The page is in six files: this one (page, store, sign-in, reading), and one per tab (Ui.CentralDevices.cs,
    // Ui.CentralApprovals.cs, Ui.CentralHolds.cs, Ui.CentralSettings.cs, Ui.CentralSetupTab.cs). The role only decides what is
    // offered; the store decides every read and write.
    public sealed partial class CentralPage : ToolPage
    {
        public const int TabDevices = 0, TabRollout = 1, TabApprovals = 2, TabHolds = 3, TabSettings = 4, TabAlerts = 5, TabSetup = 6; // 1.6

        public override string Id { get { return PageIds.Central; } }
        public override string Title { get { return "Central"; } }
        public override string Hint { get { return "All PCs in one place: their reports, approvals, holds and settings, with roles that the store enforces."; } }

        readonly List<Label> wraps = new List<Label>();
        readonly PageStack top = new PageStack();
        readonly PageStack noStoreView = new PageStack();
        readonly TabStrip tabs = new TabStrip();
        Card headCard, storeCard;
        Label lblWhere, lblWho, lblRole, lblHow, lblState, lblPolicy;
        Button btnSignIn, btnReadAgain, btnChange, btnUseStore, btnOpenSetup;
        TextBox txtStore;

        bool started, demo, loaded, editingStore;
        string location = "";
        ICentralStore store;
        CentralRoleResult role;
        CentralActions actions = new CentralActions();
        CentralReportSet reports;
        ApprovalDraft approvals = new ApprovalDraft();
        HoldDraft holds = new HoldDraft();
        SettingsDraft settings = new SettingsDraft();
        // Why a part could not be read: "reports", "approvals", "holds", "settings".
        readonly Dictionary<string, string> problems = new Dictionary<string, string>();

        // A question with buttons; tests answer it without a window.
        public Func<string, string, string[], int> Ask;

        public CentralPage()
        {
            MarkBeta(); // 1.6.3
            Ask = delegate (string title, string text, string[] buttons) { return Dlg.Choose(FindForm(), title, text, buttons); };
            BuildTop();
            BuildNoStore();
            BuildDevicesTab();
            BuildRolloutTab(); // 1.6 (R)
            BuildApprovalsTab();
            BuildHoldsTab();
            BuildSettingsTab();
            BuildSetupTab();
            BuildAlertsTab(); // 1.6 (A)
            AddSetupViews();
            AddSettingsViews();
            Body.Controls.Add(holdsView);
            Body.Controls.Add(approvalsView);
            Body.Controls.Add(rolloutView); // 1.6 (R)
            Body.Controls.Add(devicesView);
            Body.Controls.Add(noStoreView);
            Body.Controls.Add(top);
            AdminUi.FollowWidth(Body, wraps);
            ShowTab(TabDevices);
        }

        // ---------- what is on the page ----------

        public CentralRoleResult Role { get { return role; } }
        public ICentralStore Store { get { return store; } }
        public CentralReportSet Reports { get { return reports; } }
        public ApprovalDraft Approvals { get { return approvals; } }
        public HoldDraft Holds { get { return holds; } }
        public SettingsDraft SettingsOfStore { get { return settings; } }
        public int Tab { get { return tabs.Selected; } set { tabs.Selected = value; } }
        public string RoleText { get { return lblRole.Text; } }

        DateTime Now { get { return demo ? DemoFleet.Now : DateTime.Now; } }
        DateTime NowUtc { get { return Now.ToUniversalTime(); } }

        // Who is written into the files: the signed in account, else the Windows user.
        string Me
        {
            get
            {
                if (demo) return "alex@example.onmicrosoft.com";
                Account a = CentralAuth.Current;
                if (a != null && a.SignedIn && !string.IsNullOrEmpty(a.Upn)) return a.Upn;
                return Environment.UserDomainName + "\\" + Environment.UserName;
            }
        }

        // ---------- building ----------

        void BuildTop()
        {
            lblWhere = AdminUi.Line("", null, wraps);
            lblWhere.Font = Fonts.UiSemibold;
            lblWho = AdminUi.Line("", null, wraps);
            lblRole = AdminUi.Line("", null, wraps);
            lblHow = AdminUi.Note("", wraps);
            lblState = AdminUi.Line("", "warn", wraps);
            btnSignIn = AdminUi.Primary("Sign in", "Sign in to the storage account of the central store", delegate { SignInNow(); });
            btnReadAgain = AdminUi.Button("Read again", "Read the central store again", delegate { ReadAll(); });
            btnChange = AdminUi.Button("Change the store...", "Enter another folder or storage address", delegate { editingStore = true; txtStore.Text = CentralLocation.KindOf(location) == CentralLocationKind.Invalid ? "" : location; SyncHead(); txtStore.Focus(); });
            headCard = Parts.CardOf("Central store", lblWhere, lblWho, lblRole, lblHow, lblState, Parts.Wrap(btnSignIn, btnReadAgain, btnChange, BuildPauseButton())); // 1.6 (P)
            top.Add(headCard);
            tabs.SetTabs("Devices", "Rollout", "Approvals", "Holds", "Settings", "Alerts", "Setup");
            top.Add(BuildPauseBar()); // 1.6 (P)
            tabs.AccessibleName = "Central sections";
            tabs.Dock = DockStyle.Fill;
            tabs.SelectedChanged += delegate { ShowTab(tabs.Selected); };
            top.Add(tabs);
        }

        void BuildNoStore()
        {
            Label what = AdminUi.Line(CentralText.What, null, wraps);
            Label how = AdminUi.Note(CentralText.HowToEnter, wraps);
            txtStore = AdminUi.Text("Folder or storage address of the central store", "", 460);
            txtStore.MaxLength = 1000;
            txtStore.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; e.Handled = true; UseStore(txtStore.Text); }
            };
            btnUseStore = AdminUi.Primary("Use this store", "Save the address and read the store", delegate { UseStore(txtStore.Text); });
            btnOpenSetup = AdminUi.Button("Open Setup", "Make the script that sets up a central store", delegate { tabs.Selected = TabSetup; });
            lblPolicy = AdminUi.Note("", wraps);
            storeCard = Parts.CardOf("Set the central store", what, how, Parts.Wrap(txtStore, btnUseStore, btnOpenSetup), Parts.Wrap(GuideButton()), lblPolicy); // 1.6 (W)
            noStoreView.Add(storeCard);
        }

        // ---------- shell ----------

        public override void Activate(ShellContext ctx, string state)
        {
            base.Activate(ctx, state);
            if (!started)
            {
                started = true;
                demo = DemoMode.Active || (Host != null && Host.IsShot);
                if (demo)
                {
                    OpenStore(DemoCentral.Store(), "Demo");
                    ReadNow();
                }
                else
                {
                    SignInState.RestoreQuietly(this);
                    Connect(CentralSettingsKeys.CurrentStore());
                }
            }
            SyncAll();
        }

        public override void RefreshPage()
        {
            if (store != null) ReadAll();
        }

        public override bool FocusSearch()
        {
            if (storeCard.Parent != null && noStoreView.Visible) { txtStore.Focus(); return true; }
            if (tabs.Selected == TabDevices) { deviceList.Search.Focus(); return true; }
            if (tabs.Selected == TabApprovals) { approvalList.Focus(); return true; }
            if (tabs.Selected == TabRollout) { txtRolloutSearch.Focus(); return true; } // 1.6 (R)
            return false;
        }

        public bool Unsaved { get { return approvals.Changed || holds.Changed || settings.Changed; } }

        public override bool ConfirmLeave()
        {
            if (!Unsaved || demo) return true;
            return Ask("Changes are not saved", "Some changes on the Central page are not saved in the store. Leave without saving them?", new string[] { "Stay", "Leave" }) == 1;
        }

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            l.Add(new PageCommand("Central: read again", "Read reports, approvals, holds and settings from the central store", delegate { ReadAll(); }));
            l.Add(new PageCommand("Central: devices", "The reports of the PCs", delegate { tabs.Selected = TabDevices; }));
            l.Add(new PageCommand("Central: rollout", "How each update goes out, and the report for a customer", delegate { tabs.Selected = TabRollout; })); // 1.6 (R)
            l.Add(new PageCommand("Central: approvals", "Approve updates for the fleet", delegate { tabs.Selected = TabApprovals; }));
            l.Add(new PageCommand("Central: holds", "Hold updates that failed", delegate { tabs.Selected = TabHolds; }));
            l.Add(new PageCommand("Central: settings", "The settings of all PCs and of the groups", delegate { tabs.Selected = TabSettings; }));
            l.Add(new PageCommand("Central: setup", "Roles, setup script and policy values", delegate { tabs.Selected = TabSetup; }));
            return l;
        }

        public override void Shot(ShotRequest r)
        {
            string sel = r == null ? null : r.Select;
            if (ShotGuide(sel)) return; // 1.6 (W)
            if (sel == "nostore")
            {
                store = null;
                location = "";
                role = null;
                loaded = false;
                tabs.Selected = TabDevices;
                SyncAll();
                return;
            }
            int tab = sel == "approvals" ? TabApprovals : sel == "holds" ? TabHolds : sel == "settings" ? TabSettings : sel == "setup" ? TabSetup : sel == "rollout" ? TabRollout : sel == "alerts" ? TabAlerts : TabDevices; // 1.6 (R)
            tabs.Selected = tab;
            ShowTab(tab);
            if (tab == TabDevices) ShotDevices();
            else if (tab == TabRollout) ShotRollout(); // 1.6 (R)
            else if (tab == TabApprovals) ShotApprovals();
            else if (tab == TabHolds) ShotHolds();
            else if (tab == TabSettings) ShotSettings();
            if (sel == "paused") ShotPause(); // 1.6 (P)
        }

        // ---------- the store ----------

        // Saves the address and reads the store.
        public void UseStore(string given)
        {
            string s = (given ?? "").Trim();
            // 1.5 review: Enter in the box is not stopped by the disabled button. A read that still runs would fill the new store's lists.
            if (IsBusy) return;
            if (Policy.CentralStore != null && !demo) { ShowResult(ResultKind.Info, CentralText.SetByPolicy + ".", "The policy CentralStore decides where the store is."); return; }
            CentralLocationKind kind = CentralLocation.KindOf(s);
            if (kind == CentralLocationKind.None || kind == CentralLocationKind.Invalid)
            {
                ShowResult(ResultKind.Failed, "That address cannot be used.", CentralLocation.WhatIsAllowed);
                return;
            }
            if (Unsaved && Ask("Changes are not saved", "Changes for the old store are not saved. They are dropped when you use another store.", new string[] { "Cancel", "Drop them" }) != 1) return;
            if (!demo) Settings.Set(CentralSettingsKeys.Store, s);
            editingStore = false;
            Connect(s);
        }

        void Connect(string where)
        {
            Forget();
            location = (where ?? "").Trim();
            CentralLocationKind kind = CentralLocation.KindOf(location);
            if (kind == CentralLocationKind.Folder || kind == CentralLocationKind.Azure)
            {
                try { store = CentralUi.OpenStore(); }
                catch (CentralException ex) { ShowResult(ResultKind.Failed, "The central store could not be opened.", ex.Message); }
            }
            SyncAll();
            if (store != null) ReadAll();
        }

        // For the demo and for tests: another store than the one of the settings. Read it with ReadNow.
        public void OpenStore(ICentralStore s, string where)
        {
            Forget();
            location = where;
            store = s;
            SyncAll();
        }

        void Forget()
        {
            store = null;
            role = null;
            loaded = false;
            needSignIn = false;
            reports = null;
            approvals = new ApprovalDraft();
            holds = new HoldDraft();
            settings = new SettingsDraft();
            problems.Clear();
            actions = new CentralActions();
        }

        bool needSignIn;

        void SignInNow()
        {
            if (demo || IsBusy) return;
            if (CentralUi.SignIn(FindForm(), needSignIn ? false : true)) ReadAll();
            SyncAll();
        }

        // What one read of the store gave.
        sealed class Reading
        {
            public CentralRoleResult Role;
            public CentralReportSet Reports;
            public readonly Dictionary<string, string> Problems = new Dictionary<string, string>();
            public bool NeedSignIn;
        }

        // Everything the store has, on a worker thread. Changes that are not saved stay on top.
        Reading Read(ICentralStore from, IAdminGraph graph, IJob job)
        {
            Reading r = new Reading();
            if (from is AzureCentralStore && CentralAuth.Restore(null) == null) { r.NeedSignIn = true; return r; }
            CancellationToken cancel = job == null ? CancellationToken.None : job.Cancel;
            r.Role = CentralRoles.Detect(from, graph, null, cancel);
            if (from is MemoryCentralStore)
            {
                r.Role.Role = CentralRole.Admin;
                r.Role.Assumed = false;
                r.Role.HowFound = "Demo: nothing is sent or saved.";
            }
            Try(r, "reports", delegate
            {
                r.Reports = CentralReports.Load(from, reports, CentralReports.MaxReports, delegate (int done, int total)
                {
                    if (job != null) job.Progress(FleetView.Percent(done, total), "Read " + FleetView.N(done) + " of " + FleetView.N(total) + " reports");
                }, cancel);
            });
            cancel.ThrowIfCancellationRequested();
            Try(r, "approvals", delegate { approvals.Load(from); });
            Try(r, "holds", delegate { holds.Load(from); });
            Try(r, "settings", delegate { settings.Load(from, settings.Changed); });
            return r;
        }

        static void Try(Reading r, string part, Action read)
        {
            try { read(); }
            catch (CentralException ex) { r.Problems[part] = ex.Message; }
        }

        void Take(Reading r)
        {
            needSignIn = r.NeedSignIn;
            if (r.NeedSignIn) { SyncAll(); return; }
            role = r.Role;
            actions = CentralActions.For(role.Role, role.Assumed, CentralActions.ReadOnlyNow()); // 1.5 review
            reports = r.Reports;
            problems.Clear();
            foreach (KeyValuePair<string, string> p in r.Problems) problems[p.Key] = p.Value;
            if (role.Description != null && !demo) CentralAuth.Remember(location, role.Description);
            loaded = true;
            FillAll();
        }

        // Reads the store on this thread (the demo, screenshots and tests).
        public void ReadNow()
        {
            if (store != null) Take(Read(store, null, null));
        }

        public void ReadAll()
        {
            if (store == null || IsBusy) return;
            if (store is MemoryCentralStore) { ReadNow(); return; }
            ICentralStore from = store;
            bool graphSignedIn = SignInState.SignedIn;
            // 1.5 review: the groups are looked up with the Intune sign-in. They only count when that is the account the store is used with.
            bool otherAccount = false;
            Reading result = null;
            string problem = null;
            Run("Reading the central store", delegate (IJob job)
            {
                try
                {
                    job.Progress(-1, "Reading the central store");
                    // Restoring a saved sign-in asks the sign-in service, so it is done here and not on the window thread.
                    if (graphSignedIn && from is AzureCentralStore && AdminGraphClient.Override == null && CentralAuth.Restore(null) != null
                        && !CentralAuth.SamePerson(Account.Current, CentralAuth.Current)) { graphSignedIn = false; otherAccount = true; }
                    result = Read(from, graphSignedIn ? AdminGraphClient.ForSignedInAccount(job.Log) : null, job);
                    if (otherAccount && result.Role != null && result.Role.Assumed && result.Role.Description != null) result.Role.HowFound = CentralAuth.OtherAccount;
                }
                catch (CentralException ex) { problem = ex.Message; }
            }, delegate
            {
                if (from != store) return;
                if (problem != null) { ShowResult(ResultKind.Failed, "The central store could not be read.", problem); return; }
                if (result == null) return;
                Take(result);
                if (result.Reports != null) ShowDone(result.Reports.Summary());
            });
        }

        void FillAll()
        {
            FillDevicesTab();
            FillApprovalsTab();
            FillHoldsTab();
            FillSettingsTab();
            SyncAll();
        }

        void SyncAll()
        {
            if (headCard == null) return;
            SyncHead();
            ShowTab(tabs.Selected);
            Invalidate(true);
        }

        void SyncHead()
        {
            CentralLocationKind kind = demo ? CentralLocationKind.Folder : CentralLocation.KindOf(location);
            bool set = store != null;
            bool byPolicy = !demo && Policy.CentralStore != null;
            lblWhere.Text = demo && set ? store.Describe() : CentralText.Where(location) + (byPolicy ? " (" + CentralText.SetByPolicy.ToLowerInvariant() + ")" : "");
            Account a = CentralAuth.Current;
            bool azure = kind == CentralLocationKind.Azure;
            bool signedIn = a != null && a.SignedIn;
            lblWho.Text = azure ? (signedIn ? "Signed in as " + (a.Upn ?? a.DisplayName ?? "your account") + "." : "Not signed in.") : "";
            lblWho.Visible = lblWho.Text.Length > 0;
            lblRole.Text = role == null ? "" : CentralActions.Sentence(role.Role, role.Assumed, CentralActions.ReadOnlyNow()); // 1.5 review
            lblRole.Visible = lblRole.Text.Length > 0;
            lblHow.Text = role == null ? "" : "How this was found: " + role.HowFound;
            lblHow.Visible = lblHow.Text.Length > 0;
            List<string> why = new List<string>();
            if (needSignIn) why.Add("Sign in to read the store.");
            foreach (string p in problems.Values) if (!why.Contains(p)) why.Add(p);
            lblState.Text = string.Join(" ", why.ToArray());
            lblState.Visible = lblState.Text.Length > 0;
            btnSignIn.Visible = set && azure;
            btnSignIn.Text = signedIn ? "Switch account" : "Sign in";
            btnSignIn.Enabled = !IsBusy;
            btnReadAgain.Visible = set;
            btnReadAgain.Enabled = !IsBusy;
            btnChange.Visible = !byPolicy && !editingStore && location.Length > 0;
            txtStore.Enabled = !byPolicy;
            btnUseStore.Enabled = !byPolicy && !IsBusy;
            lblPolicy.Text = byPolicy ? CentralText.SetByPolicy + ": the policy CentralStore decides where the store is." : "";
            lblPolicy.Visible = byPolicy;
            SyncPause(); // 1.6 (P)
        }

        void ShowTab(int i)
        {
            if (headCard == null || setupView == null) return;
            bool noStore = store == null;
            noStoreView.Visible = (noStore && i != TabSetup) || editingStore;
            devicesView.Visible = !noStore && i == TabDevices;
            rolloutView.Visible = !noStore && i == TabRollout; // 1.6 (R)
            if (rolloutView.Visible) FillRolloutTab(); // 1.6 (R): holds that were just saved count
            approvalsView.Visible = !noStore && i == TabApprovals;
            holdsView.Visible = !noStore && i == TabHolds;
            ShowSettingsTab(!noStore && i == TabSettings);
            setupView.Visible = i == TabSetup;
            ShowAlertsTab(!noStore && i == TabAlerts); // 1.6 (A)
        }

        // Why a tab has nothing to show, or null.
        string Missing(string part)
        {
            string p;
            if (problems.TryGetValue(part, out p)) return p;
            if (!loaded) return needSignIn ? "Sign in to read the store." : "Nothing read yet. Choose Read again.";
            return null;
        }

        // ---------- saving ----------

        // Runs a save off the window thread. On a conflict the file of the other person is read and shown, and the person decides
        // whether to save the own changes on top of it.
        // 1.5 review: again is the save of the tab itself (SaveSettings, SaveHolds, SaveApprovals). "Save my changes on top" runs it,
        // so every question of that tab is asked again for what the two changes make together.
        void SaveWithConflict(string what, Func<ICentralStore, string> save, Func<ICentralStore, List<string>> reread, Action refill, string done, Action again)
        {
            if (store == null || IsBusy) return;
            ICentralStore to = store;
            string problem = null;
            List<string> theirs = null;
            Action work = delegate
            {
                try
                {
                    try { problem = save(to); }
                    catch (CentralConflictException) { theirs = reread(to); }
                }
                catch (CentralException ex) { problem = ex.Message; }
                catch (InvalidOperationException ex) { problem = ex.Message; }
            };
            Action after = delegate
            {
                if (to != store) return;
                refill();
                if (problem != null) { ShowResult(ResultKind.Failed, "Nothing was saved.", problem); return; }
                if (theirs == null) { ShowDone(done); return; }
                ShowResult(ResultKind.Info, "Someone else saved first. Nothing of yours was written yet.", "Your changes are still here, on top of theirs. Choose Save again to write both.");
                string text = "Someone else saved " + what + " after you read it. What changed:\n\n" +
                    (theirs.Count == 0 ? "  Nothing that shows here." : AdminUi.NameList(theirs, 12)) +
                    "\n\nYour changes can be put on top of theirs. Where both changed the same thing, yours counts.";
                if (Ask("Someone else saved first", text, new string[] { "Save my changes on top", "Not now" }) == 0)
                    again();
            };
            // The demo store answers at once, so that tests do not have to wait.
            if (to is MemoryCentralStore) { work(); after(); }
            else Run("Saving " + what, work, after);
        }
    }
}
