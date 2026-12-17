namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;

    public static class TrayLockTests
    {
        public static void TestDefaultRules()
        {
            T.Check(TrayLockRules.IsLocked(null, true), "lock: on by default when Smart updates are set by policy");
            T.Check(!TrayLockRules.IsLocked(null, false), "lock: off by default otherwise");
            T.Check(TrayLockRules.IsLocked(true, false), "lock: the policy can lock without Smart updates");
            T.Check(!TrayLockRules.IsLocked(false, true), "lock: the policy can unlock a PC with Smart updates");
        }

        public static void TestMenuLines()
        {
            T.Check(!TrayLockRules.ShowExit(true) && TrayLockRules.ShowManagedLine(true), "lock: no Exit, a managed line");
            T.Check(TrayLockRules.ShowExit(false) && !TrayLockRules.ShowManagedLine(false), "lock: Exit, no managed line");
            T.Equal("Managed by your organization", TrayLockRules.ManagedLine, "lock: the words");
        }

        public static void TestServiceTrayDefaultsOn()
        {
            T.Check(TrayLockRules.ServiceTrayOn(null), "lock: the service tray is on by default");
            T.Check(TrayLockRules.ServiceTrayOn(true), "lock: on");
            T.Check(!TrayLockRules.ServiceTrayOn(false), "lock: only 0 switches it off");
        }

        public static void TestTrayWanted()
        {
            T.Check(TrayLockRules.TrayWanted(true, true, null), "lock: wanted when Smart updates are on");
            T.Check(!TrayLockRules.TrayWanted(true, false, null), "lock: not wanted when they are off");
            T.Check(TrayLockRules.TrayWanted(true, false, true), "lock: wanted when the tray policy says so");
            T.Check(!TrayLockRules.TrayWanted(false, true, true), "lock: ServiceTray 0 beats everything");
            T.Check(!TrayLockRules.TrayWanted(true, false, false), "lock: LockTray 0 does not want it");
        }

        static void With(Dictionary<string, object> main, Dictionary<string, object> smart, Action body)
        {
            Func<string, object> g0 = Policy.Source, s0 = Policy.SmartSource;
            Func<string, string> lg = SmartSettingsReader.LocalGet;
            try
            {
                Policy.Source = delegate (string n) { object v; return main.TryGetValue(n, out v) ? v : null; };
                Policy.SmartSource = delegate (string n) { object v; return smart.TryGetValue(n, out v) ? v : null; };
                SmartSettingsReader.LocalGet = delegate (string n) { return null; };
                body();
            }
            finally { Policy.Source = g0; Policy.SmartSource = s0; SmartSettingsReader.LocalGet = lg; }
        }

        public static void TestPolicyReading()
        {
            Dictionary<string, object> main = new Dictionary<string, object>();
            Dictionary<string, object> smart = new Dictionary<string, object>();
            With(main, smart, delegate
            {
                T.Check(!Policy.LockTray, "lock: not set, no Smart policy: off");
                T.Check(Policy.ServiceTray, "lock: ServiceTray not set: on");
                main[PolicyNames13Service.LockTray] = 1;
                T.Check(Policy.LockTray, "lock: LockTray 1");
                main[PolicyNames13Service.LockTray] = 0;
                T.Check(!Policy.LockTray, "lock: LockTray 0");
                main[PolicyNames13Service.LockTray] = 7;
                T.Check(Policy.LockTrayPolicy == null, "lock: a value that is not 0 or 1 counts as not set");
                main[PolicyNames13Service.ServiceTray] = 0;
                T.Check(!Policy.ServiceTray, "lock: ServiceTray 0");
            });
            Dictionary<string, object> smartOn = new Dictionary<string, object>();
            smartOn["SmartUpdates"] = 1;
            With(new Dictionary<string, object>(), smartOn, delegate
            {
                T.Check(Policy.LockTray, "lock: Smart updates set by policy lock the tray by default");
            });
        }
    }
}
