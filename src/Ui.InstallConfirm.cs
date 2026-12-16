namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Windows.Forms;

    // What the person agreed to in the confirmation window.
    public sealed class InstallChoice
    {
        public bool Confirmed;
        public string Password;
        public string BinFile;
    }

    // "Install these updates?" The list, the size, and for a BIOS update the extra tick, the password and the BitLocker note.
    public static class InstallConfirm
    {
        public static string ListText(InstallPlan plan, int max)
        {
            List<string> lines = new List<string>();
            int n = 0;
            foreach (UpdateFinding f in plan.Items)
            {
                if (n >= max) break;
                string v = PcText.VersionChangeAscii(f);
                lines.Add("•  " + f.Update.Title + (v.Length > 0 ? "  (" + v + ")" : ""));
                n++;
            }
            if (plan.Items.Count > max) lines.Add("and " + (plan.Items.Count - max) + " more");
            return string.Join("\r\n", lines.ToArray());
        }

        public static string HeadText(InstallPlan plan)
        {
            string s = plan.Items.Count + (plan.Items.Count == 1 ? " update" : " updates");
            string size = PcText.FormatSize(plan.TotalSize);
            return "Install " + s + (size.Length > 0 ? ", " + size + " to download" : "") + "?";
        }

        public static InstallChoice Ask(IWin32Window owner, InstallPlan plan, bool suspendBitLocker)
        {
            InstallChoice choice = new InstallChoice();
            using (Form f = Dlg.Make("Install updates"))
            {
                FieldGrid g = new FieldGrid();
                Label head = new Label();
                head.Text = HeadText(plan);
                head.Font = Fonts.UiSemibold;
                head.AutoSize = true;
                head.MaximumSize = new Size(Dpi.S(520), 0);
                head.Margin = new Padding(0, 0, 0, 8);
                g.Full(head);

                Label list = new Label();
                list.Text = ListText(plan, 12);
                list.AutoSize = true;
                list.MaximumSize = new Size(Dpi.S(520), 0);
                list.Margin = new Padding(0, 0, 0, 10);
                list.AccessibleName = "Updates to install";
                g.Full(list);

                Label order = new Label();
                order.Text = "They install one after the other" + (plan.HasBios ? ", the BIOS last" : "") + ". You can stop after the current one.";
                order.Tag = "muted";
                order.AutoSize = true;
                order.MaximumSize = new Size(Dpi.S(520), 0);
                order.Margin = new Padding(0, 0, 0, 6);
                g.Full(order);

                if (plan.SelfRestart.Count > 0)
                {
                    Label sr = new Label();
                    sr.Text = "The installer of " + string.Join(", ", plan.SelfRestart.ToArray()) + " restarts the PC by itself when it ends, so it runs last. Save your work first.";
                    sr.Tag = "muted";
                    sr.AutoSize = true;
                    sr.MaximumSize = new Size(Dpi.S(520), 0);
                    sr.Margin = new Padding(0, 0, 0, 6);
                    g.Full(sr);
                }
                else if (plan.NeedsRestart && !plan.HasBios)
                {
                    Label r = new Label();
                    r.Text = "Some of these need a restart to finish. PatchVice never restarts the PC by itself.";
                    r.Tag = "muted";
                    r.AutoSize = true;
                    r.MaximumSize = new Size(Dpi.S(520), 0);
                    r.Margin = new Padding(0, 0, 0, 6);
                    g.Full(r);
                }

                CheckBox understand = null;
                TextBox pass = null, bin = null;
                if (plan.HasBios)
                {
                    understand = Ui.Check("I understand the PC restarts to finish the BIOS update; keep it plugged in", false);
                    understand.MaximumSize = new Size(Dpi.S(520), 0);
                    understand.AccessibleName = "I understand the PC restarts to finish the BIOS update";
                    understand.Margin = new Padding(0, 6, 0, 6);
                    g.Full(understand);

                    if (plan.PasswordMode == InstallPlan.PasswordText)
                    {
                        pass = new TextBox();
                        pass.UseSystemPasswordChar = true;
                        pass.AccessibleName = "BIOS password, if the BIOS has one";
                        g.Add("BIOS password", pass);
                        Label pn = new Label();
                        pn.Text = "Only if the BIOS is protected by a password. Leave it empty if not. It is used for this update only and is never saved or logged.";
                        pn.Tag = "muted";
                        pn.AutoSize = true;
                        pn.MaximumSize = new Size(Dpi.S(520), 0);
                        pn.Margin = new Padding(0, 0, 0, 6);
                        g.Full(pn);
                    }
                    else if (plan.PasswordMode == InstallPlan.PasswordFile)
                    {
                        bin = new TextBox();
                        bin.ReadOnly = true;
                        bin.AccessibleName = "BIOS password file (.bin), if the BIOS has a password";
                        Button pick = Ui.Button("Choose...", delegate
                        {
                            using (OpenFileDialog d = new OpenFileDialog())
                            {
                                d.Title = "BIOS password file";
                                d.Filter = "HP password file (*.bin)|*.bin";
                                if (d.ShowDialog(f) == DialogResult.OK) bin.Text = d.FileName;
                            }
                        });
                        pick.AccessibleName = "Choose the BIOS password file";
                        g.Add("Password file", bin, pick);
                        Label pn = new Label();
                        pn.Text = "Only if the BIOS has a password: the .bin file made with HP's password tool. Leave it empty if not.";
                        pn.Tag = "muted";
                        pn.AutoSize = true;
                        pn.MaximumSize = new Size(Dpi.S(520), 0);
                        pn.Margin = new Padding(0, 0, 0, 6);
                        g.Full(pn);
                    }
                    Label bl = new Label();
                    bl.Text = suspendBitLocker
                        ? "BitLocker will be suspended for the restart, so that the PC does not ask for the recovery key. It turns on again by itself."
                        : "BitLocker will not be suspended (turned off in Settings). Have your recovery key at hand.";
                    bl.Tag = "muted";
                    bl.AutoSize = true;
                    bl.MaximumSize = new Size(Dpi.S(520), 0);
                    bl.Margin = new Padding(0, 0, 0, 6);
                    g.Full(bl);
                }

                Button ok = Ui.Primary("Install", delegate { });
                ok.AccessibleName = "Install the updates";
                Button cancel = Ui.Button("Cancel", delegate { f.DialogResult = DialogResult.Cancel; });
                ok.Click += delegate
                {
                    choice.Confirmed = true;
                    if (pass != null && pass.Text.Length > 0) choice.Password = pass.Text;
                    if (bin != null && bin.Text.Length > 0) choice.BinFile = bin.Text;
                    f.DialogResult = DialogResult.OK;
                };
                if (understand != null)
                {
                    ok.Enabled = false;
                    understand.CheckedChanged += delegate { ok.Enabled = understand.Checked; };
                }
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                g.Full(Ui.Row(ok, cancel));
                Dlg.Fit(f, g, 460);
                f.ShowDialog(owner);
            }
            return choice;
        }
    }
}
