namespace PatchVice
{
    using System;
    using System.Diagnostics;
    using System.Drawing;
    using System.Threading;
    using System.Windows.Forms;

    // The mark of PatchVice at the left of the heading of the update window.
    sealed class UpdateMark : Control
    {
        readonly Theme theme;

        public UpdateMark(Theme t)
        {
            theme = t;
            Size = new Size(Dpi.S(32), Dpi.S(32));
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            TabStop = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent != null ? Parent.BackColor : theme.Bg);
            Draw.AppMark(e.Graphics, new RectangleF(0, 0, Width, Height), theme);
        }
    }

    // The update window: PatchVice's own, with the mark, what the update is doing now and a bar that moves in the colours of
    // the theme. It is the only window of an update. When something goes wrong it says what, names the log of Windows
    // Installer when there is one, and offers Retry and the release page.
    public sealed class UpdaterForm : Form, IUpdateProgress
    {
        readonly Label heading, counter, status;
        readonly BusyBar bar;
        readonly Panel buttons = new Panel();
        readonly FlatButton bLog;
        readonly Theme theme;
        readonly bool canCancel;
        readonly ManualResetEvent answered = new ManualResetEvent(false);
        UpdateChoice choice = UpdateChoice.Close;
        bool done, failed;
        string logPath;
        // Cancelled and Lock are read and set together under this lock, so a close and the start of the install never cross.
        readonly object gate = new object();
        bool cancelled, locked;

        // True when the window was closed while it could still stop the update.
        public bool Cancelled
        {
            get { lock (gate) return cancelled; }
        }

        // From now on the window cannot stop the update (the helper is about to take over). False when it was stopped already.
        public bool Lock()
        {
            lock (gate)
            {
                if (cancelled) return false;
                locked = true;
                return true;
            }
        }

        // The update did not start: the window can stop a Retry again.
        public void Unlock()
        {
            lock (gate) locked = false;
        }

        public UpdaterForm(string version) : this(version, Theme.Chosen(), false)
        {
        }

        // canCancel: the window of PatchVice itself while it downloads. Closing it then stops the update.
        public UpdaterForm(string version, Theme t, bool canCancel)
        {
            theme = t;
            this.canCancel = canCancel;
            theme.Activate();
            Text = "PatchVice update";
            Font = Fonts.Ui;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = true;
            ShowInTaskbar = true;
            StartPosition = FormStartPosition.CenterScreen;
            Icon appIcon = Program.AppIcon();
            if (appIcon != null) Icon = appIcon;
            ClientSize = new Size(Dpi.S(540), Dpi.S(176));
            Padding = new Padding(Dpi.S(24), Dpi.S(22), Dpi.S(24), Dpi.S(20));
            BackColor = t.Bg;
            ForeColor = t.Text;

            // The mark and the heading on one line, as in the main window.
            Panel top = new Panel();
            top.Dock = DockStyle.Top;
            top.Height = Dpi.S(40);
            top.BackColor = t.Bg;
            UpdateMark mark = new UpdateMark(t);
            mark.Location = new Point(0, (top.Height - mark.Height) / 2);
            heading = new Label();
            heading.Font = Fonts.Title;
            heading.AutoSize = false;
            heading.TextAlign = ContentAlignment.MiddleLeft;
            heading.Bounds = new Rectangle(mark.Width + Dpi.S(12), 0, Dpi.S(460), top.Height);
            heading.BackColor = t.Bg;
            heading.ForeColor = t.Text;
            heading.UseMnemonic = false;
            heading.Text = "Updating PatchVice" + (string.IsNullOrEmpty(version) ? "" : " to " + version);
            top.Controls.Add(mark);
            top.Controls.Add(heading);

            counter = new Label();
            counter.Dock = DockStyle.Top;
            counter.Font = Fonts.Small;
            counter.Height = Fonts.Small.Height + Dpi.S(18);
            counter.Padding = new Padding(0, Dpi.S(12), 0, 0);
            counter.BackColor = t.Bg;
            counter.ForeColor = t.Text3;
            counter.UseMnemonic = false;

            status = new Label();
            status.Dock = DockStyle.Fill;
            status.Padding = new Padding(0, Dpi.S(2), 0, 0);
            status.BackColor = t.Bg;
            status.ForeColor = t.Text2;
            status.UseMnemonic = false;
            status.Text = "Starting\u2026";

            buttons.Dock = DockStyle.Bottom;
            buttons.Height = Dpi.S(58);
            buttons.Padding = new Padding(0, Dpi.S(6), 0, Dpi.S(14));
            buttons.BackColor = t.Bg;
            buttons.Visible = false;
            Button("Close", false, UpdateChoice.Close);
            Button("Release page", false, UpdateChoice.ReleasePage);
            Button("Retry", true, UpdateChoice.Retry);
            bLog = new FlatButton("Show the log", Glyph.None);
            bLog.Compact = true;
            bLog.Width = Draw.Measure("Show the log", Fonts.Ui).Width + Dpi.S(44);
            bLog.Dock = DockStyle.Left;
            bLog.Click += delegate { ShowLog(); };
            bLog.ApplyTheme(t);
            bLog.Visible = false;
            buttons.Controls.Add(bLog);

            bar = new BusyBar();
            bar.ApplyTheme(t);
            bar.Height = Dpi.S(4);
            bar.Dock = DockStyle.Bottom;
            bar.Track = true;
            bar.Running = true;

            Controls.Add(status);
            Controls.Add(counter);
            Controls.Add(top);
            Controls.Add(buttons);
            Controls.Add(bar);
            FormClosing += delegate (object s, FormClosingEventArgs e)
            {
                if (done || e.CloseReason != CloseReason.UserClosing) return;
                if (failed)
                {
                    // The helper still has to start PatchVice again before its window goes.
                    Answer(UpdateChoice.Close, false);
                    if (!canCancel) e.Cancel = true;
                    return;
                }
                lock (gate)
                {
                    if (canCancel && !locked) cancelled = true;
                    else e.Cancel = true;
                }
            };
            // A worker that waits for an answer is never left waiting on a window that has gone.
            FormClosed += delegate { answered.Set(); };
            HandleCreated += delegate { NativeMethods.StyleWindow(Handle, theme); };
        }

        FlatButton Button(string text, bool primary, UpdateChoice c)
        {
            FlatButton b = new FlatButton(text, Glyph.None);
            b.Primary = primary;
            b.AutoWidth();
            b.Width = Math.Max(b.Width + Dpi.S(8), Dpi.S(88));
            b.Dock = DockStyle.Right;
            b.Click += delegate { Answer(c, true); };
            b.ApplyTheme(theme);
            Panel gap = new Panel();
            gap.Width = Dpi.S(8);
            gap.Dock = DockStyle.Right;
            buttons.Controls.Add(gap);
            buttons.Controls.Add(b);
            return b;
        }

        // close: the window of PatchVice itself closes after Close or Release page; false when it is closing already. The helper's
        // window stays until Finish, after PatchVice has been started again.
        void Answer(UpdateChoice c, bool close)
        {
            if (!failed) return;
            choice = c;
            failed = false;
            // The helper goes on after any answer (it starts PatchVice again), so it shows that it works again.
            if (c == UpdateChoice.Retry || !canCancel) Working();
            else done = true;
            answered.Set();
            if (close && c != UpdateChoice.Retry && canCancel) Close();
        }

        void Working()
        {
            buttons.Visible = false;
            bar.Visible = true;
            bar.Running = true;
            status.ForeColor = theme.Text2;
            ClientSize = new Size(ClientSize.Width, Dpi.S(176));
        }

        void ShowLog()
        {
            try { if (logPath != null) Process.Start("explorer.exe", "/select,\"" + logPath + "\""); }
            catch (Exception) { }
        }

        public string StatusText
        {
            get { return status.Text; }
        }

        // Shows a step. For a screenshot or on the UI thread.
        public void ShowStep(UpdateStep step, string text)
        {
            counter.Text = UpdateSteps.Counter(step);
            status.Text = text;
        }

        // Shows a problem and its buttons without waiting for the answer. For a screenshot or on the UI thread.
        public void ShowProblem(string message, string log)
        {
            failed = true;
            logPath = log;
            counter.Text = "The update did not finish";
            status.ForeColor = theme.ErrFg;
            status.Text = message;
            bar.Running = false;
            bar.Visible = false;
            bLog.Visible = log != null;
            buttons.Visible = true;
            int need = Draw.WrapHeight(message, Fonts.Ui, ClientSize.Width - Padding.Horizontal) + Dpi.S(40) + Fonts.Small.Height + Dpi.S(18) + buttons.Height + Dpi.S(30);
            ClientSize = new Size(ClientSize.Width, Math.Max(Dpi.S(230), need));
            if (Visible) buttons.BringToFront();
        }

        public void Step(UpdateStep step, string text)
        {
            Ui(delegate { ShowStep(step, ShownText(text)); }, false);
        }

        static string ShownText(string text)
        {
            return text;
        }

        public UpdateChoice Failed(string message, string log)
        {
            answered.Reset();
            choice = UpdateChoice.Close;
            if (!Ui(delegate { ShowProblem(message, log); }, true)) return UpdateChoice.Close;
            answered.WaitOne();
            return choice;
        }

        public void Finish()
        {
            Ui(delegate
            {
                done = true;
                Close();
            }, false);
        }

        // False when the window has gone and nothing was shown.
        bool Ui(MethodInvoker a, bool wait)
        {
            if (IsDisposed || !IsHandleCreated) return false;
            try
            {
                if (wait) Invoke(a);
                else BeginInvoke(a);
                return true;
            }
            catch (InvalidOperationException) { return false; }
        }
    }

    // The helper started with --apply-update: a copy of PatchVice.exe in the work folder that shows the update window.
    public static class UpdateHelper
    {
        // The helper started with --apply-update, from a copy of PatchVice.exe in the work folder.
        public static int Apply(string[] args)
        {
            if (args.Length < 5) return 2;
            UpdateJob job = new UpdateJob(args);
            try { NativeMethods.SetProcessDPIAware(); } catch (Exception) { }
            try
            {
                using (System.Drawing.Graphics g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) Dpi.Scale = Math.Max(1f, g.DpiX / 96f);
            }
            catch (Exception) { }
            Fonts.Init();
            using (UpdaterForm f = new UpdaterForm(job.Version))
            {
                f.Shown += delegate { ThreadPool.QueueUserWorkItem(delegate { job.Run(f); }); };
                System.Windows.Forms.Application.Run(f);
            }
            return job.Result;
        }
    }
}
