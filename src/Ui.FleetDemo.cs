namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Windows.Forms;

    // The Fleet page with made-up data (a screenshot run): the tenant "Vice Lab", 120 devices, two driver profiles.
    public sealed partial class FleetPage
    {
        void LoadDemo()
        {
            fleet = DemoFleet.Fleet();
            fleetTenant = DemoFleet.TenantId;
            allFromCache = true;
            // The newest BIOS is known for the first four models, so the page shows both a checked and an unchecked model.
            int n = 0;
            foreach (FleetModel m in fleet.Models)
            {
                string v = DemoFleet.Newest(m);
                if (v != null && n++ < 4) newest[ModelKey(m)] = Versions.BiosComparable(v);
            }
            ApplyMarks();
            FillAll();
            profiles = DemoFleet.Profiles();
        }

        // --select: models (default), smart (the Smart updates tab), approvals, automatic (the automatic profile), busy (a read at 340 of 1,200), signedout.
        public override void Shot(ShotRequest r)
        {
            string sel = r == null ? null : r.Select;
            if (sel == "signedout")
            {
                demo = false;
                fleet = null;
                current = null;
                FillAll();
                SyncAll();
                return;
            }
            SignInState.UseShotAccount();
            if (fleet == null) LoadDemo();
            // All models compared, but one with a note, for the second picture.
            if (sel == "compared")
            {
                foreach (FleetModel m in fleet.Models)
                {
                    string v = DemoFleet.Newest(m);
                    if (v != null) newest[ModelKey(m)] = Versions.BiosComparable(v);
                }
                ApplyMarks();
                FillAll();
            }
            if (sel == "smart") { ShotSmart(); return; }
            if (sel == "security") { ShotSecurity(); return; }
            if (sel == "holds") { ShotHolds(); return; }
            if (sel == "approvals" || sel == "automatic" || sel == "approve")
            {
                tabs.Selected = 1;
                profiles = DemoFleet.Profiles();
                FillProfiles();
                int pick = sel == "automatic" ? 1 : 0;
                if (lvProfiles.Items.Count > pick) lvProfiles.Items[pick].Selected = true;
                if (sel == "approve")
                {
                    int k = 0;
                    foreach (ListViewItem i in lvInventory.Items)
                    {
                        DriverItem d = i.Tag as DriverItem;
                        if (d != null && d.Status == DriverApprovalStatus.NeedsReview && d.Category == DriverCategory.Recommended && k++ < 3) i.Selected = true;
                    }
                }
                return;
            }
            if (sel == "busy")
            {
                ShotBusy(btnRead, FleetView.ProgressText(340, 1200), 28);
                return;
            }
            if (fleet.Models.Count > 0 && lvModels.Items.Count > 0 && lvModels.SelectedItems.Count == 0) lvModels.Items[0].Selected = true;
        }
    }
}
