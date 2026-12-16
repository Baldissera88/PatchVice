namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;

    // What to build for a BIOS app.
    public sealed class BiosBuildPlan
    {
        public Vendor Vendor;
        public string Model;
        public List<string> SystemIds = new List<string>();
        public CatalogUpdate Update;
        public BiosPasswordMode PasswordMode;
        public string PasswordFile;
        // The work folder: <Root>\Downloads for the vendor file, <Root>\BIOS\<name> for the package.
        public string Root;
    }

    public sealed class BiosBuildResult
    {
        public BiosPackageResult Package;
        // The folder that holds the package files (the source of the .intunewin).
        public string SourceFolder;
        // The folder with the .intunewin.
        public string OutputFolder;
        public string IntuneWinPath;
        public bool Reused;
    }

    public sealed class DriverPackPlan
    {
        public DriverPackInfo Pack;
        public string Root;
    }

    // Downloads (verified), builds and packs. The page runs these on a worker thread; the tests give a fake fetcher and runner.
    public static class PackageBuilds
    {
        static void Report(Action<int, string> progress, int percent, string text)
        {
            if (progress != null) progress(percent, text);
        }

        static string DownloadFolder(string root) { return Path.Combine(root, "Downloads"); }

        // Download the BIOS, check it, build the package folder and the .intunewin.
        public static BiosBuildResult BuildBios(BiosBuildPlan plan, IFileFetcher fetcher, Action<int, string> progress, CancellationToken cancel)
        {
            if (plan == null || plan.Update == null) throw new ArgumentException("Choose a BIOS first.");
            if (string.IsNullOrEmpty(plan.Root)) throw new ArgumentException("Choose a folder to work in.");
            if (fetcher == null) throw new InvalidOperationException("There is no way to download in this build.");
            Directory.CreateDirectory(plan.Root);
            Downloader d = new Downloader(fetcher, DownloadFolder(plan.Root));
            Report(progress, 0, "Downloading " + Downloader.FileNameFor(plan.Update.FileName, plan.Update.DownloadUrl));
            DownloadResult dl = d.Download(plan.Update, delegate (DownloadProgress p)
            {
                Report(progress, p.Percent, "Downloading " + p.FileName + (p.Total > 0 ? " (" + BusyHints.Size(p.Done) + " of " + BusyHints.Size(p.Total) + ")" : ""));
            }, cancel);
            cancel.ThrowIfCancellationRequested();

            string name = PackageWork.BiosName(plan.Vendor, plan.Model, plan.Update.Version);
            string baseDir = PackageWork.FreeFolder(Path.Combine(plan.Root, "BIOS"), name);
            BiosPackageRequest rq = new BiosPackageRequest();
            rq.Vendor = plan.Vendor;
            rq.Model = plan.Model;
            rq.SystemIds = plan.SystemIds;
            rq.Update = plan.Update;
            rq.DownloadedFile = dl.MainFile;
            rq.OutputFolder = Path.Combine(baseDir, "Package");
            rq.PasswordMode = plan.PasswordMode;
            rq.PasswordFilePath = string.IsNullOrEmpty(plan.PasswordFile) ? null : plan.PasswordFile;
            Report(progress, -1, "Building the package folder");
            BiosPackageResult b = BiosPackageBuilder.Build(rq);

            BiosBuildResult r = new BiosBuildResult();
            r.Package = b;
            r.SourceFolder = b.Folder;
            r.OutputFolder = Path.Combine(baseDir, "Intunewin");
            Report(progress, -1, "Making the .intunewin file");
            r.IntuneWinPath = IntuneWin.Create(b.Folder, Path.GetFileName(b.SetupFile), r.OutputFolder, delegate (string line) { Report(progress, -1, line); });
            r.Reused = dl.Reused;
            return r;
        }

        // Download the driver pack (verified) and unpack it with the vendor's extract command.
        public static DriverPackExportResult ExportDriverPack(DriverPackPlan plan, IFileFetcher fetcher, IExtractRunner runner, Action<int, string> progress, CancellationToken cancel)
        {
            if (plan == null || plan.Pack == null) throw new ArgumentException("Choose a driver pack first.");
            if (string.IsNullOrEmpty(plan.Root)) throw new ArgumentException("Choose a folder to export to.");
            if (fetcher == null) throw new InvalidOperationException("There is no way to download in this build.");
            Directory.CreateDirectory(plan.Root);
            DriverPackInfo p = plan.Pack;
            Downloader d = new Downloader(fetcher, DownloadFolder(plan.Root));
            CatalogUpdate u = PackageWork.ToUpdate(p);
            Report(progress, 0, "Downloading " + Downloader.FileNameFor(u.FileName, u.DownloadUrl));
            DownloadResult dl = d.Download(u, delegate (DownloadProgress x)
            {
                Report(progress, x.Percent, "Downloading " + x.FileName + (x.Total > 0 ? " (" + BusyHints.Size(x.Done) + " of " + BusyHints.Size(x.Total) + ")" : ""));
            }, cancel);
            cancel.ThrowIfCancellationRequested();
            Report(progress, -1, "Unpacking the drivers. This can take several minutes");
            DriverPackExportRequest rq = new DriverPackExportRequest();
            rq.Pack = p;
            rq.DownloadedFile = dl.MainFile;
            rq.OutputRoot = Path.Combine(plan.Root, "DriverPacks");
            return DriverPackExporter.Export(rq, runner);
        }
    }
}
