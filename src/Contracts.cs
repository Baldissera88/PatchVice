using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;

// The shared contracts of PatchVice: what the pages, the shell and the engines agree on.

namespace PatchVice
{
    // ---------------------------------------------------------------------------------------------------------------
    // Pages
    // ---------------------------------------------------------------------------------------------------------------

    // The id of every page. The sidebar order and the class names are in Ui.Registry.cs.
    public static class PageIds
    {
        public const string Home = "home";
        public const string Updates = "updates";
        public const string Drivers = "drivers";
        public const string BiosSettings = "biossettings";
        public const string Compare = "compare";                 // 1.4: PatchVice against the vendor tools, and switching
        public const string Software = "software";
        public const string Smart = "smart";
        public const string History = "history";
        public const string Fleet = "fleet";
        public const string Central = "central";                 // 1.5 (I): the central store
        public const string Remote = "remote";                   // 1.5 (C): another PC over the network
        public const string Packages = "packages";
        public const string Settings = "settings";

        public static readonly string[] All =
        {
            Home, Updates, Smart, Compare, Drivers, BiosSettings, Software, History, Fleet, Central, Remote, Packages, Settings   // 1.5: Central, Remote
        };
    }

    // The groups of the sidebar, in order.
    public static class PageGroups
    {
        public const string Start = "Start";
        public const string Updates = "This PC";
        public const string Admin = "Administrators";
        public const string Bottom = "";
    }

    // What a page asks another page to do with a handoff.
    public static class HandoffActions
    {
        public const string Open = "open";                       // open Path (or Paths) on the page
        public const string Prefill = "prefill";                 // fill the page from Package
        public const string Scan = "scan";                       // Updates: scan this PC now
        public const string PublishNew = "publish-new";          // Packages: create a new Win32 app from Package
        public const string PublishUpdate = "publish-update";    // Packages: new content and settings for Package.IntuneAppId
        public const string PublishSupersede = "publish-supersede"; // Packages: new app that supersedes Package.IntuneAppId
    }

    // What one page hands to another through IAppHost.Go.
    public sealed class Handoff
    {
        public string Action = HandoffActions.Open;
        public string Path;
        public string[] Paths;
        public AppPackage Package;
        // The page id the handoff came from, so the target can offer a way back.
        public string From;

        public static Handoff ForPath(string path)
        {
            Handoff h = new Handoff();
            h.Path = path;
            return h;
        }

        public static Handoff ForPaths(string action, string[] paths)
        {
            Handoff h = new Handoff();
            h.Action = action;
            h.Paths = paths;
            if (paths != null && paths.Length > 0) h.Path = paths[0];
            return h;
        }

        public static Handoff ForPackage(string action, AppPackage package)
        {
            Handoff h = new Handoff();
            h.Action = action;
            h.Package = package;
            return h;
        }
    }

    // What the Home page asks of the window that hosts it. MainForm implements it. Get it with "Host as IHomeHost" (null in a test).
    public interface IHomeHost
    {
        // A line about an update that is out or an upgrade that just happened, or null.
        string NoticeText { get; }
        // The button of the notice: "Install", "Release page" or "What's new".
        string NoticeAction { get; }
        void NoticeClicked();
        // Opens a recent entry on its page.
        void OpenRecent(RecentItem item);
        // True when the window shows made-up data for a screenshot.
        bool ShotData { get; }
    }

    // One line of the command palette offered by a page while it is shown.
    public sealed class PageCommand
    {
        public string Title = "", Detail = "", Keywords = "", Shortcut;
        public bool Enabled = true;
        public Action Run;

        public PageCommand() { }

        public PageCommand(string title, string detail, Action run)
        {
            Title = title;
            Detail = detail;
            Run = run;
        }
    }

    // What the main window gives every page. MainForm (WP1) implements it.
    public interface IAppHost
    {
        IWin32Window Owner { get; }
        string ActivePageId { get; }
        // A screenshot run (--shot): pages show made-up data and read nothing from this PC or the network.
        bool IsShot { get; }

