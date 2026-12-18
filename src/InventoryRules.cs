namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text.RegularExpressions;

    // The pure part of the device inventory: choosing ids, names and architecture from the raw values Windows gives.
    // No WMI and no registry here, so every rule has a test.
    public static class InventoryRules
    {
        // HKLM\SOFTWARE\PatchVice\RebootPending, written by the installer after a package that needs a restart.
        public const string RebootMarkerKey = @"SOFTWARE\PatchVice\RebootPending";

        // What asks for a restart, for the text on Home.
        public const string ReasonServicing = "Windows servicing";
        public const string ReasonWindowsUpdate = "Windows Update";
        public const string ReasonRenames = "files an installer left to replace at the next start";
        public const string ReasonPatchVice = "an install by PatchVice";

        static readonly string[] Placeholders =
        {
            "to be filled by o.e.m.", "to be filled by oem", "default string", "none", "not available", "not specified",
            "system product name", "system version", "n/a", "unknown", "type1productconfigid", "o.e.m."
        };

        public static bool IsHex4(string s)
        {
            return s != null && Regex.IsMatch(s, "^[0-9A-Fa-f]{4}$");
        }

        // Trimmed text, or null when empty or one of the placeholders makers leave in the firmware.
        public static string CleanText(string s)
        {
            if (s == null) return null;
            string t = s.Trim().Trim('\0');
            if (t.Length == 0) return null;
            string l = t.ToLowerInvariant();
            foreach (string p in Placeholders)
                if (l == p) return null;
            return t;
        }

        // The serial number, or null when it is empty or one of the placeholders that boards carry: "System Serial Number",
        // "To be filled by O.E.M.", "Default string", "0", "Not Applicable", or the same character again and again ("0000000", "xxxxxxxx").
        public static string CleanSerial(string s)
        {
            string t = CleanText(s);
            if (t == null) return null;
            string l = t.ToLowerInvariant();
            string[] marks = { "system serial number", "serial number", "not applicable", "not applicable.", "0", "default string", "to be filled by o.e.m.", "to be filled by oem", "chassis serial number", "base board serial number", "not defined", "invalid" };
            foreach (string m in marks) if (l == m) return null;
            bool same = true;
            foreach (char c in t) if (c != t[0]) { same = false; break; }
            if (same && t.Length > 1) return null;
            if (same && !char.IsLetterOrDigit(t[0])) return null;
            return t;
        }

        // The maker's short name: "ASUSTeK COMPUTER INC." -> "ASUS", "Micro-Star International Co., Ltd." -> "MSI", "Gigabyte Technology Co., Ltd." -> "Gigabyte".
        public static string ShortMaker(string maker)
        {
            string t = CleanText(maker);
            if (t == null) return null;
            string l = t.ToLowerInvariant();
            if (l.StartsWith("asus")) return "ASUS";
            if (l.StartsWith("micro-star") || l.StartsWith("msi")) return "MSI";
            if (l.StartsWith("gigabyte")) return "Gigabyte";
            if (l.StartsWith("asrock")) return "ASRock";
            string prev;
            do
            {
                prev = t;
                t = Regex.Replace(t, @"[\s,]+(inc\.?|corp\.?|corporation|co\.?|ltd\.?|limited|computer|computers|technology|technologies|international|gmbh|ag|s\.a\.|llc)\s*$", "", RegexOptions.IgnoreCase).Trim();
            } while (t != prev && t.Length > 0);
            return t.Length > 0 ? t : maker.Trim();
        }

        // "ASUS PRIME B650-PLUS": the board of a PC whose model is a placeholder. Null without a board product.
        public static string BoardName(string boardManufacturer, string boardProduct)
        {
            string product = CleanText(boardProduct);
            if (product == null) return null;
            string maker = ShortMaker(boardManufacturer);
            if (maker == null || product.StartsWith(maker, StringComparison.OrdinalIgnoreCase)) return product;
            return maker + " " + product;
        }

        // Dell: SystemSKUNumber ("0BDA"), else the SKU from MS_SystemInformation. A 4 hex value is preferred and upper case.
        public static string DellSystemId(string systemSkuNumber, string wmiSystemSku)
        {
            string[] c = { CleanText(systemSkuNumber), CleanText(wmiSystemSku) };
            foreach (string t in c)
            {
                if (t == null) continue;
                if (IsHex4(t)) return t.ToUpperInvariant();
                Match m = Regex.Match(t, @"\(([0-9A-Fa-f]{4})\)\s*$");
                if (m.Success) return m.Groups[1].Value.ToUpperInvariant();
            }
            foreach (string t in c)
                if (t != null) return t;
            return null;
        }

        // HP: the baseboard product ("8B41"), the MS_SystemInformation value as fallback.
        public static string HpSystemId(string baseBoardProduct, string wmiBaseBoardProduct)
        {
            string[] c = { CleanText(baseBoardProduct), CleanText(wmiBaseBoardProduct) };
            foreach (string t in c)
                if (t != null && IsHex4(t)) return t.ToUpperInvariant();
            foreach (string t in c)
                if (t != null) return t;
            return null;
        }

        // Lenovo machine type: the first 4 letters or digits of the model ("21HD0013GE" -> "21HD"), or of the SKU.
        public static string LenovoMachineType(string model, string systemSku)
        {
            string[] c = { model, systemSku };
            foreach (string s in c)
            {
                string t = CleanText(s);
                if (t == null) continue;
                Match m = Regex.Match(t, "^([A-Za-z0-9]{4})");
                if (m.Success) return m.Groups[1].Value.ToUpperInvariant();
            }
            return null;
        }

        // A name people know. Lenovo keeps it in Win32_ComputerSystemProduct.Version ("ThinkPad T14 Gen 4");
        // the others in the model. "HP HP EliteBook" and "Dell Inc. Latitude" lose their duplicate prefix.
        public static string FriendlyModel(Vendor vendor, string model, string productVersion)
        {
            string m = CleanText(model);
            if (vendor == Vendor.Lenovo)
            {
                string v = CleanText(productVersion);
                if (v != null && v.Length > 3) return Collapse(v);
                return m;
            }
            if (m == null) return null;
            m = Regex.Replace(m, @"^(Dell Inc\.?|Dell)\s+(?=Dell\b)", "", RegexOptions.IgnoreCase);
            m = Regex.Replace(m, @"^(HP|Hewlett[- ]Packard)\s+(?=(HP|Hewlett)\b)", "", RegexOptions.IgnoreCase);
            m = Regex.Replace(m, @"^Dell Inc\.?\s+", "", RegexOptions.IgnoreCase);
            return Collapse(m);
        }

        static string Collapse(string s)
        {
            return Regex.Replace(s.Trim(), @"\s+", " ");
        }

        public static bool IsVirtual(string manufacturer, string model)
        {
            string t = ((manufacturer ?? "") + " " + (model ?? "")).ToLowerInvariant();
            string[] marks = { "virtual machine", "vmware", "virtualbox", "qemu", "parallels", "kvm", "xen", "bochs", "hvm domu", "innotek" };
            foreach (string k in marks)
                if (t.IndexOf(k, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        // PROCESSOR_ARCHITECTURE / PROCESSOR_ARCHITEW6432 text -> "x64", "arm64", "x86", or null.
        public static string ArchFromProcessor(string s)
        {
            string t = (s ?? "").Trim().ToUpperInvariant();
            switch (t)
            {
                case "AMD64": case "X64": case "EM64T": return "x64";
                case "ARM64": return "arm64";
                case "X86": case "I386": case "I486": case "I586": case "I686": return "x86";
                default: return null;
            }
        }

        // The machine value of IsWow64Process2: 0x8664 x64, 0xAA64 ARM64, 0x14C x86.
        public static string ArchFromMachine(int machine)
        {
            switch (machine)
            {
                case 0x8664: return "x64";
                case 0xAA64: return "arm64";
                case 0x014C: return "x86";
                default: return null;
            }
        }

        // Win32_OperatingSystem.OSArchitecture: "64-bit", "32-bit", "ARM 64-bit Processor".
        public static string ArchFromOsArchitecture(string s)
        {
            string t = (s ?? "").ToLowerInvariant();
            if (t.Contains("arm") && t.Contains("64")) return "arm64";
            if (t.Contains("64")) return "x64";
            if (t.Contains("32")) return "x86";
            return null;
        }

        // The architecture of the PC when a 32-bit process runs on it: PROCESSOR_ARCHITEW6432 names the real one.
        public static string ArchFromEnvironment(string architecture, string architectureW6432)
        {
            string w = ArchFromProcessor(architectureW6432);
            if (w != null) return w;
            return ArchFromProcessor(architecture);
        }

        public static bool IsWindows11(int build)
        {
            return build >= 22000;
        }

        public static string DisplayVersion(string displayVersion, string releaseId)
        {
            string d = CleanText(displayVersion);
            if (d != null) return d;
            return CleanText(releaseId);
        }

        // "en-US" from the MUI list, else from the LCID.
        public static string OsLanguage(string[] mui, int lcid)
        {
            if (mui != null)
                foreach (string s in mui)
                    if (!string.IsNullOrEmpty(s) && s.Trim().Length > 0) return s.Trim();
            if (lcid <= 0) return null;
            try { return new CultureInfo(lcid).Name; }
            catch (Exception) { return null; }
        }

        // The embedded controller version from the two BIOS properties, "1.24". 255 means not known.
        public static string EcVersion(int? major, int? minor)
        {
            if (!major.HasValue || !minor.HasValue) return null;
            if (major.Value < 0 || major.Value >= 255 || minor.Value < 0 || minor.Value >= 255) return null;
            if (major.Value == 0 && minor.Value == 0) return null;
            return major.Value.ToString(CultureInfo.InvariantCulture) + "." + minor.Value.ToString(CultureInfo.InvariantCulture);
        }

        public static string BiosComparable(string raw)
        {
            return Versions.BiosComparable(raw);
        }

        // True when PendingFileRenameOperations holds a file that is to be replaced at the next start. The value is pairs of
        // lines: the file, then where it goes. A pair with an empty second line only deletes a file (leftovers such as the print
        // spooler's driver folders stay in the list for ever and never need a restart), so those do not count.
        public static bool HasPendingRenames(string[] values)
        {
            if (values == null) return false;
            for (int i = 0; i + 1 < values.Length; i += 2)
            {
                string from = values[i] == null ? "" : values[i].Trim('\0', ' ');
                string to = values[i + 1] == null ? "" : values[i + 1].Trim('\0', ' ');
                if (from.Length > 0 && to.Length > 0) return true;
            }
            return false;
        }

        // The marker of our own installer counts only until the PC has restarted: it holds the boot time of that moment.
        // Both are CIM date times (yyyyMMddHHmmss...). Two minutes of difference are the same boot.
        public static bool MarkerStillPending(string storedBoot, string currentBoot)
        {
            DateTime a, b;
            if (string.IsNullOrEmpty(storedBoot)) return false;
            // When the boot time cannot be read, stay careful and keep the marker.
            if (!TryCim(storedBoot, out a) || !TryCim(currentBoot, out b)) return true;
            return Math.Abs((a - b).TotalSeconds) < 120;
        }

        static bool TryCim(string s, out DateTime d)
        {
            d = DateTime.MinValue;
            if (string.IsNullOrEmpty(s) || s.Length < 14) return false;
            return DateTime.TryParseExact(s.Substring(0, 14), "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);
        }

        public static int? BatteryPercent(int raw)
        {
            if (raw < 0 || raw > 100) return null;
            return raw;
        }
    }
}
