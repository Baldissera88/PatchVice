namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;

    // The description of a store, the role detection on both kinds of store, and the /central command line.
    public static class CentralRoleTests
    {
        const string Account = "https://contosopatchvice.blob.core.windows.net";
        const string A = "aaaaaaaa-0000-4000-8000-000000000001";
        const string O = "bbbbbbbb-0000-4000-8000-000000000002";
        const string R = "cccccccc-0000-4000-8000-000000000003";

        sealed class FakeGraph : IAdminGraph
        {
            public string Answer;
            public Exception Fail;
            public readonly List<string> Calls = new List<string>();

            public string Get(string p, CancellationToken c) { throw new InvalidOperationException("no get expected"); }
            public string Patch(string p, string json, CancellationToken c) { throw new InvalidOperationException("no patch expected"); }

            public string Post(string p, string json, CancellationToken c)
            {
                Calls.Add(p + " " + json);
                if (Fail != null) throw Fail;
                return Answer;
            }
        }

        sealed class FakeRights : IFolderRights
        {
            // Folder name to "r", "rw" or nothing.
            public readonly Dictionary<string, string> Rights = new Dictionary<string, string>();

            public FolderAccess Of(string folder)
            {
                string v;
                Rights.TryGetValue(Path.GetFileName(folder), out v);
                FolderAccess a = new FolderAccess();
                a.Read = v != null && v.Contains("r");
                a.Write = v != null && v.Contains("w");
                return a;
            }
        }

        static CentralDescription Sample()
        {
            CentralDescription d = new CentralDescription();
            d.Name = "Contoso \"PatchVice\"";
            d.TenantId = R;
            d.ClientId = O;
            d.Admins.Id = A; d.Admins.Name = "PatchVice Admins";
            d.Operators.Id = O; d.Operators.Name = "PatchVice Operators";
            d.Readers.Id = R; d.Readers.Name = "PatchVice Readers";
            return d;
        }

        public static void TestDescription()
        {
            string error;
            CentralDescription d = CentralDescription.Parse(Sample().ToJson(), out error);
            T.Check(d != null && error == null, "round trip: " + error);
            T.Check(d.Name == "Contoso \"PatchVice\"" && d.ClientId == O && d.TenantId == R && d.Admins.Id == A && d.Readers.Name == "PatchVice Readers", "values");
            T.Check(CentralDescription.Parse("\uFEFF" + Sample().ToJson(), out error) != null, "a byte order mark is fine");
            string empty = new CentralDescription().ToJson();
            T.Check(CentralDescription.Parse(empty, out error) != null, "a share has no ids");
            string g = "{\"id\":\"" + A + "\",\"name\":\"PatchVice Readers\"}";
            string good = "{\"schema\":1,\"name\":\"n\",\"tenantId\":\"\",\"clientId\":\"" + O + "\",\"groups\":{\"admins\":" + g + ",\"operators\":" + g + ",\"readers\":" + g + "}}";
            T.Check(CentralDescription.Parse(good, out error) != null, "the written form of the architecture");
            string[] bad =
            {
                null, "", "[]", "{}", good.Substring(0, good.Length - 1), good + "x",
                good.Replace("\"schema\":1", "\"schema\":2"),
                good.Replace("\"schema\":1", "\"schema\":1,\"run\":\"x\""),
                good.Replace(A, "not-a-guid"),
                good.Replace("\"readers\"", "\"others\""),
                good.Replace("PatchVice Readers", "a\\nb"),
                good.Replace("PatchVice Readers", new string('a', 300)),
                good.Replace("\"clientId\":\"" + O + "\"", "\"clientId\":1"),
                good + new string(' ', 20000)
            };
            foreach (string b in bad) T.Check(CentralDescription.Parse(b, out error) == null && error != null, "refused: " + (b == null ? "null" : b.Substring(0, Math.Min(60, b.Length))));
        }

        static CentralRoleResult Azure(int status, string body, IAdminGraph graph)
        {
            CentralStoreTests.FakeHttp h = new CentralStoreTests.FakeHttp();
            h.Add(status, body, "ETag", "\"1\"");
            AzureCentralStore s = new AzureCentralStore(Account, delegate { return "t"; }, h);
            CentralRoleResult r = CentralRoles.Detect(s, graph, null, CancellationToken.None);
            T.Check(h.Calls.Count == 1 && h.Calls[0].Method == "GET", "only a read");
            return r;
        }

        static FakeGraph Member(params string[] ids)
        {
            FakeGraph g = new FakeGraph();
            g.Answer = "{\"value\":[" + (ids.Length == 0 ? "" : "\"" + string.Join("\",\"", ids) + "\"") + "]}";
            return g;
        }

        public static void TestAzureRoles()
        {
            string json = Sample().ToJson();
            FakeGraph g = Member(A, O, R);
            CentralRoleResult r = Azure(200, json, g);
            T.Check(r.Role == CentralRole.Admin && !r.Assumed && r.HowFound.Contains("PatchVice Admins") && r.Description.ClientId == O, "admin");
            T.Check(g.Calls.Count == 1 && g.Calls[0].StartsWith("v1.0/me/checkMemberGroups {") && g.Calls[0].Contains("\"groupIds\":[\"" + A + "\",\"" + O + "\",\"" + R + "\"]"), "asks for the three groups");
            T.Equal(CentralRole.Operator, Azure(200, json, Member(O.ToUpperInvariant(), R)).Role, "operator");
            r = Azure(200, json, Member(R));
            T.Check(r.Role == CentralRole.Reader && !r.Assumed, "reader by group");
            r = Azure(200, json, Member());
            T.Check(r.Role == CentralRole.Reader && r.Assumed && r.HowFound.Contains("none of the three"), "in no group");
            r = Azure(200, json, null);
            T.Check(r.Role == CentralRole.Reader && r.Assumed && r.HowFound.Contains("store decides"), "without Graph");
            FakeGraph broken = new FakeGraph();
            broken.Fail = new AdminGraphException(403, "no");
            r = Azure(200, json, broken);
            T.Check(r.Role == CentralRole.Reader && r.Assumed, "Graph refused");
            r = Azure(200, "junk", Member(A));
            T.Check(r.Role == CentralRole.Reader && r.Assumed && r.Description == null && r.HowFound.Contains("not valid"), "a bad description");
            r = Azure(404, "", Member(A));
            T.Check(r.Role == CentralRole.Reader && r.HowFound.Contains("no description file"), "no description");
            r = Azure(403, "", Member(A));
            T.Check(r.Role == CentralRole.None && r.HowFound.Contains("Readers"), "refused");
            r = Azure(404, "<Error><Code>ContainerNotFound</Code></Error>", Member(A));
            T.Check(r.Role == CentralRole.None && r.HowFound.Contains("not set up"), "not set up");
        }

        static CentralRole Share(string root, string control, string config)
        {
            FakeRights f = new FakeRights();
            f.Rights["control"] = control;
            f.Rights["config"] = config;
            CentralRoleResult r = CentralRoles.Detect(new FolderCentralStore(root), null, f, CancellationToken.None);
            T.Check(r.HowFound.Length > 0 && !r.Assumed, "says how");
            return r.Role;
        }

        public static void TestShareRoles()
        {
            string root = Path.Combine(Path.GetTempPath(), "pv-role-" + Guid.NewGuid().ToString("N"));
            foreach (string n in new string[] { "status", "control", "config" }) Directory.CreateDirectory(Path.Combine(root, n));
            try
            {
                int before = Directory.GetFileSystemEntries(root, "*", SearchOption.AllDirectories).Length;
                T.Equal(CentralRole.Admin, Share(root, "rw", "rw"), "admin");
                T.Equal(CentralRole.Operator, Share(root, "rw", "r"), "operator");
                T.Equal(CentralRole.Reader, Share(root, "r", "r"), "reader");
                T.Equal(CentralRole.None, Share(root, null, null), "nothing");
                T.Equal(CentralRole.None, Share(root, "r", null), "one folder only");
                T.Equal(before, Directory.GetFileSystemEntries(root, "*", SearchOption.AllDirectories).Length, "nothing was created");
                Directory.Delete(Path.Combine(root, "config"));
                CentralRoleResult r = CentralRoles.Detect(new FolderCentralStore(root), null, new FakeRights(), CancellationToken.None);
                T.Check(r.Role == CentralRole.None && r.HowFound.Contains("not set up"), "not set up");
            }
            finally { Directory.Delete(root, true); }
        }

        static FolderRule Rule(string sid, bool allow, int rights, bool inherited)
        {
            FolderRule r = new FolderRule();
            r.Sid = sid; r.Allow = allow; r.Rights = rights; r.Inherited = inherited;
            return r;
        }

        public static void TestFolderRules()
        {
            const int ReadAndExecute = 0x1200A9, Modify = 0x1301BF;
            List<string> me = new List<string>(new string[] { "S-1-5-21-1", "S-1-5-21-2" });
            List<FolderRule> l = new List<FolderRule>();
            T.Check(!FolderRules.Evaluate(l, me).Read, "no rules, no rights");
            l.Add(Rule("S-1-5-21-9", true, Modify, false));
            T.Check(!FolderRules.Evaluate(l, me).Read, "another group does not count");
            l.Add(Rule("S-1-5-21-2", true, ReadAndExecute, false));
            FolderAccess a = FolderRules.Evaluate(l, me);
            T.Check(a.Read && !a.Write, "read only");
            FolderRule only = Rule("S-1-5-21-1", true, Modify, false);
            only.InheritOnly = true;
            l.Add(only);
            T.Check(!FolderRules.Evaluate(l, me).Write, "a rule for the content only does not count");
            l.Add(Rule("S-1-5-21-1", true, Modify, true));
            T.Check(FolderRules.Evaluate(l, me).Write, "write");
            l.Add(Rule("S-1-5-21-2", false, 0x2, true));
            T.Check(!FolderRules.Evaluate(l, me).Write, "an inherited deny beats an inherited allow");
            l.Add(Rule("S-1-5-21-1", true, Modify, false));
            T.Check(FolderRules.Evaluate(l, me).Write, "an own allow beats an inherited deny");
            l.Add(Rule("S-1-5-21-2", false, 0x2, false));
            T.Check(!FolderRules.Evaluate(l, me).Write, "an own deny beats everything");
            List<FolderRule> g = new List<FolderRule>();
            g.Add(Rule("S-1-5-21-1", true, 0x10000000, false));
            a = FolderRules.Evaluate(g, me);
            T.Check(a.Read && a.Write, "generic all");
        }

        static int Cli(CentralCli.Deps deps, List<string> said, params string[] args)
        {
            said.Clear();
            return CentralCli.Run(args, deps, said.Add);
        }

        public static void TestCommandLine()
        {
            T.Check(PatchVice.Cli.Handles(new string[] { "/central" }) && CentralCli.Handles(new string[] { "-Central" }) && !CentralCli.Handles(new string[] { "/scan" }), "handled");
            T.Check(PatchCli.Usage().Contains("/central /setup azure|share /out <file>"), "usage");
            List<string> said = new List<string>();
            CentralCli.Deps d = new CentralCli.Deps();
            d.Store = delegate { return null; };
            T.Equal(PatchCli.ExitFailed, Cli(d, said, "/central"), "nothing set");
            T.Check(said[0].Contains("No central store"), "says so");
            d.Store = delegate { return "https://contoso.example/?sig=SECRET"; };
            Cli(d, said, "/central", "/status");
            T.Check(!string.Join(" ", said.ToArray()).Contains("SECRET"), "an unusable address is not repeated");
            d.Store = delegate { return Account; };
            d.Open = delegate { return null; };
            T.Equal(PatchCli.ExitFailed, Cli(d, said, "/central"), "not signed in");
            T.Check(said[1].Contains("Not signed in"), "says so");
            CentralStoreTests.FakeHttp h = new CentralStoreTests.FakeHttp();
            h.Add(200, Sample().ToJson(), "ETag", "\"1\"");
            d.Open = delegate (string l) { return new AzureCentralStore(l, delegate { return "t"; }, h); };
            d.Graph = delegate { return Member(O); };
            T.Equal(PatchCli.ExitOk, Cli(d, said, "/central"), "status");
            T.Check(said[0] == "Central store: " + Account && said[1] == "Role: Operator", "store and role");

            T.Equal(PatchCli.ExitFailed, Cli(d, said, "/central", "/setup", "gcp", "/out", "x.ps1"), "unknown kind");
            T.Equal(PatchCli.ExitFailed, Cli(d, said, "/central", "/setup", "azure"), "no file");
            T.Equal(PatchCli.ExitFailed, Cli(d, said, "/central", "/setup", "azure", "/out", "x.txt"), "not a script name");
            T.Equal(PatchCli.ExitFailed, Cli(d, said, "/central", "/frob"), "unknown word");
            T.Equal(PatchCli.ExitFailed, Cli(d, said, "/central", "/out", "x.ps1"), "out without setup");
            foreach (string kind in new string[] { "azure", "share" })
            {
                string file = Path.Combine(Path.GetTempPath(), "pv-setup-" + Guid.NewGuid().ToString("N") + ".ps1");
                T.Equal(PatchCli.ExitOk, Cli(d, said, "/central", "/setup", kind, "/out", file), kind);
                byte[] b = File.ReadAllBytes(file);
                T.Check(b.Length > 1000 && b[0] == 0xEF && b[1] == 0xBB, "written with a byte order mark");
                File.Delete(file);
            }
        }
    }
}
