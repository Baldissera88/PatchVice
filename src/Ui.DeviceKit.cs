namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Windows.Forms;

    // Small coloured labels: severity, state, result. Painted by the controls that show them.
    public static class Chips
    {
        public const int Accent = 0, Good = 1, Warn = 2, Bad = 3, Neutral = 4;

        public static int Height { get { return Dpi.S(20); } }

        public static int Width(string text)
        {
            return Draw.Measure(text, Fonts.SmallSemibold).Width + Dpi.S(16);
        }

        // Draws a chip with its top left at (x, y). Returns its width.
        public static int Paint(Graphics g, Theme t, string text, int tone, int x, int y)
        {
            int w = Width(text), h = Height;
            Color back, fore, line = Color.Empty;
            switch (tone)
            {
                case Good: back = Theme.Mix(t.Card, t.OkFg, t.IsDark ? 0.2f : 0.13f); fore = t.OkFg; break;
                case Warn: back = t.WarnBg; fore = t.WarnFg; break;
                case Bad: back = t.ErrBg; fore = t.ErrFg; break;
                case Neutral: back = t.CardAlt; fore = t.Text2; line = t.Divider; break;
                default: back = t.AccentSoft; fore = t.Accent; break;
            }
            RectangleF r = new RectangleF(x, y, w, h);
            Draw.Fill(g, r, h / 2f, back);
            if (line != Color.Empty) Draw.Stroke(g, r, h / 2f, line, 1f);
            Draw.Text(g, text, Fonts.SmallSemibold, new Rectangle(x, y, w, h), fore, TextFormatFlags.HorizontalCenter | Draw.Line);
            return w;
        }

        public static int SeverityTone(Severity s)
        {
            return s == Severity.Critical ? Bad : s == Severity.Optional ? Neutral : Accent;
        }

        public static int StateTone(UpdateFinding f)
        {
            return f != null && f.RestartPending ? Accent : StateTone(f == null ? UpdateState.Unknown : f.State);
        }

        public static int StateTone(UpdateState s)
        {
            switch (s)
            {
                case UpdateState.Available: return Warn;
                case UpdateState.UpToDate: return Good;
                case UpdateState.Unknown: return Neutral;
                default: return Neutral;
            }
        }

        // The tone of a StatusTone as a chip tone.
        public static int OfTone(StatusTone t)
        {
            return t == StatusTone.Good ? Good : t == StatusTone.Warn ? Warn : t == StatusTone.Bad ? Bad : Accent;
        }
    }

    // A column of controls that sets the height of each from IMeasured (or its own height), one under the other, and its own height.
    // Controls that are not visible take no room.
    public sealed class PcColumn : Panel, IThemed
    {
        readonly List<Control> items = new List<Control>();
        bool placing;
        public int Gap = Dpi.S(12);

        public PcColumn()
        {
            Dock = DockStyle.Top;
            Height = 0;
        }

        public T Add<T>(T c) where T : Control
        {
            items.Add(c);
            Controls.Add(c);
            c.VisibleChanged += delegate { Place(); };
            Place();
            return c;
        }

        public void Place()
        {
            if (placing || Width <= 0) return;
            placing = true;
            try
            {
                int y = 0;
                foreach (Control c in items)
                {
                    if (!c.Visible) continue;
                    IMeasured m = c as IMeasured;
                    int h = m != null ? m.Measure(Width) : c.Height;
                    c.SetBounds(0, y, Width, h);
                    y += h + Gap;
                }
                y = Math.Max(0, y - Gap);
                if (Height != y) Height = y;
            }
            finally { placing = false; }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Place();
        }

        public void ApplyTheme(Theme t)
        {
            BackColor = t.Bg;
            foreach (Control c in items)
            {
                IThemed th = c as IThemed;
                if (th != null) th.ApplyTheme(t);
            }
            Place();
        }
    }

    // A line under the head of a page: "Read only: set by your administrator", "Installing needs administrator rights", a pending restart.
    public sealed class NoticeBar : FluentControl, IMeasured
    {
        public int Tone = Chips.Warn;
        public Glyph Glyph = Glyph.Info;
        string text = "";
        readonly FlatButton button;

        public NoticeBar(string text, int tone, Glyph glyph, string buttonText, Action click)
        {
            this.text = text ?? "";
            Tone = tone;
            Glyph = glyph;
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
            AccessibleRole = AccessibleRole.StaticText;
            AccessibleName = this.text;
            if (!string.IsNullOrEmpty(buttonText))
            {
                button = new FlatButton(buttonText, Glyph.None);
                button.Outline = true;
                button.Compact = true;
                button.AutoWidth();
                button.AccessibleName = buttonText;
                if (click != null) button.Click += delegate { click(); };
                Controls.Add(button);
            }
        }

        public string Message
        {
            get { return text; }
            set { text = value ?? ""; AccessibleName = text; Invalidate(); if (Parent != null) Parent.PerformLayout(); }
        }

        public FlatButton Button { get { return button; } }

        bool Below(int width)
        {
            return button != null && width < Dpi.S(620);
        }

        int TextWidth(int width)
        {
            int w = width - Dpi.S(54) - Dpi.S(16);
            if (button != null && !Below(width)) w -= button.Width + Dpi.S(12);
            return Math.Max(Dpi.S(120), w);
        }

        public int Measure(int width)
        {
            int h = Dpi.S(14) + Math.Max(Fonts.Ui.Height, Draw.WrapHeight(text, Fonts.Ui, TextWidth(width))) + Dpi.S(14);
            if (button != null && Below(width)) h += button.Height + Dpi.S(8);
            return Math.Max(Dpi.S(46), h);
        }

        public override void ApplyTheme(Theme t)
        {
            base.ApplyTheme(t);
            if (button != null) button.ApplyTheme(t);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (button == null) return;
            if (Below(Width)) button.Location = new Point(Dpi.S(54), Height - button.Height - Dpi.S(10));
            else button.Location = new Point(Width - button.Width - Dpi.S(12), (Height - button.Height) / 2);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Surface);
            Color back, fore;
            switch (Tone)
            {
                case Chips.Bad: back = theme.ErrBg; fore = theme.ErrFg; break;
                case Chips.Good: back = Theme.Mix(theme.Card, theme.OkFg, theme.IsDark ? 0.2f : 0.12f); fore = theme.OkFg; break;
                case Chips.Accent: back = theme.AccentSoft; fore = theme.Accent; break;
                default: back = theme.WarnBg; fore = theme.WarnFg; break;
            }
            RectangleF r = new RectangleF(0, 0, Width, Height);
            Draw.Fill(g, r, Dpi.F(7), back);
            Draw.Icon(g, Glyph, new RectangleF(Dpi.S(18), Dpi.S(13), Dpi.S(20), Dpi.S(20)), fore);
            int tw = TextWidth(Width);
            int th = Math.Max(Fonts.Ui.Height, Draw.WrapHeight(text, Fonts.Ui, tw));
            Draw.Text(g, text, Fonts.Ui, new Rectangle(Dpi.S(54), Dpi.S(14), tw, th + 2), theme.Text, Draw.Wrap);
        }
    }

    // The big line of the Home page: a round mark, what the state of this PC is in a few words, one line more, and its buttons.
    public sealed class StatusCard : FluentControl, IMeasured
    {
        public StatusLine Line = new StatusLine();
        public string Footnote = "";
        readonly List<FlatButton> buttons = new List<FlatButton>();

        public StatusCard()
        {
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
            AccessibleRole = AccessibleRole.StaticText;
        }

        public void Set(StatusLine line, string footnote)
        {
            Line = line ?? new StatusLine();
            Footnote = footnote ?? "";
            AccessibleName = Line.Headline;
            AccessibleDescription = Line.Detail;
            Invalidate();
            if (Parent != null) Parent.PerformLayout();
        }

        public FlatButton AddButton(FlatButton b)
        {
            buttons.Add(b);
            Controls.Add(b);
            return b;
        }

        bool Side(int width)
        {
            return width >= Dpi.S(820);
        }

        int ButtonsWidth()
        {
            int w = 0;
            foreach (FlatButton b in buttons) if (b.Visible) w += b.Width + Dpi.S(8);
            return Math.Max(0, w - Dpi.S(8));
        }

        int TextWidth(int width)
        {
            int w = width - Dpi.S(84) - Dpi.S(24);
            if (Side(width)) w -= ButtonsWidth() + Dpi.S(24);
            return Math.Max(Dpi.S(160), w);
        }

        int TextHeight(int width)
        {
            int tw = TextWidth(width);
            int h = Math.Max(Fonts.Title.Height, Draw.WrapHeight(Line.Headline, Fonts.Title, tw));
            if (!string.IsNullOrEmpty(Line.Detail)) h += Dpi.S(4) + Draw.WrapHeight(Line.Detail, Fonts.Ui, tw);
            if (!string.IsNullOrEmpty(Footnote)) h += Dpi.S(6) + Fonts.Small.Height;
            return h;
        }

        public int Measure(int width)
        {
            int h = Dpi.S(20) + Math.Max(Dpi.S(48), TextHeight(width)) + Dpi.S(20);
            if (!Side(width) && ButtonsWidth() > 0) h += Dpi.S(44);
            return h;
        }

        public override void ApplyTheme(Theme t)
        {
            base.ApplyTheme(t);
            foreach (FlatButton b in buttons) b.ApplyTheme(t);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Side(Width))
            {
                int x = Width - Dpi.S(20) - ButtonsWidth();
                foreach (FlatButton b in buttons)
                {
                    if (!b.Visible) continue;
                    b.Location = new Point(x, (Height - b.Height) / 2);
                    x += b.Width + Dpi.S(8);
                }
            }
            else
            {
                int x = Dpi.S(84);
                foreach (FlatButton b in buttons)
                {
                    if (!b.Visible) continue;
                    b.Location = new Point(x, Height - b.Height - Dpi.S(16));
                    x += b.Width + Dpi.S(8);
                }
            }
        }

        Color ToneColor()
        {
            switch (Line.Tone)
            {
                case StatusTone.Good: return theme.OkFg;
                case StatusTone.Warn: return theme.WarnFg;
                case StatusTone.Bad: return theme.ErrFg;
                default: return theme.Accent;
            }
        }

        Glyph ToneGlyph()
        {
            switch (Line.Tone)
            {
                case StatusTone.Good: return Glyph.Check;
                case StatusTone.Warn: return Glyph.Warning;
                case StatusTone.Bad: return Glyph.Warning;
                default: return Line.Headline != null && Line.Headline.Contains("update") ? Glyph.Download : Glyph.Info;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Surface);
            Draw.Card(g, ClientRectangle, theme);
            Color c = ToneColor();
            int d = Dpi.S(48);
            RectangleF circle = new RectangleF(Dpi.S(20), Dpi.S(20), d, d);
            Draw.Fill(g, circle, d / 2f, Theme.Mix(theme.Card, c, theme.IsDark ? 0.22f : 0.14f));
            Draw.Icon(g, ToneGlyph(), new RectangleF(circle.X + Dpi.S(12), circle.Y + Dpi.S(12), Dpi.S(24), Dpi.S(24)), c);
            int tw = TextWidth(Width);
            int x = Dpi.S(84), y = Dpi.S(20);
            int hh = Math.Max(Fonts.Title.Height, Draw.WrapHeight(Line.Headline, Fonts.Title, tw));
            Draw.Text(g, Line.Headline, Fonts.Title, new Rectangle(x, y, tw, hh + 2), theme.Text, Draw.Wrap);
            y += hh;
            if (!string.IsNullOrEmpty(Line.Detail))
            {
                y += Dpi.S(4);
                int dh = Draw.WrapHeight(Line.Detail, Fonts.Ui, tw);
                Draw.Text(g, Line.Detail, Fonts.Ui, new Rectangle(x, y, tw, dh + 2), theme.Text2, Draw.Wrap);
                y += dh;
            }
            if (!string.IsNullOrEmpty(Footnote))
            {
                y += Dpi.S(6);
                Draw.Text(g, Footnote, Fonts.Small, new Rectangle(x, y, tw, Fonts.Small.Height + 2), theme.Text3, Draw.Line);
            }
        }
    }

    // A folded list of notes ("3 notes from the last scan"): the header opens and closes it.
    public sealed class ScanNotesCard : FluentControl, IMeasured
    {
        readonly List<string> lines = new List<string>();
        string title = "Notes from the last scan";
        bool open;
        public event EventHandler Toggled;

        public ScanNotesCard()
        {
            TabStop = true;
            Cursor = Cursors.Hand;
            AccessibleRole = AccessibleRole.PushButton;
        }

        public bool Open
        {
            get { return open; }
            set { if (open == value) return; open = value; Invalidate(); if (Parent != null) Parent.PerformLayout(); if (Toggled != null) Toggled(this, EventArgs.Empty); }
        }

        public int Count { get { return lines.Count; } }

        public void SetNotes(IEnumerable<string> notes)
        {
            lines.Clear();
            if (notes != null) foreach (string n in notes) if (!string.IsNullOrWhiteSpace(n)) lines.Add(n.Trim());
            title = lines.Count == 1 ? "1 note from the last scan" : lines.Count + " notes from the last scan";
            AccessibleName = title + (open ? ", open" : ", closed");
            Invalidate();
            if (Parent != null) Parent.PerformLayout();
        }

        int HeaderHeight { get { return Dpi.S(42); } }

        public int Measure(int width)
        {
            int h = HeaderHeight;
            if (open)
            {
                h += Dpi.S(2);
                foreach (string l in lines) h += Draw.WrapHeight(l, Fonts.Ui, Math.Max(Dpi.S(100), width - Dpi.S(64))) + Dpi.S(6);
                h += Dpi.S(8);
            }
            return h;
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            Open = !open;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { Open = !open; e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Surface);
            RectangleF r = new RectangleF(0, 0, Width, Height);
            Draw.Fill(g, r, Dpi.F(7), hot ? Theme.Over(theme.Card, theme.Hover) : theme.Card);
            Draw.Stroke(g, r, Dpi.F(7), Focused && ShowFocusCues ? theme.Accent : theme.Divider, Focused && ShowFocusCues ? 1.5f : 1f);
            Draw.Icon(g, Glyph.Warning, new RectangleF(Dpi.S(16), (HeaderHeight - Dpi.S(18)) / 2f, Dpi.S(18), Dpi.S(18)), theme.WarnFg);
            Draw.Text(g, title, Fonts.UiSemibold, new Rectangle(Dpi.S(44), 0, Width - Dpi.S(90), HeaderHeight), theme.Text, Draw.Line);
            Draw.Text(g, open ? "Hide" : "Show", Fonts.Small, new Rectangle(Width - Dpi.S(70), 0, Dpi.S(56), HeaderHeight), theme.Text2, Draw.Line | TextFormatFlags.Right);
            if (!open) return;
            int y = HeaderHeight + Dpi.S(2);
            foreach (string l in lines)
            {
                int tw = Math.Max(Dpi.S(100), Width - Dpi.S(64));
                int h = Draw.WrapHeight(l, Fonts.Ui, tw);
                using (SolidBrush b = new SolidBrush(theme.Text3)) e.Graphics.FillEllipse(b, Dpi.S(48), y + Fonts.Ui.Height / 2 - Dpi.S(2), Dpi.S(4), Dpi.S(4));
                Draw.Text(g, l, Fonts.Ui, new Rectangle(Dpi.S(58), y, tw, h + 2), theme.Text2, Draw.Wrap);
                y += h + Dpi.S(6);
            }
        }
    }

    // A heading above a group of cards on a page.
    public sealed class PcHeading : FluentControl, IMeasured
    {
        readonly string text;

        public PcHeading(string text)
        {
            this.text = text;
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
            AccessibleRole = AccessibleRole.StaticText;
            AccessibleName = text;
        }

        public int Measure(int width) { return Dpi.S(26); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Surface);
            Draw.Text(e.Graphics, text, Fonts.UiSemibold, new Rectangle(Dpi.S(2), 0, Width, Height), theme.Text, Draw.Line);
        }
    }

    // A card with a few lines of text and no controls: "Nothing installed yet", the note about winget.
    public sealed class TextCard : FluentControl, IMeasured
    {
        string title, body;

        public TextCard(string title, string body)
        {
            this.title = title;
            this.body = body;
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
            AccessibleRole = AccessibleRole.StaticText;
            AccessibleName = title + ". " + body;
        }

        public void Set(string title, string body)
        {
            this.title = title;
            this.body = body;
            AccessibleName = title + ". " + body;
            Invalidate();
            if (Parent != null) Parent.PerformLayout();
        }

        public int Measure(int width)
        {
            int h = Dpi.S(14);
            if (!string.IsNullOrEmpty(title)) h += Fonts.UiSemibold.Height + Dpi.S(4);
            h += Draw.WrapHeight(body, Fonts.Ui, Math.Max(Dpi.S(100), width - Dpi.S(40)));
            return h + Dpi.S(14);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Surface);
            Draw.Card(g, ClientRectangle, theme);
            int y = Dpi.S(14);
            int tw = Math.Max(Dpi.S(100), Width - Dpi.S(40));
            if (!string.IsNullOrEmpty(title))
            {
                Draw.Text(g, title, Fonts.UiSemibold, new Rectangle(Dpi.S(20), y, tw, Fonts.UiSemibold.Height + 2), theme.Text, Draw.Line);
                y += Fonts.UiSemibold.Height + Dpi.S(4);
            }
            Draw.Text(g, body, Fonts.Ui, new Rectangle(Dpi.S(20), y, tw, Draw.WrapHeight(body, Fonts.Ui, tw) + 2), theme.Text2, Draw.Wrap);
        }
    }

    // A row of buttons that wraps, as a card section, for "Quick actions".
    public sealed class ActionCard : FluentControl, IMeasured
    {
        readonly string title;
        readonly List<FlatButton> buttons = new List<FlatButton>();

        public ActionCard(string title)
        {
            this.title = title;
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
        }

        public FlatButton Add(FlatButton b)
        {
            buttons.Add(b);
            Controls.Add(b);
            return b;
        }

        public List<FlatButton> Buttons { get { return buttons; } }

        int Flow(int width, bool place)
        {
            int gap = Dpi.S(8), x = Dpi.S(20), y = Dpi.S(14) + Fonts.UiSemibold.Height + Dpi.S(10), rowH = 0;
            int right = width - Dpi.S(20);
            foreach (FlatButton b in buttons)
            {
                if (!b.Visible) continue;
                if (x > Dpi.S(20) && x + b.Width > right) { x = Dpi.S(20); y += rowH + gap; rowH = 0; }
                if (place) b.Location = new Point(x, y);
                x += b.Width + gap;
                rowH = Math.Max(rowH, b.Height);
            }
            return y + rowH + Dpi.S(16);
        }

        public int Measure(int width) { return Flow(width, false); }

        public override void ApplyTheme(Theme t)
        {
            base.ApplyTheme(t);
            foreach (FlatButton b in buttons) b.ApplyTheme(t);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            Flow(Width, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Surface);
            Draw.Card(g, ClientRectangle, theme);
            Draw.Text(g, title, Fonts.UiSemibold, new Rectangle(Dpi.S(20), Dpi.S(14), Width - Dpi.S(40), Fonts.UiSemibold.Height + 2), theme.Text, Draw.Line);
        }
    }
}