        // A line in the Activity panel. Safe from any thread.
        void Log(string text);
        // The busy text in the status strip, or null when done. UI thread only.
        void SetBusy(string text);
        // A short note in the top bar that goes away by itself. Safe from any thread.
        void Note(string text);
        // Shows a page and hands it something. False when the page is not there or is turned off by policy.
        bool Go(string pageId, Handoff handoff);
        void AddRecent(string path, string pageId);
    }

    // Implemented by the main window next to IAppHost: the busy text with a progress percentage and a Cancel button.
    // ToolPage.Run uses it for a job with progress. Added in F1b.
    public interface IBusyDisplay
    {
        // percent 0-100, or -1 when the length is not known. cancel: null hides the Cancel button. text null: done.
        void SetBusy(string text, int percent, Action cancel);
    }

    // A background job started with ToolPage.Run. Safe from the worker thread.
    public interface IJob
    {
        CancellationToken Cancel { get; }
        void Log(string text);
        // percent 0-100, or -1 when the length is not known.
        void Progress(int percent, string text);
    }

    // A block of the Settings page that a feature package provides. Listed by class name in SettingsRegistry (Ui.Registry.cs).
    // The class needs a public parameterless constructor.
    public interface ISettingsSection
    {
        string Id { get; }
        string Title { get; }
        string Summary { get; }
        // Words the Settings search and the command palette match.
        string Keywords { get; }
        // Dock=Top control, styled by the Settings page with UiStyle.Apply.
        Control Create(IAppHost host);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Settings, policies and usage counters
    // ---------------------------------------------------------------------------------------------------------------

    // Value names under HKCU\Software\PatchVice. Read and write them with Settings (Settings.cs).
    public static class PrefKeys
    {
        public const string Theme = "Theme";
        public const string SidebarFolded = "SidebarFolded";
        public const string StartPage = "StartPage";
        public const string WelcomeSeen = "WelcomeSeen";
        public const string Recent = "Recent";
        public const string ActivityOpen = "ActivityOpen";
        public const string UpdateCheck = "UpdateCheck";
        public const string LastVersion = "LastVersion";
        public const string LastPage = "LastPage";
        public const string OutputFolder = "OutputFolder";
        public const string DownloadFolder = "DownloadFolder";
        // Intune sign-in
        public const string GraphClientId = "GraphClientId";
        public const string GraphTenant = "GraphTenant";
        public const string SignInMethod = "SignInMethod";
        public const string StaySignedIn = "StaySignedIn";
        public const string LookUpGroups = "LookUpGroups";
        public const string PublishAssignByDefault = "PublishAssignByDefault";
        public const string LogVicePath = "LogVicePath";
    }

    // Value names under HKLM\SOFTWARE\Policies\PatchVice (policy/PatchVice.admx). Read them with Policy (Settings.cs).
    public static class PolicyNames
    {
        public const string Key = @"SOFTWARE\Policies\PatchVice";
        public const string DisableUpdateCheck = "DisableUpdateCheck";   // DWORD 1
        public const string DisableUsageData = "DisableUsageData";       // DWORD 1
        public const string DisableGraphSignIn = "DisableGraphSignIn";   // DWORD 1: no sign-in, the Fleet page is hidden
        public const string GraphClientId = "GraphClientId";             // string GUID
        public const string GraphTenant = "GraphTenant";                 // string: tenant ID or domain
        public const string ReadOnly = "ReadOnly";                       // DWORD 1: nothing is installed or published, scan and report only
        public const string DisableBiosUpdates = "DisableBiosUpdates";   // DWORD 1: BIOS updates are not offered
        public const string AllowedKinds = "AllowedKinds";               // string: comma list of bios,driver,firmware,software,dock
        public const string RequireAcPower = "RequireAcPower";           // DWORD 1: no install on battery (BIOS always needs AC)
        public const string DellCatalogUrl = "DellCatalogUrl";           // string: https mirror of the Dell catalog
        public const string HpCatalogUrl = "HpCatalogUrl";               // string: https mirror of the HP catalog
        public const string LenovoCatalogUrl = "LenovoCatalogUrl";       // string: https mirror of the Lenovo catalog
    }

