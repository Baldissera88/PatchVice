namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    // PatchVice.exe /secureboot [/json [<file>]]   the state of the 2023 Secure Boot certificates on this PC (reads only)
    // Exit codes: 0 done, or nothing to do (legacy BIOS, Secure Boot off), 1 not done (the text says what is next), 2 failed.
    // /json without a file prints the JSON to the console. Needs no administrator rights; as an administrator it also reads the firmware.
    public static class SecureBootCertCli
    {
        public static int Run(CliArgs a, CliDeps deps, Action<string> say)
        {
            if (!Policy.SecureBootCertCheck)
            {
                say("PatchVice: checking the Secure Boot certificates is switched off by your administrator.");
                return PatchCli.ExitOk;
            }
            SecureBootCertResult r;
            try
            {
                ISecureBootCertSource src = SecureBootCertService.SourceFactory();
                r = SecureBootCertService.Check(src, src.IsAdmin, null);
                if (r.State.Status == SecureBootCertStatus.NeedsBios) r = WithScan(r, src, deps);
            }
            catch (Exception ex)
            {
                say("PatchVice: the Secure Boot certificates could not be read: " + ex.Message);
                return PatchCli.ExitFailed;
            }
            string version = deps.Version ?? AppInfo.Version;
            DateTime now = deps.Now != null ? deps.Now() : DateTime.Now;
            string json = null;
            if (!string.IsNullOrEmpty(a.JsonFile)) json = SecureBootCertService.Json(r, version, now);
            if (a.JsonFile == "-") say(json);
            else
            {
                say(SecureBootCertService.Table(r));
                if (json != null) WriteFile(a.JsonFile, json, deps, say);
            }
            return SecureBootCertRules.NeedsAttention(r.State.Status) ? PatchCli.ExitUpdatesFound : PatchCli.ExitOk;
        }

        // The PC needs a BIOS: find out whether PatchVice has one (the vendor catalog, BIOS only). A scan that fails changes nothing.
        static SecureBootCertResult WithScan(SecureBootCertResult r, ISecureBootCertSource src, CliDeps deps)
        {
            if (deps == null || deps.ReadDevice == null || deps.Source == null || deps.Scanner == null) return r;
            try
            {
                DeviceInfo device = deps.ReadDevice();
                Scanner scanner = deps.Scanner();
                scanner.AllowedKinds = new List<UpdateKind> { UpdateKind.Bios };
                scanner.IncludeNotApplicable = false;
                IDeviceProbe probe = deps.Probe != null ? deps.Probe() : new DeviceProbe();
                ScanResult scan = scanner.Scan(device, deps.Source(), probe, CancellationToken.None, delegate (string s) { });
                r.State = SecureBootCertRules.WithBios(r.State, SecureBootCertService.AvailableBios(scan));
            }
            catch (Exception) { }
            return r;
        }

        static void WriteFile(string file, string json, CliDeps deps, Action<string> say)
        {
            try
            {
                if (deps.WriteFile != null) deps.WriteFile(file, json);
                else
                {
                    string dir = Path.GetDirectoryName(Path.GetFullPath(file));
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllText(file, json, new UTF8Encoding(false));
                }
            }
            catch (Exception ex) { say("PatchVice: the JSON file could not be written: " + ex.Message); }
        }
    }
}
