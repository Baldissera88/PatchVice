namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    // The made-up PC of the Remote PC page, in a demo and in screenshots. It goes through the real reader.
    public static class DemoRemotePc
    {
        public const string Name = "PC-0123";

        public static MemoryRemoteFiles Files(string name, string drive, DateTime now)
        {
            MemoryRemoteFiles f = new MemoryRemoteFiles();
            RemotePcReader r = new RemotePcReader(f);
            r.PathHost = null;
            string root = r.Root(name, drive);
            if (root == null) return f;
            string data = RemotePcReader.DataFolder(root), smart = RemotePcReader.SmartFolder(root);
            f.Versions[RemotePcReader.ExeFile(root)] = "1.5.0";
            f.Put(smart + "status.json", SmartJson.WriteStatus(DemoSmart.Status(now)));
            StringBuilder h = new StringBuilder();
            List<HistoryEntry> entries = DemoSmart.History(now);
            entries.Reverse();
            foreach (HistoryEntry e in entries) h.Append(History.ToLine(e)).Append('\n');
            f.Put(data + "History.jsonl", h.ToString());
            StringBuilder log = new StringBuilder();
            string[] lines =
            {
                "PatchVice Service 1.5.0 started. Daily run 11:24.", "Started the agent (Startup).", "Started the agent (Daily).",
                "The PC woke from sleep.", "Started the agent (Resume).", "Started the agent (Every2h)."
            };
            for (int i = 0; i < lines.Length; i++)
                log.Append(InstallLog.Format(lines[i], 1, now.AddHours(2 * (i - lines.Length)), TimeSpan.Zero, 4)).Append('\n');
            f.Put(data + @"Logs\" + SvcConfig.LogName, log.ToString());
            for (int i = 1; i <= 3; i++)
                f.Put(smart + @"Reports\report-" + now.AddDays(-i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".json", "{}");
            return f;
        }
    }
}
