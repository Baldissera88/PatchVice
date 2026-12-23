namespace PatchVice
{
    // 1.5 (E): the card on Smart updates rollout that puts the ring settings in Intune, and its two dialogs.

    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Drawing;
    using System.Windows.Forms;

    public sealed partial class PackagesPage
    {
        void BuildRingPolicy()
        {
            Button publish = AdminUi.Primary("Publish to Intune...", "Publish the ring settings to Intune", delegate { StartRingPublish(); });
            Button assign = AdminUi.Button("Assign to a group...", "Assign a ring profile to a group", delegate { StartRingAssign(); });
            FieldGrid g = Parts.Grid();
            g.Full(new SignInStrip());
            g.Note("Makes one Intune configuration profile per ring with the recommended settings of that ring, without importing files by hand. You see what will be created or changed before anything is sent. Nothing is assigned until you assign it.");
            g.Full(Parts.Wrap(publish, assign));
            smartRolloutView.Add(new Card("Ring settings as Intune policy", g));
        }

        // A publisher for the signed-in account, or null when nothing can be done; the banner then says why.
        IntunePolicyPublisher RingPublisher(IJob job)
        {
            IAdminGraph g = demo ? null : AdminGraphClient.ForSignedInAccount(job.Log);
            return new IntunePolicyPublisher(g, Policy.ReadOnly, demo, null);
        }

        bool CanUseRingPolicy()
        {
            if (IsBusy) return false;
            if (demo) return true;
            if (SignInConfig.Disabled) { ShowResult(ResultKind.Info, "Signing in to Intune is turned off by your administrator.", ""); return false; }
            if (!SignInState.SignedIn) { ShowResult(ResultKind.Info, "Sign in first.", "Use Sign in on the card Ring settings as Intune policy."); return false; }
            return true;
        }

        // Runs a job against Intune and turns a refusal into the banner.
        void RunRing(string what, Action<IJob> work, Action done)
        {
            string problem = null;
            RunPkg(what, delegate (IJob job)
            {
                try { work(job); }
                catch (IntunePolicyException ex) { problem = ex.Message; }
            }, delegate
            {
                if (problem != null) { ShowRingProblem(BusyHints.Failed(what), problem); return; }
                done();
            });
        }

        void ShowRingProblem(string headline, string problem)
        {
            // The permission is part of the sign-in unless the administrator turned it off.
            if (problem == IntunePolicyPublisher.Refused && !SignInConfig.AdminWanted)
                problem += " Turn on \"Ask for the Fleet and driver approval permissions when I sign in\" in Settings, then sign out and in again.";
            ShowResult(ResultKind.Failed, headline, problem);
            Log("Error: " + problem);
        }

        ResultAction OpenPortalAction()
        {
            return new ResultAction("Open the profiles in Intune", Glyph.None, delegate
            {
                try { Process.Start(IntunePolicyPublisher.PortalUrl); }
                catch (Exception) { ShowResult(ResultKind.Info, "The browser could not be opened.", IntunePolicyPublisher.PortalUrl); }
            });
        }

        void StartRingPublish()
        {
            if (!CanUseRingPolicy()) return;
            PolicyPlan plan = null;
            IntunePolicyPublisher publisher = null;
            RunRing("Reading the profiles in Intune", delegate (IJob job)
            {
                publisher = RingPublisher(job);
                plan = publisher.Plan(job.Cancel);
            }, delegate
            {
                if (plan == null) return;
                string locked = publisher.Locked();
                if (!RingPreview.Show(FindForm(), plan, locked)) return;
                string tenant = Account.Current == null ? null : Account.Current.Upn;
                string question = "Create " + plan.Count(PolicyAction.Create) + " and change " + plan.Count(PolicyAction.Update) + " profiles in Intune"
                    + (string.IsNullOrEmpty(tenant) ? "" : " as " + tenant) + "?\r\n\r\nA changed profile reaches the PCs it is already assigned to.";
                if (Dlg.Choose(FindForm(), "Publish to Intune", question, "Publish", "Cancel") != 0) return;
                RunRingPublish(plan);
            });
        }

        void RunRingPublish(PolicyPlan plan)
        {
            PolicyPublishResult res = null;
            RunRing("Publishing the ring settings", delegate (IJob job)
            {
                res = RingPublisher(job).Publish(plan, job.Cancel);
                foreach (string line in res.Lines) job.Log(line);
            }, delegate
            {
                if (res == null) return;
                string lines = string.Join(" ", res.Lines.ToArray());
                if (res.Ok) ShowDone("Profiles in the Intune admin center, under Devices, Configuration.", lines, OpenPortalAction());
                else ShowRingProblem("Not all ring settings were published.", (lines.Length == 0 ? "" : lines + " ") + res.Problem);
            });
        }

        void StartRingAssign()
        {
            if (!CanUseRingPolicy()) return;
            List<RingProfile> found = null;
            IntunePolicyPublisher finder = null;
            RunRing("Reading the profiles in Intune", delegate (IJob job)
            {
                finder = RingPublisher(job);
                found = finder.ListProfiles(job.Cancel);
            }, delegate
            {
                if (found == null) return;
                if (found.Count == 0) { ShowResult(ResultKind.Info, "There is no PatchVice profile to assign.", demo ? "This is the demo." : "Choose Publish to Intune first."); return; }
                RingProfile profile;
                GroupInfo group;
                if (!RingAssignForm.Pick(FindForm(), found, delegate (string text) { return finder.FindGroups(text, System.Threading.CancellationToken.None); }, out profile, out group)) return;
                ConfirmRingAssign(profile, group);
            });
        }

        void ConfirmRingAssign(RingProfile profile, GroupInfo group)
        {
            AssignPlan a = null;
            RunRing("Reading the assignments", delegate (IJob job) { a = RingPublisher(job).PlanAssign(profile, group.Id, group.DisplayName, job.Cancel); }, delegate
            {
                if (a == null) return;
                // 1.5 review: the object ID is shown, because two groups can have one name.
                string question = "Assign \"" + a.Profile.Name + "\" to the group \"" + a.GroupName + "\"?\r\nObject ID of the group: " + a.GroupId + "\r\n\r\n"
                    + (a.GroupChecked ? "" : "PatchVice may not look up groups, so it could not check that this ID is a group.\r\n\r\n")
                    + "The profile has no assignments now. To add a second group later, do it in Intune: PatchVice does not change assignments that are there.\r\n\r\n"
                    + "Keep each PC in the group of one ring only.";
                if (Dlg.Choose(FindForm(), "Assign to a group", question, "Assign", "Cancel") != 0) return;
                string problem = null;
                RunRing("Assigning the profile", delegate (IJob job) { problem = RingPublisher(job).Assign(a, job.Cancel); }, delegate
                {
                    if (problem == null) ShowDone(a.Profile.Name + " is assigned to " + a.GroupName + ".", OpenPortalAction());
                    else ShowRingProblem("The profile was not assigned.", problem);
                });
            });
        }
    }

    // What will be created or changed, before anything is sent.
    internal static class RingPreview
    {
        // True when the administrator chooses to go on.
        public static bool Show(IWin32Window owner, PolicyPlan plan, string locked)
        {
            using (Form f = Dlg.Make("Publish to Intune"))
            {
                FieldGrid g = new FieldGrid();
                TextBox t = new TextBox();
                t.Multiline = true;
                t.ReadOnly = true;
                t.ScrollBars = ScrollBars.Vertical;
                t.Size = new Size(Dpi.S(620), Dpi.S(360));
                t.Text = string.Join("\r\n", plan.Lines().ToArray());
                t.AccessibleName = "What will be created or changed";
                g.Full(t);
                Label note = new Label();
                note.AutoSize = true;
                note.MaximumSize = new Size(Dpi.S(620), 0);
                note.Text = locked ?? (!plan.HasChanges ? "There is nothing to change."
                    : "Do not set the same PatchVice settings for a PC with another profile or with Group Policy as well.");
                g.Full(note);
                bool go = false;
                Button ok = Ui.Primary("Continue...", delegate { go = true; f.DialogResult = DialogResult.OK; });
                ok.AccessibleName = "Continue to the question before publishing";
                ok.Enabled = locked == null && plan.HasChanges;
                Button cancel = Ui.Button("Close", delegate { f.DialogResult = DialogResult.Cancel; });
                f.AcceptButton = ok.Enabled ? ok : cancel;
                f.CancelButton = cancel;
                g.Full(Ui.Row(ok, cancel));
                Dlg.Fit(f, g, 640);
                t.Select(0, 0);
                f.ShowDialog(owner);
                return go;
            }
        }
    }

    // The profile and the group of an assignment. The group is found by the start of its name.
    internal static class RingAssignForm
    {
        public static bool Pick(IWin32Window owner, List<RingProfile> profiles, Func<string, List<GroupInfo>> find, out RingProfile profile, out GroupInfo group)
        {
            profile = null;
            group = null;
            using (Form f = Dlg.Make("Assign to a group"))
            {
                FieldGrid g = new FieldGrid();
                ComboBox cmb = new ComboBox();
                cmb.DropDownStyle = ComboBoxStyle.DropDownList;
                cmb.Width = Dpi.S(360);
                cmb.AccessibleName = "The ring profile to assign";
                foreach (RingProfile p in profiles) cmb.Items.Add(p);
                cmb.SelectedIndex = 0;
                TextBox name = new TextBox();
                name.Width = Dpi.S(280);
                name.AccessibleName = "The start of the group name, or the object ID of the group";
                ListBox list = new ListBox();
                list.Size = new Size(Dpi.S(440), Dpi.S(180));
                list.AccessibleName = "Groups found";
                // 1.5 review: name and object ID, so that two groups of one name can be told apart.
                list.FormattingEnabled = true;
                list.Format += delegate (object o, ListControlConvertEventArgs e)
                {
                    GroupInfo x = e.ListItem as GroupInfo;
                    if (x != null) e.Value = x.DisplayName == x.Id ? x.Id : x.DisplayName + "  (" + x.Id + ")";
                };
                Label status = new Label();
                status.AutoSize = true;
                status.MaximumSize = new Size(Dpi.S(440), 0);
                status.Text = "Type the start of the group name and choose Find, or paste the object ID of the group.";
                Button search = null;
                search = Ui.Button("Find", delegate
                {
                    string text = name.Text.Trim();
                    list.Items.Clear();
                    if (text.Length == 0) return;
                    if (Guids.IsGuid(text))
                    {
                        GroupInfo pasted = new GroupInfo();
                        pasted.Id = Guids.Clean(text);
                        pasted.DisplayName = pasted.Id;
                        list.Items.Add(pasted);
                        list.SelectedIndex = 0;
                        return;
                    }
                    search.Enabled = false;
                    status.Text = "Searching...";
                    Dlg.Work(f, delegate { return find(text); }, delegate (List<GroupInfo> groups)
                    {
                        search.Enabled = true;
                        foreach (GroupInfo x in groups) list.Items.Add(x);
                        status.Text = groups.Count == 0 ? "No group name starts with that." : groups.Count == 1 ? "1 group." : groups.Count + " groups.";
                        if (groups.Count > 0) list.SelectedIndex = 0;
                    }, delegate (Exception ex)
                    {
                        search.Enabled = true;
                        status.Text = ex is IntunePolicyException ? ex.Message : AdminGraphException.Explain(ex);
                    });
                });
                search.AccessibleName = "Find groups by name";
                Button ok = Ui.Primary("Next...", delegate { if (list.SelectedItem != null) f.DialogResult = DialogResult.OK; });
                ok.AccessibleName = "Continue to the question before assigning";
                ok.Enabled = false;
                list.SelectedIndexChanged += delegate { ok.Enabled = list.SelectedItem != null; };
                name.Enter += delegate { f.AcceptButton = (IButtonControl)search; };
                list.Enter += delegate { f.AcceptButton = ok; };
                Button cancel = Ui.Button("Cancel", delegate { f.DialogResult = DialogResult.Cancel; });
                f.CancelButton = cancel;
                g.Add("Profile", cmb);
                g.Add("Group", Ui.Row(name, search));
                g.Full(list);
                g.Full(status);
                g.Full(Ui.Row(ok, cancel));
                Dlg.Fit(f, g, 560);
                if (f.ShowDialog(owner) != DialogResult.OK || list.SelectedItem == null) return false;
                profile = (RingProfile)cmb.SelectedItem;
                group = (GroupInfo)list.SelectedItem;
                return true;
            }
        }
    }
}
