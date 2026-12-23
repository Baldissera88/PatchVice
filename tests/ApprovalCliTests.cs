namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;

    public static class ApprovalCliTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);

        static int Run(out string output, params string[] args)
        {
            StringBuilder b = new StringBuilder();
            List<string> a = new List<string>(); a.Add("/approvals"); a.AddRange(args);
            int code = ApprovalCli.Run(a.ToArray(), delegate (string t) { b.AppendLine(t); }, Now, "anna");
            output = b.ToString();
            return code;
        }

        static ApprovalFeed Load(string path)
        {
            string err;
            return ApprovalFeed.Parse(File.ReadAllText(path), out err);
        }

        public static void TestHandlesAndUsage()
        {
            T.Check(ApprovalCli.Handles(new string[] { "-Approvals" }) && Cli.Handles(new string[] { "/approvals" }), "handled");
            T.Check(!ApprovalCli.Handles(new string[] { "/fleetholds" }), "others not");
            T.Check(PatchCli.Usage().Contains("/approvals /feed"), "in the usage text");
        }

        public static void TestAddListRemove()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pv-apprcli-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string file = Path.Combine(dir, "list.json"), o;
                T.Equal(PatchCli.ExitFailed, Run(out o, "/feed", file), "list of a missing file");
                T.Equal(PatchCli.ExitOk, Run(out o, "/feed", file, "/add", "Lenovo:N3XGT12W", "/version", "1.2.3", "/note", "ok on 5 PCs"), o);
                ApprovalFeed f = Load(file);
                T.Equal("lenovo:n3xgt12w", f.Approved[0].Key, "key");
                T.Equal("anna", f.Approved[0].By, "by is the user");
                T.Check(f.Approved[0].At == Now && f.Generated == Now, "times");
                Run(out o, "/feed", file, "/add", "lenovo:n3xgt12w", "/version", "1.2.4", "/by", "bo@contoso.example");
                T.Equal(2, Load(file).Approved.Count, "another version is another entry");
                Run(out o, "/feed", file, "/add", "lenovo:n3xgt12w", "/version", "1.2.4");
                T.Equal(2, Load(file).Approved.Count, "the same is replaced");
                T.Equal(PatchCli.ExitOk, Run(out o, "/feed", file, "/list"), "list");
                T.Check(o.Contains("1.2.3") && o.Contains("2 approvals"), o);
                Run(out o, "/feed", file, "/remove", "lenovo:n3xgt12w", "/version", "1.2.3");
                T.Equal(1, Load(file).Approved.Count, "one version withdrawn");
                Run(out o, "/feed", file, "/add", "lenovo:n3xgt12w");
                T.Check(Load(file).Approved.Count == 1 && Load(file).Approved[0].Version == null, "any version replaces the versions");
                T.Equal(PatchCli.ExitFailed, Run(out o, "/feed", file, "/remove", "lenovo:n3xgt12w", "/version", "9"), "not there");
                T.Equal(PatchCli.ExitOk, Run(out o, "/feed", dir + "", "/add", "dell:a"), "a folder");
                T.Check(File.Exists(Path.Combine(dir, ApprovalFeed.FileName)), "the fixed name");
                Run(out o, "/feed", file, "/remove", "lenovo:n3xgt12w");
                T.Equal(0, Load(file).Approved.Count, "removed");
                T.Equal(0, Directory.GetFiles(dir, "*.tmp").Length, "no temporary file left");
            }
            finally { Directory.Delete(dir, true); }
        }

        public static void TestBadInput()
        {
            string o;
            T.Equal(PatchCli.ExitFailed, Run(out o), "no feed");
            T.Equal(PatchCli.ExitFailed, Run(out o, "/feed"), "no value");
            T.Equal(PatchCli.ExitFailed, Run(out o, "/feed", "a.json", "/add", "nokey"), "bad key");
            T.Equal(PatchCli.ExitFailed, Run(out o, "/feed", "a.json", "/add", "dell:a", "/remove", "dell:a"), "two actions");
            T.Equal(PatchCli.ExitFailed, Run(out o, "/feed", "a.json", "/version", "1"), "version without add");
            T.Equal(PatchCli.ExitFailed, Run(out o, "/feed", "a.json", "/add", "dell:a", "/note", new string('n', 201)), "long note");
            T.Equal(PatchCli.ExitFailed, Run(out o, "/feed", "a.json", "/force"), "unknown");
            T.Equal(PatchCli.ExitFailed, Run(out o, "/feed", "a.exe", "/add", "dell:a"), "only .json");
            string file = Path.Combine(Path.GetTempPath(), "pv-bad-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                File.WriteAllText(file, "{ broken");
                T.Equal(PatchCli.ExitFailed, Run(out o, "/feed", file, "/add", "dell:a"), "a broken list");
                T.Equal("{ broken", File.ReadAllText(file), "is not overwritten");
            }
            finally { File.Delete(file); }
        }
    }
}
