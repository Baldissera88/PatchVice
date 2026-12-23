namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Globalization;
    using System.Threading;
    using System.Windows.Forms;

    // 1.6 (W): the guided set-up of a central store, six steps in one window. The steps and checks are in CentralGuide.cs.
    public sealed class CentralGuideDialog : IDisposable
    {
        const int Wide = 720;

        public readonly Form Form;
        public readonly CentralGuideData Data;
        // The address to use when the window was closed with "Use this store", else null.
        public string UseAddress { get; private set; }

        // What the checks ask; tests and the demo replace them.
        public Func<string, ICentralStore> Open;
        public Func<IAdminGraph> Graph;
        public IFolderRights Rights;
        // Runs a check on this thread. For the demo and for tests.
        public bool Inline;

        readonly ISettingStore prefs;
        readonly bool demo;
        readonly Panel host = new Panel();
        readonly Label heading = new Label();
        readonly Button btnBack, btnNext, btnClose;
        FieldGrid grid;
        Segmented kind;
        CentralSetupFields fields;
        TextBox txtAddress, txtClientId, txtTenant;
        Label lblProblem, lblResult;
        Button btnCheck, btnCancel, btnLook;
        CancellationTokenSource running;
        readonly List<string> lines = new List<string>();

        public CentralGuideDialog(ISettingStore prefs, bool demo)
        {
            this.prefs = prefs;
            this.demo = demo;
            Data = CentralGuideData.Load(prefs, DateTime.Today);
            if (demo)
            {
                Inline = true;
                Open = delegate { return DemoCentral.Store(); };
            }
            else
            {
                CentralCli.Deps real = CentralCli.Deps.Real();
                Open = real.Open;
                Graph = real.Graph;
            }
            Form = Dlg.Make("Set up a central store");
            Form.ClientSize = new Size(Dpi.S(Wide + 56), Dpi.S(600));
            heading.Font = Fonts.UiSemibold;
            heading.AutoSize = false;
            heading.Height = Dpi.S(34);
            heading.Dock = DockStyle.Top;
            host.Dock = DockStyle.Fill;
            host.AutoScroll = true;
            btnBack = Ui.Button("Back", delegate { Back(); });
            btnNext = Ui.Primary("Next", delegate { Next(); });
            btnClose = Ui.Button("Close", delegate { Form.Close(); });
            FlowLayoutPanel bottom = Ui.Row(btnBack, btnNext, btnClose);
            bottom.Dock = DockStyle.Bottom;
            bottom.Padding = new Padding(0, Dpi.S(8), 0, 0);
            Form.Controls.Add(host);
            Form.Controls.Add(heading);
            Form.Controls.Add(bottom);
            Form.CancelButton = btnClose;
            // What was typed is kept however the window is left.
            Form.FormClosing += delegate { Stop(); Keep(); };
            Dlg.Finish(Form);
            Build();
        }

        public void Dispose()
        {
            Stop();
            Form.Dispose();
        }

        // ---------- moving ----------

        public GuideStep Step { get { return Data.Step; } }
        public string HeadingText { get { return heading.Text; } }
        public string ProblemText { get { return lblProblem == null ? "" : lblProblem.Text; } }
        public string ResultText { get { return lblResult == null ? "" : lblResult.Text; } }
        public string NextText { get { return btnNext.Text; } }

        public void GoTo(GuideStep step)
        {
            Stop();
            Keep();
            Data.Step = step;
            Data.Save(prefs);
            Build();
        }

        public void Back()
        {
            if (Data.Step > GuideStep.Where) GoTo(Data.Step - 1);
        }

        public void Next()
        {
            Keep();
            if (Data.Step == GuideStep.FirstPc)
            {
                UseAddress = CentralGuide.Address(Data.Address);
                Form.DialogResult = DialogResult.OK;
                Form.Close();
                return;
            }
            string problem = CentralGuide.Problem(Data.Step, Data, DateTime.Today);
            if (problem != null) { lblProblem.Text = problem; lblProblem.Visible = true; return; }
            if (Data.Step == GuideStep.Details && Data.Address.Length == 0) Data.Address = Data.Setup.SuggestedAddress();
            if (Data.Step == GuideStep.Details && Data.Tenant.Length == 0) Data.Tenant = Data.Setup.TenantId;
            GoTo(Data.Step + 1);
        }

        // Takes what is in the boxes of this step.
        void Keep()
        {
            if (kind != null) Data.Setup.Azure = kind.Selected == 0;
            if (fields != null)
            {
                string before = Data.Setup.SuggestedAddress();
                Data.Setup = fields.Input(Data.Setup.Azure);
                // An address that was filled in from an older name follows the new name.
                if (Data.Address == before && Data.Setup.SuggestedAddress() != before) Data.Address = "";
            }
            if (txtAddress != null) Data.Address = txtAddress.Text.Trim();
            if (txtClientId != null) Data.ClientId = txtClientId.Text.Trim();
            if (txtTenant != null) Data.Tenant = txtTenant.Text.Trim();
            Data.Save(prefs);
        }

        // ---------- building ----------

        void Build()
        {
            foreach (Control old in new List<Control>(Each(host))) old.Dispose();
            kind = null;
            fields = null;
            txtAddress = txtClientId = txtTenant = null;
            lblResult = null;
            btnCheck = btnCancel = btnLook = null;
            lines.Clear();
            grid = new FieldGrid();
            grid.ColumnStyles[0] = new ColumnStyle(SizeType.Absolute, Dpi.S(200));
            GuideStep step = Data.Step;
            heading.Text = "Step " + ((int)step + 1).ToString(CultureInfo.InvariantCulture) + " of " + CentralGuide.Steps.ToString(CultureInfo.InvariantCulture) + ": " + CentralGuide.Title(step);
            Form.Text = "Set up a central store";
            switch (step)
            {
                case GuideStep.Where: BuildWhere(); break;
                case GuideStep.Details: BuildDetails(); break;
                case GuideStep.Script: BuildScript(); break;
                case GuideStep.Connect: BuildConnect(); break;
                case GuideStep.PcValues: BuildValues(); break;
                default: BuildFirstPc(); break;
            }
            lblProblem = Text("", "warn");
            lblProblem.Visible = false;
            btnBack.Enabled = step > GuideStep.Where;
            btnNext.Text = step != GuideStep.FirstPc ? "Next" : CentralGuide.Address(Data.Address) != null ? "Use this store" : "Finish";
            host.Controls.Add(grid);
            UiStyle.Apply(Form, Dlg.Cur);
        }

        static IEnumerable<Control> Each(Control c)
        {
            foreach (Control x in c.Controls) yield return x;
        }

        Label Text(string text, string tag)
        {
            Label l = new Label();
            l.Text = text;
            l.Tag = tag;
            l.AutoSize = true;
            l.MaximumSize = new Size(Dpi.S(Wide), 0);
            grid.Full(l);
            return l;
        }

        TextBox Line(string accessibleName, string value)
        {
            TextBox t = Ui.Text(value);
            t.ReadOnly = true;
            t.Font = Fonts.MonoSmall;
            t.AccessibleName = accessibleName;
            return t;
        }

        static Button Named(Button b, string accessibleName)
        {
            b.AccessibleName = accessibleName;
            return b;
        }

        void BuildWhere()
        {
            Text("PatchVice keeps the reports of the PCs, the approvals and holds and the central settings in one store that you own. PatchVice has no server of its own.", null);
            kind = new Segmented("Azure storage", "File share");
            kind.AccessibleName = "Kind of central store";
            kind.Selected = Data.Setup.Azure ? 0 : 1;
            kind.Changed += delegate
            {
                bool azure = kind.Selected == 0;
                if (azure == Data.Setup.Azure) return;
                Data.Setup.Azure = azure;
                Data.Address = "";
                Data.ScriptPath = "";
                Data.Save(prefs);
            };
            grid.Full(Parts.Wrap(kind));
            Text(CentralGuide.WhereText, null);
            Text("You can close this window at any step and go on later. What you typed is kept; keys are never kept.", "muted");
        }

        void BuildDetails()
        {
            Text(Data.Setup.Azure ? "Names for the things the script makes in Azure. What you leave empty, the script asks for." :
                "Where the folders are made on the file server. What you leave empty, the script asks for.", null);
            fields = new CentralSetupFields(Data.Setup);
            fields.Show(Data.Setup.Azure);
            grid.Full(Data.Setup.Azure ? fields.Azure : fields.Share);
        }

        void BuildScript()
        {
            Text(Data.Setup.Azure ? "PatchVice saves the script and never runs it. Read it, then run it once on a PC with the Az modules, as someone who may make resources, groups and an app registration." :
                "PatchVice saves the script and never runs it. Read it, then run it once on the file server, as an administrator who may make groups in Active Directory.", null);
            grid.Full(Parts.Wrap(Named(Ui.Primary("Save the script...", delegate { SaveScript(); }), "Save the setup script to a file")));
            if (Data.ScriptPath.Length > 0) Text("Saved as " + Data.ScriptPath + ".", "muted");
            string[] commands = CentralGuide.Commands(Data.ScriptPath, Data.Setup.ScriptName);
            Command("First, to see what would change", commands[0]);
            Command("Then, to set up the store", commands[1]);
            Text(Data.Setup.Azure ? "Run them in PowerShell. The script writes " + CentralGuide.ValuesFileName + " into its own folder. Keep that file safe: it holds the keys of the PCs. Then add people to the three groups." :
                "Run them in PowerShell as administrator. Then add people to the three groups.", null);
        }

        void Command(string label, string command)
        {
            Text(label, "muted");
            TextBox box = Line(label, command);
            Button copy = Named(Ui.Button("Copy", delegate { Copy(command, "Copied the command."); }), "Copy the command: " + label);
            box.Dock = DockStyle.Fill;
            FieldGrid row = new FieldGrid();
            row.Add(null, box, copy);
            row.ColumnStyles[0] = new ColumnStyle(SizeType.Absolute, 0);
            grid.Full(row);
        }

        void SaveScript()
        {
            try
            {
                string path = CentralSetupFields.AskAndSave(Form, Data.Setup.ScriptName, Data.Setup.Script(DateTime.Today));
                if (path == null) return;
                Data.ScriptPath = path;
                GoTo(GuideStep.Script);
            }
            catch (Exception ex) { lblProblem.Text = "The script was not saved. " + ex.Message; lblProblem.Visible = true; }
        }

        void BuildConnect()
        {
            bool azure = Data.Setup.Azure;
            Text("Enter the address of the store, then check it.", null);
            txtAddress = grid.Add("Address", Ui.Text(Data.Address.Length > 0 ? Data.Address : Data.Setup.SuggestedAddress()));
            txtAddress.AccessibleName = "Folder or storage address of the central store";
            txtAddress.MaxLength = 1000;
            List<Control> row = new List<Control>();
            if (azure)
            {
                txtClientId = grid.Add("Client ID", Ui.Text(Data.ClientId));
                txtClientId.AccessibleName = "Client ID that the script printed";
                txtTenant = grid.Add("Tenant ID", Ui.Text(Data.Tenant));
                txtTenant.AccessibleName = "Tenant ID";
                Text("The script printed both, and they are in " + CentralGuide.ValuesFileName + ".", "muted");
                row.Add(Named(Ui.Button("Read them from the file...", delegate { ReadIds(); }), "Read the client ID and tenant from the file of values"));
                row.Add(Named(Ui.Button("Sign in", delegate { SignIn(); }), "Sign in to the storage account"));
            }
            btnCheck = Named(Ui.Primary("Check", delegate { RunCheck(); }), "Check the store");
            btnCancel = Named(Ui.Button("Cancel", delegate { Cancel(); }), "Cancel the check");
            btnCancel.Visible = false;
            row.Add(btnCheck);
            row.Add(btnCancel);
            grid.Full(Parts.Wrap(row.ToArray()));
            lblResult = Text("", null);
        }

        string PickValuesFile()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "Text file (*.txt)|*.txt|All files (*.*)|*.*";
                d.FileName = CentralGuide.ValuesFileName;
                return d.ShowDialog(Form) == DialogResult.OK ? d.FileName : null;
            }
        }

        void ReadIds()
        {
            string path = PickValuesFile();
            if (path == null) return;
            string error;
            string text = CentralGuide.ReadValuesFile(path, out error);
            if (text == null) { Say(error); return; }
            string id = CentralGuide.ValueIn(text, "CentralClientId"), tenant = CentralGuide.ValueIn(text, "CentralTenant");
            if (id.Length > 0) txtClientId.Text = id;
            if (tenant.Length > 0) txtTenant.Text = tenant;
            Keep();
        }

        void SignIn()
        {
            Keep();
            if (demo) { Say("Demo: no sign-in is needed."); return; }
            // Kept as the settings of this PC, so that the page and a later start use the same app.
            if (Guids.IsGuid(Data.ClientId)) prefs.Set(CentralSettingsKeys.ClientId, Data.ClientId);
            if (SignInConfig.NormalizeTenant(Data.Tenant) != "organizations") prefs.Set(CentralSettingsKeys.Tenant, Data.Tenant);
            string client = CentralAuth.ResolveClientId(Policy.CentralClientId, null, Data.ClientId, SignInConfig.CurrentClientId());
            string tenantId = CentralAuth.ResolveTenant(Policy.CentralTenant, null, Data.Tenant, SignInConfig.CurrentTenant());
            SignInDialog.Show(Form, true, delegate { return CentralAuth.NewAccount(new GraphTokenEndpoint(), CentralAuth.DefaultStore(), client, tenantId); },
                delegate (Account a) { CentralAuth.Current = a; });
        }

        void Say(string text)
        {
            if (lblResult != null) lblResult.Text = text;
        }

        void Copy(string text, string done)
        {
            lblProblem.Text = Menus.Copy(text) ? done : "The clipboard is busy. Try again.";
            lblProblem.Visible = true;
        }

        public void RunCheck()
        {
            if (running != null) return;
            Keep();
            string address = Data.Address;
            Say("Checking...");
            Background(delegate (CancellationToken cancel)
            {
                List<GuideCheck> checks = CentralGuide.Check(address, Open, Graph, Rights, cancel);
                List<string> text = new List<string>();
                foreach (GuideCheck c in checks) text.Add(c.Line);
                return string.Join(Environment.NewLine, text.ToArray());
            });
        }

        public void LookForReports()
        {
            if (running != null) return;
            string address = CentralGuide.Address(Data.Address);
            if (address == null) { Say("Go back to the step Connect and check, and enter the address of the store."); return; }
            Say("Looking...");
            Background(delegate (CancellationToken cancel)
            {
                try { return CentralGuide.Reports(Open(address)); }
                catch (CentralException ex) { return ex.Message; }
            });
        }

        // Runs work off the window thread and shows its text. A cancelled or left step shows nothing of it.
        void Background(Func<CancellationToken, string> work)
        {
            CancellationTokenSource source = new CancellationTokenSource();
            running = source;
            if (btnCheck != null) { btnCheck.Enabled = false; btnCancel.Visible = !Inline; }
            if (btnLook != null) btnLook.Enabled = false;
            Action<string> done = delegate (string text)
            {
                if (running != source) return;
                Say(text);
                Idle();
            };
            Func<string> run = delegate
            {
                try { return work(source.Token); }
                catch (OperationCanceledException) { return "Cancelled."; }
                catch (Exception ex) { return "That did not work. " + ex.Message; }
            };
            if (Inline) { done(run()); return; }
            ThreadPool.QueueUserWorkItem(delegate
            {
                string text = run();
                try
                {
                    if (!Form.IsDisposed && Form.IsHandleCreated) Form.BeginInvoke((MethodInvoker)delegate { done(text); });
                }
                catch (InvalidOperationException) { }
            });
        }

        void Idle()
        {
            running = null;
            if (btnCheck != null) { btnCheck.Enabled = true; btnCancel.Visible = false; }
            if (btnLook != null) btnLook.Enabled = true;
        }

        void Stop()
        {
            if (running != null) running.Cancel();
            running = null;
        }

        void Cancel()
        {
            if (running == null) return;
            Stop();
            Say("Cancelled.");
            Idle();
        }

        void BuildValues()
        {
            bool azure = Data.Setup.Azure;
            Text(azure ? "Set these on the PCs by Group Policy or Intune (PatchVice templates). The real addresses hold keys, so they are not shown here: the script wrote them to " + CentralGuide.ValuesFileName + " in its folder." :
                "Set these on the PCs by Group Policy or Intune (PatchVice templates).", null);
            int slash = Data.ScriptPath.LastIndexOfAny(new char[] { '\\', '/' });
            if (azure && slash > 0) Text("That folder is " + Data.ScriptPath.Substring(0, slash) + ".", "muted");
            TextBox values = Line("Policy values", "");
            values.Multiline = true;
            values.WordWrap = true;
            values.ScrollBars = ScrollBars.Vertical;
            values.Height = Dpi.S(230);
            values.Text = Data.Setup.PolicyValues();
            grid.Full(values);
            values.Dock = DockStyle.Fill;
            if (!azure)
            {
                grid.Full(Parts.Wrap(Named(Ui.Button("Copy", delegate { Copy(values.Text, "Copied the policy values."); }), "Copy the policy values")));
                return;
            }
            grid.Full(Parts.Wrap(Named(Ui.Button("Copy from the values file...", delegate
            {
                string path = PickValuesFile();
                if (path == null) return;
                string error;
                string text = CentralGuide.ReadValuesFile(path, out error);
                if (text == null) { lblProblem.Text = error; lblProblem.Visible = true; }
                else
                {
                    // 1.6 review: not into the clipboard history.
                    lblProblem.Text = Menus.CopySecret(text) ? "Copied. The clipboard now holds the keys of the PCs." : "The clipboard is busy. Try again.";
                    lblProblem.Visible = true;
                }
            }), "Copy the policy values from the file the script wrote")));
        }

        void BuildFirstPc()
        {
            Text("Set the policy values on one PC and turn on Smart updates there. It sends its report after its next run.", null);
            btnLook = Named(Ui.Primary("Look for reports", delegate { LookForReports(); }), "Look for reports in the store");
            grid.Full(Parts.Wrap(btnLook));
            lblResult = Text("", null);
        }
    }

    public sealed partial class CentralPage
    {
        Button GuideButton()
        {
            return AdminUi.Primary("Set up a central store...", "A guide that sets up a central store in six steps", delegate { OpenGuide(); });
        }

        void OpenGuide()
        {
            string address;
            using (CentralGuideDialog d = new CentralGuideDialog(demo ? (ISettingStore)new MemorySettingStore() : new PrefsSettingStore(), demo))
            {
                d.Form.ShowDialog(FindForm());
                address = d.UseAddress;
            }
            if (address != null && !demo) UseStore(address);
        }

        // --select guide, or guide2 to guide6: the page without a store and the guide over it.
        bool ShotGuide(string select)
        {
            if (select == null || !select.StartsWith("guide", StringComparison.Ordinal)) return false;
            store = null;
            location = "";
            role = null;
            loaded = false;
            tabs.Selected = TabDevices;
            SyncAll();
            int step;
            if (!int.TryParse(select.Substring(5), NumberStyles.None, CultureInfo.InvariantCulture, out step) || step < 1 || step > CentralGuide.Steps) step = 1;
            CentralGuideDialog d = new CentralGuideDialog(new MemorySettingStore(), true);
            d.Data.Setup.Account = "contosopatchvice";
            d.Data.Setup.Server = "files01";
            d.Data.Address = d.Data.Setup.SuggestedAddress();
            d.GoTo((GuideStep)(step - 1));
            if (d.Step == GuideStep.Connect) d.RunCheck();
            if (d.Step == GuideStep.FirstPc) d.LookForReports();
            Form owner = FindForm();
            d.Form.StartPosition = FormStartPosition.Manual;
            if (owner != null) d.Form.Location = new System.Drawing.Point(owner.Left + Math.Max(0, (owner.Width - d.Form.Width) / 2), owner.Top + Math.Max(0, (owner.Height - d.Form.Height) / 2));
            d.Form.Show(owner);
            return true;
        }
    }
}
