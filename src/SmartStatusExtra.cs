namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.CompilerServices;

    // Facts that go with a status but are not in the SmartStatus class (SmartModel.cs is fixed for 1.2). They are written to
    // status.json as extra properties and read back by the notice program with its own small reader.
    public static class SmartStatusExtra
    {
        public const string OtherUsersKey = "OtherUsersSignedIn";

        // The words the notice program shows (card and tray) when someone else is signed in and "Restart now" is refused.
        public const string OthersMessage = "Another user is signed in on this PC, so PatchVice can't restart it now. It restarts at the deadline, outside active hours.";

        // The same, once the deadline has passed.
        public const string OthersMessageOverdue = "Another user is signed in on this PC, so PatchVice can't restart it now. It restarts at the next quiet moment, outside active hours.";

        // The sentence for a status: null when nobody else is signed in.
        public static string OthersText(SmartStatus s, DateTime now)
        {
            if (!OtherUsers(s)) return null;
            return s.RestartDeadline.HasValue && s.RestartDeadline.Value <= now ? OthersMessageOverdue : OthersMessage;
        }

        // The version of PatchVice that wrote the status (the agent), for /smartstatus and the Smart updates page. Optional.
        public const string AgentVersionKey = "AgentVersion";

        sealed class Box { public bool OtherUsers; }
        sealed class VersionBox { public string Version; }

        static readonly ConditionalWeakTable<SmartStatus, VersionBox> versions = new ConditionalWeakTable<SmartStatus, VersionBox>();

        // A version as it is written in the files: 2 to 4 numbers separated by dots, at most 15 characters. Else null (not used).
        public static string CleanVersion(object v)
        {
            string s = v as string;
            if (s == null || s.Length > 15 || !System.Text.RegularExpressions.Regex.IsMatch(s, "^[0-9]{1,5}(\\.[0-9]{1,5}){1,3}$")) return null;
            return s;
        }

        public static string AgentVersion(SmartStatus s)
        {
            VersionBox b;
            return s != null && versions.TryGetValue(s, out b) ? b.Version : null;
        }

        public static void SetAgentVersion(SmartStatus s, string version)
        {
            if (s == null) return;
            versions.Remove(s);
            string v = CleanVersion(version);
            if (v != null) versions.Add(s, new VersionBox { Version = v });
        }

        // Missing or not a version (damaged or planted): null, and the rest of the status is used as it is.
        public static string ReadAgentVersion(Dictionary<string, object> status)
        {
            if (status == null) return null;
            foreach (KeyValuePair<string, object> kv in status)
                if (string.Equals(kv.Key, AgentVersionKey, StringComparison.OrdinalIgnoreCase)) return CleanVersion(kv.Value);
            return null;
        }

        static readonly ConditionalWeakTable<SmartStatus, Box> table = new ConditionalWeakTable<SmartStatus, Box>();

        // True when a user other than the one who chose is (or may be) signed in. False for a status without the fact.
        public static bool OtherUsers(SmartStatus s)
        {
            Box b;
            return s != null && table.TryGetValue(s, out b) && b.OtherUsers;
        }

        public static void SetOtherUsers(SmartStatus s, bool value)
        {
            if (s == null) return;
            table.Remove(s);
            if (value) table.Add(s, new Box { OtherUsers = true });
        }

        // The agent's side: more than one user, or a user whose SID Windows did not give, counts as other users. Null (the signed-in
        // list is not known) with someone signed in counts too. Nobody signed in: false.
        public static bool OthersFrom(List<string> signedIn, bool anyoneSignedIn)
        {
            if (signedIn == null) return anyoneSignedIn;
            if (signedIn.Count > 1) return true;
            return signedIn.Count == 1 && string.Equals(signedIn[0], SmartSignalRules.UnknownUser, StringComparison.Ordinal);
        }

        // The notice program's reader. The value must be a JSON boolean. Missing (an older agent): false. Present but not a boolean
        // (damaged or planted): true, because refusing "Restart now" is the safe side.
        public static bool ReadOtherUsers(Dictionary<string, object> status)
        {
            if (status == null) return false;
            foreach (KeyValuePair<string, object> kv in status)
                if (string.Equals(kv.Key, OtherUsersKey, StringComparison.OrdinalIgnoreCase)) return Strict(kv.Value);
            return false;
        }

        static bool Strict(object v)
        {
            return !(v is bool) || (bool)v;
        }
    }
}
