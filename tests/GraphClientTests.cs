namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;

    // Host checks, retries, error texts, the Graph client with a fake network, and the blob address helpers.
    public static class GraphClientTests
    {
        const string Tenant = "0f9e8d7c-6b5a-4938-8271-a0b1c2d3e4f5";

        sealed class FakeEndpoint : ITokenEndpoint
        {
            public readonly List<string> Calls = new List<string>();
            public readonly Queue<string> Answers = new Queue<string>();

            public int DelayMs;

            public Dictionary<string, object> Post(string url, string form)
            {
                string answer;
                lock (Calls)
                {
                    Calls.Add(url + " " + form);
                    answer = Answers.Dequeue();
                }
                if (DelayMs > 0) Thread.Sleep(DelayMs);
                return Json.Parse(answer) as Dictionary<string, object>;
            }
        }

        public static void Run()
        {
            Hosts();
            GroupSearch();
            ConcurrentRefresh();
            LogPaths();
            Retries();
            Errors();
            Client();
            BlobHelpers();
        }

        static void GroupSearch()
        {
            T.Equal("/v1.0/groups?$search=%22displayName%3Asales%22&$select=id,displayName,description&$top=25", IntuneApps.GroupSearchUrl("sales"), "a plain search text");
            string u = IntuneApps.GroupSearchUrl("sa\"les\\ x");
            T.Equal("/v1.0/groups?$search=%22displayName%3Asales%20x%22&$select=id,displayName,description&$top=25", u, "quotes and backslashes are removed");
            T.Check(IntuneApps.GroupSearchUrl("\"\"") == null && IntuneApps.GroupSearchUrl("  ") == null && IntuneApps.GroupSearchUrl(null) == null, "nothing left to search for gives null");
        }

        static void ConcurrentRefresh()
        {
            FakeEndpoint ep = new FakeEndpoint();
            Account acc = SignedIn(ep);
            int before = ep.Calls.Count;
            acc.ExpireAccessToken();
            ep.Answers.Enqueue("{\"access_token\":\"AT9\",\"refresh_token\":\"RT9\",\"expires_in\":3600}");
            ep.Answers.Enqueue("{\"access_token\":\"AT10\",\"refresh_token\":\"RT10\",\"expires_in\":3600}");
            ep.DelayMs = 200;
            string[] got = new string[4];
            Thread[] ts = new Thread[4];
            for (int i = 0; i < ts.Length; i++)
            {
                int k = i;
                ts[i] = new Thread(delegate () { got[k] = acc.AccessToken(); });
                ts[i].Start();
            }
            for (int i = 0; i < ts.Length; i++) ts[i].Join();
            T.Equal(1, ep.Calls.Count - before, "four threads that need a new token renew it once");
            T.Check(got[0] == "AT9" && got[1] == "AT9" && got[2] == "AT9" && got[3] == "AT9", "every thread gets the renewed token");
        }

        static void Hosts()
        {
            T.Check(NetSafety.IsTokenUrl("https://graph.microsoft.com/beta/x") && NetSafety.IsTokenUrl("https://login.microsoftonline.com/t/oauth2/v2.0/token"), "token hosts");
            T.Check(!NetSafety.IsTokenUrl("http://graph.microsoft.com/beta/x") && !NetSafety.IsTokenUrl("https://graph.microsoft.com.example.net/x"), "http and look-alike hosts are refused");
            T.Check(!NetSafety.IsTokenUrl("https://user@graph.microsoft.com/x") && !NetSafety.IsTokenUrl("https://graph.microsoft.com:8443/x") && !NetSafety.IsTokenUrl(null), "user name, port and null are refused");
            T.Check(NetSafety.IsGraphUrl("https://graph.microsoft.com/v1.0/groups") && !NetSafety.IsGraphUrl("https://login.microsoftonline.com/x"), "IsGraphUrl");
            T.Check(NetSafety.IsBlobUrl("https://examplestore.blob.core.windows.net/c/f?sv=1&sig=x"), "a blob address");
            T.Check(!NetSafety.IsBlobUrl("http://examplestore.blob.core.windows.net/c/f") && !NetSafety.IsBlobUrl("https://blob.core.windows.net/c") && !NetSafety.IsBlobUrl("https://examplestore.blob.core.windows.net.example.net/c") && !NetSafety.IsBlobUrl("https://graph.microsoft.com/x"), "other addresses are not blob addresses");
            T.Check(!NetSafety.IsBlobUrl("https://u:p@examplestore.blob.core.windows.net/c") && !NetSafety.IsBlobUrl("https://examplestore.blob.core.windows.net:444/c") && !NetSafety.IsBlobUrl("https://evilblob.core.windows.net/c"), "user name, port and a name that only ends the same way are refused");
        }

        static void LogPaths()
        {
            T.Equal("/beta/deviceAppManagement/mobileApps", NetSafety.LogPath("https://graph.microsoft.com/beta/deviceAppManagement/mobileApps"), "no query");
            T.Equal("/v1.0/groups?$search&$select&$top", NetSafety.LogPath("https://graph.microsoft.com/v1.0/groups?$search=%22displayName%3Asecret%22&$select=id&$top=25"), "query names only");
            T.Equal("/c/f?sv&sig", NetSafety.LogPath("https://examplestore.blob.core.windows.net/c/f?sv=2020&sig=SECRET"), "a SAS signature is not logged");
        }

        static void Retries()
        {
            DateTime now = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);
            T.Check(Retry.IsRetryable(429) && Retry.IsRetryable(503) && Retry.IsRetryable(502) && Retry.IsRetryable(504) && !Retry.IsRetryable(500) && !Retry.IsRetryable(404), "retryable statuses");
            T.Equal(7.0, Retry.ParseRetryAfter("7", now).Value.TotalSeconds, "Retry-After seconds");
            T.Equal(30.0, Retry.ParseRetryAfter("Tue, 15 Dec 2026 10:00:30 GMT", now).Value.TotalSeconds, "Retry-After date");
            T.Check(Retry.ParseRetryAfter("soon", now) == null && Retry.ParseRetryAfter(null, now) == null && Retry.ParseRetryAfter("999999", now) == null, "bad Retry-After values");
            Random rng = new Random(1);
            T.Check(Retry.Delay(0, null, TimeSpan.Zero, rng).Value.TotalSeconds >= 2, "first wait is at least 2 s");
            T.Check(Retry.Delay(4, null, TimeSpan.Zero, rng) == null, "the fifth attempt is the last");
            T.Check(Retry.Delay(0, TimeSpan.FromSeconds(120), TimeSpan.Zero, rng) == null, "a wait over the budget gives up");
            T.Check(Retry.Delay(1, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(55), rng) == null, "what is left of the budget counts");
        }

        static void Errors()
        {
            T.Check(GraphErrors.Explain(403, "Forbidden", "create the app", SignInConfig.AppsPermission).Contains("DeviceManagementApps.ReadWrite.All") &&
                GraphErrors.Explain(403, null, "create the app", null).Contains("Intune role"), "403 names the permission and the role");
            T.Check(GraphErrors.Explain(400, "The displayName is too long.", "create the app", null).Contains("The displayName is too long."), "400 shows the message of Intune");
            T.Check(GraphErrors.Explain(401, null, "x", null).Contains("Sign in again"), "401");
            T.Check(GraphErrors.Explain(429, null, "create the app", null).Contains("busy") && GraphErrors.Explain(503, null, "create the app", null).Contains("503"), "429 and 503");
            T.Check(GraphErrors.Explain(500, "{\"error\":{}}", "create the app", null).IndexOf('{') < 0, "JSON is never shown");
            T.Check(GraphErrors.Explain(302, null, "create the app", null).Contains("another address"), "a redirect");
            GraphResponse r = new GraphResponse();
            r.Status = 400;
            r.Json = Json.Parse("{\"error\":{\"code\":\"BadRequest\",\"message\":\"Bad thing.\"}}") as Dictionary<string, object>;
            T.Equal("Bad thing.", GraphErrors.ServiceMessage(r), "the message of an error answer");
            T.Check(GraphErrors.Sentence(new GraphException("Plain words.")) == "Plain words." && GraphErrors.Sentence(new Exception("{\"a\":1}")) == "Intune could not be reached.", "sentence");
            T.Equal("", GraphErrors.Join(null, 50), "join of nothing");
            T.Equal("A. B.", GraphErrors.Join(new string[] { "A.", "B." }, 50), "join");
        }

        sealed class Net
        {
            public readonly List<string> Seen = new List<string>();
            public readonly List<string> Tokens = new List<string>();
            public readonly Queue<RawReply> Replies = new Queue<RawReply>();
            public readonly List<TimeSpan> Waits = new List<TimeSpan>();
            public readonly List<string> Log = new List<string>();

            public RawReply Next(int status, string text)
            {
                RawReply r = new RawReply();
                r.Status = status;
                r.Text = text;
                Replies.Enqueue(r);
                return r;
            }

            public GraphClient Client(Account a)
            {
                GraphClient c = new GraphClient(a);
                c.Transport = delegate (string method, string url, string token, string body, IDictionary<string, string> headers, CancellationToken cancel)
                {
                    Seen.Add(method + " " + url + (body == null ? "" : " " + body));
                    Tokens.Add(token);
                    return Replies.Dequeue();
                };
                c.Pause = delegate (TimeSpan w, CancellationToken cancel) { Waits.Add(w); };
                c.Log = delegate (string l) { Log.Add(l); };
                return c;
            }
        }

        static Account SignedIn(FakeEndpoint ep)
        {
            Account a = new Account(ep, null, null, Tenant);
            string id = Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"preferred_username\":\"alex@example.onmicrosoft.com\",\"tid\":\"" + Tenant + "\"}")).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            ep.Answers.Enqueue("{\"device_code\":\"DC\",\"user_code\":\"U\",\"expires_in\":900,\"interval\":1}");
            DeviceCode code = a.Start();
            ep.Answers.Enqueue("{\"access_token\":\"AT1\",\"refresh_token\":\"RT1\",\"expires_in\":3600,\"id_token\":\"e30." + id + ".s\"}");
            a.Wait(code, null, delegate (int s) { return false; });
            return a;
        }

        static void Client()
        {
            FakeEndpoint ep = new FakeEndpoint();
            Account acc = SignedIn(ep);
            Net net = new Net();
            GraphClient g = net.Client(acc);
            T.Check(g.TenantId == Tenant && g.Upn == "alex@example.onmicrosoft.com", "tenant and user of the account");

            RawReply ok = net.Next(201, "{\"id\":\"app-1\"}");
            ok.Headers["request-id"] = "req-123";
            GraphResponse r = g.Send("POST", "/beta/deviceAppManagement/mobileApps?$select=id", "{\"a\":1}", null, CancellationToken.None);
            T.Equal("POST https://graph.microsoft.com/beta/deviceAppManagement/mobileApps?$select=id {\"a\":1}", net.Seen[0], "a path becomes a Graph address");
            T.Check(r.Status == 201 && r.Ok && Json.Text(r.Json["id"]) == "app-1" && r.RequestId == "req-123", "status, body and request id");
            T.Equal("AT1", net.Tokens[0], "the token is sent");
            T.Check(net.Log.Count == 1 && net.Log[0] == "POST /beta/deviceAppManagement/mobileApps?$select -> 201 (request-id req-123)", "log line has method, path without values, status and request id: " + net.Log[0]);

            net.Next(204, "");
            r = g.Send("PATCH", "https://graph.microsoft.com/beta/deviceAppManagement/mobileApps/x", "{}", null, CancellationToken.None);
            T.Check(r.Status == 204 && r.Json == null, "an empty answer has no Json");

            // 401 renews the token once and repeats the call.
            net.Next(401, "{\"error\":{\"message\":\"expired\"}}");
            net.Next(200, "{\"ok\":true}");
            ep.Answers.Enqueue("{\"access_token\":\"AT2\",\"refresh_token\":\"RT2\",\"expires_in\":3600}");
            r = g.Send("GET", "/beta/x", null, null, CancellationToken.None);
            T.Check(r.Status == 200 && net.Tokens[net.Tokens.Count - 1] == "AT2" && net.Tokens[net.Tokens.Count - 2] == "AT1", "401 renews the token once and repeats the call");
            net.Next(401, "{}");
            net.Next(401, "{}");
            ep.Answers.Enqueue("{\"access_token\":\"AT3\",\"refresh_token\":\"RT3\",\"expires_in\":3600}");
            r = g.Send("GET", "/beta/x", null, null, CancellationToken.None);
            T.Check(r.Status == 401, "a second 401 is given back, not repeated forever");

            // 503 with Retry-After, then success.
            RawReply busy = net.Next(503, "");
            busy.Headers["Retry-After"] = "3";
            net.Next(200, "{}");
            int before = net.Waits.Count;
            r = g.Send("GET", "/beta/x", null, null, CancellationToken.None);
            T.Check(r.Status == 200 && net.Waits.Count == before + 1 && net.Waits[before].TotalSeconds >= 3 && net.Waits[before].TotalSeconds < 7, "503 waits for Retry-After and tries again");

            // Keeps failing: gives the last answer when the tries are used up.
            for (int i = 0; i < 6; i++) net.Next(429, "");
            net.Waits.Clear();
            r = g.Send("GET", "/beta/x", null, null, CancellationToken.None);
            T.Check(r.Status == 429 && net.Waits.Count == Retry.MaxAttempts - 1, "the last 429 is given back after " + (Retry.MaxAttempts - 1) + " waits, got " + net.Waits.Count);
            net.Replies.Clear();

            // A POST is not tried again on 502 or 504 (the app may exist already), but is on 503 and 429.
            net.Replies.Clear();
            net.Next(504, "");
            net.Next(201, "{\"id\":\"app-2\"}");
            net.Waits.Clear();
            int seenBefore = net.Seen.Count;
            r = g.Send("POST", "/beta/deviceAppManagement/mobileApps", "{}", null, CancellationToken.None);
            T.Check(r.Status == 504 && net.Seen.Count == seenBefore + 1 && net.Waits.Count == 0, "a POST is not repeated after a 504");
            net.Replies.Clear();
            net.Next(502, "");
            net.Next(201, "{}");
            r = g.Send("POST", "/beta/deviceAppManagement/mobileApps", "{}", null, CancellationToken.None);
            T.Check(r.Status == 502, "a POST is not repeated after a 502");
            net.Replies.Clear();
            net.Next(503, "");
            net.Next(201, "{}");
            r = g.Send("POST", "/beta/deviceAppManagement/mobileApps", "{}", null, CancellationToken.None);
            T.Check(r.Status == 201, "a POST is repeated after a 503");
            net.Replies.Clear();
            net.Next(504, "");
            net.Next(200, "{}");
            r = g.Send("GET", "/beta/x", null, null, CancellationToken.None);
            T.Check(r.Status == 200, "a GET is still repeated after a 504");
            T.Check(Retry.IsRetryable("POST", 429) && !Retry.IsRetryable("POST", 502) && !Retry.IsRetryable("post", 504) && Retry.IsRetryable("GET", 504), "retry rule per method");
            net.Replies.Clear();

            // A redirect is given back, not followed.
            RawReply moved = net.Next(302, "");
            moved.Headers["Location"] = "https://example.net/x";
            r = g.Send("GET", "/beta/x", null, null, CancellationToken.None);
            T.Check(r.Status == 302 && r.Location == "https://example.net/x", "a redirect is given back with its Location");

            // Other hosts never get the token.
            bool threw = false;
            try { g.Send("GET", "https://example.net/beta/x", null, null, CancellationToken.None); } catch (GraphException) { threw = true; }
            T.Check(threw, "an address on another host is refused");
            threw = false;
            try { g.Send("GET", "https://graph.microsoft.com.example.net/x", null, null, CancellationToken.None); } catch (GraphException) { threw = true; }
            T.Check(threw, "a look-alike host is refused");
            string nextLink = "https://graph.microsoft.com/beta/deviceAppManagement/mobileApps?$skiptoken=abc";
            net.Next(200, "{}");
            T.Check(g.Send("GET", nextLink, null, null, CancellationToken.None).Ok && net.Seen[net.Seen.Count - 1].EndsWith(nextLink), "a nextLink on Graph is followed");

            // The network is down.
            net.Next(0, null);
            threw = false;
            try { g.Send("GET", "/beta/x", null, null, CancellationToken.None); } catch (GraphException ex) { threw = ex.Message.Contains("graph.microsoft.com") && ex.Message.Contains("proxy"); }
            T.Check(threw, "no answer: a GraphException that names the host and the proxy");

            // Cancel.
            CancellationTokenSource cts = new CancellationTokenSource();
            cts.Cancel();
            threw = false;
            try { g.Send("GET", "/beta/x", null, null, cts.Token); } catch (OperationCanceledException) { threw = true; }
            T.Check(threw, "a cancelled call stops");

            // Not signed in.
            Account none = new Account(new FakeEndpoint(), null, null, Tenant);
            GraphClient g2 = net.Client(none);
            threw = false;
            try { g2.Send("GET", "/beta/x", null, null, CancellationToken.None); } catch (GraphException ex) { threw = ex.Message.Contains("Not signed in"); }
            T.Check(threw, "a call without a sign-in says so");
        }

        static void BlobHelpers()
        {
            T.Equal("MDAwMA==", HttpBlobTransport.BlockId(0), "block id 0");
            T.Equal("MDAwMQ==", HttpBlobTransport.BlockId(1), "block id 1");
            T.Equal("MDAxMg==", HttpBlobTransport.BlockId(12), "block id 12");
            T.Equal("https://s.blob.core.windows.net/c/f?sv=1&sig=x&comp=block&blockid=MDAwMA%3D%3D", HttpBlobTransport.BlockUrl("https://s.blob.core.windows.net/c/f?sv=1&sig=x", "MDAwMA=="), "block address");
            T.Equal("https://s.blob.core.windows.net/c/f?comp=blocklist", HttpBlobTransport.BlockListUrl("https://s.blob.core.windows.net/c/f"), "block list address without a query");
            T.Equal("<?xml version=\"1.0\" encoding=\"utf-8\"?><BlockList><Latest>MDAwMA==</Latest><Latest>MDAwMQ==</Latest></BlockList>",
                HttpBlobTransport.BlockListXml(new string[] { "MDAwMA==", "MDAwMQ==" }), "block list XML");
            HttpBlobTransport t = new HttpBlobTransport();
            bool threw = false;
            try { t.PutBlock("https://example.net/c/f?sig=x", "MDAwMA==", new byte[4], 4, CancellationToken.None); } catch (GraphException) { threw = true; }
            T.Check(threw, "Put Block refuses a host that is not Azure storage, before any network call");
            threw = false;
            try { t.PutBlockList("http://s.blob.core.windows.net/c/f?sig=x", new string[] { "a" }, CancellationToken.None); } catch (GraphException) { threw = true; }
            T.Check(threw, "Put Block List refuses http");
        }
    }
}
