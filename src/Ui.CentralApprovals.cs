namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Windows.Forms;

    // The Approvals tab: what the test PCs report about each update, and the approval list of the store.
    public sealed partial class CentralPage
    {
        readonly PageStack approvalsView = new PageStack();
        Label lblApprovalSummary, lblApprovalNote, lblApprovalProblem;
        ListView approvalList;
        Button btnApprove, btnWithdraw, btnApproveBulk, btnSaveApprovals, btnDiscardApprovals;
        TextBox txtApprovalNote;
        CheckBox chkThisVersion;
        NumericUpDown numBulk;
        Label capBulk;
        List<ApprovalRow> approvalRows = new List<ApprovalRow>();
        bool fillingApprovals;

        void BuildApprovalsTab()
        {
            lblApprovalSummary = AdminUi.Line("", null, wraps);
            lblApprovalSummary.Font = Fonts.UiSemibold;
            lblApprovalNote = AdminUi.Note("", wraps);
            lblApprovalProblem = AdminUi.Line("", "warn", wraps);
            btnApprove = AdminUi.Primary("Approve", "Approve the chosen updates", delegate { ApproveSelected(); });
            btnWithdraw = AdminUi.Button("Withdraw", "Withdraw the approval of the chosen updates", delegate { WithdrawSelected(); });
            txtApprovalNote = AdminUi.Text("Note for the approval (optional)", "", 260);
            txtApprovalNote.MaxLength = ApprovalFeed.MaxNoteLength;
            chkThisVersion = Ui.Check("This version only", true);
            chkThisVersion.AccessibleName = "Approve this version only";
            capBulk = AdminUi.Caption("Installed on at least");
            numBulk = LocalUi.Number(1, 9999, 3, 70);
            numBulk.AccessibleName = "Number of test PCs for approving all";
            btnApproveBulk = AdminUi.Button("Approve all without a failure...", "Approve all that installed on this many test PCs without a failure", delegate { ApproveBulk(); });
            btnSaveApprovals = AdminUi.Primary("Save", "Save the approval list to the store", delegate { SaveApprovals(); });
            btnDiscardApprovals = AdminUi.Button("Discard changes", "Drop the approvals that are not saved", delegate { approvals.Changes.Clear(); FillApprovalsTab(); FillHoldsTab(); });
            approvalsView.Add(Parts.CardOf("Approvals", lblApprovalSummary, lblApprovalNote, lblApprovalProblem,
                Parts.Wrap(btnApprove, btnWithdraw, AdminUi.Caption("Note"), txtApprovalNote, chkThisVersion),
                Parts.Wrap(capBulk, numBulk, btnApproveBulk),
                Parts.Wrap(btnSaveApprovals, btnDiscardApprovals)));
            approvalList = AdminUi.List("Updates and whether they are approved", 420, 9, true,
                "Update|156", "Kind|62", "Version|84", "Installed|66|r", "Failed|50|r", "Waiting|60|r", "For approval|84|r", "Since|52", "State|90", "By and note|240");
            ListKit.Compact(approvalList);
            approvalList.SelectedIndexChanged += delegate { if (!fillingApprovals) SyncApprovalsTab(); };
            approvalsView.Add(Parts.CardOf("Updates", approvalList));
        }

        public List<ApprovalRow> ApprovalRows { get { return approvalRows; } }

        ICollection<Ring> NeedApproval { get { return demo ? new Ring[] { Ring.Early, Ring.Broad } : (ICollection<Ring>)Policy.ApprovalRings; } }

        void FillApprovalsTab()
        {
            if (approvalList == null) return;
            string missing = Missing("approvals") ?? Missing("reports");
            ICollection<Ring> need = NeedApproval;
            ApprovalFeed current = approvals.Current(Me, NowUtc);
            approvalRows = missing == null && reports != null
                ? CentralApprovals.Rows(reports.Reports, current, holds.Base, need, NowUtc)
                : new List<ApprovalRow>();
            foreach (ApprovalRow r in approvalRows) r.Unsaved = approvals.IsChanged(r.Key, r.Version);

            Dictionary<string, bool> selected = new Dictionary<string, bool>();
            foreach (ApprovalRow r in SelectedApprovals()) selected[r.Key + "|" + r.Version] = true;
            fillingApprovals = true;
            approvalList.BeginUpdate();
            approvalList.Items.Clear();
            int undecided = 0, waiting = 0;
            foreach (ApprovalRow r in approvalRows)
            {
                ListViewItem i = AdminUi.Row(r, r.Title, r.Kind ?? "", r.Version ?? "", FleetView.N(r.Installed), FleetView.N(r.Failed), FleetView.N(r.Waiting), FleetView.N(r.ForApproval),
                    r.SinceUtc.HasValue ? r.SinceUtc.Value.ToLocalTime().ToString("d MMM", CultureInfo.InvariantCulture) : "", r.StateText, ByAndNote(r));
                if (r.IsHeld || r.Failed > 0) i.ForeColor = Dlg.Cur.ErrFg;
                else if (r.Approval == null && r.ForApproval > 0) i.ForeColor = Dlg.Cur.WarnFg;
                approvalList.Items.Add(i);
                if (selected.ContainsKey(r.Key + "|" + r.Version)) i.Selected = true;
                if (r.State == ApprovalRow.NotApproved) { undecided++; if (r.ForApproval > 0) waiting++; }
            }
            approvalList.EndUpdate();
            ListKit.Fit(approvalList);
            fillingApprovals = false;

            lblApprovalSummary.Text = missing ?? (approvalRows.Count == 0 ? "The reports name no updates yet."
                : FleetView.N(undecided) + (undecided == 1 ? " update is not approved" : " updates are not approved") + ", " + FleetView.N(waiting) + " of them " + (waiting == 1 ? "is" : "are") + " waited for." +
                  (approvals.Changed ? " " + FleetView.N(approvals.Changes.Count) + (approvals.Changes.Count == 1 ? " change is" : " changes are") + " not saved." : ""));
            string test = CentralApprovals.TestRings(need);
            lblApprovalNote.Text = "Installed, Failed and Waiting count the test PCs (ring " + test + "). Which rings are test PCs comes from the policy ApprovalRings on this PC (without it: Pilot), so set the same policy here as on the PCs. For approval counts the PCs of any ring that hold the update back until it is approved. An approval never makes anything install that would not install without approve first, and holds win.";
            string problem = approvals.Problem != null ? approvals.Problem + " Saving replaces the list in the store." : "";
            lblApprovalProblem.Text = problem;
            lblApprovalProblem.Visible = problem.Length > 0;
            SyncApprovalsTab();
        }

        List<ApprovalRow> SelectedApprovals()
        {
            List<ApprovalRow> l = new List<ApprovalRow>();
            if (approvalList == null) return l;
            foreach (ListViewItem i in approvalList.SelectedItems) l.Add((ApprovalRow)i.Tag);
            return l;
        }

        // Who approved and when, with the note; for a held update why it is held.
        static string ByAndNote(ApprovalRow r)
        {
            if (r.IsHeld) return r.HoldReason ?? "";
            if (r.Approval == null) return "";
            return string.IsNullOrEmpty(r.Approval.Note) ? r.ByText : r.ByText + ": " + r.Approval.Note;
        }

        void SyncApprovalsTab()
        {
            bool can = actions.ApproveAndHold && loaded && !problems.ContainsKey("approvals");
            bool approve = false, withdraw = false;
            foreach (ApprovalRow r in SelectedApprovals())
            {
                if (!r.IsHeld && r.Approval == null) approve = true;
                if (r.Approval != null) withdraw = true;
            }
            foreach (Control c in new Control[] { btnApprove, btnWithdraw, txtApprovalNote, chkThisVersion, capBulk, numBulk, btnApproveBulk, btnSaveApprovals, btnDiscardApprovals })
                c.Visible = actions.ApproveAndHold;
            btnApprove.Enabled = can && approve;
            btnWithdraw.Enabled = can && withdraw;
            btnApproveBulk.Enabled = can && approvalRows.Count > 0;
            btnSaveApprovals.Enabled = can && approvals.Changed;
            btnDiscardApprovals.Enabled = approvals.Changed;
        }

        public void SelectApproval(int index)
        {
            foreach (ListViewItem i in approvalList.Items) i.Selected = i.Index == index;
            SyncApprovalsTab();
        }

        void Approve(ApprovalRow r, bool thisVersion, string note)
        {
            ApprovalChange c = new ApprovalChange();
            c.Approve = true;
            c.Key = r.Key;
            c.Version = thisVersion ? r.Version : null;
            c.Title = r.Title;
            c.Note = note;
            approvals.Add(c);
        }

        // Puts approvals for the chosen updates on the list. Nothing is written until Save.
        public void ApproveSelected()
        {
            if (!actions.ApproveAndHold || IsBusy) return;
            string note = txtApprovalNote.Text.Trim();
            int held = 0, noVersion = 0;
            foreach (ApprovalRow r in SelectedApprovals())
            {
                if (r.IsHeld) { held++; continue; }
                // 1.5 review: without a version "This version only" would write an approval of every version.
                if (r.Approval == null && chkThisVersion.Checked && r.Version == null) { noVersion++; continue; }
                if (r.Approval == null) Approve(r, chkThisVersion.Checked, note.Length == 0 ? null : note);
            }
            txtApprovalNote.Text = "";
            FillApprovalsTab();
            if (noVersion > 0) ShowResult(ResultKind.Info, "No report says which version this is.", "It was not approved. To approve every version of it, clear \"This version only\" and choose Approve again.");
            else if (held > 0) ShowResult(ResultKind.Info, "Held updates cannot be approved.", "Release the hold on the Holds tab and save it first.");
        }

        public void WithdrawSelected()
        {
            if (!actions.ApproveAndHold || IsBusy) return;
            foreach (ApprovalRow r in SelectedApprovals())
            {
                if (r.Approval == null) continue;
                ApprovalChange c = new ApprovalChange();
                c.Key = r.Key;
                c.Version = r.Version;
                c.Title = r.Title;
                approvals.Add(c);
            }
            FillApprovalsTab();
        }

        public void ApproveBulk()
        {
            if (!actions.ApproveAndHold || IsBusy) return;
            int n = (int)numBulk.Value;
            List<ApprovalRow> l = CentralApprovals.Bulk(approvalRows, n);
            string pcs = FleetView.N(n) + (n == 1 ? " test PC" : " test PCs");
            if (l.Count == 0)
            {
                ShowResult(ResultKind.Info, "Nothing to approve.", "No update that waits for a decision installed on " + pcs + " or more without a failure.");
                return;
            }
            List<string> names = new List<string>();
            // 1.5 review: with the names of the PCs, because the number alone comes from reports that any PC can write.
            foreach (ApprovalRow r in l) names.Add(r.Title + " " + r.Version + " (installed on " + FleetView.N(r.Installed) + ": " + CentralApprovals.PcNames(r.InstalledOn, 5) + ")");
            string text = "These updates installed on " + pcs + " or more and no PC reports a failure:\n\n" + AdminUi.NameList(names, 15) + "\n\nCheck that these are your test PCs: the numbers come from what the PCs report. They are approved in these versions only. Nothing is written until you choose Save.";
            if (Ask("Approve " + FleetView.N(l.Count) + (l.Count == 1 ? " update?" : " updates?"), text, new string[] { "Approve these", "Cancel" }) != 0) return;
            string note = txtApprovalNote.Text.Trim();
            foreach (ApprovalRow r in l) Approve(r, true, note.Length == 0 ? null : note);
            txtApprovalNote.Text = "";
            FillApprovalsTab();
        }

        Dictionary<string, string> Titles()
        {
            Dictionary<string, string> t = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (ApprovalRow r in approvalRows) t[r.Key] = r.Title;
            return t;
        }

        public void SaveApprovals()
        {
            if (!actions.ApproveAndHold || !approvals.Changed || store == null || IsBusy) return;
            if (approvals.Problem != null && Ask("Replace the approval list?", approvals.Problem + " Saving replaces it with the approvals shown here.", new string[] { "Replace it", "Cancel" }) != 0) return;
            string by = Me;
            DateTime now = NowUtc;
            Dictionary<string, string> titles = Titles();
            ApprovalDraft draft = approvals;
            SaveWithConflict("the approval list",
                delegate (ICentralStore s) { draft.Save(s, by, now); return null; },
                delegate (ICentralStore s)
                {
                    ApprovalFeed before = draft.Base;
                    draft.Load(s);
                    return CentralApprovals.Differences(before, draft.Base, titles);
                },
                delegate { FillApprovalsTab(); SyncHead(); },
                "Saved the approval list. The PCs read it at their next run.", SaveApprovals);
        }

        void ShotApprovals()
        {
            foreach (ApprovalRow r in approvalRows)
                if (r.State == ApprovalRow.NotApproved && !r.IsHeld && r.Installed > 0)
                {
                    SelectApproval(approvalRows.IndexOf(r));
                    break;
                }
        }
    }
}
