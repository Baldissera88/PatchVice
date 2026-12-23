namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Runtime.CompilerServices;

    // Where each value of a settings object came from. SmartModel.cs is fixed, so this hangs on the object, as the feed holds do.
    public sealed class SmartSettingsOrigin
    {
        public const string Policy = "policy";
        public const string Central = "central";
        public const string Local = "local";

        static readonly ConditionalWeakTable<SmartSettings, SmartSettingsOrigin> table = new ConditionalWeakTable<SmartSettings, SmartSettingsOrigin>();

        bool fromPolicy;
        readonly Dictionary<string, object> central = CentralSettings.NewValues();

        // The group of this PC in the central settings, or null.
        public string Group { get; private set; }
        // What was read from the settings feed; null when there is no SettingsFeed or a policy sets the settings.
        public CentralSettingsResult Feed { get; private set; }

        // Never null. A settings object that SmartSettingsReader.Read did not make is all local (all policy when FromPolicy).
        public static SmartSettingsOrigin Of(SmartSettings s)
        {
            SmartSettingsOrigin o;
            if (s != null && table.TryGetValue(s, out o)) return o;
            o = new SmartSettingsOrigin();
            o.fromPolicy = s != null && s.FromPolicy;
            return o;
        }

        // "policy", "central" or "local" for a setting name ("Holds" or the policy name "Hold", and so on). With any policy set,
        // every value is "policy". Values that follow from a central one (the wait days of a central ring, the restart gap of a
        // central schedule) are "central" too.
        public string Value(string name)
        {
            if (fromPolicy) return Policy;
            return IsCentral(name) ? Central : Local;
        }

        public bool IsCentral(string name)
        {
            if (fromPolicy || name == null) return false;
            if (name == "Hold") name = "Holds";
            else if (name == "SmartUpdates") name = "SmartMode";
            else if (name == "RestartEveryDays") name = "RestartSchedule";
            else if (name.StartsWith("Wait", StringComparison.Ordinal) && name.EndsWith("Days", StringComparison.Ordinal)) name = "Ring";
            return central.ContainsKey(name);
        }

        public bool AnyCentral { get { return !fromPolicy && central.Count > 0; } }

        // "Set centrally (group Office)".
        public string Words { get { return Group == null ? "Set centrally" : "Set centrally (group " + Group + ")"; } }

        // The line of the status card about the feed; null when there is no settings feed.
        public string FeedLine(DateTime now)
        {
            CentralSettingsResult f = Feed;
            if (f == null) return null;
            string from = "Central settings from " + f.FeedName;
            if (f.Settings == null || !f.FetchedUtc.HasValue)
                return from + (f.Failed ? " could not be read, so the local settings of this PC are used." : " have not been read yet, so the local settings of this PC are used.");
            DateTime read = f.FetchedUtc.Value.ToLocalTime();
            int days = (int)(now.Date - read.Date).TotalDays;
            string when = days <= 0 ? "today at " + SmartText.Clock(read) : days == 1 ? "yesterday" : days.ToString(CultureInfo.InvariantCulture) + " days ago";
            if (f.Failed) return from + " could not be read at the last run. The copy from " + when + " is used.";
            return from + ", read " + when + ".";
        }

        internal static void Attach(SmartSettings s, CentralSettingsResult feed, string group, Dictionary<string, object> values)
        {
            SmartSettingsOrigin o = new SmartSettingsOrigin();
            o.fromPolicy = s.FromPolicy;
            o.Feed = feed;
            o.Group = group;
            if (values != null)
                foreach (KeyValuePair<string, object> kv in values) o.central[kv.Key] = kv.Value;
            table.Remove(s);
            table.Add(s, o);
        }

        // The value the policy readers get for a policy name: the central one, else the local one. A local value that would undo
        // a central one is left out: the old on/off switch under a central SmartMode, own wait days under a central ring, an own
        // restart gap under a central schedule.
        internal static object Layer(Dictionary<string, object> values, string policyName, Func<string, object> local)
        {
            if (values != null)
            {
                object v;
                if (values.TryGetValue(policyName == "Hold" ? "Holds" : policyName, out v)) return v;
                if (policyName == "SmartUpdates" && values.ContainsKey("SmartMode")) return null;
                if (policyName == "RestartEveryDays" && values.ContainsKey("RestartSchedule")) return null;
                if (policyName.StartsWith("Wait", StringComparison.Ordinal) && values.ContainsKey("Ring")) return null;
            }
            return local(policyName);
        }
    }
}
