namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Windows.Forms;

    // The holds from failures: the summary, the buttons for your own decisions and the list with the evidence. The Fleet page and
    // the Central page show it; they decide and save.
    internal sealed class HoldsPanel : PageStack
    {
        public readonly ListView List;
        public readonly Button Hold, Release, Pin, Automatic;
        readonly Label summary, settings;
        List<FleetHoldDecision> decisions = new List<FleetHoldDecision>();
        bool filling, allowed = true;
        // The mode: FleetHoldOverride.Hold, Release or Pin, or null for automatic.
        public event Action<FleetHoldDecision, string> Chosen;
        public event Action SelectionChanged;

        public HoldsPanel(List<Label> wraps, string note, params Control[] more)
        {
            summary = AdminUi.Line("", null, wraps);
            summary.Font = Fonts.UiSemibold;
            settings = AdminUi.Note("", wraps);
            Hold = AdminUi.Button("Hold", "Hold the chosen update for every PC", delegate { Choose(FleetHoldOverride.Hold); });
            Release = AdminUi.Button("Release", "Never hold the chosen update, whatever the PCs report", delegate { Choose(FleetHoldOverride.Release); });
            Pin = AdminUi.Button("Pin", "Keep the decision for the chosen update as it is now", delegate { Choose(FleetHoldOverride.Pin); });
            Automatic = AdminUi.Button("Automatic", "Remove your decision for the chosen update", delegate { Choose(null); });
            List<Control> row = new List<Control>(new Control[] { Hold, Release, Pin, Automatic });
            row.AddRange(more);
            Add(Parts.CardOf("Holds from failures", summary, settings, AdminUi.Note(note, wraps), Parts.Wrap(row.ToArray())));
            List = AdminUi.List("Updates and the hold decision for each", 380, 5, false,
                "Update|112", "Tried|46|r", "Failed|50|r", "Failed by ring|254", "Decision|82", "Reason|380");
            ListKit.Compact(List);
            List.SelectedIndexChanged += delegate
            {
                if (filling) return;
                Sync();
            };
            Add(Parts.CardOf("Updates", List));
        }

        public FleetHoldDecision Selected
        {
            get { return List.SelectedItems.Count == 1 ? List.SelectedItems[0].Tag as FleetHoldDecision : null; }
        }

        // False: the decisions can be read but not changed.
        public bool Allowed
        {
            get { return allowed; }
            set { allowed = value; Sync(); }
        }

        public void Show(List<FleetHoldDecision> list, string summaryText, string settingsText)
        {
            decisions = list ?? new List<FleetHoldDecision>();
            summary.Text = summaryText;
            settings.Text = settingsText;
            string selected = Selected == null ? null : Selected.Key;
            filling = true;
            List.BeginUpdate();
            List.Items.Clear();
            foreach (FleetHoldDecision d in decisions)
            {
                ListViewItem i = AdminUi.Row(d, FleetHoldsView.Row(d));
                if (d.Origin == HoldDraft.StoreOrigin) i.SubItems[4].Text = d.Origin;
                if (d.Hold) i.ForeColor = Dlg.Cur.ErrFg;
                else if (d.Failed > 0) i.ForeColor = Dlg.Cur.WarnFg;
                List.Items.Add(i);
                if (selected != null && d.Key == selected) i.Selected = true;
            }
            List.EndUpdate();
            ListKit.Fit(List);
            filling = false;
            Sync();
        }

        public void Sync()
        {
            FleetHoldDecision d = Selected;
            Hold.Enabled = allowed && d != null && !(d.Override == FleetHoldOverride.Hold);
            Release.Enabled = allowed && d != null && !(d.Override == FleetHoldOverride.Release);
            Pin.Enabled = allowed && d != null;
            Pin.Text = d != null && d.Override == FleetHoldOverride.Pin ? "Unpin" : "Pin";
            Automatic.Enabled = allowed && d != null && d.Override != null;
            if (SelectionChanged != null) SelectionChanged();
        }

        // Pin on a pinned update removes the pin.
        void Choose(string mode)
        {
            FleetHoldDecision d = Selected;
            if (d == null || !allowed) return;
            if (mode == FleetHoldOverride.Pin && d.Override == FleetHoldOverride.Pin) mode = null;
            if (Chosen != null) Chosen(d, mode);
        }
    }
}
