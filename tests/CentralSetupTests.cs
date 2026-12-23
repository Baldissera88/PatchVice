namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Text.RegularExpressions;

    // The setup scripts cannot be run here: they are read as text. Quotes and brackets must close, every change must be
    // inside a ShouldProcess block, and no key may be written to the screen.
    public static class CentralSetupTests
    {
        static readonly Regex RxChange = new Regex(@"(?<![A-Za-z-])(New-Az(?!StorageContext|StorageContainerSASToken)\w+|Set-Az(?!Context)\w+|New-Mg\w+|Update-Mg\w+|New-AD\w+|New-SmbShare|Grant-SmbShareAccess|Revoke-SmbShareAccess|Set-Acl|New-Item|\[IO\.File\]::WriteAll\w+)(?![\w-])");

        // Walks the script. Gives null when brackets and quotes balance, and the changes that are outside ShouldProcess.
        static string Walk(string script, List<string> unguarded, List<string> code)
        {
            Stack<char> open = new Stack<char>();
            Stack<bool> guarded = new Stack<bool>();
            StringBuilder line = new StringBuilder();
            int i = 0;
            while (i < script.Length)
            {
                char c = script[i];
                if (c == '<' && i + 1 < script.Length && script[i + 1] == '#')
                {
                    int end = script.IndexOf("#>", i + 2, StringComparison.Ordinal);
                    if (end < 0) return "comment not closed";
                    i = end + 2;
                    continue;
                }
                if (c == '#') { while (i < script.Length && script[i] != '\n') i++; continue; }
                if (c == '\'' || c == '"')
                {
                    int j = i + 1;
                    while (true)
                    {
                        if (j >= script.Length || script[j] == '\n') return "quote not closed near: " + line;
                        if (c == '"' && script[j] == '`') { j += 2; continue; }
                        if (script[j] == c)
                        {
                            if (j + 1 < script.Length && script[j + 1] == c) { j += 2; continue; }
                            break;
                        }
                        j++;
                    }
                    line.Append(script, i, j + 1 - i);
                    i = j + 1;
                    continue;
                }
                if (c == '\n')
                {
                    Check(line.ToString(), guarded, unguarded);
                    code.Add(line.ToString());
                    line.Length = 0;
                    i++;
                    continue;
                }
                if (c == '{' || c == '(' || c == '[')
                {
                    open.Push(c);
                    if (c == '{')
                    {
                        Check(line.ToString(), guarded, unguarded);
                        bool inside = guarded.Count > 0 && guarded.Peek();
                        string head = line.ToString();
                        guarded.Push(inside || (head.Contains("ShouldProcess(") && !head.Contains("-not $PSCmdlet")));
                    }
                }
                else if (c == '}' || c == ')' || c == ']')
                {
                    char want = c == '}' ? '{' : c == ')' ? '(' : '[';
                    if (open.Count == 0 || open.Pop() != want) return "unbalanced " + c + " near: " + line;
                    if (c == '}') { Check(line.ToString(), guarded, unguarded); guarded.Pop(); }
                }
                line.Append(c);
                i++;
            }
            return open.Count == 0 ? null : "not closed: " + open.Peek();
        }

        static void Check(string line, Stack<bool> guarded, List<string> unguarded)
        {
            if (guarded.Count > 0 && guarded.Peek()) return;
            Match m = RxChange.Match(line);
            if (m.Success && !unguarded.Contains(line.Trim())) unguarded.Add(line.Trim());
        }

        static void Common(string name, string script)
        {
            List<string> unguarded = new List<string>(), code = new List<string>();
            string problem = Walk(script, unguarded, code);
            T.Check(problem == null, name + ": " + problem);
            // The one exception: the file with the values goes through Set-PatchViceFile or a guarded block.
            T.Check(unguarded.Count == 0, name + " changes without asking: " + string.Join(" | ", unguarded.ToArray()));
            T.Check(script.Contains("[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]"), name + " supports -WhatIf");
            T.Check(script.Contains("Set-StrictMode -Version 2.0") && script.Contains("$ErrorActionPreference = 'Stop'"), name + " is strict");
            T.Check(script.IndexOf("Write-Host", StringComparison.Ordinal) < 0 && script.IndexOf("Start-Transcript", StringComparison.Ordinal) < 0, name + " writes no host text");
            foreach (string l in code)
                if (l.Contains("Write-") && Regex.IsMatch(l, @"\$(key|token|addresses|text|storage)\b"))
                    T.Check(false, name + " writes a key: " + l);
            T.Check(!Regex.IsMatch(script, @"[\u2018\u2019\u201C\u201D]"), name + " has no curly quotes");
            T.Check(!script.Contains("@@") && script.Replace("\r\n", "").IndexOf('\n') < 0, name + " is complete with Windows line ends");
            foreach (string alias in new string[] { "| %", "| ?", " gci ", " cd " })
                T.Check(!script.Contains(alias), name + " uses no alias " + alias);
        }

        public static void TestWalker()
        {
            List<string> u = new List<string>(), c = new List<string>();
            T.Check(Walk("a { 'x' \n", u, c) != null && Walk("\"a\n", u, c) != null && Walk(") \n", u, c) != null, "the walker sees problems");
            u.Clear();
            Walk("New-AzResourceGroup -Name x\nif ($PSCmdlet.ShouldProcess('a', 'b')) {\n New-Item x\n}\n", u, c);
            T.Check(u.Count == 1 && u[0].StartsWith("New-AzResourceGroup"), "the walker sees an unguarded change");
        }

        public static void TestAzureScript()
        {
            string s = CentralSetup.AzureScript(null);
            Common("azure", s);
            T.Check(s.Contains("[Parameter(Mandatory = $true)]\r\n    [ValidatePattern('^[a-z0-9]{3,24}$')]\r\n    [string]$StorageAccountName,"), "asks for the account");
            foreach (string need in new string[] { "'pv-status', 'pv-control', 'pv-config'", "-AllowBlobPublicAccess $false", "-EnableHttpsTrafficOnly $true", "TLS1_2",
                "Storage Blob Data Reader", "Storage Blob Data Contributor", "http://localhost", "user_impersonation", "User.Read", "PatchVice Central",
                "-Permission 'cw'", "-Permission 'r'", "New-AzStorageContainerSASToken", "StatusDrop", "ApprovalFeed", "HoldFeed", "SettingsFeed",
                "CentralStore", "CentralClientId", "CentralTenant", "PatchVice-central.json", "$SasEndDate", "-OnlyIfMissing" })
                T.Check(s.Contains(need), "azure script has " + need);
            T.Check(!s.Contains("sig=") && !s.Contains("Permission 'racwdl'"), "no key and no wide right");

            CentralSetupOptions o = new CentralSetupOptions();
            o.StorageAccount = "contosopatchvice";
            o.TenantId = "0f9e8d7c-6b5a-4938-8271-a0b1c2d3e4f5";
            o.SasEndDate = new DateTime(2027, 12, 1);
            o.AdminsGroup = "Contoso Ændring Admins";
            s = CentralSetup.AzureScript(o);
            Common("azure with values", s);
            T.Check(s.Contains("$StorageAccountName = 'contosopatchvice',") && s.Contains("$SasEndDate = '2027-12-01'") && s.Contains("'Contoso Ændring Admins'"), "values are filled in");

            foreach (string bad in new string[] { "x'; Remove-Item C:\\ #", "a\u2019b", "a\nb", "a\n", "$(x)" })
            {
                CentralSetupOptions b = new CentralSetupOptions();
                b.ReadersGroup = bad;
                bool refused = false;
                try { CentralSetup.AzureScript(b); }
                catch (ArgumentException) { refused = true; }
                T.Check(refused, "a hostile name is refused: " + bad);
            }
        }

        public static void TestShareScript()
        {
            string s = CentralSetup.ShareScript(null);
            Common("share", s);
            foreach (string need in new string[] { "[string]$Path,", "'S-1-3-0'", "'-515'", "SetAccessRuleProtection($true, $false)", "'PatchViceCentral'",
                "New-SmbShare", "StatusDrop", "ApprovalFeed", "HoldFeed", "SettingsFeed", "CentralStore", "PatchVice-central.json" })
                T.Check(s.Contains(need), "share script has " + need);
            CentralSetupOptions o = new CentralSetupOptions();
            o.SharePath = @"D:\PatchViceCentral";
            o.ShareName = "PatchViceCentral$";
            o.GroupPath = "OU=Groups,DC=contoso,DC=example";
            s = CentralSetup.ShareScript(o);
            Common("share with values", s);
            T.Check(s.Contains(@"$Path = 'D:\PatchViceCentral',") && s.Contains("'PatchViceCentral$'") && s.Contains("DC=example'"), "values are filled in");
        }
    }
}
