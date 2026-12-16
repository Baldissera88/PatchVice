namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    public static class RemediationScriptsTests
    {
        static void Has(string t, string part, string what) { AdminKit.Ok(t.Contains(part), what + ": missing " + part); }

        public static void TestDefaultKindsAndSeverity()
        {
            RemediationPair p = RemediationScriptBuilder.Build(new RemediationOptions());
            Has(p.Detection, "$Kinds = 'driver,firmware,software,dock'", "default kinds leave out BIOS");
            Has(p.Detection, "$Severity = 'recommended'", "default severity");
            AdminKit.Eq(0, p.Warnings.Count, "no warning without BIOS");
            AdminKit.Eq("all", RemediationScriptBuilder.SeverityArgument(new RemediationOptions { MinSeverity = Severity.Optional }), "optional is all");
            AdminKit.Eq("all", RemediationScriptBuilder.SeverityArgument(new RemediationOptions { MinSeverity = Severity.Unknown }), "unknown is all");
            AdminKit.Eq("critical", RemediationScriptBuilder.SeverityArgument(new RemediationOptions { MinSeverity = Severity.Critical }), "critical");
            AdminKit.Eq("driver,firmware,software,dock", RemediationScriptBuilder.KindArgument(null), "null options");
        }

        public static void TestDetectionScript()
        {
            RemediationOptions o = new RemediationOptions();
            o.Kinds.Add(UpdateKind.Dock); o.Kinds.Add(UpdateKind.Driver); o.Kinds.Add(UpdateKind.Dock);
            o.MinSeverity = Severity.Critical;
            RemediationPair p = RemediationScriptBuilder.Build(o);
            string d = p.Detection;
            AdminKit.Plain(d, "detection");
            Has(d, "$Kinds = 'driver,dock'", "kinds in a fixed order, once");
            Has(d, "$Severity = 'critical'", "severity");
            Has(d, "'/detect /kind ' + $Kinds + ' /severity ' + $Severity + ' /json \"'", "command line");
            Has(d, "OpenBaseKey([Microsoft.Win32.RegistryHive]::LocalMachine, [Microsoft.Win32.RegistryView]::Registry64)", "64-bit registry view");
            Has(d, "OpenSubKey('SOFTWARE\\PatchVice')", "registry key");
            Has(d, "GetValue('InstallDir')", "InstallDir");
            Has(d, "$env:ProgramW6432", "64-bit Program Files");
            Has(d, "Join-Path $pf 'PatchVice'", "fallback folder");
            Has(d, "Join-Path $dir 'PatchVice.exe'", "exe name");
            Has(d, "if ($rc -eq 1) {", "exit code 1 means updates");
            Has(d, "exit 1", "exits 1");
            Has(d, "Get-Summary $json", "summary line from the JSON");
            Has(d, "Set-StrictMode -Version Latest", "strict mode");
            Has(d, "Remove-Item -LiteralPath $json", "temp file removed");
            Has(d, "PatchVice is not installed on this PC.", "missing exe is said in words");
            Has(d, "ConvertFrom-Json", "reads JSON");
            AdminKit.Ok(!d.Contains("/install") && !d.Contains("/noreboot"), "detection never installs");
            int exits1 = d.Split(new string[] { "exit 1" }, StringSplitOptions.None).Length - 1;
            AdminKit.Eq(1, exits1, "exit 1 only for found updates");
        }

        public static void TestRemediationScript()
        {
            RemediationOptions o = new RemediationOptions();
            o.Kinds.Add(UpdateKind.Driver); o.Kinds.Add(UpdateKind.Firmware);
            RemediationPair p = RemediationScriptBuilder.Build(o);
            string r = p.Remediation;
            AdminKit.Plain(r, "remediation");
            Has(r, "'/install /kind ' + $Kinds + ' /severity ' + $Severity + ' /noreboot /log \"'", "command line");
            Has(r, "$Kinds = 'driver,firmware'", "kinds");
            Has(r, "if ($rc -eq 0) { Write-Output 'Updates installed.'; exit 0 }", "0 is done");
            Has(r, "if ($rc -eq 3010)", "3010");
            Has(r, "exit 1", "failure");
            Has(r, "PatchVice\\Logs", "log folder");
            AdminKit.Ok(!r.Contains("Restart-Computer") && !r.Contains("shutdown"), "never restarts");
            AdminKit.Ok(!r.Contains("/detect"), "remediation does not detect");
            AdminKit.Eq(p.Remediation, p.ConfigMgrRemediation, "same script for ConfigMgr");
        }

        public static void TestConfigMgrDiscovery()
        {
            RemediationPair p = RemediationScriptBuilder.Build(new RemediationOptions());
            string d = p.ConfigMgrDiscovery;
            AdminKit.Plain(d, "discovery");
            Has(d, "Write-Output 'True'", "True");
            Has(d, "Write-Output 'False'", "False");
            Has(d, "'/detect /kind ' + $Kinds + ' /severity ' + $Severity + ' /json \"'", "command line");
            Has(d, "if ($rc -eq 0 -or $rc -eq 4) { Write-Output 'True' } else { Write-Output 'False' }", "compliant for 0, and for not supported");
            AdminKit.Ok(!d.Contains("exit 1"), "discovery never exits with an error");
            AdminKit.Ok(!d.Contains("Get-Summary"), "no summary needed");
        }

        public static void TestBiosWarning()
        {
            RemediationOptions o = new RemediationOptions();
            o.Kinds.Add(UpdateKind.Bios); o.Kinds.Add(UpdateKind.Driver);
            RemediationPair p = RemediationScriptBuilder.Build(o);
            Has(p.Detection, "$Kinds = 'bios,driver'", "BIOS first");
            AdminKit.Eq(1, p.Warnings.Count, "one warning");
            Has(p.Warnings[0], "BIOS", "warning mentions it");
            AdminKit.Throws<ArgumentException>(delegate
            {
                RemediationOptions only = new RemediationOptions();
                only.Kinds.Add(UpdateKind.Other);
                RemediationScriptBuilder.Build(only);
            }, "a kind the command line does not have");
        }

        public static void TestWriteFiles()
        {
            string dir = Path.Combine(AdminKit.TempDir(), "sub");
            try
            {
                RemediationPair p = RemediationScriptBuilder.Build(new RemediationOptions());
                List<string> paths = RemediationScriptBuilder.Write(dir, p);
                AdminKit.Eq(4, paths.Count, "four files");
                foreach (string f in paths)
                {
                    AdminKit.Ok(File.Exists(f), f + " exists");
                    string t = File.ReadAllText(f);
                    AdminKit.Plain(t, f);
                    AdminKit.Ok(t.Contains("\r\n") && !System.Text.RegularExpressions.Regex.IsMatch(t, "[^\r]\n"), "CRLF");
                }
                AdminKit.Eq("Detect-PatchViceUpdates.ps1", Path.GetFileName(paths[0]), "names");
                AdminKit.Eq("Remediate-PatchViceUpdates.ps1", Path.GetFileName(paths[1]), "names");
            }
            finally { Directory.Delete(Path.GetDirectoryName(dir), true); }
        }
    }
}
