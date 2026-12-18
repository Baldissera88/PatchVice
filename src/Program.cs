using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PatchVice
{
    // Runs the command line mode when the class PatchVice.Cli is in the build. It is found by name, so that this file compiles
    // without it. The class needs "public static bool Handles(string[] args)" (true for /scan, /install, /detect and the like)
    // and "public static int Run(string[] args)" (the exit code). Run makes its own console (AttachConsole) and sets
    // Services.Http when it needs the network; the exe is a Windows application, not a console one.
    static class CliBridge
    {
        public static bool TryRun(string[] args, out int exitCode)
        {
            exitCode = 0;
            if (args == null || args.Length == 0) return false;
            Type cli = typeof(Program).Assembly.GetType("PatchVice.Cli", false);
            if (cli == null) return false;
            System.Reflection.MethodInfo handles = cli.GetMethod("Handles", new Type[] { typeof(string[]) });
            System.Reflection.MethodInfo run = cli.GetMethod("Run", new Type[] { typeof(string[]) });
            if (handles == null || run == null) return false;
            try
            {
                if (!(bool)handles.Invoke(null, new object[] { args })) return false;
                Services.Http = new WebHttp();
                exitCode = (int)run.Invoke(null, new object[] { args });
            }
            catch (System.Reflection.TargetInvocationException ex)
            {
                Exception inner = ex.InnerException ?? ex;
                Telemetry.Crash(inner);
                exitCode = 2;
            }
            return true;
        }
    }

    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        public static StartOptions Options = new StartOptions();

        static Icon icon;
        static bool iconLoaded;

        // The icon of the program, from the resource, or null.
        public static Icon AppIcon()
        {
            if (iconLoaded) return icon;
            iconLoaded = true;
            try
            {
                using (System.IO.Stream s = typeof(Program).Assembly.GetManifestResourceStream("PatchVice.ico"))
                {
                    if (s != null) icon = new Icon(s);
                }
            }
            catch (Exception) { }
            return icon;
        }

        [STAThread]
        static void Main(string[] args)
        {
            Wiring.UseWindowsSources();
            AppDomain.CurrentDomain.UnhandledException += delegate (object sender, UnhandledExceptionEventArgs e)
            {
                Exception ex = e.ExceptionObject as Exception;
                Telemetry.Crash(ex);
                MessageBox.Show(ex != null ? ex.ToString() : "Unknown error", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            };
            // The helper of an update: a copy of this program that closes PatchVice, installs the new one and starts it again.
            if (args != null && args.Length > 0 && args[0] == "--apply-update")
            {
                try { Application.EnableVisualStyles(); } catch (InvalidOperationException) { }
                Environment.ExitCode = UpdateHelper.Apply(args);
                return;
            }
            // The command line for Intune and Configuration Manager (PatchVice.exe /scan, /install, /detect): no window.
            int cliCode;
            if (CliBridge.TryRun(args, out cliCode))
            {
                Environment.ExitCode = cliCode;
                return;
            }
            // From the installed PatchVice.exe (Program Files) the window runs from a copy in the user's own folder, so that an update can
            // replace the installed file while the window is open. Any problem: the window runs in place, as before. The portable exe
            // (not under Program Files) runs in place.
            AppLaunch launch = AppLaunch.Parse(args);
            Options = StartOptions.Parse(launch.Args);
            // Run as administrator, the copy is made in the admin folder (%ProgramData%\PatchVice\Smart\Run), never in the user's folder.
            string[] programFiles = AppShadow.ProgramFilesFolders();
            bool elevated = ShadowSafety.IsElevated();
            AppShadowWhy why = AppShadowRules.Decide(args, AppInfo.RunningLocation, programFiles, Options.Shot != null);
            if (AppShadowRules.MakesCopy(why))
            {
                string copyPath;
                if (AppShadow.TryRelaunchHere(launch.Args, elevated, out copyPath)) return;
            }
            else if (why == AppShadowWhy.AlreadyCopy)
            {
                // A copy of the user's folder started as an administrator: the installed exe takes over, this one leaves.
                if (ShadowSafety.IsMisplacedElevatedCopy(elevated, AppInfo.RunningLocation, ShadowSafety.AdminFolder))
                {
                    if (!AppShadow.StartInstalledInstead(launch.Args))
                        MessageBox.Show("This copy of PatchVice is in your own folder and does not run as administrator. Start PatchVice from the Start menu.", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                // The installed file is what Location names: the updater, the tasks, the shortcuts and the links use it.
                AppInfo.OriginOverride = AppShadowRules.Origin(AppInfo.RunningLocation, launch.Origin, NotifyProbe.InstalledFromRegistry(), programFiles);
            }
            // A screenshot run changes nothing: no setting is written.
            Settings.ReadOnly = Options.Shot != null;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate { Updates.CleanUp(); });
            if (Environment.OSVersion.Platform == PlatformID.Win32NT && Environment.OSVersion.Version.Major >= 6)
                try { SetProcessDPIAware(); } catch (Exception) { }
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
            }
            catch (InvalidOperationException) { }
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) Dpi.Scale = Math.Max(1f, g.DpiX / 96f);
            }
            catch (Exception) { }
            Fonts.Init();
            if (Options.Scale != null) ShotScale.Apply(Options.Scale);
            // A screenshot run does not read the saved theme: the default one, unless --theme is given.
            Theme.Override = Options.Theme ?? (Options.Shot != null ? Palettes.Default : null);
            Services.Http = new WebHttp();
            Application.ThreadException += delegate (object sender, System.Threading.ThreadExceptionEventArgs e)
            {
                Telemetry.Crash(e.Exception);
                MessageBox.Show(e.Exception.Message, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            };
            // Usage data: off until the user turns it on. The shell and the pages count through Usage.Count.
            Telemetry.ShotMode = Options.Shot != null;
            Telemetry.ShotDemo = Options.Shot != null;
            Telemetry.Gate = delegate { return UpdateGate.ForThisDevice(Options.Shot != null, true); };
            Usage.Counter = Telemetry.Count;
            Telemetry.Start();
            using (MainForm f = new MainForm(Options)) Application.Run(f);
            Telemetry.Exit();
        }
    }
}
