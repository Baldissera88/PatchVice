namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Windows.Forms;

    // The Holds tab: the decisions of the Fleet Holds tab, made from the reports of the store and saved to the store.
    public sealed partial class CentralPage
    {
        public const string HoldNote = "An update that fails on the Pilot and Early PCs is held for everyone. PatchVice counts, for each update, the PCs that installed or tried it in the last 14 days and the PCs where it failed. The PCs read the holds from the store (policy HoldFeed), and a hold only ever stops an install. Nothing is written until you choose Save to the store. Release is your own decision and is kept on this PC: when another administrator saves, the evidence can hold the update again.";

        HoldsPanel holdsView;
        Button btnSaveHolds, btnDiscardHolds;
        List<FleetHoldDecision> holdDecisions = new List<FleetHoldDecision>();
        FleetHoldOverrides localHolds;

        string LocalHoldsPath { get { return demo ? null : FleetHoldOverrides.DefaultPath; } }

        FleetHoldOverrides LocalHolds()
        {
            if (localHolds == null) localHolds = LocalHoldsPath == null ? new FleetHoldOverrides() : FleetHoldOverrides.Load(LocalHoldsPath);
            return localHolds;
        }

        void BuildHoldsTab()
        {
            btnSaveHolds = AdminUi.Primary("Save to the store", "Write PatchVice-holds.json to the central store", delegate { SaveHolds(); });
            btnDiscardHolds = AdminUi.Button("Discard changes", "Drop the hold decisions that are not saved", delegate { holds.Changes.Clear(); FillHoldsTab(); });
            holdsView = new HoldsPanel(wraps, HoldNote, btnSaveHolds, btnDiscardHolds);
            holdsView.Chosen += ChooseHold;
            holdsView.SelectionChanged += SyncHoldsTab;
        }

        public List<FleetHoldDecision> HoldDecisions { get { return holdDecisions; } }

        void FillHoldsTab()
        {
            if (holdsView == null) return;
            string missing = Missing("holds") ?? Missing("reports");
            FleetHoldOptions o = demo ? new FleetHoldOptions() : FleetHoldOptions.FromPolicy();
            o.Now = Now;
            List<FleetHoldDevice> devices = FleetHoldRules.FromSmart(reports == null ? null : reports.Devices());
            holdDecisions = missing == null ? holds.Decide(devices, o, LocalHolds()) : new List<FleetHoldDecision>();
            string summary = missing ?? FleetHoldsView.Summary(holdDecisions, devices, reports != null);
            if (missing == null && holds.Changed) summary += " " + FleetView.N(holds.Changes.Count) + (holds.Changes.Count == 1 ? " change is" : " changes are") + " not saved.";
            if (missing == null && holds.Problem != null) summary += " " + holds.Problem + " Saving replaces it.";
            holdsView.Show(holdDecisions, summary, FleetHoldsView.Settings(o));
            holdsView.Allowed = actions.ApproveAndHold && missing == null;
        }

        void SyncHoldsTab()
        {
            if (btnSaveHolds == null) return;
            bool can = actions.ApproveAndHold && loaded && !problems.ContainsKey("holds") && !problems.ContainsKey("reports");
            foreach (Control c in new Control[] { holdsView.Hold, holdsView.Release, holdsView.Pin, holdsView.Automatic, btnSaveHolds, btnDiscardHolds })
                c.Visible = actions.ApproveAndHold;
            btnSaveHolds.Enabled = can;
            btnDiscardHolds.Enabled = holds.Changed;
        }

        void ChooseHold(FleetHoldDecision d, string mode)
        {
            if (!actions.ApproveAndHold || IsBusy) return;
            holds.Set(d, mode, DateTime.UtcNow);
            FillHoldsTab();
        }

        public void SaveHolds()
        {
            if (!actions.ApproveAndHold || store == null || IsBusy || !loaded) return;
            DateTime now = NowUtc;
            List<string> removed = holds.Removed(holdDecisions, now);
            if (removed.Count > 0 && Ask("Take away " + FleetView.N(removed.Count) + (removed.Count == 1 ? " hold?" : " holds?"),
                "Saving takes these holds out of the store. The PCs may then install the updates:\n\n" + AdminUi.NameList(removed, 12),
                new string[] { "Save", "Cancel" }) != 0) return;
            HoldDraft draft = holds;
            FleetHoldOverrides local = LocalHolds();
            string path = LocalHoldsPath;
            SaveWithConflict("the holds",
                delegate (ICentralStore s)
                {
                    // The decisions of the page as they are now: after a conflict they are made again from what was read.
                    draft.Save(s, holdDecisions, local, now);
                    if (path != null)
                    {
                        try { local.Save(path); }
                        catch (Exception ex) { SafeLog("The holds were saved, but your own decisions could not be kept on this PC: " + ex.Message); }
                    }
                    return null;
                },
                delegate (ICentralStore s)
                {
                    HoldFeed before = draft.Base;
                    draft.Load(s);
                    return HoldDraft.Differences(before, draft.Base);
                },
                // The decisions are made again from what was read, so a second save writes the new ones.
                delegate { FillHoldsTab(); FillApprovalsTab(); SyncHead(); },
                "Saved the holds. The PCs read them at their next run.", SaveHolds);
        }

        void ShotHolds()
        {
            if (holdsView.List.Items.Count > 0) holdsView.List.Items[0].Selected = true;
        }
    }
}
