namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Threading;

    // A Win32 app in Intune, as the pickers show it.
    public sealed class IntuneAppInfo
    {
        public string Id, DisplayName, DisplayVersion, Publisher;
        public DateTime? LastModifiedUtc;

        public override string ToString()
        {
            return string.IsNullOrEmpty(DisplayVersion) ? DisplayName : DisplayName + " " + DisplayVersion;
        }
    }

    public sealed class GroupInfo
    {
        public string Id, DisplayName, Description;

        public override string ToString()
        {
            return DisplayName;
        }
    }

    // Reads the Win32 apps, assignments and groups of Intune, and deletes an app. The page of Publish to Intune uses it
    // for the pickers; IntunePublisher does the publishing itself.
    public sealed class IntuneApps
    {
        // Safety stop for a tenant with a very long list: 100 apps a page.
        const int MaxPages = 100;

        readonly IGraphClient graph;

        public IntuneApps(IGraphClient graph)
        {
            if (graph == null) throw new ArgumentNullException("graph");
            this.graph = graph;
        }

        public static string OpenInIntuneUrl(string appId)
        {
            return "https://intune.microsoft.com/#view/Microsoft_Intune_Apps/SettingsMenu/~/0/appId/" + Uri.EscapeDataString(appId ?? "");
        }

        // All Win32 apps of the tenant, in the order Graph gives them. Use Filter to search and sort.
        public List<IntuneAppInfo> ListWin32(CancellationToken cancel)
        {
            List<IntuneAppInfo> list = new List<IntuneAppInfo>();
            string url = IntuneAppJson.AppsUrl + "?$filter=isof('microsoft.graph.win32LobApp')&$select=id,displayName,displayVersion,publisher,lastModifiedDateTime&$top=100";
            for (int page = 0; page < MaxPages && url != null; page++)
            {
                GraphResponse r = graph.Send("GET", url, null, null, cancel);
                Ensure(r, "list the apps");
                List<object> value = r.Json == null ? null : Json.Get(r.Json, "value") as List<object>;
                if (value != null)
                {
                    foreach (object o in value)
                    {
                        Dictionary<string, object> d = o as Dictionary<string, object>;
                        if (d == null) continue;
                        IntuneAppInfo a = new IntuneAppInfo();
                        a.Id = Json.Text(Json.Get(d, "id"));
                        a.DisplayName = Json.Text(Json.Get(d, "displayName")) ?? "";
                        a.DisplayVersion = Json.Text(Json.Get(d, "displayVersion"));
                        a.Publisher = Json.Text(Json.Get(d, "publisher"));
                        DateTimeOffset when;
                        if (DateTimeOffset.TryParse(Json.Text(Json.Get(d, "lastModifiedDateTime")) ?? "", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out when))
                            a.LastModifiedUtc = when.UtcDateTime;
                        if (!string.IsNullOrEmpty(a.Id)) list.Add(a);
                    }
                }
                url = r.Json == null ? null : Json.Text(Json.Get(r.Json, "@odata.nextLink"));
            }
            return list;
        }

        // The apps whose name or publisher holds the text (all of them for empty text), by name and then newest change first.
        public static List<IntuneAppInfo> Filter(IList<IntuneAppInfo> all, string text)
        {
            List<IntuneAppInfo> l = new List<IntuneAppInfo>();
            string t = (text ?? "").Trim();
            foreach (IntuneAppInfo a in all)
            {
                if (t.Length > 0 &&
                    (a.DisplayName ?? "").IndexOf(t, StringComparison.OrdinalIgnoreCase) < 0 &&
                    (a.Publisher ?? "").IndexOf(t, StringComparison.OrdinalIgnoreCase) < 0) continue;
                l.Add(a);
            }
            l.Sort(delegate (IntuneAppInfo a, IntuneAppInfo b)
            {
                int c = string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
                if (c != 0) return c;
                DateTime x = a.LastModifiedUtc ?? DateTime.MinValue, y = b.LastModifiedUtc ?? DateTime.MinValue;
                return y.CompareTo(x);
            });
            return l;
        }

        // One app with all its properties, or null when it is not in Intune.
        public Dictionary<string, object> GetApp(string appId, CancellationToken cancel)
        {
            GraphResponse r = graph.Send("GET", IntuneAppJson.AppUrl(appId), null, null, cancel);
            if (r.Status == 404) return null;
            Ensure(r, "read the app");
            return r.Json;
        }

        // The assignments of an app as Graph gives them (for merging with new ones).
        public List<Dictionary<string, object>> GetAssignments(string appId, CancellationToken cancel)
        {
            List<Dictionary<string, object>> list = new List<Dictionary<string, object>>();
            string url = IntuneAppJson.AppUrl(appId) + "/assignments";
            for (int page = 0; page < MaxPages && url != null; page++)
            {
                GraphResponse r = graph.Send("GET", url, null, null, cancel);
                Ensure(r, "read the assignments");
                List<object> value = r.Json == null ? null : Json.Get(r.Json, "value") as List<object>;
                if (value != null)
                    foreach (object o in value)
                    {
                        Dictionary<string, object> d = o as Dictionary<string, object>;
                        if (d != null) list.Add(d);
                    }
                url = r.Json == null ? null : Json.Text(Json.Get(r.Json, "@odata.nextLink"));
            }
            return list;
        }

        // The address of a group search. A quote or a backslash in the text would break the $search value, so they are left out.
        // Null when nothing is left to search for.
        public static string GroupSearchUrl(string text)
        {
            string t = (text ?? "").Replace("\"", "").Replace("\\", "").Trim();
            if (t.Length == 0) return null;
            return "/v1.0/groups?$search=" + Uri.EscapeDataString("\"displayName:" + t + "\"") + "&$select=id,displayName,description&$top=25";
        }

        // Groups whose name starts with, or holds, the text (needs the GroupMember.Read.All permission). At most 25.
        public List<GroupInfo> FindGroups(string text, CancellationToken cancel)
        {
            List<GroupInfo> list = new List<GroupInfo>();
            string url = GroupSearchUrl(text);
            if (url == null) return list;
            Dictionary<string, string> headers = new Dictionary<string, string>();
            headers["ConsistencyLevel"] = "eventual";
            GraphResponse r = graph.Send("GET", url, null, headers, cancel);
            if (r.Status == 403)
                throw new GraphException("PatchVice may not look up groups. Turn on Look up groups in Settings and sign in again, or paste the object ID of the group.", 403, r.Text);
            Ensure(r, "look up groups", SignInConfig.GroupsPermission);
            List<object> value = r.Json == null ? null : Json.Get(r.Json, "value") as List<object>;
            if (value != null)
                foreach (object o in value)
                {
                    Dictionary<string, object> d = o as Dictionary<string, object>;
                    if (d == null) continue;
                    GroupInfo g = new GroupInfo();
                    g.Id = Json.Text(Json.Get(d, "id"));
                    g.DisplayName = Json.Text(Json.Get(d, "displayName")) ?? "";
                    g.Description = Json.Text(Json.Get(d, "description"));
                    if (!string.IsNullOrEmpty(g.Id)) list.Add(g);
                }
            list.Sort(delegate (GroupInfo a, GroupInfo b) { return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase); });
            return list;
        }

        // Deletes an app (the half-made app after a failed publish). An app that is already gone is fine.
        public void DeleteApp(string appId, CancellationToken cancel)
        {
            if (!Guids.IsGuid(appId)) throw new ArgumentException("The app id is not a GUID.");
            GraphResponse r = graph.Send("DELETE", IntuneAppJson.AppUrl(appId), null, null, cancel);
            if (r.Status == 404) return;
            Ensure(r, "delete the app");
        }

        static void Ensure(GraphResponse r, string what)
        {
            Ensure(r, what, SignInConfig.AppsPermission);
        }

        static void Ensure(GraphResponse r, string what, string permission)
        {
            if (r.Ok) return;
            throw new GraphException(GraphErrors.Explain(r.Status, GraphErrors.ServiceMessage(r), what, permission), r.Status, r.Text);
        }
    }
}
