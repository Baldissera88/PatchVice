namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.IO.Compression;
    using System.Linq;
    using System.Text.RegularExpressions;
    using System.Xml;

    // The policy templates: policy/ itself, and what admx-pack.sh makes from it (GPO and Intune copies).
    public static class AdmxPackTests
    {
        const string Ns = "http://schemas.microsoft.com/GroupPolicy/2006/07/PolicyDefinitions";
        const string StableName = "Baldissera88.Policies.PatchVice";

        static string Root()
        {
            string d = Directory.GetCurrentDirectory();
            for (int i = 0; i < 4 && d != null; i++)
            {
                if (File.Exists(Path.Combine(d, "admx-pack.sh")) && File.Exists(Path.Combine(d, "policy", "PatchVice.admx"))) return d;
                d = Path.GetDirectoryName(d);
            }
            return null;
        }

        static XmlDocument Load(string path)
        {
            XmlDocument x = new XmlDocument();
            x.Load(path);
            return x;
        }

        static XmlNamespaceManager Nm(XmlDocument x)
        {
            XmlNamespaceManager n = new XmlNamespaceManager(x.NameTable);
            n.AddNamespace("p", Ns);
            return n;
        }

        // name|key|valueName of every policy and every element, sorted.
        static List<string> PolicyKeys(XmlDocument x)
        {
            XmlNamespaceManager n = Nm(x);
            List<string> l = new List<string>();
            foreach (XmlNode p in x.SelectNodes("//p:policy", n))
            {
                string name = p.Attributes["name"].Value;
                string key = p.Attributes["key"].Value;
                XmlAttribute vn = p.Attributes["valueName"];
                if (vn != null) l.Add(name + "|" + key + "|" + vn.Value);
                foreach (XmlNode e in p.SelectNodes("p:elements/*", n))
                    l.Add(name + "|" + key + "|" + e.Attributes["valueName"].Value + "|" + e.LocalName);
            }
            l.Sort(StringComparer.Ordinal);
            return l;
        }

        static void AdmlResolves(XmlDocument admx, XmlDocument adml, string what)
        {
            XmlNamespaceManager nl = Nm(adml);
            string text = admx.OuterXml;
            foreach (Match m in Regex.Matches(text, @"\$\(string\.([A-Za-z0-9_]+)\)"))
                T.Check(adml.SelectSingleNode("//p:string[@id='" + m.Groups[1].Value + "']", nl) != null, what + ": string " + m.Groups[1].Value);
            foreach (Match m in Regex.Matches(text, @"\$\(presentation\.([A-Za-z0-9_]+)\)"))
                T.Check(adml.SelectSingleNode("//p:presentation[@id='" + m.Groups[1].Value + "']", nl) != null, what + ": presentation " + m.Groups[1].Value);
            // supportedOn names are defined in the file itself.
            XmlNamespaceManager na = Nm(admx);
            foreach (XmlNode s in admx.SelectNodes("//p:policy/p:supportedOn", na))
                T.Check(admx.SelectSingleNode("//p:supportedOn/p:definitions/p:definition[@name='" + s.Attributes["ref"].Value + "']", na) != null, what + ": supportedOn " + s.Attributes["ref"].Value);
        }

        // The 1.4 policies: names, keys, types, limits.
        public static void TestNewPolicies14()
        {
            string root = Root();
            if (root == null) { T.Skip("policy files not found"); return; }
            XmlDocument admx = Load(Path.Combine(root, "policy", "PatchVice.admx"));
            XmlNamespaceManager n = Nm(admx);
            string main = @"Software\Policies\PatchVice";
            string smart = @"Software\Policies\PatchVice\Smart";
            string[][] flags = {
                new[] { "SecureBootCertCheck", main }, new[] { "SecureBootCertUpdate", smart },
                new[] { "SwitchDisableServices", main }, new[] { "RunVendorDetection", main } };
            foreach (string[] f in flags)
            {
                XmlNode p = admx.SelectSingleNode("//p:policy[@name='" + f[0] + "']", n);
                T.Check(p != null, "policy " + f[0]);
                if (p == null) continue;
                T.Equal(f[1], p.Attributes["key"].Value, f[0] + " key");
                T.Equal(f[0], p.Attributes["valueName"].Value, f[0] + " value name");
                T.Equal("1", p.SelectSingleNode("p:enabledValue/p:decimal", n).Attributes["value"].Value, f[0] + " enabled");
                T.Equal("0", p.SelectSingleNode("p:disabledValue/p:decimal", n).Attributes["value"].Value, f[0] + " disabled");
            }
            string[][] texts = { new[] { "HoldFeed", smart }, new[] { "CompareHpiaPath", main } };
            foreach (string[] f in texts)
            {
                XmlNode p = admx.SelectSingleNode("//p:policy[@name='" + f[0] + "']", n);
                T.Check(p != null, "policy " + f[0]);
                if (p == null) continue;
                T.Equal(f[1], p.Attributes["key"].Value, f[0] + " key");
                T.Check(p.SelectSingleNode("p:elements/p:text[@valueName='" + f[0] + "']", n) != null, f[0] + " is a text");
            }
            string[][] numbers = { new[] { "HoldFeedMaxAgeDays", smart, "1", "365" }, new[] { "AutoHoldMinFailures", main, "1", "100" }, new[] { "AutoHoldFailRatePercent", main, "1", "100" } };
            foreach (string[] f in numbers)
            {
                XmlNode p = admx.SelectSingleNode("//p:policy[@name='" + f[0] + "']", n);
                T.Check(p != null, "policy " + f[0]);
                if (p == null) continue;
                T.Equal(f[1], p.Attributes["key"].Value, f[0] + " key");
                XmlNode d = p.SelectSingleNode("p:elements/p:decimal[@valueName='" + f[0] + "']", n);
                T.Check(d != null && d.Attributes["minValue"].Value == f[2] && d.Attributes["maxValue"].Value == f[3], f[0] + " limits " + f[2] + " to " + f[3]);
            }
            // Own supportedOn definitions, no other template needed, revision of this version.
            T.Check(!admx.OuterXml.Contains("Microsoft.Policies.Windows"), "no using of Windows.admx");
            T.Check(admx.SelectSingleNode("//p:policyNamespaces/p:using", n) == null, "no using at all");
            T.Check(admx.SelectSingleNode("//p:definition[@name='SUPPORTED_PatchVice_1_4']", n) != null, "SUPPORTED_PatchVice_1_4");
            T.Check(!Regex.IsMatch(admx.OuterXml, @"supportedOn ref=""windows:"), "no windows: supportedOn");
            T.Equal(AppInfo.Version.Substring(0, AppInfo.Version.LastIndexOf('.')), admx.DocumentElement.Attributes["revision"].Value, "revision is major.minor of the version");
            T.Equal("1.0", admx.DocumentElement.Attributes["schemaVersion"].Value, "schemaVersion kept");
            XmlDocument adml = Load(Path.Combine(root, "policy", "en-US", "PatchVice.adml"));
            AdmlResolves(admx, adml, "policy/");
            T.Equal(StableName, admx.SelectSingleNode("//p:target", n).Attributes["namespace"].Value, "stable namespace");
        }

        // 1.5: the policies of approve first and of the central store. Names, keys, types and limits against the constants and
        // the readers in the code.
        public static void TestNewPolicies15()
        {
            string root = Root();
            if (root == null) { T.Skip("policy files not found"); return; }
            XmlDocument admx = Load(Path.Combine(root, "policy", "PatchVice.admx"));
            XmlDocument adml = Load(Path.Combine(root, "policy", "en-US", "PatchVice.adml"));
            XmlNamespaceManager n = Nm(admx);
            string main = @"Software\Policies\PatchVice";
            string smart = main + @"\Smart";
            // name, key, category, kind, min or maxLength, max
            string[][] want = {
                new[] { Policy.RequireApprovalName, smart, "PatchViceApprovals", "flag", null, null },
                new[] { Policy.ApprovalFeedName, smart, "PatchViceApprovals", "text", "1000", null },
                new[] { Policy.ApprovalFeedMaxAgeDaysName, smart, "PatchViceApprovals", "decimal", "1", "365" },
                new[] { Policy.ApprovalRingsName, smart, "PatchViceApprovals", "text", null, null },
                new[] { Policy.StatusDropName, smart, "PatchViceCentral", "text", Policy.MaxStatusDropLength.ToString(), null },
                new[] { Policy.SettingsFeedName, smart, "PatchViceCentral", "text", "1000", null },
                new[] { Policy.SettingsFeedMaxAgeDaysName, smart, "PatchViceCentral", "decimal", "1", "365" },
                new[] { Policy.CentralGroupName, smart, "PatchViceCentral", "text", CentralSettings.MaxGroupNameLength.ToString(), null },
                new[] { Policy.CentralStoreName, main, "PatchViceCentral", "text", "1000", null },
                new[] { Policy.CentralClientIdName, main, "PatchViceCentral", "text", "38", null },
                new[] { Policy.CentralTenantName, main, "PatchViceCentral", "text", "253", null } };
            AdmxFile parsed = AdmxFile.Parse(admx.OuterXml, adml.OuterXml);
            int added = 0;
            foreach (XmlNode s in admx.SelectNodes("//p:policy/p:supportedOn[@ref='SUPPORTED_PatchVice_1_5']", n)) added++;
            T.Equal(want.Length, added, "eleven policies are new in 1.5");
            foreach (string[] f in want)
            {
                XmlNode p = admx.SelectSingleNode("//p:policy[@name='" + f[0] + "']", n);
                T.Check(p != null, "policy " + f[0]);
                if (p == null) continue;
                T.Equal("Machine", p.Attributes["class"].Value, f[0] + " class");
                T.Equal(f[1], p.Attributes["key"].Value, f[0] + " key");
                T.Equal(f[2], p.SelectSingleNode("p:parentCategory", n).Attributes["ref"].Value, f[0] + " category");
                T.Equal("SUPPORTED_PatchVice_1_5", p.SelectSingleNode("p:supportedOn", n).Attributes["ref"].Value, f[0] + " supported on");
                T.Check(Array.IndexOf(SmartSettingsReader.SmartNames, f[0]) < 0, f[0] + " does not turn local and central settings off");
                Dictionary<string, string> data = new Dictionary<string, string>();
                if (f[3] == "flag")
                {
                    T.Equal(f[0], p.Attributes["valueName"].Value, f[0] + " value name");
                    T.Equal("1", p.SelectSingleNode("p:enabledValue/p:decimal", n).Attributes["value"].Value, f[0] + " enabled");
                    T.Equal("0", p.SelectSingleNode("p:disabledValue/p:decimal", n).Attributes["value"].Value, f[0] + " disabled");
                }
                else
                {
                    XmlNode e = p.SelectSingleNode("p:elements/p:" + f[3] + "[@valueName='" + f[0] + "']", n);
                    T.Check(e != null, f[0] + " is a " + f[3]);
                    if (e == null) continue;
                    if (f[3] == "decimal")
                    {
                        T.Equal(f[4], e.Attributes["minValue"].Value, f[0] + " min");
                        T.Equal(f[5], e.Attributes["maxValue"].Value, f[0] + " max");
                        data[f[0]] = f[4];
                    }
                    else
                    {
                        T.Equal(f[4], e.Attributes["maxLength"] == null ? null : e.Attributes["maxLength"].Value, f[0] + " length");
                        data[f[0]] = "x";
                    }
                }
                // Intune: the policy can be written as an OMA-URI setting.
                IntuneOmaSetting oma = IntunePolicy.Setting(parsed.Policies[f[0]], data);
                T.Equal("./Device/Vendor/MSFT/Policy/Config/PatchVice~Policy~PatchVice~" + f[2] + "/" + f[0], oma.OmaUri, f[0] + " address");
                T.Check(oma.Value.StartsWith("<enabled/>", StringComparison.Ordinal), f[0] + " value");
            }
        }

        // The limits of the ADMX are the limits of the readers: a value at the limit is taken, one past it is not.
        public static void TestLimits15()
        {
            Func<string, object> smart = Policy.SmartSource, main = Policy.Source;
            Dictionary<string, object> v = new Dictionary<string, object>();
            Func<string, object> fake = delegate (string name) { object o; return v.TryGetValue(name, out o) ? o : null; };
            try
            {
                Policy.SmartSource = fake;
                Policy.Source = fake;
                v["ApprovalFeedMaxAgeDays"] = 365; v["SettingsFeedMaxAgeDays"] = 365;
                T.Equal(365, Policy.ApprovalFeedMaxAgeDays, "approval days max");
                T.Equal(365, Policy.SettingsFeedMaxAgeDays, "settings days max");
                v["ApprovalFeed"] = new string('a', 1000); v["SettingsFeed"] = new string('a', 1000);
                v["StatusDrop"] = new string('a', 2000); v["CentralGroup"] = new string('a', 64);
                T.Check(Policy.ApprovalFeed != null && Policy.SettingsFeed != null && Policy.StatusDrop != null && Policy.CentralGroup != null, "values at the limit are taken");
                v["ApprovalFeed"] = new string('a', 1001); v["SettingsFeed"] = new string('a', 1001);
                v["StatusDrop"] = new string('a', 2001); v["CentralGroup"] = new string('a', 65);
                T.Check(Policy.ApprovalFeed == null && Policy.SettingsFeed == null && Policy.StatusDrop == null && Policy.CentralGroup == null, "longer values are not taken");
                string folder = "/" + new string('a', 999);
                T.Equal(CentralLocationKind.Folder, CentralLocation.KindOf(folder), "store at the limit");
                T.Equal(CentralLocationKind.Invalid, CentralLocation.KindOf(folder + "a"), "store past the limit");
                T.Check(Guids.IsGuid("{00000000-0000-0000-0000-000000000000}"), "a client ID with braces is 38 characters");
                v["RequireApproval"] = 1;
                T.Check(Policy.RequireApproval, "enabled");
                v["RequireApproval"] = 0;
                T.Check(!Policy.RequireApproval, "disabled");
                v["ApprovalRings"] = "Early,Broad";
                T.Equal(2, Policy.ApprovalRings.Count, "the text the box starts with");
            }
            finally { Policy.SmartSource = smart; Policy.Source = main; }
        }

        // The help of the central settings says that any policy of the category Smart updates turns them off. That category
        // must hold exactly the names the reader looks for.
        public static void TestSmartCategoryIsTheSettingsPolicies()
        {
            string root = Root();
            if (root == null) { T.Skip("policy files not found"); return; }
            XmlDocument admx = Load(Path.Combine(root, "policy", "PatchVice.admx"));
            XmlNamespaceManager n = Nm(admx);
            List<string> names = new List<string>();
            foreach (XmlNode p in admx.SelectNodes("//p:policy[p:parentCategory/@ref='PatchViceSmart']", n)) names.Add(p.Attributes["name"].Value);
            List<string> code = new List<string>(SmartSettingsReader.SmartNames);
            names.Sort(StringComparer.Ordinal);
            code.Sort(StringComparer.Ordinal);
            T.Equal(string.Join(",", code.ToArray()), string.Join(",", names.ToArray()), "category Smart updates = the settings policies");
        }

        // Both files are well formed, every reference resolves and every element has its box.
        public static void TestEveryElementHasAControl()
        {
            string root = Root();
            if (root == null) { T.Skip("policy files not found"); return; }
            XmlDocument admx = Load(Path.Combine(root, "policy", "PatchVice.admx"));
            XmlDocument adml = Load(Path.Combine(root, "policy", "en-US", "PatchVice.adml"));
            AdmlResolves(admx, adml, "policy/");
            XmlNamespaceManager n = Nm(admx), nl = Nm(adml);
            foreach (XmlNode e in admx.SelectNodes("//p:policy/p:elements/*", n))
            {
                XmlNode p = e.ParentNode.ParentNode;
                string name = p.Attributes["name"].Value;
                XmlAttribute a = p.Attributes["presentation"];
                string id = a == null ? "" : Regex.Match(a.Value, @"\$\(presentation\.(.+)\)").Groups[1].Value;
                T.Check(adml.SelectSingleNode("//p:presentation[@id='" + id + "']/*[@refId='" + e.Attributes["id"].Value + "']", nl) != null, "a box for " + name);
            }
            HashSet<string> seen = new HashSet<string>();
            foreach (XmlNode s in adml.SelectNodes("//p:string", nl)) T.Check(seen.Add(s.Attributes["id"].Value), "one string " + s.Attributes["id"].Value);
        }

        static bool Run(string dir, string file, string args, out string output)
        {
            ProcessStartInfo psi = new ProcessStartInfo(file, args);
            psi.WorkingDirectory = dir;
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            using (Process p = Process.Start(psi))
            {
                string o = p.StandardOutput.ReadToEnd();
                string e = p.StandardError.ReadToEnd();
                p.WaitForExit();
                output = o + e;
                return p.ExitCode == 0;
            }
        }

        static string MakeWork(string root, string version)
        {
            string w = Path.Combine(Path.GetTempPath(), "pv-admx-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(w, "policy", "en-US"));
            Directory.CreateDirectory(Path.Combine(w, "src"));
            File.Copy(Path.Combine(root, "admx-pack.sh"), Path.Combine(w, "admx-pack.sh"));
            File.Copy(Path.Combine(root, "policy", "PatchVice.admx"), Path.Combine(w, "policy", "PatchVice.admx"));
            File.Copy(Path.Combine(root, "policy", "en-US", "PatchVice.adml"), Path.Combine(w, "policy", "en-US", "PatchVice.adml"));
            File.Copy(Path.Combine(root, "policy", "ADMX-README.txt"), Path.Combine(w, "policy", "ADMX-README.txt"));
            File.WriteAllText(Path.Combine(w, "src", "AssemblyInfo.cs"), "[assembly: AssemblyInformationalVersion(\"" + version + "\")]\n");
            return w;
        }

        static bool HaveTools()
        {
            if (Environment.OSVersion.Platform == PlatformID.Win32NT) return false;
            string o;
            try { return Run(Directory.GetCurrentDirectory(), "sh", "-c \"command -v zip && command -v unzip\"", out o); }
            catch (Exception) { return false; }
        }

        public static void TestPackIntuneAndGpoCopies()
        {
            string root = Root();
            if (root == null || !HaveTools()) { T.Skip("admx-pack.sh needs sh, zip and unzip"); return; }
            string w = MakeWork(root, "2.7.1");
            try
            {
                string o;
                bool ok = Run(w, "sh", "admx-pack.sh", out o);
                T.Check(ok, "admx-pack.sh runs: " + o);
                string zip = Path.Combine(w, "PatchVice-ADMX-2.7.1.zip");
                T.Check(File.Exists(zip), "the zip has the name PatchVice-ADMX-<version>.zip");
                if (!File.Exists(zip)) return;
                Dictionary<string, byte[]> files = new Dictionary<string, byte[]>();
                using (ZipArchive a = ZipFile.OpenRead(zip))
                    foreach (ZipArchiveEntry e in a.Entries)
                    {
                        if (e.FullName.EndsWith("/")) continue;
                        using (Stream s = e.Open()) using (MemoryStream m = new MemoryStream()) { s.CopyTo(m); files[e.FullName] = m.ToArray(); }
                    }
                string[] want = { "GPO/PatchVice.admx", "GPO/en-US/PatchVice.adml", "Intune/PatchVice-2.7.admx", "Intune/en-US/PatchVice-2.7.adml", "README.txt" };
                T.Equal(string.Join(",", want.OrderBy(x => x, StringComparer.Ordinal).ToArray()), string.Join(",", files.Keys.OrderBy(x => x, StringComparer.Ordinal).ToArray()), "layout of the zip");
                if (files.Count != 5) return;

                // The GPO copy is the file of policy/.
                T.Check(files["GPO/PatchVice.admx"].SequenceEqual(File.ReadAllBytes(Path.Combine(w, "policy", "PatchVice.admx"))), "GPO admx = policy admx");
                T.Check(files["GPO/en-US/PatchVice.adml"].SequenceEqual(File.ReadAllBytes(Path.Combine(w, "policy", "en-US", "PatchVice.adml"))), "GPO adml = policy adml");

                XmlDocument g = new XmlDocument(); g.LoadXml(System.Text.Encoding.UTF8.GetString(files["GPO/PatchVice.admx"]));
                XmlDocument i = new XmlDocument(); i.LoadXml(System.Text.Encoding.UTF8.GetString(files["Intune/PatchVice-2.7.admx"]));
                XmlDocument gl = new XmlDocument(); gl.LoadXml(System.Text.Encoding.UTF8.GetString(files["GPO/en-US/PatchVice.adml"]));
                XmlDocument il = new XmlDocument(); il.LoadXml(System.Text.Encoding.UTF8.GetString(files["Intune/en-US/PatchVice-2.7.adml"]));
                XmlNamespaceManager ng = Nm(g), ni = Nm(i);
                XmlNode tg = g.SelectSingleNode("//p:target", ng), ti = i.SelectSingleNode("//p:target", ni);
                T.Equal(StableName, tg.Attributes["namespace"].Value, "GPO namespace is stable");
                T.Equal("patchvice", tg.Attributes["prefix"].Value, "GPO prefix");
                T.Equal(StableName + ".v2_7", ti.Attributes["namespace"].Value, "Intune namespace has the version");
                T.Equal("patchvice27", ti.Attributes["prefix"].Value, "Intune prefix");
                T.Check(tg.Attributes["namespace"].Value != ti.Attributes["namespace"].Value, "namespaces differ");
                T.Check(!i.OuterXml.Contains("Microsoft.Policies.Windows"), "Intune file needs no other template");
                // Same policies, keys, values and limits.
                List<string> pg = PolicyKeys(g), pi = PolicyKeys(i);
                T.Check(pg.Count > 70, "many policies: " + pg.Count);
                T.Equal(string.Join("\n", pg.ToArray()), string.Join("\n", pi.ToArray()), "same policies, keys and value names");
                T.Equal(Regex.Replace(g.DocumentElement.SelectSingleNode("p:policies", ng).OuterXml, "\\s+", " "), Regex.Replace(i.DocumentElement.SelectSingleNode("p:policies", ni).OuterXml, "\\s+", " "), "policies identical");
                T.Equal(Regex.Replace(g.DocumentElement.SelectSingleNode("p:categories", ng).OuterXml, "\\s+", " "), Regex.Replace(i.DocumentElement.SelectSingleNode("p:categories", ni).OuterXml, "\\s+", " "), "categories identical");
                AdmlResolves(g, gl, "GPO");
                AdmlResolves(i, il, "Intune");
                // The root category says the version in Intune, where two versions can be imported at once.
                T.Equal("PatchVice 2.7", il.SelectSingleNode("//p:string[@id='PatchVice']", Nm(il)).InnerText, "Intune root category text");
                T.Equal("PatchVice", gl.SelectSingleNode("//p:string[@id='PatchVice']", Nm(gl)).InnerText, "GPO root category text");
                // Everything else of the ADML is the same.
                XmlNodeList sg = gl.SelectNodes("//p:string", Nm(gl)), si = il.SelectNodes("//p:string", Nm(il));
                T.Equal(sg.Count, si.Count, "same number of texts");
                // The readme is filled in.
                string readme = System.Text.Encoding.UTF8.GetString(files["README.txt"]);
                T.Check(readme.Contains("PatchVice 2.7.1") && readme.Contains("PatchVice-2.7.admx") && readme.Contains(StableName + ".v2_7"), "readme names the version, the file and the namespace");
                T.Check(!readme.Contains("@"), "no placeholder left in the readme");
                T.Check(readme.Contains("20") && readme.Contains("en-US") && readme.Contains("Central Store"), "readme: 20 files, en-US, Central Store");

                // --check passes on the zip and fails on a broken one.
                T.Check(Run(w, "sh", "admx-pack.sh --check", out o), "--check passes: " + o);
                string bad = Path.Combine(w, "bad");
                Directory.CreateDirectory(Path.Combine(bad, "GPO", "en-US")); Directory.CreateDirectory(Path.Combine(bad, "Intune", "en-US"));
                File.WriteAllBytes(Path.Combine(bad, "GPO", "PatchVice.admx"), files["GPO/PatchVice.admx"]);
                File.WriteAllBytes(Path.Combine(bad, "GPO", "en-US", "PatchVice.adml"), files["GPO/en-US/PatchVice.adml"]);
                // An Intune ADMX with the same namespace as the GPO one: refused.
                File.WriteAllBytes(Path.Combine(bad, "Intune", "PatchVice-2.7.admx"), files["GPO/PatchVice.admx"]);
                File.WriteAllBytes(Path.Combine(bad, "Intune", "en-US", "PatchVice-2.7.adml"), files["GPO/en-US/PatchVice.adml"]);
                File.WriteAllText(Path.Combine(bad, "README.txt"), "x");
                string badZip = Path.Combine(w, "bad.zip");
                T.Check(Run(bad, "zip", "-q -r " + badZip + " GPO Intune README.txt", out o), "zip of the bad package");
                T.Check(!Run(w, "sh", "admx-pack.sh --check bad.zip", out o), "--check refuses equal namespaces");
            }
            finally { try { Directory.Delete(w, true); } catch (Exception) { } }
        }

        // The version of the Intune file is the major and minor of the product version, whatever the patch.
        public static void TestPackNamesFollowTheVersion()
        {
            string root = Root();
            if (root == null || !HaveTools()) { T.Skip("admx-pack.sh needs sh, zip and unzip"); return; }
            string w = MakeWork(root, "1.12.3");
            try
            {
                string o;
                T.Check(Run(w, "sh", "admx-pack.sh", out o), "runs: " + o);
                T.Check(File.Exists(Path.Combine(w, "PatchVice-ADMX-1.12.3.zip")), "zip name");
                string a = File.ReadAllText(Path.Combine(w, "dist", "admx", "Intune", "PatchVice-1.12.admx"));
                T.Check(a.Contains("namespace=\"" + StableName + ".v1_12\"") && a.Contains("prefix=\"patchvice112\""), "namespace v1_12 and prefix patchvice112");
            }
            finally { try { Directory.Delete(w, true); } catch (Exception) { } }
        }
    }
}
