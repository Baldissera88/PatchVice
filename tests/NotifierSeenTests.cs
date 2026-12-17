namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;

    // A window without administrator rights cannot list the users' folder; it reads its own file by name.
    public static class NotifierSeenTests
    {
        public static void TestOwnFileIsFoundWithoutListing()
        {
            DateTime now = new DateTime(2026, 12, 17, 13, 55, 0);
            UserChoice c = new UserChoice();
            c.NotifierVersion = "1.2.6";
            c.WrittenAt = now.AddMinutes(-1);
            List<RunningVersion> l = new List<RunningVersion>();
            SmartVersionRules.AddOwn(l, "own.json", delegate (string f) { return c; });
            T.Equal(1, l.Count, "own notifier added");
            T.Check(SmartVersionRules.IsAlive(l[0], now), "and seen running");
            SmartVersionRules.AddOwn(l, "own.json", delegate (string f) { return c; });
            T.Equal(1, l.Count, "not added twice");
            List<RunningVersion> e = new List<RunningVersion>();
            SmartVersionRules.AddOwn(e, "own.json", delegate (string f) { return null; });
            T.Equal(0, e.Count, "no file, nothing added");
        }
    }
}
