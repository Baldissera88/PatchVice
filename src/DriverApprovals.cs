namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Threading;

    public enum DriverApprovalStatus { Unknown, NeedsReview, Approved, Declined, Suspended }

    public enum DriverCategory { Other, Recommended, PreviouslyApproved }

    public enum DriverAction { Approve, Decline, Suspend }

    // One Windows Update for Business driver and firmware profile (beta deviceManagement/windowsDriverUpdateProfiles).
    public sealed class DriverProfile
    {
        public string Id;
        public string Name;
        public string Description;
        // True for "manual": a person approves each driver. False for "automatic".
        public bool Manual;
        public string ApprovalType;
        public int DeviceReporting;
        public int NewUpdates;
        public int DeferralDays;
        public DateTime? LastSync;
        // Plain words, for example "Synced 12 Mar 2026" or "Not synced yet".
        public string SyncText;
        public string SyncState;
        public string ApprovalText { get { return Manual ? "You approve each driver" : "Approved automatically"; } }
    }

    public sealed class DriverItem
    {
        public string Id;
        public string Name;
        public string Version;
        public string Manufacturer;
        public DateTime? ReleaseDate;
        public string DriverClass;
        public int DeviceCount;
        public DriverApprovalStatus Status;
        public DriverCategory Category;
        public DateTime? DeployDate;
        public string StatusText { get { return DriverApprovals.StatusName(Status); } }
        public string CategoryText { get { return DriverApprovals.CategoryName(Category); } }
    }

    // The result of one action call.
    public sealed class DriverActionResult
    {
        public bool Ok;
        // Plain words for the person.
        public string Message;
        // Drivers sent, and drivers left out with the reason.
        public List<string> Sent = new List<string>();
        public List<string> Skipped = new List<string>();
    }

    public static class DriverApprovals
    {
        // The most driver ids sent in one call.
        public const int ChunkSize = 50;

        const string Base = "beta/deviceManagement/windowsDriverUpdateProfiles";

        public static string StatusName(DriverApprovalStatus s)
        {
            switch (s)
            {
                case DriverApprovalStatus.NeedsReview: return "Needs review";
                case DriverApprovalStatus.Approved: return "Approved";
                case DriverApprovalStatus.Declined: return "Declined";
                case DriverApprovalStatus.Suspended: return "Paused";
                default: return "Unknown";
            }
        }

        public static string CategoryName(DriverCategory c)
        {
            switch (c)
            {
                case DriverCategory.Recommended: return "Recommended";
                case DriverCategory.PreviouslyApproved: return "Approved before";
                default: return "Other";
            }
        }

        public static string ActionName(DriverAction a)
        {
            switch (a)
            {
                case DriverAction.Approve: return "approve";
                case DriverAction.Decline: return "decline";
                default: return "suspend";
            }
        }

        static string ActionVerb(DriverAction a)
        {
            switch (a)
            {
                case DriverAction.Approve: return "Approved";
                case DriverAction.Decline: return "Declined";
                default: return "Paused";
            }
        }

        public static DriverApprovalStatus ParseStatus(string s)
        {
            switch ((s ?? "").Trim().ToLowerInvariant())
            {
                case "needsreview": return DriverApprovalStatus.NeedsReview;
                case "approved": return DriverApprovalStatus.Approved;
                case "declined": return DriverApprovalStatus.Declined;
                case "suspended": return DriverApprovalStatus.Suspended;
                default: return DriverApprovalStatus.Unknown;
            }
        }

        public static DriverCategory ParseCategory(string s)
        {
            switch ((s ?? "").Trim().ToLowerInvariant())
            {
                case "recommended": return DriverCategory.Recommended;
                case "previouslyapproved": return DriverCategory.PreviouslyApproved;
                default: return DriverCategory.Other;
            }
        }

        // ---------- read ----------

        public static List<DriverProfile> ListProfiles(IAdminGraph g, CancellationToken c, Action<int> sleep)
        {
            AdminGraphSession s = new AdminGraphSession(g, sleep);
            List<DriverProfile> l = new List<DriverProfile>();
            foreach (Dictionary<string, object> d in s.GetAll(Base, c, 0))
            {
                DriverProfile p = ParseProfile(d);
                if (p != null) l.Add(p);
            }
            l.Sort(delegate (DriverProfile a, DriverProfile b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
            return l;
        }

        public static DriverProfile ParseProfile(Dictionary<string, object> d)
        {
            string id = AdminJson.Str(d, "id");
            if (string.IsNullOrEmpty(id)) return null;
            DriverProfile p = new DriverProfile();
            p.Id = id;
            p.Name = AdminJson.Str(d, "displayName") ?? id;
            p.Description = AdminJson.Str(d, "description");
            p.ApprovalType = AdminJson.Str(d, "approvalType");
            p.Manual = !string.Equals(p.ApprovalType, "automatic", StringComparison.OrdinalIgnoreCase);
            p.DeviceReporting = (int)(AdminJson.Int(d, "deviceReporting") ?? 0);
            p.NewUpdates = (int)(AdminJson.Int(d, "newUpdates") ?? 0);
            p.DeferralDays = (int)(AdminJson.Int(d, "deploymentDeferralInDays") ?? 0);
            Dictionary<string, object> inv = AdminJson.Obj(AdminJson.Get(d, "inventorySyncStatus"));
            if (inv != null)
            {
                p.LastSync = AdminJson.Date(inv, "lastSuccessfulSyncDateTime");
                p.SyncState = AdminJson.Str(inv, "driverInventorySyncState");
            }
            if (p.LastSync.HasValue) p.SyncText = "Synced " + p.LastSync.Value.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
            else if (string.Equals(p.SyncState, "failed", StringComparison.OrdinalIgnoreCase)) p.SyncText = "The last sync failed";
            else if (string.Equals(p.SyncState, "pending", StringComparison.OrdinalIgnoreCase)) p.SyncText = "Sync is running";
            else p.SyncText = "Not synced yet";
            return p;
        }

        public static List<DriverItem> ListInventory(IAdminGraph g, string profileId, CancellationToken c, Action<int> sleep)
        {
            CheckId(profileId);
            AdminGraphSession s = new AdminGraphSession(g, sleep);
            List<DriverItem> l = new List<DriverItem>();
            foreach (Dictionary<string, object> d in s.GetAll(Base + "/" + profileId + "/driverInventories?$top=200", c, 0))
            {
                DriverItem x = ParseItem(d);
                if (x != null) l.Add(x);
            }
            // Needs review first, then the newest.
            l.Sort(delegate (DriverItem a, DriverItem b)
            {
                int ra = a.Status == DriverApprovalStatus.NeedsReview ? 0 : 1, rb = b.Status == DriverApprovalStatus.NeedsReview ? 0 : 1;
                if (ra != rb) return ra.CompareTo(rb);
                int ca = (int)a.Category, cb = (int)b.Category;
                if (ca != cb) return cb.CompareTo(ca);
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            return l;
        }

        public static DriverItem ParseItem(Dictionary<string, object> d)
        {
            string id = AdminJson.Str(d, "id");
            if (string.IsNullOrEmpty(id)) return null;
            DriverItem x = new DriverItem();
            x.Id = id;
            x.Name = AdminJson.Str(d, "name") ?? id;
            x.Version = AdminJson.Str(d, "version");
            x.Manufacturer = AdminJson.Str(d, "manufacturer");
            x.ReleaseDate = AdminJson.Date(d, "releaseDateTime");
            x.DriverClass = AdminJson.Str(d, "driverClass");
            x.DeviceCount = (int)(AdminJson.Int(d, "applicableDeviceCount") ?? 0);
            x.Status = ParseStatus(AdminJson.Str(d, "approvalStatus"));
            x.Category = ParseCategory(AdminJson.Str(d, "category"));
            x.DeployDate = AdminJson.Date(d, "deployDateTime");
            return x;
        }

        // ---------- actions ----------

        // Null when the action may be sent for this profile, else the reason in plain words.
        public static string CheckAllowed(DriverProfile p, DriverAction a)
        {
            if (p == null) return "Choose a driver profile first.";
            if (a == DriverAction.Approve && !p.Manual)
                return "\"" + p.Name + "\" approves drivers by itself, after " + p.DeferralDays + " days. You can pause or decline a driver, but not approve it here. To approve by hand, use a profile set to manual approval.";
            return null;
        }

        // The drivers an action applies to and the ones to leave out (for example approving a driver that is already approved).
        public static List<DriverItem> Plan(DriverAction a, IList<DriverItem> selected, List<string> skipped)
        {
            List<DriverItem> send = new List<DriverItem>();
            if (selected == null) return send;
            foreach (DriverItem x in selected)
            {
                string why = null;
                switch (a)
                {
                    case DriverAction.Approve:
                        if (x.Status == DriverApprovalStatus.Approved) why = "is already approved";
                        break;
                    case DriverAction.Decline:
                        if (x.Status == DriverApprovalStatus.Declined) why = "is already declined";
                        break;
                    case DriverAction.Suspend:
                        if (x.Status == DriverApprovalStatus.Suspended) why = "is already paused";
                        else if (x.Status != DriverApprovalStatus.Approved) why = "is not approved, so there is nothing to pause";
                        break;
                }
                if (why == null) send.Add(x);
                else if (skipped != null) skipped.Add(x.Name + " " + x.Version + " " + why + ".");
            }
            return send;
        }

        // The JSON body of executeAction. deploymentDate only goes with approve (UTC, the date as 00:00:00Z).
        public static string BuildAction(DriverAction a, IList<string> driverIds, DateTime? deploymentDate)
        {
            if (driverIds == null || driverIds.Count == 0) throw new ArgumentException("No drivers chosen.");
            foreach (string id in driverIds) if (string.IsNullOrEmpty(id)) throw new ArgumentException("A driver has no id.");
            AdminJsonObject o = new AdminJsonObject();
            o.Add("actionName", ActionName(a));
            List<object> ids = new List<object>();
            foreach (string id in driverIds) ids.Add(id);
            o.Add("driverIds", ids);
            if (a == DriverAction.Approve)
            {
                if (!deploymentDate.HasValue) throw new ArgumentException("Choose a deployment date for an approval.");
                DateTime d = deploymentDate.Value.Date;
                o.Add("deploymentDate", d.ToString("yyyy-MM-dd'T'00:00:00'Z'", CultureInfo.InvariantCulture));
            }
            return AdminJson.Write(o);
        }

        // Sends the action in chunks. Nothing is sent when the profile does not allow it, the list is empty or the date is in the past.
        public static DriverActionResult Execute(IAdminGraph g, DriverProfile p, DriverAction a, IList<DriverItem> selected, DateTime? deploymentDate, DateTime utcToday, CancellationToken c, Action<int> sleep)
        {
            DriverActionResult r = new DriverActionResult();
            string no = CheckAllowed(p, a);
            if (no != null) { r.Message = no; return r; }
            if (a == DriverAction.Approve)
            {
                if (!deploymentDate.HasValue) { r.Message = "Choose the date the drivers should start to install."; return r; }
                if (deploymentDate.Value.Date < utcToday.Date) { r.Message = "The deployment date is in the past. Choose today or a later day."; return r; }
            }
            List<DriverItem> send = Plan(a, selected, r.Skipped);
            if (send.Count == 0)
            {
                r.Message = r.Skipped.Count > 0 ? "Nothing to do. " + r.Skipped[0] : "Choose at least one driver.";
                return r;
            }
            AdminGraphSession s = new AdminGraphSession(g, sleep);
            string path = Base + "/" + p.Id + "/executeAction";
            int done = 0;
            try
            {
                for (int i = 0; i < send.Count; i += ChunkSize)
                {
                    int n = Math.Min(ChunkSize, send.Count - i);
                    List<string> ids = new List<string>();
                    for (int k = i; k < i + n; k++) ids.Add(send[k].Id);
                    s.Post(path, BuildAction(a, ids, deploymentDate), c);
                    done += n;
                    for (int k = i; k < i + n; k++) r.Sent.Add(send[k].Name + " " + send[k].Version);
                }
            }
            catch (AdminGraphException ex)
            {
                r.Message = (done > 0 ? ActionVerb(a) + " " + done + " of " + send.Count + " drivers, then it stopped. " : "Nothing was changed. ") + AdminGraphException.Explain(ex);
                return r;
            }
            r.Ok = true;
            string when = a == DriverAction.Approve ? " from " + deploymentDate.Value.ToString("d MMM yyyy", CultureInfo.InvariantCulture) : "";
            r.Message = ActionVerb(a) + " " + done + (done == 1 ? " driver" : " drivers") + when + " in \"" + p.Name + "\"." + (r.Skipped.Count > 0 ? " Left out " + r.Skipped.Count + ": " + r.Skipped[0] : "");
            return r;
        }

        // Asks Intune to read the drivers that its devices report again.
        public static DriverActionResult Sync(IAdminGraph g, DriverProfile p, CancellationToken c, Action<int> sleep)
        {
            DriverActionResult r = new DriverActionResult();
            if (p == null) { r.Message = "Choose a driver profile first."; return r; }
            CheckId(p.Id);
            try
            {
                new AdminGraphSession(g, sleep).Post(Base + "/" + p.Id + "/syncInventory", "{}", c);
                r.Ok = true;
                r.Message = "Intune is reading the drivers of \"" + p.Name + "\" again. This can take a few minutes. Refresh the list after that.";
            }
            catch (AdminGraphException ex) { r.Message = AdminGraphException.Explain(ex); }
            return r;
        }

        // Profile and driver ids are GUIDs. Anything else is refused, so nothing odd lands in a URL.
        static void CheckId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 64) throw new ArgumentException("The id is not valid.");
            foreach (char ch in id)
                if (!(char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' || ch == '.')) throw new ArgumentException("The id is not valid.");
        }
    }
}
