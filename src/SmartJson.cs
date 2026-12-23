namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    // Reads and writes the Smart updates files as JSON: the state, the status and the user's choice. Dates are ISO 8601 round trip.
    // Reading is tolerant of missing fields and of values it does not know; it never throws.
    public static class SmartJson
    {
        const int MaxEntries = 20000;
        public const int MaxChoiceBytes = 4096;

        public static string Iso(DateTime t)
        {
            return t.ToString("o", CultureInfo.InvariantCulture);
        }

        public static DateTime? ParseDate(object v)
        {
            string s = v as string;
            if (s == null || s.Length < 10 || s.Length > 40) return null;
            DateTime t;
            if (!DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out t)) return null;
            if (t.Kind == DateTimeKind.Utc) t = t.ToLocalTime();
            return t;
        }

        static Dictionary<string, object> Obj(object v) { return v as Dictionary<string, object>; }
        static List<object> Arr(object v) { return v as List<object>; }
        static string Str(Dictionary<string, object> d, string k) { return Json.Get(d, k) as string; }
        static DateTime? Date(Dictionary<string, object> d, string k) { return ParseDate(Json.Get(d, k)); }
        static bool Bool(Dictionary<string, object> d, string k, bool fallback) { object v = Json.Get(d, k); return v is bool ? (bool)v : fallback; }
        static int Int(Dictionary<string, object> d, string k, int fallback)
        {
            object v = Json.Get(d, k);
            if (v is string) return fallback;
            long? n = Json.Long(v);
            return n.HasValue && n.Value >= int.MinValue && n.Value <= int.MaxValue ? (int)n.Value : fallback;
        }

        static T Enum<T>(Dictionary<string, object> d, string k, T fallback) where T : struct
        {
            string s = Str(d, k);
            T r;
            if (s != null && s.Length > 0 && !char.IsDigit(s[0]) && s[0] != '-' && System.Enum.TryParse<T>(s, true, out r) && System.Enum.IsDefined(typeof(T), r)) return r;
            return fallback;
        }

        static void NDate(JsonWriter w, string k, DateTime? t)
        {
            if (t.HasValue) w.Str(k, Iso(t.Value)); else w.Null(k);
        }

        static List<string> Strings(object v)
        {
            List<string> l = new List<string>();
            List<object> a = Arr(v);
            if (a == null) return l;
            foreach (object o in a)
            {
                string s = o as string;
                if (s != null && l.Count < MaxEntries) l.Add(s);
            }
            return l;
        }

        static void WriteStrings(JsonWriter w, string key, List<string> l)
        {
            w.BeginArray(key);
            if (l != null)
                foreach (string s in l) w.Str(null, s);
            w.End();
        }

        static void WriteTouched(JsonWriter w, string key, TouchedUpdate t)
        {
            w.Begin(key);
            w.Str("Vendor", t.Vendor.ToString());
            w.Str("Id", t.Id);
            w.Str("Title", t.Title);
            w.Str("Family", t.Family);
            WriteStrings(w, "HardwareIds", t.HardwareIds);
            w.Str("InstalledAt", Iso(t.InstalledAt));
            w.Bool("NeedsRestart", t.NeedsRestart);
            w.End();
        }

        static TouchedUpdate ReadTouched(object v)
        {
            Dictionary<string, object> d = Obj(v);
            if (d == null) return null;
            TouchedUpdate t = new TouchedUpdate();
            t.Vendor = Enum<Vendor>(d, "Vendor", Vendor.Unknown);
            t.Id = Str(d, "Id");
            t.Title = Str(d, "Title");
            t.Family = Str(d, "Family");
            t.HardwareIds = Strings(Json.Get(d, "HardwareIds"));
            t.InstalledAt = Date(d, "InstalledAt") ?? DateTime.MinValue;
            t.NeedsRestart = Bool(d, "NeedsRestart", false);
            return t;
        }

        static void WriteProblem(JsonWriter w, string key, ProblemDevice p)
        {
            w.Begin(key);
            w.Str("DeviceId", p.DeviceId);
            w.Str("Name", p.Name);
            w.Num("Code", p.Code);
            WriteStrings(w, "HardwareIds", p.HardwareIds);
            w.End();
        }

        static ProblemDevice ReadProblem(object v)
        {
            Dictionary<string, object> d = Obj(v);
            if (d == null) return null;
            ProblemDevice p = new ProblemDevice();
            p.DeviceId = Str(d, "DeviceId");
            p.Name = Str(d, "Name");
            p.Code = Int(d, "Code", 0);
            p.HardwareIds = Strings(Json.Get(d, "HardwareIds"));
            return p;
        }

        static void WriteHealth(JsonWriter w, string key, HealthFinding h)
        {
            w.Begin(key);
            w.Str("CheckedAt", Iso(h.CheckedAt));
            w.Str("Text", h.Text);
            if (h.Device != null) WriteProblem(w, "Device", h.Device); else w.Null("Device");
            if (h.Update != null) WriteTouched(w, "Update", h.Update); else w.Null("Update");
            w.End();
        }

        static HealthFinding ReadHealth(object v)
        {
            Dictionary<string, object> d = Obj(v);
            if (d == null) return null;
            HealthFinding h = new HealthFinding();
            h.CheckedAt = Date(d, "CheckedAt") ?? DateTime.MinValue;
            h.Text = Str(d, "Text");
            h.Device = ReadProblem(Json.Get(d, "Device"));
            h.Update = ReadTouched(Json.Get(d, "Update"));
            return h;
        }

        // ---- state ----

        public static string WriteState(SmartState st)
        {
            JsonWriter w = new JsonWriter();
            w.Begin(null);
            w.Num("Version", 1);
            NDate(w, "LastRun", st.LastRun);
            NDate(w, "LastRestartRequested", st.LastRestartRequested);
            NDate(w, "RestartPendingSince", st.RestartPendingSince);
            NDate(w, "RestartDeadline", st.RestartDeadline);
            NDate(w, "BootAtInstall", st.BootAtInstall);
            NDate(w, "LastCountdownAt", st.LastCountdownAt);
            w.Bool("BaselineMissing", st.BaselineMissing);
            w.Begin("FirstSeen");
            List<string> keys = new List<string>(st.FirstSeen.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (string k in keys) w.Str(k, Iso(st.FirstSeen[k]));
            w.End();
            w.BeginArray("AwaitingCheck");
            foreach (TouchedUpdate t in st.AwaitingCheck) if (t != null) WriteTouched(w, null, t);
            w.End();
            w.BeginArray("ProblemsBefore");
            foreach (ProblemDevice p in st.ProblemsBefore) if (p != null) WriteProblem(w, null, p);
            w.End();
            WriteStrings(w, "LocalHolds", st.LocalHolds);
            w.BeginArray("Health");
            foreach (HealthFinding h in st.Health) if (h != null) WriteHealth(w, null, h);
            w.End();
            w.Begin("Failures");
            keys = new List<string>(st.Failures.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (string k in keys) w.Num(k, st.Failures[k]);
            w.End();
            w.Begin("LastFailure");
            keys = new List<string>(st.LastFailure.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (string k in keys) w.Str(k, Iso(st.LastFailure[k]));
            w.End();
            w.End();
            return w.ToString();
        }

        // Null when the text is not a JSON object.
        public static SmartState ReadState(string text)
        {
            bool complete;
            Dictionary<string, object> d = Obj(Json.Parse(text, out complete));
            if (d == null || !complete) return null;
            SmartState st = new SmartState();
            st.LastRun = Date(d, "LastRun");
            st.LastRestartRequested = Date(d, "LastRestartRequested");
            st.RestartPendingSince = Date(d, "RestartPendingSince");
            st.RestartDeadline = Date(d, "RestartDeadline");
            st.BootAtInstall = Date(d, "BootAtInstall");
            st.LastCountdownAt = Date(d, "LastCountdownAt");
            st.BaselineMissing = Bool(d, "BaselineMissing", false);
            Dictionary<string, object> fs = Obj(Json.Get(d, "FirstSeen"));
            if (fs != null)
                foreach (KeyValuePair<string, object> kv in fs)
                {
                    DateTime? t = ParseDate(kv.Value);
                    if (t.HasValue && st.FirstSeen.Count < MaxEntries) st.FirstSeen[kv.Key] = t.Value;
                }
            List<object> a = Arr(Json.Get(d, "AwaitingCheck"));
            if (a != null)
                foreach (object o in a) { TouchedUpdate t = ReadTouched(o); if (t != null && st.AwaitingCheck.Count < MaxEntries) st.AwaitingCheck.Add(t); }
            a = Arr(Json.Get(d, "ProblemsBefore"));
            if (a != null)
                foreach (object o in a) { ProblemDevice p = ReadProblem(o); if (p != null && st.ProblemsBefore.Count < MaxEntries) st.ProblemsBefore.Add(p); }
            st.LocalHolds = Strings(Json.Get(d, "LocalHolds"));
            a = Arr(Json.Get(d, "Health"));
            if (a != null)
                foreach (object o in a) { HealthFinding h = ReadHealth(o); if (h != null && st.Health.Count < MaxEntries) st.Health.Add(h); }
            Dictionary<string, object> fl = Obj(Json.Get(d, "Failures"));
            if (fl != null)
                foreach (KeyValuePair<string, object> kv in fl)
                {
                    long? n = kv.Value is string ? null : Json.Long(kv.Value);
                    if (n.HasValue && n.Value >= 0 && n.Value < 1000 && st.Failures.Count < MaxEntries) st.Failures[kv.Key] = (int)n.Value;
                }
            Dictionary<string, object> lf = Obj(Json.Get(d, "LastFailure"));
            if (lf != null)
                foreach (KeyValuePair<string, object> kv in lf)
                {
                    DateTime? t = ParseDate(kv.Value);
                    if (t.HasValue && st.LastFailure.Count < MaxEntries) st.LastFailure[kv.Key] = t.Value;
                }
            return st;
        }

        // ---- status ----

        static void WritePlanned(JsonWriter w, PlannedUpdate p)
        {
            w.Begin(null);
            CatalogUpdate u = p.Finding == null ? null : p.Finding.Update;
            if (u != null)
            {
                w.Str("Vendor", u.Vendor.ToString());
                w.Str("Id", u.Id);
                w.Str("Title", u.Title);
                w.Str("Kind", u.Kind.ToString());
                w.Str("Version", u.Version);
                w.Num("Size", u.Size);
                NDate(w, "Released", u.ReleaseDate); // 1.5.1: the pages show each update's own date
            }
            w.Str("Action", p.Action.ToString());
            w.Str("Reason", p.Reason.ToString());
            NDate(w, "NotBefore", p.NotBefore);
            w.Str("Text", p.Text);
            w.Bool("NeedsRestart", p.NeedsRestart);
            w.Bool("Disruptive", p.Disruptive);
            w.End();
        }

        static PlannedUpdate ReadPlanned(object v)
        {
            Dictionary<string, object> d = Obj(v);
            if (d == null) return null;
            PlannedUpdate p = new PlannedUpdate();
            CatalogUpdate u = new CatalogUpdate();
            u.Vendor = Enum<Vendor>(d, "Vendor", Vendor.Unknown);
            u.Id = Str(d, "Id");
            u.Title = Str(d, "Title");
            u.Kind = Enum<UpdateKind>(d, "Kind", UpdateKind.Other);
            u.Version = Str(d, "Version");
            u.ReleaseDate = Date(d, "Released"); // 1.5.1
            long? size = Json.Long(Json.Get(d, "Size"));
            u.Size = size.HasValue && size.Value > 0 ? size.Value : 0;
            UpdateFinding f = new UpdateFinding();
            f.Update = u;
            f.State = UpdateState.Available;
            p.Finding = f;
            p.Action = Enum<SmartAction>(d, "Action", SmartAction.Wait);
            p.Reason = Enum<WaitReason>(d, "Reason", WaitReason.None);
            p.NotBefore = Date(d, "NotBefore");
            p.Text = Str(d, "Text");
            p.NeedsRestart = Bool(d, "NeedsRestart", false);
            p.Disruptive = Bool(d, "Disruptive", false);
            return p;
        }

        public static string WriteStatus(SmartStatus s)
        {
            JsonWriter w = new JsonWriter();
            w.Begin(null);
            w.Num("Version", 1);
            w.Str("WrittenAt", Iso(s.WrittenAt));
            w.Bool("Enabled", s.Enabled);
            w.Str("Ring", s.Ring.ToString());
            w.Str("Summary", s.Summary);
            w.Num("Installed", s.Installed);
            w.Num("Waiting", s.Waiting);
            w.Num("Held", s.Held);
            NDate(w, "NextWindowStart", s.NextWindowStart);
            NDate(w, "RestartDeadline", s.RestartDeadline);
            w.Str("Notice", s.Notice.ToString());
            w.Str("NoticeText", s.NoticeText);
            w.Bool("CountdownStarted", s.CountdownStarted);
            NDate(w, "CountdownEnds", s.CountdownEnds);
            w.BeginArray("Items");
            foreach (PlannedUpdate p in s.Items) if (p != null) WritePlanned(w, p);
            w.End();
            w.BeginArray("Health");
            foreach (HealthFinding h in s.Health) if (h != null) WriteHealth(w, null, h);
            w.End();
            w.BeginArray("Conflicts");
            foreach (UpdateSourceConflict c in s.Conflicts) if (c != null) WriteConflict(w, c);
            w.End();
            w.Str("LastError", s.LastError);
            w.Str("Mode", s.Mode.ToString());
            w.Str("ForceHeldBecause", s.ForceHeldBecause);
            NDate(w, "RestartPendingSince", s.RestartPendingSince);
            w.Num("BlockedVendorRestarts", s.BlockedVendorRestarts);
            w.Bool(SmartStatusExtra.OtherUsersKey, SmartStatusExtra.OtherUsers(s));
            if (SmartStatusExtra.Paused(s)) // 1.6 (P)
            {
                w.Bool(SmartStatusExtra.PausedKey, true);
                w.Str(SmartStatusExtra.PauseTextKey, SmartStatusExtra.PauseText(s));
                DateTime? since = SmartStatusExtra.PauseSince(s); // 1.6 review
                if (since.HasValue) w.Str(SmartStatusExtra.PauseSinceKey, since.Value.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture));
                DateTime? until = SmartStatusExtra.PauseUntil(s);
                if (until.HasValue) w.Str(SmartStatusExtra.PauseUntilKey, until.Value.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture));
            }
            if (SmartStatusExtra.AgentVersion(s) != null) w.Str(SmartStatusExtra.AgentVersionKey, SmartStatusExtra.AgentVersion(s));
            w.End();
            return w.ToString();
        }

        static void WriteConflict(JsonWriter w, UpdateSourceConflict c)
        {
            w.Begin(null);
            w.Str("Source", c.Source);
            w.Str("Text", c.Text);
            w.Str("Fix", c.Fix);
            w.Str("Evidence", c.Evidence);
            w.End();
        }

        static UpdateSourceConflict ReadConflict(object v)
        {
            Dictionary<string, object> d = Obj(v);
            if (d == null) return null;
            UpdateSourceConflict c = new UpdateSourceConflict();
            c.Source = SmartConflicts.Clean(Str(d, "Source"));
            c.Text = Str(d, "Text");
            c.Fix = Str(d, "Fix");
            c.Evidence = Str(d, "Evidence");
            return c.Source.Length == 0 ? null : c;
        }

        public static SmartStatus ReadStatus(string text)
        {
            bool complete;
            Dictionary<string, object> d = Obj(Json.Parse(text, out complete));
            if (d == null || !complete) return null;
            SmartStatus s = new SmartStatus();
            s.WrittenAt = Date(d, "WrittenAt") ?? DateTime.MinValue;
            s.Enabled = Bool(d, "Enabled", false);
            s.Ring = Enum<Ring>(d, "Ring", Ring.Broad);
            s.Summary = Str(d, "Summary");
            s.Installed = Int(d, "Installed", 0);
            s.Waiting = Int(d, "Waiting", 0);
            s.Held = Int(d, "Held", 0);
            s.NextWindowStart = Date(d, "NextWindowStart");
            s.RestartDeadline = Date(d, "RestartDeadline");
            s.Notice = Enum<NoticeLevel>(d, "Notice", NoticeLevel.None);
            s.NoticeText = Str(d, "NoticeText");
            s.CountdownStarted = Bool(d, "CountdownStarted", false);
            s.CountdownEnds = Date(d, "CountdownEnds");
            List<object> a = Arr(Json.Get(d, "Items"));
            if (a != null)
                foreach (object o in a) { PlannedUpdate p = ReadPlanned(o); if (p != null && s.Items.Count < MaxEntries) s.Items.Add(p); }
            a = Arr(Json.Get(d, "Health"));
            if (a != null)
                foreach (object o in a) { HealthFinding h = ReadHealth(o); if (h != null && s.Health.Count < MaxEntries) s.Health.Add(h); }
            a = Arr(Json.Get(d, "Conflicts"));
            if (a != null)
                foreach (object o in a) { UpdateSourceConflict c = ReadConflict(o); if (c != null && s.Conflicts.Count < 10) s.Conflicts.Add(c); }
            s.LastError = Str(d, "LastError");
            s.Mode = Enum<SmartMode>(d, "Mode", SmartMode.On);
            s.ForceHeldBecause = Str(d, "ForceHeldBecause");
            s.RestartPendingSince = Date(d, "RestartPendingSince");
            s.BlockedVendorRestarts = Math.Max(0, Int(d, "BlockedVendorRestarts", 0));
            SmartStatusExtra.SetOtherUsers(s, SmartStatusExtra.ReadOtherUsers(d));
            SmartStatusExtra.SetAgentVersion(s, SmartStatusExtra.ReadAgentVersion(d));
            SmartStatusExtra.ReadPause(s, d); // 1.6 (P)
            return s;
        }

        // ---- the user's choice ----

        public static string WriteChoice(UserChoice c)
        {
            JsonWriter w = new JsonWriter();
            w.Begin(null);
            w.Str("Sid", c.Sid);
            w.Str("WrittenAt", Iso(c.WrittenAt));
            if (c.Busy.HasValue) w.Bool("Busy", c.Busy.Value); else w.Null("Busy");
            w.Str("BusyReason", c.BusyReason);
            if (c.IdleMinutes.HasValue) w.Num("IdleMinutes", c.IdleMinutes.Value); else w.Null("IdleMinutes");
            if (c.Locked.HasValue) w.Bool("Locked", c.Locked.Value); else w.Null("Locked");
            w.Str("Restart", c.Restart);
            NDate(w, "SnoozeUntil", c.SnoozeUntil);
            NDate(w, "NoticePendingSince", c.NoticePendingSince);
            w.Num("NoticesSeen", c.NoticesSeen);
            NDate(w, "FirstNoticeSeenAt", c.FirstNoticeSeenAt);
            string nv = SmartStatusExtra.CleanVersion(c.NotifierVersion);
            if (nv != null) w.Str("NotifierVersion", nv);
            w.End();
            return w.ToString();
        }

        // Strict. Null (with the reason in error) when the file is too big, is not an object, or has a bad value. Unknown fields are
        // ignored. now is the clock of the reader. expectedSid, when set, must equal the Sid in the file when the file has one.
        public static UserChoice ReadChoice(string text, DateTime now, string expectedSid, out string error)
        {
            error = null;
            if (text == null) { error = "No text."; return null; }
            if (Encoding.UTF8.GetByteCount(text) > MaxChoiceBytes) { error = "The file is larger than 4 KB."; return null; }
            bool complete;
            Dictionary<string, object> d = Obj(Json.Parse(text, out complete));
            if (d == null || !complete) { error = "The file is not a JSON object."; return null; }
            UserChoice c = new UserChoice();

            object v = Json.Get(d, "Sid");
            if (v != null)
            {
                string sid = v as string;
                if (sid == null || !ValidSid(sid)) { error = "Bad Sid."; return null; }
                if (expectedSid != null && !string.Equals(sid, expectedSid, StringComparison.OrdinalIgnoreCase)) { error = "The Sid is not the owner of the file."; return null; }
                c.Sid = sid;
            }
            else c.Sid = expectedSid;

            DateTime? written = ParseDate(Json.Get(d, "WrittenAt"));
            if (!written.HasValue) { error = "Bad WrittenAt."; return null; }
            if (written.Value > now.AddMinutes(5)) { error = "WrittenAt is in the future."; return null; }
            c.WrittenAt = written.Value;

            v = Json.Get(d, "Busy");
            if (v != null) { if (!(v is bool)) { error = "Bad Busy."; return null; } c.Busy = (bool)v; }
            v = Json.Get(d, "Locked");
            if (v != null) { if (!(v is bool)) { error = "Bad Locked."; return null; } c.Locked = (bool)v; }

            v = Json.Get(d, "BusyReason");
            if (v != null)
            {
                string r = v as string;
                if (r == null || r.Length > 80 || !Printable(r)) { error = "Bad BusyReason."; return null; }
                c.BusyReason = r;
            }
            v = Json.Get(d, "IdleMinutes");
            if (v != null)
            {
                long? n = v is string ? null : Json.Long(v);
                if (!n.HasValue || n.Value < 0 || n.Value > 7 * 24 * 60) { error = "Bad IdleMinutes."; return null; }
                c.IdleMinutes = (int)n.Value;
            }
            v = Json.Get(d, "Restart");
            if (v != null)
            {
                string r = v as string;
                r = r == null ? null : r.Trim().ToLowerInvariant();
                if (r != "now" && r != "tonight" && r != "later") { error = "Bad Restart."; return null; }
                c.Restart = r;
            }
            v = Json.Get(d, "SnoozeUntil");
            if (v != null)
            {
                DateTime? t = ParseDate(v);
                if (!t.HasValue || t.Value > now.AddDays(7)) { error = "Bad SnoozeUntil."; return null; }
                c.SnoozeUntil = t;
            }
            v = Json.Get(d, "NoticePendingSince");
            if (v != null)
            {
                DateTime? t = ParseDate(v);
                if (!t.HasValue || t.Value > now.AddMinutes(5)) { error = "Bad NoticePendingSince."; return null; }
                c.NoticePendingSince = t;
            }
            v = Json.Get(d, "NoticesSeen");
            if (v != null)
            {
                long? n = v is string ? null : Json.Long(v);
                if (!n.HasValue || n.Value < 0 || n.Value > 1000) { error = "Bad NoticesSeen."; return null; }
                c.NoticesSeen = (int)n.Value;
            }
            v = Json.Get(d, "FirstNoticeSeenAt");
            if (v != null)
            {
                DateTime? t = ParseDate(v);
                if (!t.HasValue || t.Value > now.AddMinutes(5)) { error = "Bad FirstNoticeSeenAt."; return null; }
                c.FirstNoticeSeenAt = t;
            }
            v = Json.Get(d, "NotifierVersion");
            if (v != null)
            {
                c.NotifierVersion = SmartStatusExtra.CleanVersion(v);
                if (c.NotifierVersion == null) { error = "Bad NotifierVersion."; return null; }
            }
            return c;
        }

        static bool ValidSid(string s)
        {
            if (s.Length < 5 || s.Length > 184 || !s.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase)) return false;
            foreach (char c in s)
                if (!(c == '-' || c == 'S' || c == 's' || (c >= '0' && c <= '9'))) return false;
            return true;
        }

        static bool Printable(string s)
        {
            foreach (char c in s)
                if (c < ' ' || c == 0x7f || c == 0x2028 || c == 0x2029 || char.IsControl(c)) return false;
            return true;
        }
    }
}