    // Names of the anonymous usage counters. Count them with Usage.Count. Never put a file, app, tenant or computer name in a counter.
    public static class UsageCounters
    {
        public const string PageShown = "page_";                // + page id, counted by the shell
        public const string Palette = "palette_run";
        public const string IntuneWinCreate = "intunewin_create";
        public const string IntuneWinExtract = "intunewin_extract";
        public const string SignIn = "signin_ok";
        public const string SignInFallback = "signin_device_code";
        public const string PublishNew = "publish_new";
        public const string PublishUpdate = "publish_update";
        public const string PublishSupersede = "publish_supersede";
        public const string PublishAssign = "publish_assign";
        public const string PublishFailed = "publish_failed";
        public const string Scan = "scan_run";
        public const string InstallRun = "install_run";
        public const string InstallFailed = "install_failed";
        public const string ReportExport = "report_export";
        public const string FleetLoad = "fleet_load";
    }

    // Counts a usage counter when usage data is on. WP1 sets Counter at start-up (Telemetry.Count); null in tests.
    public static class Usage
    {
        public static Action<string> Counter;

        public static void Count(string name)
        {
            Action<string> c = Counter;
            if (c == null || string.IsNullOrEmpty(name)) return;
            try { c(name); }
            catch (Exception) { }
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // The app package: what Analyze, Winget, Installed apps, Library, Intune package, Sandbox, PSADT and Publish share
    // ---------------------------------------------------------------------------------------------------------------

    public enum InstallContext { System, User }

    public enum RestartBehavior { BasedOnReturnCode, Allow, Suppress, Force }

    public enum ReturnCodeKind { Success, SoftReboot, HardReboot, Retry, Failed }

    public enum RuleKind { MsiProductCode, File, Registry, Script }

    public enum FileCheck { Exists, DoesNotExist, Version, SizeInMB, ModifiedDate, CreatedDate }

    public enum RegistryCheck { Exists, DoesNotExist, String, Integer, Version }

    public enum CompareOp { NotConfigured, Equal, NotEqual, GreaterThan, GreaterThanOrEqual, LessThan, LessThanOrEqual }

    // The output type of a requirement script. None for a detection script (detected = exit code 0 and output on STDOUT).
    public enum ScriptOutput { None, String, DateTime, Integer, Float, Version, Boolean }

    public enum AssignmentIntent { Required, Available, Uninstall }

    public enum AssignmentTarget { Group, AllDevices, AllUsers }

    public sealed class ReturnCode
    {
        public int Code;
        public ReturnCodeKind Kind;

        public ReturnCode() { }
        public ReturnCode(int code, ReturnCodeKind kind) { Code = code; Kind = kind; }
    }

    // One detection or requirement rule, in the shape of the Intune win32LobApp rules.
    public sealed class AppRule
    {
        public RuleKind Kind;
        public CompareOp Op = CompareOp.NotConfigured;
        // The value to compare with (a version, a number, a text or a date in ISO 8601).
        public string Value;
        public bool Check32On64;

        // MsiProductCode
        public string ProductCode;

        // File: folder and file or folder name, like "C:\Program Files\Example Notes" and "notes.exe"
        public string Path;
        public string FileOrFolder;
        public FileCheck FileCheck = FileCheck.Exists;

        // Registry: full key like "HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{GUID}"
        public string KeyPath;
        public string ValueName;
        public RegistryCheck RegistryCheck = RegistryCheck.Exists;

        // Script: the PowerShell text (not Base64)
        public string ScriptText;
        public bool RunAs32Bit;
        public bool EnforceSignatureCheck;
        // Requirement scripts only
        public ScriptOutput Output = ScriptOutput.None;
        public bool RunAsUser;
        public string DisplayName;

        // Keys of a newer PatchVice that the library file held and this one does not know. Written back unchanged (WP5).
        public Dictionary<string, object> Extra;

        public AppRule Clone()
        {
            return (AppRule)MemberwiseClone();
        }

        public static AppRule MsiCode(string productCode)
        {
            AppRule r = new AppRule();
            r.Kind = RuleKind.MsiProductCode;
            r.ProductCode = productCode;
            return r;
        }
    }

    public sealed class AppAssignment
    {
        public AssignmentIntent Intent = AssignmentIntent.Required;
        public AssignmentTarget Target = AssignmentTarget.Group;
        public string GroupId;
        public string GroupName;
        public bool Exclude;
        // showAll, showReboot or hideAll
        public string Notifications = "showAll";

        public AppAssignment Clone()
        {
            return (AppAssignment)MemberwiseClone();
        }
    }

    // A Win32 app as PatchVice knows it: the files, the commands, the rules and where it came from.
    public sealed class AppPackage
    {
        // Identity
        public string Name, Publisher, Version, Description, Notes, InformationUrl, PrivacyUrl, Developer, Owner;
        public string IconPath;

        // Content: the source folder, the setup file in it (relative), and the .intunewin made from them.
        public string SourceFolder, SetupFile, IntuneWinPath;

        // Commands and behavior
        public string InstallCommand, UninstallCommand;
        public InstallContext Context = InstallContext.System;
        public RestartBehavior Restart = RestartBehavior.BasedOnReturnCode;
        public int MaxRunMinutes = 60;
        public bool AllowAvailableUninstall = true;
        public List<ReturnCode> ReturnCodes = StandardReturnCodes();

        // Rules
        public List<AppRule> Detection = new List<AppRule>();
        public List<AppRule> Requirements = new List<AppRule>();
        // "x64", "x86", "x64,x86", "arm64" or "x64,arm64"
        public string Architectures = "x64,x86";
        // A windowsMinimumOperatingSystem property name, like "v10_1607"
        public string MinimumWindows = "v10_1607";

        // MSI facts, when the setup file is an MSI
        public bool IsMsi;
        public string ProductCode, UpgradeCode;

        // Where it came from
        public string WingetId, WingetVersion, InstallerUrl, InstallerSha256;

        // Links
        public string LibraryAppId;
        public string IntuneAppId, TenantId;
        public List<AppAssignment> Assignments = new List<AppAssignment>();

        // Keys of a newer PatchVice that the library file held and this one does not know. Written back unchanged (WP5).
        public Dictionary<string, object> Extra;

        public static List<ReturnCode> StandardReturnCodes()
        {
            List<ReturnCode> l = new List<ReturnCode>();
            l.Add(new ReturnCode(0, ReturnCodeKind.Success));
            l.Add(new ReturnCode(1707, ReturnCodeKind.Success));
            l.Add(new ReturnCode(3010, ReturnCodeKind.SoftReboot));
            l.Add(new ReturnCode(1641, ReturnCodeKind.HardReboot));
            l.Add(new ReturnCode(1618, ReturnCodeKind.Retry));
            return l;
        }

        public AppPackage Clone()
        {
            AppPackage p = (AppPackage)MemberwiseClone();
            p.ReturnCodes = new List<ReturnCode>();
            foreach (ReturnCode c in ReturnCodes) p.ReturnCodes.Add(new ReturnCode(c.Code, c.Kind));
            p.Detection = new List<AppRule>();
            foreach (AppRule r in Detection) p.Detection.Add(r.Clone());
            p.Requirements = new List<AppRule>();
            foreach (AppRule r in Requirements) p.Requirements.Add(r.Clone());
            p.Assignments = new List<AppAssignment>();
            foreach (AppAssignment a in Assignments) p.Assignments.Add(a.Clone());
            return p;
        }

        // The full path of the setup file, or null.
        public string SetupPath
        {
            get
            {
                if (string.IsNullOrEmpty(SourceFolder) || string.IsNullOrEmpty(SetupFile)) return null;
                return System.IO.Path.Combine(SourceFolder, SetupFile);
            }
        }
    }

    // Sent after a successful publish, so the library can store the Intune app id.
    public sealed class PublishResult
    {
        public AppPackage Package;
        public string TenantId, AppId, ContentVersion, SupersededAppId;
        // HandoffActions.PublishNew, PublishUpdate or PublishSupersede
        public string Mode;
        public DateTime Utc;
    }

    public static class AppEvents
    {
        public static event Action<PublishResult> Published;

        public static void RaisePublished(PublishResult r)
        {
            Action<PublishResult> h = Published;
            if (h == null || r == null) return;
            try { h(r); }
            catch (Exception) { }
        }
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Seams, so the engines run in tests on Linux
    // ---------------------------------------------------------------------------------------------------------------

    public sealed class HttpResult
    {
        // HTTP status, or 0 when the host could not be reached, -1 when the URL was refused, -2 when the hash did not match.
        public int Status;
        public string Text;
        public string Error;
        public string FinalUrl;
        public long Bytes;
        // Upper-case hex SHA256 of a download.
        public string Sha256;
        // Upper-case hex MD5 of a download made with WebHttp (null for other results).
        public string Md5;
        public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public bool Ok { get { return Status >= 200 && Status < 300; } }
    }

    // Plain HTTPS for GitHub, winget and PSADT. WP1 implements it as WebHttp (Net.Http.cs); tests use a fake.
    public interface IHttp
    {
        // Only hosts on the WebHttp allow-list. maxBytes caps the answer.
        HttpResult GetText(string url, IDictionary<string, string> headers, long maxBytes, CancellationToken cancel);
        // Any https host when expectedSha256 is given; otherwise only the allow-list. The file is deleted when the hash
        // does not match (Status -2) or the download fails.
        HttpResult Download(string url, string targetFile, string expectedSha256, long maxBytes, Action<long, long> progress, CancellationToken cancel);
    }

    // An IHttp that can keep a download whose hash did not match, so that it can be checked. The file is moved to
    // quarantineFile (Status -2, Sha256 is the real hash) instead of being deleted. The caller deletes it.
    public interface IQuarantineHttp : IHttp
    {
        HttpResult Download(string url, string targetFile, string expectedSha256, long maxBytes, Action<long, long> progress, CancellationToken cancel, string quarantineFile);
    }

    public sealed class GraphResponse
    {
        public int Status;
        // The body as a JSON object (Json.Parse), or null for an empty or non-JSON body.
        public Dictionary<string, object> Json;
        public string Text;
        public string Location;
        public string RequestId;
        // The Retry-After header in seconds, 0 when there was none.
        public int RetryAfterSeconds;

        public bool Ok { get { return Status >= 200 && Status < 300; } }
    }

    // Microsoft Graph with the token of the signed-in account. WP3 implements it; tests use a fake.
    public interface IGraphClient
    {
        string TenantId { get; }
        string Upn { get; }
        // pathOrUrl: "/beta/deviceAppManagement/mobileApps" or a full https://graph.microsoft.com URL (nextLink).
        // headers: extra request headers (ConsistencyLevel), or null. Retries 429/502/503/504 inside.
        // Throws GraphException (WP3) when Graph cannot be reached.
        GraphResponse Send(string method, string pathOrUrl, string jsonBody, IDictionary<string, string> headers, CancellationToken cancel);
    }

    // Azure Blob Storage block upload with the SAS URI Intune gives. WP3 implements it; tests use a fake.
    public interface IBlobTransport
    {
        // Put Block. Returns the HTTP status (201 when stored).
        int PutBlock(string sasUri, string blockId, byte[] buffer, int count, CancellationToken cancel);
        // Put Block List with the ids in order. Returns the HTTP status (201 when committed).
        int PutBlockList(string sasUri, IList<string> blockIds, CancellationToken cancel);
    }

    // Services that one part provides and others use, set at start-up. Callers must handle null: the provider may be missing in a test.
    public static class Services
    {
        public static IHttp Http;
    }
}
