namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Threading;

    // Reads another PC over its administrative share. Read only, but for the one empty file of "Check now".
    public sealed class RemotePcReader
    {
        public const long MaxStatus = 2L * 1024 * 1024;
        public const long MaxState = 2L * 1024 * 1024;
        public const long MaxHistory = 5L * 1024 * 1024;
        public const long MaxLog = 256L * 1024;
        public const long MaxReport = 256L * 1024;
        public const int LogLineCount = 200;
        public const int HistoryCount = 500;
        const int MaxText = 600;
        const int MaxItems = 500;

        readonly IRemoteFiles files;
        public Func<DateTime> Now = delegate { return DateTime.Now; };
        // The server name to use in the path: after a sign-in with another account it can differ from the typed one.
        public Func<string, string> PathHost = RemoteLogin.PathHost;
        // A path to a PC that is off can block for half a minute or more, so every call has a time limit.
        public int TimeoutMs = 20000;

        public RemotePcReader(IRemoteFiles files)
        {
            this.files = files;
        }

        // \\host\C$\ with a checked name and drive, or null.
        public string Root(string name, string drive)
        {
            string error;
            string n = RemotePcName.Check(name, out error);
            string d = RemotePcName.Drive(drive);
            if (n == null || d == null) return null;
            string host = PathHost == null ? n : PathHost(n);
            if (!RemotePcName.IsValid(host)) host = n;
            return @"\\" + host + @"\" + d + @"$\";
        }

        public static string DataFolder(string root) { return root + @"ProgramData\PatchVice\"; }
        public static string SmartFolder(string root) { return DataFolder(root) + @"Smart\"; }
        public static string ExeFile(string root) { return root + @"Program Files\PatchVice\PatchVice.exe"; }

        // Never throws, but for OperationCanceledException.
        public RemotePc Read(string name, string drive, CancellationToken cancel)
        {
            RemotePc pc = new RemotePc();
            pc.ReadAt = Now();
            pc.Drive = RemotePcName.Drive(drive) ?? "C";
            string error;
            pc.Name = RemotePcName.Check(name, out error);
            if (pc.Name == null)
            {
                RemotePcText.Set(pc, RemotePcProblem.BadName);
                if (error != null) pc.Sentence = error;
                return pc;
            }
            pc.Name = pc.Name.ToUpperInvariant();
            try
            {
                Fill(pc, Root(name, pc.Drive), cancel);
            }
            catch (OperationCanceledException) { throw; }
            catch (RemoteFilesException ex)
            {
                pc.ErrorCode = ex.Code;
                RemotePcText.Set(pc, ex.Error == RemoteFilesError.Denied ? RemotePcProblem.AccessDenied
                    : ex.Error == RemoteFilesError.NotReachable || ex.Error == RemoteFilesError.TimedOut ? RemotePcProblem.NotReachable
                    : RemotePcProblem.Failed);
            }
            catch (Exception) { RemotePcText.Set(pc, RemotePcProblem.Failed); }
            return pc;
        }

        void Fill(RemotePc pc, string root, CancellationToken cancel)
        {
            // The first call tells whether the PC answers and lets this account in.
            if (!Timed(delegate { return files.Exists(root); }, cancel)) { RemotePcText.Set(pc, RemotePcProblem.NotReachable); return; }
            string data = DataFolder(root), smart = SmartFolder(root), exe = ExeFile(root);
            bool installed = Timed(delegate { return files.Exists(exe); }, cancel);
            if (installed)
                Part(pc, "The version of PatchVice could not be read.", delegate { pc.Version = Clean(Timed(delegate { return files.FileVersion(exe); }, cancel), 40); });

            bool statusBad = false;
            try
            {
                byte[] b = Timed(delegate { return files.Read(smart + "status.json", MaxStatus); }, cancel);
                if (b != null)
                {
                    string text = Text(b);
                    SmartStatus st = SmartJson.ReadStatus(text);
                    if (st == null) statusBad = true;
                    else { pc.Status = Tidy(st); pc.StatusText = text; }
                }
            }
            catch (RemoteFilesException ex)
            {
                if (ex.Error != RemoteFilesError.TooBig) throw;
                statusBad = true;
            }
            if (!installed && pc.Status == null && !statusBad) { RemotePcText.Set(pc, RemotePcProblem.NoPatchVice); return; }

            Part(pc, "The holds of that PC could not be read.", delegate
            {
                byte[] b = Timed(delegate { return files.Read(smart + "state.json", MaxState); }, cancel);
                if (b == null) return;
                SmartState st = SmartJson.ReadState(Text(b));
                if (st == null) { pc.Notes.Add("The holds of that PC could not be read."); return; }
                foreach (string h in SmartReset.HeldNames(st))
                {
                    if (pc.HeldNames.Count >= 50) break;
                    pc.HeldNames.Add(Clean(h, MaxText));
                }
            });
            Part(pc, HistoryNote, delegate
            {
                bool cut = false;
                byte[] b = Timed(delegate { return files.ReadTail(data + "History.jsonl", MaxHistory, out cut); }, cancel);
                if (b != null) pc.History = ParseHistory(Text(b), cut, HistoryCount);
            });
            Part(pc, "The log of PatchVice Service could not be read.", delegate
            {
                bool cut = false;
                byte[] b = Timed(delegate { return files.ReadTail(data + @"Logs\" + SvcConfig.LogName, MaxLog, out cut); }, cancel);
                if (b == null) return;
                pc.HasService = true;
                pc.LogLines = ParseLog(Text(b), cut, LogLineCount);
            });
            Part(pc, "The daily reports could not be read.", delegate { ReadReports(pc, smart + "Reports", cancel); });
            UseReportHistory(pc);   // 1.5 (I)

            if (statusBad) RemotePcText.Set(pc, RemotePcProblem.StatusUnreadable);
            else if (pc.Status == null || !pc.Status.Enabled || pc.Status.Mode == SmartMode.Off) RemotePcText.Set(pc, RemotePcProblem.SmartOff);
            else if (pc.ReadAt - pc.Status.WrittenAt > TimeSpan.FromDays(RemotePcText.StaleDays)) RemotePcText.Set(pc, RemotePcProblem.StatusTooOld);
        }

        public const string HistoryNote = "The history could not be read.";
        public const string FromReportNote = "The recent installs and failures come from its latest daily report.";

        // 1.5 (I): when History.jsonl could not be read, the recent installs of the newest daily report stand in for it.
        public static void UseReportHistory(RemotePc pc)
        {
            if (pc.History.Count > 0 || pc.NewestReport == null || !pc.Notes.Contains(HistoryNote)) return;
            string error;
            FleetReport r = FleetReport.Parse(pc.NewestReport, out error);
            if (r == null || r.Recent.Count == 0) return;
            foreach (FleetReportRecent e in r.Recent)
            {
                HistoryEntry h = new HistoryEntry();
                h.Time = e.When.ToLocalTime();
                h.Title = Clean(string.IsNullOrEmpty(e.Title) ? e.Key : e.Title, MaxText);
                h.Kind = "";
                h.ToVersion = Clean(e.Version, MaxText);
                h.Result = e.Result == FleetReportRecent.Installed ? "Success" : e.Result == FleetReportRecent.RolledBack ? RollbackService.ResultName : "Failed";
                pc.History.Add(h);
            }
            pc.History.Sort(delegate (HistoryEntry a, HistoryEntry b) { return b.Time.CompareTo(a.Time); });
            pc.Notes.Add(FromReportNote);
        }

        void ReadReports(RemotePc pc, string folder, CancellationToken cancel)
        {
            string[] names = Timed(delegate { return files.Files(folder, "report-*.json"); }, cancel);
            List<string> days = new List<string>();
            foreach (string n in names)
            {
                // A name from the other PC goes into a path only when it is exactly the expected one.
                Match m = Regex.Match(n ?? "", @"^report-([0-9]{4}-[0-9]{2}-[0-9]{2})\.json\z", RegexOptions.IgnoreCase);
                if (m.Success) days.Add(m.Groups[1].Value);
            }
            days.Sort(StringComparer.Ordinal);
            days.Reverse();
            pc.ReportDays = days;
            if (days.Count == 0) return;
            byte[] b = Timed(delegate { return files.Read(folder + @"\report-" + days[0] + ".json", MaxReport); }, cancel);
            if (b != null) pc.NewestReport = Text(b);
        }

        // Asks PatchVice Service of that PC to check now. Null when the request is there, else the reason in words.
        public string AskCheckNow(string name, string drive, CancellationToken cancel)
        {
            string root = Root(name, drive);
            if (root == null) return "That is not a computer name.";
            string path = SmartFolder(root) + SvcRunNow.FileName;
            try
            {
                Timed(delegate { files.CreateEmpty(path); return true; }, cancel);
                return null;
            }
            catch (RemoteFilesException ex)
            {
                if (ex.Error == RemoteFilesError.Denied) return "Only an administrator of " + name + " can ask it to check now.";
                if (ex.Error == RemoteFilesError.NotReachable || ex.Error == RemoteFilesError.TimedOut) return name + " does not answer.";
                return "The request could not be written on " + name + ".";
            }
        }

        // One part of the reading: a problem with it is a note, but a PC that says no or stops answering ends the reading.
        static void Part(RemotePc pc, string note, Action read)
        {
            try { read(); }
            catch (OperationCanceledException) { throw; }
            catch (RemoteFilesException ex)
            {
                if (ex.Error == RemoteFilesError.Denied || ex.Error == RemoteFilesError.NotReachable || ex.Error == RemoteFilesError.TimedOut) throw;
                pc.Notes.Add(note);
            }
            catch (Exception) { pc.Notes.Add(note); }
        }

        // Runs one file call on its own thread and waits for it, at most TimeoutMs. A call that hangs is left behind.
        T Timed<T>(Func<T> call, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            T result = default(T);
            Exception failure = null;
            ManualResetEvent done = new ManualResetEvent(false);
            Thread t = new Thread(delegate ()
            {
                try { result = call(); }
                catch (Exception ex) { failure = ex; }
                finally { done.Set(); }
            });
            t.IsBackground = true;
            t.Start();
            int i = WaitHandle.WaitAny(new WaitHandle[] { done, cancel.WaitHandle }, TimeoutMs);
            if (i == 1) throw new OperationCanceledException();
            if (i == WaitHandle.WaitTimeout) throw new RemoteFilesException(RemoteFilesError.TimedOut, 0, "No answer in time.");
            RemoteFilesException r = failure as RemoteFilesException;
            if (r != null) throw new RemoteFilesException(r.Error, r.Code, r.Message);
            if (failure != null) throw new RemoteFilesException(RemoteFilesError.Other, 0, failure.Message);
            return result;
        }

        static string Text(byte[] b)
        {
            return new UTF8Encoding(false).GetString(b).TrimStart('\uFEFF');
        }

        // Text from the other PC for the screen: no control characters, not endless.
        public static string Clean(string s, int max)
        {
            if (s == null) return null;
            StringBuilder b = new StringBuilder(Math.Min(s.Length, max));
            foreach (char c in s)
            {
                if (b.Length >= max) { b.Append("..."); break; }
                // Also the marks that turn the reading order around, which could make a line read as something else.
                UnicodeCategory u = char.GetUnicodeCategory(c);
                b.Append(char.IsControl(c) || u == UnicodeCategory.Format || u == UnicodeCategory.LineSeparator || u == UnicodeCategory.ParagraphSeparator ? ' ' : c);
            }
            return b.ToString();
        }

        static SmartStatus Tidy(SmartStatus s)
        {
            s.Summary = Clean(s.Summary, MaxText);
            s.LastError = Clean(s.LastError, MaxText);
            s.NoticeText = Clean(s.NoticeText, MaxText);
            s.ForceHeldBecause = Clean(s.ForceHeldBecause, MaxText);
            if (s.Items.Count > MaxItems) s.Items.RemoveRange(MaxItems, s.Items.Count - MaxItems);
            foreach (PlannedUpdate p in s.Items)
            {
                p.Text = Clean(p.Text, MaxText);
                CatalogUpdate u = p.Finding.Update;
                u.Id = Clean(u.Id, 200) ?? "";
                u.Title = Clean(u.Title, 200) ?? "";
                u.Version = Clean(u.Version, 100);
            }
            if (s.Health.Count > 20) s.Health.RemoveRange(20, s.Health.Count - 20);
            foreach (HealthFinding h in s.Health)
            {
                h.Text = Clean(h.Text, MaxText);
                if (h.Device != null) h.Device.Name = Clean(h.Device.Name, 200);
                if (h.Update != null) h.Update.Title = Clean(h.Update.Title, 200);
            }
            foreach (UpdateSourceConflict c in s.Conflicts)
            {
                c.Text = Clean(c.Text, MaxText);
                c.Fix = Clean(c.Fix, MaxText);
                c.Evidence = Clean(c.Evidence, MaxText);
            }
            return s;
        }

        // The lines of History.jsonl, newest first, read as the History page reads its own.
        public static List<HistoryEntry> ParseHistory(string text, bool cut, int max)
        {
            List<HistoryEntry> l = new List<HistoryEntry>();
            string[] lines = (text ?? "").Split('\n');
            int first = cut ? 1 : 0;   // a cut first line is dropped
            for (int i = lines.Length - 1; i >= first && l.Count < max; i--)
            {
                string ln = lines[i].Trim();
                if (ln.Length == 0 || ln.Length > 16384) continue;
                HistoryEntry e = History.FromLine(ln);
                if (e == null) continue;
                e.Title = Clean(e.Title, 200);
                e.Kind = Clean(e.Kind, 40);
                e.FromVersion = Clean(e.FromVersion, 100);
                e.ToVersion = Clean(e.ToVersion, 100);
                e.Result = Clean(e.Result, 40);
                e.Message = Clean(e.Message, MaxText);
                // Nothing on this PC opens or rolls back from another PC's history.
                e.LogFile = Clean(e.LogFile, 300);
                e.Rollback = null;
                l.Add(e);
            }
            return l;
        }

        static readonly Regex CmLine = new Regex("^<!\\[LOG\\[(.*)\\]LOG\\]!><time=\"([0-9:]{8})[^\"]*\" date=\"([0-9]{1,2})-([0-9]{1,2})-([0-9]{4})\"");

        // The last lines of a log, oldest first; a line in the CMTrace form becomes "date time  message".
        public static List<string> ParseLog(string text, bool cut, int max)
        {
            List<string> l = new List<string>();
            string[] lines = (text ?? "").Split('\n');
            int first = cut ? 1 : 0;
            for (int i = lines.Length - 1; i >= first && l.Count < max; i--)
            {
                string ln = lines[i].TrimEnd('\r');
                if (ln.Trim().Length == 0) continue;
                if (ln.Length > 4000) ln = ln.Substring(0, 4000);
                Match m = CmLine.Match(ln);
                if (m.Success)
                    ln = m.Groups[5].Value + "-" + m.Groups[3].Value.PadLeft(2, '0') + "-" + m.Groups[4].Value.PadLeft(2, '0') + " " + m.Groups[2].Value + "  " + m.Groups[1].Value;
                l.Add(Clean(ln, MaxText));
            }
            l.Reverse();
            return l;
        }
    }
}
