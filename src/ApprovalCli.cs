namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;

    // PatchVice.exe /approvals /feed <file or folder> [/list | /add <key> [/version <v>] [/note <text>] [/by <name>] | /remove <key> [/version <v>]]
    // Edits an approval list file in place, for scripting. A list that is not valid is never overwritten.
    public static class ApprovalCli
    {
        public static bool Handles(string[] args)
        {
            if (args == null || args.Length == 0) return false;
            return (args[0] ?? "").Trim().TrimStart('-', '/').ToLowerInvariant() == "approvals";
        }

        public static string Usage()
        {
            return "  PatchVice.exe /approvals /feed <file> [/list | /add <key> [/version <v>] [/note <text>] [/by <name>] | /remove <key> [/version <v>]]\r\n" +
                   "      shows or edits an approval list (PatchVice-approvals.json); a key is vendor:id";
        }

        public sealed class Options
        {
            // "list", "add" or "remove".
            public string Action = "list";
            public string Feed, Key, Version, Note, By, Error;
        }

        public static Options Parse(string[] args)
        {
            Options o = new Options();
            bool chosen = false;
            for (int i = 1; i < args.Length; i++)
            {
                string a = (args[i] ?? "").Trim();
                string name = a.TrimStart('-', '/').ToLowerInvariant();
                if (name == "list" || name == "add" || name == "remove")
                {
                    if (chosen) { o.Error = "Use one of /list, /add and /remove."; return o; }
                    chosen = true;
                    o.Action = name;
                    if (name == "list") continue;
                }
                else if (name != "feed" && name != "version" && name != "note" && name != "by") { o.Error = "PatchVice does not know \"" + a + "\" after /approvals."; return o; }
                if (i + 1 >= args.Length || args[i + 1] == null) { o.Error = "/" + name + " needs a value."; return o; }
                string v = args[++i].Trim();
                if (name == "feed") o.Feed = v;
                else if (name == "version") o.Version = v;
                else if (name == "note") o.Note = v;
                else if (name == "by") o.By = v;
                else o.Key = v.ToLowerInvariant();
            }
            if (string.IsNullOrEmpty(o.Feed)) o.Error = "/approvals needs /feed <file>.";
            else if (o.Action != "list" && !ApprovalFeed.ValidKey(o.Key)) o.Error = "A key is vendor:id, for example lenovo:n3xgt12w.";
            else if (o.Version != null && (o.Action == "list" || !ApprovalFeed.ValidVersion(o.Version))) o.Error = "/version needs /add or /remove and a version of at most " + ApprovalFeed.MaxVersionLength + " characters.";
            else if ((o.Note != null || o.By != null) && o.Action != "add") o.Error = "/note and /by go with /add.";
            else if (o.Note != null && (o.Note.Length > ApprovalFeed.MaxNoteLength || HoldFeed.HasControl(o.Note))) o.Error = "/note is at most " + ApprovalFeed.MaxNoteLength + " characters on one line.";
            else if (o.By != null && (o.By.Length > ApprovalFeed.MaxByLength || HoldFeed.HasControl(o.By))) o.Error = "/by is at most " + ApprovalFeed.MaxByLength + " characters on one line.";
            return o;
        }

        public static int Run(string[] args, Action<string> say)
        {
            return Run(args, say, DateTime.UtcNow, Environment.UserName);
        }

        public static int Run(string[] args, Action<string> say, DateTime nowUtc, string userName)
        {
            Options o = Parse(args);
            if (o.Error != null) { say("PatchVice: " + o.Error); say(Usage()); return PatchCli.ExitFailed; }
            if (o.Action == "list") return Run(o, say, nowUtc, userName);
            // 1.5 review: the list may be the one of a central store. A change takes the lock that the Central page takes for its
            // save, so the two never write over each other between reading and writing.
            IDisposable gate = null;
            try
            {
                string file = o.Feed;
                if (Directory.Exists(file)) file = Path.Combine(file, ApprovalFeed.FileName);
                gate = FolderCentralStore.TakeLock(file);
            }
            catch (CentralConflictException ex) { say("PatchVice: " + ex.Message + " The file was not changed."); return PatchCli.ExitFailed; }
            // No lock can be made (no folder, no right): reading or writing the list says what is wrong.
            catch (Exception) { gate = null; }
            try { return Run(o, say, nowUtc, userName); }
            finally { if (gate != null) gate.Dispose(); }
        }

        static int Run(Options o, Action<string> say, DateTime nowUtc, string userName)
        {
            string path = o.Feed;
            ApprovalFeed feed;
            try
            {
                if (Directory.Exists(path)) path = Path.Combine(path, ApprovalFeed.FileName);
                if (!string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase)) { say("PatchVice: the list must be a .json file."); return PatchCli.ExitFailed; }
                if (!File.Exists(path))
                {
                    if (o.Action != "add") { say("PatchVice: " + path + " was not found."); return PatchCli.ExitFailed; }
                    feed = new ApprovalFeed();
                }
                else
                {
                    string error = null;
                    feed = null;
                    if (new FileInfo(path).Length > ApprovalFeed.MaxBytes) error = "The approval list is larger than " + ApprovalFeed.MaxBytes / 1024 + " KB.";
                    else feed = ApprovalFeed.Parse(new UTF8Encoding(false, true).GetString(File.ReadAllBytes(path)), out error);
                    if (feed == null) { say("PatchVice: " + error + " The file was not changed."); return PatchCli.ExitFailed; }
                }
            }
            catch (Exception ex)
            {
                say("PatchVice: the list could not be read: " + ex.Message);
                return PatchCli.ExitFailed;
            }

            if (o.Action == "list")
            {
                foreach (ApprovalEntry e in feed.Approved) say(Line(e));
                say(feed.Approved.Count + (feed.Approved.Count == 1 ? " approval" : " approvals") + " in " + path + ".");
                return PatchCli.ExitOk;
            }

            int removed = feed.Approved.RemoveAll(delegate (ApprovalEntry e)
            {
                if (!string.Equals(e.Key, o.Key, StringComparison.OrdinalIgnoreCase)) return false;
                // Adding without a version approves every version, so it replaces all entries of the key.
                if (o.Version == null) return true;
                return e.Version != null && string.Equals(e.Version, o.Version, StringComparison.OrdinalIgnoreCase);
            });
            bool anyVersionStays = feed.Approved.Exists(delegate (ApprovalEntry e) { return e.Version == null && string.Equals(e.Key, o.Key, StringComparison.OrdinalIgnoreCase); });
            if (o.Action == "remove" && removed == 0)
            {
                say("PatchVice: " + o.Key + (o.Version == null ? "" : " " + o.Version) + " is not in the list. The file was not changed." +
                    (anyVersionStays ? " It is approved in any version; remove it without /version." : ""));
                return PatchCli.ExitFailed;
            }
            if (o.Action == "add")
            {
                ApprovalEntry add = new ApprovalEntry();
                add.Key = o.Key;
                add.Version = o.Version;
                add.Note = string.IsNullOrEmpty(o.Note) ? null : o.Note;
                string by = string.IsNullOrEmpty(o.By) ? (userName ?? "") : o.By;
                add.By = by.Length > ApprovalFeed.MaxByLength ? by.Substring(0, ApprovalFeed.MaxByLength) : by;
                add.At = nowUtc;
                feed.Approved.Add(add);
            }
            feed.Generated = nowUtc;
            try
            {
                string text = feed.ToJson(), error;
                if (ApprovalFeed.Parse(text, out error) == null) { say("PatchVice: " + error + " The file was not changed."); return PatchCli.ExitFailed; }
                SafeIo.WriteAtomic(path, text, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                say("PatchVice: the list could not be written to " + path + ": " + ex.Message);
                return PatchCli.ExitFailed;
            }
            string what = o.Key + (o.Version == null ? " (any version)" : " version " + o.Version);
            say((o.Action == "add" ? "Approved " : "Withdrawn: ") + what + ".");
            if (anyVersionStays && o.Version != null) say("Note: " + o.Key + " is also approved in any version.");
            return PatchCli.ExitOk;
        }

        static string Line(ApprovalEntry e)
        {
            return e.Key + "  " + (e.Version ?? "any version") +
                (e.By == null ? "" : "  by " + e.By) +
                (e.At.HasValue ? "  " + e.At.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "") +
                (e.Note == null ? "" : "  - " + e.Note);
        }
    }
}
