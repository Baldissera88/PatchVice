namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Windows.Forms;

    // The Setup tab: the roles, the script that sets up a store and the policy values. PatchVice never runs a script.
    public sealed partial class CentralPage
    {
        readonly PageStack setupView = new PageStack();
        Segmented setupKind;
        CentralSetupFields setupFields; // 1.6 (W): shared with the guided set-up
        TextBox txtValues;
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

            CentralSetupInput initial = new CentralSetupInput();
            initial.KeysEnd = CentralSetupInput.DefaultKeysEnd(DateTime.Today);
            setupFields = new CentralSetupFields(initial);
            setupFields.NameChanged += SyncValues;

            btnSaveScript = AdminUi.Primary("Save the script...", "Make the setup script and save it to a file", delegate { SaveScript(); });
            setupView.Add(Parts.CardOf("Setup script", AdminUi.Note("PatchVice makes a PowerShell script and never runs it. Read it, then run it once: on a PC with the Az modules for Azure, or on the file server for a share.", wraps),
                Parts.Wrap(setupKind), setupFields.Azure, setupFields.Share, Parts.Wrap(btnSaveScript)));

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
            setupFields.Show(SetupAzure);
            SyncValues();
        }

        void SyncValues()
        {
            if (txtValues == null) return;
            txtValues.Text = setupFields.Input(SetupAzure).PolicyValues();
        }

        // The script for what is filled in. A value left empty becomes a parameter the script asks for.
        public string Script()
        {
            return setupFields.Input(SetupAzure).Script(DateTime.Today);
        }

        void SaveScript()
        {
            string script;
            try { script = Script(); }
            catch (ArgumentException ex) { ShowResult(ResultKind.Failed, "The script was not made.", ex.Message); return; }
            try
            {
                string path = CentralSetupFields.AskAndSave(FindForm(), setupFields.Input(SetupAzure).ScriptName, script);
                if (path != null) ShowDone("Saved " + Path.GetFileName(path) + ".", "Read it before you run it.", OpenFolderAction(path, "Show in folder"));
            }
            catch (Exception ex) { ShowFailed("Saving the script", ex); }
        }
    }
}
