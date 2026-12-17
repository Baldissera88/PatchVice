namespace PatchVice.Tests
{
    using System;

    public static class UpdateLogTests
    {
        public static void TestUpdateLogOnlyInAdminFolder()
        {
            DateTime now = new DateTime(2026, 12, 17, 11, 5, 9);
            T.Equal(null, UpdateLogRules.Choose("C:\\ProgramData\\PatchVice\\Logs", false, now), "no safe folder: no log");
            T.Equal(null, UpdateLogRules.Choose(null, true, now), "no folder: no log");
            string p = UpdateLogRules.Choose("C:\\ProgramData\\PatchVice\\Logs", true, now);
            T.Check(p != null && p.EndsWith("PatchVice-update-20261217-110509.log"), "admin folder: a log with the time");
        }
    }
}
