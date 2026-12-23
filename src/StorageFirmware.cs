namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Text.RegularExpressions;

    // One disk of this PC: the model and firmware revision Windows reports. No serial number.
    public sealed class DiskInfo
    {
        public string Model;
        public string FirmwareRevision;
        // "NVMe", "SATA" and so on, for the text only.
        public string BusType;
    }

    public interface IStorageInfo
    {
        // The internal NVMe and SATA disks; an empty list when nothing could be read.
        List<DiskInfo> Disks();
    }

    public enum StorageResult { NotChecked, NotApplicable, Installed, Available, Unsure }

    public sealed class StorageVerdict
    {
        public StorageResult Result;
        // Plain words for the details of the update.
        public string Reason;
        // "Your drive: SAMSUNG MZVL2512HDJD-00BL7, firmware GXA7801Q." Always set when disks are known.
        public string YourDrive;
        public DiskInfo Drive;
        // The firmware the package brings, when known.
        public string TargetFirmware;
        // 1.5.1: set when the package names no drive and the drive of this PC is a shop model of another maker than the PC's.
        public string MakerTool;
    }

    // Lenovo SSD firmware packages (Storage, "Solid State Drive Firmware ..."): PatchVice reads the disks itself and decides without
    // running Lenovo's detection program. A package for a drive that this PC does not have is not applicable.
    public static class StorageFirmware
    {
        // Set by Wiring or the scan; null: no disk information (Mono, tests that do not set it).
        public static IStorageInfo Source;
        // The readme text of a package, or null. Only asked when the package XML names no drive.
        public static Func<CatalogUpdate, string> ReadmeSource;

        public static bool IsStoragePackage(CatalogUpdate u)
        {
            if (u == null) return false;
            if (u.Vendor != Vendor.Lenovo && u.Vendor != Vendor.Dell && u.Vendor != Vendor.HP) return false;
            string raw;
            string title = (u.Title ?? "") + " " + (u.Extra.TryGetValue("RawTitle", out raw) ? raw : "");
            string cat = u.Category ?? "";
            bool fw = title.IndexOf("Firmware", StringComparison.OrdinalIgnoreCase) >= 0;
            if (title.IndexOf("Solid State", StringComparison.OrdinalIgnoreCase) >= 0 && fw) return true;
            bool storageCat = cat.IndexOf("Storage", StringComparison.OrdinalIgnoreCase) >= 0;
            if (storageCat && (fw || title.IndexOf("SSD", StringComparison.OrdinalIgnoreCase) >= 0)) return true;
            // Dell and HP name the drive in the title ("SK hynix PC711 NVMe SSD Firmware", "Samsung PM9A1 SSD Firmware").
            if (u.Vendor != Vendor.Lenovo && fw && Regex.IsMatch(title, @"\b(SSD|NVMe|M\.2|hard drive|disk drive|drive)\b", RegexOptions.IgnoreCase)) return true;
            return false;
        }

        static string MakerName(CatalogUpdate u)
        {
            return u.Vendor == Vendor.Dell ? "Dell" : u.Vendor == Vendor.HP ? "HP" : "Lenovo";
        }

        // Dell and HP: the finding of a storage firmware package from the disks of this PC, or null to go on with the normal check.
        // A package for another drive is not applicable; a drive that matches is compared by firmware and never preselected.
        public static UpdateFinding Finding(CatalogUpdate u)
        {
            StorageVerdict sv = Check(u);
            if (sv == null) return null;
            u.Extra["YourDrive"] = sv.YourDrive ?? "";
            Remember(u, sv); // 1.5.1
            UpdateFinding f = new UpdateFinding();
            f.Update = u;
            f.Reason = sv.Reason;
            if (sv.Result == StorageResult.NotApplicable) { f.State = UpdateState.NotApplicable; return f; }
            if (sv.Result == StorageResult.Installed || sv.Result == StorageResult.Available)
            {
                f.State = sv.Result == StorageResult.Installed ? UpdateState.UpToDate : UpdateState.Available;
                f.Selected = false;
                if (sv.Drive != null) f.InstalledVersion = sv.Drive.FirmwareRevision;
                return f;
            }
            return null;
        }

        // 1.5.1: kept on the update until the normal check has run, which may still find the answer.
        public static void Remember(CatalogUpdate u, StorageVerdict sv)
        {
            if (sv != null && sv.MakerTool != null) u.Extra["MakerTool"] = sv.MakerTool;
            else u.Extra.Remove("MakerTool");
        }

        public const string MakerToolStart = "This is the PC maker's package, and the drive in this PC is ";

        // 1.5.1: when the normal check could not tell either, the reason says whose tool updates this drive.
        public static UpdateFinding ApplyMakerTool(UpdateFinding f)
        {
            string why;
            if (f == null || f.State != UpdateState.Unknown || !f.Update.Extra.TryGetValue("MakerTool", out why)) return f;
            string yd;
            f.Reason = f.Update.Extra.TryGetValue("YourDrive", out yd) && yd.Length > 0 ? why + " " + yd : why;
            f.Selected = false;
            return f;
        }

        // 1.5.1: the sentence for drives bought by themselves, or null. A drive that reports an ordering code or a product name of the
        // kind PC makers buy ("MZVL2512HDJD", "PM9A1") is left alone: its maker's shop tool does not update it.
        public static string MakerToolText(List<DiskInfo> disks)
        {
            if (disks == null || disks.Count == 0) return null;
            List<string> names = new List<string>();
            foreach (DiskInfo d in disks)
            {
                string model = (d == null ? "" : d.Model ?? "").Replace('_', ' ').Trim();
                List<string> brands = StorageModels.Brands(model);
                if (brands.Count != 1 || StorageModels.Extract(model).Count > 0) return null;
                model = Regex.Replace(model, @"\s+\d+(?:[.,]\d+)?\s*[GT]B$", "", RegexOptions.IgnoreCase);
                if (model.Length > 60) model = model.Substring(0, 60);
                if (!model.StartsWith(brands[0], StringComparison.OrdinalIgnoreCase)) model = brands[0] + " " + model;
                if (!names.Contains(Article(model))) names.Add(Article(model));
            }
            return MakerToolStart + string.Join(" and ", names.ToArray()) + ". Use the drive maker's own tool for its firmware.";
        }

        // The verdict for the package on this PC, or null when it is not a storage package or the disks are not known.
        public static StorageVerdict Check(CatalogUpdate u)
        {
            if (!IsStoragePackage(u)) return null;
            IStorageInfo src = Source;
            if (src == null) return null;
            List<DiskInfo> disks;
            try { disks = src.Disks(); }
            catch (Exception ex)
            {
                if (ex is OutOfMemoryException) throw;
                return null;
            }
            return Check(u, disks, ReadmeSource);
        }

        public static StorageVerdict Check(CatalogUpdate u, List<DiskInfo> disks, Func<CatalogUpdate, string> readme)
        {
            if (!IsStoragePackage(u) || disks == null || disks.Count == 0) return null;
            StorageVerdict v = new StorageVerdict();
            v.Result = StorageResult.Unsure;
            v.YourDrive = YourDriveText(disks);

            string text = PackageText(u);
            List<StorageModelRef> refs = StorageModels.Extract(text);
            List<string> brands = StorageModels.Brands(text);
            string extra = null;
            if (refs.Count == 0 && brands.Count == 0 && readme != null)
            {
                try { extra = readme(u); } catch (Exception ex) { if (ex is OutOfMemoryException) throw; extra = null; }
                if (!string.IsNullOrEmpty(extra))
                {
                    refs = StorageModels.Extract(extra);
                    brands = StorageModels.Brands(extra);
                }
            }
            if (refs.Count == 0 && brands.Count == 0)
            {
                v.Reason = MakerName(u) + "'s package does not say which drive it is for.";
                v.MakerTool = MakerToolText(disks); // 1.5.1
                return v;
            }

            // Which drives does the package name?
            List<DiskInfo> matched = new List<DiskInfo>();
            int disagree = 0;
            DiskInfo firstDisagree = null;
            foreach (DiskInfo d in disks)
            {
                List<StorageModelRef> dr = StorageModels.Extract(d.Model);
                List<string> db = StorageModels.Brands(d.Model);
                if (AnyMatch(refs, dr)) { matched.Add(d); continue; }
                if (Disagrees(refs, brands, dr, db))
                {
                    disagree++;
                    if (firstDisagree == null) firstDisagree = d;
                }
            }
            if (matched.Count == 0)
            {
                if (disagree == disks.Count)
                {
                    v.Result = StorageResult.NotApplicable;
                    bool sameMaker = false;
                    foreach (string b in StorageModels.Brands(firstDisagree.Model)) if (brands.Contains(b)) sameMaker = true;
                    string forText = sameMaker ? StorageModels.Describe(brands, refs) : string.Join(" or ", brands.ToArray());
                    string hasText = sameMaker ? DriveName(firstDisagree) : string.Join(" or ", StorageModels.Brands(firstDisagree.Model).ToArray());
                    if (hasText.Length == 0) hasText = DriveName(firstDisagree);
                    v.Reason = "This update is for " + Article(forText) + " SSD; this PC has " + Article(hasText) + " SSD. " + v.YourDrive;
                    return v;
                }
                v.Reason = "PatchVice cannot tell whether this update is for the drive of this PC.";
                return v;
            }

            // A drive matches: compare the firmware.
            DiskInfo drive = matched[0];
            v.Drive = drive;
            List<string> targets = FirmwareTargets(u, text + " " + (extra ?? ""));
            string fw = (drive.FirmwareRevision ?? "").Trim();
            if (fw.Length == 0)
            {
                v.Reason = "This update is for your drive, but Windows does not report its firmware revision.";
                return v;
            }
            foreach (string t in targets)
                if (t.Equals(fw, StringComparison.OrdinalIgnoreCase))
                {
                    v.Result = StorageResult.Installed;
                    v.TargetFirmware = t;
                    v.Reason = "The firmware of your drive (" + fw + ") is the one this update brings. " + v.YourDrive;
                    return v;
                }
            foreach (string t in targets)
            {
                int? c = CompareFirmware(t, fw);
                if (!c.HasValue) continue;
                v.TargetFirmware = t;
                if (c.Value > 0)
                {
                    v.Result = StorageResult.Available;
                    v.Reason = "Your drive has firmware " + fw + ". This update brings " + t + ". " + v.YourDrive;
                }
                else
                {
                    v.Result = StorageResult.Installed;
                    v.Reason = "Your drive has firmware " + fw + ", the same or newer than " + t + " of this update. " + v.YourDrive;
                }
                return v;
            }
            v.Reason = "This update is for your drive, but PatchVice cannot compare its firmware (" + fw + ") with this package.";
            return v;
        }

        // The title, description and the rules of the package (hardware ids and detection command arguments).
        static string PackageText(CatalogUpdate u)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(u.Title).Append(' ');
            string raw;
            if (u.Extra.TryGetValue("RawTitle", out raw)) sb.Append(raw).Append(' ');
            sb.Append(u.Description).Append(' ');
            string x;
            if (u.Extra.TryGetValue("DetectInstall", out x)) sb.Append(x).Append(' ');
            if (u.Extra.TryGetValue("Dependencies", out x)) sb.Append(x).Append(' ');
            return sb.ToString();
        }

        static bool AnyMatch(List<StorageModelRef> a, List<StorageModelRef> b)
        {
            foreach (StorageModelRef x in a)
                foreach (StorageModelRef y in b)
                    if (StorageModels.Same(x, y)) return true;
            return false;
        }

        // True when the package surely is not for this disk: another maker, or the same maker with another model of the same kind.
        static bool Disagrees(List<StorageModelRef> pkgRefs, List<string> pkgBrands, List<StorageModelRef> dr, List<string> db)
        {
            if (db.Count > 0 && pkgBrands.Count > 0)
            {
                bool shared = false;
                foreach (string b in db) if (pkgBrands.Contains(b)) shared = true;
                if (!shared) return true;
            }
            foreach (bool ordering in new bool[] { true, false })
            {
                bool p = false, d = false;
                foreach (StorageModelRef r in pkgRefs) if (r.Ordering == ordering) p = true;
                foreach (StorageModelRef r in dr) if (r.Ordering == ordering) d = true;
                if (p && d) return true;
            }
            return false;
        }

        static string DriveName(DiskInfo d)
        {
            if (d == null) return "another";
            List<string> b = StorageModels.Brands(d.Model);
            List<StorageModelRef> r = StorageModels.Extract(d.Model);
            string s = StorageModels.Describe(b, r);
            return s.Length > 0 ? s : (d.Model ?? "another").Trim();
        }

        static string Article(string s)
        {
            if (string.IsNullOrEmpty(s)) return "another";
            return (Regex.IsMatch(s, "^([AEIOUaeiou]|SK\\b)") ? "an " : "a ") + s;
        }

        public static string YourDriveText(List<DiskInfo> disks)
        {
            if (disks == null || disks.Count == 0) return "";
            List<string> parts = new List<string>();
            foreach (DiskInfo d in disks)
            {
                string m = string.IsNullOrEmpty(d.Model) ? "unknown model" : d.Model.Trim();
                string f = string.IsNullOrEmpty(d.FirmwareRevision) ? "not known" : d.FirmwareRevision.Trim();
                parts.Add(m + ", firmware " + f);
            }
            return (disks.Count == 1 ? "Your drive: " : "Your drives: ") + string.Join("; ", parts.ToArray()) + ".";
        }

        // The firmware revisions the package may bring: its version, and "firmware version X" in the text.
        static List<string> FirmwareTargets(CatalogUpdate u, string text)
        {
            List<string> l = new List<string>();
            if (!string.IsNullOrEmpty(u.Version)) l.Add(u.Version.Trim());
            foreach (Match m in Regex.Matches(text ?? "", @"\b(?:firmware|FW)(?:\s+(?:version|revision|rev\.?))?\s*(?:is|to|:|=)?\s*([A-Z][A-Z0-9]{5,9})\b", RegexOptions.IgnoreCase))
            {
                string t = m.Groups[1].Value;
                if (Regex.IsMatch(t, "[0-9]") && !l.Contains(t)) l.Add(t);
            }
            return l;
        }

        // The same shape (letters and digits in the same places) and the same leading letters: the rest decides. Anything else: not comparable.
        static int? CompareFirmware(string target, string installed)
        {
            if (Shape(target) != Shape(installed)) return null;
            if (!LeadLetters(target).Equals(LeadLetters(installed), StringComparison.OrdinalIgnoreCase)) return null;
            return Versions.TryCompare(target, installed);
        }

        static string Shape(string s)
        {
            StringBuilder sb = new StringBuilder();
            foreach (char c in s ?? "") sb.Append(char.IsDigit(c) ? '9' : char.IsLetter(c) ? 'A' : c);
            return sb.ToString();
        }

        static string LeadLetters(string s)
        {
            int i = 0;
            while (i < s.Length && char.IsLetter(s[i])) i++;
            return s.Substring(0, i);
        }
    }
}
