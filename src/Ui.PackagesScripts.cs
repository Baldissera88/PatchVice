namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.IO;
    using System.Windows.Forms;

    // The remediation scripts tab: the scripts for Intune (Scripts and remediations) and for a Configuration Manager
    // configuration item, made from the choices on the tab.
    public sealed partial class PackagesPage
    {
        CheckBox chkDriver, chkFirmware, chkSoftware, chkDock, chkBiosKind;
        ComboBox cmbSeverity;
        TextBox txtDetect, txtRemediate, txtDiscover, txtCmRemediate;
        Label lblScriptWarn, lblScriptNote;
        Button btnSaveScripts;
        RemediationPair scripts;
        bool scriptsLoading;

        void BuildScripts()
        {
            chkDriver = Ui.Check("Drivers", true);
            chkFirmware = Ui.Check("Firmware", true);
            chkSoftware = Ui.Check("Vendor software", true);
            chkDock = Ui.Check("Docks", true);
            chkBiosKind = Ui.Check("BIOS", false);
            foreach (CheckBox c in new CheckBox[] { chkDriver, chkFirmware, chkSoftware, chkDock, chkBiosKind })
            {
                c.AccessibleName = c.Text;
                c.CheckedChanged += delegate { if (!scriptsLoading) RebuildScripts(); };
            }
            cmbSeverity = AdminUi.Combo("The least severe update to install", "Critical updates only", "Recommended and critical updates", "All updates");
            cmbSeverity.SelectedIndex = 1;
            cmbSeverity.Width = Dpi.S(260);
            cmbSeverity.SelectedIndexChanged += delegate { if (!scriptsLoading) RebuildScripts(); };
            lblScriptWarn = AdminUi.Line("", "warn", wraps);
            lblScriptWarn.Visible = false;
            lblScriptNote = AdminUi.Note("", wraps);
            btnSaveScripts = AdminUi.Primary("Save the scripts to a folder...", "Save the four scripts to a folder", delegate { SaveScripts(); });

            FieldGrid g = Parts.Grid();
            g.Add("Update", Ui.Row(chkDriver, chkFirmware, chkSoftware, chkDock, chkBiosKind));
            g.Add("Install", Ui.Row(cmbSeverity));
            g.Note("The detection script asks PatchVice for updates (PatchVice.exe /detect) and the remediation script installs them (PatchVice.exe /install). PatchVice has to be installed on the PCs, for example with the MSI as a Win32 app. Run both scripts as the system account, with the 64-bit PowerShell, no signature check.");
            g.Full(lblScriptWarn);
            g.Full(Parts.Wrap(btnSaveScripts));
            g.Full(lblScriptNote);
            scriptsView.Add(new Card("Choose what the scripts handle", g));

            txtDetect = ScriptBox("Intune detection script");
            txtRemediate = ScriptBox("Intune remediation script");
            txtDiscover = ScriptBox("Configuration Manager discovery script");
            txtCmRemediate = ScriptBox("Configuration Manager remediation script");
            scriptsView.Add(ScriptCard("Intune: " + RemediationScriptBuilder.DetectionName, "Exits 1 when updates are available, so Intune runs the remediation.", txtDetect));
            scriptsView.Add(ScriptCard("Intune: " + RemediationScriptBuilder.RemediationName, "Installs the updates. Intune: Devices, Scripts and remediations, Create.", txtRemediate));
            scriptsView.Add(ScriptCard("Configuration Manager: " + RemediationScriptBuilder.DiscoveryName, "The discovery script of a configuration item: it writes True when nothing is available (compliant).", txtDiscover));
            scriptsView.Add(ScriptCard("Configuration Manager: remediation script", "The same installer script, for the remediation of the noncompliant setting.", txtCmRemediate));
            BuildOtherTools(); // 1.5.1
        }

        TextBox ScriptBox(string name)
        {
            TextBox t = Ui.Report();
            t.Dock = DockStyle.Fill;
            t.Height = Dpi.S(150);
            t.AccessibleName = name;
            return t;
        }

        Card ScriptCard(string title, string note, TextBox box)
        {
            Button copy = AdminUi.Button("Copy", "Copy " + box.AccessibleName, delegate { if (box.Text.Length > 0) Menus.Copy(box.Text); });
            return Parts.CardOf(title, AdminUi.Note(note, wraps), box, Parts.Wrap(copy));
        }

        RemediationOptions ScriptOptions()
        {
            RemediationOptions o = new RemediationOptions();
            if (chkBiosKind.Checked) o.Kinds.Add(UpdateKind.Bios);
            if (chkDriver.Checked) o.Kinds.Add(UpdateKind.Driver);
            if (chkFirmware.Checked) o.Kinds.Add(UpdateKind.Firmware);
            if (chkSoftware.Checked) o.Kinds.Add(UpdateKind.Software);
            if (chkDock.Checked) o.Kinds.Add(UpdateKind.Dock);
            o.MinSeverity = cmbSeverity.SelectedIndex == 0 ? Severity.Critical : cmbSeverity.SelectedIndex == 1 ? Severity.Recommended : Severity.Optional;
            return o;
        }

        void RebuildScripts()
        {
            if (txtDetect == null) return;
            RemediationOptions o = ScriptOptions();
            if (o.Kinds.Count == 0)
            {
                scripts = null;
                txtDetect.Text = txtRemediate.Text = txtDiscover.Text = txtCmRemediate.Text = "";
                lblScriptNote.Text = "Choose at least one kind of update.";
                lblScriptWarn.Visible = false;
                btnSaveScripts.Enabled = false;
                return;
            }
            try
            {
                scripts = RemediationScriptBuilder.Build(o);
                txtDetect.Text = scripts.Detection;
                txtRemediate.Text = scripts.Remediation;
                txtDiscover.Text = scripts.ConfigMgrDiscovery;
                txtCmRemediate.Text = scripts.ConfigMgrRemediation;
                lblScriptWarn.Text = string.Join(" ", scripts.Warnings.ToArray());
                lblScriptWarn.Visible = scripts.Warnings.Count > 0;
                lblScriptNote.Text = "The scripts follow your choices at once. Nothing is saved until you choose Save.";
                btnSaveScripts.Enabled = true;
            }
            catch (ArgumentException ex)
            {
                scripts = null;
                lblScriptNote.Text = ex.Message;
                btnSaveScripts.Enabled = false;
            }
        }

        void SaveScripts()
        {
            if (scripts == null) return;
            string folder;
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "Choose the folder for the four scripts.";
                string root = CleanRoot(txtBiosRoot.Text);
                if (root != null && Directory.Exists(root)) d.SelectedPath = root;
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                folder = d.SelectedPath;
            }
            try
            {
                List<string> files = RemediationScriptBuilder.Write(folder, scripts);
                ShowDone("Saved " + files.Count + " scripts in " + folder + ".", OpenFolderAction(folder, "Open folder"));
            }
            catch (Exception ex) { ShowFailed("Saving the scripts", ex); }
        }

        void ShotScripts(bool withBios)
        {
            scriptsLoading = true;
            chkBiosKind.Checked = withBios;
            scriptsLoading = false;
            RebuildScripts();
        }
    }
}
