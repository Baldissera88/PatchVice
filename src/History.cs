namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;

    public sealed class HistoryEntry
    {
        public DateTime Time;
        public string Computer;
        public string Vendor;
        public string Id;
        public string Title;
        public string Kind;
        public string FromVersion;
        public string ToVersion;
        // The InstallResult name: Success, SuccessReboot, Failed...
        public string Result;
        public int ExitCode;
        public string Message;
        public string LogFile;
        // 1.3: a stable id for /rollback, and the driver that was there before (for drivers only; null otherwise).
        public string EntryId;
        public RollbackRecord Rollback;
        // 1.6 (R): the release date of the update and the CVE numbers its advisories named; null when not known.
        public DateTime? Released;
        public List<string> Cves;
    }

    // What PatchVice installed, one JSON line per update in %ProgramData%\PatchVice\History.jsonl. Append only.
    public sealed class History
    {
        readonly string path;
        static readonly object Gate = new object();
        // Only the last part of a big file is read.
        const long TailBytes = 8L * 1024 * 1024;

        public History(string path)
        {
            this.path = path;
        }

        public string Path { get { return path; } }

        public static string ToLine(HistoryEntry e)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"time\":").Append(HistoryJson.Quote(e.Time.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)));
            sb.Append(",\"computer\":").Append(HistoryJson.Quote(e.Computer));
            sb.Append(",\"vendor\":").Append(HistoryJson.Quote(e.Vendor));
            sb.Append(",\"id\":").Append(HistoryJson.Quote(e.Id));
            sb.Append(",\"title\":").Append(HistoryJson.Quote(e.Title));
            sb.Append(",\"kind\":").Append(HistoryJson.Quote(e.Kind));
            sb.Append(",\"from\":").Append(HistoryJson.Quote(e.FromVersion));
            sb.Append(",\"to\":").Append(HistoryJson.Quote(e.ToVersion));
            sb.Append(",\"result\":").Append(HistoryJson.Quote(e.Result));
            sb.Append(",\"exitCode\":").Append(e.ExitCode.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"message\":").Append(HistoryJson.Quote(e.Message));
            sb.Append(",\"log\":").Append(HistoryJson.Quote(e.LogFile));
            // 1.3: the id and the earlier driver (flat keys, so older versions of PatchVice read the line and ignore them).
            if (!string.IsNullOrEmpty(e.EntryId)) sb.Append(",\"entryId\":").Append(HistoryJson.Quote(e.EntryId));
            if (e.Rollback != null) HistoryJson.AppendRollback(sb, e.Rollback);
            // 1.6 (R): flat keys, so older versions of PatchVice ignore them.
            if (e.Released.HasValue) sb.Append(",\"released\":").Append(HistoryJson.Quote(e.Released.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
            if (e.Cves != null && e.Cves.Count > 0) sb.Append(",\"cves\":").Append(HistoryJson.Quote(string.Join(",", e.Cves.ToArray())));
            sb.Append("}");
            return sb.ToString();
        }

        public static HistoryEntry FromLine(string line)
        {
            Dictionary<string, object> d = HistoryJson.ParseFlat(line);
            if (d == null) return null;
            HistoryEntry e = new HistoryEntry();
            DateTime t;
            string ts = Text(d, "time");
            if (ts == null || !DateTime.TryParse(ts, CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) return null;
            e.Time = t;
            e.Computer = Text(d, "computer");
            e.Vendor = Text(d, "vendor");
            e.Id = Text(d, "id");
            e.Title = Text(d, "title");
            e.Kind = Text(d, "kind");
            e.FromVersion = Text(d, "from");
            e.ToVersion = Text(d, "to");
            e.Result = Text(d, "result");
            e.Message = Text(d, "message");
            e.LogFile = Text(d, "log");
            object ec;
            if (d.TryGetValue("exitCode", out ec) && ec is long) e.ExitCode = (int)(long)ec;
            // Old lines have neither; a bad id or an incomplete record is dropped, not guessed.
            e.EntryId = HistoryJson.ReadEntryId(Text(d, "entryId"));
            e.Rollback = HistoryJson.ReadRollback(d);
            // 1.6 (R)
            DateTime released;
            if (DateTime.TryParseExact(Text(d, "released") ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out released)) e.Released = released;
            string cves = Text(d, "cves");
            if (cves != null) e.Cves = FleetReport.CveIds(cves.Split(','));
            return e;
        }

        static string Text(Dictionary<string, object> d, string k)
        {
            object v;
            if (!d.TryGetValue(k, out v) || v == null) return null;
            return v.ToString();
        }

        public static HistoryEntry FromOutcome(string computer, InstallOutcome o)
        {
            HistoryEntry e = new HistoryEntry();
            CatalogUpdate u = o.Finding == null ? null : o.Finding.Update;
            e.Time = o.Ended == DateTime.MinValue ? DateTime.Now : o.Ended;
            e.Computer = computer;
            if (u != null)
            {
                e.Vendor = Vendors.Name(u.Vendor);
                e.Id = u.Id;
                e.Title = u.Title;
                e.Kind = Vendors.KindName(u.Kind);
                e.ToVersion = u.Version;
                e.Released = u.ReleaseDate; // 1.6 (R)
            }
            e.FromVersion = o.Finding == null ? null : o.Finding.InstalledVersion;
            e.Result = o.Result.ToString();
            e.ExitCode = o.ExitCode;
            e.Message = o.Message;
            e.LogFile = o.LogFile;
            e.EntryId = Guid.NewGuid().ToString("D");
            return e;
        }

        // Adds one line. Never throws: a history that cannot be written must not stop an update; it returns false.
        public bool Append(HistoryEntry e)
        {
            try
            {
                if (string.IsNullOrEmpty(e.EntryId)) e.EntryId = Guid.NewGuid().ToString("D");
                string dir = System.IO.Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                byte[] data = new UTF8Encoding(false).GetBytes(ToLine(e) + "\n");
                lock (Gate)
                {
                    using (FileStream s = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read))
                        s.Write(data, 0, data.Length);
                }
                return true;
            }
            catch (Exception) { return false; }
        }

        // The newest entries first. Lines that cannot be read are skipped.
        public List<HistoryEntry> Read(int max)
        {
            List<HistoryEntry> l = new List<HistoryEntry>();
            if (max <= 0) return l;
            string text;
            try
            {
                if (!File.Exists(path)) return l;
                lock (Gate)
                {
                    using (FileStream s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        long start = Math.Max(0, s.Length - TailBytes);
                        s.Seek(start, SeekOrigin.Begin);
                        byte[] b = new byte[s.Length - start];
                        int got = 0;
                        while (got < b.Length) { int n = s.Read(b, got, b.Length - got); if (n <= 0) break; got += n; }
                        text = new UTF8Encoding(false).GetString(b, 0, got);
                        // A cut first line is dropped.
                        if (start > 0) { int nl = text.IndexOf('\n'); text = nl < 0 ? "" : text.Substring(nl + 1); }
                    }
                }
            }
            catch (Exception) { return l; }
            string[] lines = text.Split('\n');
            for (int i = lines.Length - 1; i >= 0 && l.Count < max; i--)
            {
                string ln = lines[i].Trim();
                if (ln.Length == 0) continue;
                HistoryEntry e = FromLine(ln);
                if (e != null) l.Add(e);
            }
            return l;
        }
    }
}
