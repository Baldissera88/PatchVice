namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;

    // AppPackage to the Graph bodies, against the fixtures in tests/fixtures/publish/.
    public static class IntuneAppJsonTests
    {
        const string G1 = "11111111-1111-4111-8111-111111111111";
        const string G2 = "22222222-2222-4222-8222-222222222222";
        const string G3 = "33333333-3333-4333-8333-333333333333";
        const string Target = "3f2b8a10-5c4d-4e6f-9a7b-1c2d3e4f5a6b";

        public static void Run()
        {
            MsiApp();
            ExeApp();
            UpdateBody();
            SmallBodies();
            Assignments();
            Rules();
            Problems();
            FromGraph();
            Redaction();
            Icons();
            Architectures();
        }

        // ---------- helpers ----------

        public static string FixturePath(string name)
        {
            string[] roots = { ".", "..", Path.GetDirectoryName(typeof(IntuneAppJsonTests).Assembly.Location), Path.Combine(Path.GetDirectoryName(typeof(IntuneAppJsonTests).Assembly.Location), "..") };
            foreach (string r in roots)
            {
                string p = Path.Combine(Path.Combine(Path.Combine(Path.Combine(r, "tests"), "fixtures"), "publish"), name);
                if (File.Exists(p)) return p;
            }
            throw new FileNotFoundException("Fixture not found: " + name);
        }

        public static string Fixture(string name)
        {
            return File.ReadAllText(FixturePath(name), Encoding.UTF8);
        }

        // Keys in order, no spaces: two JSON texts that mean the same give the same text.
        public static string Canon(object v)
        {
            StringBuilder b = new StringBuilder();
            Canon(b, v);
            return b.ToString();
        }

        static void Canon(StringBuilder b, object v)
        {
            Dictionary<string, object> d = v as Dictionary<string, object>;
            List<object> l = v as List<object>;
            if (d != null)
            {
                List<string> keys = new List<string>(d.Keys);
                keys.Sort(StringComparer.Ordinal);
                b.Append('{');
                for (int i = 0; i < keys.Count; i++)
                {
                    if (i > 0) b.Append(',');
                    b.Append(JsonWriter.Quote(keys[i])).Append(':');
                    Canon(b, d[keys[i]]);
                }
                b.Append('}');
            }
            else if (l != null)
            {
                b.Append('[');
                for (int i = 0; i < l.Count; i++)
                {
                    if (i > 0) b.Append(',');
                    Canon(b, l[i]);
                }
                b.Append(']');
            }
            else b.Append(IntuneAppJson.ToJson(v));
        }

        public static string CanonText(string json)
        {
            bool complete;
            object v = Json.Parse(json, out complete);
            if (!complete) return "NOT JSON: " + json;
            return Canon(v);
        }

        static void SameJson(string fixture, string actual, string what)
        {
            string e = CanonText(Fixture(fixture));
            string a = CanonText(actual);
            if (e == a) { T.Check(true, what); return; }
            int i = 0;
            while (i < e.Length && i < a.Length && e[i] == a[i]) i++;
            T.Check(false, what + ": differs at " + i + "\n  expected ..." + e.Substring(Math.Max(0, i - 60), Math.Min(160, e.Length - Math.Max(0, i - 60))) + "\n  actual   ..." + a.Substring(Math.Max(0, i - 60), Math.Min(160, a.Length - Math.Max(0, i - 60))));
        }

        static string B64(int n, int fill)
        {
            byte[] b = new byte[n];
            for (int i = 0; i < n; i++) b[i] = (byte)((fill + i) % 256);
            return Convert.ToBase64String(b);
        }

        public static IntuneWinInfo MsiInfo()
        {
            IntuneWinInfo i = new IntuneWinInfo();
            i.PackagePath = Path.Combine(Path.GetTempPath(), "ExampleNotes.intunewin");
            i.Name = "ExampleNotes.msi";
            i.SetupFile = "ExampleNotes.msi";
            i.FileName = "IntunePackage.intunewin";
            i.UnencryptedContentSize = 48213504;
            i.EncryptedSize = 48213584;
            i.EncryptionKey = B64(32, 1);
            i.MacKey = B64(32, 2);
            i.InitializationVector = B64(16, 3);
            i.Mac = B64(32, 4);
            i.ProfileIdentifier = "ProfileVersion1";
            i.FileDigest = B64(32, 5);
            i.FileDigestAlgorithm = "SHA256";
            i.HasMsiInfo = true;
            i.MsiProductCode = "{6F1C2C3E-2D2B-4C7A-9C55-0A1B2C3D4E5F}";
            i.MsiProductVersion = "4.2.0";
            i.MsiUpgradeCode = "{0B7E2B4A-7C1D-4F0E-8A63-1D2E3F4A5B6C}";
            i.MsiExecutionContext = "System";
            i.MsiPublisher = "Example Software";
            return i;
        }

        public static AppPackage MsiPackage()
        {
            AppPackage p = new AppPackage();
            p.Name = "Example Notes";
            p.Publisher = "Example Software";
            p.Version = "4.2.0";
            p.Description = "Note taking app.";
            p.IsMsi = true;
            p.ProductCode = "{6F1C2C3E-2D2B-4C7A-9C55-0A1B2C3D4E5F}";
            p.UpgradeCode = "{0B7E2B4A-7C1D-4F0E-8A63-1D2E3F4A5B6C}";
            p.SetupFile = "ExampleNotes.msi";
            p.InstallCommand = "msiexec /i \"ExampleNotes.msi\" /qn /norestart";
            p.UninstallCommand = "msiexec /x {6F1C2C3E-2D2B-4C7A-9C55-0A1B2C3D4E5F} /qn /norestart";
            p.Detection.Add(AppRule.MsiCode("{6F1C2C3E-2D2B-4C7A-9C55-0A1B2C3D4E5F}"));
            return p;
        }

        public static IntuneWinInfo ExeInfo()
        {
            IntuneWinInfo i = MsiInfo();
            i.PackagePath = Path.Combine(Path.GetTempPath(), "DemoViewerSetup.intunewin");
            i.Name = "DemoViewerSetup.exe";
            i.SetupFile = "DemoViewerSetup.exe";
            i.HasMsiInfo = false;
            i.MsiProductCode = i.MsiProductVersion = i.MsiUpgradeCode = i.MsiExecutionContext = i.MsiPublisher = null;
            return i;
        }

        public static AppPackage ExePackage()
        {
            AppPackage p = new AppPackage();
            p.Name = "Demo Viewer";
            p.Publisher = "Example Software";
            p.Version = "2.1.0";
            p.Description = "";
            p.Developer = "Example Software";
            p.Owner = "IT Packaging";
            p.Notes = "Pilot build";
            p.InformationUrl = "https://example.com/demo";
            p.PrivacyUrl = "  ";
            p.SetupFile = "DemoViewerSetup.exe";
            p.InstallCommand = "DemoViewerSetup.exe /VERYSILENT /NORESTART";
            p.UninstallCommand = "\"C:\\Program Files\\Demo Viewer\\unins000.exe\" /VERYSILENT /NORESTART";
            p.Context = InstallContext.User;
            p.Restart = RestartBehavior.Suppress;
            p.MaxRunMinutes = 30;
            p.AllowAvailableUninstall = false;
            p.ReturnCodes = new List<ReturnCode>();
            p.ReturnCodes.Add(new ReturnCode(0, ReturnCodeKind.Success));
            p.ReturnCodes.Add(new ReturnCode(5, ReturnCodeKind.Failed));
            p.ReturnCodes.Add(new ReturnCode(1641, ReturnCodeKind.HardReboot));
            p.ReturnCodes.Add(new ReturnCode(3010, ReturnCodeKind.SoftReboot));
            p.ReturnCodes.Add(new ReturnCode(1618, ReturnCodeKind.Retry));
            p.Architectures = "arm64,x64";
            p.MinimumWindows = "v10_21H1";

            AppRule file = new AppRule();
            file.Kind = RuleKind.File;
            file.Path = "C:\\Program Files\\Demo Viewer";
            file.FileOrFolder = "viewer.exe";
            file.FileCheck = FileCheck.Version;
            file.Op = CompareOp.GreaterThanOrEqual;
            file.Value = "2.1.0";
            p.Detection.Add(file);

            AppRule reg = new AppRule();
            reg.Kind = RuleKind.Registry;
            reg.KeyPath = "HKEY_LOCAL_MACHINE\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\Demo Viewer_is1";
            reg.ValueName = "DisplayVersion";
            reg.RegistryCheck = RegistryCheck.Version;
            reg.Op = CompareOp.GreaterThanOrEqual;
            reg.Value = "2.1.0";
            reg.Check32On64 = true;
            p.Detection.Add(reg);

            AppRule key = new AppRule();
            key.Kind = RuleKind.Registry;
            key.KeyPath = "HKEY_LOCAL_MACHINE\\SOFTWARE\\Example Software\\Demo Viewer";
            key.RegistryCheck = RegistryCheck.Exists;
            p.Detection.Add(key);

            AppRule script = new AppRule();
            script.Kind = RuleKind.Script;
            script.ScriptText = "$p = 'C:\\Program Files\\Demo Viewer\\viewer.exe'\nif (Test-Path $p) { Write-Output 'Found' }\n";
            script.RunAs32Bit = true;
            p.Detection.Add(script);

            AppRule reqScript = new AppRule();
            reqScript.Kind = RuleKind.Script;
            reqScript.DisplayName = "Has a licence file";
            reqScript.ScriptText = "Test-Path 'C:\\ProgramData\\Example Software\\licence.dat'\n";
            reqScript.EnforceSignatureCheck = true;
            reqScript.RunAsUser = true;
            reqScript.Output = ScriptOutput.Boolean;
            reqScript.Op = CompareOp.Equal;
            reqScript.Value = "true";
            p.Requirements.Add(reqScript);

            AppRule reqReg = new AppRule();
            reqReg.Kind = RuleKind.Registry;
            reqReg.KeyPath = "HKEY_LOCAL_MACHINE\\SOFTWARE\\Example Software\\Licence";
            reqReg.ValueName = "Seats";
            reqReg.RegistryCheck = RegistryCheck.Integer;
            reqReg.Op = CompareOp.GreaterThan;
            reqReg.Value = "0";
            p.Requirements.Add(reqReg);

            AppRule reqFile = new AppRule();
            reqFile.Kind = RuleKind.File;
            reqFile.Path = "C:\\Windows\\System32";
            reqFile.FileOrFolder = "drivers";
            reqFile.FileCheck = FileCheck.Exists;
            p.Requirements.Add(reqFile);
            return p;
        }

        // ---------- tests ----------

        static void MsiApp()
        {
            SameJson("msi-app.json", IntuneAppJson.ForCreate(MsiPackage(), MsiInfo()), "MSI app body");
            string stale = IntuneAppJson.ForCreate(MsiPackage(), ExeInfo());
            T.Check(!stale.Contains("6F1C2C3E-2D2B-4C7A-9C55-0A1B2C3D4E5F\",\"productVersion") && stale.Contains("\"msiInformation\":null"), "an EXE package never gets msiInformation, even when the form still holds an MSI product code");
            // The MSI facts come from Detection.xml when the package has none.
            AppPackage p = MsiPackage();
            p.ProductCode = null;
            p.UpgradeCode = null;
            p.Version = "4.2.0";
            SameJson("msi-app.json", IntuneAppJson.ForCreate(p, MsiInfo()), "MSI app body with the codes from Detection.xml");
            // A per-user and a dual-purpose package.
            IntuneWinInfo user = MsiInfo();
            user.MsiExecutionContext = "User";
            T.Check(IntuneAppJson.ForCreate(MsiPackage(), user).Contains("\"packageType\":\"perUser\""), "MSI context User is perUser");
            user.MsiExecutionContext = "Any";
            T.Check(IntuneAppJson.ForCreate(MsiPackage(), user).Contains("\"packageType\":\"dualPurpose\""), "MSI context Any is dualPurpose");
            // A bare GUID gets braces and capitals.
            AppPackage bare = MsiPackage();
            bare.Detection[0].ProductCode = "6f1c2c3e-2d2b-4c7a-9c55-0a1b2c3d4e5f";
            T.Check(IntuneAppJson.ForCreate(bare, MsiInfo()).Contains("\"productCode\":\"{6F1C2C3E-2D2B-4C7A-9C55-0A1B2C3D4E5F}\",\"productVersionOperator\""), "a product code in a rule gets braces");
            // A product version check.
            AppPackage ver = MsiPackage();
            ver.Detection[0].Op = CompareOp.GreaterThanOrEqual;
            ver.Detection[0].Value = "4.2.0";
            string body = IntuneAppJson.ForCreate(ver, MsiInfo());
            T.Check(body.Contains("\"productVersionOperator\":\"greaterThanOrEqual\",\"productVersion\":\"4.2.0\""), "product version check");
            T.Check(!IntuneAppJson.ForCreate(MsiPackage(), MsiInfo()).Contains("largeIcon"), "no icon, no largeIcon");
        }

        static void ExeApp()
        {
            AppPackage p = ExePackage();
            p.IconPath = FixturePath("icon.png");
            SameJson("exe-app.json", IntuneAppJson.ForCreate(p, ExeInfo()), "EXE app body with registry, file and script rules, requirements, return codes and icon");
            p.IconPath = null;
            string body = IntuneAppJson.ForCreate(p, ExeInfo());
            T.Check(body.Contains("\"msiInformation\":null") && !body.Contains("largeIcon"), "an EXE app has msiInformation null");
            // The Notes marker of the scripts page is not sent.
            p.Notes = "include-folder";
            T.Check(IntuneAppJson.ForCreate(p, ExeInfo()).Contains("\"notes\":\"Made with PatchVice\""), "the include-folder marker is not sent as notes");
            p.Notes = null;
            T.Check(IntuneAppJson.ForCreate(p, ExeInfo()).Contains("\"notes\":\"Made with PatchVice\""), "empty notes get the default");
            // The body is compact JSON that parses completely.
            bool complete;
            object parsed = Json.Parse(body, out complete);
            T.Check(complete && parsed is Dictionary<string, object> && body.IndexOf('\n') < 0, "the body is compact and valid");
            // A rule with a product code cannot be a requirement.
            AppPackage bad = MsiPackage();
            bad.Requirements.Add(AppRule.MsiCode("{6F1C2C3E-2D2B-4C7A-9C55-0A1B2C3D4E5F}"));
            bool threw = false;
            try { IntuneAppJson.ForCreate(bad, MsiInfo()); } catch (ArgumentException) { threw = true; }
            T.Check(threw, "an MSI product code requirement is refused");
        }

        static void UpdateBody()
        {
            AppPackage p = ExePackage();
            SameJson("update-app.json", IntuneAppJson.ForUpdate(p, ExeInfo(), "2"), "update body: no largeIcon, with committedContentVersion");
            p.IconPath = FixturePath("icon.png");
            string body = IntuneAppJson.ForUpdate(p, ExeInfo(), "2");
            T.Check(body.Contains("\"largeIcon\"") && body.EndsWith("\"committedContentVersion\":\"2\"}"), "a new logo goes with the update");
            T.Equal("{\"@odata.type\":\"#microsoft.graph.win32LobApp\",\"committedContentVersion\":\"1\"}", IntuneAppJson.CommittedContentVersion("1"), "committedContentVersion patch");
        }

        static void SmallBodies()
        {
            SameJson("content-file.json", IntuneAppJson.ContentFile(MsiInfo()), "file entry");
            SameJson("commit.json", IntuneAppJson.Commit(MsiInfo()), "commit body equals the values of Detection.xml");
            SameJson("supersede.json", IntuneAppJson.Supersede(Target, "replace"), "supersede body, replace");
            T.Check(IntuneAppJson.Supersede(Target, "anything").Contains("\"supersedenceType\":\"update\""), "any other supersedence type is update");
            T.Equal("/beta/deviceAppManagement/mobileApps/abc/microsoft.graph.win32LobApp/contentVersions/1/files/f1", IntuneAppJson.FileUrl("abc", "1", "f1"), "file address");
            T.Equal("https://intune.microsoft.com/#view/Microsoft_Intune_Apps/SettingsMenu/~/0/appId/" + Target, IntuneApps.OpenInIntuneUrl(Target), "Open in Intune address");
        }

        static void Assignments()
        {
            List<AppAssignment> added = new List<AppAssignment>();
            AppAssignment a = new AppAssignment();
            a.Intent = AssignmentIntent.Uninstall;
            a.GroupId = G1.ToUpperInvariant();
            a.Notifications = "showReboot";
            added.Add(a);
            AppAssignment all = new AppAssignment();
            all.Target = AssignmentTarget.AllDevices;
            added.Add(all);
            AppAssignment ex = new AppAssignment();
            ex.GroupId = G3;
            ex.Exclude = true;
            added.Add(ex);

            Dictionary<string, object> existing = Json.Parse(Fixture("assignments-existing.json")) as Dictionary<string, object>;
            List<Dictionary<string, object>> old = new List<Dictionary<string, object>>();
            foreach (object o in (List<object>)existing["value"]) old.Add((Dictionary<string, object>)o);
            SameJson("assign-merged.json", IntuneAppJson.Assign(added, old), "assign merges the old assignments with the new ones");

            string fresh = IntuneAppJson.Assign(added, null);
            T.Check(CanonText(fresh).Contains("exclusionGroupAssignmentTarget") && !fresh.Contains("\"id\""), "assign without old ones");
            T.Equal("{\"mobileAppAssignments\":[]}", IntuneAppJson.Assign(null, null), "assign with nothing");
        }

        static void Rules()
        {
            AppRule r = new AppRule();
            r.Kind = RuleKind.File;
            r.Path = "C:\\Dir";
            r.FileOrFolder = "a.txt";
            r.FileCheck = FileCheck.ModifiedDate;
            r.Op = CompareOp.LessThan;
            r.Value = "2026-12-01T00:00:00Z";
            string j = IntuneAppJson.RuleJson(r, false);
            T.Check(j.Contains("\"operationType\":\"modifiedDate\"") && j.Contains("\"operator\":\"lessThan\"") && j.Contains("\"comparisonValue\":\"2026-12-01T00:00:00Z\""), "file date rule: " + j);
            r.FileCheck = FileCheck.DoesNotExist;
            j = IntuneAppJson.RuleJson(r, true);
            T.Check(j.Contains("\"ruleType\":\"requirement\"") && j.Contains("\"operationType\":\"doesNotExist\"") && j.Contains("\"operator\":\"notConfigured\"") && j.Contains("\"comparisonValue\":null"), "a does-not-exist rule has no operator or value: " + j);
            r.FileCheck = FileCheck.SizeInMB;
            r.Op = CompareOp.NotEqual;
            r.Value = "5";
            T.Check(IntuneAppJson.RuleJson(r, false).Contains("\"operationType\":\"sizeInMB\"") && IntuneAppJson.RuleJson(r, false).Contains("\"operator\":\"notEqual\""), "file size rule");
            r.FileCheck = FileCheck.CreatedDate;
            T.Check(IntuneAppJson.RuleJson(r, false).Contains("\"operationType\":\"createdDate\""), "file created rule");

            AppRule reg = new AppRule();
            reg.Kind = RuleKind.Registry;
            reg.KeyPath = "HKEY_LOCAL_MACHINE\\SOFTWARE\\X";
            reg.ValueName = "Name";
            reg.RegistryCheck = RegistryCheck.String;
            reg.Op = CompareOp.Equal;
            reg.Value = "abc";
            j = IntuneAppJson.RuleJson(reg, false);
            T.Check(j.Contains("\"operationType\":\"string\"") && j.Contains("\"operator\":\"equal\"") && j.Contains("\"comparisonValue\":\"abc\""), "registry string rule");
            reg.RegistryCheck = RegistryCheck.DoesNotExist;
            T.Check(IntuneAppJson.RuleJson(reg, false).Contains("\"operationType\":\"doesNotExist\""), "registry does-not-exist rule");

            AppRule s = new AppRule();
            s.Kind = RuleKind.Script;
            s.ScriptText = "ü\u00e9 日本";
            string sj = IntuneAppJson.RuleJson(s, false);
            string b64 = Convert.ToBase64String(new UTF8Encoding(false).GetBytes("ü\u00e9 日本"));
            T.Check(sj.Contains("\"scriptContent\":\"" + b64 + "\""), "the script is Base64 of UTF-8 without a byte order mark");
            s.Output = ScriptOutput.DateTime;
            s.Op = CompareOp.GreaterThan;
            s.Value = "2026-01-01T00:00:00Z";
            T.Check(IntuneAppJson.RuleJson(s, true).Contains("\"operationType\":\"dateTime\""), "requirement script output dateTime");
            foreach (ScriptOutput o in new ScriptOutput[] { ScriptOutput.String, ScriptOutput.Integer, ScriptOutput.Float, ScriptOutput.Version })
            {
                s.Output = o;
                string expected = o.ToString().Substring(0, 1).ToLowerInvariant() + o.ToString().Substring(1);
                T.Check(IntuneAppJson.RuleJson(s, true).Contains("\"operationType\":\"" + expected + "\""), "requirement script output " + expected);
            }
        }

        static void Problems()
        {
            T.Equal(0, IntuneAppJson.Problems(MsiPackage(), MsiInfo()).Count, "a complete MSI package has no problems");
            T.Equal(0, IntuneAppJson.Problems(ExePackage(), ExeInfo()).Count, "a complete EXE package has no problems");
            AppPackage p = new AppPackage();
            List<string> l = IntuneAppJson.Problems(p, null);
            T.Check(l.Count >= 6, "an empty package lists what is missing: " + l.Count);
            p = ExePackage();
            p.Detection.Clear();
            T.Check(IntuneAppJson.Problems(p, ExeInfo()).Contains("Add at least one detection rule."), "no detection rule");
            p = ExePackage();
            p.Detection[0].Value = "";
            T.Check(IntuneAppJson.Problems(p, ExeInfo()).Count == 1, "a file version rule without a value");
            p = ExePackage();
            p.Detection[1].KeyPath = "SOFTWARE\\X";
            T.Check(IntuneAppJson.Problems(p, ExeInfo()).Count == 1, "a registry key without a hive");
            p = ExePackage();
            p.Requirements[0].Output = ScriptOutput.None;
            T.Check(IntuneAppJson.Problems(p, ExeInfo()).Count == 1, "a requirement script without an output type");
            p = ExePackage();
            p.Detection.Add(AppRule.MsiCode("not a guid"));
            T.Check(IntuneAppJson.Problems(p, ExeInfo()).Count == 1, "a bad product code");
            p = ExePackage();
            p.ReturnCodes.Add(new ReturnCode(5, ReturnCodeKind.Retry));
            T.Check(IntuneAppJson.Problems(p, ExeInfo()).Count == 1, "a return code twice");
        }

        static void FromGraph()
        {
            Dictionary<string, object> app = Json.Parse(Fixture("graph-app.json")) as Dictionary<string, object>;
            AppPackage p = IntuneAppJson.FromApp(app);
            T.Equal(Target, p.IntuneAppId, "id");
            T.Check(p.Name == "Demo Viewer" && p.Publisher == "Example Software" && p.Version == "2.1.0" && p.Owner == "IT Packaging" && p.InformationUrl == "https://example.com/demo", "identity");
            T.Check(p.Context == InstallContext.User && p.Restart == RestartBehavior.Suppress && p.MaxRunMinutes == 30 && !p.AllowAvailableUninstall, "install behavior");
            T.Check(p.Architectures == "x64,arm64" && p.MinimumWindows == "v10_21H1", "architectures and minimum Windows");
            T.Check(p.ReturnCodes.Count == 5 && p.ReturnCodes[1].Code == 5 && p.ReturnCodes[1].Kind == ReturnCodeKind.Failed, "return codes");
            T.Check(p.Detection.Count == 4 && p.Requirements.Count == 3, "rules: " + p.Detection.Count + " detection, " + p.Requirements.Count + " requirement");
            T.Check(p.Detection[3].Kind == RuleKind.Script && p.Detection[3].ScriptText.Contains("Test-Path") && p.Detection[3].RunAs32Bit, "a script rule is decoded");
            T.Check(p.Requirements[0].Output == ScriptOutput.Boolean && p.Requirements[0].RunAsUser && p.Requirements[0].EnforceSignatureCheck && p.Requirements[0].DisplayName == "Has a licence file", "a requirement script");
            T.Check(p.Requirements[2].FileCheck == FileCheck.Exists && p.Requirements[1].RegistryCheck == RegistryCheck.Integer && p.Requirements[1].Op == CompareOp.GreaterThan, "other requirement rules");
            T.Check(!p.IsMsi, "not an MSI app");

            // Back to Graph: the same body as the fixture, without the logo.
            Dictionary<string, object> expected = Json.Parse(Fixture("update-app.json")) as Dictionary<string, object>;
            expected.Remove("committedContentVersion");
            T.Equal(Canon(expected), CanonText(IntuneAppJson.ForCreate(p, ExeInfo())), "an app read from Graph and sent back is the same body");

            AppPackage empty = IntuneAppJson.FromApp(null);
            T.Check(empty != null && empty.Detection.Count == 0, "no app gives an empty package");
            Dictionary<string, object> msi = Json.Parse(Fixture("msi-app.json")) as Dictionary<string, object>;
            AppPackage m = IntuneAppJson.FromApp(msi);
            T.Check(m.IsMsi && m.ProductCode == "{6F1C2C3E-2D2B-4C7A-9C55-0A1B2C3D4E5F}" && m.Detection.Count == 1 && m.Detection[0].Kind == RuleKind.MsiProductCode, "an MSI app");
            T.Equal("v10_1607", m.MinimumWindows, "minimum Windows 1607");
            bool requirement;
            T.Check(IntuneAppJson.ParseRule(Json.Parse("{\"@odata.type\":\"#microsoft.graph.somethingNew\"}") as Dictionary<string, object>, out requirement) == null, "an unknown rule type is skipped");
        }

        static void Redaction()
        {
            string r = IntuneAppJson.Redact(IntuneAppJson.ForCreate(ExePackage(), ExeInfo()));
            T.Check(r.IndexOf("scriptContent\":\"<removed>\"", StringComparison.Ordinal) > 0 && !r.Contains("RGVtbw"), "scriptContent is cut out");
            AppPackage p = ExePackage();
            p.IconPath = FixturePath("icon.png");
            string withIcon = IntuneAppJson.ForCreate(p, ExeInfo());
            string red = IntuneAppJson.Redact(withIcon);
            T.Check(withIcon.Length > red.Length + 50 && red.Contains("\"largeIcon\":\"<removed>\""), "the logo is cut out");
            string c = IntuneAppJson.Redact(IntuneAppJson.Commit(MsiInfo()));
            T.Check(!c.Contains(B64(32, 1)) && !c.Contains(B64(32, 2)) && !c.Contains(B64(16, 3)) && !c.Contains(B64(32, 4)) && !c.Contains(B64(32, 5)), "keys, MAC and digest are cut out");
            T.Check(c.Contains("ProfileVersion1") && c.Contains("SHA256"), "the rest stays");
            bool complete;
            Json.Parse(c, out complete);
            T.Check(complete, "the redacted text is still JSON");
        }

        static void Icons()
        {
            byte[] png = IntuneAppJson.IconPng(FixturePath("icon.png"));
            T.Check(png.Length > 8 && png[1] == 0x50 && png[2] == 0x4E, "a PNG goes as it is");
            T.Equal(File.ReadAllBytes(FixturePath("icon.png")).Length, png.Length, "a PNG is not changed");
            bool threw = false;
            try { IntuneAppJson.IconPng(FixturePath("not-a-picture.png")); } catch (InvalidDataException) { threw = true; }
            T.Check(threw, "a .png that is not a PNG is refused");
            threw = false;
            try { IntuneAppJson.IconPng(Path.Combine(Path.GetTempPath(), "missing-" + Guid.NewGuid().ToString("N") + ".png")); } catch (FileNotFoundException) { threw = true; }
            T.Check(threw, "a missing logo file");

            string ico = null;
            foreach (string c in new string[] { "PatchVice.ico", Path.Combine("..", "PatchVice.ico") })
                if (File.Exists(c)) { ico = c; break; }
            if (ico == null) { T.Skip("icon test: PatchVice.ico not found"); return; }
            try
            {
                byte[] fromIco = IntuneAppJson.IconPng(ico);
                T.Check(fromIco.Length > 8 && fromIco[0] == 0x89 && fromIco[1] == 0x50, "an .ico gives a PNG");
                using (System.Drawing.Image img = System.Drawing.Image.FromStream(new MemoryStream(fromIco)))
                    T.Check(img.Width <= 256 && img.Height <= 256 && img.Width >= 16, "the picture from the .ico is at most 256 x 256: " + img.Width);
            }
            catch (Exception ex)
            {
                if (ex is TypeInitializationException || ex is DllNotFoundException || ex is EntryPointNotFoundException || ex is System.Reflection.TargetInvocationException || ex is NotSupportedException) T.Skip("icon test: System.Drawing is not usable here (" + ex.GetType().Name + ")");
                else throw;
            }
        }

        static void Architectures()
        {
            T.Equal("x64,x86", string.Join(",", IntuneAppJson.ArchitectureList("").ToArray()), "default architectures");
            T.Equal("x64,x86", string.Join(",", IntuneAppJson.ArchitectureList("x86, X64, x64").ToArray()), "architectures are ordered and unique");
            T.Equal("x64,arm64", string.Join(",", IntuneAppJson.ArchitectureList("arm64;x64").ToArray()), "arm64 last");
            AppPackage p = MsiPackage();
            p.Architectures = "x86";
            T.Check(IntuneAppJson.ForCreate(p, MsiInfo()).Contains("\"applicableArchitectures\":\"x86\"") && !IntuneAppJson.ForCreate(p, MsiInfo()).Contains("allowedArchitectures"), "x86 only");
            p.Architectures = "arm64";
            T.Check(IntuneAppJson.ForCreate(p, MsiInfo()).Contains("\"applicableArchitectures\":\"none\",\"allowedArchitectures\":\"arm64\""), "arm64 uses allowedArchitectures");
            T.Equal("1607", IntuneAppJson.WindowsRelease(null), "default release");
            T.Equal("2H20", IntuneAppJson.WindowsRelease("v10_2H20"), "2H20");
            T.Equal("Windows11_23H2", IntuneAppJson.WindowsRelease("Windows11_23H2"), "a name that is not v10_ stays");
            T.Check(Array.IndexOf(IntuneAppJson.WindowsReleases, "22H2") >= 0 && Array.IndexOf(IntuneAppJson.WindowsReleases, "Windows11_23H2") >= 0, "the list has Windows 10 22H2 and Windows 11 23H2");
            T.Equal("Windows 10 1607", IntuneAppJson.ReleaseLabel("1607"), "label of a Windows 10 release");
            T.Equal("Windows 11 23H2", IntuneAppJson.ReleaseLabel("Windows11_23H2"), "label of a Windows 11 release");
            T.Equal("v10_22H2", IntuneAppJson.MinimumFromRelease("22H2"), "a Windows 10 release gets v10_");
            T.Equal("Windows11_23H2", IntuneAppJson.MinimumFromRelease("Windows11_23H2"), "a Windows 11 release stays");
            foreach (string rel in IntuneAppJson.WindowsReleases)
                T.Equal(rel, IntuneAppJson.WindowsRelease(IntuneAppJson.MinimumFromRelease(rel)), "round trip of release " + rel);
        }
    }
}
