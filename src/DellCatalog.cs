namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text.RegularExpressions;
    using System.Threading;
    using System.Xml;

    // The Dell engine: CatalogIndexPC.cab -> the model's catalog (fallback CatalogPC.cab) -> updates for this model,
    // and the answer for each on this PC. XML in, findings out; the network is behind ICatalogSource.
    public sealed class DellCatalog : IVendorCatalog
    {
        public const string DefaultBaseUrl = "https://downloads.dell.com";

        string baseUrl = DefaultBaseUrl;

        // The Dell download site. An internal mirror can replace it; it needs the same folders (catalog/..., FOLDER.../...).
        public string BaseUrl
        {
            get { return baseUrl; }
            set { baseUrl = string.IsNullOrWhiteSpace(value) ? DefaultBaseUrl : value.Trim().TrimEnd('/'); }
        }

        public Vendor Vendor { get { return Vendor.Dell; } }

        public bool Supports(DeviceInfo device)
        {
            return device != null && device.Vendor == Vendor.Dell && NormalizeId(device.SystemId) != null;
        }

        // The SystemSKU as the catalog writes it: upper case. Four hex characters; longer SKUs are used as they are.
        public static string NormalizeId(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            string s = id.Trim().ToUpperInvariant();
            if (s.Length < 4 || !Regex.IsMatch(s, "^[0-9A-Z]+$")) return null;
            return s;
        }

        sealed class Raw
        {
            public CatalogUpdate U;
            public string PackageType;
        }

        // ---- load ----

        public CatalogResult Load(DeviceInfo device, ICatalogSource source, CancellationToken cancel)
        {
            if (device == null) throw new ArgumentNullException("device");
            if (source == null) throw new ArgumentNullException("source");
            CatalogResult r = new CatalogResult();
            r.Vendor = Vendor.Dell;
            string id = NormalizeId(device.SystemId);
            if (id == null)
            {
                r.Warnings.Add("This PC has no Dell system id (SystemSKU), so the Dell catalog cannot be used.");
                return r;
            }
            if (!BaseUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The Dell catalog address must start with https://.");

            string xml = null, url = null;
            bool fromModel = false;
            try
            {
                string index = source.GetCabXml(BaseUrl + "/catalog/CatalogIndexPC.cab", null, true, cancel);
                string path, sub;
                if (FindInIndex(index, id, out path, out sub))
                {
                    string murl = BaseUrl + "/" + (sub.Length > 0 ? sub + "/" : "") + path;
                    xml = source.GetCabXml(murl, null, true, cancel);
                    url = murl;
                    fromModel = true;
                }
                else r.Warnings.Add("The Dell index has no catalog for system id " + id + "; the full Dell catalog is used.");
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                xml = null;
                r.Warnings.Add("The Dell catalog for this model could not be read (" + ex.Message + "); the full Dell catalog is used.");
            }

            if (xml == null)
            {
                url = BaseUrl + "/catalog/CatalogPC.cab";
                try { xml = source.GetCabXml(url, null, true, cancel); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { throw new InvalidOperationException("The Dell catalog could not be loaded: " + ex.Message, ex); }
            }
            r.SourceUrl = url;
            r.FromCache = source.LastFromCache;
            r.SignatureChecked = source.LastSignatureChecked;

            List<Raw> raws = ParseManifest(xml, id, !fromModel, device, r, cancel);
            r.Updates = Reduce(raws, device);
            if (r.Updates.Count == 0)
                r.Warnings.Add("Dell lists no updates for system id " + id + ".");
            return r;
        }

        // Finds the model's catalog in the index: path of its .cab, and the folder the index says it lives in.
        static bool FindInIndex(string xml, string id, out string path, out string sub)
        {
            path = null; sub = "catalog";
            using (XmlReader reader = DellXml.Open(xml))
            {
                XmlDocument doc = new XmlDocument();
                doc.XmlResolver = null;
                reader.MoveToContent();
                bool first = true;
                while (!reader.EOF)
                {
                    if (reader.NodeType != XmlNodeType.Element) { reader.Read(); continue; }
                    if (first)
                    {
                        first = false;
                        string bl = reader.GetAttribute("baseLocation");
                        if (bl == null) bl = FindAttr(reader, "baseLocation");
                        string host, s;
                        DellXml.SplitBase(bl, out host, out s);
                        if (!string.IsNullOrEmpty(host)) sub = s;
                    }
                    if (string.Equals(reader.LocalName, "GroupManifest", StringComparison.OrdinalIgnoreCase))
                    {
                        XmlNode g = doc.ReadNode(reader);
                        if (GroupHas(g, id))
                        {
                            XmlNode mi = DellXml.Child(g, "ManifestInformation");
                            string p = DellXml.CleanPath(DellXml.Attr(mi, "path"));
                            if (p != null) { path = p; return true; }
                        }
                    }
                    else reader.Read();
                }
            }
            return false;
        }

        static string FindAttr(XmlReader reader, string name)
        {
            if (!reader.HasAttributes) return null;
            for (int i = 0; i < reader.AttributeCount; i++)
            {
                reader.MoveToAttribute(i);
                if (string.Equals(reader.LocalName, name, StringComparison.OrdinalIgnoreCase)) { string v = reader.Value; reader.MoveToElement(); return v; }
            }
            reader.MoveToElement();
            return null;
        }

        static bool GroupHas(XmlNode group, string id)
        {
            foreach (XmlNode m in DellXml.Desc(group, "Model"))
                if (string.Equals((DellXml.Attr(m, "systemID") ?? "").Trim(), id, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        string ComponentBase(string manifestBaseLocation)
        {
            if (!string.Equals(BaseUrl, DefaultBaseUrl, StringComparison.OrdinalIgnoreCase)) return BaseUrl;
            string host, sub;
            DellXml.SplitBase(manifestBaseLocation, out host, out sub);
            // Only a Dell host from the catalog is followed; anything else falls back to the configured site.
            if (!DellXml.IsDellHost(host)) return BaseUrl;
            return "https://" + host + (sub.Length > 0 ? "/" + sub : "");
        }

        List<Raw> ParseManifest(string xml, string id, bool requireSystems, DeviceInfo device, CatalogResult r, CancellationToken cancel)
        {
            List<Raw> list = new List<Raw>();
            int skipped = 0;
            try
            {
                using (XmlReader reader = DellXml.Open(xml))
                {
                    XmlDocument doc = new XmlDocument();
                    doc.XmlResolver = null;
                    reader.MoveToContent();
                    string cbase = null;
                    bool first = true;
                    while (!reader.EOF)
                    {
                        cancel.ThrowIfCancellationRequested();
                        if (reader.NodeType != XmlNodeType.Element) { reader.Read(); continue; }
                        if (first)
                        {
                            first = false;
                            r.CatalogVersion = FindAttr(reader, "version");
                            cbase = ComponentBase(FindAttr(reader, "baseLocation"));
                        }
                        if (string.Equals(reader.LocalName, "SoftwareComponent", StringComparison.OrdinalIgnoreCase))
                        {
                            XmlNode n = doc.ReadNode(reader);
                            try
                            {
                                string skip;
                                Raw raw = ParseComponent(n, cbase ?? BaseUrl, id, requireSystems, out skip);
                                if (raw != null) list.Add(raw);
                                else if (skip != null) { skipped++; r.Warnings.Add(skip); }
                            }
                            catch (OperationCanceledException) { throw; }
                            catch (Exception ex)
                            {
                                skipped++;
                                r.Warnings.Add("An entry in the Dell catalog was skipped (" + ex.Message + ").");
                            }
                        }
                        else reader.Read();
                    }
                }
            }
            catch (XmlException ex)
            {
                r.Warnings.Add("The Dell catalog ends with an error (" + ex.Message + "). Only what was read before it is used.");
            }
            if (skipped > 0) r.Warnings.Add(skipped.ToString(CultureInfo.InvariantCulture) + " Dell catalog entries could not be used and were skipped.");
            return list;
        }

        // One SoftwareComponent. Null with skip text for a bad entry, null with no text for one that is not for this PC.
        Raw ParseComponent(XmlNode n, string cbase, string id, bool requireSystems, out string skip)
        {
            skip = null;
            string pkgType = (DellXml.Attr(n, "packageType") ?? "").Trim();
            if (pkgType.StartsWith("LL", StringComparison.OrdinalIgnoreCase)) return null;

            List<string> systems = new List<string>();
            XmlNode ss = DellXml.Child(n, "SupportedSystems");
            if (ss != null)
                foreach (XmlNode m in DellXml.Desc(ss, "Model"))
                {
                    string sid = (DellXml.Attr(m, "systemID") ?? "").Trim().ToUpperInvariant();
                    if (sid.Length > 0 && !systems.Contains(sid)) systems.Add(sid);
                }
            if (systems.Count > 0 && !systems.Contains(id)) return null;
            if (systems.Count == 0 && requireSystems) return null;

            string rid = (DellXml.Attr(n, "releaseID") ?? DellXml.Attr(n, "packageID") ?? "").Trim();
            string name = DellXml.Display(DellXml.Child(n, "Name")) ?? DellXml.Attr(n, "name");
            string label = rid.Length > 0 ? rid : (name ?? "?");
            if (rid.Length == 0) { skip = "A Dell catalog entry has no id and was skipped."; return null; }
            if (string.IsNullOrWhiteSpace(name)) { skip = "Dell entry " + label + " has no name and was skipped."; return null; }
            string path = DellXml.CleanPath(DellXml.Attr(n, "path"));
            if (path == null) { skip = "Dell entry " + label + " (" + name + ") has no usable download path and was skipped."; return null; }

            string sha = null, md5 = DellXml.Attr(n, "hashMD5");
            XmlNode crypto = DellXml.Child(n, "Cryptography");
            if (crypto != null)
                foreach (XmlNode h in DellXml.Children(crypto, "Hash"))
                {
                    string alg = (DellXml.Attr(h, "algorithm") ?? "").Replace("-", "").Trim().ToUpperInvariant();
                    string val = h.InnerText.Trim();
                    if (alg == "SHA256" && DellXml.IsHex(val, 64)) sha = val.ToUpperInvariant();
                    else if (alg == "MD5" && md5 == null) md5 = val;
                }
            md5 = md5 != null && DellXml.IsHex(md5.Trim(), 32) ? md5.Trim().ToUpperInvariant() : null;
            if (sha == null && md5 == null) { skip = "Dell entry " + label + " (" + name + ") has no usable checksum and was skipped."; return null; }

            XmlNode ctype = DellXml.Child(n, "ComponentType");
            string category = DellXml.Display(DellXml.Child(n, "Category"));
            UpdateKind kind = MapKind(DellXml.Attr(ctype, "value"), DellXml.Display(ctype));
            if (kind != UpdateKind.Bios && (Regex.IsMatch(name, "dock", RegexOptions.IgnoreCase) || (category != null && Regex.IsMatch(category, "dock", RegexOptions.IgnoreCase))))
                kind = UpdateKind.Dock;

            XmlNode crit = DellXml.Child(n, "Criticality");
            string critValue = crit != null ? DellXml.Attr(crit, "value") : DellXml.Attr(n, "criticality");

            string dv = CleanVersion(DellXml.Attr(n, "dellVersion"));
            string vv = CleanVersion(DellXml.Attr(n, "vendorVersion"));

            CatalogUpdate u = new CatalogUpdate();
            u.Vendor = Vendor.Dell;
            u.Id = rid;
            u.Title = name.Trim();
            u.Description = DellXml.Display(DellXml.Child(n, "Description"));
            u.Kind = kind;
            u.Category = category;
            u.Version = vv ?? dv;
            u.CompareVersion = vv ?? dv;
            u.ReleaseDate = Versions.ParseDate(DellXml.Attr(n, "dateTime")) ?? Versions.ParseDate(DellXml.Attr(n, "releaseDate"));
            u.Severity = MapSeverity(crit != null ? DellXml.Display(crit) : null, critValue);
            u.DownloadUrl = cbase.TrimEnd('/') + "/" + path;
            u.FileName = DellXml.LastSegment(path);
            long size;
            if (long.TryParse(DellXml.Attr(n, "size"), NumberStyles.Integer, CultureInfo.InvariantCulture, out size) && size > 0) u.Size = size;
            u.Sha256 = sha;
            u.Md5 = md5;
            XmlNode info = DellXml.Child(n, "ImportantInfo");
            string notes = DellXml.Attr(info, "URL");
            if (notes != null && notes.Trim().StartsWith("https://", StringComparison.OrdinalIgnoreCase)) u.ReleaseNotesUrl = notes.Trim();
            // The note text of the vendor (when the catalog has any), kept for the security advisories (CVE ids in it). The catalog is
            // already downloaded: no new request.
            string infoText = DellXml.Display(info);
            if (!string.IsNullOrEmpty(infoText)) u.Extra["ImportantInfo"] = infoText.Length > 4000 ? infoText.Substring(0, 4000) : infoText;

            // Install: a Dell Update Package. No /r: PatchVice decides when the PC restarts.
            u.InstallCommand = "%FILE% /s /l=\"%LOG%\"";
            if (kind == UpdateKind.Bios)
            {
                u.PasswordArgument = "/p=%PASSWORD%";
                u.Reboot = RebootBehavior.Required;
                u.RebootRequired = true;
            }
            else if (IsTrue(DellXml.Attr(n, "rebootRequired")) || IsTrue(DellXml.Attr(DellXml.Child(n, "RebootRequired"), "value")) || IsTrue(DellXml.Display(DellXml.Child(n, "RebootRequired"))))
            {
                u.Reboot = RebootBehavior.Required;
                u.RebootRequired = true;
            }
            u.SuccessCodes.Add(0);
            u.RebootCodes.Add(2);
            u.NotApplicableCodes.Add(3); u.NotApplicableCodes.Add(4); u.NotApplicableCodes.Add(5);
            u.ExitCodeText[0] = "The update is installed.";
            u.ExitCodeText[1] = "The update failed.";
            u.ExitCodeText[2] = "The update is installed. A restart is needed.";
            u.ExitCodeText[3] = "Not needed: it is already installed or a related part is missing.";
            u.ExitCodeText[4] = "Not possible: something this update needs is missing.";
            u.ExitCodeText[5] = "Not for this PC: it did not qualify.";
            u.ExitCodeText[6] = "The update restarts the PC now.";
            u.ExitCodeText[7] = "A BIOS password is needed, or the one given is wrong.";
            u.Extra["StopAfterCode"] = "6";
            u.Extra["PackageType"] = pkgType;
            if (dv != null) u.Extra["DellVersion"] = dv;
            if (systems.Count > 0) u.Extra["SystemIds"] = string.Join(",", systems.ToArray());

            // Operating systems.
            List<string> osTokens = new List<string>();
            XmlNode sos = DellXml.Child(n, "SupportedOperatingSystems");
            if (sos != null)
                foreach (XmlNode o in DellXml.Desc(sos, "OperatingSystem"))
                {
                    string code = DellXml.Attr(o, "osCode");
                    string fam = OsFamily(code, DellXml.Display(o));
                    string arch = OsArch(DellXml.Attr(o, "osArch"), code);
                    string tok = fam + ":" + arch;
                    if (!osTokens.Contains(tok)) osTokens.Add(tok);
                }
            osTokens.Sort(StringComparer.Ordinal);
            if (osTokens.Count > 0)
            {
                u.Extra["OsList"] = string.Join(",", osTokens.ToArray());
                string arch0 = null; bool same = true;
                foreach (string t in osTokens)
                {
                    string a = t.Substring(t.IndexOf(':') + 1);
                    if (arch0 == null) arch0 = a; else if (arch0 != a) same = false;
                }
                if (same) u.Architecture = arch0;
            }

            // Devices.
            List<string> compIds = new List<string>();
            XmlNode sd = DellXml.Child(n, "SupportedDevices");
            if (sd != null)
                foreach (XmlNode d in DellXml.Children(sd, "Device"))
                {
                    string cid = (DellXml.Attr(d, "componentID") ?? "").Trim();
                    if (cid.Length > 0 && !compIds.Contains(cid)) compIds.Add(cid);
                    foreach (XmlNode p in DellXml.Children(d, "PCIInfo"))
                    {
                        string hw = HardwareMatch.FromPci(DellXml.Attr(p, "vendorID"), DellXml.Attr(p, "deviceID"), DellXml.Attr(p, "subVendorID"), DellXml.Attr(p, "subDeviceID"));
                        AddId(u.HardwareIds, hw);
                    }
                    foreach (XmlNode p in DellXml.Children(d, "PnPInfo"))
                        AddId(u.HardwareIds, DellXml.Attr(p, "pnpID") ?? p.InnerText);
                }
            compIds.Sort(StringComparer.OrdinalIgnoreCase);
            if (compIds.Count > 0) u.Extra["ComponentIds"] = string.Join(",", compIds.ToArray());

            string stem = compIds.Count > 0 ? string.Join(",", compIds.ToArray()).ToLowerInvariant() : DellXml.NameStem(name);
            u.Family = Vendors.KindName(kind).ToLowerInvariant() + "|" + (osTokens.Count > 0 ? string.Join(",", osTokens.ToArray()) : "any") + "|" + (kind == UpdateKind.Bios ? "bios" : stem);

            Raw raw = new Raw();
            raw.U = u;
            raw.PackageType = pkgType;
            return raw;
        }

        static void AddId(List<string> l, string id)
        {
            string n = HardwareMatch.Normalize(id);
            if (n.Length > 0 && !l.Contains(n)) l.Add(n);
        }

        static bool IsTrue(string s)
        {
            if (s == null) return false;
            s = s.Trim().ToLowerInvariant();
            return s == "true" || s == "yes" || s == "y" || s == "1" || s.Contains("reboot required") || s.Contains("restart required");
        }

        // "31.0.101.5186" as written; a trailing ", A12" is cut off.
        static string CleanVersion(string v)
        {
            if (string.IsNullOrWhiteSpace(v)) return null;
            v = v.Trim();
            int i = v.IndexOf(',');
            if (i > 0) v = v.Substring(0, i).Trim();
            return v.Length > 0 ? v : null;
        }

        public static UpdateKind MapKind(string value, string display)
        {
            string v = (value ?? "").Trim().ToUpperInvariant();
            switch (v)
            {
                case "BIOS": return UpdateKind.Bios;
                case "DRVR": return UpdateKind.Driver;
                case "FRMW": return UpdateKind.Firmware;
                case "APAC":
                case "UTIL": return UpdateKind.Software;
            }
            string d = (display ?? "").ToLowerInvariant();
            if (d.Contains("bios")) return UpdateKind.Bios;
            if (d.Contains("firmware")) return UpdateKind.Firmware;
            if (d.Contains("driver")) return UpdateKind.Driver;
            if (d.Contains("application") || d.Contains("utility")) return UpdateKind.Software;
            return UpdateKind.Other;
        }

        // The text of Criticality wins ("Urgent", "Recommended", "Optional"); the number is the fallback.
        public static Severity MapSeverity(string text, string value)
        {
            string t = (text ?? "").ToLowerInvariant();
            if (t.Contains("urgent") || t.Contains("critical")) return Severity.Critical;
            if (t.Contains("recommended")) return Severity.Recommended;
            if (t.Contains("optional")) return Severity.Optional;
            switch ((value ?? "").Trim())
            {
                case "0": return Severity.Recommended;
                case "1": return Severity.Critical;
                case "2":
                case "3": return Severity.Optional;
            }
            return Severity.Unknown;
        }

        // "11", "10", "pe" or "other".
        static string OsFamily(string code, string name)
        {
            string c = (code ?? "").Trim().ToUpperInvariant();
            string nm = (name ?? "").ToLowerInvariant();
            if (c.StartsWith("W11", StringComparison.Ordinal) || c.Contains("WINDOWS11") || c.Contains("WINDOWS 11") || (c.Length == 0 && nm.Contains("windows 11"))) return "11";
            if (c.StartsWith("WT", StringComparison.Ordinal) || c.StartsWith("W10", StringComparison.Ordinal) || c.Contains("WINDOWS10") || c.Contains("WINDOWS 10") || (c.Length == 0 && nm.Contains("windows 10"))) return "10";
            if (c.StartsWith("WINPE", StringComparison.Ordinal)) return "pe";
            return "other";
        }

        internal static string OsArch(string arch, string code)
        {
            string a = (arch ?? "").Trim().ToLowerInvariant();
            string c = (code ?? "").Trim().ToUpperInvariant();
            if (a.Contains("arm") || a.Contains("aarch")) return "arm64";
            if (a.Contains("64") || a.Contains("amd")) return "x64";
            if (a.Contains("86") || a == "32" || a.Contains("32")) return "x86";
            if (c.EndsWith("A64", StringComparison.Ordinal) || c.Contains("ARM")) return "arm64";
            return "x64";
        }

        // One entry per release (the installer for this PC's architecture), then one per family (the newest).
        static List<Raw> PickInstallers(List<Raw> raws, bool arch64)
        {
            List<Raw> result = new List<Raw>();
            Dictionary<string, int> byId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (Raw r in raws)
            {
                int at;
                if (!byId.TryGetValue(r.U.Id, out at)) { byId[r.U.Id] = result.Count; result.Add(r); continue; }
                if (TypeRank(r.PackageType, arch64) > TypeRank(result[at].PackageType, arch64)) result[at] = r;
            }
            return result;
        }

        static int TypeRank(string t, bool arch64)
        {
            t = (t ?? "").ToUpperInvariant();
            if (arch64) return t == "LW64" ? 3 : t == "LWXP" ? 2 : 1;
            return t == "LWXP" ? 3 : t == "LW64" ? 1 : 2;
        }

        static List<CatalogUpdate> Reduce(List<Raw> raws, DeviceInfo device)
        {
            string arch = DeviceArch(device);
            List<Raw> picked = PickInstallers(raws, arch != "x86");
            Dictionary<string, int> best = new Dictionary<string, int>(StringComparer.Ordinal);
            List<CatalogUpdate> kept = new List<CatalogUpdate>();
            foreach (Raw r in picked)
            {
                int at;
                string fam = r.U.Family;
                if (!best.TryGetValue(fam, out at)) { best[fam] = kept.Count; kept.Add(r.U); continue; }
                if (Newer(r.U, kept[at])) kept[at] = r.U;
            }
            return kept;
        }

        static bool Newer(CatalogUpdate a, CatalogUpdate b)
        {
            int? c = Versions.TryCompare(a.CompareVersion, b.CompareVersion);
            if (c.HasValue && c.Value != 0) return c.Value > 0;
            if (a.ReleaseDate.HasValue && b.ReleaseDate.HasValue) return a.ReleaseDate.Value > b.ReleaseDate.Value;
            return false;
        }

        // ---- evaluate ----

        public List<UpdateFinding> Evaluate(DeviceInfo device, CatalogResult catalog, IDeviceProbe probe)
        {
            List<UpdateFinding> list = new List<UpdateFinding>();
            if (device == null || catalog == null) return list;
            if (device.Vendor != Vendor.Dell) return list;
            foreach (CatalogUpdate u in catalog.Updates)
            {
                UpdateFinding f;
                try { f = EvaluateOne(device, u); }
                catch (Exception ex)
                {
                    f = Make(u, UpdateState.Unknown, "PatchVice could not check this update (" + ex.Message + ").");
                }
                list.Add(f);
            }
            return list;
        }

        static UpdateFinding Make(CatalogUpdate u, UpdateState state, string reason)
        {
            UpdateFinding f = new UpdateFinding();
            f.Update = u;
            f.State = state;
            f.Reason = reason;
            return f;
        }

        static string DeviceArch(DeviceInfo d)
        {
            string a = (d.OsArchitecture ?? "").Trim().ToLowerInvariant();
            if (a.Contains("arm")) return "arm64";
            if (a == "x86" || (a.Length == 0 && !d.Is64BitOs) || !d.Is64BitOs) return "x86";
            return "x64";
        }

        static string DeviceFamily(DeviceInfo d) { return d.IsWindows11 || d.OsBuild >= 22000 ? "11" : "10"; }

        static string ArchName(string a) { return a == "arm64" ? "ARM64" : a == "x86" ? "32-bit" : "x64"; }

        // Null when the update is for this Windows and architecture; else the reason it is not.
        static string OsMismatch(DeviceInfo device, CatalogUpdate u)
        {
            string list;
            if (!u.Extra.TryGetValue("OsList", out list) || string.IsNullOrEmpty(list)) return null;
            string fam = DeviceFamily(device), arch = DeviceArch(device);
            bool famSeen = false;
            List<string> families = new List<string>();
            List<string> archs = new List<string>();
            foreach (string t in list.Split(','))
            {
                int i = t.IndexOf(':');
                if (i < 0) continue;
                string f = t.Substring(0, i), a = t.Substring(i + 1);
                if (f == fam)
                {
                    famSeen = true;
                    if (a == arch) return null;
                    if (!archs.Contains(a)) archs.Add(a);
                }
                if (!families.Contains(f)) families.Add(f);
            }
            if (famSeen)
            {
                List<string> names = new List<string>();
                foreach (string a in archs) names.Add(ArchName(a));
                return "For " + string.Join(" or ", names.ToArray()) + " PCs only. This PC runs Windows on " + ArchName(arch) + ".";
            }
            List<string> w = new List<string>();
            if (families.Contains("10")) w.Add("Windows 10");
            if (families.Contains("11")) w.Add("Windows 11");
            string own = fam == "11" ? "Windows 11" : "Windows 10";
            if (w.Count == 0) return "Dell does not list this update for " + own + ".";
            return "For " + string.Join(" and ", w.ToArray()) + " only. This PC runs " + own + ".";
        }

        static string DateText(DateTime? d)
        {
            return d.HasValue ? " from " + d.Value.ToString("d MMM yyyy", CultureInfo.InvariantCulture) : "";
        }

        static string ForCompare(CatalogUpdate u) { return string.IsNullOrEmpty(u.CompareVersion) ? u.Version : u.CompareVersion; }

        static void Select(UpdateFinding f)
        {
            if (f.State != UpdateState.Available) { f.Selected = false; return; }
            if (f.Update.Kind == UpdateKind.Bios) f.Selected = f.Update.Severity == Severity.Critical || f.Update.Severity == Severity.Recommended;
            else f.Selected = f.Update.Severity != Severity.Optional;
        }

        UpdateFinding EvaluateOne(DeviceInfo device, CatalogUpdate u)
        {
            string sys;
            string id = NormalizeId(device.SystemId);
            if (u.Extra.TryGetValue("SystemIds", out sys) && !string.IsNullOrEmpty(sys) && id != null)
            {
                bool found = false;
                foreach (string s in sys.Split(',')) if (string.Equals(s, id, StringComparison.OrdinalIgnoreCase)) found = true;
                if (!found) return Make(u, UpdateState.NotApplicable, "This update is for other Dell models.");
            }
            string os = OsMismatch(device, u);
            if (os != null) return Make(u, UpdateState.NotApplicable, os);

            // 1.4.1: SSD firmware is checked from the disks of this PC first.
            UpdateFinding ssd = StorageFirmware.Finding(u);
            if (ssd != null) return ssd;

            UpdateFinding f;
            switch (u.Kind)
            {
                case UpdateKind.Bios: f = EvalBios(device, u); break;
                case UpdateKind.Software: f = EvalSoftware(device, u); break;
                default:
                    if (u.HardwareIds.Count == 0)
                        f = Make(u, UpdateState.Unknown, "Dell does not say which device this is for, so PatchVice cannot tell whether this PC needs it.");
                    else f = EvalDevice(device, u);
                    break;
            }
            Select(f);
            // Drive firmware is never preselected, and the drive is shown in the details.
            string yd;
            if (u.Extra.TryGetValue("YourDrive", out yd) && yd.Length > 0)
            {
                f.Selected = false;
                if (f.Reason.IndexOf(yd, StringComparison.Ordinal) < 0) f.Reason += " " + yd;
            }
            return StorageFirmware.ApplyMakerTool(f); // 1.5.1
        }

        static UpdateFinding EvalBios(DeviceInfo device, CatalogUpdate u)
        {
            string inst = device.BiosVersion;
            if (string.IsNullOrEmpty(inst) && !string.IsNullOrEmpty(device.BiosVersionRaw)) inst = Versions.BiosComparable(device.BiosVersionRaw);
            string cand = ForCompare(u);
            if (string.IsNullOrEmpty(inst))
                return Make(u, UpdateState.Unknown, "PatchVice could not read the BIOS version of this PC. Dell lists " + cand + DateText(u.ReleaseDate) + ".");
            int? c = Versions.TryCompare(cand, inst);
            UpdateFinding f;
            if (!c.HasValue)
                f = Make(u, UpdateState.Unknown, "Installed BIOS " + inst + " cannot be compared with Dell's " + cand + ".");
            else if (c.Value > 0)
                f = Make(u, UpdateState.Available, "Installed " + inst + ". This is " + cand + DateText(u.ReleaseDate) + ".");
            else if (c.Value == 0)
                f = Make(u, UpdateState.UpToDate, "Installed " + inst + ". This is the newest BIOS Dell lists.");
            else
                f = Make(u, UpdateState.UpToDate, "Installed " + inst + " is newer than Dell's " + cand + ".");
            f.InstalledVersion = inst;
            return f;
        }

        static bool IsMicrosoft(InstalledDriver d)
        {
            return d.Provider != null && d.Provider.IndexOf("microsoft", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static UpdateFinding EvalDevice(DeviceInfo device, CatalogUpdate u)
        {
            bool dock = u.Kind == UpdateKind.Dock;
            if (device.Drivers == null || device.Drivers.Count == 0)
                return Make(u, UpdateState.Unknown, "PatchVice could not read the devices of this PC, so it cannot tell whether this applies.");
            List<InstalledDriver> matches = HardwareMatch.All(u.HardwareIds, device.Drivers, 2);
            if (matches.Count == 0)
                return Make(u, UpdateState.NotApplicable, dock ? "No matching dock is connected to this PC." : "This PC has no matching device.");

            string cand = ForCompare(u);
            UpdateFinding availableF = null, unknownF = null, upF = null;
            foreach (InstalledDriver d in matches)
            {
                int rank; string hw;
                HardwareMatch.Best(u.HardwareIds, new InstalledDriver[] { d }, out rank, out hw);
                string inst = d.DriverVersion;
                UpdateFinding f;
                int? c = Versions.TryCompare(cand, inst);
                bool inbox = IsMicrosoft(d);
                bool firmware = u.Kind == UpdateKind.Firmware;
                if (string.IsNullOrEmpty(inst))
                    f = Make(u, UpdateState.Unknown, "Windows does not report a version for \"" + d.DeviceName + "\", so PatchVice cannot compare it with Dell's " + cand + ".");
                else if (!c.HasValue)
                    f = Make(u, UpdateState.Unknown, "Installed " + inst + " cannot be compared with Dell's " + cand + ".");
                else if (inbox && !(rank >= 3 && c.Value > 0))
                    f = Make(u, UpdateState.Unknown, "Windows uses its own driver (" + inst + ") for this device. Dell's " + cand + " is a different driver, so PatchVice does not call it newer.");
                else if (firmware && rank < 3)
                    f = Make(u, UpdateState.Unknown, "Windows does not show this device's firmware version clearly, and Dell names only the device type. Installed " + inst + ", Dell " + cand + ".");
                else if (c.Value > 0)
                {
                    string why = "Installed " + inst + ". This is " + cand + DateText(u.ReleaseDate) + ".";
                    if (inbox) why = "Windows uses its own driver (" + inst + "). Dell names this exact device and offers " + cand + DateText(u.ReleaseDate) + ".";
                    f = Make(u, UpdateState.Available, why);
                }
                else if (c.Value == 0) f = Make(u, UpdateState.UpToDate, "Installed " + inst + ". This is the same version.");
                else f = Make(u, UpdateState.UpToDate, "Installed " + inst + " is newer than Dell's " + cand + ".");
                f.InstalledVersion = inst;
                f.MatchedDriver = d;
                f.MatchRank = rank;
                f.MatchedHardwareId = hw;
                if (f.State == UpdateState.Available) { if (availableF == null) availableF = f; }
                else if (f.State == UpdateState.Unknown) { if (unknownF == null) unknownF = f; }
                else if (upF == null) upF = f;
            }
            return availableF ?? unknownF ?? upF;
        }

        static UpdateFinding EvalSoftware(DeviceInfo device, CatalogUpdate u)
        {
            string cand = ForCompare(u);
            InstalledApp app = null;
            if (device.Apps != null)
                foreach (InstalledApp a in device.Apps)
                {
                    if (a == null || !SameApp(a.Name, u.Title)) continue;
                    if (app == null || (Versions.TryCompare(a.Version, app.Version) ?? 0) > 0) app = a;
                }
            if (app == null)
                return Make(u, UpdateState.NotApplicable, "Not installed on this PC. PatchVice updates only software that is already installed.");
            UpdateFinding f;
            int? c = Versions.TryCompare(cand, app.Version);
            if (string.IsNullOrEmpty(app.Version))
                f = Make(u, UpdateState.Unknown, app.Name + " is installed, but Windows lists no version for it.");
            else if (!c.HasValue)
                f = Make(u, UpdateState.Unknown, "Installed " + app.Version + " cannot be compared with Dell's " + cand + ".");
            else if (c.Value > 0)
                f = Make(u, UpdateState.Available, "Installed " + app.Version + ". This is " + cand + DateText(u.ReleaseDate) + ".");
            else if (c.Value == 0)
                f = Make(u, UpdateState.UpToDate, "Installed " + app.Version + ". This is the same version.");
            else
                f = Make(u, UpdateState.UpToDate, "Installed " + app.Version + " is newer than Dell's " + cand + ".");
            f.InstalledVersion = app.Version;
            return f;
        }

        static readonly string[] Stop = { "for", "windows", "win", "universal", "application", "app", "software", "utility", "version", "x64", "bit", "edition", "and", "the" };

        static List<string> CoreTokens(string name)
        {
            List<string> l = new List<string>();
            foreach (string t in Regex.Split((name ?? "").ToLowerInvariant(), "[^a-z0-9]+"))
            {
                if (t.Length == 0 || Array.IndexOf(Stop, t) >= 0) continue;
                if (Regex.IsMatch(t, "^[0-9]+$")) continue;
                l.Add(t);
            }
            return l;
        }

        static bool SameApp(string a, string b)
        {
            List<string> x = CoreTokens(a), y = CoreTokens(b);
            if (x.Count < 2 || x.Count != y.Count) return false;
            for (int i = 0; i < x.Count; i++) if (x[i] != y[i]) return false;
            return true;
        }
    }
}
