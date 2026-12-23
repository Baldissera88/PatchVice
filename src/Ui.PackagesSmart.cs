namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Windows.Forms;

    // The Smart updates rollout tab: the files that put Smart updates on the PCs of a tenant (Intune platform scripts, the status
    // remediation, the ring settings, the policy files) or of a Configuration Manager site (.reg files, hardware inventory MOF).
    public sealed partial class PackagesPage
    {
        readonly PageStack smartRolloutView = new PageStack();
        ComboBox cmbSmartRing;
        TextBox txtSmartRegister, txtSmartStatus, txtSmartReg, txtSmartCsv, txtSmartMof;
        Label lblSmartRollout;

        void BuildSmartRollout()
        {
            cmbSmartRing = AdminUi.Combo("The ring for the preview of the .reg file", "Pilot", "Early", "Broad");
            cmbSmartRing.SelectedIndex = 1;
            cmbSmartRing.Width = Dpi.S(110);
            cmbSmartRing.SelectedIndexChanged += delegate { RebuildSmartRollout(); };
            lblSmartRollout = AdminUi.Note("", wraps);
            Button b1 = AdminUi.Primary("Save platform scripts...", "Save the register and unregister scripts to a folder", delegate { SaveSmart("Choose the folder for the two platform scripts.", SmartRollout.WritePlatformScripts, "platform scripts"); });
            Button b2 = AdminUi.Button("Save status remediation...", "Save the status detection script to a folder", delegate { SaveSmart("Choose the folder for the status script.", SmartRollout.WriteStatusRemediation, "status script"); });
            Button b3 = AdminUi.Button("Save ring .reg files and CSV...", "Save the .reg file of every ring, the table and a README to a folder", delegate { SaveSmart("Choose the folder for the ring files.", SmartRollout.WriteRingFiles, "ring files"); });
            Button b4 = AdminUi.Button("Save ADMX and ADML...", "Save the policy files to a folder", delegate { SaveSmart("Choose the folder for the policy files.", SmartPolicyFiles.Write, "policy files"); });
            Button b5 = AdminUi.Button("Save ConfigMgr MOF...", "Save the hardware inventory MOF files to a folder", delegate { SaveSmart("Choose the folder for the MOF files.", SmartRollout.WriteMof, "MOF files"); });
            Button b6 = AdminUi.Button("Save everything...", "Save all the files, in subfolders, to a folder", delegate { SaveSmart("Choose the folder for all the files.", SmartRollout.Write, "files"); });
            FieldGrid g = Parts.Grid();
            g.Add("Ring", Ui.Row(cmbSmartRing));
            g.Note("Smart updates install in rings: Pilot first, then Early, then Broad, each after a wait. The ring chooses the preview of the .reg file below. The files of all three rings are saved together. Put a few PCs of every model in Pilot and Early.");
            g.Full(Parts.Wrap(b1, b2, b3, b4, b5, b6));
            g.Full(lblSmartRollout);
            smartRolloutView.Add(new Card("Smart updates rollout", g));
            smartRolloutView.Add(AdminUi.Note("Steps for Intune: 1. Import PatchVice.admx and PatchVice.adml (Devices, Configuration, Import ADMX). 2. Make a profile of the type Imported Administrative templates for each ring and set the ring. 3. Add the platform script that registers Smart updates. 4. Add the status remediation with a detection script only, daily. 5. Read the result on the Fleet page, Smart updates. The README that is saved with the ring files has every step.", wraps));

            BuildRingPolicy(); // 1.5 (E)

            txtSmartRegister = ScriptBox("Register script");
            txtSmartStatus = ScriptBox("Status detection script");
            txtSmartReg = ScriptBox("Registry file of the ring");
            txtSmartCsv = ScriptBox("Ring table");
            txtSmartMof = ScriptBox("Configuration Manager hardware inventory MOF");
            smartRolloutView.Add(ScriptCard("Intune platform script: " + SmartRollout.RegisterName, "Runs PatchVice.exe /register as the system account, which creates the scheduled tasks of Smart updates. Platform scripts run once per PC.", txtSmartRegister));
            smartRolloutView.Add(ScriptCard("Intune remediation, detection only: " + SmartRollout.StatusName, "Name the remediation \"" + SmartRollout.RemediationDisplayName + "\". It writes one line with the ring, the waiting updates, the restart and the health check, and exits 1 when a restart is pending or a device has a problem. No remediation script.", txtSmartStatus));
            smartRolloutView.Add(ScriptCard("Registry file of the chosen ring", "For Group Policy preferences or Configuration Manager. The same values as the policy settings.", txtSmartReg));
            smartRolloutView.Add(ScriptCard("Settings of the three rings", "The recommended settings as a table (CSV).", txtSmartCsv));
            smartRolloutView.Add(ScriptCard("Configuration Manager: " + SmartMof.ConfigurationName, "Add this to the end of configuration.mof on the site server, then import " + SmartMof.ImportName + " (saved with it) to report the class PatchVice_Smart in the hardware inventory.", txtSmartMof));
            RebuildSmartRollout();
        }

        Ring SmartRing()
        {
            return cmbSmartRing.SelectedIndex == 0 ? Ring.Pilot : cmbSmartRing.SelectedIndex == 2 ? Ring.Broad : Ring.Early;
        }

        void RebuildSmartRollout()
        {
            if (txtSmartMof == null) return;
            txtSmartRegister.Text = SmartRollout.RegisterScript();
            txtSmartStatus.Text = SmartRollout.StatusScript();
            txtSmartReg.Text = SmartRings.RegFile(SmartRing());
            txtSmartCsv.Text = SmartRings.Csv(",");
            txtSmartMof.Text = SmartMof.Configuration();
            lblSmartRollout.Text = "The files follow your choice at once. Nothing is saved until you choose Save.";
        }

        void SaveSmart(string description, Func<string, List<string>> write, string what)
        {
            string folder;
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = description;
                string root = CleanRoot(txtBiosRoot.Text);
                if (root != null && Directory.Exists(root)) d.SelectedPath = root;
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                folder = d.SelectedPath;
            }
            try
            {
                List<string> files = write(folder);
                ShowDone("Saved " + files.Count + (files.Count == 1 ? " file" : " files") + " (" + what + ") in " + folder + ".", OpenFolderAction(folder, "Open folder"));
            }
            catch (Exception ex) { ShowFailed("Saving the " + what, ex); }
        }

        void ShotSmartRollout()
        {
            tabs.Selected = 3;
            RebuildSmartRollout();
        }
    }
}
