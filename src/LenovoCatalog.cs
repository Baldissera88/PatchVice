namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text.RegularExpressions;
    using System.Threading;
    using System.Xml;

    // The Lenovo catalog engine, modelled on Lenovo System Update and the LSUClient module.
    // <BaseUrl>/<MTM>_Win11.xml (else _Win10.xml) lists packages; each package XML says what it is, how to install it,
    // the SHA256 of its files and the rules (Dependencies, DetectInstall) that tell whether it is for this PC and installed.
    //
    // The install contract for the installer: the main file is downloaded to the folder %DIR% (no spaces), and
    // %FILE% is that downloaded file. ExtractCommand and InstallCommand run with %DIR% as the working directory.
    // Lenovo's %PACKAGEPATH% is written as %DIR%, and a command that starts with the installer's file name starts
    // with %FILE% instead. Extra files (Update.Files) are placed in %DIR% too.
    public sealed class LenovoCatalog : IVendorCatalog
    {
        public const string DefaultBaseUrl = "https://download.lenovo.com/catalog";

        // Replaceable with an internal mirror (policy LenovoCatalogUrl).
        public string BaseUrl { get; set; }

        public LenovoCatalog() : this(null) { }

        public LenovoCatalog(string baseUrl)
        {
            BaseUrl = string.IsNullOrEmpty(baseUrl) ? DefaultBaseUrl : baseUrl;
        }

        public Vendor Vendor { get { return Vendor.Lenovo; } }

        public bool Supports(DeviceInfo device)
        {
            return device != null && device.Vendor == Vendor.Lenovo && IsMachineType(device.SystemId);
        }

        static bool IsMachineType(string id)
        {
            return !string.IsNullOrEmpty(id) && Regex.IsMatch(id.Trim(), "^[A-Za-z0-9]{4}$");
        }

        public string CatalogUrl(string machineType, bool win11)
        {
            return BaseUrl.TrimEnd('/') + "/" + machineType.Trim().ToUpperInvariant() + (win11 ? "_Win11.xml" : "_Win10.xml");
        }

        public CatalogResult Load(DeviceInfo device, ICatalogSource source, CancellationToken cancel)
        {
            if (device == null) throw new ArgumentNullException("device");
            if (source == null) throw new ArgumentNullException("source");
            if (!IsMachineType(device.SystemId)) throw new InvalidOperationException("This PC has no Lenovo machine type, so there is no update list for it.");
            string mt = device.SystemId.Trim().ToUpperInvariant();
            CatalogResult result = new CatalogResult();
            result.Vendor = Vendor.Lenovo;

            List<bool> order = new List<bool>();
            if (device.IsWindows11) order.Add(true);
            order.Add(false);
            string text = null, url = null, lastError = null;
            bool fell = false;
            foreach (bool win11 in order)
            {
                cancel.ThrowIfCancellationRequested();
                url = CatalogUrl(mt, win11);
                try
                {
                    text = source.GetText(url, cancel);
                    if (!string.IsNullOrEmpty(text)) break;
                    lastError = "the list is empty";
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { lastError = ex.Message; }
                text = null;
                if (win11) fell = true;
            }
            if (text == null)
                throw new InvalidOperationException("Lenovo has no update list for machine type " + mt + " (" + lastError + ").");
            if (fell) result.Warnings.Add("Lenovo has no Windows 11 list for " + mt + ", so the Windows 10 list is used.");
            result.SourceUrl = url;
            result.FromCache = source.LastFromCache;
            result.SignatureChecked = false;

            XmlDocument doc;
            try { doc = LenovoXml.Load(text); }
            catch (XmlException ex) { throw new InvalidOperationException("The Lenovo update list for " + mt + " could not be read: " + ex.Message); }
            if (doc.DocumentElement != null) result.CatalogVersion = LenovoXml.Attr(doc.DocumentElement, "version");

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (XmlElement p in LenovoXml.Descendants(doc, "package"))
            {
                cancel.ThrowIfCancellationRequested();
                // The catalog package element: location and category as child elements or attributes.
                string loc = LenovoXml.Https(url, LenovoXml.Value(p, "location"));
                string category = LenovoXml.Value(p, "category");
                if (loc == null)
                {
                    result.Warnings.Add("A package in the Lenovo list has no usable https address and is skipped.");
                    continue;
                }
                if (!seen.Add(loc)) continue;
                string pxml;
                try { pxml = source.GetText(loc, cancel); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    result.Warnings.Add("Could not get " + LenovoXml.FileNameOf(loc) + " (" + ex.Message + "). It is skipped.");
                    continue;
                }
                CatalogUpdate u = ParsePackage(pxml, loc, category, result.Warnings);
                if (u != null) result.Updates.Add(u);
            }
            return result;
        }

        // ---------- package XML ----------

        // One package XML to one update, or null (with a warning) when it cannot be used.
        public static CatalogUpdate ParsePackage(string xml, string packageUrl, string category, List<string> warnings)
        {
            if (warnings == null) warnings = new List<string>();
            string shortName = LenovoXml.FileNameOf(packageUrl) ?? "a package";
            XmlDocument doc;
            try { doc = LenovoXml.Load(xml); }
            catch (XmlException)
            {
                warnings.Add("The package " + shortName + " could not be read. It is skipped.");
                return null;
            }
            XmlElement root = doc.DocumentElement;
            if (root == null) { warnings.Add("The package " + shortName + " is empty. It is skipped."); return null; }
            if (!root.LocalName.Equals("package", StringComparison.OrdinalIgnoreCase))
            {
                XmlElement inner = null;
                List<XmlElement> d = LenovoXml.Descendants(root, "package");
                if (d.Count > 0) inner = d[0];
                if (inner == null) { warnings.Add("The package " + shortName + " has an unknown form. It is skipped."); return null; }
                root = inner;
            }

            CatalogUpdate u = new CatalogUpdate();
            u.Vendor = Vendor.Lenovo;
            u.Id = LenovoXml.Attr(root, "id");
            if (u.Id == null)
            {
                string f = shortName;
                if (f.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) f = f.Substring(0, f.Length - 4);
                u.Id = f;
            }
            u.MetadataUrl = packageUrl;
            u.Category = category ?? "";
            string rawTitle = TitleOf(root) ?? LenovoXml.Attr(root, "name") ?? u.Id;
            u.Title = FriendlyTitle(rawTitle);
            if (u.Title != rawTitle) u.Extra["RawTitle"] = rawTitle;
            u.Description = DescOf(LenovoXml.Child(root, "Description"));
            u.Version = LenovoXml.Value(root, "Version") ?? "";
            u.ReleaseDate = Versions.ParseDate(LenovoXml.Value(root, "ReleaseDate"));
            u.Severity = SeverityOf(TypeOf(root, "Severity"));
            u.Reboot = RebootOf(TypeOf(root, "Reboot"));
            u.RebootRequired = u.Reboot != RebootBehavior.None;
            int ptype = TypeOf(root, "PackageType");
            u.Kind = KindOf(ptype, u.Category);
            if (u.Reboot == RebootBehavior.PackageReboots) u.Extra["RunLast"] = "true";

            // Files. URLs are relative to the folder of the package XML.
            XmlElement files = LenovoXml.Child(root, "Files");
            XmlElement installerEl = LenovoXml.Child(files, "Installer");
            string mainName = null;
            bool first = true;
            foreach (XmlElement f in LenovoXml.Children(installerEl, "File"))
            {
                PackageFile pf = FileOf(f, packageUrl, false);
                if (pf == null) { warnings.Add("A file of " + u.Id + " has no usable address and is left out."); continue; }
                if (first)
                {
                    first = false;
                    u.DownloadUrl = pf.Url; u.FileName = pf.FileName; u.Size = pf.Size; u.Sha256 = pf.Sha256; u.Md5 = pf.Md5;
                    mainName = pf.FileName;
                }
                else u.Files.Add(pf);
            }
            foreach (XmlElement f in LenovoXml.Children(LenovoXml.Child(files, "External"), "File"))
            {
                PackageFile pf = FileOf(f, packageUrl, true);
                if (pf != null) u.Files.Add(pf);
            }
            foreach (XmlElement f in LenovoXml.Children(LenovoXml.Child(files, "Readme"), "File"))
            {
                PackageFile pf = FileOf(f, packageUrl, false);
                if (pf != null) { u.ReleaseNotesUrl = pf.Url; break; }
            }
            if (u.DownloadUrl == null) warnings.Add("The package " + u.Id + " has no installer file, so it cannot be installed.");
            else if (u.Sha256 == null && u.Md5 == null) warnings.Add("Lenovo gives no checksum for " + u.FileName + ", so the download cannot be verified.");

            // Commands.
            u.ExtractCommand = MapCommand(LenovoXml.Value(root, "ExtractCommand"), mainName);
            XmlElement install = LenovoXml.Child(root, "Install");
            List<int> rc = new List<int>();
            if (install != null)
            {
                foreach (string part in Regex.Split(LenovoXml.Attr(install, "rc") ?? "", @"[\s,;]+"))
                {
                    int c;
                    if (part.Length > 0 && int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out c) && !rc.Contains(c)) rc.Add(c);
                }
                string itype = (LenovoXml.Attr(install, "type") ?? "cmd").ToLowerInvariant();
                string cmd = LenovoXml.Value(install, "Cmdline");
                if (itype == "inf")
                {
                    XmlElement infEl = LenovoXml.Child(install, "INFCmd");
                    string inf = LenovoXml.Attr(infEl, "INFfile") ?? (infEl != null && infEl.InnerText.Trim().Length > 0 ? infEl.InnerText.Trim() : null);
                    if (inf != null) u.InstallCommand = "pnputil /add-driver \"%DIR%\\" + inf.Replace("%PACKAGEPATH%\\", "").Replace("\"", "") + "\" /install";
                    else u.InstallCommand = MapCommand(cmd, mainName);
                }
                else u.InstallCommand = MapCommand(cmd, mainName);
            }
            if (rc.Count == 0) rc.Add(0);
            u.SuccessCodes.AddRange(rc);
            u.RebootCodes.Add(3010);
            u.RebootCodes.Add(1641);
            u.ExitCodeText[3010] = "Done, a restart is needed.";
            u.ExitCodeText[1641] = "Done, the PC restarts.";
            if (LenovoXml.Child(root, "ManualInstall") != null && u.InstallCommand == null) u.Extra["ManualInstall"] = "true";
            if (u.InstallCommand == null)
                warnings.Add(u.Id + " has no install command that PatchVice can run" + (u.Extra.ContainsKey("ManualInstall") ? " (Lenovo describes manual steps)." : "."));

            // Rules, kept as XML for Evaluate.
            XmlElement detect = LenovoXml.Child(root, "DetectInstall");
            XmlElement deps = LenovoXml.Child(root, "Dependencies");
            XmlElement detectVersion = LenovoXml.Child(root, "DetectVersion");
            if (install != null && (LenovoXml.Descendants(install, "_FileVersion").Count > 0 || LenovoXml.Descendants(install, "_RegistryKeyValue").Count > 0 || LenovoXml.Descendants(install, "_FileExists").Count > 0))
                u.Extra["InstallMarker"] = "<And>" + string.Concat(MarkerRules(install)) + "</And>"; // 1.4 D
            if (detect != null) u.Extra["DetectInstall"] = detect.OuterXml;
            if (deps != null) u.Extra["Dependencies"] = deps.OuterXml;
            if (detectVersion != null) u.Extra["DetectVersion"] = detectVersion.OuterXml;
            foreach (XmlElement rule in new XmlElement[] { detect, deps })
            {
                if (rule == null) continue;
                foreach (string id in LenovoRules.HardwareIds(rule))
                    if (!u.HardwareIds.Contains(id)) u.HardwareIds.Add(id);
            }
            if (detect != null && u.Kind != UpdateKind.Bios) u.CompareVersion = LenovoRules.DriverVersion(detect);
            if (u.Kind == UpdateKind.Bios) u.CompareVersion = Versions.BiosComparable(u.Version);
            u.Family = Vendors.KindName(u.Kind) + ":" + Regex.Replace((u.Title ?? "").ToLowerInvariant(), @"[^a-z]+", " ").Trim();
            return u;
        }

        // The _FileVersion / _RegistryKeyValue / _FileExists rules found inside <Install>, as XML.
        static List<string> MarkerRules(XmlElement install)
        {
            List<string> l = new List<string>();
            foreach (string n in new string[] { "_FileVersion", "_RegistryKeyValue", "_FileExists" })
                foreach (XmlElement e in LenovoXml.Descendants(install, n)) l.Add(e.OuterXml);
            return l;
        }

        // "Intel HID Event Filter Driver - 11" and "Lenovo Base Utility - 10 (1607 or Later)/11" without the Windows suffix.
        public static string FriendlyTitle(string title)
        {
            if (string.IsNullOrEmpty(title)) return title;
            string t = Regex.Replace(title, @"\s+-\s+(?:10|11)(?:\s*\([^)]*\))?(?:\s*/\s*(?:10|11)(?:\s*\([^)]*\))?)*\s*$", "");
            return t.Trim().Length == 0 ? title : t.Trim();
        }

        static string TitleOf(XmlElement root)
        {
            XmlElement t = LenovoXml.Child(root, "Title");
            string s = DescOf(t);
            if (s != null) return s;
            XmlElement dt = LenovoXml.Child(root, "DesktopTitle");
            return DescOf(dt);
        }

        // <Title><Desc id="EN">text</Desc></Title>: English first, else the first text.
        static string DescOf(XmlElement e)
        {
            if (e == null) return null;
            string firstText = null;
            foreach (XmlElement d in LenovoXml.Children(e, "Desc"))
            {
                string t = d.InnerText.Trim();
                if (t.Length == 0) continue;
                if ((LenovoXml.Attr(d, "id") ?? "").Equals("EN", StringComparison.OrdinalIgnoreCase)) return t;
                if (firstText == null) firstText = t;
            }
            if (firstText != null) return firstText;
            bool anyElement = false;
            foreach (XmlNode n in e.ChildNodes) if (n is XmlElement) anyElement = true;
            string own = e.InnerText.Trim();
            return !anyElement && own.Length > 0 ? own : null;
        }

        static int TypeOf(XmlElement root, string name)
        {
            XmlElement e = LenovoXml.Child(root, name);
            string t = e == null ? null : (LenovoXml.Attr(e, "type") ?? (e.InnerText.Trim().Length > 0 ? e.InnerText.Trim() : null));
            int v;
            if (t != null && int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return v;
            return -1;
        }

        static Severity SeverityOf(int t)
        {
            switch (t)
            {
                case 1: return Severity.Critical;
                case 2: return Severity.Recommended;
                case 3: return Severity.Optional;
                default: return Severity.Unknown;
            }
        }

        // 0 none, 1 the package reboots itself, 3 required, 4 shutdown, 5 delayed forced. No <Reboot> at all: none.
        static RebootBehavior RebootOf(int t)
        {
            switch (t)
            {
                case -1: return RebootBehavior.None;
                case 0: return RebootBehavior.None;
                case 1: return RebootBehavior.PackageReboots;
                case 4: return RebootBehavior.Shutdown;
                default: return RebootBehavior.Required;
            }
        }

        static UpdateKind KindOf(int ptype, string category)
        {
            string cat = (category ?? "").ToLowerInvariant();
            bool dock = cat.Contains("dock");
            switch (ptype)
            {
                case 3: return UpdateKind.Bios;
                case 4: return dock ? UpdateKind.Dock : UpdateKind.Firmware;
                case 2: return dock ? UpdateKind.Dock : UpdateKind.Driver;
                case 1: return UpdateKind.Software;
            }
            if (cat.Contains("bios")) return UpdateKind.Bios;
            if (dock) return UpdateKind.Dock;
            if (cat.Contains("firmware") || cat.Contains("thunderbolt")) return UpdateKind.Firmware;
            if (cat.Contains("software") || cat.Contains("utilit") || cat.Contains("vantage") || cat.Contains("application")) return UpdateKind.Software;
            return UpdateKind.Driver;
        }

        static PackageFile FileOf(XmlElement f, string packageUrl, bool external)
        {
            string name = LenovoXml.Value(f, "Name");
            if (name == null && f.ChildNodes.Count == 1 && f.FirstChild is XmlText) name = f.InnerText.Trim();
            if (string.IsNullOrEmpty(name)) return null;
            string url = LenovoXml.Https(packageUrl, name.Replace('\\', '/'));
            if (url == null) return null;
            PackageFile pf = new PackageFile();
            pf.Url = url;
            pf.FileName = LenovoXml.FileNameOf(url);
            pf.Size = LenovoXml.Long(LenovoXml.Value(f, "Size"));
            // The CRC field is a SHA256 (64 hex) in current packages, an MD5 (32 hex) in old ones, else not usable as a hash.
            string crc = LenovoXml.Value(f, "CRC");
            pf.Sha256 = LenovoXml.Hex(crc, 64);
            pf.Md5 = LenovoXml.Hex(crc, 32);
            pf.External = external;
            return pf;
        }

        // %PACKAGEPATH% is %DIR%; a command that starts with the installer's own file name starts with %FILE%.
        public static string MapCommand(string cmd, string mainFile)
        {
            if (string.IsNullOrEmpty(cmd)) return null;
            string c = cmd.Trim();
            if (c.Length == 0) return null;
            c = Regex.Replace(c, "%PACKAGEPATH%", "%DIR%", RegexOptions.IgnoreCase);
            if (!string.IsNullOrEmpty(mainFile))
            {
                string[] prefixes = { "", "%DIR%\\" };
                string[] quotes = { "\"", "" };
                foreach (string pre in prefixes)
                    foreach (string q in quotes)
                    {
                        string start = q + pre + mainFile + q;
                        if (c.StartsWith(start, StringComparison.OrdinalIgnoreCase) && (c.Length == start.Length || q.Length > 0 || char.IsWhiteSpace(c[start.Length])))
                            return "%FILE%" + c.Substring(start.Length);
                    }
            }
            return c;
        }

        // ---------- evaluate ----------

        public List<UpdateFinding> Evaluate(DeviceInfo device, CatalogResult catalog, IDeviceProbe probe)
        {
            List<UpdateFinding> list = new List<UpdateFinding>();
            if (catalog == null || device == null) return list;
            using (LenovoExternalDetection.BeginScan()) // 1.4 D: the vendor detection program runs only inside a scan
            foreach (CatalogUpdate u in catalog.Updates)
            {
                UpdateFinding f;
                try { f = EvaluateOne(device, u, probe); }
                catch (Exception ex)
                {
                    if (ex is OutOfMemoryException || ex is OperationCanceledException) throw;
                    f = new UpdateFinding();
                    f.Update = u;
                    f.State = UpdateState.Unknown;
                    f.Reason = "PatchVice could not check this update on this PC.";
                }
                list.Add(f);
            }
            return Dedupe(list, device);
        }

        // The same package listed twice (for example one entry per Windows release): the newest one stays.
        // Packages that look for other hardware, or run other detection, are different packages and all stay.
        static List<UpdateFinding> Dedupe(List<UpdateFinding> list, DeviceInfo device)
        {
            Dictionary<string, UpdateFinding> best = new Dictionary<string, UpdateFinding>();
            HashSet<UpdateFinding> drop = new HashSet<UpdateFinding>();
            foreach (UpdateFinding f in list)
            {
                if (f.State == UpdateState.NotApplicable) continue;
                string key = TargetKey(f.Update);
                UpdateFinding old;
                if (!best.TryGetValue(key, out old)) { best[key] = f; continue; }
                if (IsNewer(f.Update, old.Update)) { drop.Add(old); best[key] = f; }
                else drop.Add(f);
            }
            // The same tool listed twice (one entry for Windows 10/11, one for Windows 11) with no usable check: the detection text
            // may differ, but it is one package. Same kind, same title and same version: one stays, the one that names this Windows most
            // specifically.
            Dictionary<string, UpdateFinding> twin = new Dictionary<string, UpdateFinding>();
            foreach (UpdateFinding f in list)
            {
                if (drop.Contains(f) || f.State != UpdateState.Unknown || string.IsNullOrEmpty(f.Update.Version)) continue;
                string key = f.Update.Kind + "|" + Regex.Replace(FriendlyTitle(f.Update.Title ?? "").ToLowerInvariant(), @"[^a-z0-9]+", " ").Trim() + "|" + f.Update.Version.Trim().ToLowerInvariant();
                UpdateFinding old;
                if (!twin.TryGetValue(key, out old)) { twin[key] = f; continue; }
                if (OsScore(f.Update, device) > OsScore(old.Update, device)) { drop.Add(old); twin[key] = f; }
                else drop.Add(f);
            }
            if (drop.Count == 0) return list;
            List<UpdateFinding> kept = new List<UpdateFinding>();
            foreach (UpdateFinding f in list) if (!drop.Contains(f)) kept.Add(f);
            return kept;
        }

        // Higher: the package names this Windows (11 from build 22000, else 10) and as few others as possible.
        static int OsScore(CatalogUpdate u, DeviceInfo device)
        {
            string dep = Rule(u, "Dependencies") ?? "";
            MatchCollection m = Regex.Matches(dep, @"<_OS\b[^>]*>\s*([^<]*?)\s*</_OS>", RegexOptions.IgnoreCase);
            if (m.Count == 0) return 0;
            string mine = device != null && device.OsBuild > 0 && device.OsBuild < 22000 ? "WIN10" : "WIN11";
            bool has = false;
            foreach (Match x in m) if (x.Groups[1].Value.Trim().Equals(mine, StringComparison.OrdinalIgnoreCase)) has = true;
            return has ? 100 - m.Count : 0;
        }

        static bool IsNewer(CatalogUpdate a, CatalogUpdate b)
        {
            int? c = Versions.TryCompare(a.Version, b.Version);
            if (c.HasValue && c.Value != 0) return c.Value > 0;
            if (a.ReleaseDate.HasValue && b.ReleaseDate.HasValue && a.ReleaseDate.Value != b.ReleaseDate.Value) return a.ReleaseDate.Value > b.ReleaseDate.Value;
            return false;
        }

        // Kind, name without the Windows suffix and version, and what the package detects (hardware ids, else its rules
        // without the Windows release conditions).
        static string TargetKey(CatalogUpdate u)
        {
            string name = Regex.Replace(FriendlyTitle(u.Title ?? "").ToLowerInvariant(), @"[^a-z]+", " ").Trim();
            List<string> ids = new List<string>(u.HardwareIds);
            ids.Sort(StringComparer.Ordinal);
            string target;
            if (ids.Count > 0) target = string.Join(",", ids.ToArray());
            else target = Strip(Rule(u, "DetectInstall")) + "|" + Strip(Rule(u, "Dependencies"));
            return u.Kind + "|" + name + "|" + target;
        }

        static string Strip(string xml)
        {
            if (string.IsNullOrEmpty(xml)) return "";
            string s = Regex.Replace(xml, @"<(_OS|_WindowsBuildVersion|_OSLang|_CPUAddressWidth)\b[^>]*?(/>|>.*?</\1>)", "", RegexOptions.Singleline | RegexOptions.IgnoreCase);
            return Regex.Replace(s, @"\s+", "");
        }

        static string Rule(CatalogUpdate u, string key)
        {
            string x;
            return u.Extra.TryGetValue(key, out x) ? x : null;
        }

        static string When(DateTime? d)
        {
            return d.HasValue ? " from " + d.Value.ToString("d MMM yyyy", CultureInfo.InvariantCulture) : "";
        }

        static string VersionText(CatalogUpdate u)
        {
            return string.IsNullOrEmpty(u.Version) ? "" : u.Version;
        }

        // 1.4 D: a package with an empty DetectInstall (a patcher or hotfix): use a version marker the package XML gives, else null.
        // 1) a file or registry rule inside <Install>; 2) for a "patch"/"hotfix" package, a Dependencies rule with an upper version
        // bound (^) on a file or registry value that holds now: the old version is still there, so the fix is still needed.
        // The answer is never preselected (see heuristic in EvaluateOne).
        static RuleResult PatcherMarker(CatalogUpdate u, DeviceInfo device, IDeviceProbe probe, string detXml, string depXml, IExternalDetector ext)
        {
            if (u.Kind == UpdateKind.Bios) return null;
            if (!string.IsNullOrEmpty(detXml) && Regex.IsMatch(detXml, @"<(?!/?DetectInstall\b)[A-Za-z_]", RegexOptions.IgnoreCase)) return null;
            string inst = Rule(u, "InstallMarker");
            if (!string.IsNullOrEmpty(inst))
            {
                RuleResult r = LenovoRules.Evaluate(inst, device, probe, ext);
                if (r.Value == RuleValue.True) return new RuleResult(RuleValue.True, "The marker that this package leaves is there. " + r.Explanation);
                if (r.Value == RuleValue.False) return new RuleResult(RuleValue.False, "The marker that this package leaves is not there. " + r.Explanation);
                return null;
            }
            string name = (u.Title ?? "") + " " + (u.Id ?? "");
            if (string.IsNullOrEmpty(depXml) || !Regex.IsMatch(name, "patch|hotfix", RegexOptions.IgnoreCase)) return null;
            if (!Regex.IsMatch(depXml, @"<(_FileVersion|_RegistryKeyValue)\b", RegexOptions.IgnoreCase)
                || !Regex.IsMatch(depXml, @"<Version[^>]*>\s*(\^[^<\s]|[^<^]+\^[^<\s])", RegexOptions.IgnoreCase)) return null;
            // Each such rule on its own: Lenovo reads a Dependencies list as "any of these".
            List<string> rules = new List<string>();
            try
            {
                XmlDocument doc = LenovoXml.Load(depXml);
                foreach (string n in new string[] { "_FileVersion", "_RegistryKeyValue" })
                    foreach (XmlElement e in LenovoXml.Descendants(doc.DocumentElement, n))
                        if (Regex.IsMatch(e.OuterXml, @"<Version[^>]*>\s*(\^[^<\s]|[^<^]+\^[^<\s])", RegexOptions.IgnoreCase)) rules.Add(e.OuterXml);
            }
            catch (XmlException) { return null; }
            foreach (string rule in rules)
            {
                RuleResult r = LenovoRules.Evaluate(rule, device, probe, ext);
                if (r.Value == RuleValue.True)
                    return new RuleResult(RuleValue.False, "The version that this fix replaces is still on this PC. " + r.Explanation + " Lenovo gives no install check, so this is not selected.");
            }
            return null;
        }

        static UpdateFinding EvaluateOne(DeviceInfo device, CatalogUpdate u, IDeviceProbe probe)
        {
            UpdateFinding f = new UpdateFinding();
            f.Update = u;

            // What the package says about hardware: the best match among the installed devices.
            if (u.HardwareIds.Count > 0 && device.Drivers != null && device.Drivers.Count > 0)
            {
                int rank; string matched;
                InstalledDriver d = HardwareMatch.Best(u.HardwareIds, device.Drivers, out rank, out matched);
                if (d != null) { f.MatchedDriver = d; f.MatchRank = rank; f.MatchedHardwareId = matched; }
            }

            // Architecture.
            if (!string.IsNullOrEmpty(u.Architecture) && !string.IsNullOrEmpty(device.OsArchitecture)
                && !u.Architecture.Equals(device.OsArchitecture, StringComparison.OrdinalIgnoreCase))
            {
                f.State = UpdateState.NotApplicable;
                f.Reason = "Not for this PC: it is for " + u.Architecture + " and this PC is " + device.OsArchitecture + ".";
                return f;
            }

            // Dependencies: is the package for this PC at all.
            string note = null;
            IExternalDetector ext = LenovoExternalDetection.For(u, device); // 1.4 D
            string depXml = Rule(u, "Dependencies");
            if (!string.IsNullOrEmpty(depXml))
            {
                RuleResult dep = LenovoRules.Evaluate(depXml, device, probe, ext);
                if (dep.Value == RuleValue.False)
                {
                    f.State = UpdateState.NotApplicable;
                    f.Reason = "Not for this PC: " + dep.Explanation;
                    return f;
                }
                if (dep.Value == RuleValue.Unsupported) note = dep.Explanation;
            }

            if (f.MatchedDriver != null && u.Kind != UpdateKind.Bios) f.InstalledVersion = f.MatchedDriver.DriverVersion;
            if (u.Kind == UpdateKind.Bios) f.InstalledVersion = device.BiosVersion;

            // DetectInstall: is it installed.
            RuleResult det = null;
            string detXml = Rule(u, "DetectInstall");
            bool heuristic = false;

            // 1.4 D: SSD firmware is checked first, from the disks of this PC, without Lenovo's detection program.
            StorageVerdict sv = StorageFirmware.Check(u);
            bool storageDecided = false;
            if (sv != null)
            {
                u.Extra["YourDrive"] = sv.YourDrive ?? "";
                StorageFirmware.Remember(u, sv); // 1.5.1
                if (sv.Result == StorageResult.NotApplicable)
                {
                    f.State = UpdateState.NotApplicable;
                    f.Reason = sv.Reason;
                    return f;
                }
                if (sv.Result == StorageResult.Installed || sv.Result == StorageResult.Available)
                {
                    storageDecided = true;
                    heuristic = true; // drive firmware is never preselected
                    f.State = sv.Result == StorageResult.Installed ? UpdateState.UpToDate : UpdateState.Available;
                    f.Reason = sv.Reason;
                    if (sv.Drive != null) f.InstalledVersion = sv.Drive.FirmwareRevision;
                }
            }
            if (!storageDecided && !string.IsNullOrEmpty(detXml)) det = LenovoRules.Evaluate(detXml, device, probe, ext);
            RuleResult marker = storageDecided ? null : PatcherMarker(u, device, probe, detXml, depXml, ext);
            if (marker != null) { det = marker; heuristic = marker.Value == RuleValue.False; }

            if (storageDecided) { }
            else if (det != null && det.Value == RuleValue.True)
            {
                f.State = UpdateState.UpToDate;
                f.Reason = "Lenovo's check says it is installed. " + det.Explanation;
            }
            else if (det != null && det.Value == RuleValue.False && det.NoDevice && u.Kind != UpdateKind.Bios)
            {
                f.State = UpdateState.NotApplicable;
                f.Reason = "Not for this PC: " + det.Explanation;
                return f;
            }
            else if (det != null && det.Value == RuleValue.False)
            {
                f.State = UpdateState.Available;
                f.Reason = "Lenovo's check says it is not installed. " + det.Explanation;
                if (u.Kind == UpdateKind.Bios)
                {
                    // Never offer an older or equal BIOS, whatever the rule says.
                    int? c = Versions.TryCompare(u.CompareVersion ?? u.Version, device.BiosVersion);
                    if (c.HasValue && c.Value <= 0)
                    {
                        f.State = UpdateState.UpToDate;
                        f.Reason = "Installed " + device.BiosVersion + ". This is " + VersionText(u) + When(u.ReleaseDate) + ".";
                    }
                    else if (!c.HasValue)
                    {
                        // Without a version to compare, "not this level" could mean a newer BIOS: never offer a possible downgrade.
                        f.State = UpdateState.Unknown;
                        f.Reason = "Lenovo's check says this BIOS level is not installed, but PatchVice cannot compare " + VersionText(u) + " with the installed BIOS "
                            + (string.IsNullOrEmpty(device.BiosVersionRaw) ? "(not known)" : device.BiosVersionRaw.Trim()) + ".";
                    }
                }
            }
            else
            {
                string why = det == null ? "Lenovo gives no check for this one." : det.Explanation;
                if (u.Kind == UpdateKind.Bios)
                {
                    BiosByVersion(device, u, f, why);
                    heuristic = f.State == UpdateState.Available;
                }
                else
                {
                    f.State = UpdateState.Unknown;
                    f.Reason = "For this model, but PatchVice cannot tell what is installed. " + why;
                    if (IsDockFirmware(u) && !DockPresent(device, u))
                    {
                        f.State = UpdateState.NotApplicable;
                        f.Reason = "This dock is not connected to this PC.";
                        return f;
                    }
                }
            }

            // Never an older or the same driver, whatever Lenovo's install check says (it often tests only a date).
            if (f.State == UpdateState.Available && u.Kind == UpdateKind.Driver && f.MatchedDriver != null && f.MatchRank >= 2)
            {
                string cand = u.CompareVersion;
                if (string.IsNullOrEmpty(cand)) cand = u.Version;
                string inst = f.MatchedDriver.DriverVersion;
                {
                    int? c = string.IsNullOrEmpty(inst) || string.IsNullOrEmpty(cand) ? (int?)null : Versions.TryCompare(inst, cand);
                    if (c.HasValue && c.Value >= 0)
                    {
                        f.State = UpdateState.UpToDate;
                        f.Reason = "A newer or the same driver is installed (" + inst + "). This is " + VersionText(u) + When(u.ReleaseDate) + ".";
                        f.Selected = false;
                        return f;
                    }
                    if (!c.HasValue)
                    {
                        f.State = UpdateState.Unknown;
                        f.Reason = "PatchVice cannot tell whether " + VersionText(u) + " is newer than the installed " + (string.IsNullOrEmpty(inst) ? "driver (its version is not known)" : inst) + ", so it does not offer it.";
                        f.Selected = false;
                        return f;
                    }
                }
            }

            // Drivers for hardware this PC does not have are not for it.
            if (!storageDecided && (f.State == UpdateState.Available || f.State == UpdateState.Unknown) && (f.MatchedDriver == null || f.MatchRank < 2) && u.HardwareIds.Count > 0
                && (u.Kind == UpdateKind.Driver || u.Kind == UpdateKind.Firmware || u.Kind == UpdateKind.Dock)
                && device.Drivers != null && device.Drivers.Count > 0)
            {
                f.State = UpdateState.NotApplicable;
                f.Reason = "Not for this PC: it has no device with the hardware id " + u.HardwareIds[0] + ".";
                return f;
            }

            if (storageDecided) { }
            else if (f.State == UpdateState.Available && f.MatchedDriver != null && !string.IsNullOrEmpty(f.InstalledVersion) && u.Kind != UpdateKind.Bios)
                f.Reason = "Installed " + f.InstalledVersion + ". This is " + VersionText(u) + When(u.ReleaseDate) + ". " + (det != null ? det.Explanation : "");
            else if (f.State == UpdateState.Available && string.IsNullOrEmpty(VersionText(u)) == false && u.Kind != UpdateKind.Bios)
                f.Reason = "Version " + VersionText(u) + When(u.ReleaseDate) + " is not installed. " + (det != null ? det.Explanation : "");
            f.Reason = f.Reason.Trim();
            // 1.4 D: always show the drive of this PC for an SSD firmware package.
            if (sv != null && !string.IsNullOrEmpty(sv.YourDrive) && f.Reason.IndexOf(sv.YourDrive, StringComparison.Ordinal) < 0) f.Reason += " " + sv.YourDrive;
            if (note != null && f.State != UpdateState.NotApplicable) f.Reason += " Not all of Lenovo's checks could be run here: " + note;

            bool hasHash = !string.IsNullOrEmpty(u.Sha256) || !string.IsNullOrEmpty(u.Md5);
            bool canInstall = !string.IsNullOrEmpty(u.InstallCommand) && !string.IsNullOrEmpty(u.DownloadUrl);
            f.Selected = f.State == UpdateState.Available && u.Severity != Severity.Optional && hasHash && canInstall && !heuristic && note == null;
            if (f.State == UpdateState.Available && !hasHash) f.Reason += " Lenovo gives no checksum, so it is not selected.";
            else if (f.State == UpdateState.Available && !canInstall) f.Reason += " It has no install step PatchVice can run, so it is not selected.";
            else if (f.State == UpdateState.Available && note != null) f.Reason += " It is not selected.";
            if (sv != null) StorageFirmware.ApplyMakerTool(f); // 1.5.1
            return f;
        }

        // ---------- docks ----------

        // USB product ids of Lenovo docks (vendor id 17EF) that are known; a dock with another id is still found by its name.
        static readonly string[] LenovoDockPids = { "3062", "3063", "3069", "306A", "3070", "3071", "30A7", "30AA", "30AF", "30B4", "30B6", "30B7", "3082", "3083", "3084", "3085", "3086" };

        public static bool IsDockFirmware(CatalogUpdate u)
        {
            if (u == null || (u.Kind != UpdateKind.Dock && u.Kind != UpdateKind.Firmware)) return false;
            return (u.Title ?? "").IndexOf("dock", StringComparison.OrdinalIgnoreCase) >= 0 || (u.Category ?? "").IndexOf("dock", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // The USB ids (VID_xxxx&PID_xxxx) and hardware ids that a package lists in its rules or its hardware ids.
        static List<string> DockIds(CatalogUpdate u)
        {
            List<string> ids = new List<string>();
            string text = (Rule(u, "Dependencies") ?? "") + " " + (Rule(u, "DetectInstall") ?? "");
            text = text.Replace("&amp;", "&");
            foreach (Match m in Regex.Matches(text, @"VID_[0-9A-F]{4}&PID_[0-9A-F]{4}", RegexOptions.IgnoreCase))
                if (!ids.Contains(m.Value.ToUpperInvariant())) ids.Add(m.Value.ToUpperInvariant());
            foreach (string h in u.HardwareIds)
            {
                Match m = Regex.Match(h ?? "", @"VID_[0-9A-F]{4}&PID_[0-9A-F]{4}", RegexOptions.IgnoreCase);
                string id = m.Success ? m.Value.ToUpperInvariant() : (h ?? "").ToUpperInvariant();
                if (id.Length > 0 && !ids.Contains(id)) ids.Add(id);
            }
            return ids;
        }

        static bool HasId(InstalledDriver d, string id)
        {
            List<string> all = new List<string>();
            all.AddRange(d.HardwareIds);
            all.AddRange(d.CompatibleIds);
            if (d.DeviceId != null) all.Add(d.DeviceId);
            foreach (string x in all)
                if (x != null && x.IndexOf(id, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        // False only when the PC's device list is known and holds no device of the package and no Lenovo dock.
        public static bool DockPresent(DeviceInfo device, CatalogUpdate u)
        {
            if (device == null || device.Drivers == null || device.Drivers.Count == 0) return true;
            List<string> ids = DockIds(u);
            foreach (InstalledDriver d in device.Drivers)
            {
                if (d == null) continue;
                foreach (string id in ids) if (HasId(d, id)) return true;
            }
            if (ids.Count > 0) return false;
            foreach (InstalledDriver d in device.Drivers)
            {
                if (d == null) continue;
                foreach (string pid in LenovoDockPids) if (HasId(d, "VID_17EF&PID_" + pid)) return true;
                if ((d.DeviceName ?? "").IndexOf("dock", StringComparison.OrdinalIgnoreCase) >= 0 && (d.Manufacturer ?? "").IndexOf("lenovo", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        // A BIOS package with no usable rule: compare with the installed BIOS when both are of the same series.
        static void BiosByVersion(DeviceInfo device, CatalogUpdate u, UpdateFinding f, string why)
        {
            f.State = UpdateState.Unknown;
            string raw = device.BiosVersionRaw ?? "";
            Match m = Regex.Match(raw.Trim(), "^[A-Za-z0-9]+");
            string idPart = m.Success ? m.Value.ToUpperInvariant() : "";
            string pid = (u.Id ?? "").ToUpperInvariant();
            if (idPart.Length < 4 || pid.Length < 4 || !pid.StartsWith(idPart.Substring(0, 4), StringComparison.Ordinal))
            {
                f.Reason = "BIOS for this model, but PatchVice cannot tell whether it fits the installed BIOS " + (string.IsNullOrEmpty(raw) ? "(not known)" : raw.Trim()) + ". " + why;
                return;
            }
            int? c = Versions.TryCompare(u.CompareVersion ?? u.Version, device.BiosVersion);
            if (!c.HasValue)
            {
                f.Reason = "BIOS " + VersionText(u) + " cannot be compared with the installed " + raw.Trim() + ". " + why;
                return;
            }
            if (c.Value > 0)
            {
                f.State = UpdateState.Available;
                f.Reason = "Installed " + device.BiosVersion + ". This is " + VersionText(u) + When(u.ReleaseDate) + ".";
            }
            else
            {
                f.State = UpdateState.UpToDate;
                f.Reason = "Installed " + device.BiosVersion + ". This is " + VersionText(u) + When(u.ReleaseDate) + ", the same or older.";
            }
        }
    }
}
