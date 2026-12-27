namespace PatchVice
{
    using System;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Text;

    // The command line door of PatchVice.exe (/scan, /detect, /install, /help). Program.Main finds this class by name.
    // The program is a Windows application, so Run attaches the console of the parent (cmd, PowerShell, or the Intune agent's pipes).
    public static class Cli
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool AttachConsole(int processId);

        static readonly string[] Words = { "notify", "scan", "install", "detect", "help", "?", "h", "agent", "register", "unregister", "smartstatus", "smartreset", "restartnotices", "version", "provision", "serviceconfig", "biossettings", "rollback", "compare", "switch", "secureboot", "fleetholds", "approvals", "central", "updatetiming", "exportsettings" }; // 1.5 (A) // 1.5.1 // 1.6.3

        // True when the first argument is one of the command line modes: /scan /install /detect /help /? (also - and -- forms).
        public static bool Handles(string[] args)
        {
            if (args == null || args.Length == 0) return false;
            string a = (args[0] ?? "").Trim();
            string name;
            if (a.StartsWith("--", StringComparison.Ordinal)) name = a.Substring(2);
            else if (a.StartsWith("/", StringComparison.Ordinal) || a.StartsWith("-", StringComparison.Ordinal)) name = a.Substring(1);
            else return false;
            int cut = name.IndexOfAny(new char[] { '=', ':' });
            if (cut >= 0) name = name.Substring(0, cut);
            return Array.IndexOf(Words, name.ToLowerInvariant()) >= 0;
        }

        // Runs the command and returns the exit code (see PatchCli).
        // /notify: the tray and notices of Smart updates in the user's session (no console).
        static bool IsNotify(string[] args)
        {
            if (args == null || args.Length == 0) return false;
            string a = (args[0] ?? "").Trim().TrimStart('-', '/').ToLowerInvariant();
            return a == "notify";
        }

        static bool IsMode(string[] args, string name)
        {
            if (args == null || args.Length == 0) return false;
            return (args[0] ?? "").Trim().TrimStart('-', '/').ToLowerInvariant() == name;
        }

        public static int Run(string[] args)
        {
            if (IsNotify(args)) return SmartNotify.Run(args);
            try { AttachConsole(-1); }
            catch (Exception) { }
            Reopen();
            if (IsMode(args, "serviceconfig")) { int serviceCode = SvcConfigCli.Run(Say); Flush(); return serviceCode; }
            CliDeps deps = Wiring.NewCliDeps();
            deps.Smart = delegate (CliMode m) { return SmartCli.Run(m, Say); };
            deps.VersionLine = AppVersionLine.Here;
            deps.Rollback = delegate (CliArgs ra) { return RollbackCli.Run(ra, Say, RollbackCli.NewService(), Wiring.NewHistory()); };
            if (FleetHoldCli.Handles(args)) { int holdCode = FleetHoldCli.Run(args, Say); Flush(); return holdCode; }
            if (ApprovalCli.Handles(args)) { int approvalCode = ApprovalCli.Run(args, Say); Flush(); return approvalCode; } // 1.5 (A)
            if (UpdateTimingCli.Handles(args)) { int timingCode = UpdateTimingCli.Run(args, Say); Flush(); return timingCode; } // 1.5.1
            if (SmartExportCli.Handles(args)) { int exportCode = SmartExportCli.Run(args, Say); Flush(); return exportCode; } // 1.6.3
            // 1.5 (D1): the central store
            if (CentralCli.Handles(args)) { int centralCode = CentralCli.Run(args, Say); Flush(); return centralCode; }
            // 1.4 (C): /compare and /switch
            if (CompareCli.Handles(args)) { int compareCode = CompareCli.Run(args, CompareDeps.Real(), Say, SmartConflictsReal.ThisVendor()); Flush(); return compareCode; }
            if (ProvisionCli.Handles(args)) { int provisionCode = ProvisionCli.Run(args, deps, Say); Flush(); return provisionCode; }
            CliArgs parsed = PatchCli.Parse(args);
            if (parsed.Error == null && parsed.Mode == CliMode.Install && !Wiring.IsAdmin)
            {
                Say("Installing needs administrator rights. Start PatchVice from an elevated prompt, or let Intune or Configuration Manager run it as SYSTEM.");
                return PatchCli.ExitFailed;
            }
            string[] allowed = Policy.AllowedKindList;
            if (parsed.Error == null && allowed != null && allowed.Length == 0 && (parsed.Mode == CliMode.Install || parsed.Mode == CliMode.Detect))
            {
                Say("Your administrator allows no kind of update (AllowedKinds), so there is nothing to do.");
                return PatchCli.ExitOk;
            }
            if (parsed.Error == null && parsed.Mode == CliMode.Agent)
            {
                // From the installed file, the agent runs from a copy, so that an update can replace PatchVice.exe while a cycle runs.
                if (parsed.FromShadow) AppInfo.OriginOverride = ShadowRules.ResolveOrigin(AppInfo.RunningLocation, parsed.ShadowOrigin, AppShadow.ProgramFilesFolders(), NotifyProbe.InstalledFromRegistry());
                else if (Wiring.IsAdmin)
                {
                    int shadowCode;
                    string copyPath;
                    if (AgentShadow.TryRelaunchHere(args, out shadowCode, out copyPath))
                    {
                        // The launcher ends here, so that it does not hold the installed exe. The result is in the status (/smartstatus).
                        Say("Handed over to " + copyPath);
                        return shadowCode;
                    }
                }
            }
            int code = PatchCli.Run(args, deps);
            Flush();
            return code;
        }

        static void Say(string text)
        {
            Console.WriteLine(text);
            Flush();
        }

        // A Windows application has no console streams until it attaches one; open them again so that Console.WriteLine reaches them.
        static void Reopen()
        {
            try
            {
                StreamWriter o = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
                o.AutoFlush = true;
                Console.SetOut(o);
                StreamWriter e = new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false));
                e.AutoFlush = true;
                Console.SetError(e);
            }
            catch (Exception) { }
        }

        static void Flush()
        {
            try { Console.Out.Flush(); }
            catch (Exception) { }
        }
    }
}
