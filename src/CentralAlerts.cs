namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;

    // 1.6 (A): alerts from the central store. PatchVice has no server, so PatchVice.exe /central /alerts reads the store,
    // compares it with what was sent before and sends one message for what is new. It only reads the store. The rules
    // and the state file are here; the channels are in AlertChannels.cs. No WinForms.

    // A pause of all updates, as the alerts see it. 1.6 (A): the pause is a new field of the hold feed that is built
    // elsewhere; the integration sets AlertHooks.PauseFromHoldText to read it.
    public sealed class AlertPause
    {
        public DateTime SinceUtc;
        public string By, Reason;
        // Null: no end.
        public DateTime? UntilUtc;
        // Null or empty: every ring.
        public List<string> Rings;
    }

    public static class AlertHooks
    {
        // The text of the hold file to its pause, or null when there is none. Returns null until the integration wires it.
        public static Func<string, AlertPause> PauseFromHoldText = FromHoldText;

        // Null when the text is no valid hold file or has no pause.
        static AlertPause FromHoldText(string text)
        {
            string error;
            global::PatchVice.HoldFeed f = global::PatchVice.HoldFeed.Parse(text, out error);
            if (f == null || f.Pause == null) return null;
            AlertPause a = new AlertPause();
            a.SinceUtc = f.Pause.Since;
            a.By = f.Pause.By;
            a.Reason = f.Pause.Reason;
            a.UntilUtc = f.Pause.Until;
            if (f.Pause.Rings != null)
            {
                a.Rings = new List<string>();
                foreach (Ring r in f.Pause.Rings) a.Rings.Add(r.ToString());
            }
            return a;
        }
    }

    public sealed class AlertOptions
    {
        public const string Key = "AlertOptions";
        public const string WebhookKey = "AlertWebhook";
        // PCs whose newest report is older than this are taken to be gone and are not reported as silent.
        public const int SilentLimitDays = 60;

        public bool FailedRule = true, HeldRule = true, PauseRule = true, SilentRule = true, ApprovalRule = true;
        public int FailedOn = 3, SilentDays = 7, ApprovalDays = 3;
        public bool Teams, Mail;
        public readonly AlertMailSettings Smtp = new AlertMailSettings();

        public string ToJson()
        {
            JsonWriter w = new JsonWriter(true);
            w.Begin(null).Bool("failed", FailedRule).Num("failedOn", FailedOn).Bool("held", HeldRule).Bool("pause", PauseRule)
                .Bool("silent", SilentRule).Num("silentDays", SilentDays).Bool("approval", ApprovalRule).Num("approvalDays", ApprovalDays)
                .Bool("teams", Teams).Bool("mail", Mail).Str("host", Smtp.Host).Num("port", Smtp.Port).Bool("tls", Smtp.Tls)
                .Str("from", Smtp.From).Str("to", Smtp.To).End();
            return w.ToString();
        }

        // A value that is missing or wrong keeps its default. The channels are off unless they are clearly on.
        public static AlertOptions Load(ISettingStore prefs)
        {
            AlertOptions o = new AlertOptions();
            string text = prefs.Get(Key);
            if (string.IsNullOrEmpty(text) || text.Length > 8000) return o;
            Dictionary<string, object> d = Json.Parse(text) as Dictionary<string, object>;
            if (d == null) return o;
            o.FailedRule = Flag(d, "failed", o.FailedRule);
            o.HeldRule = Flag(d, "held", o.HeldRule);
            o.PauseRule = Flag(d, "pause", o.PauseRule);
            o.SilentRule = Flag(d, "silent", o.SilentRule);
            o.ApprovalRule = Flag(d, "approval", o.ApprovalRule);
            o.FailedOn = Number(d, "failedOn", o.FailedOn, 1, 100000);
            o.SilentDays = Number(d, "silentDays", o.SilentDays, 1, SilentLimitDays - 1);
            o.ApprovalDays = Number(d, "approvalDays", o.ApprovalDays, 1, 365);
            o.Teams = Flag(d, "teams", false);
            o.Mail = Flag(d, "mail", false);
            o.Smtp.Host = Json.Get(d, "host") as string ?? "";
            o.Smtp.Port = Number(d, "port", 25, 1, 65535);
            o.Smtp.Tls = Flag(d, "tls", false);
            o.Smtp.From = Json.Get(d, "from") as string ?? "";
            o.Smtp.To = Json.Get(d, "to") as string ?? "";
            return o;
        }

        public void Save(ISettingStore prefs)
        {
            prefs.Set(Key, ToJson());
        }

        static bool Flag(Dictionary<string, object> d, string name, bool fallback)
        {
            object v = Json.Get(d, name);
            return v is bool ? (bool)v : fallback;
        }

        static int Number(Dictionary<string, object> d, string name, int fallback, int min, int max)
        {
            long? v = Json.Long(Json.Get(d, name));
            return v.HasValue && v.Value >= min && v.Value <= max ? (int)v.Value : fallback;
        }

        // The webhook address is kept encrypted for this Windows user. Null or empty removes it.
        public static void SaveWebhook(ISettingStore prefs, ISecretProtector protector, string url)
        {
            prefs.Set(WebhookKey, string.IsNullOrEmpty(url) ? null : Convert.ToBase64String(protector.Protect(Encoding.UTF8.GetBytes(url))));
        }

        // Null when none is saved or it cannot be decrypted (another user or another PC).
        public static string LoadWebhook(ISettingStore prefs, ISecretProtector protector)
        {
            string saved = prefs.Get(WebhookKey);
            if (string.IsNullOrEmpty(saved) || saved.Length > 4 * AlertWebhook.MaxLength) return null;
            try { return Encoding.UTF8.GetString(protector.Unprotect(Convert.FromBase64String(saved))); }
            catch (Exception) { return null; }
        }
    }

    // What one reading of the store gave.
    public sealed class AlertInput
    {
        // Null when the reports could not be read at all.
        public List<FleetReport> Reports;
        // False when the list of reports was cut: the rules about missing things then do not run.
        public bool ReportsComplete;
        // 1.6 review: PCs whose report file is there but cannot be read. Only they are unknown; the rules run for all others.
        public readonly List<string> Unread = new List<string>();
        // Null when the file could not be read.
        public HoldFeed Holds;
        public ApprovalFeed Approvals;
        // Only meaningful when Holds is not null.
        public AlertPause Pause;
        public readonly List<string> Problems = new List<string>();
        // 1.6 review: problems that stay until somebody repairs something, by what they are about. Told once until they change;
        // Problems (the network, a right) are told once a day.
        public readonly Dictionary<string, string> Lasting = new Dictionary<string, string>(StringComparer.Ordinal);

        public List<string> AllProblems()
        {
            List<string> l = new List<string>(Problems);
            l.AddRange(Lasting.Values);
            return l;
        }

        public const string InReports = "reports", InHolds = "holds", InApprovals = "approvals";

        // Reads and lists; nothing is written.
        public static AlertInput Read(ICentralStore store, CancellationToken cancel)
        {
            AlertInput i = new AlertInput();
            try
            {
                CentralReportSet set = CentralReports.Load(store, null, CentralReports.MaxReports, null, cancel);
                i.Reports = set.Reports;
                i.ReportsComplete = !set.Capped;
                i.Unread.AddRange(set.Unread);
                if (set.Capped)
                    i.Lasting[AlertInput.InReports] = "There are more than " + N(CentralReports.MaxReports) + " reports, so not all were read and PCs that stopped reporting were not looked for.";
            }
            catch (CentralException ex) { i.Problems.Add("The reports of the PCs could not be read. " + ex.Message); }
            try
            {
                CentralFile f = store.Read(CentralPart.Control, CentralNames.Holds);
                string error = null;
                i.Holds = f == null ? new HoldFeed() : HoldFeed.Parse(f.Text, out error);
                if (i.Holds == null) i.Lasting[InHolds] = "The hold list is not valid, so PCs do not read it. " + error;
                else if (f != null) i.Pause = AlertHooks.PauseFromHoldText(f.Text);
            }
            catch (CentralException ex) { i.Problems.Add("The holds could not be read. " + ex.Message); }
            try
            {
                CentralFile f = store.Read(CentralPart.Control, CentralNames.Approvals);
                string error = null;
                i.Approvals = f == null ? new ApprovalFeed() : ApprovalFeed.Parse(f.Text, out error);
                if (i.Approvals == null) i.Lasting[InApprovals] = "The approval list is not valid, so PCs do not read it. " + error;
            }
            catch (CentralException ex) { i.Problems.Add("The approvals could not be read. " + ex.Message); }
            return i;
        }

        static string N(int n) { return n.ToString(CultureInfo.InvariantCulture); }
    }

    // What was sent before, per store, on the PC that sends.
    public sealed class AlertState
    {
        const string DateFormat = "yyyy-MM-ddTHH:mm:ssZ";

        // Event id to the channels that have it.
        public readonly Dictionary<string, List<string>> Sent = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        // Update (key|version) to the time it was first seen waiting for approval.
        public readonly Dictionary<string, DateTime> Waiting = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        // Channels that had their first summary.
        public readonly List<string> Summarized = new List<string>();
        public DateTime? LastRunUtc;

        public bool Has(string id, string channel)
        {
            List<string> l;
            return Sent.TryGetValue(id, out l) && l.Contains(channel);
        }

        public void Mark(string id, string channel)
        {
            List<string> l;
            if (!Sent.TryGetValue(id, out l)) Sent[id] = l = new List<string>();
            if (!l.Contains(channel)) l.Add(channel);
        }

        public static string FolderDefault()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(Path.Combine(local, "PatchVice"), "Alerts");
        }

        // One file per store. The name is a hash, so that no part of the address becomes part of a path.
        public static string PathFor(string folder, string location)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes((location ?? "").Trim().TrimEnd('\\', '/').ToLowerInvariant()));
                StringBuilder b = new StringBuilder("state-");
                for (int i = 0; i < 8; i++) b.Append(h[i].ToString("x2", CultureInfo.InvariantCulture));
                return Path.Combine(folder, b.ToString() + ".json");
            }
        }

        static string Time(DateTime t) { return t.ToUniversalTime().ToString(DateFormat, CultureInfo.InvariantCulture); }

        static DateTime? ReadTime(object v)
        {
            DateTime t;
            return DateTime.TryParseExact(v as string, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t) ? (DateTime?)t : null;
        }

        public string ToJson()
        {
            JsonWriter w = new JsonWriter(true);
            w.Begin(null).Num("schema", 1);
            if (LastRunUtc.HasValue) w.Str("ran", Time(LastRunUtc.Value));
            w.BeginArray("summarized");
            foreach (string c in Summarized) w.Str(null, c);
            w.End().BeginArray("sent");
            foreach (KeyValuePair<string, List<string>> s in Sent)
            {
                w.Begin(null).Str("id", s.Key).BeginArray("to");
                foreach (string c in s.Value) w.Str(null, c);
                w.End().End();
            }
            w.End().BeginArray("waiting");
            foreach (KeyValuePair<string, DateTime> s in Waiting) w.Begin(null).Str("id", s.Key).Str("since", Time(s.Value)).End();
            w.End().End();
            return w.ToString();
        }

        // Null when the text is not a state file.
        public static AlertState Parse(string text)
        {
            Dictionary<string, object> d = string.IsNullOrEmpty(text) ? null : Json.Parse(text.TrimStart('\uFEFF')) as Dictionary<string, object>;
            if (d == null || Json.Long(Json.Get(d, "schema")) != 1L) return null;
            List<object> summarized = Json.Get(d, "summarized") as List<object>;
            List<object> sent = Json.Get(d, "sent") as List<object>;
            List<object> waiting = Json.Get(d, "waiting") as List<object>;
            if (summarized == null || sent == null || waiting == null) return null;
            AlertState s = new AlertState();
            s.LastRunUtc = ReadTime(Json.Get(d, "ran"));
            foreach (object o in summarized) if (o is string) s.Summarized.Add((string)o);
            foreach (object o in sent)
            {
                Dictionary<string, object> m = o as Dictionary<string, object>;
                string id = m == null ? null : Json.Get(m, "id") as string;
                List<object> to = m == null ? null : Json.Get(m, "to") as List<object>;
                if (id == null || to == null) return null;
                foreach (object c in to) if (c is string) s.Mark(id, (string)c);
            }
            foreach (object o in waiting)
            {
                Dictionary<string, object> m = o as Dictionary<string, object>;
                string id = m == null ? null : Json.Get(m, "id") as string;
                DateTime? since = m == null ? null : ReadTime(Json.Get(m, "since"));
                if (id == null || !since.HasValue) return null;
                s.Waiting[id] = since.Value;
            }
            return s;
        }

        // A new state when there is no file. A file that cannot be read is put aside; the run then starts with a summary.
        public static AlertState Load(string path)
        {
            if (!File.Exists(path)) return new AlertState();
            AlertState s = null;
            if (new FileInfo(path).Length <= SafeIo.MaxSmallFile) s = Parse(File.ReadAllText(path, Encoding.UTF8));
            if (s != null) return s;
            SafeIo.Quarantine(path);
            return new AlertState();
        }

        public void Save(string path)
        {
            SafeIo.WriteAtomic(path, ToJson(), new UTF8Encoding(false));
        }
    }

    // One thing that is so right now. Id stays the same while it lasts.
    public sealed class AlertEvent
    {
        // Unreadable: Id ends in the day. Broken: in what it is about and the sentence. Unread: in the PC (1.6 review).
        public const string Unreadable = "unreadable", Broken = "broken", Unread = "unread", Paused = "pause", PauseEnded = "pauseend", Failed = "failed", Held = "held", Approval = "approval", Silent = "silent";

        public string Id, Kind, Text;

        public AlertEvent(string kind, string rest, string text)
        {
            Kind = kind;
            Id = kind + "|" + rest;
            Text = text;
        }
    }

    // The rules, without a store and without a network.
    public static class AlertRules
    {
        public const int MaxLines = 20;
        const int NamesShown = 5;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        static string N(int n) { return n.ToString(Inv); }
        static string Day(DateTime utc) { return utc.ToString("d MMM", Inv); }
        static string Moment(DateTime utc) { return utc.ToString("d MMM HH:mm", Inv) + " UTC"; }

        static string Names(List<string> names)
        {
            names.Sort(StringComparer.OrdinalIgnoreCase);
            if (names.Count <= NamesShown) return string.Join(", ", names.ToArray());
            return string.Join(", ", names.GetRange(0, NamesShown).ToArray()) + " and " + N(names.Count - NamesShown) + " more";
        }

        // What is so now, in the order of a message. Also notes in the state since when an update waits for approval, and
        // forgets events that have ended, as far as what was read can tell.
        public static List<AlertEvent> Evaluate(AlertInput input, AlertOptions o, AlertState state, DateTime nowUtc)
        {
            List<AlertEvent> l = new List<AlertEvent>();
            foreach (KeyValuePair<string, string> p in input.Lasting) // 1.6 review
                l.Add(new AlertEvent(AlertEvent.Broken, p.Key + "|" + AlertText.Plain(p.Value, AlertText.MaxLine), AlertText.Plain(p.Value, AlertText.MaxLine)));
            foreach (string pc in input.Unread) l.Add(new AlertEvent(AlertEvent.Unread, pc.ToUpperInvariant(), pc)); // 1.6 review
            if (input.Problems.Count > 0)
                l.Add(new AlertEvent(AlertEvent.Unreadable, nowUtc.ToString("yyyy-MM-dd", Inv), AlertText.Plain(string.Join(" ", input.Problems.ToArray()), AlertText.MaxLine)));
            if (o.PauseRule && input.Holds != null) Pauses(input.Pause, state, nowUtc, l);
            if (o.FailedRule && input.Reports != null) Failures(input.Reports, o.FailedOn, l);
            if (o.HeldRule && input.Holds != null) Holds(input.Holds, nowUtc, l);
            bool approvalsKnown = input.Reports != null && input.Holds != null && input.Approvals != null;
            if (o.ApprovalRule && approvalsKnown) Approvals(input, o.ApprovalDays, state, nowUtc, l);
            // A PC that could not be read is not a PC that stopped reporting: it is not among the reports.
            if (o.SilentRule && input.Reports != null && input.ReportsComplete) Silent(input.Reports, o.SilentDays, nowUtc, l);
            Forget(input, o, state, l, nowUtc);
            return l;
        }

        // 1.6 review: true when what is not in the reports is really gone. A file that has just become unreadable can hide a PC for
        // one run, so nothing is forgotten then; once it was told, the others count as complete, so one bad file does not stop the
        // rules for ever.
        static bool Settled(AlertInput input, AlertState state)
        {
            return input.Reports != null && input.ReportsComplete &&
                input.Unread.TrueForAll(delegate (string pc) { return state.Sent.ContainsKey(AlertEvent.Unread + "|" + pc.ToUpperInvariant()); });
        }

        static void Pauses(AlertPause p, AlertState state, DateTime nowUtc, List<AlertEvent> l)
        {
            string current = null;
            if (p != null && (!p.UntilUtc.HasValue || p.UntilUtc.Value > nowUtc))
            {
                current = p.SinceUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", Inv);
                string text = "All updates are paused since " + Moment(p.SinceUtc);
                if (!string.IsNullOrEmpty(p.By)) text += " by " + AlertText.Plain(p.By, 80);
                if (p.Rings != null && p.Rings.Count > 0) text += ", rings " + AlertText.Plain(string.Join(" and ", p.Rings.ToArray()), 40);
                if (p.UntilUtc.HasValue) text += ", until " + Moment(p.UntilUtc.Value);
                text += ".";
                if (!string.IsNullOrEmpty(p.Reason)) text += " Reason: " + AlertText.Plain(p.Reason, 120);
                l.Add(new AlertEvent(AlertEvent.Paused, current, text));
            }
            List<string> started = new List<string>();
            foreach (string id in state.Sent.Keys)
                if (id.StartsWith(AlertEvent.Paused + "|", StringComparison.Ordinal)) started.Add(id.Substring(AlertEvent.Paused.Length + 1));
            started.Sort(StringComparer.Ordinal);
            foreach (string since in started)
            {
                if (since == current) continue;
                // Everyone who heard of the start has heard of the end: nothing of this pause is kept.
                if (state.Sent[AlertEvent.Paused + "|" + since].TrueForAll(delegate (string c) { return state.Has(AlertEvent.PauseEnded + "|" + since, c); }))
                {
                    state.Sent.Remove(AlertEvent.Paused + "|" + since);
                    state.Sent.Remove(AlertEvent.PauseEnded + "|" + since);
                    continue;
                }
                DateTime t;
                bool known = DateTime.TryParseExact(since, "yyyy-MM-ddTHH:mm:ssZ", Inv, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t);
                l.Add(new AlertEvent(AlertEvent.PauseEnded, since, "The pause of updates" + (known ? " that started " + Moment(t) : "") + " has ended."));
            }
        }

        sealed class Failure
        {
            public string Key, Version, Title;
            public readonly Dictionary<string, bool> Pcs = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        }

        // Per update and version, the PCs whose newest result for it is a failure.
        static void Failures(List<FleetReport> reports, int on, List<AlertEvent> l)
        {
            Dictionary<string, Failure> table = new Dictionary<string, Failure>(StringComparer.Ordinal);
            foreach (FleetReport r in reports)
            {
                List<FleetReportRecent> recent = new List<FleetReportRecent>(r.Recent);
                recent.Sort(delegate (FleetReportRecent a, FleetReportRecent b) { return b.When.CompareTo(a.When); });
                Dictionary<string, bool> seen = new Dictionary<string, bool>(StringComparer.Ordinal);
                Dictionary<string, bool> installed = new Dictionary<string, bool>(StringComparer.Ordinal);
                foreach (FleetReportRecent e in recent)
                {
                    if (string.IsNullOrEmpty(e.Key)) continue;
                    string key = e.Key.ToLowerInvariant();
                    string id = key + "|" + (e.Version ?? "").ToLowerInvariant();
                    if (seen.ContainsKey(id)) continue;
                    seen[id] = true;
                    // A failure is over when the PC installed the update, or a newer one of it, afterwards.
                    if (e.Result == FleetReportRecent.Installed) { installed[key] = true; continue; }
                    if (e.Result != FleetReportRecent.Failed || installed.ContainsKey(key)) continue;
                    Failure f;
                    if (!table.TryGetValue(id, out f))
                    {
                        table[id] = f = new Failure();
                        f.Key = key;
                        f.Version = e.Version ?? "";
                    }
                    if (f.Title == null && !string.IsNullOrEmpty(e.Title)) f.Title = e.Title;
                    f.Pcs[r.Device] = true;
                }
            }
            // A failure without a version counts for the versions of the update that are known.
            List<string> loose = new List<string>();
            foreach (KeyValuePair<string, Failure> kv in table)
            {
                if (kv.Value.Version.Length > 0) continue;
                bool joined = false;
                foreach (Failure f in table.Values)
                {
                    if (f.Version.Length == 0 || f.Key != kv.Value.Key) continue;
                    foreach (string pc in kv.Value.Pcs.Keys) f.Pcs[pc] = true;
                    joined = true;
                }
                if (joined) loose.Add(kv.Key);
            }
            foreach (string id in loose) table.Remove(id);
            List<string> ids = new List<string>(table.Keys);
            ids.Sort(delegate (string a, string b)
            {
                int c = table[b].Pcs.Count.CompareTo(table[a].Pcs.Count);
                return c != 0 ? c : string.CompareOrdinal(a, b);
            });
            foreach (string id in ids)
            {
                Failure f = table[id];
                if (f.Pcs.Count < Math.Max(1, on)) continue;
                l.Add(new AlertEvent(AlertEvent.Failed, id, "Failed on " + N(f.Pcs.Count) + (f.Pcs.Count == 1 ? " PC: " : " PCs: ") +
                    AlertText.Plain(f.Title ?? f.Key, 100) + (f.Version.Length > 0 ? " " + AlertText.Plain(f.Version, 40) : "") +
                    " (" + Names(new List<string>(f.Pcs.Keys)) + ")"));
            }
        }

        static void Holds(HoldFeed holds, DateTime nowUtc, List<AlertEvent> l)
        {
            Dictionary<string, bool> seen = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (HoldFeedEntry h in holds.Active(nowUtc))
            {
                string key = (h.Key ?? "").ToLowerInvariant();
                if (key.Length == 0 || seen.ContainsKey(key)) continue;
                seen[key] = true;
                l.Add(new AlertEvent(AlertEvent.Held, key, "Held: " + AlertText.Plain(h.Key, 100) +
                    (string.IsNullOrEmpty(h.Reason) ? "" : " (" + AlertText.Plain(h.Reason, 150) + ")")));
            }
        }

        static void Approvals(AlertInput input, int days, AlertState state, DateTime nowUtc, List<AlertEvent> l)
        {
            Dictionary<string, bool> now = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (ApprovalRow row in CentralApprovals.Rows(input.Reports, input.Approvals, input.Holds, null, nowUtc))
            {
                if (row.ForApproval == 0 || row.IsHeld || row.Approval != null) continue;
                string id = row.Key.ToLowerInvariant() + "|" + (row.Version ?? "").ToLowerInvariant();
                now[id] = true;
                DateTime since;
                if (!state.Waiting.TryGetValue(id, out since) || since > nowUtc) state.Waiting[id] = since = nowUtc;
                if (nowUtc - since < TimeSpan.FromDays(days)) continue;
                l.Add(new AlertEvent(AlertEvent.Approval, id, "Waits for approval since " + Day(since) + " or longer: " + AlertText.Plain(row.Title, 100) +
                    (row.Version == null ? "" : " " + AlertText.Plain(row.Version, 40)) + " (" + N(row.ForApproval) + (row.ForApproval == 1 ? " PC)" : " PCs)")));
            }
            if (!Settled(input, state)) return;
            foreach (string id in new List<string>(state.Waiting.Keys))
                if (!now.ContainsKey(id)) state.Waiting.Remove(id);
        }

        static void Silent(List<FleetReport> reports, int days, DateTime nowUtc, List<AlertEvent> l)
        {
            foreach (FleetReport r in reports)
            {
                TimeSpan age = nowUtc - r.Written;
                if (age < TimeSpan.FromDays(days) || age > TimeSpan.FromDays(AlertOptions.SilentLimitDays)) continue;
                l.Add(new AlertEvent(AlertEvent.Silent, r.Device.ToUpperInvariant(), r.Device));
            }
        }

        // An event that is no longer so is forgotten, so that it is new when it comes back. Only what was read completely
        // can say that something is no longer so.
        static void Forget(AlertInput input, AlertOptions o, AlertState state, List<AlertEvent> now, DateTime nowUtc)
        {
            Dictionary<string, bool> current = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (AlertEvent e in now) current[e.Id] = true;
            bool reports = Settled(input, state);
            Dictionary<string, bool> unread = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (string pc in input.Unread) unread[pc.ToUpperInvariant()] = true;
            bool holds = input.Holds != null;
            string today = AlertEvent.Unreadable + "|" + nowUtc.ToString("yyyy-MM-dd", Inv);
            foreach (string id in new List<string>(state.Sent.Keys))
            {
                int bar = id.IndexOf('|');
                string kind = bar < 0 ? "" : id.Substring(0, bar);
                bool drop;
                switch (kind)
                {
                    case AlertEvent.Failed: drop = !o.FailedRule || (reports && !current.ContainsKey(id)); break;
                    case AlertEvent.Held: drop = !o.HeldRule || (holds && !current.ContainsKey(id)); break;
                    case AlertEvent.Silent: drop = !o.SilentRule || (input.Reports != null && input.ReportsComplete && !unread.ContainsKey(id.Substring(bar + 1)) && !current.ContainsKey(id)); break;
                    case AlertEvent.Approval: drop = !o.ApprovalRule || (reports && holds && input.Approvals != null && !current.ContainsKey(id)); break;
                    case AlertEvent.Unreadable: drop = id != today; break;
                    // 1.6 review: over when the thing was read and is no longer so.
                    case AlertEvent.Unread: drop = input.Reports != null && !current.ContainsKey(id); break;
                    case AlertEvent.Broken:
                        string about = id.Substring(bar + 1);
                        drop = !current.ContainsKey(id) && (about.StartsWith(AlertInput.InHolds + "|", StringComparison.Ordinal) ? input.Holds != null || input.Lasting.ContainsKey(AlertInput.InHolds) :
                            about.StartsWith(AlertInput.InApprovals + "|", StringComparison.Ordinal) ? input.Approvals != null || input.Lasting.ContainsKey(AlertInput.InApprovals) : input.Reports != null);
                        break;
                    // The start of a pause stays until its end has been sent.
                    case AlertEvent.Paused: drop = !o.PauseRule; break;
                    case AlertEvent.PauseEnded: drop = !o.PauseRule || !state.Sent.ContainsKey(AlertEvent.Paused + id.Substring(bar)); break;
                    default: drop = true; break;
                }
                if (drop) state.Sent.Remove(id);
            }
            if (!o.ApprovalRule) state.Waiting.Clear();
        }

        // One line of a message and the events it tells of.
        sealed class Line
        {
            public string Text;
            public readonly List<string> Ids = new List<string>();
        }

        // The message a channel is due, or null when there is nothing new for it. ids are the events to mark when it was sent.
        public static AlertMessage Message(List<AlertEvent> events, AlertOptions o, AlertState state, string channel, AlertInput input, out List<string> ids)
        {
            ids = new List<string>();
            // Nothing could be read at all: the first summary waits for a run that can tell what is there.
            bool first = !state.Summarized.Contains(channel) && input.Reports != null;
            AlertMessage m = new AlertMessage();
            if (first)
            {
                m.Title = "PatchVice alerts: summary";
                Summary(m, events, o, state, input);
                foreach (AlertEvent e in events) ids.Add(e.Id);
                return m;
            }
            List<Line> lines = new List<Line>();
            Line silent = null, unread = null;
            List<string> silentNames = new List<string>(), unreadNames = new List<string>();
            foreach (AlertEvent e in events)
            {
                if (state.Has(e.Id, channel)) continue;
                // The end of a pause goes to those who heard that it started.
                if (e.Kind == AlertEvent.PauseEnded && !state.Has(AlertEvent.Paused + e.Id.Substring(e.Kind.Length), channel)) continue;
                if (e.Kind == AlertEvent.Silent)
                {
                    if (silent == null) lines.Add(silent = new Line());
                    silent.Ids.Add(e.Id);
                    silentNames.Add(e.Text);
                    continue;
                }
                if (e.Kind == AlertEvent.Unread) // 1.6 review
                {
                    if (unread == null) lines.Add(unread = new Line());
                    unread.Ids.Add(e.Id);
                    unreadNames.Add(e.Text);
                    continue;
                }
                Line one = new Line();
                one.Text = e.Text;
                one.Ids.Add(e.Id);
                lines.Add(one);
            }
            if (silent != null)
                silent.Text = (silentNames.Count == 1 ? "1 PC has" : N(silentNames.Count) + " PCs have") + " not reported for " + N(o.SilentDays) + " days or more: " + Names(silentNames);
            if (unread != null) unread.Text = UnreadText(unreadNames);
            if (lines.Count == 0) return null;
            m.Title = "PatchVice alerts";
            int shown = lines.Count > MaxLines ? MaxLines - 1 : lines.Count;
            for (int i = 0; i < shown; i++)
            {
                m.Lines.Add(lines[i].Text);
                ids.AddRange(lines[i].Ids);
            }
            if (lines.Count > shown) m.Lines.Add(N(lines.Count - shown) + " more follow with the next run.");
            return m;
        }

        // 1.6 review
        public static string UnreadText(List<string> pcs)
        {
            return "The report " + (pcs.Count == 1 ? "file of 1 PC" : "files of " + N(pcs.Count) + " PCs") + " cannot be read, so nothing is known about " + (pcs.Count == 1 ? "it: " : "them: ") + Names(pcs);
        }

        // The first message of a channel: what is there, in numbers with a few examples.
        static void Summary(AlertMessage m, List<AlertEvent> events, AlertOptions o, AlertState state, AlertInput input)
        {
            m.Lines.Add("Alerts are set up. This is what is there now; later messages bring only what is new.");
            Dictionary<string, List<AlertEvent>> by = new Dictionary<string, List<AlertEvent>>(StringComparer.Ordinal);
            foreach (AlertEvent e in events)
            {
                List<AlertEvent> l;
                if (!by.TryGetValue(e.Kind, out l)) by[e.Kind] = l = new List<AlertEvent>();
                l.Add(e);
            }
            List<AlertEvent> found;
            if (by.TryGetValue(AlertEvent.Unreadable, out found)) m.Lines.Add(found[0].Text);
            if (by.TryGetValue(AlertEvent.Broken, out found)) foreach (AlertEvent e in found) m.Lines.Add(e.Text); // 1.6 review
            if (by.TryGetValue(AlertEvent.Unread, out found)) m.Lines.Add(UnreadText(found.ConvertAll(delegate (AlertEvent e) { return e.Text; })));
            if (by.TryGetValue(AlertEvent.Paused, out found)) m.Lines.Add(found[0].Text);
            if (o.FailedRule) Count(m, by, AlertEvent.Failed, "Updates that failed on " + N(o.FailedOn) + " or more PCs: ");
            if (o.HeldRule) Count(m, by, AlertEvent.Held, "Updates on hold: ");
            if (o.ApprovalRule && state.Waiting.Count > 0) m.Lines.Add("Updates that wait for approval now: " + N(state.Waiting.Count));
            if (o.SilentRule && input.ReportsComplete)
            {
                List<string> names = new List<string>();
                if (by.TryGetValue(AlertEvent.Silent, out found)) foreach (AlertEvent e in found) names.Add(e.Text);
                m.Lines.Add("PCs that have not reported for " + N(o.SilentDays) + " days or more: " + N(names.Count) + (names.Count > 0 ? " (" + Names(names) + ")" : ""));
            }
            m.Lines.Add("Reports read: " + N(input.Reports == null ? 0 : input.Reports.Count));
        }

        static void Count(AlertMessage m, Dictionary<string, List<AlertEvent>> by, string kind, string label)
        {
            List<AlertEvent> l;
            if (!by.TryGetValue(kind, out l)) { m.Lines.Add(label + "0"); return; }
            m.Lines.Add(label + N(l.Count));
            for (int i = 0; i < l.Count && i < 3; i++) m.Lines.Add(l[i].Text);
        }
    }

    // What one run needs; tests replace all of it.
    public sealed class AlertDeps
    {
        public Func<string> Store;
        // The store at a location. Null when it is an Azure store and the saved sign-in cannot be used.
        public Func<string, ICentralStore> Open;
        public ISettingStore Prefs;
        public ISecretProtector Protector;
        public IAlertHttp Http;
        public IAlertSmtp Smtp;
        public string StateFolder;
        public Func<DateTime> NowUtc;
        public bool Demo;

        public static AlertDeps Real()
        {
            AlertDeps d = new AlertDeps();
            d.Store = CentralSettingsKeys.CurrentStore;
            // The same as /central /status: a saved sign-in only, never a window or a browser.
            d.Open = CentralCli.Deps.Real().Open;
            d.Prefs = new PrefsSettingStore();
            d.Protector = new DpapiProtector();
            d.Http = new HttpAlertHttp();
            d.Smtp = new NetAlertSmtp();
            d.StateFolder = AlertState.FolderDefault();
            d.NowUtc = delegate { return DateTime.UtcNow; };
            d.Demo = DemoMode.Active;
            return d;
        }

        // The channels that are switched on. why holds a sentence for each one that is on and cannot be used.
        public List<IAlertChannel> Channels(AlertOptions o, List<string> why)
        {
            List<IAlertChannel> l = new List<IAlertChannel>();
            if (o.Teams)
            {
                string url = AlertOptions.LoadWebhook(Prefs, Protector);
                if (url == null) why.Add("Teams: no webhook address is saved for this Windows account. Enter it on the Alerts tab.");
                else if (AlertWebhook.Check(url) != null) why.Add("Teams: the saved webhook address cannot be used. Enter it again.");
                else l.Add(new TeamsChannel(url, Http));
            }
            if (o.Mail)
            {
                string problem = o.Smtp.Problem();
                if (problem != null) why.Add("E-mail: " + problem);
                else l.Add(new MailChannel(o.Smtp, Smtp));
            }
            return l;
        }
    }

    public static class AlertRunner
    {
        public const string SignInNeeded = "PatchVice could not use the saved sign-in to the storage account: open PatchVice, sign in on the Central page with Stay signed in, and check that this PC is online.";
        public const string Busy = "PatchVice: another alert run is going on, so this one did nothing.";

        public static AlertMessage TestMessage(DateTime nowUtc)
        {
            AlertMessage m = new AlertMessage();
            m.Title = "PatchVice test message";
            m.Lines.Add("This is a test. Alerts of PatchVice arrive here.");
            m.Fact("Time", nowUtc.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture) + " UTC");
            return m;
        }

        // Where the store is, without a scheme, for the facts of a message.
        static string StoreName(string location)
        {
            if (CentralLocation.KindOf(location) != CentralLocationKind.Azure) return location.Trim();
            return new Uri(AzureAccountRules.Normalize(location)).Host;
        }

        // One run. The result is the exit code of PatchVice.exe /central /alerts.
        public static int Run(AlertDeps d, Action<string> say)
        {
            if (d.Demo) { say("Demo: nothing is sent."); return PatchCli.ExitOk; }
            AlertOptions o = AlertOptions.Load(d.Prefs);
            List<string> why = new List<string>();
            List<IAlertChannel> channels = d.Channels(o, why);
            foreach (string w in why) say(w);
            if (channels.Count == 0)
            {
                say("PatchVice: no channel is set up for this Windows account, so nothing is sent. Set up Teams or e-mail on the Alerts tab of the Central page.");
                return PatchCli.ExitFailed;
            }
            string location = d.Store();
            CentralLocationKind kind = CentralLocation.KindOf(location);
            if (kind != CentralLocationKind.Folder && kind != CentralLocationKind.Azure)
            {
                say("PatchVice: no central store that can be used is set for this Windows account.");
                return PatchCli.ExitFailed;
            }
            string path = AlertState.PathFor(d.StateFolder, location);
            IDisposable held;
            try
            {
                Directory.CreateDirectory(d.StateFolder);
                held = FolderCentralStore.TakeLock(path);
            }
            catch (CentralConflictException) { say(Busy); return PatchCli.ExitFailed; }
            catch (Exception ex) { say("PatchVice: the state file cannot be used, so nothing is sent. " + ex.Message); return PatchCli.ExitFailed; }
            using (held)
            {
                try { return RunLocked(d, o, channels, why.Count > 0, location, path, say); }
                catch (IOException ex) { say("PatchVice: the state file cannot be written. " + ex.Message); }
                catch (UnauthorizedAccessException ex) { say("PatchVice: the state file cannot be written. " + ex.Message); }
                return PatchCli.ExitFailed;
            }
        }

        static int RunLocked(AlertDeps d, AlertOptions o, List<IAlertChannel> channels, bool someUnusable, string location, string path, Action<string> say)
        {
            ICentralStore store;
            AlertInput input;
            try
            {
                store = d.Open(location);
                if (store == null) { say(SignInNeeded); return PatchCli.ExitFailed; }
                input = AlertInput.Read(store, CancellationToken.None);
            }
            catch (CentralException ex)
            {
                input = new AlertInput();
                input.Problems.Add("The central store could not be read. " + ex.Message);
            }
            DateTime now = d.NowUtc();
            AlertState state = AlertState.Load(path);
            // A channel that is switched off starts again with a summary when it is switched on.
            if (!o.Teams) state.Summarized.Remove("teams");
            if (!o.Mail) state.Summarized.Remove("mail");
            List<AlertEvent> events = AlertRules.Evaluate(input, o, state, now);
            state.LastRunUtc = now;
            // Saved before anything is sent: when this fails, nothing is sent that would be sent again and again.
            state.Save(path);
            List<string> problems = input.AllProblems(); // 1.6 review
            foreach (string p in problems) say(p);
            // One bad report file is said, but it does not make every run of the task a failed one.
            if (input.Unread.Count > 0) say(AlertRules.UnreadText(new List<string>(input.Unread)) + ".");

            bool failed = someUnusable || problems.Count > 0;
            foreach (IAlertChannel c in channels)
            {
                List<string> ids;
                AlertMessage m = AlertRules.Message(events, o, state, c.Key, input, out ids);
                if (m == null) { say(c.Name + ": nothing new."); continue; }
                m.Fact("Store", StoreName(location));
                m.Fact("Time", now.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture) + " UTC");
                try { c.Send(m); }
                catch (AlertSendException ex) { say(c.Name + ": " + ex.Message); failed = true; continue; }
                foreach (string id in ids) state.Mark(id, c.Key);
                if (input.Reports != null && !state.Summarized.Contains(c.Key)) state.Summarized.Add(c.Key);
                state.Save(path);
                say(c.Name + ": a message was sent.");
            }
            return failed ? PatchCli.ExitFailed : PatchCli.ExitOk;
        }
    }

    // The PowerShell that registers the scheduled task. PatchVice writes it and never runs it. It holds no address
    // of a webhook: the task reads the settings of the account it runs as.
    public static class AlertTaskScript
    {
        public const string FileName = "Register-PatchViceAlerts.ps1";

        // A single quoted literal. PowerShell also ends one at the typographic quotes.
        static bool Usable(string path)
        {
            if (string.IsNullOrEmpty(path) || path.Length > 260 || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
            foreach (char c in path)
                if (c < ' ' || c == '"' || c == '<' || c == '>' || c == '|' || c == '?' || c == '*' || (c >= '\u2018' && c <= '\u201B')) return false;
            return true;
        }

        public static string Build(string exePath, bool azure)
        {
            string program = Usable(exePath) ? exePath.Replace("'", "''") : @"C:\Program Files\PatchVice\PatchVice.exe";
            string account = azure
                ? ""
                : ",\n\n    # Empty: your own account, and the task runs only while you are signed in. Otherwise an account with the Reader role\n    # on the share, as DOMAIN\\name: the script asks for its password. It needs the right to log on as a batch job.\n    [string]$Account = ''";
            string register = azure ? Interactive : @"if ($Account) {
    if ($PSCmdlet.ShouldProcess($TaskName, ""Register the scheduled task for $Account"")) {
        $credential = Get-Credential -UserName $Account -Message 'The account that runs the alert task'
        Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Settings $settings -User $credential.UserName -Password $credential.GetNetworkCredential().Password -RunLevel Limited -Force | Out-Null
    }
}
else {
" + Indent(Interactive) + "\n}";
            string note = azure
                ? "For an Azure store the task runs as you, while you are signed in to Windows, because only your account has the saved sign-in to the storage account. Keep Stay signed in on."
                : "The task reads the settings of the account it runs as. When that is another account, sign in to Windows as that account once (or use runas), open PatchVice there and set the store and the Alerts tab up.";
            string s = Template.Replace("@@NOTE@@", note).Replace("@@ACCOUNT@@", account).Replace("@@REGISTER@@", register).Replace("@@PROGRAM@@", program);
            return s.Replace("\r\n", "\n").Replace("\n", "\r\n");
        }

        static string Indent(string s)
        {
            return "    " + s.Replace("\r\n", "\n").Replace("\n", "\n    ");
        }

        const string Interactive = @"if ($PSCmdlet.ShouldProcess($TaskName, 'Register the scheduled task for your account')) {
    $me = [Security.Principal.WindowsIdentity]::GetCurrent().Name
    $principal = New-ScheduledTaskPrincipal -UserId $me -LogonType Interactive -RunLevel Limited
    Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Settings $settings -Principal $principal -Force | Out-Null
}";

        const string Template = @"#Requires -Version 5.1

