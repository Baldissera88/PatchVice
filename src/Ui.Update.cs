namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Drawing;
    using System.Globalization;
    using System.Threading;
    using System.Threading.Tasks;
    using System.Windows.Forms;

    // Settings > Updates, and what the window does with the answer from GitHub.
    public static class UpdatesUi
    {
        // The last answer from GitHub in this run, for Settings.
        public static UpdateInfo Last;
        // Set by the main window: asks and installs.
        public static Action<UpdateInfo> Install;
        // Screenshots show this instead of asking GitHub.
        public static UpdateInfo Demo;

        // The version in use: the real one, or the made-up older one of a screenshot.
        public static string Have
        {
            get { return Demo != null ? "1.0.0" : AppInfo.Version; }
        }

        public static UpdateInfo DemoInfo()
        {
            UpdateInfo r = new UpdateInfo();
            r.Latest = "1.1.0";
            r.Newer = true;
            r.Url = Updates.ReleasesUrl + "/tag/v1.1.0";
            r.MsiUrl = Updates.ReleasesUrl + "/download/v1.1.0/PatchVice.msi";
            r.ExeUrl = Updates.ReleasesUrl + "/download/v1.1.0/PatchVice.exe";
            r.SumsUrl = Updates.ReleasesUrl + "/download/v1.1.0/SHA256SUMS.txt";
            r.CheckedUtc = DateTime.UtcNow.AddMinutes(-3);
            r.Notes = ReleaseNotes.Section(ReleaseNotes.Changelog, "1.1.0");
            r.Notes = r.Notes ?? "No release notes were published with this version.";
            return r;
        }

        public static void OpenUrl(string url)
        {
            try { Process.Start(url); }
            catch (Exception) { Safe.Say("Could not open " + url); }
        }

        static string WhenText(DateTime utc)
        {
            return utc.ToLocalTime().ToString("d MMMM yyyy HH:mm", CultureInfo.CurrentCulture);
        }

        // The rows of Settings > Updates that PatchVice makes: the check, and the version with Check now and Install.
        public static List<Control> SettingRows(Theme theme, MethodInvoker relayout)
        {
            List<Control> l = new List<Control>();
            string blocked = Demo != null ? null : Updates.Blocked;
            bool policy = Demo == null && blocked != null && blocked.IndexOf(UpdateGate.PolicyValue, StringComparison.Ordinal) >= 0;
            if (policy)
            {
                SettingRow pol = new SettingRow(Glyph.Reload, "Check for updates when PatchVice opens", blocked, null);
                pol.Value = "Off";
                l.Add(pol);
            }
            else
            {
                FluentToggle tog = new FluentToggle();
                tog.SetSilently(Settings.GetBool(PrefKeys.UpdateCheck, true));
                tog.Changed += Safe.Wrap(delegate { if (Demo == null) Settings.SetBool(PrefKeys.UpdateCheck, tog.On); });
                l.Add(new SettingRow(Glyph.Reload, "Check for updates when PatchVice opens", "", tog));
            }

            FlatButton b = new FlatButton("Check now", Glyph.None);
            b.Compact = true;
            b.Outline = true;
            SettingRow row = new SettingRow(Glyph.Info, "Updates", "", b);
            UpdateInfo shown = Demo ?? Last;
            MethodInvoker show = null;
            show = delegate
            {
                UpdateInfo r = shown;
                string desc, text;
                DateTime? last = Demo != null ? (DateTime?)Demo.CheckedUtc : Updates.LastChecked;
                string when = last.HasValue ? " Last checked " + WhenText(last.Value) + "." : " Not checked yet.";
                string where = " Releases are published on " + Updates.ReleasesUrl + ".";
                if (blocked != null && !policy) { desc = blocked + where; text = "Check now"; }
                else if (policy) { desc = where.TrimStart(); text = "Check now"; }
                else if (r == null) { desc = "You have PatchVice " + AppInfo.Version + "." + when + where; text = "Check now"; }
                else if (r.Error != null) { desc = r.Error + when + where; text = "Check now"; }
                else if (r.Newer)
                {
                    bool can = Demo != null || r.CanInstall;
                    desc = "PatchVice " + r.Latest + " is out. You have " + Have + "." + when + " " + (can ? "Install downloads it from GitHub, checks it against the release's checksum and installs it. PatchVice then opens again with the file you had open." : "Download opens the release page.");
                    text = (can ? "Install " : "Download ") + r.Latest;
                }
                else { desc = "You have the latest version, " + AppInfo.Version + "." + when; text = "Check now"; }
                row.Desc = desc;
                b.Text = text;
                b.AutoWidth();
                b.Width += Dpi.S(8);
                b.Enabled = blocked == null;
                row.PerformLayout();
                row.Invalidate();
                if (relayout != null) relayout();
            };
            b.Click += Safe.Wrap(delegate
            {
                UpdateInfo r = shown;
                if (Demo != null) return;
                if (r != null && r.Newer)
                {
                    if (r.CanInstall && Install != null)
                    {
                        Form f = row.FindForm();
                        UpdateInfo go = r;
                        if (f != null && f.Modal)
                        {
                            f.FormClosed += delegate { Install(go); };
                            f.Close();
                        }
                        else Install(go);
                    }
                    else OpenUrl(r.Url);
                    return;
                }
                blocked = Updates.Blocked;
                if (blocked != null) { show(); return; }
                b.Enabled = false;
                row.Desc = "Checking GitHub\u2026";
                row.Invalidate();
                Updates.CheckAsync(delegate (UpdateInfo res)
                {
                    try
                    {
                        if (row.IsDisposed || !row.IsHandleCreated) return;
                        row.BeginInvoke((MethodInvoker)delegate
                        {
                            shown = res;
                            if (res.Error == null) Last = res;
                            show();
                        });
                    }
                    catch (InvalidOperationException) { }
                });
            });
            b.ApplyTheme(theme);
            show();
            l.Add(row);
            return l;
        }
    }

    // At the right of the Activity strip: a newer PatchVice is out. Installs only when clicked.
    public sealed class UpdateNote : FlatControl
    {
        public event EventHandler ActionClicked;
        string action = "Install";
        bool working;

        public UpdateNote()
        {
            Cursor = Cursors.Hand;
            TabStop = false;
            Visible = false;
        }

        public void Say(string text, string actionText)
        {
            Text = text;
            action = actionText;
            working = actionText == null;
            Cursor = working ? Cursors.Default : Cursors.Hand;
            Width = Dpi.S(12) + Draw.Measure(Text, Fonts.Small).Width + (working ? 0 : Dpi.S(30) + Draw.Measure(action, Fonts.SmallSemibold).Width) + Dpi.S(4);
            Invalidate();
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (!working && ActionClicked != null) ActionClicked(this, e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : T.Bg);
            int tw = Draw.Measure(Text, Fonts.Small).Width;
            int x = Dpi.S(6);
            Draw.Text(g, Text, Fonts.Small, new Rectangle(x, 0, tw + 2, Height), T.Text2, Draw.Line);
            if (working) return;
            x += tw + Dpi.S(8);
            Draw.Text(g, "\u00B7", Fonts.Small, new Rectangle(x, 0, Dpi.S(10), Height), T.Text3, Draw.Line);
            Font f = hover ? new Font(Fonts.SmallSemibold, FontStyle.Underline) : Fonts.SmallSemibold;
            try { Draw.Text(g, action, f, new Rectangle(x + Dpi.S(14), 0, Math.Max(0, Width - x - Dpi.S(14)), Height), T.Accent, Draw.Line); }
            finally { if (hover) f.Dispose(); }
        }
    }

    // The release notes in a card, as high as the notes are. The text keeps a line length that reads well and is left aligned.
    public sealed class NotesCard : Panel, IThemed, IMeasured
    {
        public const int MaxTextWidth = 640;
        Theme theme = Theme.Light();
        readonly NotesView view = new NotesView();
        readonly string caption;

        public NotesCard(string markdown) : this(markdown, null)
        {
        }

        // caption: a line above the notes, such as the date of the release.
        public NotesCard(string markdown, string caption)
        {
            this.caption = string.IsNullOrEmpty(caption) ? null : caption;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Controls.Add(view);
            view.Markdown = string.IsNullOrEmpty(markdown) ? "No release notes were published with this version." : markdown;
        }

        int Top0
        {
            get { return Dpi.S(14) + (caption != null ? Fonts.Small.Height + Dpi.S(8) : 0); }
        }

        public int Measure(int width)
        {
            int w = Math.Max(Dpi.S(100), Math.Min(Dpi.S(MaxTextWidth), width - Dpi.S(44)));
            view.Width = w;
            view.LayoutNotes();
            view.Location = new Point(Dpi.S(22), Top0);
            return Top0 + view.Height + Dpi.S(14);
        }

        public void ApplyTheme(Theme t)
        {
            theme = t;
            BackColor = t.Card;
            view.ApplyTheme(t);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? Parent.BackColor : theme.Bg);
            Draw.Card(e.Graphics, ClientRectangle, theme);
            if (caption != null)
                Draw.Text(e.Graphics, caption, Fonts.Small, new Rectangle(Dpi.S(22), Dpi.S(14), Math.Max(0, Width - Dpi.S(44)), Fonts.Small.Height + 2), theme.Text3, Draw.Line);
        }
    }

    // Asks before an update is downloaded: the version you have and the new one, what Install does, the notes, and the buttons.
    public sealed class UpdateDialog : PageForm
    {
        public UpdateDialog(Theme t, UpdateInfo r, bool msi) : base("Update PatchVice", t)
        {
            Size = new Size(Dpi.S(720), Dpi.S(640));
            Add(new SectionTitle("PatchVice " + r.Latest + " is out"));
            SettingRow row = new SettingRow(Glyph.Info, "You have " + UpdatesUi.Have, InstallLine(msi), null);
            row.Value = "New: " + r.Latest;
            Add(row);
            string date;
            string notes = ReleaseNotes.Tidy(r.Notes, out date);
            Add(new SectionTitle("What's new in " + r.Latest));
            Add(new NotesCard(notes, date));
            CloseAs("Not now", false);
            // Docked from the right: Not now, then Release page, then Install.
            Footer("Release page", false, delegate { DialogResult = DialogResult.No; Close(); });
            Footer("Install", true, delegate { DialogResult = DialogResult.Yes; Close(); });
        }

        // What Install does, in one short line.
        public static string InstallLine(bool msi)
        {
            return msi
                ? "Install downloads PatchVice.msi, checks it against the release's checksums and installs it. PatchVice closes and opens again with the file you had open. Windows asks for administrator rights."
                : "Install downloads PatchVice.exe, checks it against the release's checksums and replaces this copy. PatchVice closes and opens again with the file you had open.";
        }
    }

    public sealed partial class MainForm
    {
        UpdateNote updateNote;
        UpdateInfo pendingUpdate;
        bool installingUpdate;
        // Set by the worker before it closes the update window when the helper took over, so it is never read too early.
        volatile bool updateHandedOff;
        System.Windows.Forms.Timer updateTimer;

        // What stops an update check here. Runs on any thread.
        string UpdateBlocked()
        {
            return UpdateGate.ForThisDevice(IsShot, false);
        }

        // What stops an install here, read when Install is pressed: the same places as the check, in the words of an install.
        string InstallBlocked()
        {
            return UpdateGate.ForThisDevice(IsShot, false, true);
        }

        // About 8 seconds after the window is shown (when the last check is 4 hours old or older), then every 6 hours while PatchVice is open.
        void StartUpdateCheck()
        {
            Updates.Gate = UpdateBlocked;
            UpdatesUi.Install = delegate (UpdateInfo r) { SafeInvoke(delegate { InstallUpdate(r); }); };
            if (IsShot) return;
            // An install was started before this start: say so when it did not change the version.
            string expected = Settings.Get(Updates.ExpectedPref);
            if (!string.IsNullOrEmpty(expected))
            {
                Settings.Remove(Updates.ExpectedPref);
                string still = Updates.NotInstalled(expected, AppInfo.Version);
                if (still == null) { Telemetry.Count("update_installed"); NoteUpdateTiming(); } // 1.5.1
                else
                {
                    System.Windows.Forms.Timer once = new System.Windows.Forms.Timer();
                    once.Interval = 1500;
                    once.Tick += Safe.Wrap(delegate
                    {
                        once.Stop();
                        once.Dispose();
                        if (IsDisposed) return;
                        if (MessageBox.Show(this, still + "\r\n\r\nOpen the release page?", "Update PatchVice", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                            UpdatesUi.OpenUrl(Updates.ReleasesUrl);
                    });
                    once.Start();
                }
            }
            VersionGlue.CheckNow = delegate { SafeInvoke(CheckFromCard); };
            VersionGlue.UpdateNow = delegate { SafeInvoke(UpdateFromCard); };
            bool open = true;
            updateTimer = new System.Windows.Forms.Timer();
            updateTimer.Interval = (int)Updates.FirstCheckAfter.TotalMilliseconds;
            updateTimer.Tick += Safe.Wrap(delegate
            {
                updateTimer.Interval = (int)Updates.CheckEvery.TotalMilliseconds;
                bool first = open;
                open = false;
                if (installingUpdate) return;
                // At most one check in 4 hours, and none when the setting or the policy says no. The answer of the last check is still shown.
                if (!VersionGlue.DueOnOpen(true))
                {
                    if (first) ShowRemembered();
                    return;
                }
                Updates.CheckAsync(delegate (UpdateInfo r) { SafeInvoke(delegate { UpdateFound(r); }); });
            });
            updateTimer.Start();
        }

        // Try again and Check now on the Home card: asks GitHub now, whatever the last check was.
        void CheckFromCard()
        {
            if (installingUpdate || Updates.Blocked != null) return;
            Updates.CheckAsync(delegate (UpdateInfo r) { SafeInvoke(delegate { UpdateFound(r); }); });
        }

        // The Update button of the card and of the note: only here does an install start, and only after the person pressed it.
        void UpdateFromCard()
        {
            if (installingUpdate) return;
            UpdateInfo r = pendingUpdate;
            if (r != null && !r.FromMemory) { InstallUpdate(r); return; }
            if (Updates.Blocked != null) return;
            // Remembered from an earlier check: ask GitHub again for the files of the release, then install.
            Updates.CheckAsync(delegate (UpdateInfo res)
            {
                SafeInvoke(delegate
                {
                    UpdateFound(res);
                    if (res != null && res.Error == null && res.Newer) InstallUpdate(res);
                });
            });
        }

        // The last check was less than 4 hours ago: show what it found without asking again.
        void ShowRemembered()
        {
            UpdateInfo r = VersionGlue.Remembered();
            if (r == null) return;
            pendingUpdate = r;
            ShowUpdateNote(r);
        }

        void UpdateFound(UpdateInfo r)
        {
            if (r == null || r.Error != null) return;
            UpdatesUi.Last = r;
            if (!r.Newer)
            {
                pendingUpdate = null;
                if (updateNote != null) { updateNote.Visible = false; activity.PlaceNotice(); }
                return;
            }
            pendingUpdate = r;
            ShowUpdateNote(r);
        }

        void ShowUpdateNote(UpdateInfo r)
        {
            if (updateNote == null)
            {
                updateNote = new UpdateNote();
                updateNote.ActionClicked += Safe.Wrap(delegate
                {
                    if (pendingUpdate == null) return;
                    if (pendingUpdate.CanInstall || pendingUpdate.FromMemory) UpdateFromCard();
                    else UpdatesUi.OpenUrl(pendingUpdate.Url);
                });
                activity.SetNotice(updateNote);
                updateNote.ApplyTheme(theme);
            }
            updateNote.Say("PatchVice " + r.Latest + " is out", pendingUpdate != null && (pendingUpdate.CanInstall || pendingUpdate.FromMemory) ? "Install" : "Release page");
            updateNote.Visible = true;
            activity.PlaceNotice();
        }

        void InstallUpdate(UpdateInfo r)
        {
            if (r == null || installingUpdate) return;
            bool msi = Updates.IsInstalled;
            if (!r.CanInstallWith(msi)) { UpdatesUi.OpenUrl(r.Url); return; }
            string why = InstallBlocked();
            if (why != null) { UpdateWaits(r, why); return; }
            DialogResult a;
            using (UpdateDialog d = new UpdateDialog(theme, r, msi)) a = d.ShowDialog(this);
            if (a == DialogResult.No) { UpdatesUi.OpenUrl(r.Url); return; }
            if (a != DialogResult.Yes) return;
            why = InstallBlocked();
            if (why != null) { UpdateWaits(r, why); return; }
            installingUpdate = true;
            string[] reopen = Updates.ReopenArgs(string.IsNullOrEmpty(lastFilePath) ? new string[0] : new string[] { lastFilePath });
            updateHandedOff = false;
            // The update window of PatchVice itself shows the download and the check. The helper that closes PatchVice, installs and
            // starts it again shows the same window, so that it looks like one.
            using (UpdaterForm f = new UpdaterForm(r.Latest, theme, true))
            {
                f.Shown += delegate
                {
                    System.Threading.ThreadPool.QueueUserWorkItem(delegate { RunUpdate(r, msi, reopen, f); });
                };
                f.ShowDialog(this);
            }
            installingUpdate = false;
            if (updateHandedOff)
            {
                Updates.HandedOff = true;
                Hide();
                Close();
                return;
            }
            if (updateNote != null) updateNote.Say("PatchVice " + r.Latest + " is out", "Install");
        }

        // The question when an update cannot start now.
        void UpdateWaits(UpdateInfo r, string why)
        {
            string text = "PatchVice " + r.Latest + " is out. " + why + "\r\n\r\nOpen the release page?";
            if (MessageBox.Show(this, text, "Update PatchVice", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes) UpdatesUi.OpenUrl(r.Url);
        }

        // On a worker thread: downloads and checks, with Retry and the release page when it fails, then starts the helper and waits
        // until the helper's window is up. Sets updateHandedOff when the helper took over, before the window is closed.
        void RunUpdate(UpdateInfo r, bool msi, string[] reopen, UpdaterForm f)
        {
            while (true)
            {
                string file = null, hash = null, err = null;
                System.Diagnostics.Process helper = null;
                try
                {
                    file = Updates.Prepare(r, delegate (UpdateStep step, int pct)
                    {
                        string text = UpdateSteps.Text(step, r.Latest, msi);
                        if (pct > 0 && pct < 100) text = text.TrimEnd('\u2026') + "\u2026 " + pct + " %";
                        f.Step(step, text);
                        SafeInvoke(delegate { if (updateNote != null) updateNote.Say(step == UpdateStep.Downloading ? "Downloading PatchVice " + r.Latest + "\u2026" + (pct > 0 ? " " + pct + " %" : "") : "Checking PatchVice " + r.Latest + "\u2026", null); });
                    }, delegate { return f.Cancelled; }, out hash);
                    // Closed during the check: nothing is installed. After this the window cannot be closed until the helper is up.
                    if (!f.Lock()) throw new OperationCanceledException();
                    f.Step(UpdateStep.Closing, UpdateSteps.Text(UpdateStep.Closing, r.Latest, msi));
                    SafeInvoke(delegate { if (updateNote != null) updateNote.Say("Installing PatchVice " + r.Latest + "\u2026", null); });
                    Settings.Set(Updates.ExpectedPref, r.Latest);
                    Telemetry.Exit();
                    helper = Updates.Launch(file, hash, reopen);
                }
                catch (OperationCanceledException) { f.Finish(); return; }
                catch (Exception ex) { err = ex.Message; }
                if (err == null)
                {
                    // The helper shows its window at the place of this one. This one goes when that one is up.
                    for (int i = 0; i < 50 && helper != null; i++)
                    {
                        try { helper.Refresh(); if (helper.MainWindowHandle != IntPtr.Zero || helper.HasExited) break; }
                        catch (Exception) { break; }
                        System.Threading.Thread.Sleep(100);
                    }
                    if (helper != null) helper.Dispose();
                    updateHandedOff = true;
                    f.Finish();
                    return;
                }
                Settings.Remove(Updates.ExpectedPref);
                f.Unlock();
                UpdateChoice c = f.Failed("PatchVice " + r.Latest + " could not be installed automatically.\r\n\r\n" + err, null);
                if (c == UpdateChoice.Retry) continue;
                if (c == UpdateChoice.ReleasePage) SafeInvoke(delegate { UpdatesUi.OpenUrl(r.Url); });
                f.Finish();
                return;
            }
        }

        // Screenshots: the question before Install, the line in the status bar and the update window in each state.
        Form ShotUpdate(string page)
        {
            UpdateInfo demo = UpdatesUi.DemoInfo();
            if (page == "update") { UpdatesUi.Demo = demo; return new UpdateDialog(theme, demo, true); }
            if (page == "updating" || page == "updating-failed")
            {
                UpdaterForm f = new UpdaterForm(demo.Latest, theme, false);
                string sel = (options.Select ?? "installing").ToLowerInvariant();
                UpdateStep step = UpdateStep.Installing;
                foreach (UpdateStep s in Enum.GetValues(typeof(UpdateStep))) if (s.ToString().ToLowerInvariant() == sel) step = s;
                f.Load += delegate
                {
                    string text = UpdateSteps.Text(step, demo.Latest, true);
                    if (step == UpdateStep.Downloading) text = text.TrimEnd('\u2026') + "\u2026 42 %";
                    f.ShowStep(step, text);
                    if (page == "updating-failed")
                        f.ShowProblem(UpdateJob.ExitProblem(1603, @"C:\Users\Admin\AppData\Local\PatchVice\Updates\PatchVice-update-1.1.0\install.log"), @"C:\Users\Admin\AppData\Local\PatchVice\Updates\PatchVice-update-1.1.0\install.log");
                };
                return f;
            }
            UpdatesUi.Demo = demo;
            pendingUpdate = demo;
            ShowUpdateNote(demo);
            return null;
        }
    }
}
