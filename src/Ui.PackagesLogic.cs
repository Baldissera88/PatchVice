namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Threading;

    // Real extraction for a driver pack: runs the extract command with the Windows tools of this PC (64-bit ones through
    // Sysnative from a 32-bit process). Stops on cancel.
    public sealed class ProcessExtractRunner : IExtractRunner
    {
        readonly CancellationToken cancel;
        readonly Action<string> log;
        readonly IProcessRunner runner;

        public ProcessExtractRunner(CancellationToken cancel, Action<string> log) : this(cancel, log, new PatchProcess()) { }

        public ProcessExtractRunner(CancellationToken cancel, Action<string> log, IProcessRunner runner)
        {
            this.cancel = cancel;
            this.log = log;
            this.runner = runner;
        }

        public int Run(string exe, string args, string workDir, int timeoutMs)
        {
            string file = PatchProcessRules.ResolveSystemTool(exe);
            ProcessResult r = runner.Run(file, args, workDir, timeoutMs, cancel, log);
            if (r.Cancelled) throw new OperationCanceledException(cancel);
            if (r.TimedOut) throw new TimeoutException();
            if (!r.Started) throw new InvalidOperationException("The program " + exe + " did not start" + (string.IsNullOrEmpty(r.Error) ? "." : ": " + r.Error));
            return r.ExitCode;
        }
    }

    // The catalogs, the cache and the download folder that the Fleet and Packages pages use. The tests and the demo replace Source.
    public static class AdminCatalogs
    {
        public static ICatalogSource Override;
        static CatalogSource shared;
        static readonly object gate = new object();

        public static string DefaultRoot
        {
            get { return Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PatchVice"), "Packages"); }
        }

        // One source for the run: 24 hour cache in the user's own folder, vendor hosts and the mirrors of the policies.
        public static ICatalogSource Source()
        {
            ICatalogSource o = Override;
            if (o != null) return o;
            lock (gate)
            {
                if (shared == null) shared = new CatalogSource(ProgramDataAcl.UserCache, Policy.MirrorHosts(), (string)null);
                return shared;
            }
        }

        // The same source as a file fetcher for the downloader, or null in a test that gave only a text source.
        public static IFileFetcher Fetcher()
        {
            return Source() as IFileFetcher;
        }

        public static IVendorCatalog For(Vendor v)
        {
            switch (v)
            {
                case Vendor.Dell: { DellCatalog c = new DellCatalog(); if (Policy.DellCatalogUrl != null) c.BaseUrl = Policy.DellCatalogUrl; return c; }
                case Vendor.HP: { HpCatalog c = new HpCatalog(); if (Policy.HpCatalogUrl != null) c.BaseUrl = Policy.HpCatalogUrl; return c; }
                case Vendor.Lenovo: return new LenovoCatalog(Policy.LenovoCatalogUrl);
            }
            throw new ArgumentException("Only Dell, HP and Lenovo have a catalog.");
        }

        public static string HpBase { get { return Policy.HpCatalogUrl ?? HpCatalog.DefaultBaseUrl; } }

        public static HpPlatforms HpPlatformList(CancellationToken c)
        {
            return HpPlatforms.Load(Policy.HpCatalogUrl, Source(), c);
        }

        public static List<DriverPackInfo> LoadPacks(Vendor v, CancellationToken c, List<string> warnings)
        {
            ICatalogSource src = Source();
            switch (v)
            {
                case Vendor.Dell: return DellDriverPacks.Load(src, Policy.DellCatalogUrl, c, warnings);
                case Vendor.HP: return HpDriverPacks.Load(src, null, c, warnings);
                case Vendor.Lenovo: return LenovoDriverPacks.Load(src, null, c, warnings);
            }
            throw new ArgumentException("Only Dell, HP and Lenovo have driver packs.");
        }
    }

    // The folders, names and conversions of the Packages page.
    public static class PackageWork
    {
        // A folder name part: letters, digits, dot, dash and brackets; the rest becomes _.
        public static string Part(string s)
        {
            return DriverPackExporter.Segment(s);
        }

        public static string BiosName(Vendor v, string model, string version)
        {
            return Part(Vendors.Name(v)) + "-" + Part(model) + "-BIOS-" + Part(version);
        }

        // root\<name>, or root\<name>-2 when that one has files.
        public static string FreeFolder(string root, string name)
        {
            string dir = Path.Combine(root, name);
            int n = 2;
            while (Directory.Exists(dir) && Directory.GetFileSystemEntries(dir).Length > 0 && n < 200)
                dir = Path.Combine(root, name + "-" + (n++).ToString(CultureInfo.InvariantCulture));
            return dir;
        }

        // The pieces of the Win32 app that PatchVice publishes for a BIOS package: the two script rules, the install and uninstall
        // command, return codes, System context, 64-bit only.
        public static AppPackage ToApp(BiosPackageResult b, string folder, string intuneWin)
        {
            AppPackage p = new AppPackage();
            p.Name = b.DisplayName;
            p.Publisher = b.Publisher;
            p.Version = b.TargetVersion;
            p.Description = b.Description;
            p.SourceFolder = folder;
            p.SetupFile = Path.GetFileName(b.SetupFile);
            p.IntuneWinPath = intuneWin;
            p.InstallCommand = b.InstallCommand;
            p.UninstallCommand = b.UninstallCommand;
            p.Context = InstallContext.System;
            p.Restart = RestartBehavior.BasedOnReturnCode;
            // A BIOS update runs several minutes.
            p.MaxRunMinutes = 120;
            p.AllowAvailableUninstall = false;
            p.ReturnCodes = AppPackage.StandardReturnCodes();
            p.Architectures = "x64";
            p.MinimumWindows = "v10_1607";

            AppRule det = new AppRule();
            det.Kind = RuleKind.Script;
            det.ScriptText = b.DetectionScript;
            det.RunAs32Bit = false;
            det.EnforceSignatureCheck = false;
            p.Detection.Add(det);

            AppRule req = new AppRule();
            req.Kind = RuleKind.Script;
            req.ScriptText = b.RequirementScript;
            req.Output = ScriptOutput.String;
            req.Op = CompareOp.Equal;
            req.Value = "True";
            req.DisplayName = "Model check";
            req.RunAsUser = false;
            req.RunAs32Bit = false;
            req.EnforceSignatureCheck = false;
            p.Requirements.Add(req);
            return p;
        }

        // A driver pack as the catalog update the verified downloader takes.
        public static CatalogUpdate ToUpdate(DriverPackInfo d)
        {
            CatalogUpdate u = new CatalogUpdate();
            u.Vendor = d.Vendor;
            u.Id = PackName(d);
            u.Title = d.Model + " driver pack " + d.Version;
            u.Kind = UpdateKind.Other;
            u.Version = d.Version;
            u.ReleaseDate = d.ReleaseDate;
            u.DownloadUrl = d.Url;
            u.FileName = d.FileName;
            u.Size = d.Size;
            u.Sha256 = d.Sha256;
            u.Md5 = d.Md5;
            return u;
        }

        public static string PackName(DriverPackInfo d)
        {
            return Part(d.Model) + "-" + Part(d.Os) + "-" + Part(d.Version);
        }

        // "Windows 11" / "Windows 10" / "" (any) from the combo text.
        public static string OsWord(string text)
        {
            if (string.IsNullOrEmpty(text) || text.StartsWith("Any", StringComparison.OrdinalIgnoreCase)) return "";
            return text;
        }

        // The packs for what the person typed: a system id (exactly), or the words of a model name, and the Windows. Newest first.
        public static List<DriverPackInfo> MatchPacks(IList<DriverPackInfo> all, string modelOrId, string os)
        {
            List<DriverPackInfo> l = new List<DriverPackInfo>();
            if (all == null) return l;
            string q = (modelOrId ?? "").Trim();
            string[] words = q.ToLowerInvariant().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (DriverPackInfo p in all)
            {
                if (!string.IsNullOrEmpty(os) && (p.Os ?? "").IndexOf(os, StringComparison.OrdinalIgnoreCase) < 0) continue;
                bool ok = words.Length == 0;
                if (!ok)
                {
                    foreach (string id in p.SystemIds)
                        if (string.Equals(id, q, StringComparison.OrdinalIgnoreCase)) { ok = true; break; }
                }
                if (!ok)
                {
                    string m = (p.Model ?? "").ToLowerInvariant();
                    ok = true;
                    foreach (string w in words) if (m.IndexOf(w, StringComparison.Ordinal) < 0) { ok = false; break; }
                }
                if (ok) l.Add(p);
            }
            l.Sort(delegate (DriverPackInfo a, DriverPackInfo b)
            {
                int c = string.Compare(a.Model, b.Model, StringComparison.OrdinalIgnoreCase);
                if (c != 0) return c;
                c = string.CompareOrdinal(b.Os ?? "", a.Os ?? "");
                if (c != 0) return c;
                return Versions.Compare(b.Version, a.Version);
            });
            return l;
        }

        // "1.15.0, 12 Mar 2026, 14.2 MB, critical"
        public static string BiosLine(CatalogUpdate u)
        {
            List<string> parts = new List<string>();
            parts.Add(u.Version);
            if (u.ReleaseDate.HasValue) parts.Add(u.ReleaseDate.Value.ToString("d MMM yyyy", CultureInfo.InvariantCulture));
            if (u.Size > 0) parts.Add(BusyHints.Size(u.Size));
            if (u.Severity != Severity.Unknown) parts.Add(u.Severity.ToString().ToLowerInvariant());
            return string.Join(", ", parts.ToArray());
        }

        public static string SeverityWord(Severity s)
        {
            switch (s)
            {
                case Severity.Critical: return "Critical";
                case Severity.Recommended: return "Recommended";
                case Severity.Optional: return "Optional";
                default: return "";
            }
        }

        // The BIOS updates of a catalog, newest first.
        public static List<CatalogUpdate> BiosList(IEnumerable<CatalogUpdate> updates)
        {
            List<CatalogUpdate> l = new List<CatalogUpdate>();
            if (updates == null) return l;
            foreach (CatalogUpdate u in updates) if (u != null && u.Kind == UpdateKind.Bios) l.Add(u);
            l.Sort(delegate (CatalogUpdate a, CatalogUpdate b)
            {
                int? c = Versions.TryCompare(BiosLookup.ComparableOf(b), BiosLookup.ComparableOf(a));
                if (c.HasValue && c.Value != 0) return c.Value;
                return Nullable.Compare(b.ReleaseDate, a.ReleaseDate);
            });
            return l;
        }

        // "Windows 11 24H2" + the text a person typed for system ids -> the ids ("0BDA, 0BDB" or "0BDA 0BDB").
        public static List<string> SplitIds(string text)
        {
            List<string> l = new List<string>();
            foreach (string s in (text ?? "").Split(',', ';', ' ', '\t', '\r', '\n'))
            {
                string t = s.Trim().ToUpperInvariant();
                if (t.Length > 0 && !l.Contains(t)) l.Add(t);
            }
            return l;
        }

        // What to tell the person about a built package that cannot be a problem of this build alone.
        public static string BuiltSummary(BiosPackageResult b, string intunewin)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(b.DisplayName).Append(" is ready as ").Append(Path.GetFileName(intunewin)).Append(".");
            return sb.ToString();
        }
    }
}
