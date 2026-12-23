namespace PatchVice
{
    // 1.5 (E): puts the settings of the three rings in Intune as custom configuration profiles.
    // It creates and updates profiles that carry its mark and assigns a profile that has no assignment yet. It never deletes, and it never changes a
    // profile without the mark. Read only mode and the demo change nothing. Every Graph request is in this file (v1.0 only).

    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;

    // A problem that is already said in plain words.
    public sealed class IntunePolicyException : Exception
    {
        public IntunePolicyException(string message) : base(message) { }
    }

    public enum PolicyAction { Create, Update, Unchanged, Blocked }

    public sealed class RingPolicyPlan
    {
        public Ring Ring;
        public string Name;
        public PolicyAction Action;
        public string ProfileId;
        public string Problem;
        public List<IntuneOmaSetting> Settings;
        // One line per setting, in plain words.
        public List<string> Lines = new List<string>();
    }

    public sealed class PolicyPlan
    {
        public List<RingPolicyPlan> Rings = new List<RingPolicyPlan>();

        public int Count(PolicyAction a)
        {
            int n = 0;
            foreach (RingPolicyPlan r in Rings) if (r.Action == a) n++;
            return n;
        }

        public bool HasChanges { get { return Count(PolicyAction.Create) + Count(PolicyAction.Update) > 0; } }

        // The preview as plain lines.
        public List<string> Lines()
        {
            List<string> l = new List<string>();
            foreach (RingPolicyPlan r in Rings)
            {
                if (l.Count > 0) l.Add("");
                l.Add(r.Name + ": " + (r.Action == PolicyAction.Create ? "new profile" : r.Action == PolicyAction.Update ? "profile is changed"
                    : r.Action == PolicyAction.Unchanged ? "no change" : "left alone"));
                if (r.Problem != null) l.Add("  " + r.Problem);
                foreach (string s in r.Lines) l.Add("  " + s);
            }
            return l;
        }
    }

    public sealed class PolicyPublishResult
    {
        public List<string> Lines = new List<string>();
        public int Created, Updated;
        public string Problem;
        public bool Ok { get { return Problem == null; } }
    }

    // A profile in Intune that carries the mark.
    public sealed class RingProfile
    {
        public string Id;
        public string Name;
        public Ring Ring;
        public override string ToString() { return Name; }
    }

    // What an assignment sends: the one group. 1.5 review: only for a profile that has no assignment yet.
    public sealed class AssignPlan
    {
        public RingProfile Profile;
        public string GroupId;
        public string GroupName;
        // False when PatchVice may not look groups up, so the ID could not be checked.
        public bool GroupChecked;
        public string Body;
    }

    public sealed class IntunePolicyPublisher
    {
        // Request shapes.
        // List and create profiles; {id} is one profile (GET, PATCH).
        const string Profiles = "v1.0/deviceManagement/deviceConfigurations";
        const string CustomType = "#microsoft.graph.windows10CustomConfiguration";
        const string StringSettingType = "#microsoft.graph.omaSettingString";
        const string GroupTargetType = "#microsoft.graph.groupAssignmentTarget";
        const string AssignmentType = "#microsoft.graph.deviceConfigurationAssignment";

        public const string Permission = SignInConfig.ConfigurationPermission;
        public const string Refused = "Intune refused this: the sign-in needs the permission " + Permission + ", and your account needs an Intune role with rights on device configurations.";
        public const string PortalUrl = "https://intune.microsoft.com/#view/Microsoft_Intune_DeviceSettings/DevicesMenu/~/configuration";

        readonly IAdminGraph graph;
        readonly AdminGraphSession session;
        readonly bool readOnly, demo;

        public IntunePolicyPublisher(IAdminGraph g, bool readOnly, bool demo, Action<int> sleep)
        {
            if (g == null && !demo) throw new ArgumentNullException("g");
            graph = g;
            session = g == null ? null : new AdminGraphSession(g, sleep);
            this.readOnly = readOnly;
            this.demo = demo;
        }

        public static string ProfileName(Ring r) { return "PatchVice Smart updates - " + r; }
        public static string Mark(Ring r) { return "[PatchVice:SmartRing:" + r + "]"; }

        public static string Description(Ring r)
        {
            return "PatchVice Smart updates, ring " + r + ". Made with PatchVice " + AppInfo.Version + ". Keep the mark " + Mark(r) + ": PatchVice finds the profile by it.";
        }

        // Why nothing may be changed, or null.
        public string Locked()
        {
            if (demo) return "This is the demo, so nothing is published.";
            if (readOnly || Policy.ReadOnly) return "Read only mode is on, so nothing is published.";
            return null;
        }

        static T Guard<T>(Func<T> call)
        {
            try { return call(); }
            catch (AdminGraphException ex)
            {
                if (ex.Status == 403) throw new IntunePolicyException(Refused);
                throw;
            }
        }

        // Every item of a list. An answer that is not a list is an error: reading it as empty could make a second profile or
        // drop assignments.
        List<Dictionary<string, object>> ReadAll(string path, CancellationToken c)
        {
            List<Dictionary<string, object>> all = new List<Dictionary<string, object>>();
            string next = path;
            for (int page = 0; !string.IsNullOrEmpty(next); page++)
            {
                if (page >= 500) throw new IntunePolicyException("Intune sent more pages than PatchVice reads, so nothing was changed.");
                Dictionary<string, object> d = GetObject(next, c);
                List<object> values = AdminJson.Arr(AdminJson.Get(d, "value"));
                if (values == null) throw new IntunePolicyException("Intune answered with something that is not a list, so nothing was changed.");
                foreach (object o in values)
                {
                    Dictionary<string, object> item = AdminJson.Obj(o);
                    if (item == null) throw new IntunePolicyException("Intune answered with a list that PatchVice cannot read, so nothing was changed.");
                    all.Add(item);
                }
                next = AdminJson.Str(d, "@odata.nextLink");
            }
            return all;
        }

        Dictionary<string, object> GetObject(string path, CancellationToken c)
        {
            return Guard(delegate { return session.GetObject(path, c); });
        }

        static bool Carries(Dictionary<string, object> profile, Ring r)
        {
            return (AdminJson.Str(profile, "description") ?? "").IndexOf(Mark(r), StringComparison.Ordinal) >= 0;
        }

        static bool IsCustom(Dictionary<string, object> profile)
        {
            return string.Equals(AdminJson.Str(profile, "@odata.type"), CustomType, StringComparison.OrdinalIgnoreCase);
        }

        // GET the profiles; the mark is looked for here, not with $filter.
        List<Dictionary<string, object>> ReadProfiles(CancellationToken c)
        {
            return ReadAll(Profiles, c);
        }

        // The profile of a ring: null and no problem when there is none, a problem when PatchVice must not guess or touch.
        static Dictionary<string, object> Match(List<Dictionary<string, object>> all, Ring r, out string problem)
        {
            problem = null;
            List<Dictionary<string, object>> marked = new List<Dictionary<string, object>>();
            bool sameName = false;
            foreach (Dictionary<string, object> p in all)
            {
                if (Carries(p, r) && IsCustom(p)) marked.Add(p);
                else if (string.Equals(AdminJson.Str(p, "displayName"), ProfileName(r), StringComparison.OrdinalIgnoreCase)) sameName = true;
            }
            if (marked.Count > 1)
            {
                List<Dictionary<string, object>> named = marked.FindAll(delegate (Dictionary<string, object> p) { return AdminJson.Str(p, "displayName") == ProfileName(r); });
                if (named.Count == 1) return named[0];
                problem = "More than one profile carries the mark " + Mark(r) + ". Remove the mark from the copies in Intune, then try again.";
                return null;
            }
            if (marked.Count == 1) return marked[0];
            if (sameName) problem = "A profile with this name is in Intune without the PatchVice mark. PatchVice does not change it. Rename it in Intune, then try again.";
            return null;
        }

        static string IdOf(Dictionary<string, object> profile)
        {
            string id = AdminJson.Str(profile, "id");
            if (!Guids.IsGuid(id)) throw new IntunePolicyException("Intune sent a profile id that PatchVice cannot use.");
            return Guids.Clean(id);
        }

        // Intune hides the saved values of custom settings; this asks for one. Null when it cannot be read.
        string PlainValue(string profileId, Dictionary<string, object> setting, CancellationToken c)
        {
            if (AdminJson.Bool(setting, "isEncrypted") != true) return AdminJson.Str(setting, "value");
            string reference = AdminJson.Str(setting, "secretReferenceValueId");
            if (string.IsNullOrEmpty(reference) || reference.Length > 300) return null;
            foreach (char ch in reference)
                if (!char.IsLetterOrDigit(ch) && ch != '-' && ch != '_') return null;
            try
            {
                Dictionary<string, object> d = session.GetObject(Profiles + "/" + profileId + "/getOmaSettingPlainTextValue(secretReferenceValueId='" + reference + "')", c);
                return AdminJson.Str(d, "value");
            }
            catch (AdminGraphException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        // Marks every setting as new, changed, the same or written again, and says whether the profile needs a change.
        void Compare(RingPolicyPlan plan, Dictionary<string, object> profile, CancellationToken c)
        {
            Dictionary<string, Dictionary<string, object>> now = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
            List<object> list = AdminJson.Arr(AdminJson.Get(profile, "omaSettings"));
            if (list != null)
                foreach (object o in list)
                {
                    Dictionary<string, object> s = AdminJson.Obj(o);
                    string uri = AdminJson.Str(s, "omaUri");
                    if (uri != null) now[uri] = s;
                }
            bool change = false;
            foreach (IntuneOmaSetting w in plan.Settings)
            {
                Dictionary<string, object> have;
                if (!now.TryGetValue(w.OmaUri, out have)) { plan.Lines.Add(w.Plain + " (new)"); change = true; continue; }
                now.Remove(w.OmaUri);
                string value = PlainValue(plan.ProfileId, have, c);
                bool sameType = string.Equals(AdminJson.Str(have, "@odata.type"), StringSettingType, StringComparison.OrdinalIgnoreCase);
                if (value == null) { plan.Lines.Add(w.Plain + " (written again, the saved value could not be read)"); change = true; }
                else if (value == w.Value && sameType) plan.Lines.Add(w.Plain + " (no change)");
                else { plan.Lines.Add(w.Plain + " (changed)"); change = true; }
            }
            foreach (KeyValuePair<string, Dictionary<string, object>> extra in now)
            {
                plan.Lines.Add((AdminJson.Str(extra.Value, "displayName") ?? extra.Key) + " (removed, PatchVice does not set it)");
                change = true;
            }
            plan.Action = change ? PolicyAction.Update : PolicyAction.Unchanged;
        }

        // What publishing would do. Reads only. The demo reads nothing and shows three new profiles.
        public PolicyPlan Plan(CancellationToken c)
        {
            AdmxFile admx = IntunePolicy.Current();
            List<Dictionary<string, object>> all = demo ? new List<Dictionary<string, object>>() : ReadProfiles(c);
            PolicyPlan plan = new PolicyPlan();
            foreach (Ring ring in SmartRings.All)
            {
                RingPolicyPlan r = new RingPolicyPlan();
                r.Ring = ring;
                r.Name = ProfileName(ring);
                r.Settings = IntunePolicy.Build(admx, SmartRings.RegValues(ring));
                string problem;
                Dictionary<string, object> found = Match(all, ring, out problem);
                if (problem != null) { r.Action = PolicyAction.Blocked; r.Problem = problem; }
                else if (found == null)
                {
                    r.Action = PolicyAction.Create;
                    foreach (IntuneOmaSetting s in r.Settings) r.Lines.Add(s.Plain);
                }
                else
                {
                    r.ProfileId = IdOf(found);
                    Compare(r, GetObject(Profiles + "/" + r.ProfileId, c), c);
                }
                plan.Rings.Add(r);
            }
            return plan;
        }

        static List<object> OmaSettings(IList<IntuneOmaSetting> settings)
        {
            List<object> l = new List<object>();
            foreach (IntuneOmaSetting s in settings)
                l.Add(new AdminJsonObject().Add("@odata.type", StringSettingType).Add("displayName", s.DisplayName).Add("omaUri", s.OmaUri).Add("value", s.Value));
            return l;
        }

        // POST deviceConfigurations
        public static string CreateBody(RingPolicyPlan r)
        {
            return AdminJson.Write(new AdminJsonObject().Add("@odata.type", CustomType).Add("displayName", r.Name)
                .Add("description", Description(r.Ring)).Add("omaSettings", OmaSettings(r.Settings)));
        }

        // PATCH deviceConfigurations/{id}. The name and description stay as the administrator left them.
        public static string UpdateBody(RingPolicyPlan r)
        {
            return AdminJson.Write(new AdminJsonObject().Add("@odata.type", CustomType).Add("omaSettings", OmaSettings(r.Settings)));
        }

        // Carries out a plan. Stops at the first refusal and says what was done before it.
        public PolicyPublishResult Publish(PolicyPlan plan, CancellationToken c)
        {
            PolicyPublishResult result = new PolicyPublishResult();
            string locked = Locked();
            if (locked != null) { result.Problem = locked; return result; }
            foreach (RingPolicyPlan r in plan.Rings)
            {
                if (r.Action == PolicyAction.Unchanged) { result.Lines.Add(r.Name + ": no change."); continue; }
                if (r.Action == PolicyAction.Blocked) { result.Lines.Add(r.Name + ": left alone. " + r.Problem); continue; }
                c.ThrowIfCancellationRequested();
                try
                {
                    if (r.Action == PolicyAction.Create)
                    {
                        // Looked at again, so a second press or another administrator does not make two.
                        string problem;
                        if (Match(ReadProfiles(c), r.Ring, out problem) != null || problem != null)
                        {
                            result.Problem = r.Name + " appeared in Intune after the preview. Choose Publish to Intune again.";
                            return result;
                        }
                        // Sent once: a repeat after a busy answer could make the profile twice.
                        string text = Guard(delegate { return graph.Post(Profiles, CreateBody(r), c); });
                        Dictionary<string, object> made = null;
                        try { made = AdminJson.Obj(AdminJson.Parse(text)); }
                        catch (FormatException) { }
                        string id = AdminJson.Str(made, "id");
                        if (Guids.IsGuid(id)) r.ProfileId = Guids.Clean(id);
                        result.Created++;
                        result.Lines.Add(r.Name + ": created.");
                    }
                    else
                    {
                        Dictionary<string, object> current = GetObject(Profiles + "/" + r.ProfileId, c);
                        if (current == null || !Carries(current, r.Ring) || !IsCustom(current))
                        {
                            result.Problem = r.Name + " no longer carries the PatchVice mark, so it was not changed.";
                            return result;
                        }
                        // 1.5 review: the change replaces every setting of the profile. What it does is worked out again from the
                        // profile as it is now; when that is not what the preview showed, nothing is sent.
                        RingPolicyPlan now = new RingPolicyPlan();
                        now.Ring = r.Ring;
                        now.Name = r.Name;
                        now.ProfileId = r.ProfileId;
                        now.Settings = r.Settings;
                        Compare(now, current, c);
                        if (string.Join("\n", now.Lines.ToArray()) != string.Join("\n", r.Lines.ToArray()))
                        {
                            result.Problem = r.Name + " was changed in Intune after the preview, so it was not changed. Choose Publish to Intune again.";
                            return result;
                        }
                        Guard(delegate { return session.Patch(Profiles + "/" + r.ProfileId, UpdateBody(r), c); });
                        result.Updated++;
                        result.Lines.Add(r.Name + ": changed.");
                    }
                }
                catch (IntunePolicyException ex) { result.Problem = ex.Message; return result; }
                catch (AdminGraphException ex) { result.Problem = r.Name + " was not saved. " + AdminGraphException.Explain(ex); return result; }
                catch (GraphException ex) { result.Problem = r.Name + " was not saved. " + ex.Message; return result; }
            }
            return result;
        }

        // The profiles with the mark, one per ring at most.
        public List<RingProfile> ListProfiles(CancellationToken c)
        {
            List<RingProfile> list = new List<RingProfile>();
            if (demo) return list;
            List<Dictionary<string, object>> all = ReadProfiles(c);
            foreach (Ring ring in SmartRings.All)
            {
                string problem;
                Dictionary<string, object> found = Match(all, ring, out problem);
                if (found == null) continue;
                RingProfile p = new RingProfile();
                p.Ring = ring;
                p.Id = IdOf(found);
                p.Name = AdminJson.Str(found, "displayName") ?? ProfileName(ring);
                list.Add(p);
            }
            return list;
        }

        // GET groups?$filter=startswith(displayName,'...'). A quote is doubled, then the whole text is encoded.
        public static string GroupSearchPath(string start)
        {
            string t = (start ?? "").Trim();
            if (t.Length == 0 || t.Length > 120) return null;
            return "v1.0/groups?$filter=startswith(displayName,'" + Uri.EscapeDataString(t.Replace("'", "''")) + "')&$select=id,displayName,description&$top=50";
        }

        // The first 50 groups whose name starts with the text.
        public List<GroupInfo> FindGroups(string start, CancellationToken c)
        {
            List<GroupInfo> list = new List<GroupInfo>();
            string path = GroupSearchPath(start);
            if (path == null || demo) return list;
            Dictionary<string, object> page;
            try { page = session.GetObject(path, c); }
            catch (AdminGraphException ex)
            {
                if (ex.Status == 403) throw new IntunePolicyException("PatchVice may not look up groups. Turn on Look up groups in Settings and sign in again, or paste the object ID of the group.");
                throw;
            }
            List<object> values = AdminJson.Arr(AdminJson.Get(page, "value"));
            if (values != null)
                foreach (object o in values)
                {
                    Dictionary<string, object> d = AdminJson.Obj(o);
                    if (d == null || !Guids.IsGuid(AdminJson.Str(d, "id"))) continue;
                    GroupInfo g = new GroupInfo();
                    g.Id = Guids.Clean(AdminJson.Str(d, "id"));
                    g.DisplayName = AdminJson.Str(d, "displayName") ?? g.Id;
                    g.Description = AdminJson.Str(d, "description");
                    list.Add(g);
                }
            list.Sort(delegate (GroupInfo a, GroupInfo b) { return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase); });
            return list;
        }

        // 1.5 review: the assign action of Intune replaces every assignment of a profile. PatchVice cannot be sure that it reads
        // an assignment back whole (a filter, for one), so it assigns only a profile that has no assignment at all. Then nothing
        // that is there can change.
        public static string HasAssignments(string profileName)
        {
            return "The profile \"" + profileName + "\" already has assignments. PatchVice only assigns a profile that has none, so that nothing that is there can change. Add the group in Intune: Devices, Configuration, the profile, Assignments.";
        }

        // GET deviceConfigurations/{id} and deviceConfigurations/{id}/assignments. Throws when the profile may not be assigned here.
        void CheckFree(RingProfile profile, CancellationToken c)
        {
            Dictionary<string, object> current = GetObject(Profiles + "/" + profile.Id, c);
            if (current == null || !Carries(current, profile.Ring) || !IsCustom(current)) throw new IntunePolicyException("This profile does not carry the PatchVice mark, so it is not changed.");
            if (ReadAll(Profiles + "/" + profile.Id + "/assignments", c).Count > 0) throw new IntunePolicyException(HasAssignments(profile.Name ?? ProfileName(profile.Ring)));
        }

        // GET groups/{id}: the name of the group. Null when PatchVice may not look groups up; an ID that is no group is refused.
        string GroupName(string groupId, CancellationToken c)
        {
            try
            {
                Dictionary<string, object> d = session.GetObject("v1.0/groups/" + groupId + "?$select=id,displayName", c);
                string name = AdminJson.Str(d, "displayName");
                return string.IsNullOrEmpty(name) ? groupId : name;
            }
            catch (AdminGraphException ex)
            {
                if (ex.Status == 404 || ex.Status == 400) throw new IntunePolicyException("No group has the object ID " + groupId + ". Check the ID, or find the group by its name.");
                if (ex.Status == 403) return null;
                throw;
            }
        }

        // What an assignment would send. Reads only.
        public AssignPlan PlanAssign(RingProfile profile, string groupId, string groupName, CancellationToken c)
        {
            if (profile == null || !Guids.IsGuid(profile.Id)) throw new IntunePolicyException("Choose a profile.");
            if (!Guids.IsGuid(groupId)) throw new IntunePolicyException("Choose a group.");
            AssignPlan a = new AssignPlan();
            a.Profile = profile;
            a.GroupId = Guids.Clean(groupId);
            a.GroupName = string.IsNullOrEmpty(groupName) ? a.GroupId : groupName;
            a.Body = AdminJson.Write(new AdminJsonObject().Add("assignments", new List<object> { new AdminJsonObject().Add("@odata.type", AssignmentType)
                .Add("target", new AdminJsonObject().Add("@odata.type", GroupTargetType).Add("groupId", a.GroupId)) }));
            if (demo) return a;
            CheckFree(profile, c);
            // 1.5 review: a pasted ID is looked up, so that the question names the group and an ID that is no group stops here.
            string found = GroupName(a.GroupId, c);
            a.GroupChecked = found != null;
            if (found != null) a.GroupName = found;
            return a;
        }

        // POST deviceConfigurations/{id}/assign. Null when done, else why not.
        public string Assign(AssignPlan a, CancellationToken c)
        {
            string locked = Locked();
            if (locked != null) return locked;
            try
            {
                // 1.5 review: looked at again right before sending: an assignment made since the question is never replaced.
                CheckFree(a.Profile, c);
                Guard(delegate { return session.Post(Profiles + "/" + a.Profile.Id + "/assign", a.Body, c); });
            }
            catch (IntunePolicyException ex) { return ex.Message; }
            catch (AdminGraphException ex) { return AdminGraphException.Explain(ex); }
            return null;
        }
    }
}
