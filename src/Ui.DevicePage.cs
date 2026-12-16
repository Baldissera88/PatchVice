namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using System.Windows.Forms;

    // Names of the handoffs between the This PC pages.
    public static class PcHandoff
    {
        public const string Scan = "scan";
        public const string InstallRecommended = "install-recommended";
        public const string ShowUpdate = "show-update";
    }

    // What Home, Updates, Drivers and Software share: the scan of this PC (made once, kept in ScanState), the reports and the notes
    // about read only mode and administrator rights.
    public abstract class PcPage : ToolPage
    {
        readonly EventHandler changed;
        bool preloaded;

        protected PcPage()
        {
            changed = delegate
            {
                if (IsDisposed) return;
                try
                {
                    if (IsHandleCreated && InvokeRequired) BeginInvoke((MethodInvoker)delegate { if (!IsDisposed) OnScanChanged(); });
                    else OnScanChanged();
                }
                catch (InvalidOperationException) { }
            };
            ScanState.Changed += changed;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) ScanState.Changed -= changed;
            base.Dispose(disposing);
        }

        // The shared scan changed (a scan began, ended or was cleared). Runs on the UI thread.
        protected virtual void OnScanChanged() { }

        protected ScanResult Scan { get { return ScanState.Current; } }

        protected bool Demo { get { return DemoMode.Active || (Host != null && Host.IsShot); } }

        // A screenshot or demo run starts with a made-up PC that has been scanned, so that no page is empty.
        protected void PreloadDemo()
        {
            if (preloaded || !Demo) return;
            preloaded = true;
            if (ScanState.Current != null || ScanState.Scanning) return;
            Vendor v = DemoMode.Vendor;
            ScanState.Set(PcService.Refine(DemoDevice.Scan(v, PcSettings.ScanKinds(), CancellationToken.None)));
        }

        // ---------- the scan ----------

        // Reads this PC and the vendor catalog in the background. refresh: download the catalog again. starter: the button that shows "Scanning".
        protected void ScanNow(bool refresh, Control starter)
        {
            if (ScanState.Scanning || IsBusy) return;
            ScanCore(refresh, starter);
        }

        async void ScanCore(bool refresh, Control starter)
        {
            ScanResult result = null;
            CancellationTokenSource cts = new CancellationTokenSource();
            ScanState.SetScanning(true);
            Work w = BeginWork("Scanning this PC", delegate { cts.Cancel(); }, starter, null);
            try
            {
                Action<string> log = SafeLog;
                SetWork(w, "Reading this PC", -1);
                await Task.Run(delegate
                {
                    result = PcService.Scan(refresh, cts.Token, delegate (string s)
                    {
                        log(s);
                        PostWork(w, s);
                    });
                });
                double secs = EndWork(w);
                w = null;
                Usage.Count(UsageCounters.Scan);
                ScanState.Set(result);
                ScanFinished(result, secs);
            }
            catch (OperationCanceledException)
            {
                if (w != null) EndWork(w);
                ScanState.SetScanning(false);
                ShowResult(ResultKind.Info, "The scan was stopped.", "Nothing was changed on this PC.");
            }
            catch (Exception ex)
            {
                if (w != null) EndWork(w);
                ScanState.SetScanning(false);
                ShowFailed("Scanning this PC", ex);
            }
        }

        void PostWork(Work w, string text)
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate { if (!IsDisposed && IsBusy) SetWork(w, text.TrimEnd('.', ' ') + "...", -1); });
            }
            catch (Exception) { }
        }

        // A line under the head that says how the scan ended.
        protected virtual void ScanFinished(ScanResult r, double seconds)
        {
            if (r == null) return;
            StatusLine s = PcText.Status(r, r.Device);
            if (r.Error != null) ShowResult(ResultKind.Failed, s.Headline + ".", r.Error);
            else if (!r.Supported) ShowResult(ResultKind.Info, s.Headline + ".", s.Detail);
            else ShowDone(s.Headline + ".", r.AvailableCount > 0 ? "Open Updates to choose what to install." : "");
        }

        // ---------- notes ----------

        protected NoticeBar ReadOnlyBar()
        {
            return new NoticeBar("Read only: set by your administrator. PatchVice finds and reports updates but installs nothing.", Chips.Accent, Glyph.Shield, null, null);
        }

        protected NoticeBar AdminBar()
        {
            return new NoticeBar("Installing needs administrator rights. You can scan and read everything here as you are.", Chips.Warn, Glyph.Shield, "Restart as administrator", delegate
            {
                string err = PcService.RestartAsAdmin();
                if (err != null) ShowResult(ResultKind.Failed, err, "");
                else if (Host != null && Host.ActivePageId != null) Application.Exit();
            });
        }

        protected static bool CanInstall
        {
            get { return !Policy.ReadOnly; }
        }

        // ---------- reports ----------

        protected static string StampName(string stem, string ext)
        {
            string pc = ScanState.Device != null && !string.IsNullOrEmpty(ScanState.Device.ComputerName) ? ScanState.Device.ComputerName : "PC";
            foreach (char c in Path.GetInvalidFileNameChars()) pc = pc.Replace(c, '-');
            return stem + "-" + pc + "-" + DateTime.Now.ToString("yyyyMMdd") + ext;
        }

        // Asks where to save and writes the text (UTF-8 with a mark, so Excel reads it). Returns the path, or null.
        protected string SaveText(string title, string fileName, string filter, string content)
        {
            if (Demo && Host != null && Host.IsShot) return null;
            string path;
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Title = title;
                d.FileName = fileName;
                d.Filter = filter;
                d.OverwritePrompt = true;
                string folder = Settings.Get(PrefKeys.OutputFolder);
                if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder)) d.InitialDirectory = folder;
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return null;
                path = d.FileName;
            }
            try
            {
                SafeIo.WriteAtomic(path, content, new UTF8Encoding(true));
                return path;
            }
            catch (Exception ex)
            {
                ShowFailed("Saving the file", ex);
                return null;
            }
        }

        // Asks where to save a CSV (with the list separator of this PC) and writes it.
        protected void ExportCsv(string stem, Func<string, string> make)
        {
            string csv = make(PcReport.ListSeparator());
            string path = SaveText("Export to CSV", StampName(stem, ".csv"), "CSV file (*.csv)|*.csv", csv);
            if (path == null) return;
            Log("Saved " + path);
            ShowDone("Saved the CSV file.", OpenFolderAction(path, "Show in folder"));
        }

        protected void CopyTicket()
        {
            List<HistoryEntry> h = PcService.ReadHistory(8);
            string text = PcReport.Ticket(ScanState.Device, Scan, h);
            if (Menus.Copy(text)) { Log("Copied the report for a ticket."); if (Host != null) Host.Note("Copied for the ticket."); }
        }

        protected void SaveHtmlReport()
        {
            DeviceInfo d = ScanState.Device;
            string html = PcReport.Html(d, Scan, PcService.ReadHistory(200), DateTime.Now);
            string path = SaveText("Save the report", StampName("PatchVice-report", ".html"), "HTML file (*.html)|*.html", html);
            if (path == null) return;
            Usage.Count(UsageCounters.ReportExport);
            Log("Saved the report: " + path);
            ShowDone("Saved the report.", OpenFolderAction(path, "Show in folder"), new ResultAction("Open", Glyph.Open, delegate { OpenPath(path); }));
        }

        protected void OpenPath(string path)
        {
            if (Demo) { Log("Demo: would open " + path); return; }
            try { Process.Start(path); }
            catch (Exception ex) { ShowResult(ResultKind.Failed, "It could not be opened.", ex.Message); }
        }

        protected void OpenLogFolder()
        {
            string folder = Wiring.LogFolder;
            if (Demo) { Log("Demo: would open " + folder); if (Host != null) Host.Note("Demo: no log folder is opened."); return; }
            string err = ResultActions.Reveal(folder);
            if (err != null) ShowResult(ResultKind.Failed, "The log folder could not be opened.", err);
        }

        // Opens a log file (or the folder of the logs) in LogVice, or tells the person how to get it.
        protected void OpenInLogVice(string path)
        {
            if (Demo) { Log("Demo: would open " + (path ?? Wiring.LogFolder) + " in LogVice."); if (Host != null) Host.Note("Demo: LogVice is not started."); return; }
            string exe = LogViceLink.Find();
            string target = !string.IsNullOrEmpty(path) && File.Exists(path) ? path : Wiring.LogFolder;
            if (exe == null)
            {
                ShowResult(ResultKind.Info, "LogVice is not installed on this PC.", "LogVice reads these logs with colours and search. Until then, open the log folder.", OpenFolderAction(Wiring.LogFolder, "Open log folder"));
                return;
            }
            try { LogViceLink.Open(exe, target); }
            catch (Exception ex) { ShowResult(ResultKind.Failed, "LogVice could not be started.", ex.Message); }
        }

        protected void OpenUrl(string url)
        {
            Uri u;
            if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out u) || u.Scheme != Uri.UriSchemeHttps) { Log("The link is not an https address."); return; }
            if (Demo) { Log("Demo: would open " + url); if (Host != null) Host.Note("Demo: no browser is opened."); return; }
            try { Process.Start(u.AbsoluteUri); }
            catch (Exception ex) { ShowResult(ResultKind.Failed, "The browser could not be opened.", ex.Message); }
        }

        // The line about the catalog under the device: where the updates came from.
        public static string CatalogNote(ScanResult r)
        {
            if (r == null || r.Catalog == null) return null;
            string v = Vendors.Name(r.Catalog.Vendor == Vendor.Unknown && r.Device != null ? r.Device.Vendor : r.Catalog.Vendor);
            string s = v + (r.Catalog.FromCache ? ", from the saved copy" : ", downloaded");
            if (r.Catalog.SignatureChecked) s += ", signature checked";
            return s;
        }
    }
}
