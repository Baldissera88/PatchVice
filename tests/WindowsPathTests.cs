namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;

    // Windows refuses quotes, < > | in paths; Mono does not. These runs use WinPath, so they fail here as they would on a PC.
    public static class WindowsPathTests
    {
        static UpdateFinding Lenovo(FakeFetcher f, string id)
        {
            UpdateFinding fi = TestKit.Update(f, id, UpdateKind.Driver, "lenovo-" + id);
            CatalogUpdate u = fi.Update;
            u.Vendor = Vendor.Lenovo;
            u.Title = "Intel Serial IO Driver";
            u.ExtractCommand = "%FILE% /VERYSILENT /DIR=%DIR% /EXTRACT=\"YES\" /NORESTART";
            u.InstallCommand = "%DIR%\\SetupSerialIO.exe -s -overwrite";
            u.SuccessCodes.Clear(); u.SuccessCodes.Add(0); u.SuccessCodes.Add(3010);
            u.RebootCodes.Add(3010);
            return fi;
        }

        public static void TestWinPathRefusesWhatWindowsRefuses()
        {
            T.Check(!WinPath.IsValid("C:\\x\\<item>.log"), "angle brackets");
            T.Check(!WinPath.IsValid("\"C:\\x\\a.exe\""), "quotes");
            T.Check(WinPath.IsValid("C:\\Program Files\\PatchVice\\a b.exe"), "spaces are fine");
            bool threw = false;
            try { WinPath.Combine("C:\\x", "<item>.log"); } catch (ArgumentException) { threw = true; }
            T.Check(threw, "Combine throws like .NET on Windows");
        }

        public static void TestLenovoDryRunHasNoPathError()
        {
            using (InstallerTests.Rig r = new InstallerTests.Rig())
            {
                r.Options.DryRun = true;
                List<InstallOutcome> o = r.Run(Lenovo(r.Fetcher, "N3XSI01W"), Lenovo(r.Fetcher, "N3XHID02W"));
                foreach (InstallOutcome x in o)
                {
                    T.Equal(InstallResult.Skipped, x.Result, "dry run plans: " + x.Message);
                    T.Check(x.Message.IndexOf("Illegal", StringComparison.OrdinalIgnoreCase) < 0, "no path error: " + x.Message);
                }
            }
        }

        public static void TestLenovoInstallHasNoPathError()
        {
            using (InstallerTests.Rig r = new InstallerTests.Rig())
            {
                List<InstallOutcome> o = r.Run(Lenovo(r.Fetcher, "N3XSI01W"));
                T.Check(o[0].Message == null || o[0].Message.IndexOf("Illegal", StringComparison.OrdinalIgnoreCase) < 0, "no path error: " + o[0].Message);
                T.Check(r.Runner.Calls.Count >= 1, "the unpack and install ran");
            }
        }
    }
}
