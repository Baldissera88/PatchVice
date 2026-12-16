namespace PatchVice
{
    using System;
    using System.Management;

    public static class BitLockerRules
    {
        // Win32_EncryptableVolume.ProtectionStatus: 0 off, 1 on, 2 unknown.
        public static bool? Protection(int protectionStatus)
        {
            if (protectionStatus == 1) return true;
            if (protectionStatus == 0) return false;
            return null;
        }

        // "C:" from the SystemDrive variable or the Windows folder.
        public static string SystemDrive(string systemDriveVariable, string windowsDirectory)
        {
            string d = (systemDriveVariable ?? "").Trim().TrimEnd('\\');
            if (d.Length == 2 && d[1] == ':') return d.ToUpperInvariant();
            string w = (windowsDirectory ?? "").Trim();
            if (w.Length >= 2 && w[1] == ':') return w.Substring(0, 2).ToUpperInvariant();
            return "C:";
        }
    }

    public static class BitLocker
    {
        public static string SystemDrive()
        {
            return BitLockerRules.SystemDrive(Environment.GetEnvironmentVariable("SystemDrive"), Environment.GetEnvironmentVariable("SystemRoot"));
        }

        // Protection of the system drive: true on, false off, null when it cannot be read (then warning says why).
        // Reading it needs an administrator.
        public static bool? ReadSystemDrive(out string warning)
        {
            warning = null;
            string drive = SystemDrive();
            try
            {
                ManagementScope scope = new ManagementScope(@"\\.\root\CIMV2\Security\MicrosoftVolumeEncryption");
                scope.Connect();
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT DriveLetter, ProtectionStatus FROM Win32_EncryptableVolume")))
                using (ManagementObjectCollection c = s.Get())
                {
                    foreach (ManagementBaseObject o in c)
                    {
                        using (o)
                        {
                            object letter = o["DriveLetter"];
                            if (letter == null || !string.Equals(letter.ToString().Trim(), drive, StringComparison.OrdinalIgnoreCase)) continue;
                            object ps = o["ProtectionStatus"];
                            if (ps == null) { warning = "BitLocker protection of " + drive + " is not known."; return null; }
                            bool? r = BitLockerRules.Protection(Convert.ToInt32(ps));
                            if (!r.HasValue) warning = "BitLocker protection of " + drive + " is not known.";
                            return r;
                        }
                    }
                }
                warning = "BitLocker does not manage " + drive + ".";
                return false;
            }
            catch (ManagementException ex)
            {
                if (ex.ErrorCode == ManagementStatus.AccessDenied) warning = "BitLocker status needs administrator rights.";
                else if (ex.ErrorCode == ManagementStatus.InvalidNamespace || ex.ErrorCode == ManagementStatus.NotFound) warning = "BitLocker is not available on this Windows edition.";
                else warning = "BitLocker status could not be read: " + ex.Message;
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                warning = "BitLocker status needs administrator rights.";
                return null;
            }
            catch (Exception ex)
            {
                warning = "BitLocker status could not be read: " + ex.Message;
                return null;
            }
        }
    }
}
