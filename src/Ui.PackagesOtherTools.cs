namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Windows.Forms;

    // 1.5.1: "Other update tools" on the remediation scripts tab: a ready detection and remediation pair.
    public sealed partial class PackagesPage
    {
        void BuildOtherTools()
        {
            TextBox detect = ScriptBox("Other update tools detection script");
            TextBox remediate = ScriptBox("Other update tools remediation script");
            detect.Text = OtherToolScripts.Detection();
            remediate.Text = OtherToolScripts.Remediation();
            Button save = AdminUi.Button("Save these two scripts to a folder...", "Save the other update tools scripts to a folder", delegate { SaveOtherTools(); });
            scriptsView.Add(Parts.CardOf("Other update tools", AdminUi.Note(OtherToolScripts.PageNote, wraps), Parts.Wrap(save)));
            scriptsView.Add(ScriptCard("Intune: " + OtherToolScripts.DetectionName, "Reports the tools that also update drivers or BIOS, and exits 1 when it finds one. Changes nothing.", detect));
            scriptsView.Add(ScriptCard("Intune: " + OtherToolScripts.RemediationName, "Disables the update tasks of the tools you switch on at the top. As delivered it changes nothing.", remediate));
        }

        void SaveOtherTools()
        {
            string folder;
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "Choose the folder for the two scripts.";
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                folder = d.SelectedPath;
            }
            try
            {
                List<string> files = OtherToolScripts.Write(folder);
                ShowDone("Saved " + files.Count + " scripts in " + folder + ".", OpenFolderAction(folder, "Open folder"));
            }
            catch (Exception ex) { ShowFailed("Saving the scripts", ex); }
        }
    }
}
