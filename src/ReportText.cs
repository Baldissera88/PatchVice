namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    public enum StatusTone { Good, Info, Warn, Bad }

    // The big line of the Home page: what is the state of this PC, in plain words.
    public sealed class StatusLine
    {
        public StatusTone Tone;
        public string Headline = "", Detail = "";
    }

    // Plain-words text for the This PC pages, the reports and the ticket. No controls here, so it is tested on any platform.
    public static class PcText
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // The kinds in the order the Updates page lists them.
        public static readonly UpdateKind[] ListOrder =
        {
            UpdateKind.Bios, UpdateKind.Driver, UpdateKind.Firmware, UpdateKind.Software, UpdateKind.Dock, UpdateKind.Other
        };

        public static string GroupTitle(UpdateKind k)
        {
            switch (k)
            {
                case UpdateKind.Bios: return "BIOS";
                case UpdateKind.Driver: return "Drivers";
                case UpdateKind.Firmware: return "Firmware";
                case UpdateKind.Software: return "Software";
                case UpdateKind.Dock: return "Docks";
                default: return "Other";
            }
        }

        static string Count(int n, string one, string many)
        {
            return n.ToString(Inv) + " " + (n == 1 ? one : many);
        }

        // "1 BIOS, 3 drivers, 1 firmware" for the updates that are available.
        public static string CountsText(ScanResult scan)
        {
            if (scan == null) return "";
            List<string> parts = new List<string>();
            foreach (UpdateKind k in ListOrder)
            {
                int n = scan.AvailableOf(k);
                if (n == 0) continue;
                switch (k)
                {
                    case UpdateKind.Bios: parts.Add(n + " BIOS"); break;
                    case UpdateKind.Driver: parts.Add(Count(n, "driver", "drivers")); break;
                    case UpdateKind.Firmware: parts.Add(n + " firmware"); break;
                    case UpdateKind.Software: parts.Add(n + " software"); break;
                    case UpdateKind.Dock: parts.Add(Count(n, "dock", "docks")); break;
                    default: parts.Add(n + " other"); break;
                }
            }
            return string.Join(", ", parts.ToArray());
        }

        // The status of this PC after a scan (or before one, when scan is null).
        public static StatusLine Status(ScanResult scan, DeviceInfo device)
        {
            StatusLine s = new StatusLine();
            DeviceInfo d = scan != null && scan.Device != null ? scan.Device : device;
            string vendor = d != null && d.Vendor != Vendor.Unknown ? Vendors.Name(d.Vendor) : null;
            if (scan == null)
            {
                s.Tone = StatusTone.Info;
                s.Headline = "This PC has not been checked yet";
                s.Detail = vendor != null
                    ? "Press Scan now to compare this PC with the " + vendor + " catalog."
                    : "Press Scan now to read this PC and look for updates.";
                return s;
            }
            if (!scan.Supported)
            {
                s.Tone = StatusTone.Warn;
                if (d != null && d.IsVirtual)
                {
                    s.Headline = "This is a virtual machine";
                    s.Detail = "PatchVice finds updates for physical Dell, HP and Lenovo PCs. A virtual machine gets its drivers and firmware from its host.";
                }
                else if (d == null || d.Vendor == Vendor.Unknown)
                {
                    string maker = d != null && !string.IsNullOrEmpty(d.Manufacturer) ? d.Manufacturer.Trim() : "another make";
                    s.Headline = "PatchVice supports Dell, HP and Lenovo PCs; this is " + maker;
                    s.Detail = "There is no vendor catalog for this PC. The installed drivers are still listed on the Drivers page.";
                }
                else
                {
                    s.Headline = "This " + vendor + " model is not in the catalog";
                    s.Detail = scan.UnsupportedReason ?? "The model could not be matched to a catalog entry.";
                }
                return s;
            }
            if (scan.Error != null)
            {
                s.Tone = StatusTone.Bad;
                s.Headline = "The update list could not be made";
                s.Detail = scan.Error;
                return s;
            }
            if (scan.AvailableCount == 0 && scan.RestartCount > 0)
            {
                s.Tone = StatusTone.Info;
                int w = scan.RestartCount;
                s.Headline = w + (w == 1 ? " update finishes" : " updates finish") + " after a restart";
                s.Detail = "PatchVice installed " + (w == 1 ? "it" : "them") + " already. Windows uses " + (w == 1 ? "it" : "them") + " after the next restart.";
                return s;
            }
            if (scan.AvailableCount == 0)
            {
                s.Tone = StatusTone.Good;
                s.Headline = "This PC is up to date";
                int checkedCount = scan.Count(UpdateState.UpToDate) + scan.Count(UpdateState.Unknown);
                s.Detail = checkedCount > 0
                    ? "Compared " + checkedCount + " " + (vendor ?? "vendor") + " updates with this PC. Nothing newer is available."
                    : "Nothing newer is available from " + (vendor ?? "the vendor") + " for this PC.";
                if (scan.Count(UpdateState.Unknown) > 0)
                    s.Detail += " " + Count(scan.Count(UpdateState.Unknown), "update could not be checked", "updates could not be checked") + ", see the Updates page.";
                return s;
            }
            s.Tone = StatusTone.Info;
            int n = scan.AvailableCount;
            s.Headline = n + (n == 1 ? " update" : " updates") + " for this PC: " + CountsText(scan);
            int critical = 0;
            foreach (UpdateFinding f in scan.Findings) if (f.State == UpdateState.Available && f.Update.Severity == Severity.Critical) critical++;
            List<string> detail = new List<string>();
            if (critical > 0) { s.Tone = StatusTone.Warn; detail.Add(Count(critical, "is critical", "are critical")); }
            if (scan.AvailableOf(UpdateKind.Bios) > 0) detail.Add("The BIOS update restarts the PC to finish, so it is installed last.");
            if (scan.RestartCount > 0) detail.Add(scan.RestartCount + (scan.RestartCount == 1 ? " more finishes" : " more finish") + " after a restart");
            s.Detail = string.Join(". ", detail.ToArray());
            if (s.Detail.Length > 0 && !s.Detail.EndsWith(".")) s.Detail += ".";
            if (s.Detail.Length > 0) s.Detail = char.ToUpperInvariant(s.Detail[0]) + s.Detail.Substring(1);
            return s;
        }

        // ---------- small formats ----------

        public static string FormatSize(long bytes)
        {
            if (bytes <= 0) return "";
            if (bytes < 1024) return bytes + " B";
            double kb = bytes / 1024.0;
            if (kb < 1024) return kb.ToString(kb < 10 ? "0.#" : "0", Inv) + " KB";
            double mb = kb / 1024.0;
            if (mb < 1024) return mb.ToString(mb < 10 ? "0.#" : "0.#", Inv) + " MB";
            return (mb / 1024.0).ToString("0.0", Inv) + " GB";
        }

        public static string FormatDate(DateTime? d)
        {
            return d.HasValue ? d.Value.ToString("d MMM yyyy", Inv) : "";
        }

        public static string FormatDateTime(DateTime d)
        {
            return d.ToString("d MMM yyyy HH:mm", Inv);
        }

        // "just now", "12 minutes ago", "3 hours ago", "yesterday", else the date.
        public static string Ago(DateTime then, DateTime now)
        {
            TimeSpan t = now - then;
            if (t < TimeSpan.Zero) return FormatDateTime(then);
            if (t.TotalSeconds < 45) return "just now";
            if (t.TotalMinutes < 2) return "a minute ago";
            if (t.TotalMinutes < 60) return (int)t.TotalMinutes + " minutes ago";
            if (t.TotalHours < 2) return "an hour ago";
            if (t.TotalHours < 24) return (int)t.TotalHours + " hours ago";
            if (t.TotalDays < 2) return "yesterday";
            if (t.TotalDays < 14) return (int)t.TotalDays + " days ago";
            return FormatDate(then);
        }

        public static string SeverityText(Severity s)
        {
            switch (s)
            {
                case Severity.Critical: return "Critical";
                case Severity.Optional: return "Optional";
                default: return "Recommended";
            }
        }

        public static string StateText(UpdateState s)
        {
            switch (s)
            {
                case UpdateState.Available: return "New";
                case UpdateState.UpToDate: return "Up to date";
                case UpdateState.NotApplicable: return "Not for this PC";
                default: return "Can't check";
            }
        }

        // The chip text of a finding: "Restart needed" for one that is installed and waits for a restart.
        public static string StateText(UpdateFinding f)
        {
            return f != null && f.RestartPending ? "Restart needed" : StateText(f == null ? UpdateState.Unknown : f.State);
        }

        public static string RebootText(CatalogUpdate u)
        {
            if (u == null) return "";
            switch (u.Reboot)
            {
                case RebootBehavior.Required: return "The PC needs a restart to finish this update.";
                case RebootBehavior.PackageReboots: return "The installer restarts the PC by itself.";
                case RebootBehavior.Shutdown: return "The PC shuts down to finish this update.";
            }
            return u.RebootRequired ? "The PC needs a restart to finish this update." : "No restart needed.";
        }

        public static string ResultText(InstallResult r)
        {
            switch (r)
            {
                case InstallResult.Success: return "Installed";
                case InstallResult.SuccessReboot: return "Installed, restart needed";
                case InstallResult.RebootInitiated: return "Installed, the PC is restarting";
                case InstallResult.NotApplicable: return "Not needed on this PC";
                case InstallResult.Failed: return "Failed";
                case InstallResult.HashMismatch: return "Failed, the file check did not match";
                case InstallResult.Cancelled: return "Cancelled";
                default: return "Skipped";
            }
        }

        // The result text of a history line (the name of an InstallResult).
        public static string ResultText(string resultName)
        {
            InstallResult r;
            if (string.Equals(resultName, "RolledBack", StringComparison.OrdinalIgnoreCase)) return "Rolled back";
            if (!string.IsNullOrEmpty(resultName) && Enum.TryParse(resultName, true, out r)) return ResultText(r);
            return resultName ?? "";
        }

        // 0 good, 1 needs attention, 2 bad, 3 neutral.
        public static int ResultTone(InstallResult r)
        {
            switch (r)
            {
                case InstallResult.Success: return 0;
                case InstallResult.NotApplicable: return 3;
                case InstallResult.SuccessReboot:
                case InstallResult.RebootInitiated: return 1;
                case InstallResult.Failed:
                case InstallResult.HashMismatch: return 2;
                default: return 3;
            }
        }

        public static int ResultTone(string resultName)
        {
            InstallResult r;
            if (string.Equals(resultName, "RolledBack", StringComparison.OrdinalIgnoreCase)) return 1;
            if (!string.IsNullOrEmpty(resultName) && Enum.TryParse(resultName, true, out r)) return ResultTone(r);
            return 3;
        }

        public static string StepText(string step)
        {
            switch (step)
            {
                case "Waiting": return "Waiting";
                case "Downloading": return "Downloading";
                case "Checking": return "Verifying";
                case "Preparing": return "Preparing";
                case "Unpacking": return "Extracting";
                case "Installing": return "Installing";
                case "Done": return "Done";
                default: return step ?? "";
            }
        }

        public static string Plural(int n, string one, string many)
        {
            return n + " " + (n == 1 ? one : many);
        }

        // ---------- version text ----------

        public static string VersionChange(UpdateFinding f)
        {
            if (f == null || f.Update == null) return "";
            string to = f.Update.Version ?? "";
            string from = f.InstalledVersion;
            if (string.IsNullOrEmpty(from)) return to;
            if (string.IsNullOrEmpty(to)) return from;
            return from + " → " + to;
        }

        // The same with an ASCII arrow, for text that goes to a ticket or a file.
        public static string VersionChangeAscii(UpdateFinding f)
        {
            return VersionChange(f).Replace("→", "->");
        }

        // ---------- the list: filter, group, select ----------

        public static bool Matches(UpdateFinding f, string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return true;
            CatalogUpdate u = f.Update;
            string hay = (u.Title + " " + u.Id + " " + u.Category + " " + u.Version + " " + f.InstalledVersion + " " + Vendors.KindName(u.Kind) + " "
                + u.Description + " " + f.Reason + " " + TextOf(u.HardwareIds)).ToLowerInvariant();
            foreach (string term in query.ToLowerInvariant().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (hay.IndexOf(term, StringComparison.Ordinal) < 0) return false;
            return true;
        }

        static string TextOf(List<string> l)
        {
            return l == null ? "" : string.Join(" ", l.ToArray());
        }

        // The findings to show: the available and not-sure ones, and with showAll also the up to date and not-for-this-PC ones.
        public static List<UpdateFinding> Visible(IEnumerable<UpdateFinding> all, string query, bool showAll)
        {
            List<UpdateFinding> l = new List<UpdateFinding>();
            if (all == null) return l;
            foreach (UpdateFinding f in all)
            {
                if (f == null || f.Update == null) continue;
                bool active = f.State == UpdateState.Available || f.State == UpdateState.Unknown;
                if (!active && !showAll) continue;
                if (!Matches(f, query)) continue;
                l.Add(f);
            }
            return l;
        }

        // The ones that "Select recommended" ticks: available, and not optional (a BIOS counts).
        public static bool IsRecommended(UpdateFinding f)
        {
            return f != null && f.Update != null && Scanner.DefaultSelected(f);
        }

        public static List<UpdateFinding> Ticked(IEnumerable<UpdateFinding> all)
        {
            List<UpdateFinding> l = new List<UpdateFinding>();
            if (all == null) return l;
            foreach (UpdateFinding f in all) if (f != null && f.Update != null && f.Selected && f.State == UpdateState.Available && !f.RestartPending) l.Add(f);
            return l;
        }

        public static long TotalSize(IEnumerable<UpdateFinding> l)
        {
            long n = 0;
            foreach (UpdateFinding f in l)
            {
                n += Math.Max(0, f.Update.Size);
                if (f.Update.Files != null) foreach (PackageFile p in f.Update.Files) if (!p.External) n += Math.Max(0, p.Size);
            }
            return n;
        }

        // ---------- what the PC is doing ----------

        public static string PowerText(DeviceInfo d)
        {
            if (d == null) return "";
            if (d.HasBattery == false) return "Mains power, no battery";
            string pct = d.BatteryPercent.HasValue ? d.BatteryPercent.Value + " %" : null;
            if (d.OnAcPower == true) return pct != null ? "Plugged in, battery " + pct : "Plugged in";
            if (d.OnAcPower == false) return pct != null ? "On battery, " + pct : "On battery";
            return pct != null ? "Battery " + pct : "Not known";
        }

        public static string BitLockerText(DeviceInfo d)
        {
            if (d == null || !d.BitLockerProtectionOn.HasValue) return "Not known";
            return d.BitLockerProtectionOn.Value ? "On (suspended for a BIOS update)" : "Off";
        }

        public static string WindowsText(DeviceInfo d)
        {
            if (d == null) return "";
            string name = d.IsWindows11 ? "Windows 11" : (d.OsCaption ?? "Windows").Replace("Microsoft ", "");
            StringBuilder sb = new StringBuilder(name);
            if (!string.IsNullOrEmpty(d.OsDisplayVersion)) sb.Append(' ').Append(d.OsDisplayVersion);
            if (d.OsBuild > 0) sb.Append(", build ").Append(d.OsBuild);
            if (!string.IsNullOrEmpty(d.OsArchitecture)) sb.Append(", ").Append(d.OsArchitecture);
            return sb.ToString();
        }

        public static string BiosText(DeviceInfo d)
        {
            if (d == null) return "";
            string v = d.BiosVersion ?? d.BiosVersionRaw ?? "not known";
            return d.BiosDate.HasValue ? v + " from " + FormatDate(d.BiosDate) : v;
        }

        // The notes of a scan that the Home page lists. For a PC of a make that PatchVice does not support the reason is already the headline of
        // the status, so it is not listed a second time.
        public static List<string> NotesOf(ScanResult scan)
        {
            List<string> l = new List<string>();
            if (scan == null || scan.Warnings == null) return l;
            foreach (string w in scan.Warnings)
            {
                if (string.IsNullOrWhiteSpace(w)) continue;
                if (!scan.Supported && scan.UnsupportedReason != null && string.Equals(w.Trim(), scan.UnsupportedReason.Trim(), StringComparison.Ordinal)) continue;
                l.Add(w);
            }
            return l;
        }

        // The serial number as shown: not a placeholder of the board. Null when there is none.
        public static string SerialText(DeviceInfo d)
        {
            return d == null ? null : InventoryRules.CleanSerial(d.SerialNumber);
        }

        public static string ModelText(DeviceInfo d)
        {
            if (d == null) return "";
            string model = !string.IsNullOrEmpty(d.FriendlyModel) ? d.FriendlyModel : d.Model;
            // A PC of another make whose model is a placeholder ("System Product Name"): the board says what it is ("ASUS PRIME B650-PLUS").
            if (string.IsNullOrEmpty(model) && d.Vendor == Vendor.Unknown)
            {
                string board = InventoryRules.BoardName(d.BaseBoardManufacturer ?? d.Manufacturer, d.BaseBoardProduct);
                if (board != null) return board;
            }
            string maker = d.Vendor != Vendor.Unknown ? Vendors.Name(d.Vendor) : (d.Manufacturer ?? "").Trim();
            if (string.IsNullOrEmpty(model)) return maker.Length > 0 ? maker + " PC" : "This PC";
            if (maker.Length > 0 && model.IndexOf(maker, StringComparison.OrdinalIgnoreCase) < 0) return maker + " " + model;
            return model;
        }

        // ---------- the details of one finding, in plain words ----------

        // The line under an update that PatchVice cannot check: what to do about it comes first, so a cut-off line still says it.
        public const string ManualHint = "Install manually if you need it.";

        public static string ListWhy(UpdateFinding f)
        {
            string why = WhyText(f);
            // 1.5.1: the reason that names the drive maker's tool already says what to do.
            if (why.StartsWith(StorageFirmware.MakerToolStart, StringComparison.Ordinal)) return why;
            if (f != null && f.State == UpdateState.Unknown && !f.RestartPending) return ManualHint + " " + why;
            return why;
        }

        public const string CannotTickText = "PatchVice cannot tell what is installed, so it does not install this for you.";

        // 1.5.1: why the box of this row cannot be ticked, for the tooltip and screen readers; null for other rows.
        public static string CannotTickWhy(UpdateFinding f)
        {
            return f != null && f.State == UpdateState.Unknown && !f.RestartPending ? CannotTickText : null;
        }

        public static string WhyText(UpdateFinding f)
        {
            if (f == null) return "";
            if (!string.IsNullOrEmpty(f.Reason)) return f.Reason;
            switch (f.State)
            {
                case UpdateState.Available: return "A newer version than the one on this PC.";
                case UpdateState.UpToDate: return "This PC has this version or a newer one.";
                case UpdateState.NotApplicable: return "This update is not for this PC.";
                default: return "PatchVice cannot tell which version is installed.";
            }
        }
    }
}
