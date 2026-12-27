namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Windows.Forms;

    // Smart updates: what waits and why, the restart window, the pending restart, the health check and the settings.
    // The agent (PatchVice.exe /agent) does the work; this page reads its status and edits the local settings.
    public sealed class SmartPage : PcPage
    {
        static readonly DayOfWeek[] Days = { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday };

        readonly PcColumn col = new PcColumn();
        readonly NoticeBar policyBar, adminBar;
        readonly StatusCard status = new StatusCard();
        readonly SmartInfoCard pending = new SmartInfoCard("Restart pending");
        readonly SmartInfoCard window = new SmartInfoCard("Next restart window");
        readonly SmartListCard waits = new SmartListCard("What waits and why");
        readonly SmartListCard recent = new SmartListCard("Installed recently");
        readonly SmartListCard health = new SmartListCard("Health check");
        readonly SmartListCard tools = new SmartListCard("Other update tools on this PC");
        readonly SmartListCard versions = new SmartListCard("PatchVice on this PC");
        readonly SectionTitle settingsTitle = new SectionTitle("Settings");
        readonly SmartNoticePreview preview = new SmartNoticePreview();
        readonly ActionCard actions = new ActionCard("Actions");
        readonly FlatButton turnOn, runNow, logFolder, ticket, restartNow, releaseHolds;
        readonly FlatButton reportsFolder, exportPlan; // 1.5 (B1)
        // 1.6.3
        readonly NoticeBar reportBar;
        readonly FlatButton exportSettings;
        readonly Segmented presetSeg = new Segmented(SmartPresets.Labels);
        readonly SettingRow rowPreset;

        readonly Segmented modeSeg = new Segmented("Off", "Report only", "On");
        readonly Segmented enforceSeg = new Segmented("Restart at the deadline", "Only remind");
        readonly FluentToggle activeHoursToggle = new FluentToggle();
        readonly FluentToggle blockToggle = new FluentToggle();
        readonly FluentToggle optionalToggle = new FluentToggle();
        readonly FluentToggle biosToggle = new FluentToggle();
        readonly Segmented ring = new Segmented("Pilot", "Early", "Broad");
        readonly Segmented schedule = new Segmented("Daily", "Weekly", "Monthly");
        readonly ComboBox dayBox = new ComboBox();
        readonly ComboBox weekBox = new ComboBox();
        readonly ComboBox timeBox = new ComboBox();
        readonly NumericUpDown deadlineBox = LocalUi.Number(4, 336, 48, 80);
        readonly SettingRow rowEnabled, rowRing, rowSchedule, rowDay, rowWeek, rowTime, rowDeadline, rowOptional, rowBios, rowEnforce, rowActive, rowBlock;

        // 1.5 (B2): the description of each setting row without the "Set centrally" words.
        readonly Dictionary<SettingRow, string> rowText = new Dictionary<SettingRow, string>();

        SmartSettings settings = SmartSettingsReader.Defaults(Ring.Broad);
        SmartStatus smart;
        List<HistoryEntry> history = new List<HistoryEntry>();
        bool loading;
        bool loaded;
        List<string> heldNames = new List<string>();

        public override string Id { get { return PageIds.Smart; } }
        public override string Title { get { return "Smart updates"; } }
        public override string Hint { get { return "Drivers and BIOS kept current by themselves, with one restart window. What waits, and why."; } }

        public SmartPage()
        {
            policyBar = new NoticeBar(SmartPolicyText.ReadOnlyText, Chips.Accent, Glyph.Shield, SmartPolicyText.CopyAction, delegate { CopyPolicyValues(); }); // 1.5.1
            adminBar = new NoticeBar("Changing Smart updates needs administrator rights. You can read everything here as you are.", Chips.Warn, Glyph.Shield, "Restart as administrator", delegate
            {
                string err = PcService.RestartAsAdmin();
                if (err != null) ShowResult(ResultKind.Failed, err, "");
                else if (Host != null && Host.ActivePageId != null) Application.Exit();
            });
            policyBar.Visible = false;
            adminBar.Visible = false;
            reportBar = new NoticeBar(SmartPresets.ReportOnlyText, Chips.Accent, Glyph.Live, SmartPresets.SwitchToOnText, delegate { modeSeg.Selected = (int)SmartMode.On; }); // 1.6.3
            reportBar.Visible = false;

            turnOn = LocalUi.Head("Turn on", Glyph.Live, true, delegate { TurnOn(); }); // 1.6.3
            turnOn.AccessibleName = "Turn Smart updates on";
            runNow = LocalUi.Head("Run now", Glyph.Reload, false, delegate { RunNow(); });
            runNow.AccessibleName = "Run Smart updates now";
            status.AddButton(turnOn);
            status.AddButton(runNow);

            restartNow = LocalUi.Head("Restart now", Glyph.Reload, true, delegate { AskRestart(); });
            pending.Chip = "Restart needed";
            pending.ChipTone = Chips.Warn;
            pending.AddButton(restartNow);

            releaseHolds = LocalUi.Head("Release holds on this PC", Glyph.Reload, false, delegate { AskReleaseHolds(); });
            releaseHolds.AccessibleName = "Release holds on this PC";
            releaseHolds.Visible = false;
            health.AddButton(releaseHolds);
            logFolder = LocalUi.Head("Open log folder", Glyph.Folder, false, delegate { OpenLogFolder(); });
            ticket = LocalUi.Head("Copy status for ticket", Glyph.Copy, false, delegate { CopyStatus(); });
            actions.Add(logFolder);
            actions.Add(ticket);
            // 1.5 (B1)
            reportsFolder = LocalUi.Head("Open the reports folder", Glyph.Folder, false, delegate { OpenReportsFolder(); });
            exportPlan = LocalUi.Head("Export the plan", Glyph.Save, false, delegate { ExportPlan(); });
            exportPlan.AccessibleName = "Export what waits and why to a CSV file";
            actions.Add(reportsFolder);
            actions.Add(exportPlan);
            // 1.6.3
            exportSettings = LocalUi.Head("Export settings...", Glyph.Save, false, delegate { ExportSettings(); });
            exportSettings.AccessibleName = "Export the Smart updates settings to a file";
            actions.Add(exportSettings);
            rowPreset = Row(Glyph.Check, SmartPresets.Title, SmartPresets.Sentence(SmartPreset.Custom), presetSeg);
            presetSeg.Changed += delegate { ApplyPreset((SmartPreset)(presetSeg.Selected + 1)); };

            waits.Empty = "Nothing waits. Everything that fits this PC is installed.";
            recent.Empty = "Nothing was installed in the last 7 days.";
            health.Empty = "No problems found after the last updates.";
            tools.Empty = "No other update tools found.";
            tools.Visible = false;
            versions.Empty = "";

            rowEnabled = Row("SmartMode", modeSeg);
            rowRing = Row("Ring", ring);
            rowSchedule = Row("RestartSchedule", schedule);
            Fill(dayBox, new string[] { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday" }, 150);
            rowDay = Row("RestartDay", dayBox);
            Fill(weekBox, SmartPageText.WeekWords, 150);
            rowWeek = Row("MonthlyWeek", weekBox);
            List<string> times = new List<string>();
            for (int m = 0; m < 24 * 60; m += 30) times.Add(SmartText.Clock(m));
            Fill(timeBox, times.ToArray(), 100);
            timeBox.DropDownStyle = ComboBoxStyle.DropDown;   // a time that is not in the list can be typed: 12:15
            timeBox.MaxLength = 5;
            timeBox.AccessibleDescription = "Pick a time or type one, for example 12:15";
            rowTime = Row("RestartWindowStart", timeBox);
            rowDeadline = Row("RestartDeadlineHours", deadlineBox);
            rowOptional = Row("IncludeOptional", optionalToggle);
            rowBios = Row("AllowBios", biosToggle);
            rowEnforce = Row("RestartEnforcement", enforceSeg);
            rowActive = Row("ForceOutsideActiveHoursOnly", activeHoursToggle);
            rowBlock = Row("BlockVendorRestarts", blockToggle);

            modeSeg.Changed += delegate { Apply(true); };
            enforceSeg.Changed += delegate { Apply(false); };
            activeHoursToggle.Changed += delegate { Apply(false); };
            blockToggle.Changed += delegate { Apply(false); };
            optionalToggle.Changed += delegate { Apply(false); };
            biosToggle.Changed += delegate { Apply(false); };
            ring.Changed += delegate { Apply(false); };
            schedule.Changed += delegate { Apply(false); };
            dayBox.SelectedIndexChanged += delegate { Apply(false); };
            weekBox.SelectedIndexChanged += delegate { Apply(false); };
            timeBox.SelectedIndexChanged += delegate { CommitTime(); };
            timeBox.Leave += delegate { CommitTime(); };
            timeBox.KeyDown += delegate(object o, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; e.Handled = true; CommitTime(); } };
            deadlineBox.ValueChanged += delegate { Apply(false); };

            col.Add(policyBar);
            col.Add(adminBar);
            col.Add(status);
            col.Add(reportBar); // 1.6.3
            col.Add(preview);
            col.Add(pending);
            col.Add(window);
            col.Add(waits);
            col.Add(recent);
            col.Add(tools);
            col.Add(versions);
            col.Add(health);
            col.Add(settingsTitle);
            col.Add(rowPreset); // 1.6.3
            col.Add(rowEnabled);
            col.Add(rowRing);
            col.Add(rowSchedule);
            col.Add(rowDay);
            col.Add(rowWeek);
            col.Add(rowTime);
            col.Add(rowDeadline);
            col.Add(rowOptional);
            col.Add(rowBios);
            col.Add(rowEnforce);
            col.Add(rowActive);
            col.Add(rowBlock);
            col.Add(actions);
            preview.Visible = false;
            Body.Controls.Add(col);
        }

        // 1.5 (I): the texts are shared with the settings of the Central page.
        static SettingRow Row(string name, Control accessory)
        {
            SmartSettingText t = SmartSettingText.Of(name);
            return Row(t.Glyph, t.Title, t.Text, accessory);
        }

        static SettingRow Row(Glyph glyph, string title, string desc, Control accessory)
        {
            SettingRow r = new SettingRow(glyph, title, desc, accessory);
            accessory.AccessibleName = title;
            return r;
        }

        static void Fill(ComboBox c, string[] items, int width)
        {
            c.DropDownStyle = ComboBoxStyle.DropDownList;
            c.Items.AddRange(items);
            c.Width = Dpi.S(width);
            c.FlatStyle = FlatStyle.Flat;
        }

        // ---------- data ----------

        public override void Activate(ShellContext ctx, string state)
        {
            base.Activate(ctx, state);
            Reload();
        }

        public override void RefreshPage()
        {
            Reload();
        }

        public override void FocusFirst()
        {
            runNow.Focus();
        }

        // The data the page shows, from the PC or from DemoSmart. Tests call this after setting Source.
        public void Reload()
        {
            DateTime now = DateTime.Now;
            if (Demo)
            {
                settings = DemoSmart.Settings();
                settings.FromPolicy = demoPolicy; // 1.5.1
                smart = DemoSmart.Status(now);
                history = DemoSmart.History(now);
            }
            else
            {
                try { settings = SmartSettingsReader.Read() ?? SmartSettingsReader.Defaults(Ring.Broad); }
                catch (Exception) { settings = SmartSettingsReader.Defaults(Ring.Broad); }
                smart = SmartNotifyIo.LoadStatus(SmartPaths.StatusFile);
                history = PcService.ReadHistory(200);
            }
            loaded = true;
            ShowAll(now);
        }

        bool Editable { get { return !settings.FromPolicy && Wiring.IsAdmin && !Policy.ReadOnly; } }

        public SmartStatus Status { get { return smart; } }
        public SmartSettings Current { get { return settings; } }
        public bool IsEditable { get { return Editable; } }
        // 1.5 (B2)
        public string SettingText(string title)
        {
            foreach (SettingRow r in new SettingRow[] { rowPreset, rowEnabled, rowRing, rowSchedule, rowDay, rowWeek, rowTime, rowDeadline, rowOptional, rowBios, rowEnforce, rowActive, rowBlock })
                if (r.Title == title) return (r.Accessory.Enabled ? "" : "[read only] ") + r.Desc;
            return null;
        }
        public SmartInfoCard PendingCard { get { return pending; } }
        public SmartInfoCard WindowCard { get { return window; } }
        public SmartListCard WaitCard { get { return waits; } }
        public SmartListCard RecentCard { get { return recent; } }
        public SmartListCard HealthCard { get { return health; } }
        public SmartListCard ToolsCard { get { return tools; } }
        public SmartListCard VersionsCard { get { return versions; } }
        public StatusCard HeaderCard { get { return status; } }
        public FlatButton ReleaseHoldsButton { get { return releaseHolds; } }
        public List<string> HeldUpdates { get { return heldNames; } }

        void ShowAll(DateTime now)
        {
            loading = true;
            try
            {
                bool on = settings.Enabled && settings.Mode != SmartMode.Off;
                status.Set(new StatusLine
                {
                    Tone = on ? StatusTone.Good : StatusTone.Info,
                    Headline = SmartPageText.Headline(settings, smart),
                    Detail = SmartPageText.Detail(settings, smart, now) + CentralLine(now) // 1.5 (B2)
                }, "");
                turnOn.Visible = !on && Editable && !SmartSettingsOrigin.Of(settings).IsCentral("SmartMode");
                runNow.Visible = on;
                runNow.Enabled = on;
                policyBar.Visible = settings.FromPolicy;
                if (settings.FromPolicy) policyBar.Message = SmartPolicyText.BarText(PolicyValue, PolicyFromUser); // 1.5.1
                adminBar.Visible = !settings.FromPolicy && !Wiring.IsAdmin;

                bool restart = smart != null && smart.Enabled && (smart.Notice == NoticeLevel.RestartNeeded || smart.Notice == NoticeLevel.DeadlineSoon || smart.Notice == NoticeLevel.Countdown);
                pending.Visible = restart;
                if (restart)
                {
                    List<SmartLine> lines = new List<SmartLine>();
                    bool overdue = smart.RestartDeadline.HasValue && smart.RestartDeadline.Value <= now;
                    if (smart.RestartDeadline.HasValue) lines.Add(new SmartLine((overdue ? "Overdue since " : "Restart before ") + SmartText.At(smart.RestartDeadline.Value, now), SmartLineStyle.Strong));
                    if (!string.IsNullOrEmpty(smart.ForceHeldBecause)) lines.Add(new SmartLine(smart.ForceHeldBecause, SmartLineStyle.Strong));
                    if (!string.IsNullOrEmpty(smart.NoticeText) && smart.NoticeText != smart.ForceHeldBecause) lines.Add(new SmartLine(smart.NoticeText, SmartLineStyle.Normal));
                    lines.Add(new SmartLine(SmartPageText.RestartPromise(settings, ActiveHoursNow()), SmartLineStyle.Muted));
                    pending.SetLines(lines.ToArray());
                }

                SmartSettingsOrigin origin = SmartSettingsOrigin.Of(settings); // 1.5 (B2)
                window.Chip = settings.FromPolicy ? "Set by your administrator"
                    : origin.IsCentral("RestartSchedule") || origin.IsCentral("RestartDay") || origin.IsCentral("RestartWindowStart") || origin.IsCentral("MonthlyWeek") ? origin.Words : null;
                window.ChipTone = Chips.Accent;
                DateTime? next = smart != null ? smart.NextWindowStart : null;
                List<SmartLine> wl = new List<SmartLine>();
                wl.Add(new SmartLine(SmartPageText.NextWindowLine(settings, next, now), SmartLineStyle.Strong));
                wl.Add(new SmartLine("It rides along with Windows' restart when one is due, so the PC is not restarted twice.", SmartLineStyle.Muted));
                wl.Add(new SmartLine("At most one restart by PatchVice every " + SmartText.Count(settings.RestartEveryDays, "day") + ".", SmartLineStyle.Muted));
                window.SetLines(wl.ToArray());

                waits.SetRows(WaitRows(smart, now));
                recent.SetRows(RecentRows());
                health.SetRows(HealthRows(smart));
                List<SmartRow> toolRows = ToolRows();
                tools.SetRows(toolRows);
                tools.Visible = toolRows.Count > 0;
                List<SmartRow> versionRows = VersionRows(now);
                versions.SetRows(versionRows);
                versions.Visible = versionRows.Count > 0;
                heldNames = HeldNow();
                releaseHolds.Visible = Wiring.IsAdmin && heldNames.Count > 0;
                if (smart == null) health.Empty = "No check yet.";
                else health.Empty = settings.HealthCheck ? "No problems found after the last updates." : "The health check is off.";

                modeSeg.SetSilently(settings.Enabled ? (int)settings.Mode : (int)SmartMode.Off);
                enforceSeg.SetSilently((int)settings.Enforcement);
                activeHoursToggle.SetSilently(settings.ForceOutsideActiveHoursOnly);
                blockToggle.SetSilently(settings.BlockVendorRestarts);
                optionalToggle.SetSilently(settings.IncludeOptional);
                biosToggle.SetSilently(settings.AllowBios);
                ring.SetSilently((int)settings.Ring);
                schedule.SetSilently((int)settings.Schedule);
                dayBox.SelectedIndex = Array.IndexOf(Days, settings.RestartDay);
                weekBox.SelectedIndex = Math.Max(0, Math.Min(4, settings.MonthlyWeek - 1));
                string time = SmartText.Clock(settings.RestartWindowStartMinutes);
                if (!timeBox.Items.Contains(time)) timeBox.Items.Add(time);
                timeBox.SelectedItem = time;
                deadlineBox.Value = Math.Max(deadlineBox.Minimum, Math.Min(deadlineBox.Maximum, settings.RestartDeadlineHours));
                rowDay.Visible = settings.Schedule != RestartSchedule.Daily;
                rowWeek.Visible = settings.Schedule == RestartSchedule.Monthly;
                bool edit = Editable;
                foreach (Control c in new Control[] { modeSeg, enforceSeg, activeHoursToggle, blockToggle, optionalToggle, biosToggle, ring, schedule, dayBox, weekBox, timeBox, deadlineBox }) c.Enabled = edit;
                foreach (SettingRow r in new SettingRow[] { rowEnabled, rowRing, rowSchedule, rowDay, rowWeek, rowTime, rowDeadline, rowOptional, rowBios, rowEnforce, rowActive, rowBlock }) r.Dim = !edit;
                ShowCentral(edit);
                ShowPreset(edit); // 1.6.3
                ticket.Enabled = true;
                exportPlan.Enabled = smart != null && smart.Items.Count > 0; // 1.5 (B1)
            }
            finally { loading = false; }
            col.Place();
        }

        // 1.5 (B2): a value from the central settings is read only and says where it comes from.
        void ShowCentral(bool edit)
        {
            SmartSettingsOrigin origin = SmartSettingsOrigin.Of(settings);
            CentralRow(origin, edit, rowEnabled, modeSeg, "SmartMode");
            CentralRow(origin, edit, rowRing, ring, "Ring");
            CentralRow(origin, edit, rowSchedule, schedule, "RestartSchedule");
            CentralRow(origin, edit, rowDay, dayBox, "RestartDay");
            CentralRow(origin, edit, rowWeek, weekBox, "MonthlyWeek");
            CentralRow(origin, edit, rowTime, timeBox, "RestartWindowStart");
            CentralRow(origin, edit, rowDeadline, deadlineBox, "RestartDeadlineHours");
            CentralRow(origin, edit, rowOptional, optionalToggle, "IncludeOptional");
            CentralRow(origin, edit, rowBios, biosToggle, "AllowBios");
            CentralRow(origin, edit, rowEnforce, enforceSeg, "RestartEnforcement");
            CentralRow(origin, edit, rowActive, activeHoursToggle, "ForceOutsideActiveHoursOnly");
            CentralRow(origin, edit, rowBlock, blockToggle, "BlockVendorRestarts");
        }

        // 1.6.3: the preset the settings match. Read only when a policy or the central settings hold a value a preset would change.
        void ShowPreset(bool edit)
        {
            SmartPreset p = SmartPresets.Detect(settings);
            bool locked = SmartPresets.Locked(settings, !Demo && Policy.DisableBiosUpdates);
            SmartSettingsOrigin origin = SmartSettingsOrigin.Of(settings);
            bool central = locked && origin.AnyCentral;
            presetSeg.SetSilently((int)p - 1);
            rowPreset.Desc = (central ? origin.Words + ". " : "") + SmartPresets.Sentence(p);
            presetSeg.AccessibleDescription = rowPreset.Desc;
            presetSeg.Enabled = edit && !locked;
            rowPreset.Dim = !presetSeg.Enabled;
            rowPreset.Invalidate();
            reportBar.Visible = SmartPresets.ShowReportBar(settings, edit);
        }

        // ---------- 1.6.3: what the buttons and the preset row do ----------

        public FlatButton TurnOnButton { get { return turnOn; } }
        public NoticeBar ReportBar { get { return reportBar; } }
        public Segmented PresetChoice { get { return presetSeg; } }
        public Segmented ModeChoice { get { return modeSeg; } }

        public void TurnOn()
        {
            modeSeg.Selected = (int)SmartPresets.TurnOnMode;
        }

        // The same saving as a change of a row by hand.
        void ApplyPreset(SmartPreset p)
        {
            if (loading || !loaded || !Editable || SmartPresets.Locked(settings, !Demo && Policy.DisableBiosUpdates)) return;
            SmartPresets.Apply(settings, p);
            Save(false, false);
        }

        void ExportSettings()
        {
            if (Demo) { Log("Demo: the settings are not exported."); ShowResult(ResultKind.Info, "Demo: nothing is saved.", ""); return; }
            string path;
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Title = "Export settings";
                d.Filter = SmartExport.Filter;
                d.FileName = SmartExport.RegFileName;
                d.OverwritePrompt = true;
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                path = d.FileName;
            }
            SmartExport.Result r = SmartExport.Export(settings, Policy.SmartValue("WarnUpdateSourceConflicts"), path, true, DateTime.UtcNow);
            if (r.Ok) ShowDone(r.Message, r.Detail);
            else ShowResult(ResultKind.Failed, r.Message, r.Detail);
        }

        void CentralRow(SmartSettingsOrigin origin, bool edit, SettingRow row, Control control, string name)
        {
            string text;
            if (!rowText.TryGetValue(row, out text)) rowText[row] = text = row.Desc;
            bool central = origin.IsCentral(name);
            row.Desc = central ? origin.Words + ". " + text : text;
            control.AccessibleDescription = central ? origin.Words : control == timeBox ? "Pick a time or type one, for example 12:15" : null;
            control.Enabled = edit && !central;
            row.Dim = !edit || central;
            row.Invalidate();
        }

        string CentralLine(DateTime now)
        {
            string line = SmartSettingsOrigin.Of(settings).FeedLine(now);
            return line == null ? "" : " " + line;
        }

        internal static List<SmartRow> WaitRows(SmartStatus smart, DateTime now)   // 1.5 (C): also for Remote PC
        {
            List<SmartRow> rows = new List<SmartRow>();
            foreach (KeyValuePair<WaitReason, List<PlannedUpdate>> g in SmartPageText.Groups(smart))
            {
                SmartRow h = new SmartRow();
                h.Header = true;
                h.Chip = SmartPageText.ReasonLabel(g.Key);
                h.ChipTone = SmartPageText.ReasonTone(g.Key);
                h.Primary = SmartText.Count(g.Value.Count, "update");
                rows.Add(h);
                int shown = 0;
                foreach (PlannedUpdate p in g.Value)
                {
                    if (shown++ >= 6) break;
                    SmartRow r = new SmartRow();
                    r.Primary = p.Finding.Update.Title;
                    r.Chip = SmartPageText.KindLabel(p.Finding.Update.Kind);
                    r.Secondary = SmartPageText.WaitLine(p, now); // 1.5.1
                    r.Right = SmartPageText.WhenText(p); // 1.5.1
                    rows.Add(r);
                }
                if (g.Value.Count > 6)
                {
                    SmartRow more = new SmartRow();
                    more.Primary = "and " + (g.Value.Count - 6) + " more";
                    rows.Add(more);
                }
            }
            return rows;
        }

        List<SmartRow> RecentRows()
        {
            List<SmartRow> rows = new List<SmartRow>();
            int n = 0;
            foreach (HistoryEntry e in SmartPageText.Recent(history, DateTime.Now))
            {
                if (n++ >= 8) break;
                SmartRow r = new SmartRow();
                r.Primary = e.Title;
                r.Chip = e.Kind;
                r.Right = e.Time.ToString("ddd d MMM HH:mm", System.Globalization.CultureInfo.InvariantCulture);
                if (e.Result == "SuccessReboot") r.Secondary = "Finishes with a restart.";
                rows.Add(r);
            }
            return rows;
        }

        // Each other tool: what it does, what to change and how it was found. Hidden when the policy turns the warning off.
        List<SmartRow> ToolRows()
        {
            List<SmartRow> rows = new List<SmartRow>();
            if (smart == null || smart.Conflicts == null || !SmartConflicts.WarningsOn(Policy.SmartValue)) return rows;
            foreach (UpdateSourceConflict c in smart.Conflicts)
            {
                if (c == null) continue;
                SmartRow r = new SmartRow();
                r.Primary = c.Text ?? "";
                r.Chip = SmartConflicts.Label(c.Source);
                r.ChipTone = Chips.Warn;
                r.Secondary = "What to change: " + (c.Fix ?? "") + "  Found: " + (c.Evidence ?? "");
                rows.Add(r);
            }
            return rows;
        }

        // The installed version, the agent and the notifiers as they last reported. A part on another version than the installed one for
        // more than 10 minutes gets a warning chip. Not in a demo.
        List<SmartRow> VersionRows(DateTime now)
        {
            List<SmartRow> rows = new List<SmartRow>();
            if (Demo) return rows;
            foreach (SmartVersionRow v in SmartVersionRules.Rows(SmartVersionRules.ReadHere(smart), now))
            {
                SmartRow r = new SmartRow();
                r.Primary = v.Name;
                r.Right = v.Version;
                r.Secondary = v.Detail;
                if (v.Warn) { r.Chip = "Not the installed version"; r.ChipTone = Chips.Warn; }
                rows.Add(r);
            }
            return rows;
        }

        internal static List<SmartRow> HealthRows(SmartStatus smart)   // 1.5 (C): also for Remote PC
        {
            List<SmartRow> rows = new List<SmartRow>();
            if (smart == null) return rows;
            foreach (HealthFinding h in smart.Health)
            {
                SmartRow r = new SmartRow();
                r.Primary = h.Device != null && !string.IsNullOrEmpty(h.Device.Name) ? h.Device.Name : "A device";
                r.Chip = "Held on this PC";
                r.ChipTone = Chips.Warn;
                r.Secondary = h.Text;
                rows.Add(r);
            }
            return rows;
        }

        // ---------- settings ----------

        // The controls into the settings, saved. A change of the on/off switch also makes or removes the tasks.
        void Apply(bool enabledChanged)
        {
            if (loading || !loaded || !Editable) return;
            bool was = settings.Enabled && settings.Mode != SmartMode.Off;
            settings.Mode = (SmartMode)modeSeg.Selected;
            settings.Enabled = settings.Mode != SmartMode.Off;
            settings.Enforcement = (RestartEnforcement)enforceSeg.Selected;
            settings.ForceOutsideActiveHoursOnly = activeHoursToggle.On;
            settings.BlockVendorRestarts = blockToggle.On;
            settings.IncludeOptional = optionalToggle.On;
            settings.AllowBios = biosToggle.On;
            Ring r = (Ring)ring.Selected;
            if (r != settings.Ring)
            {
                settings.Ring = r;
                int[] d = SmartSettingsReader.RingDays(r);
                settings.WaitDays[UpdateKind.Driver] = d[0];
                settings.WaitDays[UpdateKind.Firmware] = d[1];
                settings.WaitDays[UpdateKind.Dock] = d[0];
                settings.WaitDays[UpdateKind.Bios] = d[2];
                settings.WaitDays[UpdateKind.Software] = d[3];
                settings.WaitDays[UpdateKind.Other] = d[3];
            }
            RestartSchedule sc = (RestartSchedule)schedule.Selected;
            if (sc != settings.Schedule)
            {
                settings.Schedule = sc;
                settings.RestartEveryDays = SmartSettingsReader.DefaultEveryDays(sc);
            }
            if (dayBox.SelectedIndex >= 0) settings.RestartDay = Days[dayBox.SelectedIndex];
            if (weekBox.SelectedIndex >= 0) settings.MonthlyWeek = weekBox.SelectedIndex + 1;
            int typed;
            if (SmartText.TryParseClock(timeBox.Text, out typed)) settings.RestartWindowStartMinutes = typed;
            settings.RestartDeadlineHours = (int)deadlineBox.Value;
            Save(enabledChanged, was);
        }

        // 1.6.3: split from Apply, so that a preset is saved the same way.
        void Save(bool enabledChanged, bool was)
        {
            if (!Demo)
            {
                try { SmartSettingsReader.Write(settings); }
                catch (Exception ex) { ShowFailed("Saving the Smart updates settings", ex); return; }
            }
            else Log("Demo: the settings are not saved.");
            rowDay.Visible = settings.Schedule != RestartSchedule.Daily;
            rowWeek.Visible = settings.Schedule == RestartSchedule.Monthly;
            DateTime now = DateTime.Now;
            window.SetLines(new SmartLine(SmartPageText.NextWindowLine(settings, smart != null ? smart.NextWindowStart : null, now), SmartLineStyle.Strong),
                new SmartLine("It rides along with Windows' restart when one is due, so the PC is not restarted twice.", SmartLineStyle.Muted),
                new SmartLine("At most one restart by PatchVice every " + SmartText.Count(settings.RestartEveryDays, "day") + ".", SmartLineStyle.Muted));
            col.Place();
            if (enabledChanged && was != settings.Enabled) ChangeTasks(settings.Enabled);
            else if (!loading) ShowAll(now);
        }

        // The time box takes a picked or a typed time. A wrong one goes back to the saved time.
        void CommitTime()
        {
            if (loading || !loaded) return;
            int min;
            if (SmartText.TryParseClock(timeBox.Text, out min))
            {
                string t = SmartText.Clock(min);
                if (!timeBox.Items.Contains(t)) timeBox.Items.Add(t);
                if (timeBox.Text != t) timeBox.Text = t;
                if (min != settings.RestartWindowStartMinutes) Apply(false);
            }
            else
            {
                string was = SmartText.Clock(settings.RestartWindowStartMinutes);
                if (timeBox.Text != was) { Log("\"" + timeBox.Text + "\" is not a time. Use hours and minutes, for example 12:15."); timeBox.Text = was; }
            }
        }

        void ChangeTasks(bool on)
        {
            // 1.6.3: Turn on starts in Report only.
            bool reports = on && settings.Mode == SmartMode.ReportOnly;
            string done = reports ? "Smart updates are on in Report only." : on ? "Smart updates are on." : "Smart updates are off.";
            if (Demo) { Log("Demo: no task is " + (on ? "created." : "removed.")); ShowAll(DateTime.Now); return; }
            // With PatchVice Service there are no scheduled tasks to make or remove: the service reads the setting.
            if (SvcInstall.IsInstalled())
            {
                ShowDone(done, "PatchVice Service runs Smart updates on this PC, so no scheduled tasks are made or removed.");
                ShowAll(DateTime.Now);
                return;
            }
            string err = null;
            Run(on ? "Turning Smart updates on" : "Turning Smart updates off", delegate ()
            {
                err = on ? SmartTasks.ForThisPc().Register() : SmartTasks.ForThisPc().Unregister();
            }, delegate
            {
                if (err != null) ShowResult(ResultKind.Failed, "The scheduled tasks could not be " + (on ? "created." : "removed."), err);
                else ShowDone(done, on ? "The first run is at the next daily time. Use Run now to start it." : "The scheduled tasks are removed.");
                ShowAll(DateTime.Now);
            });
        }

        // ---------- actions ----------

        void RunNow()
        {
            if (Demo) { Log("Demo: Smart updates would start now."); ShowResult(ResultKind.Info, "Demo: nothing is started.", ""); return; }
            if (!Wiring.IsAdmin)
            {
                ShowResult(ResultKind.Info, "Starting a run needs administrator rights.", "Open PatchVice as administrator, or wait for the daily run.");
                return;
            }
            string err = null;
            Run("Starting Smart updates", delegate ()
            {
                if (SvcInstall.IsInstalled())
                {
                    PipeReply reply = PipeClient.RunNow();
                    if (reply == null || !reply.Ok) err = reply != null && !string.IsNullOrEmpty(reply.Error) ? reply.Error : "PatchVice Service did not answer. Check that the service PatchViceSvc is running.";
                    return;
                }
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo(PatchProcessRules.ResolveSystemTool("schtasks.exe"), "/run /tn \"" + SmartTasks.AgentName + "\"");
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    using (Process p = Process.Start(psi))
                    {
                        p.WaitForExit(15000);
                        if (p.HasExited && p.ExitCode != 0) err = "The task did not start. Turn Smart updates off and on to create it again.";
                    }
                }
                catch (Exception ex) { err = ex.Message; }
            }, delegate
            {
                if (err != null) ShowResult(ResultKind.Failed, "Smart updates could not be started.", err);
                else ShowDone("Smart updates started.", "It runs in the background. Refresh this page in a few minutes.");
            });
        }

        // The user's active hours, for the words on the Restart card (the demo shows 8:00-17:00).
        ActiveHours ActiveHoursNow()
        {
            if (Demo) return new ActiveHours();
            try { return ActiveHoursReader.Read(); }
            catch (Exception) { return new ActiveHours(); }
        }

        // The updates held on this PC: from the state file (administrators can read it), or from the findings in the demo.
        List<string> HeldNow()
        {
            if (Demo)
            {
                List<string> l = new List<string>();
                if (smart != null) foreach (HealthFinding h in smart.Health) if (h.Update != null && !string.IsNullOrEmpty(h.Update.Title)) l.Add(h.Update.Title);
                return l;
            }
            if (!Wiring.IsAdmin) return new List<string>();
            try
            {
                string w;
                return SmartReset.HeldNames(SmartStateStore.Load(SmartPaths.StateFile, out w));
            }
            catch (Exception) { return new List<string>(); }
        }

        void AskReleaseHolds()
        {
            if (heldNames.Count == 0) return;
            string text = "PatchVice will install these updates again when their turn comes:\r\n\r\n  " + string.Join("\r\n  ", heldNames.ToArray()) +
                "\r\n\r\nThey were held because the health check found a problem after they were installed. Release them only when the problem is fixed.";
            if (Dlg.Choose(FindForm(), "Release holds on this PC?", text, "Release", "Cancel") != 0) return;
            if (Demo) { Log("Demo: no hold is released."); ShowResult(ResultKind.Info, "Demo: nothing is changed.", ""); return; }
            string err = null;
            List<string> done = null;
            Run("Releasing holds", delegate ()
            {
                err = SmartReset.ReleaseHoldsOnThisPc(out done);
            }, delegate
            {
                if (err != null) ShowResult(ResultKind.Failed, "The holds could not be released.", err);
                else ShowDone("The holds are released.", SmartReset.Describe(done));
                Reload();
            });
        }

        void CopyStatus()
        {
            string text = SmartPageText.Ticket(settings, smart, DateTime.Now);
            if (Menus.Copy(text)) { Log("Copied the Smart updates status for a ticket."); if (Host != null) Host.Note("Copied for the ticket."); }
        }

        // ---------- 1.5 (B1): reports ----------

        public FlatButton ExportPlanButton { get { return exportPlan; } }

        void OpenReportsFolder()
        {
            string folder = ReportHistory.Folder;
            if (Demo) { Log("Demo: would open " + folder); if (Host != null) Host.Note("Demo: no folder is opened."); return; }
            if (!System.IO.Directory.Exists(folder)) { ShowResult(ResultKind.Info, "There is no report yet.", "Smart updates writes one after each run."); return; }
            string err = ResultActions.Reveal(folder);
            if (err != null) ShowResult(ResultKind.Failed, "The reports folder could not be opened.", err);
        }

        void ExportPlan()
        {
            SmartStatus st = smart;
            if (st == null || st.Items.Count == 0) return;
            ExportCsv("PatchVice-plan", delegate (string sep) { return PlanCsv.Make(st, sep); });
        }

        void AskRestart()
        {
            if (Dlg.Choose(FindForm(), "Restart this PC?", "Windows will restart in 30 seconds. Save your work first.", "Restart now", "Not now") != 0) return;
            string err = PcService.RestartWindows();
            if (err != null) { ShowResult(ResultKind.Failed, err, ""); return; }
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
            l.Add(new PageCommand("Run Smart updates now", "Starts the background run", delegate { RunNow(); }));
            l.Add(new PageCommand("Copy the Smart updates status", "A short text for a ticket", delegate { CopyStatus(); }));
            l.Add(new PageCommand("Open the log folder", "The logs of the installs", delegate { OpenLogFolder(); }));
            l.Add(new PageCommand("Open the reports folder", "The report of each day", delegate { OpenReportsFolder(); })); // 1.5 (B1)
            l.Add(new PageCommand("Export the plan", "What waits and why, as a CSV file", delegate { ExportPlan(); }));
            l.Add(new PageCommand("Export settings", "The Smart updates settings for other PCs", delegate { ExportSettings(); })); // 1.6.3
            return l;
        }

        // 1.5.1: the policy values behind the read only settings; a demo shows made-up ones.
        bool demoPolicy;

        object PolicyValue(string name)
        {
            if (!Demo) return Policy.SmartValue(name);
            object v;
            return DemoSmart.PolicyValues().TryGetValue(name, out v) ? v : null;
        }

        bool PolicyFromUser(string name)
        {
            return !Demo && Policy.SmartIsUserPolicy(name);
        }

        void CopyPolicyValues()
        {
            string text = SmartPolicyText.CopyText(PolicyValue, PolicyFromUser);
            if (!Menus.Copy(text)) return;
            Log("Copied the policy values.");
            if (Host != null) Host.Note("Copied the policy values.");
        }

        public NoticeBar PolicyBar { get { return policyBar; } }

        // --select report: a PC that only reports, with the settings of the Balanced preset.
        // --select policy: settings that a policy sets. --select notice-restart, notice-deadline, notice-countdown, notice-info, notice-confirm: the card of a notice on a made-up desktop.
        public override void Shot(ShotRequest r)
        {
            string sel = r != null ? r.Select : null;
            demoPolicy = sel == "policy"; // 1.5.1
            Reload();
            if (sel == "report") // 1.6.3
            {
                SmartPresets.Apply(settings, SmartPreset.Balanced);
                settings.Mode = SmartMode.ReportOnly;
                ShowAll(DateTime.Now);
            }
            if (sel == null || !sel.StartsWith("notice", StringComparison.Ordinal)) return;
            string kind = sel.Length > 7 ? sel.Substring(7) : "restart";
            bool confirm = kind == "confirm";
            if (confirm) kind = "restart";
            DateTime now = DateTime.Now;
            foreach (Control c in new Control[] { policyBar, adminBar, status, reportBar, pending, window, waits, recent, health, settingsTitle, rowPreset, rowEnabled, rowRing, rowSchedule, rowDay, rowWeek, rowTime, rowDeadline, rowOptional, rowBios, rowEnforce, rowActive, rowBlock, actions })
                c.Visible = false;
            preview.View.Clock = delegate { return now; };
            preview.View.SetModel(DemoSmart.Notice(kind, now));
            if (confirm) preview.View.ShowConfirm();
            preview.Visible = true;
            col.Place();
        }
    }
}
