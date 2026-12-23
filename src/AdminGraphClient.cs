namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Threading;

    // Adapts the shared Graph client (sign-in, token renewal, retries) to the small IAdminGraph that the Fleet page and the
    // driver approvals use. Paths start with the version ("beta/deviceManagement/..."); a full graph.microsoft.com address
    // (a nextLink) is used as it is. Every call is independent, so several threads can use one adapter.
    public sealed class AdminGraphClient : IAdminGraph
    {
        readonly IGraphClient graph;

        public AdminGraphClient(IGraphClient graph)
        {
            if (graph == null) throw new ArgumentNullException("graph");
            this.graph = graph;
        }

        // The id of the tenant of the sign-in, or null.
        public string TenantId { get { return graph.TenantId; } }

        public string Get(string pathOrUrl, CancellationToken c)
        {
            return Send("GET", pathOrUrl, null, c);
        }

        public string Post(string pathOrUrl, string json, CancellationToken c)
        {
            return Send("POST", pathOrUrl, json ?? "{}", c);
        }

        // 1.5 (E)
        public string Patch(string pathOrUrl, string json, CancellationToken c)
        {
            return Send("PATCH", pathOrUrl, json ?? "{}", c);
        }

        string Send(string method, string pathOrUrl, string body, CancellationToken c)
        {
            GraphResponse r = graph.Send(method, ToGraphPath(pathOrUrl), body, null, c);
            if (r == null) throw new AdminGraphException(0, "Microsoft Graph gave no answer.");
            if (r.Ok) return r.Text ?? "";
            throw new AdminGraphException(r.Status, MessageOf(r), r.Text, Math.Max(0, r.RetryAfterSeconds));
        }

        // "beta/deviceManagement/x" becomes "/beta/deviceManagement/x"; a full address stays.
        public static string ToGraphPath(string pathOrUrl)
        {
            string p = (pathOrUrl ?? "").Trim();
            if (p.Length == 0) throw new ArgumentException("There is no address to call.");
            if (p.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || p.StartsWith("/", StringComparison.Ordinal)) return p;
            return "/" + p;
        }

        // The service's own text when it gave one, else the status.
        public static string MessageOf(GraphResponse r)
        {
            string text = "Microsoft Graph answered with HTTP " + r.Status + ".";
            try
            {
                Dictionary<string, object> d = AdminJson.Obj(AdminJson.Parse(r.Text));
                Dictionary<string, object> e = d == null ? null : AdminJson.Obj(AdminJson.Get(d, "error"));
                string m = e == null ? null : AdminJson.Str(e, "message");
                if (!string.IsNullOrEmpty(m)) text = m;
            }
            catch (FormatException) { }
            return text;
        }

        // A client for the signed-in account of this run, or a GraphException that says to sign in.
        public static IAdminGraph ForSignedInAccount(Action<string> log)
        {
            Func<Action<string>, IAdminGraph> o = Override;
            if (o != null) return o(log);
            Account a = Account.Current;
            if (a == null || !a.SignedIn) throw new GraphException("You are not signed in. Sign in first.");
            GraphClient g = new GraphClient(a);
            g.Log = log;
            return new AdminGraphClient(g);
        }

        // The tenant id of the sign-in, for the cache file name; null when not signed in.
        public static string CurrentTenantId()
        {
            Func<string> o = TenantOverride;
            if (o != null) return o();
            Account a = Account.Current;
            if (a != null && a.SignedIn && !string.IsNullOrEmpty(a.TenantId)) return a.TenantId;
            return null;
        }

        // Tests and the demo replace the client and the tenant.
        public static Func<Action<string>, IAdminGraph> Override;
        public static Func<string> TenantOverride;
    }
}
