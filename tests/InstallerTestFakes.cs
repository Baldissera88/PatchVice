namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;

    // Fakes shared by the engine tests (installer, downloader, scanner, command line).
    public sealed class FakeFetcher : IFileFetcher
    {
        public Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        public List<string> Fetched = new List<string>();
        public bool Fail;

        public void Fetch(string url, string destFile, long maxBytes, Action<long, long> progress, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            Fetched.Add(url);
            if (Fail) throw new IOException("network down");
            byte[] b;
            if (!Files.TryGetValue(url, out b)) throw new IOException("not found: " + url);
            Directory.CreateDirectory(Path.GetDirectoryName(destFile));
            File.WriteAllBytes(destFile, b);
            if (progress != null) progress(b.Length, b.Length);
        }
    }

    public sealed class FakeRunner : IProcessRunner
    {
        public sealed class Call { public string Exe, Args, WorkDir; public int TimeoutMs; }
        public List<Call> Calls = new List<Call>();
        // Exit code per call; default 0.
        public Func<string, string, int> Exit;
        public string OutputLine;
        public bool NotStarted;
        public bool TimedOut;

        public ProcessResult Run(string fileName, string arguments, string workDir, int timeoutMs, CancellationToken cancel, Action<string> outputLine)
        {
            Call c = new Call(); c.Exe = fileName; c.Args = arguments; c.WorkDir = workDir; c.TimeoutMs = timeoutMs;
            Calls.Add(c);
            ProcessResult r = new ProcessResult();
            if (NotStarted) { r.Error = "no such program"; return r; }
            r.Started = true;
            r.TimedOut = TimedOut;
            r.ExitCode = Exit == null ? 0 : Exit(fileName, arguments);
            if (OutputLine != null && outputLine != null) outputLine(OutputLine);
            return r;
        }

        public List<Call> Without(string exeContains)
        {
            List<Call> l = new List<Call>();
            foreach (Call c in Calls) if (c.Exe.IndexOf(exeContains, StringComparison.OrdinalIgnoreCase) < 0) l.Add(c);
            return l;
        }
    }

    public sealed class FakeEnv : IInstallEnvironment
    {
        public PowerState Power = new PowerState { OnAc = true, HasBattery = true, Percent = 80 };
        public bool? BitLocker = false;
        public bool? Reboot = false;
        public List<string> Marked = new List<string>();
        DateTime now = new DateTime(2026, 3, 12, 10, 0, 0);

        public PowerState ReadPower() { return Power; }
        public bool? BitLockerOn() { return BitLocker; }
        public bool? RebootPending() { return Reboot; }
        public string SystemDrive { get { return "C:"; } }
        public string ComputerName { get { return "PC001"; } }
        public DateTime Now { get { now = now.AddSeconds(1); return now; } }
        public string SystemTool(string exe) { return exe; }
        public void MarkRebootPending(string reason) { Marked.Add(reason); }
        public DateTime? Boot = new DateTime(2026, 3, 12, 6, 0, 0);
        public DateTime? LastBootTime() { return Boot; }
    }

    public sealed class FakeCatalog : IVendorCatalog
    {
        public Vendor V = Vendor.Dell;
        public bool Supported = true;
        public List<UpdateFinding> Findings = new List<UpdateFinding>();
        public Exception LoadError;
        public Exception EvaluateError;
        public Vendor Vendor { get { return V; } }
        public bool Supports(DeviceInfo device) { return Supported; }
        public CatalogResult Load(DeviceInfo device, ICatalogSource source, CancellationToken cancel)
        {
            if (LoadError != null) throw LoadError;
            CatalogResult r = new CatalogResult();
            r.Vendor = V; r.SourceUrl = "https://downloads.dell.com/catalog/X.cab";
            return r;
        }
        public List<UpdateFinding> Evaluate(DeviceInfo device, CatalogResult catalog, IDeviceProbe probe)
        {
            if (EvaluateError != null) throw EvaluateError;
            return Findings;
        }
    }

    public sealed class FakeSource : ICatalogSource
    {
        public string GetText(string url, CancellationToken cancel) { return ""; }
        public string GetCabXml(string url, string innerName, bool checkSignature, CancellationToken cancel) { return ""; }
        public bool LastFromCache { get { return false; } }
        public bool LastSignatureChecked { get { return false; } }
    }

    public sealed class FakeProbe : IDeviceProbe
    {
        public bool FileExists(string path) { return false; }
        public string FileVersion(string path) { return null; }
        public string RegistryValue(string key, string name, bool view64) { return null; }
        public bool RegistryKeyExists(string key, bool view64) { return false; }
    }

    public static class TestKit
    {
        public static string TempDir()
        {
            string d = Path.Combine(Path.GetTempPath(), "pvtest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            return d;
        }

        public static void Delete(string d)
        {
            try { Directory.Delete(d, true); } catch (Exception) { }
        }

        public static string Sha256(byte[] b)
        {
            using (SHA256 s = SHA256.Create())
            {
                StringBuilder sb = new StringBuilder();
                foreach (byte x in s.ComputeHash(b)) sb.Append(x.ToString("X2"));
                return sb.ToString();
            }
        }

        public static string Md5(byte[] b)
        {
            using (MD5 s = MD5.Create())
            {
                StringBuilder sb = new StringBuilder();
                foreach (byte x in s.ComputeHash(b)) sb.Append(x.ToString("X2"));
                return sb.ToString();
            }
        }

        // An update whose file is registered in the fetcher with its real hash.
        public static UpdateFinding Update(FakeFetcher f, string id, UpdateKind kind, string content)
        {
            byte[] data = Encoding.UTF8.GetBytes(content);
            CatalogUpdate u = new CatalogUpdate();
            u.Vendor = Vendor.Dell;
            u.Id = id;
            u.Title = "Update " + id;
            u.Kind = kind;
            u.Version = "1.2.3";
            u.DownloadUrl = "https://downloads.dell.com/files/" + id + ".exe";
            u.FileName = id + ".exe";
            u.Size = data.Length;
            u.Sha256 = Sha256(data);
            u.InstallCommand = "setup-" + id + ".exe /s \"%FILE%\"";
            u.SuccessCodes.Add(0);
            f.Files[u.DownloadUrl] = data;
            UpdateFinding fi = new UpdateFinding();
            fi.Update = u;
            fi.State = UpdateState.Available;
            fi.InstalledVersion = "1.0.0";
            fi.Reason = "Installed 1.0.0, newer 1.2.3.";
            return fi;
        }

        public static DeviceInfo Device()
        {
            DeviceInfo d = new DeviceInfo();
            d.Vendor = Vendor.Dell;
            d.Manufacturer = "Dell Inc.";
            d.Model = "Latitude 7440";
            d.FriendlyModel = "Latitude 7440";
            d.SystemId = "0BDA";
            d.BiosVersion = "1.15.0";
            d.ComputerName = "PC001";
            d.OsCaption = "Microsoft Windows 11 Pro";
            return d;
        }
    }
}
