namespace PatchVice
{
    using System;
    using System.Collections.Generic;

    // What is about to be installed, and whether it may be. No windows here, so it can be tested.
    public sealed class InstallPlan
    {
        public List<UpdateFinding> Items = new List<UpdateFinding>();
        public DeviceInfo Device;
        public bool HasBios;
        public bool NeedsRestart;
        // Titles of the updates whose installer restarts (or shuts down) the PC by itself when it ends.
        public List<string> SelfRestart = new List<string>();
        public long TotalSize;
        // Plain words for why nothing can be installed now, or null.
        public string Blocker;
        // For the BIOS password: "none", "text" (Dell and others) or "file" (HP .bin file).
        public string PasswordMode = "none";
        public bool BiosOnBattery;

        public const string PasswordNone = "none";
        public const string PasswordText = "text";
        public const string PasswordFile = "file";

        public static InstallPlan Make(IEnumerable<UpdateFinding> ticked, DeviceInfo device, bool isAdmin)
        {
            return Make(ticked, device, isAdmin, Policy.ReadOnly, Policy.DisableBiosUpdates, Policy.RequireAcPower, PcSettings.AllowBiosOnBattery);
        }

        public static InstallPlan Make(IEnumerable<UpdateFinding> ticked, DeviceInfo device, bool isAdmin, bool readOnly, bool disableBios, bool requireAc, bool allowBiosOnBattery)
        {
            InstallPlan p = new InstallPlan();
            p.Device = device;
            List<UpdateFinding> list = new List<UpdateFinding>();
            if (ticked != null) foreach (UpdateFinding f in ticked) if (f != null && f.State == UpdateState.Available) list.Add(f);
            p.Items = InstallerRules.Order(list);
            Vendor vendor = device != null ? device.Vendor : Vendor.Unknown;
            foreach (UpdateFinding f in p.Items)
            {
                p.TotalSize += Math.Max(0, f.Update.Size);
                if (f.Update.Kind == UpdateKind.Bios)
                {
                    p.HasBios = true;
                    if (!string.IsNullOrEmpty(f.Update.PasswordArgument)) p.PasswordMode = vendor == Vendor.HP ? PasswordFile : PasswordText;
                }
                if (f.Update.Reboot != RebootBehavior.None || f.Update.RebootRequired) p.NeedsRestart = true;
                if (f.Update.Reboot == RebootBehavior.PackageReboots || f.Update.Reboot == RebootBehavior.Shutdown) p.SelfRestart.Add(f.Update.Title ?? f.Update.Id ?? "");
            }
            bool onBattery = device != null && device.OnAcPower == false;
            p.BiosOnBattery = p.HasBios && onBattery;
            if (readOnly) p.Blocker = "Read only: set by your administrator.";
            else if (p.Items.Count == 0) p.Blocker = "Tick the updates to install first.";
            else if (!isAdmin) p.Blocker = "Installing needs administrator rights. Restart PatchVice as administrator.";
            else if (p.HasBios && disableBios) p.Blocker = "Your administrator turned off BIOS updates. Untick the BIOS update.";
            else if (requireAc && onBattery) p.Blocker = "Your administrator asks for mains power while installing. Plug the PC in.";
            else if (p.HasBios && onBattery && !allowBiosOnBattery) p.Blocker = "Plug the PC in before a BIOS update. It must not run on battery.";
            else if (p.HasBios && device != null && device.BatteryPercent.HasValue && device.OnAcPower != true && device.BatteryPercent.Value < 30) p.Blocker = "The battery is below 30%. Plug the PC in before a BIOS update.";
            else if (p.HasBios && device != null && device.RebootPending == true) p.Blocker = "A restart is waiting on this PC. Restart it before a BIOS update.";
            return p;
        }

        public List<string> Titles()
        {
            List<string> l = new List<string>();
            foreach (UpdateFinding f in Items) l.Add(f.Update.Title);
            return l;
        }
    }
}
