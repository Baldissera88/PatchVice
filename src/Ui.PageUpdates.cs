namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using System.Windows.Forms;

    // Updates: what is new for this PC, grouped by kind. Tick, install, watch, then scan again.
    public sealed partial class UpdatesPage : PcPage
    {
        readonly PcColumn col = new PcColumn();
        readonly NoticeBar readOnly, admin, restart, notScanned;
        readonly UpdatesBar bar;
        readonly UpdateList list = new UpdateList();
        readonly InstallRows rows = new InstallRows();
        readonly ActionCard runActions = new ActionCard("Install");
        readonly FlatButton cancelBtn, logBtn, restartBtn, backBtn;
        InstallSession session;
        CancellationTokenSource cts;
        volatile bool softCancel;
        bool installing, showingInstall, rescanAfter, pendingInstall;
        string lastLog;

        public override string Id { get { return PageIds.Updates; } }
        public override string Title { get { return "Updates"; } }
        public override string Hint { get { return "Find the BIOS, driver, firmware and software updates for this PC and install them."; } }

        public UpdatesPage()
        {
            readOnly = ReadOnlyBar();
            admin = AdminBar();
            restart = new NoticeBar("A restart is waiting on this PC. Restart it before you install a BIOS update.", Chips.Warn, Glyph.Reload, "Restart now", delegate { AskRestart(); });
            notScanned = new NoticeBar("This PC has not been scanned yet.", Chips.Accent, Glyph.Info, "Scan now", delegate { ScanNow(false, null); });
            bar = new UpdatesBar(delegate { SelectRecommended(); }, delegate { SelectNone(); }, delegate { StartInstall(); });
            bar.Install.AccessibleName = "Install the ticked updates";
            bar.OnExport = delegate { ExportUpdates(); }; // 1.5 (B1)
            bar.Search.Box.TextChanged += delegate { Rebuild(); };
            bar.ShowAll.CheckedChanged += delegate { Rebuild(); };
            list.TicksChanged += delegate { UpdateBar(); };
            list.LinkClicked += OnLink;
            list.AdvisoryFor = AdvisoryState.For;
            list.ContextMenuRequested += OnContext;
            list.EnsureVisible += Reveal;
            list.HeightChanged += delegate { col.Place(); };
            list.ChecksShown = CanInstall;

            cancelBtn = LocalUi.Head("Cancel", Glyph.Stop, false, delegate { AskCancel(); });
            cancelBtn.AccessibleName = "Cancel the install after the current update";
            logBtn = LocalUi.Head("Open the log", Glyph.Open, false, delegate { OpenInLogVice(lastLog); });
            restartBtn = LocalUi.Head("Restart now", Glyph.Reload, true, delegate { AskRestart(); });
            backBtn = LocalUi.Head("Back to the updates", Glyph.Back, false, delegate { LeaveInstallView(); });
            runActions.Add(cancelBtn);
            runActions.Add(restartBtn);
            runActions.Add(logBtn);
            runActions.Add(backBtn);

            readOnly.Visible = Policy.ReadOnly;
            admin.Visible = false;
            restart.Visible = false;
            rows.Visible = false;
            runActions.Visible = false;
            col.Add(readOnly);
            col.Add(admin);
            col.Add(BuildPauseBar()); // 1.6 (P)
            col.Add(restart);
            col.Add(notScanned);
            col.Add(rows);
            col.Add(runActions);
            col.Add(bar);
            col.Add(list);
            Body.Controls.Add(col);
            Rebuild();
        }

        // ---------- the page ----------

        public override void Activate(ShellContext ctx, string state)
        {
            base.Activate(ctx, state);
            PreloadDemo();
            Rebuild();
            CheckPause(); // 1.6 (P)
        }

        protected override void OnScanChanged() { Rebuild(); }

        public override void RefreshPage() { Rebuild(); CheckPause(); } // 1.6 (P)

        public override void FocusFirst()
        {
            if (showingInstall) { if (cancelBtn.Visible && cancelBtn.Enabled) cancelBtn.Focus(); else backBtn.Focus(); }
            else list.Focus();
        }

        public override bool FocusSearch()
        {
            if (showingInstall) return false;
            bar.Search.Box.Focus();
            bar.Search.Box.SelectAll();
            return true;
        }

        void Reveal(System.Drawing.Rectangle r)
        {
            try
            {
                Control scroller = Body;
                int top = list.Top + r.Top, bottom = list.Top + r.Bottom;
                int view = scroller.ClientSize.Height;
                int cur = -Body.AutoScrollPosition.Y;
                int want = cur;
                if (top < cur) want = top - Dpi.S(8);
                else if (bottom > cur + view) want = Math.Min(top - Dpi.S(8), bottom - view + Dpi.S(8));
                if (want != cur) Body.AutoScrollPosition = new System.Drawing.Point(0, Math.Max(0, want));
            }
            catch (Exception) { }
        }

        void Rebuild()
        {
            ScanResult r = Scan;
            bool scanning = ScanState.Scanning;
            AdvisoryState.Ensure(r, delegate { try { BeginInvoke((MethodInvoker)delegate { Rebuild(); }); } catch (Exception) { } });
            if (Policy.DisableBiosUpdates && r != null)
                foreach (UpdateFinding f in r.Findings) if (f.Update.Kind == UpdateKind.Bios) f.Selected = false;
            List<UpdateFinding> visible = r == null || !r.Supported ? new List<UpdateFinding>() : PcText.Visible(r.Findings, bar.Search.Text, bar.ShowAll.Checked);
            list.ChecksShown = CanInstall;
            list.EmptyText = EmptyText(r, scanning, visible.Count);
            list.SetData(visible);
            shownRows = visible; // 1.5 (B1)
            bar.Export.Enabled = visible.Count > 0;
            DeviceInfo d = ScanState.Device;
            bool pending = d != null && d.RebootPending == true || ScanState.RestartNeeded;
            restart.Visible = pending && !showingInstall;
            admin.Visible = !Wiring.IsAdmin && !Policy.ReadOnly;
            notScanned.Visible = r == null && !scanning && !showingInstall;
            bool listShown = !showingInstall;
            bar.Visible = listShown;
            list.Visible = listShown;
            UpdateBar();
            col.Place();
        }

        // 1.5 (B1): the updates in the list, as they are filtered, like the export of Drivers and History.
        List<UpdateFinding> shownRows = new List<UpdateFinding>();

        void ExportUpdates()
        {
            if (shownRows.Count == 0) return;
            ExportCsv("PatchVice-updates", delegate (string sep) { return PcReport.UpdatesCsv(shownRows, sep); });
        }

        string EmptyText(ScanResult r, bool scanning, int shown)
        {
            if (scanning && r == null) return "Scanning this PC...";
            if (r == null) return "Scan this PC to see its updates.";
            if (r.Error != null) return "The scan did not finish: " + r.Error;
            if (!r.Supported) return PcText.Status(r, r.Device).Detail;
            if (shown > 0) return "";
            if (bar.Search.Text.Trim().Length > 0) return "No update matches the filter.";
            if (r.AvailableCount == 0 && !bar.ShowAll.Checked) return "This PC is up to date. Tick \"Show up to date and not for this PC\" to see all that was checked.";
            return "Nothing to show.";
        }

        void UpdateBar()
        {
            ScanResult r = Scan;
            int ticked = 0;
            long size = 0;
            if (r != null)
            {
                List<UpdateFinding> t = PcText.Ticked(r.Findings);
                ticked = t.Count;
                size = PcText.TotalSize(t);
            }
            int avail = r != null ? r.AvailableCount : 0;
            bool can = CanInstall;
            bar.Editable = can;
            bar.Install.Visible = can;
            bar.Recommended.Visible = can;
            bar.None.Visible = can;
            bool idle = !installing && !ScanState.Scanning && !IsBusy;
            bar.Install.Enabled = idle && ticked > 0;
            bar.Install.Text = ticked > 0 ? "Install selected (" + ticked + ")" : "Install selected";
            bar.Recommended.Enabled = idle && avail > 0;
            bar.None.Enabled = idle && ticked > 0;
            string s;
            if (r == null || !r.Supported) s = "";
            else if (!can) s = avail + (avail == 1 ? " update" : " updates") + " for this PC. Installing is turned off.";
            else if (ticked == 0) s = avail + (avail == 1 ? " update" : " updates") + " found. Nothing is ticked.";
            else s = ticked + " of " + avail + " ticked" + (size > 0 ? ", " + PcText.FormatSize(size) + " to download" : "");
            bar.Summary = s;
            col.Place();
        }

        // ---------- ticking ----------

        void SelectRecommended()
        {
            ScanResult r = Scan;
            if (r == null) return;
            foreach (UpdateFinding f in r.Findings)
                f.Selected = f.State == UpdateState.Available && PcText.IsRecommended(f) && !(Policy.DisableBiosUpdates && f.Update.Kind == UpdateKind.Bios);
            Rebuild();
            Log("Ticked the recommended updates.");
        }

        void SelectNone()
        {
            ScanResult r = Scan;
            if (r == null) return;
            foreach (UpdateFinding f in r.Findings) f.Selected = false;
            Rebuild();
        }

        // ---------- the details ----------

        void OnLink(UpdateFinding f, string action)
        {
            switch (action)
            {
                case "vendor": OpenUrl(VendorPage.Of(f.Update)); break; // 1.5.1
                case "notes": OpenUrl(f.Update.ReleaseNotesUrl); break;
                case "copy-url": Copy(f.Update.DownloadUrl, "Copied the download link."); break;
                case "copy-hash": Copy(!string.IsNullOrEmpty(f.Update.Sha256) ? f.Update.Sha256 : f.Update.Md5, "Copied the hash."); break;
                case "copy-details": Copy(UpdateList.DetailsText(f), "Copied the details."); break;
                default: if (action != null && action.StartsWith("open:", StringComparison.Ordinal)) OpenUrl(action.Substring(5)); break;
            }
        }

        void Copy(string text, string note)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (Menus.Copy(text)) { Log(note); if (Host != null) Host.Note(note); }
        }

        void OnContext(UpdateFinding f, System.Drawing.Point p)
        {
            ContextMenuStrip m = new ContextMenuStrip();
            m.Items.Add("Copy details", null, delegate { Copy(UpdateList.DetailsText(f), "Copied the details."); });
            if (!string.IsNullOrEmpty(f.Update.DownloadUrl)) m.Items.Add("Copy download link", null, delegate { Copy(f.Update.DownloadUrl, "Copied the download link."); });
            if (f.State == UpdateState.Unknown && VendorPage.Of(f.Update) != null) m.Items.Add(VendorPage.LinkText, null, delegate { OpenUrl(VendorPage.Of(f.Update)); }); // 1.5.1
            else if (!string.IsNullOrEmpty(f.Update.ReleaseNotesUrl)) m.Items.Add("Open release notes", null, delegate { OpenUrl(f.Update.ReleaseNotesUrl); });
            m.Closed += delegate { m.Dispose(); };
            UiStyle.Apply(m, Dlg.Cur);
            m.Show(list, p);
        }

        // ---------- handoffs ----------

        public override void Receive(Handoff h)
        {
            if (h == null) return;
            PreloadDemo();
            switch (h.Action)
            {
                case PcHandoff.Scan:
                    ScanNow(false, null);
                    break;
                case PcHandoff.InstallRecommended:
                    if (!CanInstall) { Rebuild(); return; }
                    if (Scan == null) { pendingInstall = true; ScanNow(false, null); return; }
                    SelectRecommended();
                    BeginInvoke((MethodInvoker)delegate { StartInstall(); });
                    break;
                case PcHandoff.ShowUpdate:
                    if (h.Paths != null && h.Paths.Length > 0 && Scan != null)
                    {
                        UpdateFinding f = ScanState.FindById(h.Paths[0]);
                        if (f != null)
                        {
                            if (showingInstall) LeaveInstallView();
                            bar.Search.Text = "";
                            if (f.State != UpdateState.Available) bar.ShowAll.Checked = true;
                            Rebuild();
                            list.Expand(f);
                            list.Focus();
                        }
                    }
                    break;
                default:
                    base.Receive(h);
                    break;
            }
        }

        protected override void ScanFinished(ScanResult r, double seconds)
        {
            if (rescanAfter) { rescanAfter = false; Rebuild(); return; }
            base.ScanFinished(r, seconds);
            Rebuild();
            if (pendingInstall)
            {
                pendingInstall = false;
                if (r != null && r.AvailableCount > 0) { SelectRecommended(); StartInstall(); }
            }
        }

        // ---------- installing ----------

        void StartInstall()
        {
            if (installing || ScanState.Scanning || IsBusy) return;
            ScanResult r = Scan;
            if (r == null) { ShowResult(ResultKind.Info, "Scan this PC first.", "", new ResultAction("Scan now", Glyph.Reload, delegate { ScanNow(false, null); })); return; }
            InstallPlan plan = InstallPlan.Make(PcText.Ticked(r.Findings), r.Device, Wiring.IsAdmin);
            if (plan.Blocker != null) { ShowResult(ResultKind.Info, plan.Blocker, ""); return; }
            InstallChoice c = InstallConfirm.Ask(FindForm(), plan, PcSettings.SuspendBitLocker);
            if (!c.Confirmed) return;
            RunInstall(plan, c);
        }

        void ShowInstallView(bool on)
        {
            showingInstall = on;
            rows.Visible = on;
            runActions.Visible = on;
            Rebuild();
        }

        void LeaveInstallView()
        {
            if (installing) return;
            session = null;
            ShowInstallView(false);
            ClearResult();
            list.Focus();
        }

        async void RunInstall(InstallPlan plan, InstallChoice choice)
        {
            ScanResult r = Scan;
            installing = true;
            softCancel = false;
            lastLog = null;
            session = new InstallSession(plan.Items);
            rows.Begin(session);
            cancelBtn.Visible = true;
            cancelBtn.Enabled = true;
            restartBtn.Visible = false;
            logBtn.Visible = false;
            backBtn.Visible = false;
            ShowInstallView(true);
            CancellationTokenSource source = new CancellationTokenSource();
            cts = source;
            Work w = BeginWork("Installing updates", delegate { AskCancel(); }, null, runActions);
            SetWork(w, "Installing " + plan.Items.Count + (plan.Items.Count == 1 ? " update" : " updates"), 0);
            List<InstallOutcome> outcomes = null;
            Exception failure = null;
            Usage.Count(UsageCounters.InstallRun);
            Log("Installing " + plan.Items.Count + " update(s).");
            try
            {
                InstallOptions o = Wiring.NewInstallOptions(r.Device, null);
                o.BiosPassword = choice.Password;
                o.BiosPasswordBinFile = choice.BinFile;
                IInstallRunner runner = Wiring.NewRunner();
                Action<string> log = SafeLog;
                await Task.Run(delegate
                {
                    outcomes = runner.Run(plan.Items, o, delegate (InstallProgress p)
                    {
                        // After "Cancel": the update that is running ends, the next one does not start.
                        if (p != null && p.Step == "Done" && softCancel) source.Cancel();
                        PostProgress(w, p);
                    }, source.Token);
                });
            }
            catch (Exception ex) { failure = ex; }
            EndWork(w);
            installing = false;
            cts = null;
            source.Dispose();
            FinishInstall(plan, outcomes, failure);
        }

        void PostProgress(Work w, InstallProgress p)
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate
                {
                    if (IsDisposed || session == null || !installing) return;
                    session.Apply(p);
                    rows.Tick();
                    SetWork(w, session.Current(), session.Overall);
                    rows.Invalidate();
                });
            }
            catch (Exception) { }
        }

        void AskCancel()
        {
            if (!installing || session == null || session.CancelRequested) return;
            bool now = session.RequestCancel();
            softCancel = true;
            cancelBtn.Enabled = false;
            Log(now ? "Cancel asked: stopping now." : "Cancel asked: stopping after the running update.");
            if (now && cts != null) { try { cts.Cancel(); } catch (ObjectDisposedException) { } }
            rows.Tick();
        }

        void FinishInstall(InstallPlan plan, List<InstallOutcome> outcomes, Exception failure)
        {
            if (outcomes == null) outcomes = new List<InstallOutcome>();
            session.SetOutcomes(outcomes);
            InstallSummary s = InstallSession.Summarize(outcomes, plan.Items.Count);
            if (failure != null)
            {
                s.Tone = StatusTone.Bad;
                s.Headline = "The install stopped";
                s.Detail = failure.Message;
            }
            foreach (InstallOutcome o in outcomes) if (!string.IsNullOrEmpty(o.LogFile)) lastLog = o.LogFile;
            if (s.Failed > 0 || failure != null) Usage.Count(UsageCounters.InstallFailed);
            if (s.RestartNeeded) ScanState.RestartNeeded = true;
            rows.Finish(s);
            cancelBtn.Visible = false;
            restartBtn.Visible = s.RestartNeeded && CanInstall;
            logBtn.Visible = true;
            backBtn.Visible = true;
            Log("Install finished: " + s.Headline + ".");
            if (Host != null) Host.Note(s.Headline + ".");
            col.Place();
            backBtn.Focus();
            // Look again, so the list shows what is installed now. The summary stays on the page.
            rescanAfter = true;
            ScanNow(false, null);
        }

        void AskRestart()
        {
            if (Dlg.Choose(FindForm(), "Restart this PC?", "Windows will restart in 30 seconds. Save your work first. You can stop it from the notice that shows.", "Restart now", "Not now") != 0) return;
            string err = PcService.RestartWindows();
            if (err != null) { ShowResult(ResultKind.Failed, err, ""); return; }
            Log("Asked Windows to restart in 30 seconds.");
            ShowResult(ResultKind.Info, "Windows will restart in 30 seconds.", "Save your work.", new ResultAction("Stop the restart", Glyph.Stop, delegate
            {
                string e2 = PcService.AbortRestart();
                if (e2 != null) ShowResult(ResultKind.Failed, e2, "");
                else ShowResult(ResultKind.Info, "The restart was stopped.", "");
            }));
        }

        public override bool ConfirmLeave()
        {
            return true;
        }

        // ---------- commands ----------

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            l.Add(new PageCommand("Scan this PC", "Look for updates", delegate { ScanNow(false, null); }));
            l.Add(new PageCommand("Filter the updates", "Ctrl+F", delegate { FocusSearch(); }));
            l.Add(new PageCommand("Show up to date and not for this PC", "Toggle", delegate { bar.ShowAll.Checked = !bar.ShowAll.Checked; }));
            l.Add(new PageCommand("Export the updates to CSV", "A file for Excel", delegate { ExportUpdates(); })); // 1.5 (B1)
            if (CanInstall)
            {
                l.Add(new PageCommand("Select the recommended updates", "Ticks the critical and recommended ones", delegate { SelectRecommended(); }));
                l.Add(new PageCommand("Select no updates", "", delegate { SelectNone(); }));
                l.Add(new PageCommand("Install the selected updates", "Asks first", delegate { StartInstall(); }));
            }
            return l;
        }

        // ---------- screenshots ----------

        public override void Shot(ShotRequest req)
        {
            PreloadDemo();
            Rebuild();
            string sel = req != null ? req.Select : null;
            ScanResult r = Scan;
            if (r == null) return;
            if (sel == "details")
            {
                foreach (UpdateFinding f in r.Findings) if (f.Update.Kind == UpdateKind.Bios && f.State == UpdateState.Available) { list.Expand(f); break; }
            }
            else if (sel == "all") bar.ShowAll.Checked = true;
            else if (sel == "cantcheck") // 1.5.1
            {
                foreach (UpdateFinding f in r.Findings) if (f.State == UpdateState.Unknown) { list.Expand(f); break; }
            }
            else if (sel == "install" || sel == "done")
            {
                List<UpdateFinding> items = InstallerRules.Order(PcText.Ticked(r.Findings));
                if (items.Count == 0) { SelectRecommended(); items = InstallerRules.Order(PcText.Ticked(r.Findings)); }
                session = new InstallSession(items);
                rows.Begin(session);
                if (sel == "install")
                {
                    for (int i = 0; i < session.Lines.Count; i++)
                    {
                        InstallSession.Line l = session.Lines[i];
                        if (i < 2) { l.Finished = true; l.Step = "Done"; l.Percent = 100; }
                        else if (i == 2) { l.Step = "Installing"; session.Apply(new InstallProgress { Index = 3, Count = items.Count, Finding = l.Finding, Step = "Installing", Percent = 0 }); }
                    }
                    rows.Tick();
                    cancelBtn.Visible = true;
                    restartBtn.Visible = false;
                    logBtn.Visible = false;
                    backBtn.Visible = false;
                    showingInstall = true;
                    rows.Visible = true;
                    runActions.Visible = true;
                    Rebuild();
                    ShotBusy(null, "Installing updates", session.Overall, runActions);
                }
                else
                {
                    List<InstallOutcome> outs = new List<InstallOutcome>();
                    foreach (UpdateFinding f in items)
                    {
                        InstallOutcome o = new InstallOutcome();
                        o.Finding = f;
                        o.Result = f.Update.Kind == UpdateKind.Bios ? InstallResult.SuccessReboot : InstallResult.Success;
                        outs.Add(o);
                    }
                    session.SetOutcomes(outs);
                    rows.Finish(InstallSession.Summarize(outs, items.Count));
                    cancelBtn.Visible = false;
                    restartBtn.Visible = true;
                    logBtn.Visible = true;
                    backBtn.Visible = true;
                    showingInstall = true;
                    rows.Visible = true;
                    runActions.Visible = true;
                    Rebuild();
                }
            }
        }
    }
}
