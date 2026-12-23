namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Threading;
    using System.Xml;

    // The HP engine: the reference catalog of HP Image Assistant (one signed .cab per platform and Windows release).
    //
    // INSTALL NEEDS THE CVA FIRST. The reference file does not carry the silent install line. Load() sets only the
    // extract command (the SoftPaq is a self-extracting exe: "%FILE% /s /e /f "%DIR%""); InstallCommand stays null.
    // Before the install the installer must download update.MetadataUrl (the .cva), verify nothing about it beyond
    // https and the host allow-list (the SoftPaq itself is verified by hash), and call
    // HpCatalog.PrepareInstall(update, cvaText). That fills InstallCommand from SilentInstall, plus the hash and the
    // device ids when the catalog had none. When PrepareInstall returns false there is no silent install: do not run it.
    public sealed class HpCatalog : IVendorCatalog
    {
        public const string DefaultBaseUrl = "https://hpia.hpcloud.hp.com/ref";
        public const string DefaultExtractCommand = "%FILE% /s /e /f \"%DIR%\"";
        public const string BiosPasswordArgument = "-p\"%PWDBIN%\"";

        static readonly Regex HardwareId = new Regex(@"^(?:PCI|USB|HDAUDIO|ACPI|HID|SWD|INTELAUDIO|BTH[A-Z]*|ROOT|DISPLAY|SCSI|IDE)\\", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex SoftPaqRef = new Regex(@"^sp[0-9]+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Windows releases a reference file can exist for, newest first.
        static readonly string[] Win11Chain = { "25h2", "24h2", "23h2", "22h2", "21h2" };
        static readonly string[] Win10Chain = { "22h2", "21h2", "21h1", "2009", "2004" };

        string baseUrl = DefaultBaseUrl;

        // The folder with the platform folders. A mirror replaces it (policy HpCatalogUrl).
        public string BaseUrl
        {
            get { return baseUrl; }
            set { baseUrl = string.IsNullOrEmpty(value) ? DefaultBaseUrl : value.Trim().TrimEnd('/'); }
        }

        public Vendor Vendor { get { return Vendor.HP; } }

        public bool Supports(DeviceInfo device)
        {
            return device != null && device.Vendor == Vendor.HP && IsSystemId(device.SystemId);
        }

        static bool IsSystemId(string s)
        {
            return s != null && Regex.IsMatch(s.Trim(), "^[0-9A-Fa-f]{4}$");
        }

        // ---------- Load ----------

        public CatalogResult Load(DeviceInfo device, ICatalogSource source, CancellationToken cancel)
        {
            if (device == null) throw new ArgumentNullException("device");
            if (source == null) throw new ArgumentNullException("source");
            if (!Supports(device)) throw new InvalidOperationException("This PC has no HP platform id, so the HP catalog cannot be used.");
            CatalogResult r = new CatalogResult();
            r.Vendor = Vendor.HP;
            r.SourceUrl = BaseUrl;
            if (string.Equals(device.OsArchitecture, "arm64", StringComparison.OrdinalIgnoreCase))
            {
                r.Warnings.Add("HP has no update catalog for Windows on ARM. No HP updates are shown for this PC.");
                return r;
            }
            if (!device.Is64BitOs)
            {
                r.Warnings.Add("HP has no update catalog for 32-bit Windows. No HP updates are shown for this PC.");
                return r;
            }

            string platform = device.SystemId.Trim().ToLowerInvariant();
            bool w11 = IsWindows11(device);
            string os = w11 ? "11.0" : "10.0";
            string own = OwnRelease(device, w11);
            List<string> candidates = Candidates(own, w11);

            // The platform list, when HP gives it, says which releases exist: try those first.
            try
            {
                HpPlatforms list = HpPlatforms.Load(BaseUrl, source, cancel);
                List<string> supported = list.OsReleases(platform, w11);
                if (supported.Count > 0)
                {
                    List<string> filtered = new List<string>();
                    foreach (string c in candidates) if (supported.Contains(c)) filtered.Add(c);
                    if (filtered.Count > 0) candidates = filtered;
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { }

            Exception last = null;
            foreach (string rel in candidates)
            {
                cancel.ThrowIfCancellationRequested();
                string stem = platform + "_64_" + os + "." + rel;
                string url = BaseUrl + "/" + platform + "/" + stem + ".cab";
                string xml;
                List<string> warnings = new List<string>();
                List<CatalogUpdate> updates;
                string version;
                try
                {
                    xml = source.GetCabXml(url, stem + ".xml", true, cancel);
                    if (string.IsNullOrEmpty(xml)) throw new InvalidOperationException("The catalog file is empty.");
                    updates = Parse(xml, warnings, out version);
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { last = ex; continue; }

                r.SourceUrl = url;
                r.FromCache = source.LastFromCache;
                r.SignatureChecked = source.LastSignatureChecked;
                r.CatalogVersion = version ?? (platform + " " + os + "." + rel);
                r.Updates = updates;
                r.Warnings.AddRange(warnings);
                if (own != null && rel != own)
                    r.Warnings.Add("HP has no catalog for " + ReleaseName(w11, own) + " on this model yet, so the one for " + ReleaseName(w11, rel) + " was used.");
                bool anyDriver = false, anyIds = false;
                foreach (CatalogUpdate u in updates)
                {
                    if (u.Kind == UpdateKind.Driver || u.Kind == UpdateKind.Firmware) anyDriver = true;
                    if (u.HardwareIds.Count > 0) anyIds = true;
                }
                if (anyDriver && !anyIds)
                    r.Warnings.Add("This HP catalog does not list device ids, so PatchVice cannot tell which drivers this PC needs.");
                return r;
            }
            throw new InvalidOperationException("HP has no update catalog for this model (" + device.SystemId.Trim().ToUpperInvariant() + ") and Windows version" +
                (last != null ? ": " + last.Message : "."), last);
        }

        static bool IsWindows11(DeviceInfo d)
        {
            return d.IsWindows11 || d.OsBuild >= 22000;
        }

        // The device's Windows release as in HP file names ("24h2"), or null when not known.
        static string OwnRelease(DeviceInfo d, bool w11)
        {
            string r = HpPlatforms.NormalizeRelease(d.OsDisplayVersion);
            if (r != null) return r;
            int b = d.OsBuild;
            if (w11)
            {
                if (b >= 26200) return "25h2";
                if (b >= 26100) return "24h2";
                if (b >= 22631) return "23h2";
                if (b >= 22621) return "22h2";
                if (b >= 22000) return "21h2";
                return null;
            }
            if (b >= 19045) return "22h2";
            if (b >= 19044) return "21h2";
            if (b >= 19043) return "21h1";
            if (b >= 19042) return "2009";
            if (b >= 19041) return "2004";
            return null;
        }

        // The releases to try: the device's own, then older ones of the same Windows. A release that is not in the list
        // (a new one, or unknown) is tried first, then the newest known.
        public static List<string> Candidates(string own, bool windows11)
        {
            string[] chain = windows11 ? Win11Chain : Win10Chain;
            List<string> l = new List<string>();
            int idx = own == null ? -1 : Array.IndexOf(chain, own);
            if (idx >= 0) { for (int i = idx; i < chain.Length; i++) l.Add(chain[i]); return l; }
            if (own != null) l.Add(own);
            l.AddRange(chain);
            return l;
        }

        static string ReleaseName(bool w11, string rel)
        {
            string r = rel == "2009" ? "20H2" : rel.ToUpperInvariant();
            return (w11 ? "Windows 11 " : "Windows 10 ") + r;
        }

        // ---------- Parse ----------

        public static List<CatalogUpdate> Parse(string xml, List<string> warnings)
        {
            string v;
            return Parse(xml, warnings ?? new List<string>(), out v);
        }

        sealed class DeviceMap
        {
            public List<string> Ids = new List<string>();
            public List<string> Versions = new List<string>();
        }

        static List<CatalogUpdate> Parse(string xml, List<string> warnings, out string version)
        {
            XmlDocument doc = HpXml.Load(xml);
            XmlElement root = doc.DocumentElement;
            version = HpXml.Text(root, "ImagePalVersion", "CatalogVersion", "DateLastUpdated", "LastUpdated");
            Dictionary<string, DeviceMap> maps = new Dictionary<string, DeviceMap>(StringComparer.OrdinalIgnoreCase);
            Walk(root, maps);

            List<CatalogUpdate> list = new List<CatalogUpdate>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (XmlElement e in HpXml.Desc(root, "UpdateInfo"))
            {
                string label = HpXml.Text(e, "Id") ?? HpXml.Attr(e, "IdRef") ?? "?";
                try
                {
                    CatalogUpdate u = ToUpdate(e, maps, warnings);
                    if (u == null || !seen.Add(u.Id)) continue;
                    list.Add(u);
                }
                catch (Exception ex)
                {
                    warnings.Add("HP update " + label + " could not be read (" + ex.Message + "). Skipped.");
                }
            }
            return Dedupe(list);
        }

        static CatalogUpdate ToUpdate(XmlElement e, Dictionary<string, DeviceMap> maps, List<string> warnings)
        {
            string name = HpXml.Text(e, "Name", "Title");
            string idText = HpXml.Text(e, "Id", "SoftPaqId", "SoftPaqNumber") ?? HpXml.Attr(e, "IdRef") ?? HpXml.Attr(e, "Id");
            // An UpdateInfo with only an IdRef is a reference from the device list, not an update.
            if (name == null) return null;
            string id = NormalizeId(idText);
            if (id == null) { warnings.Add("HP update \"" + name + "\" has no SoftPaq number. Skipped."); return null; }

            string category = HpXml.Text(e, "Category", "Type") ?? "";
            bool skip;
            UpdateKind kind = MapCategory(category, out skip);
            if (skip) return null;
            if (kind == UpdateKind.Firmware && Regex.IsMatch(name, @"\bdock(?:ing)?\b", RegexOptions.IgnoreCase)) kind = UpdateKind.Dock;

            CatalogUpdate u = new CatalogUpdate();
            u.Vendor = Vendor.HP;
            u.Id = id;
            u.Title = name;
            u.Description = HpXml.Text(e, "Description", "Details");
            u.Kind = kind;
            u.Category = category;
            u.Version = HpXml.Text(e, "Version");
            u.ReleaseDate = Versions.ParseDate(HpXml.Text(e, "DateReleased", "ReleaseDate", "Date"));
            u.Severity = ParseSeverity(HpXml.Text(e, "ReleaseType", "Severity", "Priority"));
            u.Architecture = "x64";

            string url = NormalizeUrl(HpXml.Text(e, "Url", "DownloadUrl", "SoftPaqUrl"));
            u.Sha256 = HpCva.Hex(HpXml.Text(e, "Sha256", "SHA256"), 64);
            u.Md5 = HpCva.Hex(HpXml.Text(e, "MD5", "Md5"), 32);
            if (url == null && (u.Sha256 != null || u.Md5 != null)) url = SoftPaqUrl(id);
            if (url == null) { warnings.Add("HP update " + id + " has no download address. Skipped."); return null; }
            u.DownloadUrl = url;
            u.FileName = FileNameOf(url);
            u.Size = ParseSize(HpXml.Text(e, "Size", "FileSize"));
            u.ReleaseNotesUrl = NormalizeUrl(HpXml.Text(e, "ReleaseNotesUrl", "ReleaseNotes"));
            string cva = NormalizeUrl(HpXml.Text(e, "CvaUrl", "CvaFileUrl", "CVAUrl"));
            if (cva == null && url.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) cva = url.Substring(0, url.Length - 4) + ".cva";
            u.MetadataUrl = cva;
            u.Family = kind + "|" + FamilyName(name);

            string sup = HpXml.Text(e, "Supersedes");
            if (sup == null) foreach (XmlElement s in HpXml.Desc(e, "Supersedes")) { sup = (s.InnerText ?? "").Trim(); if (sup.Length > 0) break; }
            if (!string.IsNullOrEmpty(sup))
            {
                List<string> ids = new List<string>();
                foreach (Match m in Regex.Matches(sup, @"sp[0-9]+", RegexOptions.IgnoreCase)) ids.Add(m.Value.ToLowerInvariant());
                if (ids.Count > 0) u.Extra["Supersedes"] = string.Join(",", ids.ToArray());
            }
            string ssm = HpXml.Text(e, "SSMCompliant"), dpb = HpXml.Text(e, "DPBCompliant");
            if (ssm != null) u.Extra["SSMCompliant"] = ssm;
            if (dpb != null) u.Extra["DPBCompliant"] = dpb;

            DeviceMap map;
            if (maps.TryGetValue(id, out map))
            {
                foreach (string h in map.Ids) if (!u.HardwareIds.Contains(h)) u.HardwareIds.Add(h);
                u.CompareVersion = LowestVersion(map.Versions);
            }
            foreach (string h in OwnHardwareIds(e)) if (!u.HardwareIds.Contains(h)) u.HardwareIds.Add(h);

            ApplyDefaults(u);
            string rb = HpXml.Text(e, "RebootRequired", "Reboot");
            if (rb != null && Regex.IsMatch(rb, "^(true|1|yes|required)$", RegexOptions.IgnoreCase) && u.Kind != UpdateKind.Bios)
            {
                u.RebootRequired = true;
                u.Reboot = RebootBehavior.Required;
            }
            return u;
        }

        // What every HP update has: extract command, exit codes. A BIOS also: password, reboot, BitLocker.
        static void ApplyDefaults(CatalogUpdate u)
        {
            u.ExtractCommand = DefaultExtractCommand;
            u.InstallCommand = null;
            u.SuccessCodes.Add(0);
            u.RebootCodes.Add(3010);
            u.RebootCodes.Add(1641);
            u.ExitCodeText[0] = "Installed.";
            u.ExitCodeText[3010] = "Installed. A restart is needed to finish.";
            u.ExitCodeText[1641] = "Installed. The installer started a restart.";
            u.ExitCodeText[1602] = "The update was cancelled.";
            u.ExitCodeText[1603] = "The installer failed.";
            if (u.Kind == UpdateKind.Bios)
            {
                u.RebootCodes.Add(273);
                u.NotApplicableCodes.Add(282);
                u.ExitCodeText[273] = "The BIOS update is staged. Restart to finish it.";
                u.ExitCodeText[282] = "This PC already has this BIOS or a newer one. Nothing to do.";
                u.Reboot = RebootBehavior.Required;
                u.RebootRequired = true;
                u.PasswordArgument = BiosPasswordArgument;
                // HpFirmwareUpdRec suspends BitLocker itself.
                u.Extra["SuspendsBitLocker"] = "true";
            }
        }

        // ---------- device list ----------

        // Finds the elements that hold hardware ids and SoftPaq numbers together (a device with its solution), whatever the
        // section is called. A parent is only used when none of its children qualified.
        static bool Walk(XmlElement e, Dictionary<string, DeviceMap> maps)
        {
            bool any = false;
            foreach (XmlElement k in HpXml.Kids(e)) if (Walk(k, maps)) any = true;
            if (any) return true;
            List<string> ids = HwIds(e);
            if (ids.Count == 0) return false;
            List<string> sps = SoftPaqRefs(e);
            if (sps.Count == 0) return false;
            string ver = null;
            foreach (XmlElement v in HpXml.Desc(e, "DriverVersion"))
            {
                string t = (v.InnerText ?? "").Trim();
                if (t.Length > 0) { ver = t; break; }
            }
            foreach (string sp in sps)
            {
                DeviceMap m;
                if (!maps.TryGetValue(sp, out m)) { m = new DeviceMap(); maps[sp] = m; }
                foreach (string h in ids) if (!m.Ids.Contains(h)) m.Ids.Add(h);
                if (ver != null) m.Versions.Add(ver);
            }
            return true;
        }

        static List<string> HwIds(XmlElement e)
        {
            List<string> ids = new List<string>();
            foreach (XmlElement k in HpXml.Kids(e))
            {
                if (HpXml.IsLeaf(k)) AddIds(k.InnerText, ids);
                else if (Regex.IsMatch(k.LocalName, "hardware|compatible|pnp|deviceid", RegexOptions.IgnoreCase))
                    foreach (XmlElement g in HpXml.Kids(k)) if (HpXml.IsLeaf(g)) AddIds(g.InnerText, ids);
            }
            return ids;
        }

        static void AddIds(string text, List<string> ids)
        {
            if (string.IsNullOrEmpty(text)) return;
            foreach (string part in text.Split(new char[] { ';', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string p = part.Trim();
                if (!HardwareId.IsMatch(p)) continue;
                p = HardwareMatch.Normalize(p);
                if (!ids.Contains(p)) ids.Add(p);
            }
        }

        static List<string> SoftPaqRefs(XmlElement e)
        {
            List<string> sps = new List<string>();
            foreach (XmlElement k in HpXml.Kids(e))
            {
                if (k.LocalName.IndexOf("supersed", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                AddRefs(HpXml.Attr(k, "IdRef"), sps);
                AddRefs(HpXml.Attr(k, "Id"), sps);
                if (HpXml.IsLeaf(k)) AddRefs(k.InnerText, sps);
                else if (Regex.IsMatch(k.LocalName, "solution|update|softpaq|package", RegexOptions.IgnoreCase))
                    foreach (XmlElement g in HpXml.Kids(k))
                    {
                        AddRefs(HpXml.Attr(g, "IdRef"), sps);
                        if (HpXml.IsLeaf(g)) AddRefs(g.InnerText, sps);
                    }
            }
            return sps;
        }

        static void AddRefs(string text, List<string> sps)
        {
            if (string.IsNullOrEmpty(text)) return;
            foreach (string part in text.Split(new char[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string p = part.Trim();
                if (!SoftPaqRef.IsMatch(p)) continue;
                p = p.ToLowerInvariant();
                if (!sps.Contains(p)) sps.Add(p);
            }
        }

        // Ids listed straight in the UpdateInfo (a HardwareIds list), when the catalog has no separate device list.
        static List<string> OwnHardwareIds(XmlElement e)
        {
            List<string> ids = new List<string>();
            foreach (XmlElement k in HpXml.Kids(e))
            {
                if (HpXml.IsLeaf(k)) { if (!Regex.IsMatch(k.LocalName, "supersed", RegexOptions.IgnoreCase)) AddIds(k.InnerText, ids); }
                else if (Regex.IsMatch(k.LocalName, "hardware|compatible|pnp|deviceid", RegexOptions.IgnoreCase))
                    foreach (XmlElement g in HpXml.Kids(k)) if (HpXml.IsLeaf(g)) AddIds(g.InnerText, ids);
            }
            return ids;
        }

        // The lowest of the versions, so a softpaq for several devices is only "new" for the oldest; null when they differ in form.
        static string LowestVersion(List<string> versions)
        {
            string low = null;
            foreach (string v in versions)
            {
                if (string.IsNullOrEmpty(v)) continue;
                if (low == null) { low = v; continue; }
                int? c = Versions.TryCompare(v, low);
                if (!c.HasValue) return null;
                if (c.Value < 0) low = v;
            }
            return low;
        }

        // ---------- dedupe ----------

        static List<CatalogUpdate> Dedupe(List<CatalogUpdate> all)
        {
            Dictionary<string, CatalogUpdate> byId = new Dictionary<string, CatalogUpdate>(StringComparer.OrdinalIgnoreCase);
            foreach (CatalogUpdate u in all) byId[u.Id] = u;
            HashSet<string> removed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (CatalogUpdate u in all)
            {
                string sup;
                if (!u.Extra.TryGetValue("Supersedes", out sup)) continue;
                foreach (string s in sup.Split(','))
                {
                    CatalogUpdate other;
                    if (s == u.Id || !byId.TryGetValue(s, out other)) continue;
                    string back;
                    if (other.Extra.TryGetValue("Supersedes", out back) && (("," + back + ",").IndexOf("," + u.Id + ",", StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                    removed.Add(s);
                }
            }
            List<CatalogUpdate> left = new List<CatalogUpdate>();
            foreach (CatalogUpdate u in all) if (!removed.Contains(u.Id)) left.Add(u);

            List<CatalogUpdate> keep = new List<CatalogUpdate>();
            foreach (CatalogUpdate u in left)
            {
                bool beaten = false;
                foreach (CatalogUpdate v in left)
                {
                    if (ReferenceEquals(u, v) || u.Family != v.Family) continue;
                    if (u.HardwareIds.Count > 0 && v.HardwareIds.Count > 0 && !Overlap(u.HardwareIds, v.HardwareIds)) continue;
                    if (Newer(v, u)) { beaten = true; break; }
                }
                if (!beaten) keep.Add(u);
            }
            return keep;
        }

        static bool Overlap(List<string> a, List<string> b)
        {
            foreach (string x in a) if (b.Contains(x)) return true;
            return false;
        }

        static bool Newer(CatalogUpdate v, CatalogUpdate u)
        {
            int? c = Versions.TryCompare(v.Version, u.Version);
            if (c.HasValue && c.Value != 0) return c.Value > 0;
            if (v.ReleaseDate.HasValue && u.ReleaseDate.HasValue && v.ReleaseDate.Value != u.ReleaseDate.Value) return v.ReleaseDate.Value > u.ReleaseDate.Value;
            return IdNumber(v.Id) > IdNumber(u.Id);
        }

        static long IdNumber(string id)
        {
            long n;
            return id != null && id.Length > 2 && long.TryParse(id.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out n) ? n : 0;
        }

        // The name without version numbers and revisions: "Intel Wi-Fi Driver 22.1.0" and "... 23.0.1" are one family.
        public static string FamilyName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            string s = Regex.Replace(name.ToLowerInvariant(), @"\bv?[0-9]+(?:\.[0-9]+)+\b", " ");
            s = Regex.Replace(s, @"\b(?:rev|ver)\b\.?\s*(?:[a-z]\b)?", " ");
            StringBuilder b = new StringBuilder();
            foreach (char ch in s) b.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
            return Regex.Replace(b.ToString(), @"\s+", " ").Trim();
        }

        // ---------- small mappings ----------

        // The kind from HP's category text ("BIOS", "Driver - Audio", "Firmware", "Dock", "Software - Enhancements" ...).
        // skip is true for driver packs and UWP packs, which are not updates.
        public static UpdateKind MapCategory(string category, out bool skip)
        {
            skip = false;
            string c = (category ?? "").Trim();
            if (Regex.IsMatch(c, @"driver\s*pack|uwp\s*pack", RegexOptions.IgnoreCase)) { skip = true; return UpdateKind.Other; }
            if (StartsWord(c, "BIOS")) return UpdateKind.Bios;
            if (StartsWord(c, "Driver")) return UpdateKind.Driver;
            if (StartsWord(c, "Firmware")) return UpdateKind.Firmware;
            if (StartsWord(c, "Dock") || StartsWord(c, "Docks")) return UpdateKind.Dock;
            if (StartsWord(c, "Operating System")) return UpdateKind.Driver;
            if (StartsWord(c, "Software") || StartsWord(c, "Utility") || StartsWord(c, "Manageability") || StartsWord(c, "Diagnostic") || StartsWord(c, "Diagnostics")) return UpdateKind.Software;
            return UpdateKind.Other;
        }

        static bool StartsWord(string s, string word)
        {
            if (!s.StartsWith(word, StringComparison.OrdinalIgnoreCase)) return false;
            return s.Length == word.Length || !char.IsLetter(s[word.Length]);
        }

        // HP's ReleaseType: Critical, Recommended, Routine. Routine and anything unknown count as Optional, so nothing unclear is pre-selected.
        public static Severity ParseSeverity(string s)
        {
            string t = (s ?? "").Trim().ToLowerInvariant();
            if (t.StartsWith("critical") || t == "urgent" || t == "high") return Severity.Critical;
            if (t.StartsWith("recommended") || t == "medium") return Severity.Recommended;
            return Severity.Optional;
        }

        // "ftp.hp.com/pub/softpaq/sp150001-150500/sp150123.exe", "http://...", "ftp://..." -> https; null for nothing.
        public static string NormalizeUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            string u = url.Trim().Trim('"');
            if (u.Length == 0) return null;
            if (u.StartsWith("//")) u = "https:" + u;
            else if (u.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) { }
            else if (u.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) u = "https://" + u.Substring(7);
            else if (u.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase)) u = "https://" + u.Substring(6);
            else if (u.StartsWith("/")) u = "https://ftp.hp.com" + u;
            else if (Regex.IsMatch(u, @"^[A-Za-z0-9.-]+\.[A-Za-z]{2,}/")) u = "https://" + u;
            else return null;
            return u.Replace(" ", "%20");
        }

        // HP puts SoftPaqs in folders of 500: sp150123 is ftp.hp.com/pub/softpaq/sp150001-150500/sp150123.exe.
        public static string SoftPaqUrl(string id)
        {
            long n = IdNumber(id);
            if (n <= 0) return null;
            long lo = ((n - 1) / 500) * 500 + 1;
            return "https://ftp.hp.com/pub/softpaq/sp" + lo.ToString("D6", CultureInfo.InvariantCulture) + "-" + (lo + 499).ToString("D6", CultureInfo.InvariantCulture) +
                "/sp" + n.ToString("D6", CultureInfo.InvariantCulture) + ".exe";
        }

        public static string FileNameOf(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            string path = url;
            int q = path.IndexOfAny(new char[] { '?', '#' });
            if (q >= 0) path = path.Substring(0, q);
            int slash = path.LastIndexOf('/');
            string name = slash >= 0 ? path.Substring(slash + 1) : path;
            return name.Length > 0 ? name : null;
        }

        public static long ParseSize(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            string digits = Regex.Replace(s, "[^0-9]", "");
            long n;
            return digits.Length > 0 && digits.Length < 18 && long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out n) ? n : 0;
        }

        // "sp150123", "SP150123" or "150123" -> "sp150123"; null otherwise.
        public static string NormalizeId(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            string t = s.Trim().ToLowerInvariant();
            if (Regex.IsMatch(t, "^[0-9]+$")) t = "sp" + t;
            return SoftPaqRef.IsMatch(t) ? t : null;
        }

        // ---------- CVA / install ----------

        // Fills the install data of an update from its .cva text (see the comment on the class). Returns true when
        // there is a silent install command. Hashes and ids from the catalog are never replaced, only added.
        public static bool PrepareInstall(CatalogUpdate u, string cvaText)
        {
            if (u == null) throw new ArgumentNullException("u");
            HpCva cva = HpCva.Parse(cvaText);
            if (string.IsNullOrEmpty(u.Sha256) && cva.Sha256 != null) u.Sha256 = cva.Sha256;
            else if (cva.Sha256 != null && !string.Equals(u.Sha256, cva.Sha256, StringComparison.OrdinalIgnoreCase)) u.Extra["CvaHashDiffers"] = "true";
            if (string.IsNullOrEmpty(u.Md5) && cva.Md5 != null) u.Md5 = cva.Md5;
            if (u.HardwareIds.Count == 0) foreach (string id in cva.DeviceIds) u.HardwareIds.Add(id);
            if (string.IsNullOrEmpty(u.CompareVersion) && cva.DriverVersion != null) u.CompareVersion = cva.DriverVersion;
            if (string.IsNullOrEmpty(u.Version) && cva.Version != null) u.Version = cva.Version;
            if (cva.SystemIds.Count > 0) u.Extra["CvaSystemIds"] = string.Join(",", cva.SystemIds.ToArray());
            // The notes of the CVA, for the security advisories. The CVA is read anyway: no new download.
            if (cva.Notes != null) u.Extra["CvaNotes"] = cva.Notes;
            if (string.IsNullOrEmpty(cva.SilentInstall)) return false;
            string cmd = BuildInstallCommand(cva.SilentInstall);
            if (cmd == null) return false;
            // PatchVice decides when the PC restarts: -r (HpFirmwareUpdRec, HPBIOSUPDREC: restart after the update) and any other
            // restart switch are taken out.
            List<string> changes = new List<string>();
            cmd = VendorRestartRules.Neutralize(cmd, Vendor.HP, changes);
            if (changes.Count > 0) u.Extra["RestartSwitchRemoved"] = string.Join(", ", changes.ToArray());
            u.Extra["SilentInstall"] = cva.SilentInstall;
            u.InstallCommand = cmd;
            // HpFirmwareUpdRec suspends BitLocker only with -b. Without it PatchVice suspends BitLocker itself.
            if (u.Kind == UpdateKind.Bios && !Regex.IsMatch(cva.SilentInstall, @"(^|\s)[-/]b(\s|$)", RegexOptions.IgnoreCase))
                u.Extra.Remove("SuspendsBitLocker");
            return true;
        }

        // True when the .cva lists no systems or lists this one.
        public static bool CvaIsForSystem(string cvaText, string systemId)
        {
            return HpCva.Parse(cvaText).IsForSystem(systemId);
        }

        static readonly string[] SystemTools = { "msiexec", "cmd", "powershell", "pnputil", "wusa", "reg", "regedit", "rundll32", "dism", "cscript", "wscript", "start", "call", "sc", "net", "schtasks", "taskkill" };

        // "HpFirmwareUpdRec.exe -s -r -b" -> "\"%DIR%\HpFirmwareUpdRec.exe\" -s -r -b". The program is in the extracted folder.
        public static string BuildInstallCommand(string silentInstall)
        {
            if (string.IsNullOrEmpty(silentInstall)) return null;
            string s = silentInstall.Trim();
            string exe, args;
            if (s.StartsWith("\""))
            {
                int close = s.IndexOf('"', 1);
                if (close < 0) return null;
                string inside = s.Substring(1, close - 1);
                // The whole line in quotes: "Setup.exe /s".
                if (close == s.Length - 1 && Regex.IsMatch(inside, @"\s[-/]")) { s = inside.Trim(); exe = null; args = null; }
                else { exe = inside; args = s.Substring(close + 1).Trim(); }
            }
            else { exe = null; args = null; }
            if (exe == null)
            {
                int sp = -1;
                // The program ends at the first space after an extension.
                Match m = Regex.Match(s, @"^(.+?\.(?:exe|bat|cmd|msi|ps1|vbs))(?:\s+(.*))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (m.Success) { exe = m.Groups[1].Value; args = m.Groups[2].Value.Trim(); }
                else
                {
                    sp = s.IndexOf(' ');
                    exe = sp < 0 ? s : s.Substring(0, sp);
                    args = sp < 0 ? "" : s.Substring(sp + 1).Trim();
                }
            }
            exe = exe.Trim();
            if (exe.Length == 0) return null;
            while (exe.StartsWith(".\\") || exe.StartsWith("./")) exe = exe.Substring(2);
            string lower = exe.ToLowerInvariant();
            string bare = lower.EndsWith(".exe") ? lower.Substring(0, lower.Length - 4) : lower;
            bool system = Array.IndexOf(SystemTools, bare) >= 0 && exe.IndexOfAny(new char[] { '\\', '/' }) < 0;
            bool rooted = exe.Contains("%") || exe.Contains(":") || exe.StartsWith("\\\\");
            string path = system || rooted ? exe : "%DIR%\\" + exe.Replace('/', '\\');
            string line = "\"" + path + "\"" + (args.Length > 0 ? " " + args : "");
            if (system) line = path + (args.Length > 0 ? " " + args : "");
            if (lower.EndsWith(".bat") || lower.EndsWith(".cmd")) line = "cmd.exe /c \"" + line + "\"";
            return line;
        }

        // ---------- Evaluate ----------

        public List<UpdateFinding> Evaluate(DeviceInfo device, CatalogResult catalog, IDeviceProbe probe)
        {
            List<UpdateFinding> list = new List<UpdateFinding>();
            if (device == null || catalog == null) return list;
            foreach (CatalogUpdate u in catalog.Updates)
            {
                UpdateFinding f;
                try { f = EvaluateOne(device, u); }
                catch (Exception ex)
                {
                    f = Make(u, UpdateState.Unknown, null, "PatchVice could not check this update (" + ex.Message + ").");
                }
                f.Selected = f.State == UpdateState.Available && f.Update.Severity != Severity.Optional && !f.Update.Extra.ContainsKey("YourDrive");
                list.Add(f);
            }
            return list;
        }

        static UpdateFinding EvaluateOne(DeviceInfo d, CatalogUpdate u)
        {
            if (!string.IsNullOrEmpty(u.Architecture) && string.Equals(d.OsArchitecture ?? "x64", "arm64", StringComparison.OrdinalIgnoreCase) && !string.Equals(u.Architecture, "arm64", StringComparison.OrdinalIgnoreCase))
                return Make(u, UpdateState.NotApplicable, null, "This update is not for Windows on ARM.");
            // 1.4.1: SSD firmware is checked from the disks of this PC first.
            UpdateFinding ssd = StorageFirmware.Finding(u);
            if (ssd != null) return ssd;
            UpdateFinding found = EvaluateKind(d, u);
            string yd;
            if (u.Extra.TryGetValue("YourDrive", out yd) && yd.Length > 0 && found.Reason != null && found.Reason.IndexOf(yd, StringComparison.Ordinal) < 0) found.Reason += " " + yd;
            return StorageFirmware.ApplyMakerTool(found); // 1.5.1
        }

        static UpdateFinding EvaluateKind(DeviceInfo d, CatalogUpdate u)
        {
            switch (u.Kind)
            {
                case UpdateKind.Bios: return EvalBios(d, u);
                case UpdateKind.Driver:
                case UpdateKind.Firmware: return EvalDriver(d, u, "PatchVice could not tell if this PC has the device.");
                case UpdateKind.Dock: return EvalDock(d, u);
                case UpdateKind.Software: return EvalSoftware(d, u);
                default: return Make(u, UpdateState.Unknown, null, "PatchVice does not check this kind of update.");
            }
        }

        static UpdateFinding Make(CatalogUpdate u, UpdateState state, string installed, string reason)
        {
            UpdateFinding f = new UpdateFinding();
            f.Update = u;
            f.State = state;
            f.InstalledVersion = installed;
            f.Reason = reason;
            return f;
        }

        static string Newest(CatalogUpdate u, string version)
        {
            string s = version;
            if (u.ReleaseDate.HasValue) s += " from " + u.ReleaseDate.Value.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
            return s;
        }

        // HP adds a SoftPaq revision after some versions ("6.0.9704.1 A", "01.17.00 Rev.A"). It is not part of what is installed.
        static string CleanVersion(string v)
        {
            if (string.IsNullOrEmpty(v)) return v;
            return Regex.Replace(v.Trim(), @"(?<=[0-9])\s+(?:rev\.?\s*[a-z0-9]+|a\s*[0-9]+|[a-z])$", "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        static UpdateFinding Compare(CatalogUpdate u, string candidate, string installed, string what)
        {
            string shown = candidate;
            candidate = CleanVersion(candidate);
            int? c = Versions.TryCompare(candidate, CleanVersion(installed));
            if (!c.HasValue)
                return Make(u, UpdateState.Unknown, installed, "PatchVice cannot compare " + installed + " with " + shown + " (different forms of " + what + " version).");
            if (c.Value > 0) return Make(u, UpdateState.Available, installed, "Installed " + installed + ". This is " + Newest(u, shown) + ".");
            return Make(u, UpdateState.UpToDate, installed, "Installed " + installed + ". This is the same or newer than " + Newest(u, shown) + ".");
        }

        static UpdateFinding EvalBios(DeviceInfo d, CatalogUpdate u)
        {
            string installed = d.BiosVersion;
            if (string.IsNullOrEmpty(installed)) installed = Versions.BiosComparable(d.BiosVersionRaw);
            if (string.IsNullOrEmpty(installed)) return Make(u, UpdateState.Unknown, null, "PatchVice could not read the BIOS version of this PC.");
            string candidate = u.CompareVersion;
            if (string.IsNullOrEmpty(candidate)) candidate = u.Version;
            if (string.IsNullOrEmpty(candidate)) return Make(u, UpdateState.Unknown, installed, "HP gives no version for this BIOS.");
            if (Regex.IsMatch(candidate, @"\bVer\b", RegexOptions.IgnoreCase)) candidate = Versions.BiosComparable(candidate);
            return Compare(u, candidate, installed, "BIOS");
        }

        static UpdateFinding EvalDock(DeviceInfo d, CatalogUpdate u)
        {
            string none = "PatchVice could not tell if a dock is connected.";
            if (u.HardwareIds.Count == 0 || d.Drivers == null) return Make(u, UpdateState.Unknown, null, none);
            int rank; string id;
            HardwareMatch.Best(u.HardwareIds, d.Drivers, out rank, out id);
            if (rank < 2) return Make(u, UpdateState.Unknown, null, none);
            return EvalDriver(d, u, none);
        }

        static UpdateFinding EvalDriver(DeviceInfo d, CatalogUpdate u, string noIds)
        {
            if (u.HardwareIds.Count == 0) return Make(u, UpdateState.Unknown, null, noIds);
            if (d.Drivers == null || d.Drivers.Count == 0) return Make(u, UpdateState.Unknown, null, "PatchVice could not read the devices of this PC.");
            int rank; string matchedId;
            InstalledDriver best = HardwareMatch.Best(u.HardwareIds, d.Drivers, out rank, out matchedId);
            if (rank == 0) return Make(u, UpdateState.NotApplicable, null, "This PC does not have the device this update is for.");
            if (rank < 2)
            {
                UpdateFinding weak = Make(u, UpdateState.Unknown, best != null ? best.DriverVersion : null, "Only a general id matches, so PatchVice cannot be sure this PC has the device.");
                weak.MatchedDriver = best; weak.MatchRank = rank; weak.MatchedHardwareId = matchedId;
                return weak;
            }
            List<InstalledDriver> matches = HardwareMatch.All(u.HardwareIds, d.Drivers, 2);
            string candidate = u.CompareVersion;
            UpdateFinding result;
            if (string.IsNullOrEmpty(candidate))
            {
                result = Make(u, UpdateState.Unknown, best.DriverVersion, "HP gives no driver version for this SoftPaq." + (string.IsNullOrEmpty(best.DriverVersion) ? "" : " Installed " + best.DriverVersion + "."));
                result.MatchedDriver = best; result.MatchRank = rank; result.MatchedHardwareId = matchedId;
                return result;
            }
            // Oldest installed driver that is older than the update wins; else any that is current.
            InstalledDriver oldest = null, current = null, other = null;
            foreach (InstalledDriver m in matches)
            {
                if (string.IsNullOrEmpty(m.DriverVersion)) { if (other == null) other = m; continue; }
                int? c = Versions.TryCompare(candidate, m.DriverVersion);
                if (!c.HasValue) { if (other == null) other = m; continue; }
                if (c.Value > 0) { if (oldest == null || Versions.Compare(m.DriverVersion, oldest.DriverVersion) < 0) oldest = m; }
                else if (current == null) current = m;
            }
            InstalledDriver pick = oldest ?? current ?? other ?? best;
            result = Compare(u, candidate, pick.DriverVersion, "driver");
            if (string.IsNullOrEmpty(pick.DriverVersion))
                result = Make(u, UpdateState.Unknown, null, "PatchVice could not read the installed driver version of " + (pick.DeviceName ?? "the device") + ".");
            string id2; int r2 = RankOf(u.HardwareIds, pick, out id2);
            // Windows' own driver is a different driver, not an older HP one: only a match on the exact device (SUBSYS or more) counts.
            if (result.State == UpdateState.Available && r2 < 3 && pick.Provider != null && pick.Provider.IndexOf("microsoft", StringComparison.OrdinalIgnoreCase) >= 0)
                result = Make(u, UpdateState.Unknown, pick.DriverVersion, "Windows uses its own driver (" + pick.DriverVersion + ") for this device. HP's " + candidate + " is a different driver, so PatchVice does not call it newer.");
            result.MatchedDriver = pick;
            result.MatchRank = r2; result.MatchedHardwareId = id2;
            return result;
        }

        static int RankOf(List<string> ids, InstalledDriver drv, out string matched)
        {
            int best = 0; matched = null;
            foreach (string id in ids)
            {
                int r = HardwareMatch.Rank(id, drv);
                if (r > best) { best = r; matched = id; }
            }
            return best;
        }

        static UpdateFinding EvalSoftware(DeviceInfo d, CatalogUpdate u)
        {
            if (d.Apps == null || d.Apps.Count == 0) return Make(u, UpdateState.Unknown, null, "PatchVice could not read the installed software of this PC.");
            string want = AppKey(u.Title);
            if (want.Length == 0) return Make(u, UpdateState.Unknown, null, "PatchVice could not tell which software this is.");
            InstalledApp exact = null, prefix = null;
            foreach (InstalledApp a in d.Apps)
            {
                string have = AppKey(a.Name);
                if (have.Length == 0) continue;
                if (have == want) { exact = a; break; }
                if (prefix == null && have.StartsWith(want + " ", StringComparison.Ordinal)) prefix = a;
            }
            InstalledApp app = exact ?? prefix;
            if (app == null) return Make(u, UpdateState.NotApplicable, null, "PatchVice did not find this software on this PC.");
            if (string.IsNullOrEmpty(app.Version)) return Make(u, UpdateState.Unknown, null, "PatchVice found " + app.Name + " but not its version.");
            string candidate = string.IsNullOrEmpty(u.CompareVersion) ? u.Version : u.CompareVersion;
            if (string.IsNullOrEmpty(candidate)) return Make(u, UpdateState.Unknown, app.Version, "HP gives no version for this software.");
            return Compare(u, candidate, app.Version, "software");
        }

        // Lower case words only, no version numbers: "HP Notifications 1.2.30" and "HP Notifications" are the same.
        static string AppKey(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            string s = Regex.Replace(name.ToLowerInvariant(), @"\bv?[0-9]+(?:\.[0-9]+)+\b", " ");
            s = s.Replace("(r)", " ").Replace("(tm)", " ").Replace("®", " ").Replace("™", " ");
            StringBuilder b = new StringBuilder();
            foreach (char ch in s) b.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
            return Regex.Replace(b.ToString(), @"\s+", " ").Trim();
        }
    }
}
