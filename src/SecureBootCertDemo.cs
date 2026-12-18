namespace PatchVice
{
    using System;
    using System.Collections.Generic;

    // Made-up Secure Boot certificate state for --demo and --shot: a Dell/HP/Lenovo PC that needs a newer BIOS first. Nothing is read.
    public sealed class DemoSecureBootSource : ISecureBootCertSource
    {
        // Tests and shots may pick another state: "bios" (default), "updated", "none", "prog".
        public static string Which = "bios";

        public bool IsAdmin { get { return true; } }
        public bool? BootedUefi() { return true; }

        public object RegistryValue(string subKey, string name)
        {
            string w = Which ?? "bios";
            if (subKey == "State" && name == "UEFISecureBootEnabled") return 1;
            if (subKey == "")
            {
                if (name == "AvailableUpdates") return w == "bios" ? 0x4004 : w == "prog" ? 0x5944 : w == "none" ? 0 : 0;
            }
            if (subKey == "Servicing")
            {
                if (name == "UEFICA2023Status") return w == "updated" ? "Updated" : w == "none" ? "NotStarted" : "InProgress";
                if (name == "WindowsUEFICA2023Capable") return w == "updated" ? 2 : w == "none" ? 0 : 1;
            }
            return null;
        }

        public List<SecureBootCertEvent> Events(int max)
        {
            List<SecureBootCertEvent> l = new List<SecureBootCertEvent>();
            DateTime t = new DateTime(2026, 12, 10, 3, 14, 0);
            if ((Which ?? "bios") == "bios") { l.Add(new SecureBootCertEvent(1795, t)); l.Add(new SecureBootCertEvent(1799, t.AddMinutes(-1))); l.Add(new SecureBootCertEvent(1036, t.AddMinutes(-9))); }
            else if (Which == "updated") l.Add(new SecureBootCertEvent(1808, t));
            return l;
        }

        public void Task(out bool? present, out bool? enabled) { present = true; enabled = true; }

        public byte[] FirmwareVariable(string name, out string problem)
        {
            problem = "not read in the demo";
            return null;
        }
    }
}
