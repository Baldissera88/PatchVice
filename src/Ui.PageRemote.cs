namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Globalization;
    using System.Threading;
    using System.Windows.Forms;

    // Remote PC: the Smart updates of another PC, read over its administrative share, and "Check now".
    public sealed class RemotePage : PcPage
    {
        public const string DriveSetting = "RemoteSystemDrive";

        readonly PcColumn col = new PcColumn();
        readonly RemoteConnectBar bar = new RemoteConnectBar();
        readonly NoticeBar problemBar, deniedBar, notesBar;
        readonly StatusCard card = new StatusCard();
        readonly SmartInfoCard pending = new SmartInfoCard("Restart pending");
        readonly SmartListCard waits = new SmartListCard("What waits and why");
        readonly SmartListCard recent = new SmartListCard("Installed recently");
        readonly SmartListCard health = new SmartListCard("Health check");
        readonly SmartListCard tools = new SmartListCard("Other update tools on that PC");
        readonly SectionTitle historyTitle = new SectionTitle("History");
        readonly ListView history;
        readonly SectionTitle logTitle = new SectionTitle("Log of PatchVice Service");
        readonly TextBox logBox = new TextBox();
        readonly ActionCard actions = new ActionCard("Export");
        readonly FlatButton checkNow, exportPlan, exportStatus;
        readonly ComboBox driveBox = new ComboBox();
        readonly SettingRow driveRow;

        RemotePc pc;
        IRemoteFiles shown;          // the files the PC on the page was read from
        string signedInHost;         // a connection with another account, closed when the page leaves that PC

        public override string Id { get { return PageIds.Remote; } }
        public override string Title { get { return "Remote PC"; } }
        public override string Hint { get { return "Another PC on your network: what waits there and why, its history and log, and Check now."; } }

        public RemotePage()
        {
            MarkBeta(); // 1.6.3
            problemBar = new NoticeBar("", Chips.Warn, Glyph.Warning, null, null);
            deniedBar = new NoticeBar("", Chips.Warn, Glyph.Shield, "Use another account", delegate { UseOtherAccount(); });
            notesBar = new NoticeBar("", Chips.Warn, Glyph.Info, null, null);
            problemBar.Visible = false;
            deniedBar.Visible = false;
            notesBar.Visible = false;

            bar.Connect.Click += delegate { ConnectNow(); };
            bar.Computer.Box.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; e.Handled = true; ConnectNow(); }
            };

            checkNow = LocalUi.Head("Check now", Glyph.Reload, true, delegate { AskCheckNow(); });
            checkNow.AccessibleName = "Ask that PC to check for updates now";
            card.AddButton(checkNow);
            exportPlan = LocalUi.Head("Export the plan (CSV)", Glyph.Save, false, delegate { ExportPlan(); });
            exportStatus = LocalUi.Head("Export the status (JSON)", Glyph.Save, false, delegate { ExportStatus(); });
            actions.Add(exportPlan);
            actions.Add(exportStatus);

            waits.Empty = "Nothing waits. Everything that fits that PC is installed.";
            recent.Empty = "Nothing was installed in the last 7 days.";
            health.Empty = "No problems found after the last updates.";
            tools.Empty = "No other update tools found.";

            history = PcLists.Make("History of that PC", 1, "When|150", "Update|260", "Kind|80", "Version|150", "Result|210");
            history.Height = Dpi.S(220);

            logBox.Multiline = true;
            logBox.ReadOnly = true;
            logBox.WordWrap = false;
            logBox.ScrollBars = ScrollBars.Both;
            logBox.MaxLength = 0;
            logBox.Height = Dpi.S(200);
            logBox.Font = Fonts.Small;
            logBox.AccessibleName = "Log of PatchVice Service on that PC";

            driveBox.DropDownStyle = ComboBoxStyle.DropDownList;
            driveBox.FlatStyle = FlatStyle.Flat;
            driveBox.Width = Dpi.S(70);
            for (char c = 'C'; c <= 'Z'; c++) driveBox.Items.Add(c + ":");
            driveBox.SelectedItem = (RemotePcName.Drive(Settings.Get(DriveSetting)) ?? "C") + ":";
            if (driveBox.SelectedIndex < 0) driveBox.SelectedIndex = 0;
            driveBox.SelectedIndexChanged += delegate { if (!Demo) Settings.Set(DriveSetting, Drive); };
            driveBox.AccessibleName = "System drive of remote PCs";
            driveRow = new SettingRow(Glyph.Server, "System drive of remote PCs", "The drive Windows is on. It is reached through the share of that drive, for example C$.", driveBox);

            col.Add(bar);
            col.Add(deniedBar);
            col.Add(problemBar);
            col.Add(notesBar);
            col.Add(card);
            col.Add(pending);
            col.Add(waits);
            col.Add(recent);
            col.Add(health);
            col.Add(tools);
            col.Add(historyTitle);
            col.Add(history);
            col.Add(logTitle);
            col.Add(logBox);
            col.Add(actions);
            col.Add(driveRow);
            Body.Controls.Add(col);
            ShowPc(null);
        }

        string Drive { get { return RemotePcName.Drive(driveBox.SelectedItem as string) ?? "C"; } }

        // What is on the page, for tests and the other pages.
        public RemotePc Current { get { return pc; } }
        public TextBox ComputerBox { get { return bar.Computer.Box; } }
        public SmartListCard WaitCard { get { return waits; } }
        public FlatButton CheckNowButton { get { return checkNow; } }

        public override void Activate(ShellContext ctx, string state)
        {
            base.Activate(ctx, state);
            if (Demo && bar.Computer.Box.Text.Length == 0) bar.Computer.Box.Text = DemoRemotePc.Name;
            col.Place();
        }

        public override void FocusFirst() { bar.Computer.Box.Focus(); }

        public override bool FocusSearch()
        {
            bar.Computer.Box.Focus();
            bar.Computer.Box.SelectAll();
            return true;
        }

        public override void RefreshPage()
        {
            if (pc != null && !IsBusy) ConnectNow();
        }

        // "Open in Remote PC" from another page: the name is in Paths.
        public override void Receive(Handoff h)
        {
            string name = h == null ? null : h.Paths != null && h.Paths.Length > 0 ? h.Paths[0] : h.Path;
            if (string.IsNullOrEmpty(name)) return;
            bar.Computer.Box.Text = name;
            ConnectNow();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) SignOut(null);
            base.Dispose(disposing);
        }

        // ---------- connect ----------

        IRemoteFiles FilesFor(string name)
        {
            return Demo ? (IRemoteFiles)DemoRemotePc.Files(name, Drive, DateTime.Now) : new UncRemoteFiles();
        }

        RemotePcReader Reader(IRemoteFiles files)
        {
            RemotePcReader r = new RemotePcReader(files);
            if (Demo) r.PathHost = null;
            return r;
        }

        public void ConnectNow()
        {
            if (IsBusy) return;
            string error;
            string name = RemotePcName.Check(bar.Computer.Box.Text, out error);
            // The data of the PC before is never left under a new name.
            ShowPc(null);
            ClearResult();
            if (name == null)
            {
                problemBar.Message = error + " Use letters, digits, hyphens and dots, for example PC-0123.";
                problemBar.Visible = true;
                col.Place();
                return;
            }
            SignOut(name);
            IRemoteFiles files = FilesFor(name);
            RemotePcReader reader = Reader(files);
            string drive = Drive;
            RemotePc got = null;
            NextBusyLabel = "Connecting...";
            Run("Reading " + name, delegate (IJob job) { got = reader.Read(name, drive, job.Cancel); }, delegate
            {
                shown = files;
                ShowPc(got);
                if (got.Problem == RemotePcProblem.None) ShowDone("Read " + got.Name + ".");
            });
        }

        void SignOut(string next)
        {
            if (signedInHost == null || string.Equals(signedInHost, next, StringComparison.OrdinalIgnoreCase)) return;
            RemoteLogin.Disconnect(signedInHost);
            signedInHost = null;
        }

        void UseOtherAccount()
        {
            if (pc == null || IsBusy) return;
            string name = pc.Name;
            string user = RemoteLogin.RememberedUser(name), password;
            bool save;
            try
            {
                if (!RemoteLogin.Prompt(FindForm(), name, pc.ErrorCode == RemoteLogin.ErrBadPassword ? pc.ErrorCode : 0, ref user, out password, out save, false)) return;
            }
            catch (Exception ex) { ShowFailed("Asking for the account", ex); return; }
            int result = 0;
            string note = null;
            Run("Signing in to " + name, delegate ()
            {
                result = RemoteLogin.Connect(name, user, password, out note);
                password = null;
            }, delegate
            {
                if (result != 0) { ShowResult(ResultKind.Failed, "The sign-in to " + name + " did not work.", RemoteLogin.Explain(result, name)); return; }
                signedInHost = name;
                if (note != null) Log(note);
                ConnectNow();
            });
        }

        // ---------- show ----------

        public void ShowPc(RemotePc value)
        {
            pc = value;
            if (value == null) shown = null;
            DateTime now = DateTime.Now;
            bool denied = pc != null && pc.Problem == RemotePcProblem.AccessDenied;
            deniedBar.Visible = denied;
            if (denied) deniedBar.Message = pc.Sentence + " " + pc.Todo;
            problemBar.Visible = pc != null && pc.Problem != RemotePcProblem.None && !denied;
            if (problemBar.Visible) problemBar.Message = pc.Sentence + " " + pc.Todo;
            notesBar.Visible = pc != null && pc.Notes.Count > 0;
            if (notesBar.Visible) notesBar.Message = string.Join(" ", pc.Notes.ToArray());

            // There is something to show when the PC answered and PatchVice is there.
            bool data = pc != null && (pc.Status != null || pc.Version != null || pc.History.Count > 0 || pc.LogLines.Count > 0);
            SmartStatus st = data ? pc.Status : null;
            foreach (Control c in new Control[] { card, historyTitle, history, actions }) c.Visible = data;
            waits.Visible = recent.Visible = health.Visible = st != null;
            logTitle.Visible = logBox.Visible = data && pc.LogLines.Count > 0;

            bool restart = st != null && st.Enabled && (st.Notice == NoticeLevel.RestartNeeded || st.Notice == NoticeLevel.DeadlineSoon || st.Notice == NoticeLevel.Countdown);
            pending.Visible = restart;
            if (restart)
            {
                pending.Chip = "Restart needed";
                pending.ChipTone = Chips.Warn;
                List<SmartLine> lines = new List<SmartLine>();
                bool overdue = st.RestartDeadline.HasValue && st.RestartDeadline.Value <= now;
                if (st.RestartDeadline.HasValue) lines.Add(new SmartLine((overdue ? "Overdue since " : "Restart before ") + SmartText.At(st.RestartDeadline.Value, now), SmartLineStyle.Strong));
                if (!string.IsNullOrEmpty(st.ForceHeldBecause)) lines.Add(new SmartLine(st.ForceHeldBecause, SmartLineStyle.Strong));
                if (!string.IsNullOrEmpty(st.NoticeText) && st.NoticeText != st.ForceHeldBecause) lines.Add(new SmartLine(st.NoticeText, SmartLineStyle.Normal));
                pending.SetLines(lines.ToArray());
            }

            if (data)
            {
                string detail = "No status from Smart updates.";
                bool on = st != null && st.Enabled && st.Mode != SmartMode.Off;
                if (st != null)
                {
                    SmartSettings s = new SmartSettings();
                    s.Enabled = st.Enabled;
                    s.Mode = st.Mode;
                    s.Ring = st.Ring;
                    detail = SmartPageText.Headline(s, st);
                    if (on && !string.IsNullOrEmpty(st.Summary)) detail += " " + st.Summary;
                    if (!string.IsNullOrEmpty(st.LastError)) detail += " Last problem: " + st.LastError;
                    if (st.NextWindowStart.HasValue && st.NextWindowStart.Value > now) detail += " Next restart window: " + SmartText.At(st.NextWindowStart.Value, now) + ".";
                }
                card.Set(new StatusLine
                {
                    Tone = pc.Problem != RemotePcProblem.None ? StatusTone.Warn : on ? StatusTone.Good : StatusTone.Info,
                    Headline = pc.Name,
                    Detail = detail
                }, RemotePcText.Facts(pc, now));
            }

            string why;
            bool canAsk = RemotePcText.CanCheckNow(pc, out why);
            checkNow.Enabled = canAsk;
            checkNow.AccessibleDescription = why ?? "";
            exportPlan.Enabled = st != null;
            exportStatus.Enabled = pc != null && pc.StatusText != null;

            waits.SetRows(SmartPage.WaitRows(st, now));
            recent.SetRows(RecentRows(now));
            List<SmartRow> healthRows = SmartPage.HealthRows(st);
            if (data) foreach (string h in pc.HeldNames)
            {
                SmartRow r = new SmartRow();
                r.Primary = h;
                r.Chip = "Held on this PC";
                r.ChipTone = Chips.Warn;
                healthRows.Add(r);
            }
            health.SetRows(healthRows);
            List<SmartRow> toolRows = ToolRows(st);
            tools.SetRows(toolRows);
            tools.Visible = toolRows.Count > 0;

            List<ListViewItem> items = new List<ListViewItem>();
            if (pc != null)
                foreach (HistoryEntry h in pc.History)
                {
                    string version = string.IsNullOrEmpty(h.FromVersion) ? (h.ToVersion ?? "") : h.FromVersion + " -> " + (h.ToVersion ?? "");
                    string when = h.Time.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture) + "\u0001" + h.Time.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
                    items.Add(PcLists.Row(h, when, h.Title, h.Kind, version, PcText.ResultText(h.Result)));
                }
            PcLists.Fill(history, items);
            logBox.Text = pc == null ? "" : string.Join("\r\n", pc.LogLines.ToArray());
            // The newest lines are at the end.
            logBox.SelectionStart = logBox.TextLength;
            logBox.SelectionLength = 0;
            if (logBox.IsHandleCreated) logBox.ScrollToCaret();
            col.Place();
        }

        List<SmartRow> RecentRows(DateTime now)
        {
            List<SmartRow> rows = new List<SmartRow>();
            if (pc == null) return rows;
            foreach (HistoryEntry e in SmartPageText.Recent(pc.History, now))
            {
                if (rows.Count >= 8) break;
                SmartRow r = new SmartRow();
                r.Primary = e.Title;
                r.Chip = e.Kind;
                r.Right = e.Time.ToString("ddd d MMM HH:mm", CultureInfo.InvariantCulture);
                if (e.Result == "SuccessReboot") r.Secondary = "Finishes with a restart.";
                rows.Add(r);
            }
            return rows;
        }

        // As on the Smart updates page, but whether to warn is not decided by the policy of this PC.
        static List<SmartRow> ToolRows(SmartStatus st)
        {
            List<SmartRow> rows = new List<SmartRow>();
            if (st == null) return rows;
            foreach (UpdateSourceConflict c in st.Conflicts)
            {
                SmartRow r = new SmartRow();
                r.Primary = c.Text ?? "";
                r.Chip = SmartConflicts.Label(c.Source);
                r.ChipTone = Chips.Warn;
                r.Secondary = "What to change: " + (c.Fix ?? "") + "  Found: " + (c.Evidence ?? "");
                rows.Add(r);
            }
            return rows;
        }

        // ---------- actions ----------

        void AskCheckNow()
        {
            string why;
            if (IsBusy) return;
            if (!RemotePcText.CanCheckNow(pc, out why)) { ShowResult(ResultKind.Info, "Check now cannot be asked for.", why); return; }
            if (Policy.ReadOnly) { ShowResult(ResultKind.Info, "Read only: set by your administrator.", "PatchVice reads other PCs but asks nothing of them."); return; }
            string name = pc.Name, drive = pc.Drive;
            string text = "PatchVice on " + name + " checks for updates now. The mode of that PC (" + RemotePcText.ModeText(pc.Status) + ") decides whether anything is installed: in Report only nothing is.";
            if (Dlg.Choose(FindForm(), "Check now on " + name + "?", text, "Check now", "Cancel") != 0) return;
            if (Demo) { ShowResult(ResultKind.Info, "Demo: nothing is sent.", ""); return; }
            RemotePcReader reader = Reader(shown ?? new UncRemoteFiles());
            string error = null;
            Run("Asking " + name + " to check now", delegate (IJob job) { error = reader.AskCheckNow(name, drive, job.Cancel); }, delegate
            {
                if (error != null) ShowResult(ResultKind.Failed, "The request was not sent.", error);
                else
                {
                    Log("Asked " + name + " to check now.");
                    ShowDone("Asked " + name + " to check now.", "A request within 5 minutes of the last one is not started. Press Connect again in a few minutes.");
                }
            });
        }

        string FileName(string stem, string ext)
        {
            return stem + "-" + pc.Name + "-" + DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ext;
        }

        void ExportPlan()
        {
            if (pc == null || pc.Status == null) return;
            string path = SaveText("Export the plan", FileName("PatchVice-plan", ".csv"), "CSV file (*.csv)|*.csv", RemotePcText.PlanCsv(pc, PcReport.ListSeparator()));
            if (path == null) return;
            Log("Saved " + path);
            ShowDone("Saved the CSV file.", OpenFolderAction(path, "Show in folder"));
        }

        void ExportStatus()
        {
            if (pc == null || pc.StatusText == null) return;
            string path = SaveText("Export the status", FileName("PatchVice-status", ".json"), "JSON file (*.json)|*.json", pc.StatusText);
            if (path == null) return;
            Log("Saved " + path);
            ShowDone("Saved the status file.", OpenFolderAction(path, "Show in folder"));
        }

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            l.Add(new PageCommand("Connect to a PC", "Type its name", delegate { FocusSearch(); }));
            l.Add(new PageCommand("Check now on that PC", "PatchVice Service there starts a run", delegate { AskCheckNow(); }));
            l.Add(new PageCommand("Export the plan of that PC", "A CSV file of what waits and why", delegate { ExportPlan(); }));
            l.Add(new PageCommand("Export the status of that PC", "The status as a JSON file", delegate { ExportStatus(); }));
            return l;
        }

        public override void Shot(ShotRequest r)
        {
            bar.Computer.Box.Text = DemoRemotePc.Name;
            IRemoteFiles files = FilesFor(DemoRemotePc.Name);
            ShowPc(Reader(files).Read(DemoRemotePc.Name, Drive, CancellationToken.None));
            shown = files;
        }
    }

    // "Computer name" with its box and the Connect button, in one row.
    public sealed class RemoteConnectBar : Panel, IMeasured, IThemed
    {
        readonly Label label = new Label();
        public readonly FluentTextBox Computer = new FluentTextBox(Glyph.Computer, "PC-0123 or pc-0123.contoso.example");
        public readonly FlatButton Connect;

        public RemoteConnectBar()
        {
            label.Text = "Computer name";
            label.AutoSize = true;
            Computer.Box.AccessibleName = "Computer name";
            Computer.Box.MaxLength = RemotePcName.MaxLength + 2;
            Computer.AccessibleName = "Computer name";
            Connect = LocalUi.Head("Connect", Glyph.Forward, true, delegate { });
            Connect.AccessibleName = "Connect to the computer";
            Controls.Add(label);
            Controls.Add(Computer);
            Controls.Add(Connect);
        }

        public int Measure(int width) { return Math.Max(Computer.Height, Connect.Height) + Dpi.S(4); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int h = Math.Max(Computer.Height, Connect.Height);
            Size ls = label.PreferredSize;
            label.Location = new Point(0, (h - ls.Height) / 2);
            int x = ls.Width + Dpi.S(10);
            int w = Math.Max(Dpi.S(120), Math.Min(Dpi.S(340), Width - x - Connect.Width - Dpi.S(10)));
            Computer.SetBounds(x, (h - Computer.Height) / 2, w, Computer.Height);
            Connect.Location = new Point(x + w + Dpi.S(10), (h - Connect.Height) / 2);
        }

        public void ApplyTheme(Theme t)
        {
            BackColor = t.Bg;
            label.ForeColor = t.Text;
            label.BackColor = t.Bg;
            Computer.ApplyTheme(t);
            Connect.ApplyTheme(t);
            PerformLayout();
        }
    }
}
