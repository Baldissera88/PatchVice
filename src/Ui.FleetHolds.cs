namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Windows.Forms;

    // Pure text for the Holds tab of the Fleet page.
    public static class FleetHoldsView
    {
        public const string Note = "An update that fails on the Pilot and Early PCs is held for everyone. PatchVice counts, for each update, the PCs that installed or tried it in the last 14 days and the PCs where it failed. It holds the update when enough of them failed. Nothing is changed in your tenant: the PCs read the hold feed (policy HoldFeed), and a feed can only add holds. Hold, Release and Pin are your own decisions and stay on this PC.";

        // "Pilot 3 of 12, Early 0 of 36, Broad 0 of 40"
        public static string RingText(FleetHoldDecision d)
        {
            List<string> l = new List<string>();
            foreach (FleetHoldRing r in d.ByRing) l.Add(r.Ring + " " + r.Failed + " of " + r.Tried);
            return string.Join(", ", l.ToArray());
        }

        public static string DecisionText(FleetHoldDecision d)
        {
            if (d.Origin == "Automatic") return d.Hold ? "Held" : "Not held";
            return d.Origin + (d.Hold ? " (held)" : " (not held)");
        }

        public static string[] Row(FleetHoldDecision d)
        {
            return new string[] { d.Key, d.Tried.ToString(CultureInfo.InvariantCulture), d.Failed.ToString(CultureInfo.InvariantCulture), RingText(d), DecisionText(d), d.Reason ?? "" };
        }

        public static string Summary(IList<FleetHoldDecision> l, IList<FleetHoldDevice> devices, bool haveStatus)
        {
            if (!haveStatus) return "Read the status on the Smart updates tab first. This tab works on what the PCs report.";
            int held = 0, auto = 0, you = 0;
            foreach (FleetHoldDecision d in l)
            {
                if (!d.Hold) continue;
                held++;
                if (d.Origin == "Automatic") auto++; else you++;
            }
            int reporting = 0;
            foreach (FleetHoldDevice d in devices) if (d.Failed != null || d.Installed != null) reporting++;
            string pcs = reporting + " of " + devices.Count + " PCs report installs and failures";
            if (reporting == 0) return "No PC reports installs and failures yet. They do from PatchVice 1.4, after the next Smart updates run and the next remediation run. (" + devices.Count + " PCs read.)";
            if (held == 0) return "No update is held. " + pcs + ".";
            return held + (held == 1 ? " update is held" : " updates are held") + " (" + auto + " by the evidence, " + you + " by you). " + pcs + ".";
        }

        public static string Settings(FleetHoldOptions o)
        {
            return "An update is held when it failed on at least " + o.MinFailures + (o.MinFailures == 1 ? " PC" : " PCs") + " and on at least " + o.FailRatePercent + "% of the PCs that tried it, counting the Pilot and Early rings over the last " + o.WindowDays + " days (policies AutoHoldMinFailures and AutoHoldFailRatePercent).";
        }

        public static string Csv(IList<FleetHoldDecision> l, char sep)
        {
            StringBuilder b = new StringBuilder();
            string[] head = { "Update", "Tried (Pilot and Early)", "Failed (Pilot and Early)", "By ring", "Decision", "Reason" };
            for (int i = 0; i < head.Length; i++) { if (i > 0) b.Append(sep); b.Append(FleetCsv.Cell(head[i], sep)); }
            b.Append("\r\n");
            foreach (FleetHoldDecision d in l)
            {
                string[] r = Row(d);
                for (int i = 0; i < r.Length; i++) { if (i > 0) b.Append(sep); b.Append(FleetCsv.Cell(r[i], sep)); }
                b.Append("\r\n");
            }
            return b.ToString();
        }
    }

    // The Holds tab of the Fleet page: which updates failed on the Pilot and Early rings, and the hold feed made from it.
    public sealed partial class FleetPage
    {
        readonly PageStack holdsView = new PageStack();
        Label lblHoldSummary, lblHoldSettings;
        ListView lvHolds;
        Button btnHold, btnRelease, btnPin, btnAutomatic, btnSaveFeed, btnCopyHolds;
        List<FleetHoldDecision> holdDecisions = new List<FleetHoldDecision>();
        List<FleetHoldDevice> holdDevices = new List<FleetHoldDevice>();
        FleetHoldOverrides holdOverrides;

        string HoldOverridesPath { get { return demo ? null : FleetHoldOverrides.DefaultPath; } }

        void BuildHolds()
        {
            lblHoldSummary = AdminUi.Line("", null, wraps);
            lblHoldSummary.Font = Fonts.UiSemibold;
            lblHoldSettings = AdminUi.Note("", wraps);
            Control note = AdminUi.Note(FleetHoldsView.Note, wraps);
            btnHold = AdminUi.Button("Hold", "Hold the chosen update for every PC", delegate { SetHold(FleetHoldOverride.Hold); });
            btnRelease = AdminUi.Button("Release", "Never hold the chosen update, whatever the PCs report", delegate { SetHold(FleetHoldOverride.Release); });
            btnPin = AdminUi.Button("Pin", "Keep the decision for the chosen update as it is now", delegate { SetHold(FleetHoldOverride.Pin); });
            btnAutomatic = AdminUi.Button("Automatic", "Remove your decision for the chosen update", delegate { SetHold(null); });
            btnSaveFeed = AdminUi.Primary("Save hold feed...", "Write PatchVice-holds.json to a folder or a file share", delegate { SaveHoldFeed(); });
            btnCopyHolds = AdminUi.Button("Copy as policy holds", "Copy the held updates as text for the Hold policy", delegate { CopyPolicyHolds(); });
            holdsView.Add(Parts.CardOf("Holds from failures", lblHoldSummary, lblHoldSettings, note,
                Parts.Wrap(btnHold, btnRelease, btnPin, btnAutomatic, btnSaveFeed, btnCopyHolds)));
            lvHolds = AdminUi.List("Updates and the hold decision for each", 380, 5, false,
                "Update|190", "Tried|60|r", "Failed|60|r", "Failed by ring|230", "Decision|130", "Reason|380");
            lvHolds.SelectedIndexChanged += delegate { SyncHolds(); };
            holdsView.Add(Parts.CardOf("Updates", lvHolds));
        }

        FleetHoldOverrides Overrides()
        {
            if (holdOverrides == null) holdOverrides = HoldOverridesPath == null ? new FleetHoldOverrides() : FleetHoldOverrides.Load(HoldOverridesPath);
            return holdOverrides;
        }

        FleetHoldDecision SelectedHold()
        {
            return lvHolds != null && lvHolds.SelectedItems.Count == 1 ? lvHolds.SelectedItems[0].Tag as FleetHoldDecision : null;
        }

        void FillHolds()
        {
            if (lvHolds == null) return;
            bool have = smartDevices != null;
            if (!have && signedIn && !demo && smartScripts == null) MaybeReadSmart();
            FleetHoldOptions o = demo ? new FleetHoldOptions() : FleetHoldOptions.FromPolicy();
            o.Now = SmartNow;
            holdDevices = FleetHoldRules.FromSmart(smartDevices);
            holdDecisions = have ? FleetHoldRules.Decide(holdDevices, o, Overrides().Items) : new List<FleetHoldDecision>();
            lblHoldSummary.Text = FleetHoldsView.Summary(holdDecisions, holdDevices, have);
            lblHoldSettings.Text = FleetHoldsView.Settings(o);
            string selected = SelectedHold() == null ? null : SelectedHold().Key;
            lvHolds.BeginUpdate();
            lvHolds.Items.Clear();
            foreach (FleetHoldDecision d in holdDecisions)
            {
                ListViewItem i = AdminUi.Row(d, FleetHoldsView.Row(d));
                if (d.Hold) i.ForeColor = Theme.ErrFg;
                else if (d.Failed > 0) i.ForeColor = Theme.WarnFg;
                lvHolds.Items.Add(i);
                if (selected != null && d.Key == selected) i.Selected = true;
            }
            lvHolds.EndUpdate();
            SyncHolds();
        }

        void SyncHolds()
        {
            if (btnHold == null) return;
            FleetHoldDecision d = SelectedHold();
            btnHold.Enabled = d != null && !(d.Override == FleetHoldOverride.Hold);
            btnRelease.Enabled = d != null && !(d.Override == FleetHoldOverride.Release);
            btnPin.Enabled = d != null;
            btnPin.Text = d != null && d.Override == FleetHoldOverride.Pin ? "Unpin" : "Pin";
            btnAutomatic.Enabled = d != null && d.Override != null;
            bool any = false;
            foreach (FleetHoldDecision x in holdDecisions) if (x.Hold) any = true;
            btnSaveFeed.Enabled = holdDecisions.Count > 0 || Overrides().Items.Count > 0;
            btnCopyHolds.Enabled = any;
        }

        // mode null: back to automatic. Pin on a pinned update removes the pin.
        void SetHold(string mode)
        {
            FleetHoldDecision d = SelectedHold();
            if (d == null) return;
            FleetHoldOverrides ov = Overrides();
            if (mode == null || (mode == FleetHoldOverride.Pin && d.Override == FleetHoldOverride.Pin)) ov.Remove(d.Key);
            else
            {
                FleetHoldOverride o = new FleetHoldOverride();
                o.Key = d.Key;
                o.Mode = mode;
                o.At = DateTime.UtcNow;
                if (mode == FleetHoldOverride.Pin) { o.PinnedHold = d.Hold; o.PinnedText = "Pinned: " + (d.Reason ?? ""); }
                ov.Set(o);
            }
            if (HoldOverridesPath != null)
            {
                try { ov.Save(HoldOverridesPath); }
                catch (Exception ex) { ShowFailed("Saving your hold decisions", ex); }
            }
            FillHolds();
        }

        void SaveHoldFeed()
        {
            HoldFeed feed = FleetHoldRules.ToFeed(holdDecisions, DateTime.UtcNow);
            string path;
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Filter = "Hold feed (*.json)|*.json|All files (*.*)|*.*";
                d.FileName = HoldFeed.FileName;
                d.OverwritePrompt = true;
                d.Title = "Save the hold feed to a folder or file share that the PCs can read";
                path = d.ShowDialog(FindForm()) == DialogResult.OK ? d.FileName : null;
            }
            if (path == null) return;
            try
            {
                SafeIo.WriteAtomic(path, new UTF8Encoding(false).GetBytes(feed.ToJson()));
                ShowDone("Saved " + feed.Holds.Count + (feed.Holds.Count == 1 ? " hold" : " holds") + " to " + Path.GetFileName(path) + ". Point the policy HoldFeed at it.", OpenFolderAction(path, "Show in folder"));
            }
            catch (Exception ex) { ShowFailed("Saving the hold feed", ex); }
        }

        void CopyPolicyHolds()
        {
            string text = FleetHoldRules.PolicyHoldText(holdDecisions);
            if (text.Length == 0) return;
            ShowDone(Menus.Copy(text) ? "Copied the held updates. Paste them into the policy Hold (one a line)." : "The clipboard is busy. Try again.");
        }

        // --select holds: the demo fleet with a failing update on the Pilot ring, one released and one pinned.
        void ShotHolds()
        {
            tabs.Selected = 4;
            smartScripts = DemoFleetSmart.Scripts();
            FillScriptCombo();
            smartDevices = DemoFleetHolds.Devices();
            smartReadAt = DemoFleet.Now;
            holdOverrides = DemoFleetHolds.Overrides();
            FillSmartAll();
            FillHolds();
            if (lvHolds.Items.Count > 0) lvHolds.Items[0].Selected = true;
        }
    }
}
