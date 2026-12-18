namespace PatchVice
{
    using System;
    using System.Collections.Generic;

    // Made-up data for --demo and --shot: a Dell, HP or Lenovo PC with its vendor tool, run through the real engine.
    public static class VendorCompareDemo
    {
        sealed class DemoReg : IConflictRegistry
        {
            public Dictionary<string, object> V = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            public object Get(string path, string name) { object v; return V.TryGetValue(path + "|" + name, out v) ? v : null; }
            public List<string> ValueNames(string path)
            {
                List<string> l = new List<string>();
                foreach (string k in V.Keys) if (k.StartsWith(path + "|", StringComparison.OrdinalIgnoreCase)) l.Add(k.Substring(path.Length + 1));
                return l;
            }
            public bool KeyExists(string path) { foreach (string k in V.Keys) if (k.StartsWith(path, StringComparison.OrdinalIgnoreCase)) return true; return false; }
        }

        sealed class DemoTaskNames : IConflictTasks
        {
            public List<string> L = new List<string>();
            public List<string> Names() { return L; }
        }

        sealed class DemoApps : IConflictApps
        {
            public List<InstalledApp> L = new List<InstalledApp>();
            public List<InstalledApp> Apps() { return L; }
        }

        sealed class DemoFiles : IVendorFiles
        {
            public List<string> Present = new List<string>();
            public bool FileExists(string path) { return Present.Contains(path); }
            public bool DirExists(string path) { return false; }
            public string ReadText(string path, int maxBytes) { return null; }
            public List<string> Files(string folder, string pattern, int max) { return new List<string>(); }
            public string FileVersion(string path) { return Present.Contains(path) ? "5.4.0" : null; }
            public string MakeWorkFolder(bool admin) { return null; }
            public void DeleteFolder(string path) { }
        }

        sealed class DemoTasks : ITaskControl
        {
            public Dictionary<string, bool> T = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            public List<SwitchTask> List()
            {
                List<SwitchTask> l = new List<SwitchTask>();
                foreach (KeyValuePair<string, bool> kv in T) { SwitchTask t = new SwitchTask(); t.Path = kv.Key; t.Enabled = kv.Value; l.Add(t); }
                return l;
            }
            public bool SetEnabled(string path, bool enabled, out string error) { error = null; T[path] = enabled; return true; }
        }

        sealed class DemoServices : IServiceControl
        {
            public Dictionary<string, string> S = new Dictionary<string, string>();
            public string StartType(string name) { string v; return S.TryGetValue(name, out v) ? v : null; }
            public bool SetStartType(string name, string startType, out string error) { error = null; S[name] = startType; return true; }
        }

        sealed class DemoStore : ISwitchStore
        {
            public string Text;
            public string Read() { return Text; }
            public void Write(string text) { Text = text; }
            public void Delete() { Text = null; }
        }

        static InstalledApp App(string name, string key, string publisher, string version)
        {
            InstalledApp a = new InstalledApp();
            a.Name = name; a.Key = key; a.Publisher = publisher; a.Version = version;
            return a;
        }

        // The tool that the demo PC has, with its settings and tasks, behind the same interfaces as the real PC.
        public static CompareDeps Demo(Vendor vendor)
        {
            CompareDeps d = new CompareDeps();
            DemoReg reg = new DemoReg();
            DemoTaskNames tn = new DemoTaskNames();
            DemoApps apps = new DemoApps();
            DemoFiles files = new DemoFiles();
            DemoTasks tasks = new DemoTasks();
            DemoServices sv = new DemoServices();
            VendorEnv env = new VendorEnv();
            env.Admin = true;
            env.ThisVendor = vendor;
            tasks.T[@"\Microsoft\Windows\Defrag\ScheduledDefrag"] = true;
            if (vendor == Vendor.Dell)
            {
                files.Present.Add(@"C:\Program Files\Dell\CommandUpdate\dcu-cli.exe");
                apps.L.Add(App("Dell Command | Update for Windows Universal", "{6B5E1D8D-4A4F-4C8F-A0B0-3A5E2F7C1D11}", "Dell Inc.", "5.4.0"));
                string sched = @"SOFTWARE\Dell\UpdateService\Clients\CommandUpdate\Preferences\Settings\Schedule";
                reg.V[sched + "|ScheduleMode"] = "Weekly";
                reg.V[sched + "|AutomationMode"] = "DownloadInstallAndNotify";
                string gen = @"SOFTWARE\Dell\UpdateService\Clients\CommandUpdate\Preferences\Settings\General";
                reg.V[gen + "|UpdateType"] = "bios,firmware,driver";
                reg.V[gen + "|UpdateSeverity"] = "security,critical,recommended";
                tn.L.Add(@"\Dell\CommandUpdate\Dell Command Update");
                tn.L.Add(@"\Dell\CommandUpdate\Dell Command Update Daily scan");
                tasks.T[@"\Dell\CommandUpdate\Dell Command Update"] = true;
                tasks.T[@"\Dell\CommandUpdate\Dell Command Update Daily scan"] = true;
                sv.S[VendorSwitch.DellServiceName] = "delayed-auto";
            }
            else if (vendor == Vendor.HP)
            {
                files.Present.Add(@"C:\HPIA\HPImageAssistant.exe");
                apps.L.Add(App("HP Support Assistant", "{A8D1E0C4-62A1-4E4F-9B30-6A0E4F0C2B77}", "HP Inc.", "9.20.14"));
                tn.L.Add(@"\HP\HPIA Weekly Analyze");
                tasks.T[@"\HP\HPIA Weekly Analyze"] = true;
            }
            else
            {
                files.Present.Add(@"C:\Program Files (x86)\Lenovo\ThinInstaller\ThinInstaller.exe");
                apps.L.Add(App("Lenovo System Update", "{4F3D2A10-9C6B-4D0E-8E55-2B7C1A9F0D33}", "Lenovo", "5.08.02.25"));
                apps.L.Add(App("Lenovo Commercial Vantage", "E046963F.LenovoSettingsforEnterprise_k1h2ywk1493x8", "Lenovo", "20.2.11"));
                reg.V[@"SOFTWARE\WOW6432Node\Lenovo\System Update\Preferences\UserSettings\Scheduler|SchedulerFreq"] = "WEEKLY";
                reg.V[@"SOFTWARE\Policies\Lenovo\Commercial Vantage|AutoUpdateEnabled"] = 1;
                tn.L.Add(@"\TVT\TVSUUpdateTask");
                tn.L.Add(@"\Lenovo\Vantage\Schedule\VantageUpdateCheck");
                tasks.T[@"\TVT\TVSUUpdateTask"] = true;
                tasks.T[@"\Lenovo\Vantage\Schedule\VantageUpdateCheck"] = true;
            }
            d.Env = env;
            d.Files = files;
            d.Runner = null;
            d.Registry = reg;
            d.TaskNames = tn;
            d.Apps = apps;
            d.Tasks = tasks;
            d.Services = sv;
            d.Store = new DemoStore();
            d.Admin = true;
            d.ReadOnly = false;
            d.ServicesAllowed = false;
            d.Version = AppInfo.Version;
            d.Now = delegate { return new DateTime(2026, 3, 5, 10, 30, 0); };
            return d;
        }

        static UpdateFinding F(Vendor v, string id, string title, string version, UpdateKind kind, UpdateState state, string installed, string reason)
        {
            UpdateFinding f = new UpdateFinding();
            f.Update = new CatalogUpdate();
            f.Update.Vendor = v;
            f.Update.Id = id;
            f.Update.Title = title;
            f.Update.Version = version;
            f.Update.Kind = kind;
            f.State = state;
            f.InstalledVersion = installed;
            f.Reason = reason;
            return f;
        }

        static VendorItem V(string id, string title, string version, UpdateKind kind, string urgency)
        {
            VendorItem i = new VendorItem();
            i.Id = id; i.Title = title; i.Version = version; i.Kind = kind; i.Urgency = urgency;
            return i;
        }

        public static string ToolName(Vendor v)
        {
            return v == Vendor.Dell ? "Dell Command Update" : v == Vendor.HP ? "HP Image Assistant" : "Lenovo Thin Installer";
        }

        // The comparison of the demo PC: the real engine over made-up lists.
        public static CompareResult Result(Vendor vendor)
        {
            List<UpdateFinding> pv = new List<UpdateFinding>();
            VendorReport rep = new VendorReport();
            rep.Vendor = vendor;
            rep.ToolName = ToolName(vendor);
            rep.Ran = true;
            rep.At = new DateTime(2026, 3, 5, 10, 30, 0);
            if (vendor == Vendor.Dell)
            {
                Vendor d = Vendor.Dell;
                string[][] both =
                {
                    new string[] { "RYKP3", "Dell Latitude 7440 System BIOS", "1.12.0", "B" },
                    new string[] { "NX92P", "Intel Wi-Fi 6E AX211 Wireless Driver", "23.60.0.5", "D" },
                    new string[] { "9T3XD", "Intel Management Engine Components Installer", "2442.8.6.0", "D" },
                    new string[] { "D5VW8", "Realtek High Definition Audio Driver", "6.0.9650.1", "D" },
                    new string[] { "K8M2R", "Intel Iris Xe Graphics Driver", "31.0.101.5186", "D" },
                    new string[] { "V42FJ", "Intel Serial IO Driver", "30.100.2418.6", "D" },
                    new string[] { "QH44C", "Dell Thunderbolt Dock WD22TB4 Firmware", "1.0.25", "K" },
                    new string[] { "HG7P1", "Intel Bluetooth Driver", "23.60.0.2", "D" },
                    new string[] { "C6N0W", "Realtek PCIe Card Reader Driver", "10.0.22621.21357", "D" },
                    new string[] { "T3L9Y", "Dell Touchpad Driver", "19.5.19.4", "D" },
                    new string[] { "ZP10B", "Intel Chipset Device Software", "10.1.19444.8378", "D" }
                };
                foreach (string[] b in both)
                {
                    UpdateKind k = b[3] == "B" ? UpdateKind.Bios : b[3] == "K" ? UpdateKind.Dock : UpdateKind.Driver;
                    pv.Add(F(d, b[0], b[1], b[2], k, UpdateState.Available, null, null));
                    rep.Items.Add(V(b[0], b[1], b[2], k, k == UpdateKind.Bios ? "Recommended" : "Urgent"));
                }
                pv.Add(F(d, "M5R7J", "Intel Smart Sound Technology Driver", "10.29.0.9071", UpdateKind.Driver, UpdateState.Available, null, null));
                pv.Add(F(d, "W2K8N", "Dell Power Manager Service", "3.17.0", UpdateKind.Software, UpdateState.Available, null, null));
                pv.Add(F(d, "J90LQ", "Dell Peripheral Manager", "2.0.1", UpdateKind.Software, UpdateState.Available, null, null));
                pv.Add(F(d, "7PL2K", "Dell Optimizer", "6.1.1020.0", UpdateKind.Software, UpdateState.UpToDate, "6.1.1020.0", null));
                rep.Items.Add(V("7PL2K", "Dell Optimizer", "6.0.1005.0", UpdateKind.Software, "Optional"));
            }
            else if (vendor == Vendor.HP)
            {
                Vendor h = Vendor.HP;
                pv.Add(F(h, "sp153612", "HP Elite Mobile Workstation System BIOS", "01.15.00", UpdateKind.Bios, UpdateState.Available, "01.12.00", null));
                pv.Add(F(h, "sp151047", "Intel Graphics Driver", "31.0.101.5186", UpdateKind.Driver, UpdateState.Available, "31.0.101.4502", null));
                pv.Add(F(h, "sp150988", "Intel Wi-Fi 6E AX211 Driver", "23.60.0.5", UpdateKind.Driver, UpdateState.Available, "23.40.0.4", null));
                pv.Add(F(h, "sp152210", "Realtek Audio Driver", "6.0.9700.1", UpdateKind.Driver, UpdateState.Available, "6.0.9650.1", null));
                pv.Add(F(h, "sp149770", "HP Wolf Security Update", "11.1.3", UpdateKind.Software, UpdateState.Available, "10.9.2", null));
                pv.Add(F(h, "sp149002", "HP Hotkey Support", "9.4.1", UpdateKind.Software, UpdateState.UpToDate, "9.6.0", null));
                rep.Items.Add(V("sp153612", "HP Elite Mobile Workstation System BIOS", "01.15.00 Rev.A", UpdateKind.Bios, "Recommended"));
                rep.Items.Add(V("sp151047", "Intel Graphics Driver", "31.0.101.5186", UpdateKind.Driver, "Critical"));
                rep.Items.Add(V("sp150988", "Intel Wi-Fi 6E AX211 Driver", "23.60.0.5", UpdateKind.Driver, "Recommended"));
                rep.Items.Add(V("sp152210", "Realtek Audio Driver", "6.0.9650.1", UpdateKind.Driver, "Recommended"));
                rep.Items.Add(V("sp149002", "HP Hotkey Support", "9.4.1", UpdateKind.Software, "Optional"));
                rep.Items.Add(V("sp151999", "HP Smart Sense", "5.0.3", UpdateKind.Software, "Optional"));
            }
            else
            {
                Vendor l = Vendor.Lenovo;
                pv.Add(F(l, "n3zuj29w", "ThinkPad T14 Gen 4 BIOS Update", "1.43", UpdateKind.Bios, UpdateState.Available, "1.40", null));
                pv.Add(F(l, "r1xku43w", "Intel Wi-Fi 6E AX211 Driver", "23.60.0.5", UpdateKind.Driver, UpdateState.Available, "23.40.0.4", null));
                pv.Add(F(l, "r1ihv07w", "ThinkPad Thunderbolt 4 Dock Firmware", "2.1.0", UpdateKind.Dock, UpdateState.Available, "2.0.4", null));
                pv.Add(F(l, "r1gl0cw", "Intel Chipset Driver", "10.1.19444.8378", UpdateKind.Driver, UpdateState.Available, "10.1.19284.8167", null));
                pv.Add(F(l, "r1fw99w", "Lenovo Dock Manager", "1.0.5", UpdateKind.Software, UpdateState.Available, null, null));
                pv.Add(F(l, "r1mn12w", "Fibocom WWAN Driver", "1.0.9", UpdateKind.Driver, UpdateState.NotApplicable, null, "This PC has no mobile broadband modem."));
                rep.Items.Add(V("n3zuj29w", "ThinkPad T14 Gen 4 BIOS Update", "1.43", UpdateKind.Bios, null));
                rep.Items.Add(V("r1xku43w", "Intel Wi-Fi 6E AX211 Driver", "23.60.0.5", UpdateKind.Driver, null));
                rep.Items.Add(V("r1ihv07w", "ThinkPad Thunderbolt 4 Dock Firmware", "2.0.9", UpdateKind.Dock, null));
                rep.Items.Add(V("r1gl0cw", "Intel Chipset Driver", "10.1.19444.8378", UpdateKind.Driver, null));
                rep.Items.Add(V("r1mn12w", "Fibocom WWAN Driver", "1.0.9", UpdateKind.Driver, null));
                rep.Items.Add(V("r1vp03w", "Lenovo Vantage Service", "3.14.2", UpdateKind.Software, null));
            }
            CompareContext ctx = new CompareContext();
            ctx.Vendor = vendor;
            ctx.ToolName = rep.ToolName;
            ctx.Now = rep.At;
            return VendorCompareEngine.Compare(rep, pv, ctx);
        }
    }
}
