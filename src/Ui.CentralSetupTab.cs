namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Windows.Forms;

    // The Setup tab: the roles, the script that sets up a store and the policy values. PatchVice never runs a script.
    public sealed partial class CentralPage
    {
        readonly PageStack setupView = new PageStack();
        Segmented setupKind;
        TextBox txtAccount, txtResourceGroup, txtLocation, txtTenantId, txtSubscription, txtKeysEnd, txtSharePath, txtShareName, txtServer, txtValues;
        FieldGrid azureGrid, shareGrid;
        Button btnSaveScript, btnCopyValues;

        void BuildSetupTab()
        {
            ListView roles = AdminUi.List("What each role may do", 180, 0, false, "Role|200", "Reports of the PCs|220", "Approvals and holds|200", "Settings|160");
            foreach (string[] r in CentralText.Roles) roles.Items.Add(AdminUi.Row(null, r));
            setupView.Add(Parts.CardOf("Roles",
                AdminUi.Line("Three groups decide who may do what. In Azure they are Entra groups with rights on the containers; on a file share they are AD groups with rights on the folders. The store enforces them.", null, wraps),
                roles));

            setupKind = new Segmented("Azure storage", "File share");
            setupKind.AccessibleName = "Kind of central store";
            setupKind.Changed += delegate { SyncSetup(); };

            azureGrid = Parts.Grid();
            txtAccount = azureGrid.Add("Storage account", Ui.Text(""));
            txtResourceGroup = azureGrid.Add("Resource group", Ui.Text("rg-patchvice"));
            txtLocation = azureGrid.Add("Azure region", Ui.Text("westeurope"));
            txtKeysEnd = azureGrid.Add("Keys of the PCs end", Ui.Text(DateTime.Today.AddYears(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
            txtTenantId = azureGrid.Add("Tenant ID (optional)", Ui.Text(""));
            txtSubscription = azureGrid.Add("Subscription ID (optional)", Ui.Text(""));

            shareGrid = Parts.Grid();
            txtServer = shareGrid.Add("Server name", Ui.Text(""));
            txtSharePath = shareGrid.Add("Folder on the server", Ui.Text("D:\\PatchViceCentral"));
            txtShareName = shareGrid.Add("Share name", Ui.Text("PatchViceCentral"));
            foreach (TextBox t in new TextBox[] { txtAccount, txtResourceGroup, txtLocation, txtTenantId, txtSubscription, txtKeysEnd, txtServer, txtSharePath, txtShareName })
                t.Width = Dpi.S(360);
            foreach (TextBox t in new TextBox[] { txtAccount, txtServer, txtShareName }) t.TextChanged += delegate { SyncValues(); };
            txtAccount.AccessibleName = "Storage account";
            txtResourceGroup.AccessibleName = "Resource group";
            txtLocation.AccessibleName = "Azure region";
            txtKeysEnd.AccessibleName = "End date of the keys of the PCs, as year-month-day";
            txtTenantId.AccessibleName = "Tenant ID";
            txtSubscription.AccessibleName = "Subscription ID";
            txtServer.AccessibleName = "Server name";
            txtSharePath.AccessibleName = "Folder on the server";
            txtShareName.AccessibleName = "Share name";

            btnSaveScript = AdminUi.Primary("Save the script...", "Make the setup script and save it to a file", delegate { SaveScript(); });
            setupView.Add(Parts.CardOf("Setup script", AdminUi.Note("PatchVice makes a PowerShell script and never runs it. Read it, then run it once: on a PC with the Az modules for Azure, or on the file server for a share.", wraps),
                Parts.Wrap(setupKind), azureGrid, shareGrid, Parts.Wrap(btnSaveScript)));

            txtValues = new TextBox();
            txtValues.Multiline = true;
            txtValues.ReadOnly = true;
            txtValues.WordWrap = false;
            txtValues.ScrollBars = ScrollBars.Horizontal;
            txtValues.Height = Dpi.S(190);
            txtValues.Font = Fonts.MonoSmall;
            txtValues.AccessibleName = "Policy values";
            btnCopyValues = AdminUi.Button("Copy", "Copy the policy values", delegate
            {
                ShowDone(Menus.Copy(txtValues.Text) ? "Copied the policy values." : "The clipboard is busy. Try again.");
            });
            setupView.Add(Parts.CardOf("Policy values", AdminUi.Note("Set these by Group Policy or Intune (PatchVice templates).", wraps), txtValues, Parts.Wrap(btnCopyValues)));
            SyncSetup();
        }

        void AddSetupViews()
        {
            Body.Controls.Add(setupView);
        }

        bool SetupAzure { get { return setupKind.Selected == 0; } }

        public int SetupKind { get { return setupKind.Selected; } set { setupKind.Selected = value; } }
        public string PolicyValuesText { get { return txtValues.Text; } }

        void SyncSetup()
        {
            if (txtValues == null) return;
            azureGrid.Visible = SetupAzure;
            shareGrid.Visible = !SetupAzure;
            SyncValues();
        }

        void SyncValues()
        {
            if (txtValues == null) return;
            txtValues.Text = CentralText.PolicyValues(SetupAzure, (SetupAzure ? txtAccount : txtServer).Text.Trim(), txtShareName.Text.Trim()).TrimEnd();
        }

        CentralSetupOptions SetupOptions()
        {
            CentralSetupOptions o = new CentralSetupOptions();
            if (SetupAzure)
            {
                o.StorageAccount = txtAccount.Text.Trim();
                if (txtResourceGroup.Text.Trim().Length > 0) o.ResourceGroup = txtResourceGroup.Text.Trim();
                if (txtLocation.Text.Trim().Length > 0) o.Location = txtLocation.Text.Trim();
                o.TenantId = txtTenantId.Text.Trim();
                o.SubscriptionId = txtSubscription.Text.Trim();
                string end = txtKeysEnd.Text.Trim();
                DateTime day;
                if (end.Length > 0)
                {
                    if (!DateTime.TryParseExact(end, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day) || day <= DateTime.Today)
                        throw new ArgumentException("The end date of the keys must be a day in the future, written as year-month-day, for example " + DateTime.Today.AddYears(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".");
                    o.SasEndDate = day;
                }
            }
            else
            {
                o.SharePath = txtSharePath.Text.Trim();
                if (txtShareName.Text.Trim().Length > 0) o.ShareName = txtShareName.Text.Trim();
            }
            return o;
        }

        // The script for what is filled in. A value left empty becomes a parameter the script asks for.
        public string Script()
        {
            return SetupAzure ? CentralSetup.AzureScript(SetupOptions()) : CentralSetup.ShareScript(SetupOptions());
        }

        void SaveScript()
        {
            string script;
            try { script = Script(); }
            catch (ArgumentException ex) { ShowResult(ResultKind.Failed, "The script was not made.", ex.Message); return; }
            string path;
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Filter = "PowerShell script (*.ps1)|*.ps1|All files (*.*)|*.*";
                d.FileName = SetupAzure ? "Set-PatchViceCentralAzure.ps1" : "Set-PatchViceCentralShare.ps1";
                d.OverwritePrompt = true;
                path = d.ShowDialog(FindForm()) == DialogResult.OK ? d.FileName : null;
            }
            if (path == null) return;
            try
            {
                File.WriteAllText(path, script, new UTF8Encoding(true));
                ShowDone("Saved " + Path.GetFileName(path) + ".", "Read it before you run it.", OpenFolderAction(path, "Show in folder"));
            }
            catch (Exception ex) { ShowFailed("Saving the script", ex); }
        }
    }
}
