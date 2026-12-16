namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;

    public static class SmartReviewTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 16, 14, 0, 0);

        // A user can make files in the Users folder, so a choice file counts only when its own user (or SYSTEM, Administrators) made it.
        public static void TestChoiceOwnerRule()
        {
            string a = "S-1-5-21-1-2-3-1001", b = "S-1-5-21-1-2-3-1002";
            T.Check(SmartPaths.ChoiceOwnerOk(a, a), "own file");
            T.Check(SmartPaths.ChoiceOwnerOk(a.ToLowerInvariant(), a), "case");
            T.Check(!SmartPaths.ChoiceOwnerOk(b, a), "made by another user");
            T.Check(SmartPaths.ChoiceOwnerOk("S-1-5-18", a), "SYSTEM");
            T.Check(SmartPaths.ChoiceOwnerOk("S-1-5-32-544", a), "Administrators");
            T.Check(!SmartPaths.ChoiceOwnerOk("S-1-5-32-545", a), "Users group");
            T.Check(!SmartPaths.ChoiceOwnerOk(null, a), "unknown owner");
            T.Check(!SmartPaths.ChoiceOwnerOk(a, null), "no SID");
        }

        public static void TestDeviceCodesThatAreNoBreakage()
        {
            foreach (int c in new int[] { 0, 14, 21, 22, 45, 47 }) T.Check(!SmartDevices.CountsAsProblem(c), "code " + c + " is not a problem");
            foreach (int c in new int[] { 1, 10, 28, 31, 43, 52 }) T.Check(SmartDevices.CountsAsProblem(c), "code " + c + " is a problem");
        }

        // Every choice of the card must be reachable from the tray menu.
        public static void TestTrayOfferHasTonightAndLater()
        {
            SmartSettings s = new SmartSettings();
            SmartStatus st = new SmartStatus();
            st.Enabled = true;
            st.WrittenAt = Now;
            st.Notice = NoticeLevel.RestartNeeded;
            st.RestartDeadline = Now.AddHours(48);
            NoticeModel m = SmartNoticeRules.TrayOffer(st, s, Now);
            T.Check(m != null, "offer");
            T.Equal("Tonight at 22:00", m.TonightLabel, "tonight");
            T.Equal(3, m.Later.Count, "three later options");
            st.Notice = NoticeLevel.DeadlineSoon;
            st.RestartDeadline = Now.AddHours(2);
            m = SmartNoticeRules.TrayOffer(st, s, Now);
            T.Check(m.TonightLabel == null, "tonight past the deadline");
            T.Equal(1, m.Later.Count, "one hour fits");
            st.Notice = NoticeLevel.Countdown;
            T.Check(SmartNoticeRules.TrayOffer(st, s, Now) == null, "a countdown cannot be delayed");
            st.Notice = NoticeLevel.RestartNeeded;
            st.Enabled = false;
            T.Check(SmartNoticeRules.TrayOffer(st, s, Now) == null, "off");
            T.Check(SmartNoticeRules.TrayOffer(null, s, Now) == null, "no status");
        }

        // The agent runs as SYSTEM: settings in the administrator's HKCU would never reach it.
        public static void TestLocalSettingsAreMachineWide()
        {
            T.Check(SmartSettingsReader.LocalKey.StartsWith("SOFTWARE\\PatchVice\\", StringComparison.Ordinal), "HKLM key");
            Func<string, string> lg = SmartSettingsReader.LocalGet;
            Action<string, string> ls = SmartSettingsReader.LocalSet;
            T.Check(lg.Method.DeclaringType == typeof(SmartSettingsReader), "default reader is the machine one");
            T.Check(ls.Method.DeclaringType == typeof(SmartSettingsReader), "default writer is the machine one");
        }

        public static void TestSettingsWriteFailureIsReported()
        {
            Action<string, string> ls = SmartSettingsReader.LocalSet;
            try
            {
                SmartSettingsReader.LocalSet = delegate (string n, string v) { throw new UnauthorizedAccessException("denied"); };
                bool threw = false;
                try { SmartSettingsReader.Write(SmartSettingsReader.Defaults(Ring.Broad)); }
                catch (InvalidOperationException ex) { threw = ex.Message.Contains("denied"); }
                T.Check(threw, "the page learns that nothing was saved");
                Dictionary<string, string> ok = new Dictionary<string, string>();
                SmartSettingsReader.LocalSet = delegate (string n, string v) { ok[n] = v; };
                SmartSettingsReader.Write(SmartSettingsReader.Defaults(Ring.Broad));
                T.Check(ok.ContainsKey("SmartEnabled"), "written");
            }
            finally { SmartSettingsReader.LocalSet = ls; }
        }

        // A microphone entry left "in use" by an app that crashed must not keep the agent busy for good.
        public static void TestAgentIgnoresStaleMicrophoneEntries()
        {
            DateTime utc = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);
            T.Check(SmartSignalRules.InUse(utc.AddMinutes(-30).ToFileTimeUtc(), 0, utc), "in a call for 30 minutes");
            T.Check(!SmartSignalRules.InUse(utc.AddDays(-3).ToFileTimeUtc(), 0, utc), "left over from three days ago");
            T.Check(!SmartSignalRules.InUse(utc.AddMinutes(-30).ToFileTimeUtc(), utc.AddMinutes(-5).ToFileTimeUtc(), utc), "stopped");
            T.Check(!SmartSignalRules.InUse(0, 0, utc), "never used");
        }

        // The ADMX allows up to 100000 MB on a metered connection; the reader must not drop a value above 10240 for the default.
        public static void TestMeteredLimitMatchesThePolicyRange()
        {
            Func<string, object> s0 = Policy.SmartSource, g0 = Policy.Source;
            try
            {
                Policy.SmartSource = delegate (string n) { return n == "SmartUpdates" ? (object)1 : n == "MeteredMaxMB" ? (object)20000 : null; };
                Policy.Source = delegate (string n) { return null; };
                T.Equal(20000L * 1024 * 1024, SmartSettingsReader.Read().MeteredMaxBytes, "20000 MB");
            }
            finally { Policy.SmartSource = s0; Policy.Source = g0; }
        }

        public static void TestEngineRestartingFlagIsExposed()
        {
            T.Check(typeof(SmartNotifyEngine).GetProperty("Restarting") != null, "tray can show Cancel the restart");
        }
    }
}
