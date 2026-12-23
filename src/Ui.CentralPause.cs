namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Windows.Forms;

    // What the pause dialog asks for. Until is local time.
    public sealed class PauseRequest
    {
        public List<Ring> Rings = new List<Ring> { Ring.Pilot, Ring.Early, Ring.Broad };
        public string Reason = "";
        public DateTime? Until;
    }

    // "Pause everything": the button in the head card and the warning bar above the tabs.
    public sealed partial class CentralPage
    {
        FlatPauseParts pauseParts;

        sealed class FlatPauseParts
        {
            public Button Open;
            public NoticeBar Bar;
            public MeasuredHost Host;
        }

        // The page stack sizes its rows by the preferred size; a notice bar says its height by Measure.
        sealed class MeasuredHost : Panel
        {
            readonly NoticeBar bar;
            public MeasuredHost(NoticeBar bar)
            {
                this.bar = bar;
                bar.Dock = DockStyle.Fill;
                Controls.Add(bar);
                Height = bar.Measure(Width);
            }

            public void Fit()
            {
                int h = bar.Measure(Math.Max(Width, Dpi.S(300)));
                if (h != Height) Height = h;
            }

            public override Size GetPreferredSize(Size proposed)
            {
                int w = proposed.Width > 1 && proposed.Width < 100000 ? proposed.Width : Math.Max(Width, Dpi.S(300));
                return new Size(w, bar.Measure(w));
            }

            protected override void OnResize(EventArgs e)
            {
                base.OnResize(e);
                Fit();
            }
        }

        // The dialog; tests answer it without a window.
        public Func<PauseRequest> AskPause;

        Control BuildPauseButton()
        {
            pauseParts = new FlatPauseParts();
            pauseParts.Open = AdminUi.Button("Pause all updates...", "Stop Smart updates on the PCs until you resume", delegate { PauseUpdates(); });
            pauseParts.Open.Visible = false;
            if (AskPause == null) AskPause = delegate { return PauseDialog(); };
            return pauseParts.Open;
        }

        Control BuildPauseBar()
        {
            pauseParts.Bar = new NoticeBar("", Chips.Bad, Glyph.Stop, "Resume...", delegate { ResumeUpdates(); });
            pauseParts.Host = new MeasuredHost(pauseParts.Bar);
            pauseParts.Host.Visible = false;
            return pauseParts.Host;
        }

        // The pause of the store that has not ended, or null.
        public HoldPause StorePause
        {
            get { return store == null || !loaded ? null : HoldPause.At(holds.Base.Pause, NowUtc); }
        }

        public string PauseBarText { get; private set; }
        public bool CanPause { get { return store != null && loaded && actions.ApproveAndHold && !problems.ContainsKey("holds"); } }

        void SyncPause()
        {
            if (pauseParts == null || pauseParts.Bar == null) return;
            HoldPause p = StorePause;
            bool unreadable = store != null && loaded && p == null && holds.PauseUnreadable;
            // 1.6 review: a pause in a file that PCs refuse reaches nobody new.
            PauseBarText = p != null && holds.Problem != null ? CentralPause.Sentence(p, Now) + " But the hold list in the store is not valid: PCs do not read it and keep the last list they could read. Change the pause to write the list again."
                : p != null ? CentralPause.Sentence(p, Now) + " " + CentralPause.ReachText(CentralPause.Reach(reports == null ? null : reports.Reports, p))
                : unreadable ? "The hold list in the store has a pause that cannot be read. PCs keep the last list they could read." : null;
            pauseParts.Bar.Message = PauseBarText;
            pauseParts.Host.Visible = PauseBarText != null;
            if (pauseParts.Bar.Button != null)
            {
                pauseParts.Bar.Button.Visible = CanPause && p != null;
                pauseParts.Bar.Button.Enabled = !IsBusy;
            }
            pauseParts.Open.Visible = CanPause;
            pauseParts.Open.Enabled = !IsBusy;
            pauseParts.Open.Text = p != null ? "Change the pause..." : "Pause all updates...";
            pauseParts.Host.Fit();
            if (pauseParts.Host.Parent != null) pauseParts.Host.Parent.PerformLayout();
        }

        public void PauseUpdates()
        {
            if (!CanPause || IsBusy) return;
            PauseRequest r = AskPause();
            if (r == null || r.Rings.Count == 0) return;
            DateTime now = NowUtc;
            DateTime? until = r.Until.HasValue ? (DateTime?)r.Until.Value.ToUniversalTime() : null;
            SavePause(CentralPause.Make(r.Rings, r.Reason, Me, until, now));
        }

        public void ResumeUpdates()
        {
            if (!CanPause || IsBusy || StorePause == null) return;
            if (Ask("Resume updates?", CentralPause.Sentence(StorePause, Now) + "\n\nPCs install again from their next Smart updates run. A restart that waits gets a new deadline first.",
                new string[] { "Resume", "Cancel" }) != 0) return;
            SavePause(null);
        }

        // Saved at once. pause null: the pause ends.
        void SavePause(HoldPause pause)
        {
            if (!CanPause || IsBusy) return;
            HoldDraft draft = holds;
            if (draft.Problem != null && Ask("The hold list cannot be read", draft.Problem + " Saving replaces the file in the store. " + draft.ReplaceText, // 1.6 review
                new string[] { "Replace it", "Cancel" }) != 0) return;
            DateTime now = NowUtc;
            SaveWithConflict("the pause",
                delegate (ICentralStore s) { CentralPause.Save(s, draft, pause, now); return null; },
                delegate (ICentralStore s)
                {
                    HoldFeed before = draft.Base;
                    draft.Load(s);
                    return HoldDraft.Differences(before, draft.Base);
                },
                delegate { FillHoldsTab(); FillApprovalsTab(); SyncHead(); },
                pause == null ? "Updates are resumed. PCs install again from their next run." : "Updates are paused. Each PC stops at its next run.",
                // After a conflict a resume asks again: the other person may just have set a new pause.
                delegate { if (pause == null) ResumeUpdates(); else SavePause(pause); });
        }

        PauseRequest PauseDialog()
        {
            using (Form f = Dlg.Make("Pause all updates"))
            {
                FieldGrid g = new FieldGrid();
                Label what = new Label();
                what.Text = CentralPause.What;
                what.AutoSize = true;
                what.MaximumSize = new Size(Dpi.S(440), 0);
                what.Margin = new Padding(0, 0, 0, 12);
                g.Full(what);
                HoldPause had = StorePause;
                List<CheckBox> rings = new List<CheckBox>();
                foreach (Ring ring in new Ring[] { Ring.Pilot, Ring.Early, Ring.Broad })
                {
                    CheckBox c = new CheckBox();
                    c.Text = ring + " ring";
                    c.AutoSize = true;
                    c.Tag = ring;
                    c.Checked = had == null || had.Covers(ring);
                    rings.Add(c);
                }
                g.Full(Ui.Row(rings.ToArray()));
                TextBox reason = g.Add("Reason", Ui.Text(had == null ? "" : had.Reason));
                reason.MaxLength = HoldFeed.MaxReasonLength;
                reason.AccessibleName = "Reason, shown to the people whose PCs are paused";
                CheckBox ends = new CheckBox();
                ends.Text = "End the pause by itself at";
                ends.AutoSize = true;
                ends.Checked = had != null && had.Until.HasValue;
                DateTimePicker until = new DateTimePicker();
                until.Format = DateTimePickerFormat.Custom;
                until.CustomFormat = "yyyy-MM-dd HH:mm";
                until.Width = Dpi.S(160);
                until.AccessibleName = "When the pause ends";
                until.Value = had != null && had.Until.HasValue ? had.Until.Value.ToLocalTime() : DateTime.Today.AddDays(3).AddHours(8);
                until.Enabled = ends.Checked;
                ends.CheckedChanged += delegate { until.Enabled = ends.Checked; };
                g.Full(Ui.Row(ends, until));
                PauseRequest result = null;
                Button ok = Ui.Primary("Pause updates", delegate
                {
                    PauseRequest r = new PauseRequest();
                    r.Rings.Clear();
                    foreach (CheckBox c in rings) if (c.Checked) r.Rings.Add((Ring)c.Tag);
                    if (r.Rings.Count == 0) { Ask("Choose a ring", "Tick at least one ring.", new string[] { "OK" }); return; }
                    r.Reason = reason.Text.Trim();
                    if (ends.Checked)
                    {
                        if (until.Value <= DateTime.Now) { Ask("The end has passed", "Choose a time later than now.", new string[] { "OK" }); return; }
                        r.Until = until.Value;
                    }
                    result = r;
                    f.DialogResult = DialogResult.OK;
                });
                Button cancel = Ui.Button("Cancel", delegate { f.DialogResult = DialogResult.Cancel; });
                f.CancelButton = cancel;
                g.Full(Ui.Row(ok, cancel));
                Dlg.Fit(f, g, 460);
                return f.ShowDialog(FindForm()) == DialogResult.OK ? result : null;
            }
        }

        // --page central --select paused: the demo store with a pause, and reports that partly confirmed it.
        void ShotPause()
        {
            HoldPause p = CentralPause.Make(null, "A Wi-Fi driver breaks docking", "alex@example.onmicrosoft.com", NowUtc.AddDays(5), NowUtc.AddHours(-3));
            CentralPause.Save(store, holds, p, NowUtc.AddHours(-3));
            int n = 0;
            if (reports != null)
                foreach (FleetReport r in reports.Reports)
                {
                    n++;
                    r.HoldFeed = n % 13 != 0;
                    r.Paused = r.HoldFeed == true && n % 4 != 0;
                    if (r.Paused == true) { r.Written = NowUtc.AddHours(-1); r.PausedSince = p.Since; }
                }
            SyncHead();
        }
    }
}
