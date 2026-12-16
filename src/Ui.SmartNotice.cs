namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Windows.Forms;

    // The card of a Smart updates notice, drawn in the look of the app. SmartNoticeView is the card itself (the window of
    // /notify and the preview in a screenshot both use it); SmartNoticeHost is the borderless window that never takes focus.

    public static class SmartNoticeKeys
    {
        public const string Restart = "restart";
        public const string Confirm = "confirm";
        public const string Back = "back";
        public const string Tonight = "tonight";
        public const string LaterPrefix = "later:";
        public const string Close = "close";
        public const string StopRestart = "stop";
        public const string Postpone = "postpone";
    }

    public sealed class SmartNoticeView : FluentControl, IMeasured
    {
        public const string ConfirmText = "Save your work first. Restart now?";

        public event Action<string> Chosen;
        // The time the countdown uses (tests and screenshots set it).
        public Func<DateTime> Clock = delegate { return DateTime.Now; };

        NoticeModel model;
        // normal, confirm, restarting, failed
        string mode = "normal";
        string note;
        readonly List<FlatButton> buttons = new List<FlatButton>();
        FlatButton closeButton, laterButton;
        readonly Timer tick = new Timer();
        bool lastCanClose = true;
        int lastMinute = -1;

        public SmartNoticeView()
        {
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
            AccessibleRole = AccessibleRole.Alert;
            tick.Interval = 1000;
            tick.Tick += delegate { OnTick(); };
        }

        public NoticeModel Model { get { return model; } }
        public string Mode { get { return mode; } }
        public List<FlatButton> Buttons { get { return buttons; } }
        public FlatButton CloseButton { get { return closeButton; } }
        public string Title { get { return model != null ? model.Title : ""; } }
        public string Body { get { return BodyText(); } }

        public void SetModel(NoticeModel m)
        {
            model = m;
            mode = "normal";
            note = null;
            lastMinute = -1;
            Rebuild();
        }

        public void ShowConfirm() { mode = "confirm"; Rebuild(); }
        public void ShowBack() { mode = "normal"; Rebuild(); }

        public void ShowRestarting(int seconds, string error)
        {
            if (error != null) { mode = "failed"; note = error; }
            else { mode = "restarting"; note = "Windows restarts in " + seconds + " seconds. Save your work now."; }
            Rebuild();
        }

        bool Counting { get { return model != null && model.Level == NoticeLevel.Countdown && model.Ends.HasValue && mode == "normal"; } }

        // A countdown with less than 5 minutes left cannot be closed.
        public bool CanClose
        {
            get { return !Counting || !SmartNoticeRules.CountdownLocked(model.Ends.Value, Clock()); }
        }

        string BodyText()
        {
            if (mode == "confirm") return ConfirmText;
            if (mode == "restarting" || mode == "failed") return note;
            return model != null ? model.Text : "";
        }

        FlatButton Add(string text, Glyph glyph, bool primary, string key)
        {
            FlatButton b = new FlatButton(text, glyph);
            b.Primary = primary;
            b.Outline = !primary;
            b.Compact = true;
            b.AutoWidth();
            b.AccessibleName = text;
            b.Click += delegate { Raise(key); };
            b.ApplyTheme(theme);
            buttons.Add(b);
            Controls.Add(b);
            return b;
        }

        void Raise(string key)
        {
            if (Chosen != null) Chosen(key);
        }

        void Clear()
        {
            foreach (FlatButton b in buttons) { Controls.Remove(b); b.Dispose(); }
            buttons.Clear();
            laterButton = null;
            if (closeButton != null) { Controls.Remove(closeButton); closeButton.Dispose(); closeButton = null; }
        }

        void Rebuild()
        {
            Clear();
            if (model == null) { tick.Stop(); Invalidate(); return; }
            lastCanClose = CanClose;
            if (mode == "confirm")
            {
                Add("Yes, restart now", Glyph.Reload, true, SmartNoticeKeys.Confirm);
                Add("Cancel", Glyph.None, false, SmartNoticeKeys.Back);
            }
            else if (mode == "restarting") Add("Cancel the restart", Glyph.Stop, false, SmartNoticeKeys.StopRestart);
            else if (mode == "failed") Add("Close", Glyph.None, false, SmartNoticeKeys.Close);
            else if (model.Level == NoticeLevel.Countdown)
            {
                if (!model.OthersSignedIn) Add("Restart now", Glyph.Reload, true, SmartNoticeKeys.Restart);
                if (model.CanPostpone) Add("Postpone 1 hour", Glyph.None, false, SmartNoticeKeys.Postpone);
            }
            else if (model.Level == NoticeLevel.RestartNeeded || model.Level == NoticeLevel.DeadlineSoon)
            {
                if (!model.OthersSignedIn) Add("Restart now", Glyph.Reload, true, SmartNoticeKeys.Restart);
                if (model.TonightLabel != null) Add(model.TonightLabel, Glyph.None, false, SmartNoticeKeys.Tonight);
                if (model.Later.Count > 0)
                {
                    laterButton = Add("Remind me later", Glyph.None, false, "later");
                    laterButton.Trailing = Glyph.Chevron;
                    laterButton.AccessibleName = "Remind me later, choose when";
                }
            }
            if (mode == "normal" || mode == "restarting")
            {
                closeButton = new FlatButton("", Glyph.Close);
                closeButton.Compact = true;
                closeButton.Width = Dpi.S(28);
                closeButton.Height = Dpi.S(28);
                closeButton.Visible = CanClose;
                closeButton.AccessibleName = model.Level == NoticeLevel.Countdown ? "Hide to the tray" : "Close this notice";
                closeButton.Click += delegate { Raise(SmartNoticeKeys.Close); };
                closeButton.ApplyTheme(theme);
                Controls.Add(closeButton);
            }
            if (laterButton != null)
            {
                // Its click opens the menu instead of raising a key. The menu opens above the card's bottom edge.
                FlatButton lb = laterButton;
                Controls.Remove(lb);
                buttons.Remove(lb);
                lb.Dispose();
                laterButton = new FlatButton("Remind me later", Glyph.None);
                laterButton.Outline = true;
                laterButton.Compact = true;
                laterButton.Trailing = Glyph.Chevron;
                laterButton.AutoWidth();
                laterButton.AccessibleName = "Remind me later, choose when";
                laterButton.Click += delegate { OpenLaterMenu(); };
                laterButton.ApplyTheme(theme);
                buttons.Add(laterButton);
                Controls.Add(laterButton);
            }
            if (Counting) tick.Start();
            else tick.Stop();
            AccessibleName = model.Title + ". " + BodyText();
            PerformLayout();
            Invalidate();
            if (Parent != null) Parent.PerformLayout();
        }

        void OpenLaterMenu()
        {
            if (model == null || laterButton == null) return;
            ContextMenuStrip m = Menus.New(theme);
            foreach (LaterOption o in model.Later)
            {
                string key = o.Key;
                Menus.Add(m, o.Text, delegate { Raise(SmartNoticeKeys.LaterPrefix + key); });
            }
            m.Show(laterButton, new Point(0, 0), ToolStripDropDownDirection.AboveRight);
        }

        void OnTick()
        {
            if (!Counting) return;
            if (CanClose != lastCanClose) { Rebuild(); return; }
            TimeSpan left = model.Ends.Value - Clock();
            int minute = (int)left.TotalMinutes;
            if (minute != lastMinute)
            {
                lastMinute = minute;
                AccessibleName = model.Title + ". " + SmartNotifyText.Countdown(left) + " left. " + BodyText();
            }
            Invalidate();
        }

        // ---------- layout ----------

        int Pad { get { return Dpi.S(16); } }
        int TextX { get { return Pad + Dpi.S(36); } }

        int TextWidth(int width)
        {
            return Math.Max(Dpi.S(120), width - TextX - Pad - (closeButton != null ? Dpi.S(8) : 0));
        }

        int Flow(int width, bool place, int top)
        {
            int gap = Dpi.S(8), x = TextX, y = top, rowH = 0;
            int right = width - Pad;
            foreach (FlatButton b in buttons)
            {
                if (x > TextX && x + b.Width > right) { x = TextX; y += rowH + gap; rowH = 0; }
                if (place) b.Location = new Point(x, y);
                x += b.Width + gap;
                rowH = Math.Max(rowH, b.Height);
            }
            return rowH == 0 ? top : y + rowH;
        }

        int ContentBottom(int width, bool place)
        {
            int tw = TextWidth(width);
            string title = model != null ? model.Title : "";
            int y = Pad + Math.Max(Fonts.UiSemibold.Height, Draw.WrapHeight(title, Fonts.UiSemibold, tw)) + Dpi.S(4);
            string body = BodyText();
            if (!string.IsNullOrEmpty(body)) y += Draw.WrapHeight(body, Fonts.Ui, tw) + Dpi.S(8);
            if (Counting) y += Fonts.Title.Height + Dpi.S(8);
            if (buttons.Count > 0) y = Flow(width, place, y + Dpi.S(2));
            return y;
        }

        public int Measure(int width)
        {
            return ContentBottom(width, false) + Pad;
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            ContentBottom(Width, true);
            if (closeButton != null) closeButton.Location = new Point(Width - Pad - closeButton.Width + Dpi.S(6), Dpi.S(10));
        }

        public override void ApplyTheme(Theme t)
        {
            base.ApplyTheme(t);
            foreach (FlatButton b in buttons) b.ApplyTheme(t);
            if (closeButton != null) closeButton.ApplyTheme(t);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tick.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(theme.Card);
            Draw.Stroke(g, new RectangleF(0, 0, Width, Height), 0, theme.Stroke, 1f);
            if (model == null) return;
            bool info = model.Level == NoticeLevel.Info;
            Color tone = info ? theme.OkFg : model.Level == NoticeLevel.Countdown ? theme.WarnFg : theme.Accent;
            using (SolidBrush b = new SolidBrush(tone)) g.FillRectangle(b, 0, 0, Dpi.S(3), Height);
            int d = Dpi.S(28);
            RectangleF ring = new RectangleF(Pad, Pad - Dpi.S(2), d, d);
            Draw.Fill(g, ring, d / 2f, Theme.Mix(theme.Card, tone, theme.IsDark ? 0.22f : 0.14f));
            Draw.Icon(g, info ? Glyph.Check : Glyph.Reload, new RectangleF(ring.X + Dpi.S(5), ring.Y + Dpi.S(5), Dpi.S(18), Dpi.S(18)), tone);
            int tw = TextWidth(Width);
            int y = Pad;
            int th = Math.Max(Fonts.UiSemibold.Height, Draw.WrapHeight(model.Title, Fonts.UiSemibold, tw));
            Draw.Text(g, model.Title, Fonts.UiSemibold, new Rectangle(TextX, y, tw, th + 2), theme.Text, Draw.Wrap);
            y += th + Dpi.S(4);
            string body = BodyText();
            if (!string.IsNullOrEmpty(body))
            {
                int bh = Draw.WrapHeight(body, Fonts.Ui, tw);
                Draw.Text(g, body, Fonts.Ui, new Rectangle(TextX, y, tw, bh + 2), theme.Text2, Draw.Wrap);
                y += bh + Dpi.S(8);
            }
            if (Counting)
            {
                TimeSpan left = model.Ends.Value - Clock();
                string clock = left <= TimeSpan.Zero ? "Restarting now" : SmartNotifyText.Countdown(left);
                Draw.Text(g, clock, theme.Num(Fonts.Title), new Rectangle(TextX, y, tw, Fonts.Title.Height + 2), CanClose ? theme.Text : theme.WarnFg, Draw.Line);
            }
        }
    }

    // The window of the card: borderless, always on top, at the bottom right of the work area, and it never takes focus.
    public sealed class SmartNoticeHost : Form, INoticeSurface
    {
        const int WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x80, WS_EX_TOPMOST = 0x8;
        const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;

        public static int CardWidth { get { return Dpi.S(400); } }

        readonly SmartNoticeView view = new SmartNoticeView();
        readonly Timer hideTimer = new Timer();
        NoticeLevel level = NoticeLevel.None;
        bool shown;

        public event Action<string> Chosen;

        public SmartNoticeHost()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            AccessibleName = "PatchVice notice";
            Text = "PatchVice";
            view.Dock = DockStyle.Fill;
            view.Chosen += delegate (string key) { if (Chosen != null) Chosen(key); };
            Controls.Add(view);
            hideTimer.Tick += delegate { hideTimer.Stop(); if (Chosen != null) Chosen(SmartNoticeKeys.Close); };
            Size = new Size(CardWidth, Dpi.S(120));
        }

        public SmartNoticeView View { get { return view; } }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST;
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_MOUSEACTIVATE) { m.Result = (IntPtr)MA_NOACTIVATE; return; }
            base.WndProc(ref m);
        }

        // Alt+F4 only hides the card.
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; HideCard(); }
            base.OnFormClosing(e);
        }

        bool INoticeSurface.Visible { get { return shown; } }

        public NoticeLevel Level { get { return level; } }

        public void Show(NoticeModel m)
        {
            Theme t = Theme.Chosen();
            t.Activate();
            BackColor = t.Card;
            view.ApplyTheme(t);
            view.SetModel(m);
            level = m.Level;
            hideTimer.Stop();
            if (m.AutoHideSeconds > 0)
            {
                hideTimer.Interval = m.AutoHideSeconds * 1000;
                hideTimer.Start();
            }
            Place();
            shown = true;
            if (!base.Visible) base.Show();
            else Invalidate();
        }

        public void Place()
        {
            int h = view.Measure(CardWidth);
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int margin = Dpi.S(16);
            Size = new Size(CardWidth, h);
            Location = new Point(wa.Right - CardWidth - margin, wa.Bottom - h - margin);
        }

        public new void Hide()
        {
            HideCard();
        }

        void HideCard()
        {
            hideTimer.Stop();
            shown = false;
            level = NoticeLevel.None;
            if (base.Visible) base.Hide();
        }

        public void ShowRestarting(int seconds, string error)
        {
            if (view.Model == null) return;
            hideTimer.Stop();
            view.ShowRestarting(seconds, error);
            Place();
            if (!base.Visible) base.Show();
            shown = true;
        }

        public void Confirm() { view.ShowConfirm(); Place(); }
        public void Back() { view.ShowBack(); Place(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) hideTimer.Dispose();
            base.Dispose(disposing);
        }
    }
}
