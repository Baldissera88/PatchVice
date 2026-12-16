namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Management;

    // The devices with a problem in Device Manager, for the health check.
    public interface ISmartDevices
    {
        // Null when the devices could not be read (not the same as "no device has a problem").
        List<ProblemDevice> ReadProblems();
    }

    public static class SmartDevices
    {
        // Code 22: the person disabled it. Code 45: not connected now. Code 14: waits for a restart. Code 21: Windows is removing it.
        // Code 47: prepared for safe removal. None of these is an update breaking the device.
        public static bool CountsAsProblem(int code)
        {
            return code != 0 && code != 22 && code != 45 && code != 14 && code != 21 && code != 47;
        }

        public static ProblemDevice Make(string deviceId, string name, int code, string[] hardwareIds)
        {
            ProblemDevice p = new ProblemDevice();
            p.DeviceId = deviceId;
            p.Name = string.IsNullOrEmpty(name) ? deviceId : name;
            p.Code = code;
            if (hardwareIds != null)
                foreach (string h in hardwareIds)
                    if (!string.IsNullOrWhiteSpace(h)) p.HardwareIds.Add(h.Trim().ToUpperInvariant());
            return p;
        }
    }

    public sealed class WindowsSmartDevices : ISmartDevices
    {
        public List<ProblemDevice> ReadProblems()
        {
            List<ProblemDevice> l = new List<ProblemDevice>();
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(@"root\cimv2",
                    "SELECT PNPDeviceID, Name, ConfigManagerErrorCode, HardwareID FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0"))
                using (ManagementObjectCollection c = s.Get())
                    foreach (ManagementBaseObject o in c)
                        using (o)
                        {
                            object code = o["ConfigManagerErrorCode"];
                            int n = code == null ? 0 : Convert.ToInt32(code);
                            if (!SmartDevices.CountsAsProblem(n)) continue;
                            l.Add(SmartDevices.Make(o["PNPDeviceID"] as string, o["Name"] as string, n, o["HardwareID"] as string[]));
                        }
            }
            catch (Exception) { return null; }
            return l;
        }
    }
}
