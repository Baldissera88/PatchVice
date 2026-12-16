namespace PatchVice
{
    using System;
    using System.Runtime.InteropServices;

    public sealed class PowerState
    {
        // Null when not known. A PC without a battery is on AC power.
        public bool? OnAc;
        public bool? HasBattery;
        public int? Percent;
    }

    public static class PowerRules
    {
        // GetSystemPowerStatus values: ACLineStatus 0 offline, 1 online, 255 unknown;
        // BatteryFlag 128 no battery, 255 unknown; BatteryLifePercent 0..100 or 255 unknown.
        public static PowerState Map(int acLineStatus, int batteryFlag, int batteryLifePercent)
        {
            PowerState p = new PowerState();
            if (acLineStatus == 1) p.OnAc = true;
            else if (acLineStatus == 0) p.OnAc = false;
            if (batteryFlag == 128) p.HasBattery = false;
            else if (batteryFlag != 255) p.HasBattery = true;
            if (p.HasBattery == true) p.Percent = InventoryRules.BatteryPercent(batteryLifePercent);
            if (p.HasBattery == false && !p.OnAc.HasValue) p.OnAc = true;
            return p;
        }

        // One line for people: "On battery, 54 %".
        public static string Describe(PowerState p)
        {
            if (p == null) return "Power state not known";
            string pct = p.Percent.HasValue ? ", " + p.Percent.Value + " %" : "";
            if (p.HasBattery == false) return "No battery, mains power";
            if (p.OnAc == true) return "On AC power" + pct;
            if (p.OnAc == false) return "On battery" + pct;
            return "Power state not known" + pct;
        }
    }

    public static class Power
    {
        [StructLayout(LayoutKind.Sequential)]
        struct SystemPowerStatus
        {
            public byte ACLineStatus;
            public byte BatteryFlag;
            public byte BatteryLifePercent;
            public byte SystemStatusFlag;
            public uint BatteryLifeTime;
            public uint BatteryFullLifeTime;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

        // The power state now, or null when Windows does not answer (or this is not Windows).
        public static PowerState Read()
        {
            try
            {
                SystemPowerStatus s;
                if (!GetSystemPowerStatus(out s)) return null;
                return PowerRules.Map(s.ACLineStatus, s.BatteryFlag, s.BatteryLifePercent);
            }
            catch (Exception) { return null; }
        }
    }
}
