namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Text;
    using System.Windows.Forms;

    // The strip at the bottom of the window: the last log line and a chevron. Open (Ctrl+J), it shows the whole log with
    // Copy and Clear.
    public sealed class ActivityPanel : Panel, IThemed
    {
        public const int MaxLines = 1000;

        sealed class Strip : FlatControl
        {
            public string Last = "";
            public bool Open;
            // The shadow and the border above the strip, then the strip itself.
            public static int Lead { get { return Dpi.S(6); } }
            public Strip()
            {
                Cursor = Cursors.Hand;
                TabStop = true;
                Height = Lead + Dpi.S(32);
                AccessibleRole = AccessibleRole.PushButton;
                AccessibleName = "Activity";
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.Clear(T.Bg);
                // A soft shadow so that the page never touches the strip.
                Color dark = Color.FromArgb(T.IsDark ? 120 : 46, 0, 0, 0);
                int shadow = Lead - Dpi.S(2);
                using (System.Drawing.Drawing2D.LinearGradientBrush lg = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, Math.Max(1, Width), shadow + 1), Color.FromArgb(0, 0, 0, 0), dark, 90f))
                    g.FillRectangle(lg, 0, 0, Width, shadow);
                // The strip has a colour of its own, and a border in a stronger colour than the usual divider.
                Color body = hover ? Theme.Over(T.CardAlt, T.Hover) : T.CardAlt;
                using (SolidBrush b = new SolidBrush(body)) g.FillRectangle(b, 0, shadow, Width, Height - shadow);
                using (SolidBrush b = new SolidBrush(Theme.Over(T.Divider, Color.FromArgb(140, T.Accent)))) g.FillRectangle(b, 0, shadow, Width, Dpi.S(2));
                int content = Height - Lead;
                int gs = Dpi.S(14);
                if (Open)
                {
                    // The grip: the panel is resized by dragging its top edge.
                    using (SolidBrush b = new SolidBrush(T.Text3))
                        for (int i = -2; i <= 2; i++) g.FillEllipse(b, Width / 2 + i * Dpi.S(8) - Dpi.S(1), shadow + Dpi.S(4), Dpi.S(3), Dpi.S(3));
                }
                Draw.Text(g, "Activity", Fonts.UiSemibold, new Rectangle(Dpi.S(26), Lead, Dpi.S(70), content), T.Text, Draw.Line);
                int tx = Dpi.S(104);
                string text = Open ? "" : Last;
                Draw.Text(g, text, Fonts.Small, new Rectangle(tx, Lead, Math.Max(0, Width - tx - Dpi.S(130)), content), T.Text2, Draw.Line);
                Draw.Icon(g, Open ? Glyph.Down : Glyph.Up, new RectangleF(Width - Dpi.S(20) - gs, Lead + (content - gs) / 2f, gs, gs), T.Text3);
                if (Focused && ShowFocusCues) Draw.Stroke(g, new RectangleF(1, Lead, Width - 2, content - 1), Dpi.F(4), T.Accent, 1.5f);
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = true; }
                base.OnKeyDown(e);
            }

            protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
            protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        }

        readonly Strip strip = new Strip();
        readonly TextBox box = new TextBox();
        readonly FlatButton copy = new FlatButton("Copy", Glyph.Copy);
        readonly FlatButton clear = new FlatButton("Clear", Glyph.Trash);
        readonly List<string> lines = new List<string>();
        bool open;
        // The height of the log under the strip, kept in the settings.
        const string HeightKey = "ActivityHeight";
        int logHeight = Dpi.S(170);
        bool dragging, dragged;
        int dragStartY, dragStartHeight;
        public event EventHandler OpenChanged;

        public ActivityPanel()
        {
            Dock = DockStyle.Bottom;
            AccessibleName = "Activity panel";
            box.Multiline = true;
            box.ReadOnly = true;
            box.ScrollBars = ScrollBars.Vertical;
            box.WordWrap = true;
            box.BorderStyle = BorderStyle.None;
            box.Font = Fonts.Mono;
            box.Dock = DockStyle.Fill;
            box.Visible = false;
            box.AccessibleName = "Activity log";
            strip.Dock = DockStyle.Top;
            strip.Click += delegate { if (dragged) { dragged = false; return; } Toggle(); };
            logHeight = Math.Max(MinLog, Math.Min(MaxLog, Settings.GetInt(HeightKey, 170, 40, 2000) * Dpi.S(100) / 100));
            strip.MouseDown += delegate (object s, MouseEventArgs e) { if (open && e.Button == MouseButtons.Left && e.Y < Strip.Lead + Dpi.S(10)) { dragging = true; dragged = false; dragStartY = Cursor.Position.Y; dragStartHeight = logHeight; } };
            strip.MouseMove += delegate (object s, MouseEventArgs e)
            {
                if (dragging)
                {
                    int delta = dragStartY - Cursor.Position.Y;
                    if (Math.Abs(delta) > 2) dragged = true;
                    if (dragged) { logHeight = Math.Max(MinLog, Math.Min(MaxLog, dragStartHeight + delta)); Height = OpenHeight; }
                }
                else strip.Cursor = open && e.Y < Strip.Lead + Dpi.S(10) ? Cursors.SizeNS : Cursors.Hand;
            };
            strip.MouseUp += delegate
            {
                if (!dragging) return;
                dragging = false;
                if (dragged) Settings.Set(HeightKey, (logHeight * 100 / Dpi.S(100)).ToString());
            };
            copy.Compact = clear.Compact = true;
            copy.AutoWidth();
            clear.AutoWidth();
            copy.Visible = clear.Visible = false;
            copy.Click += delegate { CopyAll(); };
            clear.Click += delegate { Clear(); };
            strip.Controls.Add(copy);
            strip.Controls.Add(clear);
            strip.Resize += delegate { PlaceButtons(); PlaceNotice(); };
            Controls.Add(box);
            Controls.Add(strip);
            Height = strip.Height;
            open = false;
        }

        // The log is at least 3 lines high, and at most 60 % of the window (and never under 300 pixels).
        int MinLog { get { return Dpi.S(60); } }
        int MaxLog { get { return Math.Max(Dpi.S(300), (Parent != null ? Parent.ClientSize.Height : Dpi.S(800)) * 6 / 10); } }

        void PlaceButtons()
        {
            int x = strip.Width - Dpi.S(48);
            int mid = Strip.Lead + (strip.Height - Strip.Lead) / 2;
            clear.Location = new Point(x - clear.Width, mid - clear.Height / 2);
            copy.Location = new Point(clear.Left - Dpi.S(4) - copy.Width, mid - copy.Height / 2);
        }

        public bool IsOpen { get { return open; } }

        Control notice, priority;
        // True while the priority note shows: it takes the place of the other one.
        public bool PriorityOn;

        // A small control at the right of the strip, such as the note that an update is out. Hidden while the panel is open.
        public void SetNotice(Control c)
        {
            notice = c;
            strip.Controls.Add(c);
            PlaceNotice();
        }

        // A note that goes before the other one (PatchVice was updated while this window runs: restart it).
        public void SetPriorityNotice(Control c)
        {
            priority = c;
            strip.Controls.Add(c);
            PlaceNotice();
        }

        public void PlaceNotice()
        {
            PlaceOne(notice, !PriorityOn);
            PlaceOne(priority, PriorityOn);
        }

        void PlaceOne(Control c, bool wanted)
        {
            if (c == null) return;
            c.Visible = !open && wanted;
            c.Location = new Point(Math.Max(0, strip.Width - Dpi.S(46) - c.Width), 0);
            c.Height = strip.Height - Strip.Lead - Dpi.S(6);
            c.Top = Strip.Lead + Dpi.S(3);
        }

        public int OpenHeight { get { return strip.Height + logHeight; } }

        public void SetOpen(bool on)
        {
            if (open == on) return;
            open = on;
            strip.Open = on;
            box.Visible = on;
            copy.Visible = clear.Visible = on;
            Height = on ? OpenHeight : strip.Height;
            if (on) { Refill(); PlaceButtons(); }
            PlaceNotice();
            strip.Invalidate();
            if (OpenChanged != null) OpenChanged(this, EventArgs.Empty);
        }

        public void Toggle()
        {
            SetOpen(!open);
        }

        public void FocusStrip()
        {
            strip.Focus();
        }

        // The last lines, oldest first, for a problem report.
        public List<string> Last(int count)
        {
            int n = Math.Min(count, lines.Count);
            return lines.GetRange(lines.Count - n, n);
        }

        public void Add(string text)
        {
            if (text == null) return;
            foreach (string part in text.Replace("\r\n", "\n").Split('\n'))
            {
                if (part.Length == 0) continue;
                string line = DateTime.Now.ToString("HH:mm:ss") + "  " + part;
                lines.Add(line);
                if (lines.Count > MaxLines) lines.RemoveAt(0);
                strip.Last = line;
                if (open) box.AppendText((box.TextLength > 0 ? Environment.NewLine : "") + line);
            }
            strip.Invalidate();
        }

        void Refill()
        {
            box.Text = string.Join(Environment.NewLine, lines.ToArray());
            box.SelectionStart = box.TextLength;
            box.ScrollToCaret();
        }

        public void Clear()
        {
            lines.Clear();
            strip.Last = "";
            box.Clear();
            strip.Invalidate();
        }

        void CopyAll()
        {
            if (lines.Count == 0) return;
            StringBuilder sb = new StringBuilder();
            foreach (string l in lines) sb.AppendLine(l);
            Menus.Copy(sb.ToString());
        }

        public void ApplyTheme(Theme t)
        {
            BackColor = t.Bg;
            box.BackColor = t.Card;
            box.ForeColor = t.Text;
            strip.ApplyTheme(t);
            copy.ApplyTheme(t);
            clear.ApplyTheme(t);
            NativeMethods.ScrollTheme(box, t.IsDark);
            Invalidate(true);
        }
    }

    // Under the top bar while something runs: the bar (it fills when the percent is known), a pulsing dot, what is going on, how
    // long it has gone on, a hint when the wait is long, and Cancel. In the colour of the accent, so that it is not missed.
    public sealed class BusyStrip : Panel, IThemed
    {
        readonly BusyBar bar = new BusyBar();
        readonly Label text = new Label();
        readonly Label time = new Label();
        readonly Label hint = new Label();
        readonly FlatButton cancel = new FlatButton("Cancel", Glyph.Close);
        readonly Timer clock = new Timer();
        // A job that is over in a moment does not make the strip flash: it shows after a short wait.
        readonly Timer delay = new Timer();
        bool pending;
        // Shows at once (screenshots).
        public bool Immediate;
        Action onCancel;
        DateTime started;
        Theme theme = Theme.Light();
        int phase;

        static int Row { get { return Dpi.S(40); } }

        public BusyStrip()
        {
            Dock = DockStyle.Top;
            bar.Height = Dpi.S(5);
            Height = bar.Height + Row;
            Visible = false;
            AccessibleName = "Busy";
            bar.Dock = DockStyle.Top;
            text.AutoSize = false;
            text.Font = Fonts.UiSemibold;
            text.TextAlign = ContentAlignment.MiddleLeft;
            text.AutoEllipsis = true;
            time.AutoSize = false;
            time.Font = Fonts.Ui;
            time.TextAlign = ContentAlignment.MiddleRight;
            hint.AutoSize = false;
            hint.Font = Fonts.Small;
            hint.TextAlign = ContentAlignment.MiddleLeft;
            hint.AutoEllipsis = true;
            cancel.Compact = true;
            cancel.AutoWidth();
            cancel.Height = Dpi.S(26);
            cancel.Visible = false;
            cancel.Click += delegate { Action a = onCancel; if (a != null) { cancel.Enabled = false; a(); } };
            delay.Interval = 300;
            delay.Tick += delegate { delay.Stop(); if (pending) { pending = false; Visible = true; Tick(); PlaceItems(); Invalidate(true); } };
            clock.Interval = 400;
            clock.Tick += delegate { phase++; Tick(); Invalidate(new Rectangle(0, bar.Height, Dpi.S(24), Row)); };
            Controls.Add(text);
            Controls.Add(time);
            Controls.Add(hint);
            Controls.Add(cancel);
            Controls.Add(bar);
            Resize += delegate { PlaceItems(); };
        }

        int Seconds { get { return (int)(DateTime.Now - started).TotalSeconds; } }

        void Tick()
        {
            time.Text = BusyHints.Elapsed(Seconds);
            string h = BusyHints.For(text.Text, Seconds);
            string nh = h ?? "";
            if (hint.Text != nh) { hint.Text = nh; PlaceItems(); }
        }

        void PlaceItems()
        {
            int top = bar.Height;
            int right = Width - Dpi.S(16);
            if (cancel.Visible)
            {
                cancel.Location = new Point(right - cancel.Width, top + (Row - cancel.Height) / 2);
                right = cancel.Left - Dpi.S(10);
            }
            int tw = Dpi.S(90);
            time.SetBounds(right - tw, top, tw, Row);
            right -= tw + Dpi.S(8);
            int left = Dpi.S(36);
            int w = Math.Max(0, right - left);
            if (hint.Text.Length > 0)
            {
                text.SetBounds(left, top + Dpi.S(3), w, Row / 2 + Dpi.S(2));
                hint.SetBounds(left, top + Row / 2 + Dpi.S(2), w, Row / 2 - Dpi.S(4));
            }
            else
            {
                text.SetBounds(left, top, w, Row);
                hint.SetBounds(left, top, 0, 0);
            }
        }

        // text null: hide. percent -1: the length is not known. cancel null: no Cancel button.
        public void Set(string message, int pct, Action onCancelClick)
        {
            if (message == null)
            {
                bar.Running = false;
                clock.Stop();
                delay.Stop();
                pending = false;
                Visible = false;
                onCancel = null;
                return;
            }
            bool wasHidden = !Visible && !pending;
            // Another job (another Cancel) starts the clock again.
            if (wasHidden) started = DateTime.Now;
            onCancel = onCancelClick;
            string shown = pct >= 0 ? message + "  " + pct.ToString(System.Globalization.CultureInfo.InvariantCulture) + "%" : message;
            if (text.Text != shown) text.Text = shown;
            bar.Percent = pct;
            if (cancel.Visible != (onCancelClick != null)) cancel.Visible = onCancelClick != null;
            if (wasHidden) cancel.Enabled = true;
            bar.Running = true;
            if (!Visible && !Immediate) { pending = true; if (!delay.Enabled) delay.Start(); }
            else Visible = true;
            Tick();
            PlaceItems();
            if (!clock.Enabled) clock.Start();
            Invalidate(true);
        }

        // For a screenshot: a job that has run for a while.
        public void ShotStarted(int secondsAgo)
        {
            started = DateTime.Now.AddSeconds(-secondsAgo);
            Tick();
            PlaceItems();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            // The dot pulses: it is the sign that PatchVice is alive.
            float a = 0.45f + 0.55f * (float)Math.Abs(Math.Sin(phase * 0.8));
            int d = Dpi.S(10);
            using (SolidBrush b = new SolidBrush(Color.FromArgb((int)(255 * a), theme.Accent)))
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.FillEllipse(b, Dpi.S(14), bar.Height + (Row - d) / 2, d, d);
            }
        }

        public void ApplyTheme(Theme t)
        {
            theme = t;
            Color back = Theme.Mix(t.Bg, t.Accent, t.IsDark ? 0.16f : 0.10f);
            BackColor = back;
            text.BackColor = back;
            text.ForeColor = t.Text;
            time.BackColor = back;
            time.ForeColor = t.Text2;
            hint.BackColor = back;
            hint.ForeColor = t.Text2;
            bar.ApplyTheme(t);
            cancel.ApplyTheme(t);
            Invalidate(true);
        }
    }
}
