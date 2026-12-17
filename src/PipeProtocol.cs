namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    // The pipe \\.\pipe\PatchVice between the service and the tray or the app. One request per connection, one JSON line each way,
    // at most 4 KB. The request has a strict schema; anything else is refused.
    //   {"op":"status"}                                      anyone who is signed in
    //   {"op":"runnow"}                                      an elevated administrator
    //   {"op":"choice","restart":"now|tonight|later","snoozeUntil":"yyyy-MM-ddTHH:mm:ss"}   only for the caller's own session
    public sealed class PipeRequest
    {
        public string Op;
        public string Restart;
        public DateTime? SnoozeUntil;
    }

    public static class PipeProtocol
    {
        public const string PipeName = @"\\.\pipe\PatchVice";
        public const string PipeShortName = "PatchVice";
        public const int MaxBytes = 4096;
        public const int TimeoutMs = 5000;
        public const string OpStatus = "status", OpRunNow = "runnow", OpChoice = "choice";
        const string Stamp = "yyyy-MM-ddTHH:mm:ss";

        // The security descriptor of the pipe: SYSTEM and Administrators full, Interactive users read and write, the network denied.
        // Users get 0x12019b (FILE_GENERIC_READ | FILE_GENERIC_WRITE without FILE_CREATE_PIPE_INSTANCE, which is the same bit as
        // FILE_APPEND_DATA in GW): with GW a user could make server instances of this pipe while the service runs.
        public const string UserRights = "0x12019b";
        public const string Sddl = "D:(D;;GA;;;NU)(A;;GA;;;SY)(A;;GA;;;BA)(A;;" + UserRights + ";;;IU)";

        // Null and an error sentence when the line is not a valid request.
        public static PipeRequest Parse(string line, out string error)
        {
            error = null;
            if (line == null) { error = "No request."; return null; }
            if (Encoding.UTF8.GetByteCount(line) > MaxBytes) { error = "The request is too long."; return null; }
            bool complete;
            Dictionary<string, object> d = Json.Parse(line.Trim(), out complete) as Dictionary<string, object>;
            if (d == null || !complete) { error = "The request is not valid."; return null; }
            foreach (string key in d.Keys)
                if (key != "op" && key != "restart" && key != "snoozeUntil") { error = "The request has a field that is not known."; return null; }
            string op = Json.Get(d, "op") as string;
            PipeRequest r = new PipeRequest();
            if (op == OpStatus || op == OpRunNow)
            {
                if (d.Count != 1) { error = "The request has fields that this request does not take."; return null; }
                r.Op = op;
                return r;
            }
            if (op != OpChoice) { error = "The request is not known."; return null; }
            r.Op = op;
            string restart = Json.Get(d, "restart") as string;
            if (restart != SmartChoiceRules.RestartNow && restart != SmartChoiceRules.RestartTonight && restart != SmartChoiceRules.RestartLater)
            { error = "The choice is not known."; return null; }
            r.Restart = restart;
            object until;
            bool hasUntil = d.TryGetValue("snoozeUntil", out until);
            if (restart == SmartChoiceRules.RestartNow)
            {
                if (hasUntil && until != null) { error = "A restart now has no time."; return null; }
                return r;
            }
            string s = until as string;
            DateTime t;
            if (s == null || !DateTime.TryParseExact(s, Stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) { error = "The time is not valid."; return null; }
            r.SnoozeUntil = t;
            return r;
        }

        public static string Request(string op)
        {
            return "{\"op\":" + JsonWriter.Quote(op) + "}";
        }

        public static string ChoiceRequest(string restart, DateTime? until)
        {
            string s = "{\"op\":\"choice\",\"restart\":" + JsonWriter.Quote(restart);
            if (until.HasValue) s += ",\"snoozeUntil\":" + JsonWriter.Quote(until.Value.ToString(Stamp, CultureInfo.InvariantCulture));
            return s + "}";
        }

        public static string Error(string text)
        {
            return "{\"ok\":false,\"error\":" + JsonWriter.Quote(text) + "}";
        }

        public static string Ok()
        {
            return "{\"ok\":true}";
        }
    }

    // What the service says about itself.
    public sealed class SvcStatus
    {
        public string Version;
        public bool SmartEnabled;
        public bool AgentRunning;
        public DateTime? LastRun;
        public DateTime? NextRun;
        public int TraysStarted;
    }

    public sealed class PipeReply
    {
        public bool Ok;
        public string Error;
        public SvcStatus Status;
    }

    // Who is on the other end, as Windows says it. Real: GetNamedPipeClient*Id, ImpersonateNamedPipeClient. Tests: a fake.
    public interface IPipeCaller
    {
        // GetNamedPipeClientSessionId.
        int SessionId { get; }
        // GetNamedPipeClientProcessId.
        int ProcessId { get; }
        // ProcessIdToSessionId of ProcessId.
        int ProcessSessionId { get; }
        // The user's SID from the impersonated token, or null.
        string Sid { get; }
        // The impersonated token is an elevated member of Administrators.
        bool IsElevatedAdmin { get; }
    }

    public sealed class PipeChoiceResult
    {
        public bool Written;
        public string Error;
    }

    // What the service does for a request.
    public interface IPipeActions
    {
        SvcStatus Status();
        bool RunNow();
        // The deadline of the pending restart from status.json, or null.
        DateTime? RestartDeadline();
        PipeChoiceResult WriteChoice(string sid, string restart, DateTime? until);
    }

    // The authorization rules and the answer. Pure: the caller and the actions are given.
    public static class PipeHandler
    {
        public const int MaxSnoozeDays = 7;

        public static string Handle(string line, IPipeCaller caller, IPipeActions actions, DateTime now)
        {
            string error;
            PipeRequest r = PipeProtocol.Parse(line, out error);
            if (r == null) return PipeProtocol.Error(error);
            if (caller == null || actions == null) return PipeProtocol.Error("The service cannot check who asks.");
            try
            {
                if (r.Op == PipeProtocol.OpStatus) return StatusJson(actions.Status());
                if (r.Op == PipeProtocol.OpRunNow) return RunNow(caller, actions);
                return Choice(r, caller, actions, now);
            }
            catch (Exception) { return PipeProtocol.Error("The service could not do that."); }
        }

        static string RunNow(IPipeCaller caller, IPipeActions actions)
        {
            if (!caller.IsElevatedAdmin) return PipeProtocol.Error("Only an administrator can start a run now.");
            return actions.RunNow() ? PipeProtocol.Ok() : PipeProtocol.Error("A run cannot start now (Smart updates are off, or one is running).");
        }

        // A choice counts only for the session of the caller's own process, and is written for that user's SID.
        public static bool OwnSession(IPipeCaller c)
        {
            return c != null && c.SessionId > 0 && c.SessionId == c.ProcessSessionId;
        }

        static string Choice(PipeRequest r, IPipeCaller caller, IPipeActions actions, DateTime now)
        {
            if (!OwnSession(caller)) return PipeProtocol.Error("A choice is taken only from a signed-in session.");
            string sid = caller.Sid;
            if (!SmartChoiceFile.ValidSid(sid)) return PipeProtocol.Error("The user could not be identified.");
            DateTime? until = null;
            if (r.Restart != SmartChoiceRules.RestartNow)
            {
                DateTime t = r.SnoozeUntil.Value;
                if (t > now.AddDays(MaxSnoozeDays)) t = now.AddDays(MaxSnoozeDays);
                until = SmartChoiceRules.Clamp(t, now, actions.RestartDeadline());
                if (!until.HasValue) return PipeProtocol.Error("The restart cannot be delayed any more.");
            }
            PipeChoiceResult w = actions.WriteChoice(sid, r.Restart, until);
            if (w == null || !w.Written) return PipeProtocol.Error(w != null && w.Error != null ? w.Error : "The choice could not be saved.");
            return PipeProtocol.Ok();
        }

        public static string StatusJson(SvcStatus s)
        {
            JsonWriter w = new JsonWriter(true);
            w.Begin(null);
            w.Bool("ok", true);
            w.Str("service", s == null ? null : s.Version);
            w.Bool("smart", s != null && s.SmartEnabled);
            w.Bool("agentRunning", s != null && s.AgentRunning);
            w.Str("lastRun", s != null && s.LastRun.HasValue ? s.LastRun.Value.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) : null);
            w.Str("nextRun", s != null && s.NextRun.HasValue ? s.NextRun.Value.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) : null);
            w.Num("traysStarted", s == null ? 0 : s.TraysStarted);
            w.End();
            return w.ToString();
        }

        // The answer text read by a client. Strict too: a line that is not an answer gives null.
        public static PipeReply ParseReply(string line)
        {
            if (string.IsNullOrEmpty(line) || line.Length > PipeProtocol.MaxBytes) return null;
            bool complete;
            Dictionary<string, object> d = Json.Parse(line.Trim(), out complete) as Dictionary<string, object>;
            if (d == null || !complete || !(Json.Get(d, "ok") is bool)) return null;
            PipeReply r = new PipeReply();
            r.Ok = (bool)Json.Get(d, "ok");
            if (!r.Ok) { r.Error = Json.Get(d, "error") as string; return r; }
            if (d.ContainsKey("smart"))
            {
                SvcStatus s = new SvcStatus();
                s.Version = Json.Get(d, "service") as string;
                s.SmartEnabled = Json.Get(d, "smart") is bool && (bool)Json.Get(d, "smart");
                s.AgentRunning = Json.Get(d, "agentRunning") is bool && (bool)Json.Get(d, "agentRunning");
                s.LastRun = Time(Json.Get(d, "lastRun"));
                s.NextRun = Time(Json.Get(d, "nextRun"));
                s.TraysStarted = (int)(Json.Long(Json.Get(d, "traysStarted")) ?? 0);
                r.Status = s;
            }
            return r;
        }

        static DateTime? Time(object v)
        {
            string s = v as string;
            DateTime t;
            if (s != null && DateTime.TryParseExact(s, "yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) return t;
            return null;
        }
    }

    // The client checks the process at the other end is the service before it trusts an answer.
    public static class PipeServerCheck
    {
        public static bool IsService(int serverPid, int servicePid)
        {
            return serverPid > 0 && servicePid > 0 && serverPid == servicePid;
        }
    }
}
