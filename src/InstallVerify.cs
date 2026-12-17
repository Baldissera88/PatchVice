namespace PatchVice
{
    using System;
    using System.Globalization;

    // The check after an install: does Windows use the new version now? A driver often binds only after a restart, so an installer
    // that ends with exit code 0 does not prove the driver is in use. The result of the install is changed only in the cases below.
    public sealed class VerifyResult
    {
        public InstallResult Result;
        public string Message;
        // For the log, one line.
        public string Log;
        public bool Warn;
    }

    public static class InstallVerify
    {
        public const int WaitMs = 15000;
        public const int PollMs = 3000;

        // Driver, firmware and dock are read from the device, software from the uninstall keys. A BIOS applies at the restart, so
        // its version is never read to decide anything.
        public static bool Applies(UpdateKind k)
        {
            return k == UpdateKind.Driver || k == UpdateKind.Firmware || k == UpdateKind.Dock || k == UpdateKind.Software;
        }

        // result and message: what the exit code said. sleep(ms) and cancelled are given so a test does not wait.
        public static VerifyResult Check(UpdateFinding f, InstallResult result, string message, IInstalledVersionReader reader, Action<int> sleep, Func<bool> cancelled)
        {
            VerifyResult v = new VerifyResult();
            v.Result = result;
            v.Message = message;
            CatalogUpdate u = f.Update;
            if (reader == null || !Applies(u.Kind) || (result != InstallResult.Success && result != InstallResult.SuccessReboot))
            {
                v.Log = null;
                return v;
            }
            string offered = NeverOlder.Offered(u);
            string shown = string.IsNullOrEmpty(u.Version) ? offered : u.Version;
            bool software = u.Kind == UpdateKind.Software;
            string now = null;
            bool reached = false;
            bool comparable = true;
            int reads = 0;
            for (int i = 0; i <= WaitMs / PollMs; i++)
            {
                now = null;
                try { now = reader.Read(f); }
                catch (OperationCanceledException) { throw; }
                catch (Exception) { now = null; }
                reads++;
                if (!string.IsNullOrEmpty(now))
                {
                    int? c = Versions.TryCompare(now, offered);
                    if (!c.HasValue) { comparable = false; break; }
                    if (c.Value >= 0) { reached = true; break; }
                }
                if (i == WaitMs / PollMs) break;
                if (cancelled != null && cancelled()) break;
                if (sleep != null) sleep(PollMs);
            }
            bool rebootCode = result == InstallResult.SuccessReboot;
            if (reached)
            {
                string tail = rebootCode ? " Restart the PC to finish." : "";
                v.Message = "Installed " + shown + ". " + (software ? "Windows now lists " : "Windows now uses ") + now + "." + tail;
                v.Log = "Verified after " + reads + " read(s): Windows " + (software ? "lists " : "uses ") + now + ".";
                return v;
            }
            if (string.IsNullOrEmpty(now) || !comparable)
            {
                v.Message = message + " (not verified)";
                v.Log = (string.IsNullOrEmpty(now) ? "The installed version could not be read after the install" : "The installed version " + now + " cannot be compared with " + offered)
                    + ", so the install is not verified.";
                v.Warn = true;
                return v;
            }
            // Read, comparable, and still lower than what was installed.
            if (software)
            {
                v.Message = "Installed, but Windows still lists " + now + ".";
                v.Log = "After the install Windows still lists " + now + " (offered " + offered + ").";
                v.Warn = true;
                return v;
            }
            v.Result = InstallResult.SuccessReboot;
            v.Warn = true;
            if (rebootCode)
            {
                v.Message = "Installed. Windows uses the new driver after a restart (now " + now + ").";
                v.Log = "The installer asked for a restart; Windows still uses " + now + " (offered " + offered + "). It switches after the restart.";
            }
            else
            {
                v.Message = "The installer finished, but Windows still uses " + now + ". It usually switches after a restart.";
                v.Log = "Exit code 0, but Windows still uses " + now + " after " + (WaitMs / 1000).ToString(CultureInfo.InvariantCulture) + " s (offered " + offered + "). Treated as waiting for a restart.";
            }
            return v;
        }
    }
}