<#
Registers the scheduled task that sends the alerts of PatchVice. Read it before you run it, and run it once, on one
administrator PC or server. Run it with -WhatIf first to see what would change.

@@NOTE@@
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    # When the task runs, as hours and minutes on this PC.
    [ValidatePattern('^([01][0-9]|2[0-3]):[0-5][0-9]$')]
    [string]$Time = '07:00',

    # 0: once a day. Otherwise it also repeats after this many hours.
    [ValidateRange(0, 23)]
    [int]$EveryHours = 0,

    [ValidateNotNullOrEmpty()]
    [string]$ProgramPath = '@@PROGRAM@@',

    [ValidatePattern('^[A-Za-z0-9 ._-]{1,100}$')]
    [string]$TaskName = 'PatchVice alerts'@@ACCOUNT@@
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $ProgramPath -PathType Leaf)) {
    throw ""PatchVice was not found at $ProgramPath. Give the path with -ProgramPath.""
}

# The quotes keep a path with spaces in one piece.
$action = New-ScheduledTaskAction -Execute ('""{0}""' -f $ProgramPath) -Argument '/central /alerts'
$at = [DateTime]::ParseExact($Time, 'HH:mm', [Globalization.CultureInfo]::InvariantCulture)
$trigger = New-ScheduledTaskTrigger -Daily -At $at
if ($EveryHours -gt 0) {
    # -Daily takes no repetition, so it comes from a second trigger that is only used for that. The duration is given: what
    # -Once does without one is not documented and has differed between versions of Windows, and [TimeSpan]::MaxValue is refused
    # by Windows Server 2016. A daily trigger that repeats for 1 day is what Task Scheduler itself offers, and it starts afresh
    # every day at the time above.
    $trigger.Repetition = (New-ScheduledTaskTrigger -Once -At $at -RepetitionInterval (New-TimeSpan -Hours $EveryHours) -RepetitionDuration (New-TimeSpan -Days 1)).Repetition
}
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Minutes 30) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries

@@REGISTER@@
";
    }
}
