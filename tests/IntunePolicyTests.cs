namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Text.RegularExpressions;
    using System.Threading;
    using System.Xml;

    public static class IntunePolicyTests
    {
        const string Prefix = "./Device/Vendor/MSFT/Policy/Config/PatchVice~Policy~";
        const string IdPilot = "11111111-1111-1111-1111-111111111111";
        const string IdOther = "22222222-2222-2222-2222-222222222222";
        const string IdCopy = "33333333-3333-3333-3333-333333333333";
        const string GroupA = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";
        const string GroupB = "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb";
        static readonly Action<int> NoSleep = delegate (int s) { };
        static readonly CancellationToken None = CancellationToken.None;

        static Dictionary<string, IntuneOmaSetting> ByName(List<IntuneOmaSetting> l)
        {
            Dictionary<string, IntuneOmaSetting> d = new Dictionary<string, IntuneOmaSetting>();
            foreach (IntuneOmaSetting s in l) d[s.OmaUri.Substring(s.OmaUri.LastIndexOf('/') + 1)] = s;
            return d;
        }

        // Every value of every ring, checked against the ADMX read here on its own.
        public static void TestEveryRingValueMatchesTheAdmx()
        {
            XmlDocument x = new XmlDocument();
            x.LoadXml(IntunePolicy.Resource("PatchVice.admx").TrimStart('\uFEFF'));
            XmlNamespaceManager n = new XmlNamespaceManager(x.NameTable);
            n.AddNamespace("p", "http://schemas.microsoft.com/GroupPolicy/2006/07/PolicyDefinitions");

            foreach (Ring ring in SmartRings.All)
            {
                List<IntuneOmaSetting> list = IntunePolicy.ForRing(ring);
                List<KeyValuePair<string, string>> reg = SmartRings.RegValues(ring);
                T.Equal(reg.Count + 1, list.Count, ring + ": one setting per value and the ADMX");
                T.Equal("./Device/Vendor/MSFT/Policy/ConfigOperations/ADMXInstall/PatchVice/Policy/PatchViceAdmx", list[0].OmaUri, "ingestion address");
                T.Check(list[0].Value.Contains("<policyDefinitions"), "ingestion value is the ADMX");
                Dictionary<string, IntuneOmaSetting> by = ByName(list);
                foreach (KeyValuePair<string, string> v in reg)
                {
                    XmlNode element = x.SelectSingleNode("//p:policy[@key='Software\\Policies\\PatchVice\\Smart']/p:elements/*[@valueName='" + v.Key + "']", n);
                    XmlNode policy = element != null ? element.ParentNode.ParentNode
                        : x.SelectSingleNode("//p:policy[@key='Software\\Policies\\PatchVice\\Smart'][@valueName='" + v.Key + "']", n);
                    T.Check(policy != null, "the ADMX has a policy for " + v.Key);
                    if (policy == null) continue;
                    string name = policy.Attributes["name"].Value;
                    IntuneOmaSetting s;
                    if (!by.TryGetValue(name, out s)) { T.Check(false, "no setting for " + name); continue; }
                    string category = policy.SelectSingleNode("p:parentCategory", n).Attributes["ref"].Value;
                    XmlNode parent = x.SelectSingleNode("//p:category[@name='" + category + "']/p:parentCategory", n);
                    string path = parent == null ? category : parent.Attributes["ref"].Value + "~" + category;
                    T.Equal(Prefix + path + "/" + name, s.OmaUri, name + " address");
                    T.Equal("Machine", policy.Attributes["class"].Value, name + " class");
                    string text = v.Value.StartsWith("dword:") ? Convert.ToInt64(v.Value.Substring(6), 16).ToString() : v.Value.Trim('"');
                    if (element == null) T.Equal(text == "1" ? "<enabled/>" : "<disabled/>", s.Value, name + " value");
                    else T.Equal("<enabled/><data id=\"" + element.Attributes["id"].Value + "\" value=\"" + text + "\"/>", s.Value, name + " value");
                    T.Check(s.DisplayName.Length > 0 && s.Plain.StartsWith(s.DisplayName + ": "), name + " plain words");
                }
            }
        }

        public static void TestKnownAddresses()
        {
            Dictionary<string, IntuneOmaSetting> p = ByName(IntunePolicy.ForRing(Ring.Pilot));
            T.Equal(Prefix + "PatchVice~PatchViceSmart/Ring", p["Ring"].OmaUri, "Ring address");
            T.Equal("<enabled/><data id=\"Ring\" value=\"Pilot\"/>", p["Ring"].Value, "Ring value");
            T.Equal("<enabled/><data id=\"MonthlyWeek\" value=\"2\"/>", p["MonthlyWeek"].Value, "enum with a number");
            T.Equal("<disabled/>", p["CriticalSkipsWait"].Value, "a flag that is 0");
        }

        public static void TestIntuneAdmxName()
        {
            string raw = IntunePolicy.Resource("PatchVice.admx");
            string i = IntunePolicy.IntuneAdmx(raw, "2.7.1");
            T.Check(i.Contains("namespace=\"Baldissera88.Policies.PatchVice.v2_7\""), "namespace with the version");
            T.Check(i.Contains("<target prefix=\"patchvice27\""), "prefix with the version");
            T.Equal(raw.TrimStart('\uFEFF').Length + ".v2_7".Length + 2, i.Length, "nothing else changes");
        }

        const string SmallAdmx = "<policyDefinitions xmlns=\"http://schemas.microsoft.com/GroupPolicy/2006/07/PolicyDefinitions\">"
            + "<categories><category name=\"Top\"/><category name=\"Sub\"><parentCategory ref=\"Top\"/></category></categories><policies>"
            + "<policy name=\"All\" class=\"Machine\" key=\"Software\\Policies\\Contoso\"><parentCategory ref=\"Sub\"/><elements>"
            + "<text id=\"t\" valueName=\"t\"/><decimal id=\"d\" valueName=\"d\" minValue=\"1\" maxValue=\"9\"/>"
            + "<enum id=\"e\" valueName=\"e\"><item displayName=\"x\"><value><decimal value=\"4\"/></value></item></enum>"
            + "<boolean id=\"b\" valueName=\"b\"/><list id=\"l\" key=\"Software\\Policies\\Contoso\\L\"/><list id=\"m\" key=\"Software\\Policies\\Contoso\\M\" explicitValue=\"true\"/>"
            + "</elements></policy></policies></policyDefinitions>";

        static Dictionary<string, string> Data(params string[] pairs)
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            for (int i = 0; i < pairs.Length; i += 2) d[pairs[i]] = pairs[i + 1];
            return d;
        }

        public static void TestElementKindsAndEscaping()
        {
            AdmxPolicy p = AdmxFile.Parse(SmallAdmx, null).Policies["All"];
            T.Equal("./Device/Vendor/MSFT/Policy/Config/PatchVice~Policy~Top~Sub/All", IntunePolicy.PolicyUri(p), "path of two categories");
            T.Equal("<enabled/><data id=\"t\" value=\"a&lt;b&gt;&amp;&quot;&apos;&#xA;c\"/>", IntunePolicy.Setting(p, Data("t", "a<b>&\"'\nc")).Value, "text is escaped");
            T.Equal("<enabled/><data id=\"d\" value=\"7\"/><data id=\"e\" value=\"4\"/><data id=\"b\" value=\"true\"/>", IntunePolicy.Setting(p, Data("d", "7", "e", "4", "b", "1")).Value, "number, choice, yes");
            T.Equal("<enabled/><data id=\"l\" value=\"a&#xF000;a&#xF000;b&amp;c&#xF000;b&amp;c\"/>", IntunePolicy.Setting(p, Data("l", "a\nb&c")).Value, "list");
            T.Equal("<enabled/><data id=\"m\" value=\"n&#xF000;v=1\"/>", IntunePolicy.Setting(p, Data("m", "n=v=1")).Value, "list with names");
            T.Equal("<disabled/>", IntunePolicy.Setting(p, null).Value, "off");
            string[][] bad = { new[] { "d", "10" }, new[] { "e", "5" }, new[] { "zz", "1" }, new[] { "t", "a\u0001" } };
            foreach (string[] b in bad)
            {
                bool threw = false;
                try { IntunePolicy.Setting(p, Data(b)); }
                catch (ArgumentException) { threw = true; }
                T.Check(threw, "refused: " + b[0]);
            }
            bool dtd = false;
            try { AdmxFile.Parse("<!DOCTYPE policyDefinitions [<!ENTITY a \"b\">]>" + SmallAdmx, null); }
            catch (FormatException) { dtd = true; }
            T.Check(dtd, "a DTD is refused");
        }

        // ---------- publisher ----------

        static string Profile(string id, string name, string description, string omaSettings)
        {
            return "{\"@odata.type\":\"#microsoft.graph.windows10CustomConfiguration\",\"id\":\"" + id + "\",\"displayName\":" + AdminJson.Quote(name)
                + ",\"description\":" + AdminJson.Quote(description) + (omaSettings == null ? "" : ",\"omaSettings\":" + omaSettings) + "}";
        }

        static string Saved(IList<IntuneOmaSetting> settings)
        {
            List<object> l = new List<object>();
            foreach (IntuneOmaSetting s in settings)
                l.Add(new AdminJsonObject().Add("@odata.type", "#microsoft.graph.omaSettingString").Add("displayName", s.DisplayName).Add("omaUri", s.OmaUri).Add("value", s.Value));
            return AdminJson.Write(l);
        }

        static FakeGraph Tenant(params string[] profiles)
        {
            FakeGraph g = new FakeGraph();
            g.Handler = delegate (string m, string p, string body)
            {
                if (m == "GET" && p == "v1.0/deviceManagement/deviceConfigurations") return "{\"value\":[" + string.Join(",", profiles) + "]}";
                if (m == "GET")
                    foreach (string x in profiles)
                        if (p.EndsWith("/" + AdminJson.Str(AdminJson.Obj(AdminJson.Parse(x)), "id"))) return x;
                if (m == "POST") return "{\"id\":\"" + IdOther + "\"}";
                if (m == "PATCH") return "";
                throw new AdminGraphException(404, "not found");
            };
            return g;
        }

        static IntunePolicyPublisher Publisher(FakeGraph g) { return new IntunePolicyPublisher(g, false, false, NoSleep); }

        static int Writes(FakeGraph g) { return g.Count("POST ") + g.Count("PATCH "); }

        public static void TestCreateThreeProfiles()
        {
            FakeGraph g = Tenant();
            IntunePolicyPublisher p = Publisher(g);
            PolicyPlan plan = p.Plan(None);
            T.Equal(3, plan.Count(PolicyAction.Create), "three to create");
            T.Equal(0, Writes(g), "the preview writes nothing");
            T.Check(string.Join("\n", plan.Lines().ToArray()).Contains("PatchVice Smart updates - Pilot: new profile"), "preview names the profile");
            PolicyPublishResult r = p.Publish(plan, None);
            T.Check(r.Ok && r.Created == 3 && r.Updated == 0, "three created: " + r.Problem);
            T.Equal(3, g.Count("POST v1.0/deviceManagement/deviceConfigurations"), "three posts");
            int i = g.Calls.IndexOf("POST v1.0/deviceManagement/deviceConfigurations");
            Dictionary<string, object> b = AdminJson.Obj(AdminJson.Parse(g.Bodies[i]));
            T.Equal("#microsoft.graph.windows10CustomConfiguration", AdminJson.Str(b, "@odata.type"), "type");
            T.Equal("PatchVice Smart updates - Pilot", AdminJson.Str(b, "displayName"), "name");
            T.Check(AdminJson.Str(b, "description").Contains("[PatchVice:SmartRing:Pilot]"), "mark");
            List<object> oma = AdminJson.Arr(AdminJson.Get(b, "omaSettings"));
            Dictionary<string, object> second = AdminJson.Obj(oma[1]);
            T.Equal("#microsoft.graph.omaSettingString", AdminJson.Str(second, "@odata.type"), "setting type");
            T.Equal(IntunePolicy.ForRing(Ring.Pilot)[1].Value, AdminJson.Str(second, "value"), "the value arrives unchanged through JSON");
        }

        public static void TestUpdateOnlyMarkedProfiles()
        {
            List<IntuneOmaSetting> pilot = IntunePolicy.ForRing(Ring.Pilot);
            string old = Saved(pilot).Replace("value=\\\"Pilot\\\"", "value=\\\"Broad\\\"");
            T.Check(old != Saved(pilot), "the saved settings differ");
            FakeGraph g = Tenant(
                Profile(IdPilot, "Renamed by hand", "note " + IntunePolicyPublisher.Mark(Ring.Pilot), old),
                Profile(IdOther, "PatchVice Smart updates - Early", "made by hand", "[]"),
                Profile(IdCopy, "PatchVice Smart updates - Broad", IntunePolicyPublisher.Mark(Ring.Broad), Saved(IntunePolicy.ForRing(Ring.Broad))));
            IntunePolicyPublisher p = Publisher(g);
            PolicyPlan plan = p.Plan(None);
            T.Equal(PolicyAction.Update, plan.Rings[0].Action, "Pilot changes, found by the mark");
            T.Equal(PolicyAction.Blocked, plan.Rings[1].Action, "Early has no mark: left alone");
            T.Equal(PolicyAction.Unchanged, plan.Rings[2].Action, "Broad is the same");
            T.Check(plan.Rings[0].Lines.Exists(delegate (string s) { return s.EndsWith(": Pilot (changed)"); }), "the changed setting is named");
            PolicyPublishResult r = p.Publish(plan, None);
            T.Check(r.Ok && r.Updated == 1 && r.Created == 0, "one changed: " + r.Problem);
            T.Equal(1, Writes(g), "only one write");
            T.Equal(1, g.Count("PATCH v1.0/deviceManagement/deviceConfigurations/" + IdPilot), "to the marked profile");
            Dictionary<string, object> b = AdminJson.Obj(AdminJson.Parse(g.Bodies[g.Bodies.Count - 1]));
            T.Check(AdminJson.Get(b, "displayName") == null && AdminJson.Get(b, "description") == null, "name and description stay");
            T.Check(g.Count("DELETE ") == 0, "nothing is deleted");
        }

        public static void TestTwoMarkedCopiesAndLostMark()
        {
            string mark = IntunePolicyPublisher.Mark(Ring.Pilot);
            FakeGraph g = Tenant(Profile(IdPilot, "One", mark, "[]"), Profile(IdCopy, "Two", mark, "[]"));
            T.Equal(PolicyAction.Blocked, Publisher(g).Plan(None).Rings[0].Action, "two copies: no guess");

            g = Tenant(Profile(IdPilot, "One", mark, "[]"));
            IntunePolicyPublisher p = Publisher(g);
            PolicyPlan plan = p.Plan(None);
            Func<string, string, string, string> before = g.Handler;
            g.Handler = delegate (string m, string path, string body)
            {
                if (m == "GET" && path.EndsWith(IdPilot)) return Profile(IdPilot, "One", "mark removed", "[]");
                return before(m, path, body);
            };
            T.Check(!p.Publish(plan, None).Ok, "a mark removed after the preview stops the change");
            T.Equal(0, g.Count("PATCH "), "no patch");
        }

        public static void TestHiddenSavedValuesAreAskedFor()
        {
            IList<IntuneOmaSetting> s = IntunePolicy.ForRing(Ring.Pilot);
            List<object> hidden = new List<object>();
            for (int i = 0; i < s.Count; i++)
                hidden.Add(new AdminJsonObject().Add("@odata.type", "#microsoft.graph.omaSettingString").Add("omaUri", s[i].OmaUri).Add("value", "****")
                    .Add("isEncrypted", true).Add("secretReferenceValueId", "ref_" + i));
            FakeGraph g = Tenant(Profile(IdPilot, "PatchVice Smart updates - Pilot", IntunePolicyPublisher.Mark(Ring.Pilot), AdminJson.Write(hidden)));
            Func<string, string, string, string> before = g.Handler;
            g.Handler = delegate (string m, string path, string body)
            {
                int at = path.IndexOf("getOmaSettingPlainTextValue(secretReferenceValueId='ref_");
                if (at < 0) return before(m, path, body);
                int i = int.Parse(Regex.Match(path.Substring(at), "ref_([0-9]+)").Groups[1].Value);
                return "{\"value\":" + AdminJson.Quote(s[i].Value) + "}";
            };
            T.Equal(PolicyAction.Unchanged, Publisher(g).Plan(None).Rings[0].Action, "the same values are seen as the same");
        }

        public static void TestRefusalReadOnlyAndDemo()
        {
            FakeGraph g = new FakeGraph();
            g.Handler = delegate (string m, string p, string body) { throw new AdminGraphException(403, "Forbidden"); };
            string said = null;
            try { Publisher(g).Plan(None); }
            catch (IntunePolicyException ex) { said = ex.Message; }
            T.Equal(IntunePolicyPublisher.Refused, said, "403 on reading");
            T.Check(said != null && said.Contains("DeviceManagementConfiguration.ReadWrite.All") && said.Contains("Intune role"), "names the permission and the role");

            g = Tenant();
            Func<string, string, string, string> before = g.Handler;
            g.Handler = delegate (string m, string p, string body) { if (m == "POST") throw new AdminGraphException(403, "Forbidden"); return before(m, p, body); };
            IntunePolicyPublisher w = Publisher(g);
            PolicyPublishResult r = w.Publish(w.Plan(None), None);
            T.Equal(IntunePolicyPublisher.Refused, r.Problem, "403 on writing");
            T.Equal(1, g.Count("POST "), "stops at the first refusal");

            g = Tenant();
            IntunePolicyPublisher ro = new IntunePolicyPublisher(g, true, false, NoSleep);
            T.Check(!ro.Publish(ro.Plan(None), None).Ok && Writes(g) == 0, "read only publishes nothing");
            RingProfile profile = new RingProfile { Id = IdPilot, Name = "x", Ring = Ring.Pilot };
            AssignPlan a = new AssignPlan { Profile = profile, GroupId = GroupA, Body = "{}" };
            T.Check(ro.Assign(a, None) != null && Writes(g) == 0, "read only assigns nothing");

            g = Tenant();
            IntunePolicyPublisher demo = new IntunePolicyPublisher(g, false, true, NoSleep);
            PolicyPlan plan = demo.Plan(None);
            T.Equal(3, plan.Count(PolicyAction.Create), "the demo shows a preview");
            T.Check(!demo.Publish(plan, None).Ok && demo.Assign(a, None) != null, "the demo refuses");
            T.Equal(0, g.Calls.Count, "the demo calls nothing");
        }

        // 1.5 review: a profile that has any assignment is never assigned by PatchVice, so nothing that is there (a filter, an
        // exclusion) can be changed or lost.
        public static void TestAssignOnlyAProfileWithoutAssignments()
        {
            string existing = "{\"id\":\"a1\",\"target\":{\"@odata.type\":\"#microsoft.graph.groupAssignmentTarget\",\"groupId\":\"" + GroupA
                + "\",\"deviceAndAppManagementAssignmentFilterId\":\"f1\",\"deviceAndAppManagementAssignmentFilterType\":\"include\"}}";
            FakeGraph g = Tenant(Profile(IdPilot, "PatchVice Smart updates - Pilot", IntunePolicyPublisher.Mark(Ring.Pilot), "[]"),
                Profile(IdOther, "Other", "no mark", "[]"));
            Func<string, string, string, string> before = g.Handler;
            string page = "{\"value\":[]}";
            int groupStatus = 200;
            g.Handler = delegate (string m, string p, string body)
            {
                if (p.EndsWith("/assignments")) return page;
                if (p.StartsWith("v1.0/groups/"))
                {
                    if (groupStatus != 200) throw new AdminGraphException(groupStatus, "no");
                    return "{\"id\":\"" + GroupB + "\",\"displayName\":\"Contoso Pilot\"}";
                }
                return before(m, p, body);
            };
            IntunePolicyPublisher w = Publisher(g);
            RingProfile profile = w.ListProfiles(None)[0];

            AssignPlan a = w.PlanAssign(profile, GroupB, GroupB, None);
            T.Equal("Contoso Pilot", a.GroupName, "a pasted ID gets the name of the group");
            T.Check(a.GroupChecked, "the group was looked up");
            T.Equal(0, Writes(g), "planning writes nothing");
            T.Check(w.Assign(a, None) == null, "assigned");
            T.Equal("POST v1.0/deviceManagement/deviceConfigurations/" + IdPilot + "/assign", g.Calls[g.Calls.Count - 1], "address");
            List<object> sent = AdminJson.Arr(AdminJson.Get(AdminJson.Obj(AdminJson.Parse(g.Bodies[g.Bodies.Count - 1])), "assignments"));
            T.Equal(1, sent.Count, "only the new group is sent");
            T.Equal(GroupB, AdminJson.Str(AdminJson.Obj(AdminJson.Get(AdminJson.Obj(sent[0]), "target")), "groupId"), "the new group");

            // An assignment made by someone else between the question and the answer.
            int writes = Writes(g);
            a = w.PlanAssign(profile, GroupB, "B", None);
            page = "{\"value\":[" + existing + "]}";
            string why = w.Assign(a, None);
            T.Equal(IntunePolicyPublisher.HasAssignments(profile.Name), why, "an assignment that appeared stops the assign");
            T.Equal(writes, Writes(g), "and nothing is sent");

            string said = null;
            try { w.PlanAssign(profile, GroupB, "B", None); }
            catch (IntunePolicyException ex) { said = ex.Message; }
            T.Check(said != null && said.Contains("already has assignments") && said.Contains("in Intune"), "a profile with assignments is left to Intune: " + said);
            T.Equal(writes, Writes(g), "nothing is sent for it");

            page = "{}";
            said = null;
            try { w.PlanAssign(profile, GroupB, "B", None); }
            catch (IntunePolicyException ex) { said = ex.Message; }
            T.Check(said != null, "an unreadable assignment list stops the assignment");

            page = "{\"value\":[]}";
            groupStatus = 404;
            said = null;
            try { w.PlanAssign(profile, GroupB, GroupB, None); }
            catch (IntunePolicyException ex) { said = ex.Message; }
            T.Check(said != null && said.Contains("No group"), "an ID that is no group is refused");
            groupStatus = 403;
            a = w.PlanAssign(profile, GroupB, GroupB, None);
            T.Check(!a.GroupChecked && a.GroupName == GroupB, "without the right to look up groups the ID is used and marked as not checked");

            said = null;
            try { w.PlanAssign(new RingProfile { Id = IdOther, Ring = Ring.Pilot }, GroupB, "B", None); }
            catch (IntunePolicyException ex) { said = ex.Message; }
            T.Check(said != null, "a profile without the mark is not assigned");
        }

        // 1.5 review: the change replaces all settings, so a profile that was edited after the preview is not changed.
        public static void TestProfileEditedAfterThePreviewIsNotChanged()
        {
            List<IntuneOmaSetting> pilot = IntunePolicy.ForRing(Ring.Pilot);
            string old = Saved(pilot).Replace("value=\\\"Pilot\\\"", "value=\\\"Broad\\\"");
            string mark = IntunePolicyPublisher.Mark(Ring.Pilot);
            FakeGraph g = Tenant(Profile(IdPilot, "PatchVice Smart updates - Pilot", mark, old));
            IntunePolicyPublisher p = Publisher(g);
            PolicyPlan plan = p.Plan(None);
            T.Equal(PolicyAction.Update, plan.Rings[0].Action, "Pilot changes");
            string extra = old.Substring(0, old.Length - 1) + ",{\"@odata.type\":\"#microsoft.graph.omaSettingString\",\"displayName\":\"Added by hand\",\"omaUri\":\"./Device/Vendor/MSFT/Contoso/Thing\",\"value\":\"1\"}]";
            Func<string, string, string, string> before = g.Handler;
            g.Handler = delegate (string m, string path, string body)
            {
                if (m == "GET" && path.EndsWith(IdPilot)) return Profile(IdPilot, "PatchVice Smart updates - Pilot", mark, extra);
                return before(m, path, body);
            };
            PolicyPublishResult r = p.Publish(plan, None);
            T.Check(!r.Ok && r.Problem.Contains("after the preview"), "said: " + r.Problem);
            T.Equal(0, g.Count("PATCH "), "the setting added by hand is not removed");
        }

        public static void TestGroupSearchPath()
        {
            T.Equal("v1.0/groups?$filter=startswith(displayName,'O%27%27Brien%20%26%20co')&$select=id,displayName,description&$top=50",
                IntunePolicyPublisher.GroupSearchPath(" O'Brien & co "), "quote doubled and encoded");
            T.Check(IntunePolicyPublisher.GroupSearchPath("  ") == null, "empty text");
        }
    }
}
