namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;

    // The central store: names, the folder store on a temporary folder, and the Azure store against a fake wire.
    public static class CentralStoreTests
    {
        const string Account = "https://contosopatchvice.blob.core.windows.net";

        public sealed class FakeHttp : ICentralHttp
        {
            public sealed class Call
            {
                public string Method, Url, Body;
                public Dictionary<string, string> Headers;
            }

            public readonly List<Call> Calls = new List<Call>();
            public readonly Queue<CentralHttpReply> Replies = new Queue<CentralHttpReply>();

            public FakeHttp Add(int status, string body, params string[] headers)
            {
                CentralHttpReply r = new CentralHttpReply();
                r.Status = status;
                r.Body = body;
                for (int i = 0; i + 1 < headers.Length; i += 2) r.Headers[headers[i]] = headers[i + 1];
                Replies.Enqueue(r);
                return this;
            }

            public CentralHttpReply Send(string method, string url, IDictionary<string, string> headers, byte[] body)
            {
                Call c = new Call();
                c.Method = method;
                c.Url = url;
                c.Headers = new Dictionary<string, string>(headers, StringComparer.OrdinalIgnoreCase);
                c.Body = body == null ? null : Encoding.UTF8.GetString(body);
                Calls.Add(c);
                return Replies.Dequeue();
            }
        }

        static Exception Thrown(Action a)
        {
            try { a(); return null; }
            catch (Exception ex) { return ex; }
        }

        static string NewStore()
        {
            string root = Path.Combine(Path.GetTempPath(), "pv-central-" + Guid.NewGuid().ToString("N"));
            foreach (string f in new string[] { "status", "control", "config" }) Directory.CreateDirectory(Path.Combine(root, f));
            return root;
        }

        public static void TestNames()
        {
            T.Check(CentralNames.IsValid(CentralPart.Status, "PC-0123.json") && CentralNames.IsValid(CentralPart.Status, "PC_1.json"), "computer names");
            string[] bad = { null, "", "pc-0123.json", "PC 1.json", "PC.1.json", "..json", "..", "../PC.json", "..\\PC.json", "A/B.json", "A\\B.json",
                "PC.json\n", "PC.txt", "PC", "CON.json", "nul.json", "LPT1.json", "C:PC.json", "PC.json:stream", new string('A', 64) + ".json", "PC%2F.json" };
            foreach (string n in bad)
            {
                T.Check(!CentralNames.IsValid(CentralPart.Status, n), "not a report name: " + n);
                if (n != "pc-0123.json") T.Check(!CentralNames.IsValid(CentralPart.Control, n) || n == new string('A', 64) + ".json", "not a control name: " + n);
            }
            T.Check(CentralNames.IsValid(CentralPart.Control, CentralNames.Approvals) && CentralNames.IsValid(CentralPart.Control, CentralNames.Holds), "control files");
            T.Check(CentralNames.IsValid(CentralPart.Config, CentralNames.Settings) && CentralNames.IsValid(CentralPart.Config, CentralNames.Description), "config files");
            T.Equal(HoldFeed.FileName, CentralNames.Holds, "the hold file of 1.4");
        }

        public static void TestLocation()
        {
            T.Equal(CentralLocationKind.None, CentralLocation.KindOf("  "), "nothing set");
            T.Equal(CentralLocationKind.Azure, CentralLocation.KindOf(Account + "/"), "an account");
            T.Equal(CentralLocationKind.Invalid, CentralLocation.KindOf("https://contosopv.blob.core.usgovcloudapi.net"), "only the public cloud for now");   // 1.5 (I)
            T.Equal(CentralLocationKind.Folder, CentralLocation.KindOf(Path.GetTempPath()), "a folder");
            string[] bad = { "http://contosopatchvice.blob.core.windows.net", Account + ":8443", "https://user@contosopatchvice.blob.core.windows.net",
                Account + "/pv-status", Account + "?sv=1", "https://blob.core.windows.net", "https://a.b.blob.core.windows.net",
                "https://contosopatchvice.blob.core.windows.net.contoso.example", "https://contoso.example", "relative\\folder", "c|d" };
            foreach (string b in bad) T.Equal(CentralLocationKind.Invalid, CentralLocation.KindOf(b), b);
            T.Check(Thrown(delegate { CentralLocation.Open(null, null, null); }) is CentralNotSetUpException, "nothing to open");
            T.Check(Thrown(delegate { CentralLocation.Open("https://contoso.example", null, null); }) is CentralException, "another host is not opened");
            T.Equal("from-policy", CentralSettingsKeys.ResolveStore("from-policy", "from-setting"), "the policy wins");
            T.Equal("from-setting", CentralSettingsKeys.ResolveStore(" ", "from-setting"), "else the setting");
            T.Check(CentralSettingsKeys.ResolveStore(null, "") == null, "else nothing");
        }

        public static void TestPolicies()
        {
            Func<string, object> saved = Policy.Source;
            try
            {
                Policy.Source = delegate (string n) { return n == "CentralStore" ? " " + Account + " " : n == "CentralClientId" ? "c" : n == "CentralTenant" ? "t" : null; };
                T.Equal(Account, Policy.CentralStore, "CentralStore");
                T.Equal("c", Policy.CentralClientId, "CentralClientId");
                T.Equal("t", Policy.CentralTenant, "CentralTenant");
                T.Equal(Account, CentralSettingsKeys.CurrentStore(), "the store in use");
            }
            finally { Policy.Source = saved; }
        }

        public static void TestFolderStore()
        {
            string root = NewStore();
            try
            {
                FolderCentralStore s = new FolderCentralStore(root);
                T.Check(s.Describe().Contains(root), "describes itself");
                T.Check(s.Read(CentralPart.Control, CentralNames.Holds) == null, "a missing file is null");
                s.Write(CentralPart.Control, CentralNames.Holds, "one æ", null);
                CentralFile f = s.Read(CentralPart.Control, CentralNames.Holds);
                T.Equal("one æ", f.Text, "read back");
                T.Check(f.ETag != null && f.ModifiedUtc.Year > 2000, "has a version");
                T.Check(Thrown(delegate { s.Write(CentralPart.Control, CentralNames.Holds, "two", null); }) is CentralConflictException, "exists already");
                s.Write(CentralPart.Control, CentralNames.Holds, "three", f.ETag);
                T.Equal("three", s.Read(CentralPart.Control, CentralNames.Holds).Text, "replaced");
                T.Check(Thrown(delegate { s.Write(CentralPart.Control, CentralNames.Holds, "four", f.ETag); }) is CentralConflictException, "an old version is a conflict");
                T.Equal("three", s.Read(CentralPart.Control, CentralNames.Holds).Text, "nothing was written");
                T.Equal(1, Directory.GetFiles(s.FolderOf(CentralPart.Control)).Length, "no temporary or lock file is left");

                // Somebody else holds the lock.
                using (new FileStream(Path.Combine(s.FolderOf(CentralPart.Control), CentralNames.Holds + ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                    T.Check(Thrown(delegate { s.Write(CentralPart.Control, CentralNames.Holds, "x", s.Read(CentralPart.Control, CentralNames.Holds).ETag); }) is CentralConflictException, "a locked file is a conflict");

                File.WriteAllText(Path.Combine(s.FolderOf(CentralPart.Status), "PC-0123.json"), "{}");
                File.WriteAllText(Path.Combine(s.FolderOf(CentralPart.Status), "PC-0123.json.tmp"), "{}");
                File.WriteAllText(Path.Combine(s.FolderOf(CentralPart.Status), "pc 1.json"), "{}");
                Directory.CreateDirectory(Path.Combine(s.FolderOf(CentralPart.Status), "DIR.json"));
                List<CentralEntry> l = s.List(CentralPart.Status);
                T.Check(l.Count == 1 && l[0].Name == "PC-0123.json" && l[0].Size == 2, "only proper reports are listed");
                s.Delete(CentralPart.Status, "PC-0123.json");
                s.Delete(CentralPart.Status, "PC-0123.json");
                T.Equal(0, s.List(CentralPart.Status).Count, "deleted, and deleting again is fine");

                T.Check(Thrown(delegate { s.Read(CentralPart.Config, "..\\x.json"); }) is CentralException, "read checks the name");
                T.Check(Thrown(delegate { s.Write(CentralPart.Config, "../x.json", "", null); }) is CentralException, "write checks the name");
                T.Check(Thrown(delegate { s.Delete(CentralPart.Status, "../control/" + CentralNames.Holds); }) is CentralException, "delete checks the name");
                T.Check(Thrown(delegate { s.Write(CentralPart.Config, "a.json", new string('a', CentralSettings.MaxBytes + 1), null); }) is CentralException, "too large to write");
                File.WriteAllText(Path.Combine(s.FolderOf(CentralPart.Config), "b.json"), new string('a', CentralSettings.MaxBytes + 1));
                T.Check(Thrown(delegate { s.Read(CentralPart.Config, "b.json"); }) is CentralException, "too large to read");

                // A folder in the place of the lock file is refused by the system the way a missing right is.
                Directory.CreateDirectory(Path.Combine(s.FolderOf(CentralPart.Config), CentralNames.Settings + ".lock"));
                Exception no = Thrown(delegate { s.Write(CentralPart.Config, CentralNames.Settings, "{}", null); });
                T.Check(no is CentralDeniedException && no.Message.Contains("Admins"), "refused: " + no);

                Directory.Delete(s.FolderOf(CentralPart.Status), true);
                T.Check(Thrown(delegate { s.List(CentralPart.Status); }) is CentralNotSetUpException, "a missing folder");
                T.Check(Thrown(delegate { s.Read(CentralPart.Status, "PC.json"); }) is CentralNotSetUpException, "a missing folder on read");
                T.Check(Thrown(delegate { s.Write(CentralPart.Status, "PC.json", "", null); }) is CentralNotSetUpException, "a missing folder on write");
            }
            finally { Directory.Delete(root, true); }
        }

        static AzureCentralStore Azure(FakeHttp http)
        {
            return new AzureCentralStore(Account, delegate { return "token1"; }, http);
        }

        public static void TestAzureReadWriteDelete()
        {
            FakeHttp h = new FakeHttp();
            AzureCentralStore s = Azure(h);
            h.Add(200, "\uFEFF{\"a\":1}", "ETag", "\"0x1\"", "Last-Modified", "Wed, 23 Dec 2026 09:30:00 GMT");
            CentralFile f = s.Read(CentralPart.Control, CentralNames.Approvals);
            T.Equal("{\"a\":1}", f.Text, "text");
            T.Equal("\"0x1\"", f.ETag, "etag");
            T.Equal(new DateTime(2026, 12, 23, 9, 30, 0, DateTimeKind.Utc), f.ModifiedUtc, "time");
            FakeHttp.Call c = h.Calls[0];
            T.Equal("GET " + Account + "/pv-control/PatchVice-approvals.json", c.Method + " " + c.Url, "get");
            T.Equal("Bearer token1", c.Headers["Authorization"], "bearer");
            T.Equal("2021-08-06", c.Headers["x-ms-version"], "version");
            T.Check(c.Headers["x-ms-date"].EndsWith("GMT"), "date");

            h.Add(201, "");
            s.Write(CentralPart.Config, CentralNames.Settings, "{}", null);
            c = h.Calls[1];
            T.Check(c.Method == "PUT" && c.Url == Account + "/pv-config/PatchVice-settings.json" && c.Body == "{}", "put");
            T.Check(c.Headers["x-ms-blob-type"] == "BlockBlob" && c.Headers["If-None-Match"] == "*" && !c.Headers.ContainsKey("If-Match"), "create only");
            h.Add(201, "");
            s.Write(CentralPart.Config, CentralNames.Settings, "{}", "\"0x1\"");
            T.Check(h.Calls[2].Headers["If-Match"] == "\"0x1\"" && !h.Calls[2].Headers.ContainsKey("If-None-Match"), "replace that version");

            h.Add(202, "");
            s.Delete(CentralPart.Status, "PC-0123.json");
            T.Equal("DELETE " + Account + "/pv-status/PC-0123.json", h.Calls[3].Method + " " + h.Calls[3].Url, "delete");
            h.Add(404, "", "x-ms-error-code", "BlobNotFound");
            s.Delete(CentralPart.Status, "PC-0123.json");
            h.Add(404, "<?xml version=\"1.0\"?><Error><Code>BlobNotFound</Code></Error>");
            T.Check(s.Read(CentralPart.Status, "PC-0123.json") == null, "a missing blob is null");

            foreach (int status in new int[] { 409, 412 })
            {
                h.Add(status, "");
                T.Check(Thrown(delegate { s.Write(CentralPart.Control, "a.json", "{}", "x"); }) is CentralConflictException, "conflict " + status);
            }
            h.Add(404, "<Error><Code>ContainerNotFound</Code></Error>");
            Exception no = Thrown(delegate { s.Read(CentralPart.Config, "a.json"); });
            T.Check(no is CentralNotSetUpException && no.Message.Contains("pv-config"), "no container");
            h.Add(500, "", "x-ms-error-code", "InternalError");
            no = Thrown(delegate { s.Read(CentralPart.Config, "a.json"); });
            T.Check(no != null && no.GetType() == typeof(CentralException) && no.Message.Contains("500"), "another error");
            h.Add(0, null);
            no = Thrown(delegate { s.Read(CentralPart.Config, "a.json"); });
            T.Check(no is CentralException && no.Message.Contains("contosopatchvice.blob.core.windows.net"), "no answer");
            h.Add(200, "{}");
            T.Check(Thrown(delegate { s.Read(CentralPart.Config, "a.json"); }) is CentralException, "no version, no file");

            int calls = h.Calls.Count;
            T.Check(Thrown(delegate { s.Read(CentralPart.Status, "../pv-config/x.json"); }) is CentralException, "name is checked");
            T.Check(Thrown(delegate { s.Write(CentralPart.Config, "a.json", new string('a', CentralSettings.MaxBytes + 1), null); }) is CentralException, "size is checked");
            AzureCentralStore none = new AzureCentralStore(Account, delegate { throw new GraphException("Not signed in."); }, h);
            T.Check(Thrown(delegate { none.Read(CentralPart.Config, "a.json"); }) is CentralDeniedException, "not signed in");
            T.Equal(calls, h.Calls.Count, "nothing was sent for these");
            T.Check(Thrown(delegate { new AzureCentralStore("https://contoso.example", delegate { return "t"; }, h); }) is CentralException, "only a storage account");
            T.Check(Thrown(delegate { new HttpCentralHttp().Send("GET", "https://contoso.example/x", null, null); }) is CentralException, "the real wire refuses other hosts too");
        }

        public static void TestAzureDenied()
        {
            FakeHttp h = new FakeHttp();
            AzureCentralStore s = Azure(h);
            h.Add(403, "", "x-ms-error-code", "AuthorizationPermissionMismatch");
            Exception no = Thrown(delegate { s.Read(CentralPart.Control, "a.json"); });
            T.Check(no is CentralDeniedException && no.Message.Contains("Readers") && !no.Message.Contains("firewall"), "read needs Reader");
            h.Add(403, "");
            no = Thrown(delegate { s.Write(CentralPart.Control, "a.json", "{}", null); });
            T.Check(no is CentralDeniedException && no.Message.Contains("Operators"), "approvals need Operator");
            h.Add(403, "");
            no = Thrown(delegate { s.Write(CentralPart.Config, "a.json", "{}", null); });
            T.Check(no is CentralDeniedException && no.Message.Contains("Admins") && !no.Message.Contains("Operators"), "settings need Admin");
            h.Add(403, "");
            no = Thrown(delegate { s.Delete(CentralPart.Status, "PC.json"); });
            T.Check(no is CentralDeniedException && no.Message.Contains("Admins"), "removing reports needs Admin");
            h.Add(401, "");
            no = Thrown(delegate { s.List(CentralPart.Status); });
            T.Check(no is CentralDeniedException && no.Message.Contains("Sign in again"), "401");
            h.Add(403, "", "x-ms-error-code", "AuthorizationFailure");
            no = Thrown(delegate { s.List(CentralPart.Status); });
            T.Check(no is CentralDeniedException && no.Message.Contains("firewall"), "the firewall is named");
        }

        static string Page(string marker, params string[] names)
        {
            StringBuilder b = new StringBuilder("\uFEFF<?xml version=\"1.0\" encoding=\"utf-8\"?><EnumerationResults ContainerName=\"pv-status\"><Blobs>");
            foreach (string n in names)
                b.Append("<Blob><Name").Append(n.StartsWith("%") ? " Encoded=\"true\"" : "").Append(">").Append(n)
                 .Append("</Name><Properties><Last-Modified>Wed, 23 Dec 2026 09:30:00 GMT</Last-Modified><Content-Length>12</Content-Length></Properties></Blob>");
            return b.Append("</Blobs><NextMarker>").Append(marker).Append("</NextMarker></EnumerationResults>").ToString();
        }

        public static void TestAzureList()
        {
            FakeHttp h = new FakeHttp();
            AzureCentralStore s = Azure(h);
            h.Add(200, Page("next &amp; more", "PC-0001.json", "../evil.json", "a/PC.json", "pc-0009.json", "PC-0002.json.tmp", "%2E%2E.json"));
            h.Add(200, Page("", "PC-0002.json"));
            List<CentralEntry> l = s.List(CentralPart.Status);
            T.Check(l.Count == 2 && l[0].Name == "PC-0001.json" && l[1].Name == "PC-0002.json", "two pages, hostile names left out: " + l.Count);
            T.Check(l[0].Size == 12 && l[0].ModifiedUtc.Year == 2026, "size and time");
            T.Equal(Account + "/pv-status?restype=container&comp=list", h.Calls[0].Url, "first page");
            T.Equal(Account + "/pv-status?restype=container&comp=list&marker=next%20%26%20more", h.Calls[1].Url, "the marker is encoded");

            h.Add(200, Page("same", "PC-0001.json"));
            h.Add(200, Page("same", "PC-0002.json"));
            T.Equal(2, s.List(CentralPart.Status).Count, "a marker that repeats ends the list");

            h.Add(200, "<!DOCTYPE x [<!ENTITY e SYSTEM \"file:///etc/passwd\">]><EnumerationResults><Blobs><Blob><Name>&e;</Name></Blob></Blobs></EnumerationResults>");
            T.Check(Thrown(delegate { s.List(CentralPart.Status); }) is CentralException, "a DTD is refused");
            h.Add(200, "<html>");
            T.Check(Thrown(delegate { s.List(CentralPart.Status); }) is CentralException, "junk is refused");
            h.Add(404, "<Error><Code>ContainerNotFound</Code></Error>");
            T.Check(Thrown(delegate { s.List(CentralPart.Status); }) is CentralNotSetUpException, "no container");
        }
    }
}
