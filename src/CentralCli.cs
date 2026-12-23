namespace PatchVice
{
    using System;
    using System.IO;
    using System.Threading;

    // PatchVice.exe /central [/status]                 where the central store is, whether it can be read, and the role
    // PatchVice.exe /central /setup azure|share /out <file>   write the setup script; PatchVice does not run it
    public static class CentralCli
    {
        public static bool Handles(string[] args)
        {
            if (args == null || args.Length == 0) return false;
            return Word(args[0]) == "central";
        }

        public static string Usage()
        {
            return "  PatchVice.exe /central [/status]   where the central store is, whether it can be read and your role\r\n" +
                   "  PatchVice.exe /central /setup azure|share /out <file>\r\n" +
                   "                                             writes the PowerShell script that sets up a store; read it, then run it\r\n" +
                   CustomerReportCli.Usage + "\r\n" + // 1.6 (R)
                   CentralPauseCli.Usage() + "\r\n" + // 1.6 (P)
                   "  PatchVice.exe /central /alerts   send the alerts that are new, for a scheduled task"; // 1.6 (A)
        }

        // What /status needs; tests replace all of it.
        public sealed class Deps
        {
            public Func<string> Store;
            // The store at a location. Null when it is an Azure store and nobody is signed in.
            public Func<string, ICentralStore> Open;
            // Graph with the Intune sign-in, or null.
            public Func<IAdminGraph> Graph;
            public IFolderRights Rights;
            public Func<Action<string>, int> Alerts; // 1.6 (A)

            public static Deps Real()
            {
                Deps d = new Deps();
                d.Alerts = delegate (Action<string> say) { return AlertRunner.Run(AlertDeps.Real(), say); }; // 1.6 (A)
                d.Store = CentralSettingsKeys.CurrentStore;
                d.Open = delegate (string location)
                {
                    // Only a saved sign-in is used: a command line run opens no browser.
                    if (CentralLocation.KindOf(location) == CentralLocationKind.Azure && (SignInConfig.Disabled || CentralAuth.Restore(null) == null)) return null;
                    return CentralLocation.Open(location, CentralAuth.Token, null);
                };
                d.Graph = delegate
                {
                    if (SignInConfig.Disabled) return null;
                    Account a = SignInConfig.NewAccount();
                    if (!a.TryRestore()) return null;
                    // 1.5 review: the groups of another account say nothing about the account the store is used with.
                    return CentralAuth.SamePerson(a, CentralAuth.Current) ? new AdminGraphClient(new GraphClient(a)) : null;
                };
                return d;
            }
        }

        public static int Run(string[] args, Action<string> say)
        {
            return Run(args, Deps.Real(), say);
        }

        public static int Run(string[] args, Deps deps, Action<string> say)
        {
            if (args.Length > 1 && Word(args[1]) == "report") return CustomerReportCli.Run(args, deps, say); // 1.6 (R)
            if (CentralPauseCli.Handles(args)) return CentralPauseCli.Run(args, deps, say, DateTime.Now); // 1.6 (P)
            string setup = null, outFile = null;
            for (int i = 1; i < args.Length; i++)
            {
                string name = Word(args[i]);
                string next = i + 1 < args.Length ? args[i + 1] : null;
                if (name == "status") continue;
                // 1.6 (A): alone, so that a typing mistake never sends a message.
                if (name == "alerts")
                {
                    if (args.Length != 2) return Fail(say, "/alerts goes alone after /central.");
                    return deps.Alerts(say);
                }
                if (name == "setup")
                {
                    if (next == null || (Word(next) != "azure" && Word(next) != "share")) return Fail(say, "/setup needs azure or share.");
                    setup = Word(next);
                    i++;
                }
                else if (name == "out")
                {
                    if (next == null) return Fail(say, "/out needs the file to write.");
                    outFile = next;
                    i++;
                }
                else return Fail(say, "PatchVice does not know \"" + args[i] + "\" after /central.");
            }
            if (setup != null) return WriteScript(setup, outFile, say);
            if (outFile != null) return Fail(say, "/out goes with /setup.");
            return Status(deps, say);
        }

        static int WriteScript(string kind, string outFile, Action<string> say)
        {
            if (string.IsNullOrWhiteSpace(outFile)) return Fail(say, "/setup needs /out <file>.");
            if (!outFile.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)) return Fail(say, "Give the file a name that ends in .ps1.");
            string script = kind == "azure" ? CentralSetup.AzureScript(null) : CentralSetup.ShareScript(null);
            try
            {
                CentralGuide.WriteScript(outFile, script); // 1.6 (W)
            }
            catch (Exception ex) { say("PatchVice: the script could not be written: " + ex.Message); return PatchCli.ExitFailed; }
            say("The setup script was written to " + outFile + ". Read it, then run it in PowerShell with -WhatIf first.");
            return PatchCli.ExitOk;
        }

        static int Status(Deps deps, Action<string> say)
        {
            string location = deps.Store();
            if (string.IsNullOrEmpty(location))
            {
                say("No central store is set. Set the policy CentralStore, or set it in PatchVice.");
                return PatchCli.ExitFailed;
            }
            CentralLocationKind kind = CentralLocation.KindOf(location);
            // The address is not repeated when it cannot be used: it may carry a key.
            if (kind == CentralLocationKind.Invalid)
            {
                say("The address of the central store cannot be used. " + CentralLocation.WhatIsAllowed);
                return PatchCli.ExitFailed;
            }
            say("Central store: " + location);
            try
            {
                ICentralStore store = deps.Open(location);
                if (store == null)
                {
                    say("Not signed in to the storage account. Sign in to the central store in PatchVice first.");
                    return PatchCli.ExitFailed;
                }
                IAdminGraph graph = kind == CentralLocationKind.Azure && deps.Graph != null ? deps.Graph() : null;
                CentralRoleResult r = CentralRoles.Detect(store, graph, deps.Rights, CancellationToken.None);
                say("Role: " + CentralRoleResult.Name(r.Role));
                say(r.HowFound);
                return r.Role == CentralRole.None ? PatchCli.ExitFailed : PatchCli.ExitOk;
            }
            catch (CentralException ex) { say(ex.Message); }
            catch (GraphException ex) { say(ex.Message); }
            return PatchCli.ExitFailed;
        }

        static int Fail(Action<string> say, string why)
        {
            say("PatchVice: " + why);
            say(Usage());
            return PatchCli.ExitFailed;
        }

        static string Word(string a)
        {
            return (a ?? "").Trim().TrimStart('-', '/').ToLowerInvariant();
        }
    }
}
