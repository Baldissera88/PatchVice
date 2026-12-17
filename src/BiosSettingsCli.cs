namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Threading;

    // PatchVice.exe /biossettings [/json [<file>]]                  show the BIOS settings against the policy
    // PatchVice.exe /biossettings /apply /confirm [/biospassword-file <file>]   write the changes (administrator)
    // Exit codes: 0 all as wanted (or nothing is wanted), 1 some settings differ, 2 failed or a wrong command line,
    // 3010 written, restart needed, 4 this PC has no BIOS settings interface PatchVice can use.
    // /json without a file prints the JSON to the console.
    public static class BiosSettingsCli
    {
        public static string StatusWord(BiosSettingStatus s)
        {
            switch (s)
            {
                case BiosSettingStatus.Ok: return "OK";
                case BiosSettingStatus.Differs: return "Differs";
                case BiosSettingStatus.NeedsPassword: return "Needs BIOS password";
                case BiosSettingStatus.NotSupported: return "Not supported";
                case BiosSettingStatus.ReadOnly: return "Read only";
                case BiosSettingStatus.Refused: return "Not changed";
                default: return "Not set";
            }
        }

        public static string Table(BiosReport r)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("BIOS settings (" + Vendors.Name(r.Vendor) + ")");
            if (r.Error != null) { sb.AppendLine(r.Error); return sb.ToString().TrimEnd(); }
            if (r.NotSupported) { sb.AppendLine("This PC has no BIOS settings interface that PatchVice can use."); return sb.ToString().TrimEnd(); }
            sb.AppendLine(r.Enforce ? "Mode: your administrator lets PatchVice change these settings at a restart." : "Mode: report only. PatchVice changes nothing unless you apply it.");
            if (r.Read != null && r.Read.ManagedBySureAdmin) sb.AppendLine("This BIOS is managed by Sure Admin.");
            string[] head = { "Setting", "Current", "Wanted", "Status" };
            List<string[]> rows = new List<string[]>();
            foreach (BiosSettingState s in r.States)
                rows.Add(new string[] { BiosNames.Title(s.Name), s.CurrentNormalized ?? "", s.Desired ?? "", StatusWord(s.Status) });
            int[] w = new int[4];
            for (int i = 0; i < 4; i++) w[i] = head[i].Length;
            foreach (string[] row in rows) for (int i = 0; i < 4; i++) w[i] = Math.Max(w[i], Cut(row[i]).Length);
            sb.AppendLine(Line(head, w));
            foreach (string[] row in rows) sb.AppendLine(Line(row, w));
            foreach (BiosSettingState s in r.States)
                if (s.Status == BiosSettingStatus.Differs || s.Status == BiosSettingStatus.NeedsPassword || s.Status == BiosSettingStatus.Refused || (s.Status == BiosSettingStatus.ReadOnly && s.Desired != null))
                    sb.AppendLine("  " + s.Text);
            foreach (string wn in r.Warnings) sb.AppendLine("Note: " + wn);
            return sb.ToString().TrimEnd();
        }

        static string Cut(string s)
        {
            s = s ?? "";
            return s.Length > 40 ? s.Substring(0, 37) + "..." : s;
        }

        static string Line(string[] cells, int[] w)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < cells.Length; i++)
            {
                string c = Cut(cells[i]);
                sb.Append(c);
                if (i < cells.Length - 1) sb.Append(' ', w[i] - c.Length + 2);
            }
            return sb.ToString().TrimEnd();
        }

        public static string Json(BiosReport r, string version, DateTime now)
        {
            JsonWriter w = new JsonWriter();
            w.Begin(null);
            w.Num("schema", 1);
            w.Str("tool", "PatchVice");
            w.Str("version", version);
            w.Str("time", now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));
            w.Str("mode", "biossettings");
            w.Str("vendor", Vendors.Name(r.Vendor));
            w.Bool("supported", !r.NotSupported && r.Error == null);
            if (r.Error != null) w.Str("error", r.Error); else w.Null("error");
            w.Bool("enforce", r.Enforce);
            w.Bool("managedBySureAdmin", r.Read != null && r.Read.ManagedBySureAdmin);
            if (r.Read != null && r.Read.AdminPasswordSet.HasValue) w.Bool("adminPasswordSet", r.Read.AdminPasswordSet.Value); else w.Null("adminPasswordSet");
            if (r.BootedUefi.HasValue) w.Bool("bootedUefi", r.BootedUefi.Value); else w.Null("bootedUefi");
            w.Num("differing", r.Differing);
            w.BeginArray("settings");
            foreach (BiosSettingState s in r.States)
            {
                w.Begin(null);
                w.Str("name", s.Name);
                if (s.VendorName != null) w.Str("vendorName", s.VendorName); else w.Null("vendorName");
                if (s.Current != null) w.Str("current", s.Current); else w.Null("current");
                if (s.CurrentNormalized != null) w.Str("currentNormalized", s.CurrentNormalized); else w.Null("currentNormalized");
                if (s.Desired != null) w.Str("wanted", s.Desired); else w.Null("wanted");
                w.Str("status", s.Status.ToString());
                w.Str("text", s.Text ?? "");
                w.Bool("needsPresence", s.NeedsPresence);
                w.End();
            }
            w.End();
            w.End();
            return w.ToString();
        }

        // deps.ReadDevice gives the vendor. say prints a line.
        public static int Run(CliArgs a, CliDeps deps, Action<string> say)
        {
            DeviceInfo device = null;
            try { device = deps.ReadDevice != null ? deps.ReadDevice() : null; }
            catch (Exception ex) { say("PatchVice: this PC could not be read: " + ex.Message); return PatchCli.ExitFailed; }
            Vendor vendor = device != null ? device.Vendor : Vendor.Unknown;
            if (vendor == Vendor.Unknown)
            {
                say("PatchVice: BIOS settings are read for Dell, HP and Lenovo PCs only.");
                return PatchCli.ExitNotSupported;
            }
            if (a.BiosApply) return Apply(a, deps, say, device, vendor);
            BiosReport r = BiosSettingsService.Report(vendor, null);
            string version = deps.Version ?? AppInfo.Version;
            DateTime now = deps.Now != null ? deps.Now() : DateTime.Now;
            string json = null;
            if (!string.IsNullOrEmpty(a.JsonFile)) json = Json(r, version, now);
            if (a.JsonFile == "-") say(json);
            else
            {
                say(Table(r));
                if (json != null) WriteFile(a.JsonFile, json, deps, say);
            }
            if (r.NotSupported) return PatchCli.ExitNotSupported;
            if (r.Error != null) return PatchCli.ExitFailed;
            return r.Differing > 0 ? PatchCli.ExitUpdatesFound : PatchCli.ExitOk;
        }

        static void WriteFile(string file, string json, CliDeps deps, Action<string> say)
        {
            try
            {
                if (deps.WriteFile != null) deps.WriteFile(file, json);
                else
                {
                    string dir = Path.GetDirectoryName(Path.GetFullPath(file));
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllText(file, json, new UTF8Encoding(false));
                }
            }
            catch (Exception ex) { say("PatchVice: the JSON file could not be written: " + ex.Message); }
        }

        static int Apply(CliArgs a, CliDeps deps, Action<string> say, DeviceInfo device, Vendor vendor)
        {
            CliPolicy policy = deps.Policy ?? new CliPolicy();
            if (policy.ReadOnly) { say("Changing BIOS settings is switched off by your administrator (read only mode)."); return PatchCli.ExitFailed; }
            if (!a.Confirm)
            {
                say("PatchVice: /apply changes BIOS settings. They take effect after a restart, and BitLocker is suspended for one restart. Add /confirm to go on.");
                return PatchCli.ExitFailed;
            }
            if (device != null && !device.IsAdmin) { say("Changing BIOS settings needs administrator rights."); return PatchCli.ExitFailed; }
            string password = null;
            if (!string.IsNullOrEmpty(a.BiosPasswordFile))
            {
                string problem;
                password = BiosPasswordFile.Read(a.BiosPasswordFile, false, BiosSettingsService.AclFactory(), deps.ReadFile, out problem);
                if (password == null) { say("PatchVice: " + problem); return PatchCli.ExitFailed; }
            }
            BiosApplyOutcome o = BiosSettingsService.ApplyConfirmed(vendor, password, true, CancellationToken.None, say);
            say(o.Text);
            if (o.RestartNeeded) { say("Restart the PC to finish. PatchVice does not restart it."); return PatchCli.ExitRebootNeeded; }
            if (o.Aborted && o.Results.Count == 0 && o.Text == "There is nothing to change.") return PatchCli.ExitOk;
            return o.Ok ? PatchCli.ExitOk : PatchCli.ExitFailed;
        }
    }
}
