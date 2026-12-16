namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Windows.Forms;

    // The settings of the This PC pages, saved under HKCU\Software\PatchVice.
    public static class PcSettings
    {
        public const string KindsKey = "PcKinds";
        public const string OptionalKey = "PcIncludeOptional";
        public const string CacheHoursKey = "PcCacheHours";
        public const string ScanOnStartKey = "PcScanOnStart";
        public const string SuspendBitLockerKey = "PcSuspendBitLocker";
        public const string BlockVendorRestartsKey = "PcBlockVendorRestarts";
        public const string BiosOnBatteryKey = "PcBiosOnBattery";
        public const string ProxyKey = "PcProxyUrl";

        public static readonly string[] AllKinds = { "bios", "driver", "firmware", "software", "dock" };

        // The kinds the person chose, lower case. Not saved: all five.
        public static List<string> ChosenKinds()
        {
            string v = Settings.Get(KindsKey);
            List<string> l = new List<string>();
            if (v == null) { l.AddRange(AllKinds); return l; }
            foreach (string k in v.Split(','))
            {
                string t = k.Trim().ToLowerInvariant();
                if (Array.IndexOf(AllKinds, t) >= 0 && !l.Contains(t)) l.Add(t);
            }
            return l;
        }

        public static void SaveKinds(IEnumerable<string> kinds)
        {
            List<string> l = new List<string>();
            foreach (string k in AllKinds) foreach (string c in kinds) if (c == k) l.Add(k);
            Settings.Set(KindsKey, string.Join(",", l.ToArray()));
        }

        public static UpdateKind KindOf(string name)
        {
            switch (name)
            {
                case "bios": return UpdateKind.Bios;
                case "driver": return UpdateKind.Driver;
                case "firmware": return UpdateKind.Firmware;
                case "software": return UpdateKind.Software;
                case "dock": return UpdateKind.Dock;
                default: return UpdateKind.Other;
            }
        }

        // The kinds a scan keeps: the chosen ones that the policy allows. Other is kept unless a policy limits the kinds.
        public static List<UpdateKind> ScanKinds()
        {
            List<UpdateKind> l = new List<UpdateKind>();
            foreach (string name in ChosenKinds())
                if (Policy.AllowsKind(name)) l.Add(KindOf(name));
            if (Policy.AllowedKindList == null) l.Add(UpdateKind.Other);
            return l;
        }

        public static bool KindWanted(UpdateKind k)
        {
            return ScanKinds().Contains(k);
        }

        public static bool IncludeOptional { get { return Settings.GetBool(OptionalKey, true); } }

        public static int CacheHours { get { return Settings.GetInt(CacheHoursKey, 24, 1, 168); } }

        public static bool ScanOnStart { get { return Settings.GetBool(ScanOnStartKey, false); } }

        public static bool SuspendBitLocker { get { return Settings.GetBool(SuspendBitLockerKey, true); } }

        // Stop installers from restarting the PC by themselves (switches taken out, a restart that starts anyway is stopped). On by default.
        public static bool BlockVendorRestarts { get { return Settings.GetBool(BlockVendorRestartsKey, true); } }

        // A BIOS update on battery: off unless the person turns it on, and never when the policy asks for mains power.
        public static bool AllowBiosOnBattery { get { return !Policy.RequireAcPower && Settings.GetBool(BiosOnBatteryKey, false); } }

        // An http(s) proxy address, or null for the system proxy.
        public static string ProxyUrl
        {
            get
            {
                string v = Settings.Get(ProxyKey);
                return ValidProxy(v) ? v.Trim() : null;
            }
        }

        public static bool ValidProxy(string v)
        {
            if (string.IsNullOrWhiteSpace(v)) return false;
            Uri u;
            if (!Uri.TryCreate(v.Trim(), UriKind.Absolute, out u)) return false;
            return (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps) && u.Host.Length > 0 && string.IsNullOrEmpty(u.UserInfo);
        }
    }

    // The block "Updates for this PC" of the Settings page.
    public sealed class PcUpdateSettings : ISettingsSection
    {
        public string Id { get { return "pcupdates"; } }
        public string Title { get { return "Updates for this PC"; } }
        public string Summary { get { return "Which updates PatchVice looks for on this PC, and how it installs a BIOS update."; } }
        public string Keywords { get { return "updates scan kinds bios driver firmware software dock optional catalog cache hours bitlocker battery proxy start open check dell hp lenovo"; } }

        public Control Create(IAppHost host)
        {
            FieldGrid g = new FieldGrid();
            g.Dock = DockStyle.Top;
            if (Policy.ReadOnly)
                g.Full(new SettingRow(Glyph.Shield, "Read only", "Set by your administrator. PatchVice finds and reports updates but installs nothing.", null));

            string[] titles = { "BIOS", "Drivers", "Firmware", "Software", "Docks" };
            List<string> chosen = PcSettings.ChosenKinds();
            List<CheckBox> boxes = new List<CheckBox>();
            bool limited = false;
            for (int i = 0; i < PcSettings.AllKinds.Length; i++)
            {
                string kind = PcSettings.AllKinds[i];
                CheckBox c = Ui.Check(titles[i], chosen.Contains(kind) && Policy.AllowsKind(kind));
                c.AccessibleName = "Look for " + titles[i];
                if (!Policy.AllowsKind(kind)) { c.Enabled = false; limited = true; }
                boxes.Add(c);
            }
            FlowLayoutPanel row = Ui.Row(boxes.ToArray());
            row.WrapContents = true;
            g.Add("Look for", row);
            foreach (CheckBox c in boxes)
            {
                c.CheckedChanged += delegate
                {
                    List<string> now = new List<string>();
                    for (int i = 0; i < boxes.Count; i++) if (boxes[i].Checked || !boxes[i].Enabled && chosen.Contains(PcSettings.AllKinds[i])) now.Add(PcSettings.AllKinds[i]);
                    PcSettings.SaveKinds(now);
                };
            }
            g.Note(limited ? "A kind that is greyed out is switched off by your administrator." : "Kinds that are not ticked are not listed and not installed. Takes effect at the next scan.");

            FluentToggle optional = new FluentToggle();
            optional.SetSilently(PcSettings.IncludeOptional);
            optional.Changed += delegate { Settings.SetBool(PcSettings.OptionalKey, optional.On); };
            g.Add("Optional updates", Ui.Row(optional));
            g.Note("Show the updates that the vendor rates as optional. They are never ticked for you.");

            NumericUpDown hours = LocalUi.Number(1, 168, PcSettings.CacheHours, 70);
            hours.AccessibleName = "Hours to keep the catalog";
            hours.ValueChanged += delegate { Settings.Set(PcSettings.CacheHoursKey, ((int)hours.Value).ToString()); };
            Label hl = new Label();
            hl.Text = "hours";
            hl.AutoSize = true;
            hl.Margin = new Padding(0, 6, 0, 0);
            g.Add("Keep the catalog for", Ui.Row(hours, hl));
            g.Note("A scan uses the saved catalog while it is newer than this. Refresh catalog on the Home page always downloads it again.");

            FluentToggle start = new FluentToggle();
            start.SetSilently(PcSettings.ScanOnStart);
            start.Changed += delegate { Settings.SetBool(PcSettings.ScanOnStartKey, start.On); };
            g.Add("Check when PatchVice opens", Ui.Row(start));
            g.Note("Scans this PC for updates each time the window opens. It reads this PC and the vendor catalog; nothing is installed.");

            g.Heading("BIOS updates");
            FluentToggle bitlocker = new FluentToggle();
            bitlocker.SetSilently(PcSettings.SuspendBitLocker);
            bitlocker.Changed += delegate { Settings.SetBool(PcSettings.SuspendBitLockerKey, bitlocker.On); };
            g.Add("Suspend BitLocker", Ui.Row(bitlocker));
            g.Note("Suspends BitLocker for two restarts before a BIOS update, so that the PC does not ask for the recovery key afterwards. Keep it on unless the BIOS package does it itself.");

            FluentToggle battery = new FluentToggle();
            battery.SetSilently(PcSettings.AllowBiosOnBattery);
            battery.Changed += delegate { Settings.SetBool(PcSettings.BiosOnBatteryKey, battery.On); };
            if (Policy.RequireAcPower) battery.Enabled = false;
            g.Add("Allow on battery", Ui.Row(battery));
            g.Note(Policy.RequireAcPower
                ? "Locked: your administrator requires mains power for installs."
                : "A BIOS update normally waits for mains power and at least 30 % battery. Turn this on only to allow it on battery.");

            FluentToggle noRestart = new FluentToggle();
            noRestart.SetSilently(PcSettings.BlockVendorRestarts);
            noRestart.Changed += delegate { Settings.SetBool(PcSettings.BlockVendorRestartsKey, noRestart.On); };
            g.Add("Stop installers from restarting the PC", Ui.Row(noRestart));
            g.Note("Some vendor installers restart the PC when they end. PatchVice takes the restart switch out of their command and stops a restart that starts anyway, so you restart when it suits you.");

            g.Heading("Network");
            TextBox proxy = g.Add("Proxy address", Ui.Text(Settings.Get(PcSettings.ProxyKey) ?? ""));
            proxy.AccessibleName = "Proxy address";
            proxy.Leave += delegate
            {
                string v = proxy.Text.Trim();
                if (v.Length == 0) Settings.Remove(PcSettings.ProxyKey);
                else if (PcSettings.ValidProxy(v)) Settings.Set(PcSettings.ProxyKey, v);
                else { Ui.Notify(proxy.FindForm(), "Enter the proxy as an address like http://proxy.example.com:8080. The old value was kept.", AppInfo.Name); proxy.Text = Settings.Get(PcSettings.ProxyKey) ?? ""; }
            };
            g.Note("Leave empty to use the proxy of Windows. This is for the catalogs and the downloads of PatchVice only.");
            return g;
        }
    }
}
