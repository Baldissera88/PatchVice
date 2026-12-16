namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Threading;

    // The scan that every This PC page shares: Home scans, Updates, Drivers and Software read it. Changes happen on the UI thread.
    public static class ScanState
    {
        static ScanResult current;
        static DateTime? at;
        static bool scanning;

        public static event EventHandler Changed;

        public static ScanResult Current { get { return current; } }
        public static DateTime? At { get { return at; } }
        public static bool Scanning { get { return scanning; } }

        // The PC of the last scan, or null before the first one.
        public static DeviceInfo Device { get { return current != null ? current.Device : null; } }

        // An install said that the PC must restart; true until the next scan sees the PC restarted.
        public static bool RestartNeeded;

        public static void Set(ScanResult r)
        {
            current = r;
            at = DateTime.Now;
            scanning = false;
            Raise();
        }

        public static void SetScanning(bool on)
        {
            if (scanning == on) return;
            scanning = on;
            Raise();
        }

        public static void Clear()
        {
            current = null;
            at = null;
            scanning = false;
            RestartNeeded = false;
            Raise();
        }

        // The findings that are for this PC and can be installed now (state Available).
        public static List<UpdateFinding> Available()
        {
            List<UpdateFinding> l = new List<UpdateFinding>();
            if (current == null) return l;
            foreach (UpdateFinding f in current.Findings) if (f.State == UpdateState.Available) l.Add(f);
            return l;
        }

        public static UpdateFinding FindById(string id)
        {
            if (current == null || id == null) return null;
            foreach (UpdateFinding f in current.Findings) if (f.Update != null && f.Update.Id == id) return f;
            return null;
        }

        static void Raise()
        {
            EventHandler h = Changed;
            if (h != null) h(null, EventArgs.Empty);
        }
    }

    // What a scan and the history need, behind one door: the real PC, or the demo.
    public static class PcService
    {
        // Reads this PC and the vendor catalog. Runs on a worker thread; touches no control.
        public static ScanResult Scan(bool refreshCatalog, CancellationToken cancel, Action<string> log)
        {
            if (log == null) log = delegate (string s) { };
            List<UpdateKind> kinds = PcSettings.ScanKinds();
            ScanResult r;
            if (DemoMode.Active)
            {
                log("Demo: reading a made-up " + Vendors.Name(DemoMode.Vendor) + " PC.");
                r = DemoDevice.Scan(DemoMode.Vendor, kinds, cancel);
                if (ScanState.RestartNeeded && r.Device != null) r.Device.RebootPending = true;
            }
            else
            {
                log("Reading this PC...");
                DeviceInfo d = Inventory.Read(log);
                cancel.ThrowIfCancellationRequested();
                CatalogSource src = Wiring.NewSource();
                src.ForceRefresh = refreshCatalog;
                Scanner s = Wiring.NewScanner();
                s.AllowedKinds = kinds;
                s.IncludeNotApplicable = true;
                r = s.Scan(d, src, Wiring.NewProbe(), cancel, log);
                if (!string.IsNullOrEmpty(src.LastWarning) && !r.Warnings.Contains(src.LastWarning)) r.Warnings.Add(src.LastWarning);
            }
            return Refine(r);
        }

        // Applies what the policy and the settings say to a scan: only the kinds that are wanted, no optional updates when
        // they are switched off. The counts are made again.
        public static ScanResult Refine(ScanResult r)
        {
            if (r == null || !r.Supported || r.Error != null) return r;
            List<UpdateFinding> keep = new List<UpdateFinding>();
            bool optional = PcSettings.IncludeOptional;
            foreach (UpdateFinding f in r.Findings)
            {
                if (f.Update == null) continue;
                if (f.Update.Kind != UpdateKind.Other && !Policy.AllowsKind(f.Update.Kind)) continue;
                if (f.Update.Kind == UpdateKind.Other && Policy.AllowedKindList != null) continue;
                if (!optional && f.State == UpdateState.Available && f.Update.Severity == Severity.Optional) continue;
                keep.Add(f);
            }
            r.Findings = keep;
            Recount(r);
            return r;
        }

        public static void Recount(ScanResult r)
        {
            r.CountByState.Clear();
            r.AvailableByKind.Clear();
            r.AvailableCount = 0;
            foreach (UpdateFinding f in r.Findings)
            {
                int n;
                r.CountByState[f.State] = r.CountByState.TryGetValue(f.State, out n) ? n + 1 : 1;
                if (f.State == UpdateState.Available)
                {
                    r.AvailableByKind[f.Update.Kind] = r.AvailableByKind.TryGetValue(f.Update.Kind, out n) ? n + 1 : 1;
                    r.AvailableCount++;
                }
            }
        }

        // The install history of this PC, newest first.
        public static List<HistoryEntry> ReadHistory(int max)
        {
            if (DemoMode.Active) return Trim(DemoDevice.History(DemoMode.Vendor), max);
            try { return Wiring.NewHistory().Read(max); }
            catch (Exception) { return new List<HistoryEntry>(); }
        }

        static List<HistoryEntry> Trim(List<HistoryEntry> l, int max)
        {
            if (l.Count > max) l.RemoveRange(max, l.Count - max);
            return l;
        }

        // When the user of this app last asked Windows to restart (Restart now on Home, Updates or Smart updates). The watch that stops a
        // vendor installer's own restart leaves a restart alone that the user asked for just now.
        static long userRestartTicks;
        public const int UserRestartMinutes = 2;

        public static void NoteUserRestart(DateTime at) { System.Threading.Interlocked.Exchange(ref userRestartTicks, at.Ticks); }

        public static bool UserRestartAsked(DateTime now)
        {
            long t = System.Threading.Interlocked.Read(ref userRestartTicks);
            if (t == 0) return false;
            DateTime at = new DateTime(t);
            return at <= now.AddSeconds(5) && now - at <= TimeSpan.FromMinutes(UserRestartMinutes);
        }

        // Asks Windows to restart in 30 seconds, with a comment. Returns null when it worked, else a sentence.
        public static string RestartWindows()
        {
            if (DemoMode.Active) return null;
            NoteUserRestart(DateTime.Now);
            try
            {
                string exe = PatchProcessRules.ResolveSystemTool("shutdown.exe");
                System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(exe, "/r /t 30 /c \"PatchVice: restarting to finish the updates\"");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                System.Diagnostics.Process.Start(psi);
                return null;
            }
            catch (Exception ex) { return "Windows could not be asked to restart: " + ex.Message; }
        }

        // Stops a restart that RestartWindows started (shutdown /a).
        public static string AbortRestart()
        {
            if (DemoMode.Active) return null;
            try
            {
                string exe = PatchProcessRules.ResolveSystemTool("shutdown.exe");
                System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(exe, "/a");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                System.Diagnostics.Process.Start(psi);
                return null;
            }
            catch (Exception ex) { return "The restart could not be stopped: " + ex.Message; }
        }

        // Starts PatchVice again as an administrator. Returns null when the request was made, else a sentence.
        public static string RestartAsAdmin()
        {
            try
            {
                System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(AppInfo.Location);
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                System.Diagnostics.Process.Start(psi);
                return null;
            }
            catch (System.ComponentModel.Win32Exception) { return "The administrator prompt was cancelled."; }
            catch (Exception ex) { return "PatchVice could not start as an administrator: " + ex.Message; }
        }
    }
}
