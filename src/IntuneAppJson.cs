namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Imaging;
    using System.Globalization;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Text;
    using System.Text.RegularExpressions;

    // The JSON of the Intune win32LobApp: AppPackage to the bodies Graph takes, and an app that Graph gives back to AppPackage.
    // The URLs of every call are here too, so the version of Graph is one constant.
    public static class IntuneAppJson
    {
        // The version of Graph the Intune admin center uses.
        public const string Base = "/beta";
        public const string AppType = "#microsoft.graph.win32LobApp";

        // The list for the Minimum Windows choice, as Graph writes it.
        public static readonly string[] WindowsReleases = { "1607", "1703", "1709", "1803", "1809", "1903", "1909", "2004", "2H20", "21H1", "21H2", "22H2", "Windows11_21H2", "Windows11_22H2", "Windows11_23H2", "Windows11_24H2" };

        // The text of one release in the Minimum Windows choice: "1607" gives "Windows 10 1607", "Windows11_23H2" gives "Windows 11 23H2".
        public static string ReleaseLabel(string release)
        {
            string r = (release ?? "").Trim();
            if (r.StartsWith("Windows11_", StringComparison.OrdinalIgnoreCase)) return "Windows 11 " + r.Substring(10);
            return "Windows 10 " + r;
        }

        // The AppPackage.MinimumWindows text of a release from the list: "1607" gives "v10_1607", a Windows 11 name stays as it is.
        public static string MinimumFromRelease(string release)
        {
            string r = (release ?? "").Trim();
            if (r.Length == 0) return "v10_1607";
            if (r.StartsWith("Windows11_", StringComparison.OrdinalIgnoreCase)) return r;
            return "v10_" + r;
        }

        // The text in Notes when nothing else was typed.
        public const string DefaultNotes = "Made with PatchVice";

        const int MaxIconSide = 256;
        const long MaxIconBytes = 4 * 1024 * 1024;

        static readonly Regex RxRedact = new Regex("\"(scriptContent|encryptionKey|macKey|initializationVector|mac|fileDigest)\"\\s*:\\s*\"[^\"]*\"", RegexOptions.Compiled);
        static readonly Regex RxRedactIcon = new Regex("\"largeIcon\"\\s*:\\s*\\{[^}]*\\}", RegexOptions.Compiled);

        // ---------- addresses ----------

        public static string AppsUrl { get { return Base + "/deviceAppManagement/mobileApps"; } }

        public static string AppUrl(string appId)
        {
            return AppsUrl + "/" + Uri.EscapeDataString(appId);
        }

        public static string ContentVersionsUrl(string appId)
        {
            return AppUrl(appId) + "/microsoft.graph.win32LobApp/contentVersions";
        }

        public static string FilesUrl(string appId, string contentVersion)
        {
            return ContentVersionsUrl(appId) + "/" + Uri.EscapeDataString(contentVersion) + "/files";
        }

        public static string FileUrl(string appId, string contentVersion, string fileId)
        {
            return FilesUrl(appId, contentVersion) + "/" + Uri.EscapeDataString(fileId);
        }

        // ---------- bodies ----------

        // POST {mobileApps}: the whole app, with its logo.
        public static string ForCreate(AppPackage p, IntuneWinInfo info)
        {
            return WriteApp(p, info, true, null);
        }

        // PATCH {app}: the same body, and committedContentVersion. The logo goes only when the package names a logo file.
        public static string ForUpdate(AppPackage p, IntuneWinInfo info, string committedContentVersion)
        {
            return WriteApp(p, info, !string.IsNullOrEmpty(p.IconPath), committedContentVersion);
        }

        // PATCH {app} after the upload of a new app: only the content version.
        public static string CommittedContentVersion(string contentVersion)
        {
            JsonWriter w = new JsonWriter(true);
            w.Begin(null).Str("@odata.type", AppType).Str("committedContentVersion", contentVersion).End();
            return w.ToString();
        }

        // POST {files}: the entry for the encrypted file.
        public static string ContentFile(IntuneWinInfo info)
        {
            JsonWriter w = new JsonWriter(true);
            w.Begin(null);
            w.Str("@odata.type", "#microsoft.graph.mobileAppContentFile");
            w.Str("name", string.IsNullOrEmpty(info.FileName) ? "IntunePackage.intunewin" : info.FileName);
            w.Num("size", info.UnencryptedContentSize);
            w.Num("sizeEncrypted", info.EncryptedSize);
            w.Null("manifest");
            w.Bool("isDependency", false);
            w.End();
            return w.ToString();
        }

        // POST {file}/commit: the encryption data of Detection.xml, as it is.
        public static string Commit(IntuneWinInfo info)
        {
            JsonWriter w = new JsonWriter(true);
            w.Begin(null).Begin("fileEncryptionInfo");
            w.Str("@odata.type", "#microsoft.graph.fileEncryptionInfo");
            w.Str("encryptionKey", info.EncryptionKey);
            w.Str("macKey", info.MacKey);
            w.Str("initializationVector", info.InitializationVector);
            w.Str("mac", info.Mac);
            w.Str("profileIdentifier", info.ProfileIdentifier);
            w.Str("fileDigest", info.FileDigest);
            w.Str("fileDigestAlgorithm", info.FileDigestAlgorithm);
            w.End().End();
            return w.ToString();
        }

        // POST {app}/updateRelationships on the new app. supersedenceType: update or replace.
        public static string Supersede(string targetAppId, string supersedenceType)
        {
            string t = string.Equals(supersedenceType, "replace", StringComparison.OrdinalIgnoreCase) ? "replace" : "update";
            JsonWriter w = new JsonWriter(true);
            w.Begin(null).BeginArray("relationships").Begin(null);
            w.Str("@odata.type", "#microsoft.graph.mobileAppSupersedence");
            w.Str("supersedenceType", t);
            w.Str("targetId", targetAppId);
            w.End().End().End();
            return w.ToString();
        }

        // POST {app}/assign replaces every assignment of the app, so the old ones (as Graph gave them) go with the new ones.
        // A new assignment replaces an old one for the same target.
        public static string Assign(IList<AppAssignment> added, IList<Dictionary<string, object>> existing)
        {
            List<string> items = new List<string>();
            List<string> keys = new List<string>();
            if (added != null)
            {
                foreach (AppAssignment a in added)
                {
                    keys.Add(TargetKey(a));
                }
            }
            if (existing != null)
            {
                foreach (Dictionary<string, object> e in existing)
                {
                    if (e == null) continue;
                    Dictionary<string, object> target = Json.Get(e, "target") as Dictionary<string, object>;
                    string key = TargetKey(target);
                    if (keys.Contains(key)) continue;
                    StringBuilder b = new StringBuilder("{");
                    b.Append("\"@odata.type\":\"#microsoft.graph.mobileAppAssignment\",");
                    b.Append("\"intent\":").Append(ToJson(Json.Get(e, "intent"))).Append(',');
                    b.Append("\"target\":").Append(ToJson(target)).Append(',');
                    b.Append("\"settings\":").Append(ToJson(Json.Get(e, "settings")));
                    b.Append('}');
                    items.Add(b.ToString());
                }
            }
            if (added != null)
            {
                foreach (AppAssignment a in added) items.Add(AssignmentJson(a));
            }
            return "{\"mobileAppAssignments\":[" + string.Join(",", items.ToArray()) + "]}";
        }

        static string AssignmentJson(AppAssignment a)
        {
            bool exclusion = a.Target == AssignmentTarget.Group && a.Exclude;
            JsonWriter w = new JsonWriter(true);
            w.Begin(null);
            w.Str("@odata.type", "#microsoft.graph.mobileAppAssignment");
            w.Str("intent", Intent(a.Intent));
            w.Begin("target");
            switch (a.Target)
            {
                case AssignmentTarget.AllDevices:
                    w.Str("@odata.type", "#microsoft.graph.allDevicesAssignmentTarget");
                    break;
                case AssignmentTarget.AllUsers:
                    w.Str("@odata.type", "#microsoft.graph.allLicensedUsersAssignmentTarget");
                    break;
                default:
                    w.Str("@odata.type", exclusion ? "#microsoft.graph.exclusionGroupAssignmentTarget" : "#microsoft.graph.groupAssignmentTarget");
                    w.Str("groupId", a.GroupId);
                    break;
            }
            w.End();
            if (exclusion) w.Null("settings");
            else
            {
                w.Begin("settings");
                w.Str("@odata.type", "#microsoft.graph.win32LobAppAssignmentSettings");
                w.Str("notifications", string.IsNullOrEmpty(a.Notifications) ? "showAll" : a.Notifications);
                w.Str("deliveryOptimizationPriority", "notConfigured");
                w.Null("installTimeSettings");
                w.Null("restartSettings");
                w.End();
            }
            w.End();
            return w.ToString();
        }

        static string TargetKey(AppAssignment a)
        {
            switch (a.Target)
            {
                case AssignmentTarget.AllDevices: return "alldevicesassignmenttarget";
                case AssignmentTarget.AllUsers: return "alllicensedusersassignmenttarget";
            }
            return (a.Exclude ? "exclusiongroupassignmenttarget" : "groupassignmenttarget") + "|" + (Guids.Clean(a.GroupId) ?? "");
        }

        static string TargetKey(Dictionary<string, object> target)
        {
            if (target == null) return "?";
            string type = (Json.Text(Json.Get(target, "@odata.type")) ?? "").Replace("#microsoft.graph.", "").Replace("microsoft.graph.", "").ToLowerInvariant();
            if (type == "alldevicesassignmenttarget" || type == "alllicensedusersassignmenttarget") return type;
            return type + "|" + (Guids.Clean(Json.Text(Json.Get(target, "groupId"))) ?? "");
        }

        // The body with scriptContent, the logo and the encryption keys cut out, for the Activity log.
        public static string Redact(string json)
        {
            if (string.IsNullOrEmpty(json)) return json;
            string t = RxRedactIcon.Replace(json, "\"largeIcon\":\"<removed>\"");
            return RxRedact.Replace(t, "\"$1\":\"<removed>\"");
        }

        // ---------- the app ----------

        static string WriteApp(AppPackage p, IntuneWinInfo info, bool withIcon, string committedContentVersion)
        {
            if (p == null) throw new ArgumentNullException("p");
            if (info == null) throw new ArgumentNullException("info");
            JsonWriter w = new JsonWriter(true);
            w.Begin(null);
            w.Str("@odata.type", AppType);
            w.Str("displayName", p.Name);
            w.Str("description", p.Description ?? "");
            w.Str("publisher", p.Publisher);
            w.Str("displayVersion", p.Version ?? "");
            w.Str("developer", p.Developer ?? "");
            w.Str("owner", p.Owner ?? "");
            w.Str("notes", NotesFor(p));
            w.Str("informationUrl", NullIfEmpty(p.InformationUrl));
            w.Str("privacyInformationUrl", NullIfEmpty(p.PrivacyUrl));
            w.Bool("isFeatured", false);
            string file = string.IsNullOrEmpty(info.PackagePath) ? null : Path.GetFileName(info.PackagePath);
            w.Str("fileName", file ?? info.FileName);
            w.Str("setupFilePath", info.SetupFile);
            w.Str("installCommandLine", p.InstallCommand);
            w.Str("uninstallCommandLine", p.UninstallCommand);
            WriteArchitectures(w, p.Architectures);
            w.Str("minimumSupportedWindowsRelease", WindowsRelease(p.MinimumWindows));
            w.Bool("allowAvailableUninstall", p.AllowAvailableUninstall);

            w.Begin("installExperience");
            w.Str("@odata.type", "#microsoft.graph.win32LobAppInstallExperience");
            w.Str("runAsAccount", p.Context == InstallContext.User ? "user" : "system");
            w.Str("deviceRestartBehavior", Restart(p.Restart));
            w.Num("maxRunTimeInMinutes", p.MaxRunMinutes > 0 ? p.MaxRunMinutes : 60);
            w.End();

            w.BeginArray("returnCodes");
            List<ReturnCode> codes = p.ReturnCodes != null && p.ReturnCodes.Count > 0 ? p.ReturnCodes : AppPackage.StandardReturnCodes();
            foreach (ReturnCode c in codes)
            {
                w.Begin(null);
                w.Str("@odata.type", "#microsoft.graph.win32LobAppReturnCode");
                w.Num("returnCode", (long)c.Code);
                w.Str("type", ReturnKind(c.Kind));
                w.End();
            }
            w.End();

            w.BeginArray("rules");
            foreach (AppRule r in p.Detection) WriteRule(w, r, false);
            foreach (AppRule r in p.Requirements) WriteRule(w, r, true);
            w.End();

            // The file decides: a package that holds no MSI has no MSI facts, whatever an earlier package left in the form.
            if (p.IsMsi && info != null && info.HasMsiInfo)
            {
                w.Begin("msiInformation");
                w.Str("@odata.type", "#microsoft.graph.win32LobAppMsiInformation");
                w.Str("productCode", Braced(NullIfEmpty(p.ProductCode) ?? info.MsiProductCode));
                w.Str("productVersion", NullIfEmpty(info.MsiProductVersion) ?? p.Version);
                w.Str("upgradeCode", Braced(NullIfEmpty(p.UpgradeCode) ?? info.MsiUpgradeCode));
                w.Bool("requiresReboot", info.MsiRequiresReboot);
                w.Str("packageType", PackageType(info.MsiExecutionContext));
                w.Str("productName", p.Name);
                w.Str("publisher", NullIfEmpty(info.MsiPublisher) ?? p.Publisher);
                w.End();
            }
            else w.Null("msiInformation");

            if (withIcon && !string.IsNullOrEmpty(p.IconPath))
            {
                byte[] png = IconPng(p.IconPath);
                w.Begin("largeIcon");
                w.Str("@odata.type", "#microsoft.graph.mimeContent");
                w.Str("type", "image/png");
                w.Str("value", Convert.ToBase64String(png));
                w.End();
            }
            if (committedContentVersion != null) w.Str("committedContentVersion", committedContentVersion);
            w.End();
            return w.ToString();
        }

        static string NotesFor(AppPackage p)
        {
            // The scripts page marks a package with this text. It is not for Intune.
            if (string.IsNullOrEmpty(p.Notes) || p.Notes == "include-folder") return DefaultNotes;
            return p.Notes;
        }

        static void WriteArchitectures(JsonWriter w, string architectures)
        {
            List<string> a = ArchitectureList(architectures);
            string joined = string.Join(",", a.ToArray());
            // arm64 is only known to allowedArchitectures. Setting it makes applicableArchitectures none.
            if (a.Contains("arm64"))
            {
                w.Str("applicableArchitectures", "none");
                w.Str("allowedArchitectures", joined);
            }
            else w.Str("applicableArchitectures", joined);
        }

        // x64, x86, arm64 in that order, without doubles. Empty text gives x64 and x86.
        public static List<string> ArchitectureList(string architectures)
        {
            bool x64 = false, x86 = false, arm64 = false;
            foreach (string part in (architectures ?? "").Split(new char[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string t = part.Trim().ToLowerInvariant();
                if (t == "x64") x64 = true;
                else if (t == "x86") x86 = true;
                else if (t == "arm64") arm64 = true;
            }
            if (!x64 && !x86 && !arm64) { x64 = true; x86 = true; }
            List<string> l = new List<string>();
            if (x64) l.Add("x64");
            if (x86) l.Add("x86");
            if (arm64) l.Add("arm64");
            return l;
        }

        // "v10_1607" gives "1607". Anything that is not a v10_ name stays as it is. Empty gives 1607.
        public static string WindowsRelease(string minimumWindows)
        {
            string t = (minimumWindows ?? "").Trim();
            if (t.Length == 0) return "1607";
            if (t.StartsWith("v10_", StringComparison.OrdinalIgnoreCase)) return t.Substring(4);
            return t;
        }

        static string NullIfEmpty(string s)
        {
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }

        // A product or upgrade code with braces and capitals, or the text as it is when it is not a GUID.
        public static string Braced(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return null;
            string c = Guids.Clean(code);
            return c == null ? code.Trim() : "{" + c.ToUpperInvariant() + "}";
        }

        static string PackageType(string context)
        {
            if (string.Equals(context, "System", StringComparison.OrdinalIgnoreCase)) return "perMachine";
            if (string.Equals(context, "User", StringComparison.OrdinalIgnoreCase)) return "perUser";
            if (string.Equals(context, "Any", StringComparison.OrdinalIgnoreCase)) return "dualPurpose";
            return "dualPurpose";
        }

        // ---------- rules ----------

        static void WriteRule(JsonWriter w, AppRule r, bool requirement)
        {
            string ruleType = requirement ? "requirement" : "detection";
            w.Begin(null);
            switch (r.Kind)
            {
                case RuleKind.MsiProductCode:
                    if (requirement) throw new ArgumentException("An MSI product code rule can only be a detection rule.");
                    w.Str("@odata.type", "#microsoft.graph.win32LobAppProductCodeRule");
                    w.Str("ruleType", ruleType);
                    w.Str("productCode", Braced(r.ProductCode));
                    w.Str("productVersionOperator", r.Op == CompareOp.NotConfigured ? "notConfigured" : Op(r.Op));
                    w.Str("productVersion", r.Op == CompareOp.NotConfigured ? null : r.Value);
                    break;
                case RuleKind.File:
                    {
                        bool none = r.FileCheck == FileCheck.Exists || r.FileCheck == FileCheck.DoesNotExist;
                        w.Str("@odata.type", "#microsoft.graph.win32LobAppFileSystemRule");
                        w.Str("ruleType", ruleType);
                        w.Str("path", r.Path);
                        w.Str("fileOrFolderName", r.FileOrFolder);
                        w.Bool("check32BitOn64System", r.Check32On64);
                        w.Str("operationType", FileOp(r.FileCheck));
                        w.Str("operator", none ? "notConfigured" : Op(r.Op));
                        w.Str("comparisonValue", none ? null : r.Value);
                        break;
                    }
                case RuleKind.Registry:
                    {
                        bool none = r.RegistryCheck == RegistryCheck.Exists || r.RegistryCheck == RegistryCheck.DoesNotExist;
                        w.Str("@odata.type", "#microsoft.graph.win32LobAppRegistryRule");
                        w.Str("ruleType", ruleType);
                        w.Bool("check32BitOn64System", r.Check32On64);
                        w.Str("keyPath", r.KeyPath);
                        w.Str("valueName", NullIfEmpty(r.ValueName));
                        w.Str("operationType", RegistryOp(r.RegistryCheck));
                        w.Str("operator", none ? "notConfigured" : Op(r.Op));
                        w.Str("comparisonValue", none ? null : r.Value);
                        break;
                    }
                default:
                    {
                        w.Str("@odata.type", "#microsoft.graph.win32LobAppPowerShellScriptRule");
                        w.Str("ruleType", ruleType);
                        w.Str("displayName", requirement ? NullIfEmpty(r.DisplayName) : null);
                        w.Bool("enforceSignatureCheck", r.EnforceSignatureCheck);
                        w.Bool("runAs32Bit", r.RunAs32Bit);
                        w.Str("runAsAccount", requirement ? (r.RunAsUser ? "user" : "system") : null);
                        w.Str("scriptContent", Convert.ToBase64String(new UTF8Encoding(false).GetBytes(r.ScriptText ?? "")));
                        if (requirement)
                        {
                            w.Str("operationType", ScriptOp(r.Output));
                            w.Str("operator", Op(r.Op));
                            w.Str("comparisonValue", r.Value);
                        }
                        else
                        {
                            w.Str("operationType", "notConfigured");
                            w.Str("operator", "notConfigured");
                            w.Null("comparisonValue");
                        }
                        break;
                    }
            }
            w.End();
        }

        // The rule as Graph's JSON, for tests and the page.
        public static string RuleJson(AppRule r, bool requirement)
        {
            JsonWriter w = new JsonWriter(true);
            WriteRule(w, r, requirement);
            return w.ToString();
        }

        public static string Op(CompareOp op)
        {
            switch (op)
            {
                case CompareOp.Equal: return "equal";
                case CompareOp.NotEqual: return "notEqual";
                case CompareOp.GreaterThan: return "greaterThan";
                case CompareOp.GreaterThanOrEqual: return "greaterThanOrEqual";
                case CompareOp.LessThan: return "lessThan";
                case CompareOp.LessThanOrEqual: return "lessThanOrEqual";
            }
            return "notConfigured";
        }

        static string FileOp(FileCheck c)
        {
            switch (c)
            {
                case FileCheck.DoesNotExist: return "doesNotExist";
                case FileCheck.Version: return "version";
                case FileCheck.SizeInMB: return "sizeInMB";
                case FileCheck.ModifiedDate: return "modifiedDate";
                case FileCheck.CreatedDate: return "createdDate";
            }
            return "exists";
        }

        static string RegistryOp(RegistryCheck c)
        {
            switch (c)
            {
                case RegistryCheck.DoesNotExist: return "doesNotExist";
                case RegistryCheck.String: return "string";
                case RegistryCheck.Integer: return "integer";
                case RegistryCheck.Version: return "version";
            }
            return "exists";
        }

        static string ScriptOp(ScriptOutput o)
        {
            switch (o)
            {
                case ScriptOutput.String: return "string";
                case ScriptOutput.DateTime: return "dateTime";
                case ScriptOutput.Integer: return "integer";
                case ScriptOutput.Float: return "float";
                case ScriptOutput.Version: return "version";
                case ScriptOutput.Boolean: return "boolean";
            }
            return "notConfigured";
        }

        static string Restart(RestartBehavior b)
        {
            switch (b)
            {
                case RestartBehavior.Allow: return "allow";
                case RestartBehavior.Suppress: return "suppress";
                case RestartBehavior.Force: return "force";
            }
            return "basedOnReturnCode";
        }

        static string ReturnKind(ReturnCodeKind k)
        {
            switch (k)
            {
                case ReturnCodeKind.SoftReboot: return "softReboot";
                case ReturnCodeKind.HardReboot: return "hardReboot";
                case ReturnCodeKind.Retry: return "retry";
                case ReturnCodeKind.Failed: return "failed";
            }
            return "success";
        }

        static string Intent(AssignmentIntent i)
        {
            switch (i)
            {
                case AssignmentIntent.Available: return "available";
                case AssignmentIntent.Uninstall: return "uninstall";
            }
            return "required";
        }

        // ---------- checks ----------

        // What is missing or cannot be sent to Intune, in plain sentences. Empty when the package can be published.
        public static List<string> Problems(AppPackage p, IntuneWinInfo info)
        {
            List<string> l = new List<string>();
            if (p == null) { l.Add("There is no app to publish."); return l; }
            if (info == null) l.Add("Choose a .intunewin package.");
            if (string.IsNullOrWhiteSpace(p.Name)) l.Add("Enter a name.");
            if (string.IsNullOrWhiteSpace(p.Publisher)) l.Add("Enter a publisher.");
            if (string.IsNullOrWhiteSpace(p.InstallCommand)) l.Add("Enter the install command.");
            if (string.IsNullOrWhiteSpace(p.UninstallCommand)) l.Add("Enter the uninstall command.");
            if (p.Detection == null || p.Detection.Count == 0) l.Add("Add at least one detection rule.");
            if (p.Detection != null)
                for (int i = 0; i < p.Detection.Count; i++) RuleProblems(p.Detection[i], false, "Detection rule " + (i + 1), l);
            if (p.Requirements != null)
                for (int i = 0; i < p.Requirements.Count; i++) RuleProblems(p.Requirements[i], true, "Requirement rule " + (i + 1), l);
            if (p.ReturnCodes != null)
            {
                List<int> seen = new List<int>();
                foreach (ReturnCode c in p.ReturnCodes)
                {
                    if (seen.Contains(c.Code)) { l.Add("The return code " + c.Code.ToString(CultureInfo.InvariantCulture) + " is in the list twice."); break; }
                    seen.Add(c.Code);
                }
            }
            return l;
        }

        static void RuleProblems(AppRule r, bool requirement, string name, List<string> l)
        {
            switch (r.Kind)
            {
                case RuleKind.MsiProductCode:
                    if (requirement) l.Add(name + ": a product code rule can only be a detection rule.");
                    else if (!Guids.IsGuid(r.ProductCode)) l.Add(name + ": the product code is not a GUID.");
                    else if (r.Op != CompareOp.NotConfigured && string.IsNullOrWhiteSpace(r.Value)) l.Add(name + ": enter the product version.");
                    break;
                case RuleKind.File:
                    if (string.IsNullOrWhiteSpace(r.Path) || string.IsNullOrWhiteSpace(r.FileOrFolder)) l.Add(name + ": enter the path and the file or folder name.");
                    else if (r.FileCheck != FileCheck.Exists && r.FileCheck != FileCheck.DoesNotExist && (r.Op == CompareOp.NotConfigured || string.IsNullOrWhiteSpace(r.Value)))
                        l.Add(name + ": choose how to compare and enter the value.");
                    break;
                case RuleKind.Registry:
                    if (string.IsNullOrWhiteSpace(r.KeyPath) || !r.KeyPath.TrimStart().StartsWith("HKEY_", StringComparison.OrdinalIgnoreCase))
                        l.Add(name + ": the key path has to start with HKEY_LOCAL_MACHINE or another hive name.");
                    else if (r.RegistryCheck != RegistryCheck.Exists && r.RegistryCheck != RegistryCheck.DoesNotExist)
                    {
                        if (string.IsNullOrWhiteSpace(r.ValueName)) l.Add(name + ": enter the value name.");
                        else if (r.Op == CompareOp.NotConfigured || string.IsNullOrWhiteSpace(r.Value)) l.Add(name + ": choose how to compare and enter the value.");
                    }
                    break;
                default:
                    if (string.IsNullOrWhiteSpace(r.ScriptText)) l.Add(name + ": the script is empty.");
                    else if (requirement)
                    {
                        if (r.Output == ScriptOutput.None) l.Add(name + ": choose the type of the script output.");
                        else if (r.Op == CompareOp.NotConfigured || string.IsNullOrWhiteSpace(r.Value)) l.Add(name + ": choose how to compare and enter the value.");
                        if (string.IsNullOrWhiteSpace(r.DisplayName)) l.Add(name + ": enter a name for the script.");
                    }
                    break;
            }
        }

        // ---------- from Graph ----------

        // An app that Graph gave back, as an AppPackage (for Update an app). The files and the logo are not part of it.
        public static AppPackage FromApp(Dictionary<string, object> app)
        {
            AppPackage p = new AppPackage();
            if (app == null) return p;
            p.IntuneAppId = Json.Text(Json.Get(app, "id"));
            p.Name = Json.Text(Json.Get(app, "displayName"));
            p.Publisher = Json.Text(Json.Get(app, "publisher"));
            p.Version = Json.Text(Json.Get(app, "displayVersion"));
            p.Description = Json.Text(Json.Get(app, "description"));
            p.Notes = Json.Text(Json.Get(app, "notes"));
            p.InformationUrl = Json.Text(Json.Get(app, "informationUrl"));
            p.PrivacyUrl = Json.Text(Json.Get(app, "privacyInformationUrl"));
            p.Developer = Json.Text(Json.Get(app, "developer"));
            p.Owner = Json.Text(Json.Get(app, "owner"));
            p.SetupFile = Json.Text(Json.Get(app, "setupFilePath"));
            p.InstallCommand = Json.Text(Json.Get(app, "installCommandLine"));
            p.UninstallCommand = Json.Text(Json.Get(app, "uninstallCommandLine"));
            object allow = Json.Get(app, "allowAvailableUninstall");
            if (allow is bool) p.AllowAvailableUninstall = (bool)allow;

            string allowed = Json.Text(Json.Get(app, "allowedArchitectures"));
            string applicable = Json.Text(Json.Get(app, "applicableArchitectures"));
            string arch = !string.IsNullOrEmpty(allowed) && allowed != "none" && allowed != "null" ? allowed : applicable;
            if (!string.IsNullOrEmpty(arch) && arch != "none") p.Architectures = string.Join(",", ArchitectureList(arch).ToArray());

            string rel = Json.Text(Json.Get(app, "minimumSupportedWindowsRelease"));
            if (!string.IsNullOrEmpty(rel))
            {
                bool listed = false;
                foreach (string r in WindowsReleases) if (r == rel) listed = true;
                p.MinimumWindows = listed ? MinimumFromRelease(rel) : rel;
            }

            Dictionary<string, object> ex = Json.Get(app, "installExperience") as Dictionary<string, object>;
            if (ex != null)
            {
                p.Context = string.Equals(Json.Text(Json.Get(ex, "runAsAccount")), "user", StringComparison.OrdinalIgnoreCase) ? InstallContext.User : InstallContext.System;
                string rb = Json.Text(Json.Get(ex, "deviceRestartBehavior"));
                if (string.Equals(rb, "allow", StringComparison.OrdinalIgnoreCase)) p.Restart = RestartBehavior.Allow;
                else if (string.Equals(rb, "suppress", StringComparison.OrdinalIgnoreCase)) p.Restart = RestartBehavior.Suppress;
                else if (string.Equals(rb, "force", StringComparison.OrdinalIgnoreCase)) p.Restart = RestartBehavior.Force;
                else p.Restart = RestartBehavior.BasedOnReturnCode;
                long? mins = Json.Long(Json.Get(ex, "maxRunTimeInMinutes"));
                if (mins.HasValue && mins.Value > 0 && mins.Value < 10000) p.MaxRunMinutes = (int)mins.Value;
            }

            List<object> codes = Json.Get(app, "returnCodes") as List<object>;
            if (codes != null)
            {
                p.ReturnCodes = new List<ReturnCode>();
                foreach (object o in codes)
                {
                    Dictionary<string, object> c = o as Dictionary<string, object>;
                    long? n = c == null ? null : Json.Long(Json.Get(c, "returnCode"));
                    if (!n.HasValue) continue;
                    p.ReturnCodes.Add(new ReturnCode((int)n.Value, ParseKind(Json.Text(Json.Get(c, "type")))));
                }
            }

            p.Detection = new List<AppRule>();
            p.Requirements = new List<AppRule>();
            List<object> rules = Json.Get(app, "rules") as List<object>;
            if (rules != null)
            {
                foreach (object o in rules)
                {
                    bool requirement;
                    AppRule r = ParseRule(o as Dictionary<string, object>, out requirement);
                    if (r == null) continue;
                    if (requirement) p.Requirements.Add(r); else p.Detection.Add(r);
                }
            }

            Dictionary<string, object> msi = Json.Get(app, "msiInformation") as Dictionary<string, object>;
            if (msi != null)
            {
                p.IsMsi = true;
                p.ProductCode = Json.Text(Json.Get(msi, "productCode"));
                p.UpgradeCode = Json.Text(Json.Get(msi, "upgradeCode"));
            }
            return p;
        }

        static ReturnCodeKind ParseKind(string t)
        {
            if (string.Equals(t, "softReboot", StringComparison.OrdinalIgnoreCase)) return ReturnCodeKind.SoftReboot;
            if (string.Equals(t, "hardReboot", StringComparison.OrdinalIgnoreCase)) return ReturnCodeKind.HardReboot;
            if (string.Equals(t, "retry", StringComparison.OrdinalIgnoreCase)) return ReturnCodeKind.Retry;
            if (string.Equals(t, "failed", StringComparison.OrdinalIgnoreCase)) return ReturnCodeKind.Failed;
            return ReturnCodeKind.Success;
        }

        static CompareOp ParseOp(string t)
        {
            foreach (CompareOp op in Enum.GetValues(typeof(CompareOp)))
                if (string.Equals(Op(op), t, StringComparison.OrdinalIgnoreCase)) return op;
            return CompareOp.NotConfigured;
        }

        // One rule of Graph as an AppRule. Null for a rule type PatchVice does not know.
        public static AppRule ParseRule(Dictionary<string, object> d, out bool requirement)
        {
            requirement = false;
            if (d == null) return null;
            string type = (Json.Text(Json.Get(d, "@odata.type")) ?? "").Replace("#microsoft.graph.", "").Replace("microsoft.graph.", "");
            requirement = string.Equals(Json.Text(Json.Get(d, "ruleType")), "requirement", StringComparison.OrdinalIgnoreCase);
            AppRule r = new AppRule();
            string op = Json.Text(Json.Get(d, "operationType"));
            r.Op = ParseOp(Json.Text(Json.Get(d, "operator")));
            r.Value = Json.Text(Json.Get(d, "comparisonValue"));
            if (type == "win32LobAppProductCodeRule")
            {
                r.Kind = RuleKind.MsiProductCode;
                r.ProductCode = Json.Text(Json.Get(d, "productCode"));
                r.Op = ParseOp(Json.Text(Json.Get(d, "productVersionOperator")));
                r.Value = Json.Text(Json.Get(d, "productVersion"));
                return r;
            }
            if (type == "win32LobAppFileSystemRule")
            {
                r.Kind = RuleKind.File;
                r.Path = Json.Text(Json.Get(d, "path"));
                r.FileOrFolder = Json.Text(Json.Get(d, "fileOrFolderName"));
                r.Check32On64 = Json.Get(d, "check32BitOn64System") is bool && (bool)Json.Get(d, "check32BitOn64System");
                r.FileCheck = FileCheck.Exists;
                foreach (FileCheck c in Enum.GetValues(typeof(FileCheck)))
                    if (string.Equals(FileOp(c), op, StringComparison.OrdinalIgnoreCase)) r.FileCheck = c;
                return r;
            }
            if (type == "win32LobAppRegistryRule")
            {
                r.Kind = RuleKind.Registry;
                r.KeyPath = Json.Text(Json.Get(d, "keyPath"));
                r.ValueName = Json.Text(Json.Get(d, "valueName"));
                r.Check32On64 = Json.Get(d, "check32BitOn64System") is bool && (bool)Json.Get(d, "check32BitOn64System");
                r.RegistryCheck = RegistryCheck.Exists;
                foreach (RegistryCheck c in Enum.GetValues(typeof(RegistryCheck)))
                    if (string.Equals(RegistryOp(c), op, StringComparison.OrdinalIgnoreCase)) r.RegistryCheck = c;
                return r;
            }
            if (type == "win32LobAppPowerShellScriptRule")
            {
                r.Kind = RuleKind.Script;
                r.DisplayName = Json.Text(Json.Get(d, "displayName"));
                r.EnforceSignatureCheck = Json.Get(d, "enforceSignatureCheck") is bool && (bool)Json.Get(d, "enforceSignatureCheck");
                r.RunAs32Bit = Json.Get(d, "runAs32Bit") is bool && (bool)Json.Get(d, "runAs32Bit");
                r.RunAsUser = string.Equals(Json.Text(Json.Get(d, "runAsAccount")), "user", StringComparison.OrdinalIgnoreCase);
                string content = Json.Text(Json.Get(d, "scriptContent"));
                try
                {
                    string text = content == null ? "" : Encoding.UTF8.GetString(Convert.FromBase64String(content));
                    r.ScriptText = text.Length > 0 && text[0] == '﻿' ? text.Substring(1) : text;
                }
                catch (FormatException) { r.ScriptText = ""; }
                r.Output = ScriptOutput.None;
                foreach (ScriptOutput o in Enum.GetValues(typeof(ScriptOutput)))
                    if (o != ScriptOutput.None && string.Equals(ScriptOp(o), op, StringComparison.OrdinalIgnoreCase)) r.Output = o;
                if (!requirement) { r.Op = CompareOp.NotConfigured; r.Value = null; }
                return r;
            }
            return null;
        }

        // ---------- small JSON writer for values Graph gave us ----------

        // Writes a parsed value (Dictionary, List, string, long, double, bool, null) back as compact JSON.
        public static string ToJson(object v)
        {
            StringBuilder b = new StringBuilder();
            Write(b, v, 0);
            return b.ToString();
        }

        static void Write(StringBuilder b, object v, int depth)
        {
            if (depth > 32) { b.Append("null"); return; }
            Dictionary<string, object> d = v as Dictionary<string, object>;
            List<object> l = v as List<object>;
            string s = v as string;
            if (v == null) b.Append("null");
            else if (s != null) b.Append(JsonWriter.Quote(s));
            else if (v is bool) b.Append((bool)v ? "true" : "false");
            else if (v is long) b.Append(((long)v).ToString(CultureInfo.InvariantCulture));
            else if (v is double) b.Append(((double)v).ToString("R", CultureInfo.InvariantCulture));
            else if (d != null)
            {
                b.Append('{');
                bool first = true;
                foreach (KeyValuePair<string, object> kv in d)
                {
                    if (!first) b.Append(',');
                    first = false;
                    b.Append(JsonWriter.Quote(kv.Key)).Append(':');
                    Write(b, kv.Value, depth + 1);
                }
                b.Append('}');
            }
            else if (l != null)
            {
                b.Append('[');
                for (int i = 0; i < l.Count; i++)
                {
                    if (i > 0) b.Append(',');
                    Write(b, l[i], depth + 1);
                }
                b.Append(']');
            }
            else b.Append(JsonWriter.Quote(Convert.ToString(v, CultureInfo.InvariantCulture)));
        }

        // ---------- the logo ----------

        // The logo as a PNG of at most 256 x 256: a .png as it is; an .ico, an .exe or another picture through System.Drawing.
        public static byte[] IconPng(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) throw new FileNotFoundException("The logo file was not found.", path);
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".png")
            {
                FileInfo fi = new FileInfo(path);
                if (fi.Length > MaxIconBytes) throw new InvalidDataException("The logo file is larger than 4 MB. Choose a smaller picture.");
                byte[] png = File.ReadAllBytes(path);
                if (!IsPng(png)) throw new InvalidDataException("The logo file is not a PNG picture.");
                return png;
            }
            if (ext == ".ico") return IcoToPng(path);
            if (ext == ".exe" || ext == ".dll") return ExeIconToPng(path);
            using (Image img = Image.FromFile(path))
                return ToPng(img);
        }

        static bool IsPng(byte[] b)
        {
            return b != null && b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47;
        }

        static byte[] IcoToPng(string path)
        {
            List<IcoFile.IconImage> images = IcoFile.ReadIco(path);
            IcoFile.IconImage best = null;
            foreach (IcoFile.IconImage i in images)
            {
                int w = i.Width == 0 ? 256 : i.Width;
                if (w > MaxIconSide) continue;
                int bw = best == null ? -1 : (best.Width == 0 ? 256 : best.Width);
                if (w > bw || (w == bw && i.BitCount > best.BitCount)) best = i;
            }
            if (best == null) throw new InvalidDataException("The .ico file has no image of 256 x 256 or smaller.");
            if (IsPng(best.Data)) return best.Data;
            // A DIB image: a one-image .ico, drawn by System.Drawing.
            MemoryStream ico = new MemoryStream();
            BinaryWriter bw2 = new BinaryWriter(ico);
            bw2.Write((ushort)0);
            bw2.Write((ushort)1);
            bw2.Write((ushort)1);
            bw2.Write(best.Width);
            bw2.Write(best.Height);
            bw2.Write(best.Colors);
            bw2.Write((byte)0);
            bw2.Write(best.Planes);
            bw2.Write(best.BitCount);
            bw2.Write(best.Data.Length);
            bw2.Write(22);
            bw2.Write(best.Data);
            bw2.Flush();
            ico.Position = 0;
            using (Icon icon = new Icon(ico))
            using (Bitmap bmp = icon.ToBitmap())
                return ToPng(bmp);
        }

        static byte[] ExeIconToPng(string path)
        {
            if (Environment.OSVersion.Platform == PlatformID.Win32NT)
            {
                int[] sizes = { 256, 128, 64, 48, 32 };
                foreach (int s in sizes)
                {
                    IntPtr[] handles = new IntPtr[1];
                    int[] ids = new int[1];
                    uint n;
                    try { n = PrivateExtractIcons(path, 0, s, s, handles, ids, 1, 0); }
                    catch (Exception) { break; }
                    if (n == 0 || n == 0xFFFFFFFF || handles[0] == IntPtr.Zero) continue;
                    try
                    {
                        using (Icon icon = Icon.FromHandle(handles[0]))
                        using (Bitmap bmp = icon.ToBitmap())
                            return ToPng(bmp);
                    }
                    finally { DestroyIcon(handles[0]); }
                }
            }
            using (Icon assoc = Icon.ExtractAssociatedIcon(path))
            {
                if (assoc == null) throw new InvalidDataException("The file has no icon.");
                using (Bitmap bmp = assoc.ToBitmap())
                    return ToPng(bmp);
            }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern uint PrivateExtractIcons(string file, int index, int cx, int cy, IntPtr[] icons, int[] ids, uint count, uint flags);

        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr handle);

        static byte[] ToPng(Image img)
        {
            int w = img.Width, h = img.Height;
            Image use = img;
            Bitmap scaled = null;
            try
            {
                if (w > MaxIconSide || h > MaxIconSide)
                {
                    double f = (double)MaxIconSide / Math.Max(w, h);
                    int nw = Math.Max(1, (int)Math.Round(w * f)), nh = Math.Max(1, (int)Math.Round(h * f));
                    scaled = new Bitmap(nw, nh, PixelFormat.Format32bppArgb);
                    using (Graphics g = Graphics.FromImage(scaled))
                    {
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.DrawImage(img, 0, 0, nw, nh);
                    }
                    use = scaled;
                }
                using (MemoryStream ms = new MemoryStream())
                {
                    use.Save(ms, ImageFormat.Png);
                    return ms.ToArray();
                }
            }
            finally { if (scaled != null) scaled.Dispose(); }
        }
    }
}
