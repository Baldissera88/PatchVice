namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Threading;
    using System.Threading.Tasks;
    using System.Windows.Forms;

    // The base of every page of PatchVice. It gives a page its head (title and hint), a scrolling Body with the themed
    // scroll bar, the theme, logging, background work and the way to hand something to another page.
    public abstract class ToolPage : ShellPage
    {
        // Set by the shell before the first Activate.
        public IAppHost Host;

        readonly PageHead head = new PageHead();
        readonly Panel body = new Panel();
        readonly ResultBanner banner = new ResultBanner();
        bool busy, bannerSet;
        string busyText, lastBusyText;

        // True while a Run job of this page works.
        public bool IsBusy { get { return busy; } }
        // What the running job says, or null.
        public string BusyText { get { return busy ? busyText : null; } }

        // The jobs that run now, over all pages, oldest first. The busy bar shows the newest one, and goes back to the one
        // before it when that one ends. UI thread only.
        protected sealed class RunningJob
        {
            public ToolPage Page;
            public string Text;
            public int Percent = -1;
            public Action Cancel;
            public IJob Job;
            public BusyGuard Guard;
            public DateTime Began = DateTime.Now;
        }
        static readonly List<RunningJob> running = new List<RunningJob>();

        // A running job of a page that does its own work, from BeginWork. Give it back to EndWork.
        protected sealed class Work
        {
            internal RunningJob Entry;
        }

        // The ids of the pages that have a job running.
        public static List<string> BusyPageIds()
        {
            List<string> l = new List<string>();
            foreach (RunningJob r in running) if (!l.Contains(r.Page.Id)) l.Add(r.Page.Id);
            return l;
        }

        static void ShowTop()
        {
            if (running.Count == 0) return;
            RunningJob top = running[running.Count - 1];
            IAppHost host = top.Page.Host;
            if (host == null) return;
            IBusyDisplay d = host as IBusyDisplay;
            if (d != null) d.SetBusy(top.Text, top.Percent, top.Cancel);
            else host.SetBusy(top.Text);
        }

        // The line under the title in the page head.
        public abstract string Hint { get; }

        // A file was dropped on the window or opened from the command line, Recent or Open, and FileRoutes chose this page.
        public virtual bool CanOpen(string path) { return false; }
        public virtual void Open(string path) { }
        // Another page handed something over (IAppHost.Go). The default opens h.Path.
        public virtual void Receive(Handoff h) { if (h != null && h.Path != null) Open(h.Path); }
        // Before the shell leaves the page or closes the window. False keeps the page (unsaved changes).
        public virtual bool ConfirmLeave() { return true; }
        // Lines for the command palette while the page shows.
        public virtual List<PageCommand> Commands() { return new List<PageCommand>(); }
        // After the theme changed and UiStyle.Apply ran on the page. For custom painting.
        protected virtual void OnThemeChanged(Theme t) { }

        // The scrolling content panel (themed scroll bar). Add the page's controls here.
        protected Panel Body { get { return body; } }

        protected ToolPage()
        {
            Font = Fonts.Ui;
            Dock = DockStyle.Fill;
            body.Dock = DockStyle.Fill;
            body.AutoScroll = true;
            body.Padding = new Padding(Dpi.S(26), Dpi.S(4), Dpi.S(26), Dpi.S(8));
            body.Font = Fonts.Ui;
            Controls.Add(body);
            Controls.Add(banner);
            ThemedScroll.Attach(body, delegate { return Theme; });
        }

        public override Control Head { get { return head; } }

        public override void Activate(ShellContext ctx, string state)
        {
            base.Activate(ctx, state);
            head.Set(Title, Hint);
            ButtonPress.Hook(this);
            ButtonPress.Hook(head);
        }

        public override void ApplyTheme(Theme t)
        {
            base.ApplyTheme(t);
            head.ApplyTheme(t);
            banner.ApplyTheme(t);
            body.BackColor = t.Bg;
            UiStyle.Apply(this, t);
            OnThemeChanged(t);
        }

        // The small chip after the title in the page head ("" for none).
        protected void SetHeadChip(string text, int tone)
        {
            head.SetChip(text, tone);
        }

        // 1.6.3: the Beta label after the title.
        protected void MarkBeta()
        {
            head.SetChip(Maturity.Beta, Chips.Accent);
            head.SetChipTip(Maturity.BetaText);
        }

        // Buttons at the right of the page head, the first one at the far right.
        protected void AddHeadButton(Control c)
        {
            head.AddRight(c);
            IThemed th = c as IThemed;
            if (th != null) th.ApplyTheme(Theme);
        }

        protected void Log(string text)
        {
            if (Host != null) Host.Log(text);
        }

        // A problem the person can fix: shown in the result banner of the page, in plain words with what to do.
        protected void Error(Exception ex)
        {
            Log("Error: " + ex.Message);
            Explained e = JobMessages.Explain(ex);
            ShowResult(ResultKind.Failed, e.Headline, e.Todo);
        }

        // ---------- the result of a job ----------

        // The result banner under the head. Every job that ends shows how it ended here.
        protected void ShowResult(ResultKind kind, string headline, string todo, params ResultAction[] actions)
        {
            bannerSet = true;
            banner.Show(kind, headline, todo, actions);
        }

        // Success: a line, and up to two buttons to the result (Open folder, Open in ..., the next step).
        protected void ShowDone(string message, params ResultAction[] actions)
        {
            ShowResult(ResultKind.Done, message, "", actions);
        }

        protected void ShowDone(string message, string detail, params ResultAction[] actions)
        {
            ShowResult(ResultKind.Done, message, detail, actions);
        }

        // The error in plain words, with what to do. what: what was going on ("Signing 2 files").
        protected void ShowFailed(string what, Exception ex, params ResultAction[] actions)
        {
            Explained e = JobMessages.Explain(ex);
            Log("Error: " + (ex != null ? ex.Message : e.Headline));
            if (ex is OperationCanceledException)
            {
                ShowResult(ResultKind.Info, BusyHints.Cancelled(what), "", actions);
                return;
            }
            string detail = (e.Headline + " " + e.Todo).Trim();
            ShowResult(ResultKind.Failed, BusyHints.Failed(what), detail, actions);
        }

        protected void ClearResult()
        {
            bannerSet = false;
            banner.Clear();
        }

        protected bool HasResult { get { return banner.Showing; } }

        // The text of the result banner, for tests and screenshots.
        public string ResultText { get { return banner.Showing ? (banner.Title + " " + banner.Detail).Trim() : null; } }

        // Opens a folder in Explorer, or a file selected in its folder. Says so in the banner when it cannot.
        protected ResultAction OpenFolderAction(string path, string text)
        {
            return new ResultAction(text ?? "Open folder", Glyph.Folder, delegate
            {
                string err = ResultActions.Reveal(path);
                if (err != null) ShowResult(ResultKind.Failed, "The folder could not be opened.", err);
            });
        }

        // ---------- work that is going on ----------

        // The text of the busy button for the next job, when the default made from the job text is not the one wanted
        // ("Reading PC-01..."). Used once.
        protected string NextBusyLabel;

        // The page begins a job: the strip under the top bar shows busyText, the button that started it shows its busy label,
        // and the controls that would get in the way are turned off. EndWork undoes it. cancel null: no Cancel button.
        protected Work BeginWork(string busyText, Action cancel)
        {
            return BeginWork(busyText, cancel, null, null, null);
        }

        // The same for a page that knows which button started the job, and which part of the page stays as it is.
        protected Work BeginWork(string busyText, Action cancel, Control starter, Control keep)
        {
            return BeginWork(busyText, cancel, null, starter, keep);
        }

        Work BeginJob(string busyText, Action cancel, IJob job, Control starter)
        {
            return BeginWork(busyText, cancel, job, starter, null);
        }

        Work BeginWork(string busyText, Action cancel, IJob job, Control starter, Control keep)
        {
            busy = true;
            this.busyText = busyText;
            lastBusyText = busyText;
            // A job that a result starts (the list that loads again after a save) leaves that result on the page.
            if (!inDone) ClearResult();
            RunningJob entry = new RunningJob();
            entry.Page = this;
            entry.Text = busyText;
            entry.Cancel = cancel;
            entry.Job = job;
            if (starter == null) starter = ButtonPress.Recent(this, head);
            string label = NextBusyLabel ?? BusyHints.ButtonLabel(busyText);
            NextBusyLabel = null;
            entry.Guard = BusyGuard.Start(starter, label, keep, this, head);
            running.Add(entry);
            ShowTop();
            Work w = new Work();
            w.Entry = entry;
            return w;
        }

        // What the job says now, and the percent when it is known (-1 when not).
        protected void SetWork(Work w, string text, int percent)
        {
            if (w == null || w.Entry == null) return;
            w.Entry.Text = text;
            w.Entry.Percent = percent;
            if (busy) busyText = text;
            if (running.Contains(w.Entry)) ShowTop();
        }

        // Ends the job. Returns the seconds it ran.
        protected double EndWork(Work w)
        {
            if (w == null || w.Entry == null) return 0;
            RunningJob entry = w.Entry;
            w.Entry = null;
            if (entry.Guard != null) entry.Guard.Release();
            busy = false;
            busyText = null;
            running.Remove(entry);
            if (running.Count > 0) ShowTop();
            else if (Host != null) Host.SetBusy(null);
            double secs = (DateTime.Now - entry.Began).TotalSeconds;
            if (waiting.Count > 0 && IsHandleCreated) BeginInvoke((MethodInvoker)delegate { StartWaiting(); });
            // A short message in the shell when a job ends well, so that the end is not only a line in the Activity panel.
            return secs;
        }

        // A job that ended well and took a while: the note in the shell.
        protected void NoteDone(double seconds, string text)
        {
            if (seconds >= 3 && Host != null && !string.IsNullOrEmpty(text)) Host.Note(BusyHints.Done(text));
        }

        // Looks for a file or folder off the window thread (it can be on a slow share), then runs found. When it is not there the
        // banner says so.
        protected void WhenFound(string path, bool isFolder, Action found)
        {
            bool there = false;
            Run("Looking for " + (isFolder ? "the folder" : "the file"), delegate ()
            {
                there = isFolder ? System.IO.Directory.Exists(path) : System.IO.File.Exists(path);
            }, delegate
            {
                if (there) found();
                else ShowResult(ResultKind.Failed, "The " + (isFolder ? "folder" : "file") + " is not there: " + path, "Connect the drive or share, or choose another one.");
            });
        }

        // A button of the page head by its text (for screenshots).
        protected FlatButton HeadButton(string text)
        {
            foreach (Control c in head.Controls) { FlatButton b = c as FlatButton; if (b != null && b.Text == text) return b; }
            return null;
        }

        // For a screenshot: the page as it looks while a job runs. starter is the button that shows the busy label.
        protected void ShotBusy(Control starter, string busyText, int percent)
        {
            ShotBusy(starter, busyText, percent, null);
        }

        protected void ShotBusy(Control starter, string busyText, int percent, Control keep)
        {
            Work w = BeginWork(busyText, delegate { }, null, starter, keep);
            if (percent >= 0) SetWork(w, busyText, percent);
        }

        // Runs work off the UI thread, with the page disabled meanwhile. Pass the work as "delegate ()" or a lambda: a plain
        // "delegate" fits both overloads and the compiler cannot choose.
        protected void Run(string busyText, Action work, Action done)
        {
            RunCore(busyText, delegate (IJob job) { work(); }, done, false);
        }

        // The same, with progress and a Cancel button in the busy bar of the window.
        protected void Run(string busyText, Action<IJob> work, Action done)
        {
            RunCore(busyText, work, done, true);
        }

        sealed class Job : IJob
        {
            readonly CancellationTokenSource source = new CancellationTokenSource();
            readonly ToolPage page;

            public Job(ToolPage page) { this.page = page; }

            public CancellationToken Cancel { get { return source.Token; } }
            public void Request() { source.Cancel(); }
            public void Log(string text) { page.SafeLog(text); }

            public void Progress(int percent, string text)
            {
                page.ShowProgress(text, percent, this);
            }
        }

        void ShowProgress(string text, int percent, Job job)
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                MethodInvoker m = delegate
                {
                    if (!busy) return;
                    foreach (RunningJob r in running)
                    {
                        if (r.Job != job) continue;
                        r.Text = text;
                        r.Percent = percent;
                    }
                    ShowTop();
                };
                if (InvokeRequired) BeginInvoke(m); else m();
            }
            catch (Exception) { }
        }

        async void RunCore(string busyText, Action<IJob> work, Action done, bool withJob)
        {
            if (busy)
            {
                // One job at a time on a page: this one starts when the running one has ended.
                // The same job again (Enter pressed twice) is not queued twice.
                // The busy label belongs to this job: it is kept with it, and dropped with it.
                string queuedLabel = NextBusyLabel;
                NextBusyLabel = null;
                if (string.Equals(busyText, lastBusyText, StringComparison.Ordinal) || waitingTexts.Contains(busyText)) return;
                waitingTexts.Add(busyText);
                waiting.Enqueue(delegate { waitingTexts.Remove(busyText); NextBusyLabel = queuedLabel; RunCore(busyText, work, done, withJob); });
                return;
            }
            Job job = new Job(this);
            Work w = BeginJob(busyText, withJob ? (Action)delegate { job.Request(); } : null, job, null);
            string what = busyText;
            bool ok = false;
            Exception failure = null;
            try
            {
                await Task.Run(delegate { work(job); });
                ok = true;
            }
            catch (Exception ex) { failure = ex; }
            string last = lastBusyText ?? what;
            double secs = EndWork(w);
            bannerSet = false;
            try
            {
                if (failure != null) ShowFailed(last, failure);
                else
                {
                    inDone = true;
                    if (done != null) done();
                    // A job that took a while ends with a line, also when the page has nothing more to say.
                    if (!bannerSet && secs >= 2 && !string.IsNullOrEmpty(last)) ShowResult(ResultKind.Done, BusyHints.Done(last), "");
                    if (withJob) NoteDone(secs, last);
                }
            }
            catch (OperationCanceledException) { ShowFailed(last, new OperationCanceledException()); }
            catch (Exception ex) { ShowFailed(last, ex); }
            inDone = false;
            if (!ok && failure is OperationCanceledException) Log("Cancelled.");
            StartWaiting();
        }

        bool inDone;
        readonly Queue<Action> waiting = new Queue<Action>();
        readonly List<string> waitingTexts = new List<string>();

        void StartWaiting()
        {
            if (busy || waiting.Count == 0 || IsDisposed) return;
            Action next = waiting.Dequeue();
            next();
        }

        // Logs from a worker thread.
        protected Action<string> SafeLog
        {
            get
            {
                return delegate (string s)
                {
                    IAppHost h = Host;
                    if (h != null) h.Log(s);
                };
            }
        }

        // Shows another page and hands it something. False when the page is not there.
        protected bool Go(string pageId, Handoff h)
        {
            if (Host == null) return false;
            if (h != null && h.From == null) h.From = Id;
            return Host.Go(pageId, h);
        }
    }
}
