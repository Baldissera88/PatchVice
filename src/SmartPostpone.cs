namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;

    // "Postpone 1 hour" of a forced countdown counts once for each pending restart. The agent keeps that one fact here, apart from
    // the state, so it can never be taken for an update (state.FirstSeen) or a failure.
    public interface ISmartPostpone
    {
        // The time the restart of this pending restart was postponed to, or null when it was not postponed.
        DateTime? Used(DateTime pendingSince);
        // Remembers the postpone of this pending restart (it replaces one of an earlier pending restart).
        void Use(DateTime pendingSince, DateTime until);
    }

    public sealed class MemoryPostpone : ISmartPostpone
    {
        DateTime? since, until;

        public DateTime? Used(DateTime pendingSince)
        {
            return since.HasValue && SmartForce.SameInstant(since, pendingSince) ? until : null;
        }

        public void Use(DateTime pendingSince, DateTime at) { since = pendingSince; until = at; }
    }

    // Smart\postpone.json: {"pendingSince":"...","until":"..."}. Written by the agent (SYSTEM) only; a file that cannot be read counts as
    // "postponed already", so a broken file never gives a second postpone.
    public sealed class SmartPostponeFile : ISmartPostpone
    {
        const int MaxBytes = 1024;
        readonly string path;

        public SmartPostponeFile(string path) { this.path = path; }

        public static SmartPostponeFile ForThisPc() { return new SmartPostponeFile(Path.Combine(SmartPaths.Root, "postpone.json")); }

        public DateTime? Used(DateTime pendingSince)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                if (Path.DirectorySeparatorChar == '\\' && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return pendingSince;
                FileInfo fi = new FileInfo(path);
                if (fi.Length > MaxBytes) return pendingSince;
                Dictionary<string, object> d = Json.Parse(Encoding.UTF8.GetString(SafeIo.ReadLimited(path, MaxBytes)).TrimStart('\uFEFF')) as Dictionary<string, object>;
                if (d == null) return pendingSince;
                DateTime s, u;
                if (!DateTime.TryParse(Json.Text(Json.Get(d, "pendingSince")), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out s)) return pendingSince;
                if (!SmartForce.SameInstant(s, pendingSince)) return null;
                if (!DateTime.TryParse(Json.Text(Json.Get(d, "until")), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out u)) return pendingSince;
                return u;
            }
            catch (Exception) { return pendingSince; }
        }

        public void Use(DateTime pendingSince, DateTime until)
        {
            try
            {
                JsonWriter w = new JsonWriter();
                w.Begin(null);
                w.Str("pendingSince", pendingSince.ToString("o", CultureInfo.InvariantCulture));
                w.Str("until", until.ToString("o", CultureInfo.InvariantCulture));
                w.End();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                SafeIo.WriteAtomic(path, w.ToString(), new UTF8Encoding(false));
            }
            catch (Exception) { }
        }
    }
}
