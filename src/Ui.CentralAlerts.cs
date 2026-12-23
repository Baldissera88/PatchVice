namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Windows.Forms;

    // 1.6 (A): the Alerts tab. It sets up what PatchVice.exe /central /alerts sends; the page itself sends only a test.
    public sealed partial class CentralPage
    {
        readonly PageStack alertsView = new PageStack();
        CheckBox chkFailed, chkHeld, chkPause, chkSilent, chkApproval, chkTeams, chkMail, chkTls;
        NumericUpDown numFailed, numSilent, numApproval, numPort;
        TextBox txtHook, txtSmtp, txtFrom, txtTo;
        Label lblHook, lblLastRun;
        Button btnRemoveHook, btnTest;
        bool alertsFilled;

        // Where the settings are kept and how the address is protected. Tests set them before the tab is first shown.
        public ISettingStore AlertPrefs;
        public ISecretProtector AlertProtector;

        // The demo keeps nothing, so there is nothing to protect.
        sealed class DemoProtector : ISecretProtector
        {
            public byte[] Protect(byte[] data) { return data; }
            public byte[] Unprotect(byte[] data) { return data; }
        }

        void BuildAlertsTab()
        {
            chkFailed = Ui.Check("An update failed on this many PCs or more:", true);
            chkHeld = Ui.Check("An update was put on hold", true);
            chkPause = Ui.Check("A pause of all updates started or ended", true);
            chkSilent = Ui.Check("A PC has not reported for this many days:", true);
            chkApproval = Ui.Check("PCs wait for approval for this many days:", true);
            // One width, so that the numbers stand under each other.
            foreach (CheckBox c in new CheckBox[] { chkFailed, chkSilent, chkApproval })
            {
                c.AutoSize = false;
                c.Size = new System.Drawing.Size(Dpi.S(370), Dpi.S(26));
            }
            numFailed = Named(LocalUi.Number(1, 1000, 3, 70), "Number of PCs on which an update failed");
            numSilent = Named(LocalUi.Number(1, AlertOptions.SilentLimitDays - 1, 7, 70), "Days without a report");
            numApproval = Named(LocalUi.Number(1, 365, 3, 70), "Days of waiting for approval");
            alertsView.Add(Parts.CardOf("What is sent",
                AdminUi.Line("PatchVice has no server. Messages are sent when a scheduled task on one administrator PC or server runs PatchVice.exe /central /alerts. Each thing is sent once. The first message is a summary of what is there. Messages name PCs.", null, wraps),
                Parts.Wrap(chkFailed, numFailed), Parts.Wrap(chkHeld), Parts.Wrap(chkPause), Parts.Wrap(chkSilent, numSilent), Parts.Wrap(chkApproval, numApproval),
                AdminUi.Note("Only PCs that reported in the last " + AlertOptions.SilentLimitDays.ToString(CultureInfo.InvariantCulture) + " days count as silent. The wait for approval is counted from the first run that sees it.", wraps)));

            chkTeams = Ui.Check("Send to a Teams channel", false);
            FieldGrid hook = Parts.Grid();
            txtHook = hook.Add("Webhook address", Ui.Text(""));
            txtHook.AccessibleName = "New webhook address";
            txtHook.UseSystemPasswordChar = true;
            txtHook.MaxLength = AlertWebhook.MaxLength;
            lblHook = AdminUi.Line("", null, wraps);
            btnRemoveHook = AdminUi.Button("Remove the address", "Forget the saved webhook address", delegate { RemoveWebhook(); });
            alertsView.Add(Parts.CardOf("Teams",
                Parts.Wrap(chkTeams), hook, lblHook, Parts.Wrap(btnRemoveHook),
                AdminUi.Note("In Teams, add the workflow that posts to a channel when a webhook request is received, and paste the address it gives. Anyone with the address can post there, so it is kept encrypted for your Windows account and only its server name is shown.", wraps)));

            chkMail = Ui.Check("Send by e-mail", false);
            FieldGrid mail = Parts.Grid();
            txtSmtp = mail.Add("Mail server", Ui.Text(""));
            txtSmtp.AccessibleName = "Mail server";
            numPort = Named(mail.Add("Port", LocalUi.Number(1, 65535, 25, 90)), "Port of the mail server");
            numPort.Dock = DockStyle.None;
            chkTls = mail.Add(null, Ui.Check("Encrypt with TLS (STARTTLS; port 465 does not work)", false));
            txtFrom = mail.Add("From", Ui.Text(""));
            txtFrom.AccessibleName = "Sender address";
            txtTo = mail.Add("To", Ui.Text(""));
            txtTo.AccessibleName = "Addresses to send to, separated by semicolons";
            alertsView.Add(Parts.CardOf("E-mail", Parts.Wrap(chkMail), mail,
                AdminUi.Note("There is no user name or password in this version. Use a mail relay in your network that accepts mail from this PC.", wraps)));

            lblLastRun = AdminUi.Note("", wraps);
            btnTest = AdminUi.Button("Send a test", "Save and send a test message to the channels that are on", delegate { SendTest(); });
            alertsView.Add(Parts.CardOf("Save and schedule",
                Parts.Wrap(AdminUi.Primary("Save", "Save the alert settings", delegate { if (SaveAlerts()) ShowDone("Saved the alert settings."); }), btnTest,
                    AdminUi.Button("Save the task script...", "Make the PowerShell that registers the scheduled task", delegate { SaveTaskScript(); })),
                AdminUi.Note("PatchVice saves the script and never runs it. The task reads the settings of the account it runs as: an account other than yours needs its own set-up. For an Azure store it runs as you, signed in with Stay signed in. For a share it can run as an account with the Reader role.", wraps),
                lblLastRun));
            Body.Controls.Add(alertsView);
        }

        static NumericUpDown Named(NumericUpDown n, string name)
        {
            n.AccessibleName = name;
            return n;
        }

        void ShowAlertsTab(bool show)
        {
            if (alertsView == null || chkFailed == null) return;
            alertsView.Visible = show;
            if (!show) return;
            if (!alertsFilled) FillAlerts();
            SyncAlerts();
        }

        void FillAlerts()
        {
            alertsFilled = true;
            if (AlertPrefs == null)
            {
                AlertPrefs = demo ? (ISettingStore)new MemorySettingStore() : new PrefsSettingStore();
                AlertProtector = demo ? (ISecretProtector)new DemoProtector() : new DpapiProtector();
                if (demo) DemoAlerts();
            }
            AlertOptions o = AlertOptions.Load(AlertPrefs);
            chkFailed.Checked = o.FailedRule;
            chkHeld.Checked = o.HeldRule;
            chkPause.Checked = o.PauseRule;
            chkSilent.Checked = o.SilentRule;
            chkApproval.Checked = o.ApprovalRule;
            numFailed.Value = Math.Min(numFailed.Maximum, o.FailedOn);
            numSilent.Value = o.SilentDays;
            numApproval.Value = o.ApprovalDays;
            chkTeams.Checked = o.Teams;
            chkMail.Checked = o.Mail;
            txtSmtp.Text = o.Smtp.Host;
            numPort.Value = o.Smtp.Port;
            chkTls.Checked = o.Smtp.Tls;
            txtFrom.Text = o.Smtp.From;
            txtTo.Text = o.Smtp.To;
        }

        // Made-up set-up for the demo and the screenshots.
        void DemoAlerts()
        {
            AlertOptions o = new AlertOptions();
            o.Teams = true;
            o.Mail = true;
            o.Smtp.Host = "smtp.contoso.example";
            o.Smtp.From = "patchvice@contoso.example";
            o.Smtp.To = "it@contoso.example";
            o.Save(AlertPrefs);
            AlertOptions.SaveWebhook(AlertPrefs, AlertProtector, "https://prod-00.westeurope.logic.contoso.example/workflows/demo?sig=demo");
        }

        void SyncAlerts()
        {
            string url = AlertOptions.LoadWebhook(AlertPrefs, AlertProtector);
            bool saved = !string.IsNullOrEmpty(url);
            lblHook.Text = saved ? "An address is saved (" + AlertWebhook.Host(url) + "). Paste another one to replace it." : "No address is saved.";
            btnRemoveHook.Visible = saved;
            lblLastRun.Text = LastRun();
        }

        string LastRun()
        {
            if (demo) return "Demo: nothing is sent.";
            try
            {
                string path = AlertState.PathFor(AlertState.FolderDefault(), location);
                if (!File.Exists(path) || new FileInfo(path).Length > SafeIo.MaxSmallFile) return "Alerts have not run for this store under your account on this PC.";
                AlertState s = AlertState.Parse(File.ReadAllText(path));
                return s != null && s.LastRunUtc.HasValue ? "Last run under your account on this PC: " + s.LastRunUtc.Value.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture) + "." : "";
            }
            catch (Exception) { return ""; }
        }

        AlertOptions AlertsOnPage()
        {
            AlertOptions o = new AlertOptions();
            o.FailedRule = chkFailed.Checked;
            o.HeldRule = chkHeld.Checked;
            o.PauseRule = chkPause.Checked;
            o.SilentRule = chkSilent.Checked;
            o.ApprovalRule = chkApproval.Checked;
            o.FailedOn = (int)numFailed.Value;
            o.SilentDays = (int)numSilent.Value;
            o.ApprovalDays = (int)numApproval.Value;
            o.Teams = chkTeams.Checked;
            o.Mail = chkMail.Checked;
            o.Smtp.Host = txtSmtp.Text.Trim();
            o.Smtp.Port = (int)numPort.Value;
            o.Smtp.Tls = chkTls.Checked;
            o.Smtp.From = txtFrom.Text.Trim();
            o.Smtp.To = txtTo.Text.Trim();
            return o;
        }

        // False when something is wrong; nothing is saved then.
        public bool SaveAlerts()
        {
            if (!alertsFilled) FillAlerts();
            AlertOptions o = AlertsOnPage();
            string url = txtHook.Text.Trim();
            string problem = url.Length > 0 ? AlertWebhook.Check(url) : null;
            if (problem == null && o.Teams && url.Length == 0 && AlertOptions.LoadWebhook(AlertPrefs, AlertProtector) == null)
                problem = "Paste the webhook address of the Teams channel, or turn Teams off.";
            if (problem == null && o.Mail) problem = o.Smtp.Problem();
            if (problem != null) { ShowResult(ResultKind.Failed, "The alert settings were not saved.", problem); return false; }
            try
            {
                if (url.Length > 0) AlertOptions.SaveWebhook(AlertPrefs, AlertProtector, url);
                o.Save(AlertPrefs);
            }
            catch (Exception ex) { ShowFailed("Saving the alert settings", ex); return false; }
            txtHook.Text = "";
            SyncAlerts();
            return true;
        }

        void RemoveWebhook()
        {
            AlertOptions.SaveWebhook(AlertPrefs, AlertProtector, null);
            txtHook.Text = "";
            SyncAlerts();
        }

        void SendTest()
        {
            if (IsBusy || !SaveAlerts()) return;
            if (demo) { ShowResult(ResultKind.Info, "Demo: nothing is sent.", "With a real store, a test message goes to the channels that are on."); return; }
            AlertDeps d = AlertDeps.Real();
            d.Prefs = AlertPrefs;
            d.Protector = AlertProtector;
            List<string> why = new List<string>();
            List<IAlertChannel> channels = d.Channels(AlertOptions.Load(AlertPrefs), why);
            if (channels.Count == 0) { ShowResult(ResultKind.Failed, "Nothing was sent.", why.Count > 0 ? string.Join(" ", why.ToArray()) : "Turn on Teams or e-mail first."); return; }
            List<string> sent = new List<string>();
            Run("Sending a test", delegate ()
            {
                AlertMessage m = AlertRunner.TestMessage(DateTime.UtcNow);
                foreach (IAlertChannel c in channels)
                {
                    try { c.Send(m); sent.Add(c.Name); }
                    catch (AlertSendException ex) { why.Add(c.Name + ": " + ex.Message); }
                }
            }, delegate
            {
                if (why.Count == 0) ShowDone("Sent a test to " + string.Join(" and ", sent.ToArray()) + ".");
                else ShowResult(ResultKind.Failed, sent.Count > 0 ? "Sent to " + string.Join(" and ", sent.ToArray()) + " only." : "The test was not sent.", string.Join(" ", why.ToArray()));
            });
        }

        void SaveTaskScript()
        {
            try
            {
                string script = AlertTaskScript.Build(Application.ExecutablePath, CentralLocation.KindOf(location) == CentralLocationKind.Azure);
                string path = CentralSetupFields.AskAndSave(FindForm(), AlertTaskScript.FileName, script);
                if (path != null) ShowDone("Saved " + Path.GetFileName(path) + ".", "Read it, run it with -WhatIf, then run it.", OpenFolderAction(path, "Show in folder"));
            }
            catch (Exception ex) { ShowFailed("Saving the script", ex); }
        }
    }
}
