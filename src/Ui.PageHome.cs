namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Windows.Forms;

    // Home: this PC at a glance. The device, what is new for it, the notes of the last scan and the quick actions.
    public sealed class HomePage : PcPage
    {
        readonly PcColumn col = new PcColumn();
        readonly NoticeBar readOnly, admin, restart, tools, secureBoot; // 1.4 (A): secureBoot
        readonly StatusCard status = new StatusCard();
        readonly DeviceCard device = new DeviceCard();
        readonly ScanNotesCard notes = new ScanNotesCard();
        readonly ActionCard actions = new ActionCard("Quick actions");
        readonly RecentCard recent = new RecentCard();
        readonly FlatButton scan, refresh, install, view, ticket, save, logFolder, logVice;
        readonly VersionBar versionBar = new VersionBar();
        EventHandler versionChanged;
        bool started;

        public override string Id { get { return PageIds.Home; } }
        public override string Title { get { return "Home"; } }
        public override string Hint { get { return "This PC at a glance: model, BIOS, what is new for it and the last installs."; } }

        public HomePage()
        {
            readOnly = ReadOnlyBar();
            admin = AdminBar();
            restart = new NoticeBar("A restart is waiting on this PC. Drivers and software still install; BIOS and firmware wait for the restart.", Chips.Warn, Glyph.Reload, "Restart now", delegate { AskRestart(); });

            tools = new NoticeBar("", Chips.Warn, Glyph.Warning, "Open Smart updates", delegate { Go(PageIds.Smart, null); });
            tools.Visible = false;

            // 1.4 (A): the 2023 Secure Boot certificates, when they are not done.
            secureBoot = new NoticeBar("", Chips.Warn, Glyph.Shield, "BIOS settings", delegate { Go(PageIds.BiosSettings, null); });
            secureBoot.Visible = false;

            scan = LocalUi.Head("Scan now", Glyph.Reload, true, delegate { ScanNow(false, scan); });
            scan.AccessibleName = "Scan this PC for updates";
            refresh = LocalUi.Head("Refresh catalog", Glyph.Download, false, delegate { ScanNow(true, refresh); });
            refresh.AccessibleName = "Download the vendor catalog again and scan";
            status.AddButton(scan);
            status.AddButton(refresh);

            install = LocalUi.Head("Install recommended", Glyph.Download, true, delegate { Go(PageIds.Updates, Hand(PcHandoff.InstallRecommended)); });
            install.AccessibleName = "Install the recommended updates";
            view = LocalUi.Head("View updates", Glyph.Rows, false, delegate { Go(PageIds.Updates, null); });
            ticket = LocalUi.Head("Copy for ticket", Glyph.Copy, false, delegate { CopyTicket(); });
            save = LocalUi.Head("Save report", Glyph.Save, false, delegate { SaveHtmlReport(); });
            logFolder = LocalUi.Head("Open log folder", Glyph.Folder, false, delegate { OpenLogFolder(); });
            logVice = LocalUi.Head("Open log in LogVice", Glyph.Open, false, delegate { OpenInLogVice(LastLog()); });
            actions.Add(install);
            actions.Add(view);
            actions.Add(ticket);
            actions.Add(save);
            actions.Add(logFolder);
            actions.Add(logVice);
            install.Visible = CanInstall;

            HandleCreated += delegate { ShowSecureBoot(); };
            readOnly.Visible = Policy.ReadOnly;
            admin.Visible = false;
            restart.Visible = false;
            notes.Visible = false;
            notes.Toggled += delegate { col.Place(); };
            recent.MoreClicked += delegate { Go(PageIds.History, null); };

            col.Add(versionBar);
            col.Add(readOnly);
            col.Add(admin);
            col.Add(restart);
            col.Add(tools);
            col.Add(secureBoot);
            col.Add(status);
            col.Add(device);
            col.Add(notes);
            col.Add(actions);
            col.Add(recent);
            Body.Controls.Add(col);
            versionChanged = delegate
            {
                try
                {
                    if (IsDisposed) return;
                    if (IsHandleCreated && InvokeRequired) BeginInvoke((MethodInvoker)delegate { if (!IsDisposed) ShowVersionChip(); });
                    else ShowVersionChip();
                }
                catch (InvalidOperationException) { }
            };
            VersionGlue.Changed += versionChanged;
            RefreshAll();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) VersionGlue.Changed -= versionChanged;
            base.Dispose(disposing);
        }

        void ShowVersionChip()
        {
            VersionStatus v = VersionGlue.Current();
            SetHeadChip(VersionChip.Text(v), VersionChip.Tone(v));
        }

        static Handoff Hand(string action)
        {
            Handoff h = new Handoff();
            h.Action = action;
            return h;
        }

        public override void Activate(ShellContext ctx, string state)
        {
            base.Activate(ctx, state);
            ShowVersionChip();
            PreloadDemo();
            if (!started)
            {
                started = true;
                if (!Demo && PcSettings.ScanOnStart && ScanState.Current == null) ScanNow(false, scan);
            }
            RefreshAll();
        }

        protected override void OnScanChanged()
        {
            RefreshAll();
        }

        public override void RefreshPage()
        {
            sbResult = null;
            sbTried = false;
            RefreshAll();
        }

        public override void FocusFirst()
        {
            scan.Focus();
        }

        string LastLog()
        {
            List<HistoryEntry> h = PcService.ReadHistory(1);
            return h.Count > 0 ? h[0].LogFile : null;
        }

        void RefreshAll()
        {
            ScanResult r = Scan;
            DeviceInfo d = ScanState.Device;
            StatusLine line = ScanState.Scanning && r == null
                ? new StatusLine { Tone = StatusTone.Info, Headline = "Scanning this PC", Detail = "Reading this PC and comparing it with the vendor catalog." }
                : PcText.Status(r, d);
            string foot = ScanState.At.HasValue ? "Scanned " + PcText.Ago(ScanState.At.Value, DateTime.Now) + (CatalogNote(r) != null ? "  ·  " + CatalogNote(r) : "") : "";
            status.Set(line, foot);
            bool pending = d != null && (d.RebootPending == true) || ScanState.RestartNeeded;
            device.Set(d, ScanState.At, CatalogNote(r), pending);
            restart.Visible = pending;
            string why = d != null ? d.RebootPendingReason : null;
            restart.Message = "A restart is waiting on this PC" + (!string.IsNullOrEmpty(why) ? " (" + why + ")" : "") + ". Drivers and software still install; BIOS and firmware wait for the restart.";
            string toolLine = ToolsLine();
            tools.Message = toolLine;
            tools.Visible = toolLine.Length > 0;
            admin.Visible = !Wiring.IsAdmin && !Policy.ReadOnly;
            notes.SetNotes(r != null ? PcText.NotesOf(r) : null);
            notes.Visible = r != null && notes.Count > 0;
            ShowSecureBoot();
            bool any = r != null && r.Supported && r.Error == null && r.AvailableCount > 0;
            install.Visible = CanInstall;
            install.Enabled = any && Wiring.IsAdmin && !ScanState.Scanning;
            view.Enabled = r != null && r.Supported;
            ticket.Enabled = d != null;
            save.Enabled = d != null;
            logVice.Visible = true;
            scan.Enabled = !ScanState.Scanning;
            refresh.Enabled = !ScanState.Scanning;
            recent.Set(PcService.ReadHistory(5), 5);
            col.Place();
        }

        // 1.4 (A): read in the background (the scan tells the BIOS PatchVice has for this PC); the bar is shown when the certificates are not done.
        SecureBootCertResult sbResult;
        bool sbLoading, sbTried;

        void ShowSecureBoot()
        {
            if (!sbTried && !sbLoading && Policy.SecureBootCertCheck && (IsHandleCreated || DemoMode.Active))
            {
                sbLoading = true;
                sbTried = true;
                SecureBootCertUi.Load(this, Scan, delegate (SecureBootCertResult res)
                {
                    sbLoading = false;
                    sbResult = res;
                    ShowSecureBoot();
                });
            }
            bool show = sbResult != null && SecureBootCertRules.ShowsCard(sbResult.State);
            if (show)
            {
                SecureBootCertState st = SecureBootCertRules.WithBios(sbResult.State, SecureBootCertService.AvailableBios(Scan));
                secureBoot.Message = SecureBootCertUi.Message(st, false);
                secureBoot.Tone = SecureBootCertUi.Tone(st);
            }
            secureBoot.Visible = show;
            col.Place();
        }

        // The warning about other update tools, from the status of Smart updates (the demo has its own). Empty for none.
        string ToolsLine()
        {
            try
            {
                if (!SmartConflicts.WarningsOn(Policy.SmartValue)) return "";
                List<UpdateSourceConflict> l = Demo ? DemoSmart.Conflicts() : null;
                if (!Demo)
                {
                    SmartStatus s = SmartNotifyIo.LoadStatus(SmartPaths.StatusFile);
                    if (s != null && s.Enabled) l = s.Conflicts;
                }
                return SmartConflicts.HomeLine(l);
            }
            catch (Exception) { return ""; }
        }

        void AskRestart()
        {
            if (Dlg.Choose(FindForm(), "Restart this PC?", "Windows will restart in 30 seconds. Save your work first. You can stop it from the notice that shows, or with shutdown /a.", "Restart now", "Not now") != 0) return;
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

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            l.Add(new PageCommand("Scan this PC", "Look for BIOS, driver and firmware updates", delegate { ScanNow(false, scan); }));
            l.Add(new PageCommand("Refresh the catalog and scan", "Download the vendor catalog again", delegate { ScanNow(true, refresh); }));
            if (CanInstall) l.Add(new PageCommand("Install the recommended updates", "Opens Updates with the recommended ones ticked", delegate { Go(PageIds.Updates, Hand(PcHandoff.InstallRecommended)); }));
            l.Add(new PageCommand("Copy this PC for a ticket", "A short text with the model, BIOS and updates", delegate { CopyTicket(); }));
            l.Add(new PageCommand("Save the report of this PC", "An HTML file", delegate { SaveHtmlReport(); }));
            l.Add(new PageCommand("Open the log folder", "The logs of the installs", delegate { OpenLogFolder(); }));
            l.Add(new PageCommand("Open the last log in LogVice", "", delegate { OpenInLogVice(LastLog()); }));
            return l;
        }

        public override void Shot(ShotRequest r)
        {
            PreloadDemo();
            RefreshAll();
            VersionShot.Apply(r != null ? r.Select : null);
            ShowVersionChip();
            if (r != null && r.Select == "notes") notes.Open = true;
            if (r != null && r.Select == "scanning") ShotBusy(scan, "Scanning this PC", 40);
        }
    }
}
