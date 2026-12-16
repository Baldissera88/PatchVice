namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.IO;
    using System.Windows.Forms;

    public class FluentControl : Control, IThemed
    {
        protected Theme theme = Theme.Light();
        protected bool hot, pressed;

        public FluentControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        public Theme Theme
        {
            get { return theme; }
        }

        public virtual void ApplyTheme(Theme t)
        {
            theme = t;
            Invalidate();
        }

        protected Color Surface
        {
            get { return Parent != null ? Parent.BackColor : theme.Bg; }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hot = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hot = false;
            pressed = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { pressed = true; Invalidate(); }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            pressed = false;
            Invalidate();
            base.OnMouseUp(e);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            Invalidate();
            base.OnEnabledChanged(e);
        }
    }

    public enum ButtonKind
    {
        Standard, Accent, Subtle
    }

    public class FluentButton : FluentControl
    {
        public ButtonKind Kind;
        public Glyph Glyph;
        public Glyph Trailing;
        public bool Toggle;
        public bool CanCompact;
        // A count after the text, such as the number of rows a highlight matches.
        public string Count = "";
        public string Tip = "";
        public Color GlyphColor = Color.Empty;
        bool isChecked, compact;
        float pulse;
        Timer pulseTimer;

        public event EventHandler CheckedChanged;

        public FluentButton(ButtonKind kind, Glyph glyph, string text)
        {
            Kind = kind;
            Glyph = glyph;
            Font = Fonts.Ui;
            Text = text;
            TabStop = true;
            Height = Dpi.S(32);
            Width = GetPreferredSize(Size.Empty).Width;
        }

        public bool Checked
        {
            get { return isChecked; }
            set
            {
                if (isChecked == value) return;
                isChecked = value;
                Invalidate();
                if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
            }
        }

        public bool Compact
        {
            get { return compact; }
            set
            {
                if (compact == value) return;
                compact = value;
                Invalidate();
            }
        }

        public void Pulse()
        {
            pulse = 1f;
            if (pulseTimer == null)
            {
                pulseTimer = new Timer();
                pulseTimer.Interval = 40;
                pulseTimer.Tick += delegate
                {
                    pulse -= 0.06f;
                    if (pulse <= 0) { pulse = 0; pulseTimer.Stop(); }
                    Invalidate();
                };
            }
            pulseTimer.Start();
            Invalidate();
        }

        bool IconOnly
        {
            get { return Glyph != Glyph.None && (compact || string.IsNullOrEmpty(Text)); }
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            int h = Height > 0 ? Height : Dpi.S(32);
            if (IconOnly) return new Size(h + (Trailing != Glyph.None ? Dpi.S(14) : 0), h);
            int w = Dpi.S(12);
            if (Glyph != Glyph.None) w += Dpi.S(16) + Dpi.S(8);
            w += Draw.Measure(Text, Font).Width;
            if (Count.Length > 0) w += Dpi.S(6) + Draw.Measure(Count, theme.Num(Fonts.UiSemibold)).Width;
            if (Trailing != Glyph.None) w += Dpi.S(6) + Dpi.S(14);
            w += Dpi.S(12);
            return new Size(w, h);
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            if (Parent != null) Parent.PerformLayout();
            Invalidate();
        }

        protected override void OnClick(EventArgs e)
        {
            if (Toggle) Checked = !Checked;
            base.OnClick(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                OnClick(EventArgs.Empty);
            }
            base.OnKeyDown(e);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            Invalidate();
            base.OnGotFocus(e);
        }

        protected override void OnLostFocus(EventArgs e)
        {
            Invalidate();
            base.OnLostFocus(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Color surface = Surface;
            g.Clear(surface);
            RectangleF r = new RectangleF(0, 0, Width, Height);
            float rad = Dpi.F(5);
            bool en = Enabled;
            Color fill = Color.Empty, stroke = Color.Empty, fg = theme.Text, glyphC = theme.Text2;
            switch (Kind)
            {
                case ButtonKind.Accent:
                    fill = !en ? Theme.Mix(surface, theme.Text3, 0.35f) : pressed ? Theme.Mix(theme.Accent, surface, 0.2f) : hot ? theme.AccentHover : theme.Accent;
                    fg = glyphC = en ? theme.OnAccent : theme.Card;
                    break;
                case ButtonKind.Standard:
                    fill = pressed ? Theme.Over(surface, theme.Pressed) : hot ? Theme.Over(surface, theme.Hover) : Color.Empty;
                    stroke = hot && en ? theme.Text3 : theme.Divider;
                    if (isChecked)
                    {
                        fill = theme.AccentSoft;
                        stroke = theme.Accent;
                        fg = glyphC = theme.Accent;
                    }
                    break;
                case ButtonKind.Subtle:
                    fill = pressed ? Theme.Over(surface, theme.Pressed) : hot ? Theme.Over(surface, theme.Hover) : Color.Empty;
                    if (isChecked)
                    {
                        fill = Theme.Mix(surface, theme.Accent, (theme.IsDark ? 0.2f : 0.13f) + (hot ? 0.04f : 0f));
                        fg = glyphC = theme.Accent;
                    }
                    break;
            }
            if (!en)
            {
                fg = theme.Text3;
                if (Kind != ButtonKind.Accent) glyphC = theme.Text3;
            }
            if (GlyphColor != Color.Empty && en && !isChecked) glyphC = GlyphColor;
            if (pulse > 0) fill = Theme.Mix(fill.IsEmpty ? surface : fill, theme.OkFg, pulse * 0.25f);
            if (!fill.IsEmpty) Draw.Fill(g, r, rad, fill);
            if (!stroke.IsEmpty) Draw.Stroke(g, r, rad, stroke, 1f);

            int x;
            int gs = Dpi.S(16);
            if (IconOnly)
            {
                int iconArea = Height;
                Draw.Icon(g, Glyph, new RectangleF((iconArea - gs) / 2f, (Height - gs) / 2f, gs, gs), glyphC);
                if (Trailing != Glyph.None) Draw.Icon(g, Trailing, new RectangleF(iconArea - Dpi.S(4), (Height - Dpi.S(12)) / 2f, Dpi.S(12), Dpi.S(12)), theme.Text2);
            }
            else
            {
                x = Dpi.S(12);
                if (Glyph != Glyph.None)
                {
                    Draw.Icon(g, Glyph, new RectangleF(x, (Height - gs) / 2f, gs, gs), glyphC);
                    x += gs + Dpi.S(8);
                }
                int right = Width - Dpi.S(12) - (Trailing != Glyph.None ? Dpi.S(20) : 0);
                if (!string.IsNullOrEmpty(Text))
                {
                    int tw = Draw.Measure(Text, Font).Width;
                    Draw.Text(g, Text, Font, new Rectangle(x, 0, Math.Max(0, Math.Min(tw + 2, right - x)), Height), fg, Draw.Line);
                    x += tw + Dpi.S(6);
                }
                if (Count.Length > 0)
                {
                    Draw.Text(g, Count, theme.Num(Fonts.UiSemibold), new Rectangle(x, 0, Math.Max(0, right - x + Dpi.S(4)), Height), fg, Draw.Line);
                }
                if (Trailing != Glyph.None)
                {
                    int ts = Dpi.S(14);
                    Draw.Icon(g, Trailing, new RectangleF(Width - Dpi.S(10) - ts, (Height - ts) / 2f, ts, ts), Kind == ButtonKind.Accent ? fg : theme.Text2);
                }
            }
            if (Toggle && isChecked && Glyph == Glyph.Live)
            {
                float d = Dpi.F(6);
                float cx = IconOnly ? (Height + gs) / 2f - d / 2f : Dpi.S(12) + gs - d / 2f;
                SmoothingMode old = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (SolidBrush b = new SolidBrush(theme.OkFg)) g.FillEllipse(b, cx, (Height - gs) / 2f - d / 3f, d, d);
                g.SmoothingMode = old;
            }
            if (Focused && ShowFocusCues)
                Draw.Stroke(g, r, rad, theme.Text, Dpi.F(2));
        }
    }

    public sealed class BarSep : FluentControl
    {
        public BarSep()
        {
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
            Size = new Size(Dpi.S(13), Dpi.S(20));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Surface);
            using (Pen p = new Pen(theme.Divider)) e.Graphics.DrawLine(p, Width / 2, 0, Width / 2, Height);
        }
    }

    public sealed class HLine : FluentControl
    {
        public HLine()
        {
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
            Height = Dpi.S(17);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Surface);
            using (Pen p = new Pen(theme.Divider)) e.Graphics.DrawLine(p, 0, Height / 2, Width, Height / 2);
        }
    }

    public sealed class FluentTextBox : FluentControl
    {
        public readonly TextBox Box;
        public Glyph Glyph;
        string badge = "";
        bool invalid, clearHot;
        readonly string cue;

        public FluentTextBox(Glyph glyph, string cue)
        {
            Glyph = glyph;
            this.cue = cue;
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
            Cursor = Cursors.IBeam;
            Box = new TextBox();
            Box.BorderStyle = BorderStyle.None;
            Box.Font = Fonts.Ui;
            Controls.Add(Box);
            Height = Dpi.S(32);
            Box.GotFocus += delegate { UpdateColors(); Invalidate(); };
            Box.LostFocus += delegate { UpdateColors(); Invalidate(); };
            Box.MouseEnter += delegate { hot = true; UpdateColors(); Invalidate(); };
            Box.MouseLeave += delegate { hot = ClientRectangle.Contains(PointToClient(MousePosition)); UpdateColors(); Invalidate(); };
            Box.TextChanged += delegate (object s, EventArgs e) { LayoutBox(); Invalidate(); OnTextChanged(e); };
            Box.HandleCreated += delegate { NativeMethods.Cue(Box, this.cue); };
            UpdateColors();
        }

        public override string Text
        {
            get { return Box == null ? "" : Box.Text; }
            set { if (Box != null) Box.Text = value; }
        }

        public string Badge
        {
            get { return badge; }
            set
            {
                value = value ?? "";
                if (badge == value) return;
                badge = value;
                LayoutBox();
                Invalidate();
            }
        }

        public bool Invalid
        {
            get { return invalid; }
            set
            {
                if (invalid == value) return;
                invalid = value;
                Invalidate();
            }
        }

        public override void ApplyTheme(Theme t)
        {
            theme = t;
            UpdateColors();
            Invalidate();
        }

        Color FillColor()
        {
            if (Box != null && Box.Focused) return theme.FieldFocus;
            return hot ? Theme.Over(theme.Field, theme.Hover) : theme.Field;
        }

        void UpdateColors()
        {
            Color f = FillColor();
            if (Box.BackColor != f) Box.BackColor = f;
            if (Box.ForeColor != theme.Text) Box.ForeColor = theme.Text;
        }

        Rectangle ClearRect()
        {
            int s = Dpi.S(24);
            return new Rectangle(Width - Dpi.S(4) - s, (Height - s) / 2, s, s);
        }

        void LayoutBox()
        {
            if (Box == null) return;
            int left = Glyph != Glyph.None ? Dpi.S(36) : Dpi.S(11);
            int right = Dpi.S(8);
            if (Box.Text.Length > 0) right = Dpi.S(30);
            if (badge.Length > 0) right += Draw.Measure(badge, Fonts.Small).Width + Dpi.S(8);
            int h = Box.PreferredHeight;
            Box.SetBounds(left, (Height - h) / 2 + Dpi.S(1), Math.Max(Dpi.S(20), Width - left - right), h);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            LayoutBox();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutBox();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            UpdateColors();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            clearHot = false;
            UpdateColors();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool h = Box.Text.Length > 0 && ClearRect().Contains(e.Location);
            if (h != clearHot) { clearHot = h; Invalidate(); }
            Cursor = h ? Cursors.Default : Cursors.IBeam;
            base.OnMouseMove(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (Box.Text.Length > 0 && ClearRect().Contains(e.Location)) Box.Text = "";
            Box.Focus();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Surface);
            RectangleF r = new RectangleF(0, 0, Width, Height);
            float rad = Dpi.F(4);
            bool focus = Box.Focused;
            Draw.Fill(g, r, rad, FillColor());
            Draw.Stroke(g, r, rad, invalid ? theme.ErrFg : theme.FieldStroke, 1f);
            using (GraphicsPath clip = Draw.Round(r, rad))
            {
                Region old = g.Clip;
                g.SetClip(clip);
                int th = focus ? Dpi.S(2) : 1;
                using (SolidBrush b = new SolidBrush(invalid ? theme.ErrFg : focus ? theme.Accent : theme.FieldBottom))
                    g.FillRectangle(b, 0, Height - th, Width, th);
                g.Clip = old;
            }
            if (Glyph != Glyph.None)
            {
                int s = Dpi.S(16);
                Draw.Icon(g, Glyph, new RectangleF(Dpi.S(12), (Height - s) / 2f, s, s), focus ? theme.Text2 : theme.Text3);
            }
            int rx = Width - Dpi.S(8);
            if (Box.Text.Length > 0)
            {
                Rectangle cr = ClearRect();
                if (clearHot) Draw.Fill(g, cr, Dpi.F(4), Theme.Over(FillColor(), theme.Hover));
                int s = Dpi.S(12);
                Draw.Icon(g, Glyph.Close, new RectangleF(cr.X + (cr.Width - s) / 2f, cr.Y + (cr.Height - s) / 2f, s, s), theme.Text2);
                rx = cr.X - Dpi.S(2);
            }
            if (badge.Length > 0)
            {
                int bw = Draw.Measure(badge, Fonts.Small).Width;
                Draw.Text(g, badge, Fonts.Small, new Rectangle(rx - bw, 0, bw + 1, Height), invalid ? theme.ErrFg : theme.Text3, Draw.Line);
            }
        }
    }

    public sealed class BarPanel : Panel, IThemed
    {
        public readonly List<Control> LeftItems = new List<Control>();
        public readonly List<Control> RightItems = new List<Control>();
        public Control Flex;
        public int FlexMin, FlexMax;
        public bool OnCard;
        readonly int gap = Dpi.S(4);

        public BarPanel()
        {
            DoubleBuffered = true;
        }

        public void ApplyTheme(Theme t)
        {
            BackColor = OnCard ? t.Card : t.Bg;
        }

        public void AddLeft(params Control[] cs)
        {
            foreach (Control c in cs) { Controls.Add(c); LeftItems.Add(c); }
        }

        public void AddRight(params Control[] cs)
        {
            foreach (Control c in cs) { Controls.Add(c); RightItems.Add(c); }
        }

        int W(Control c)
        {
            if (c == Flex) return FlexMin;
            FluentButton b = c as FluentButton;
            return b != null ? b.GetPreferredSize(Size.Empty).Width : c.Width;
        }

        int Sum(List<Control> list)
        {
            int w = 0;
            foreach (Control c in list) if (c.Visible) w += W(c) + gap;
            return w;
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            int avail = ClientSize.Width - Padding.Horizontal;
            List<FluentButton> compactable = new List<FluentButton>();
            foreach (Control c in Controls)
            {
                FluentButton b = c as FluentButton;
                if (b != null && b.CanCompact) { b.Compact = false; compactable.Add(b); }
            }
            if (Sum(LeftItems) + Sum(RightItems) + Dpi.S(16) > avail)
                foreach (FluentButton b in compactable) b.Compact = true;
            Place();
        }

        void Place()
        {
            int top = Padding.Top, h = ClientSize.Height - Padding.Vertical;
            int rw = Sum(RightItems) - gap;
            int rx = ClientSize.Width - Padding.Right - Math.Max(0, rw);
            int leftFixed = 0;
            foreach (Control c in LeftItems) if (c.Visible && c != Flex) leftFixed += W(c) + gap;
            int x = Padding.Left;
            int flexW = 0;
            if (Flex != null && Flex.Visible) flexW = Math.Max(FlexMin, Math.Min(FlexMax, rx - Dpi.S(16) - x - leftFixed - gap));
            foreach (Control c in LeftItems)
            {
                if (!c.Visible) continue;
                int w = c == Flex ? flexW : W(c);
                c.SetBounds(x, top + (h - c.Height) / 2, w, c.Height);
                x += w + gap;
            }
            foreach (Control c in RightItems)
            {
                if (!c.Visible) continue;
                int w = W(c);
                c.SetBounds(rx, top + (h - c.Height) / 2, w, c.Height);
                rx += w + gap;
            }
        }
    }

    public sealed class CardPanel : Panel, IThemed
    {
        Theme theme = Theme.Light();

        public CardPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        public void ApplyTheme(Theme t)
        {
            theme = t;
            BackColor = t.Card;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : theme.Bg);
            RectangleF r = new RectangleF(0, 0, Width, Height);
            Draw.Fill(g, r, Dpi.F(7), theme.Card);
            Draw.Stroke(g, r, Dpi.F(7), theme.Divider, 1f);
        }
    }

    // Text in the monospace font on a card, read only, for results and reports.
    public sealed class CodePanel : Panel, IThemed
    {
        readonly TextBox box = new TextBox();
        Theme theme = Theme.Light();

        public CodePanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Padding = new Padding(Dpi.S(10));
            box.Multiline = true;
            box.ReadOnly = true;
            box.WordWrap = false;
            box.ScrollBars = ScrollBars.Both;
            box.BorderStyle = BorderStyle.None;
            box.Font = Fonts.Mono;
            box.Dock = DockStyle.Fill;
            Controls.Add(box);
        }

        public TextBox Box { get { return box; } }

        public override string Text
        {
            get { return box.Text; }
            set { box.Text = value ?? ""; }
        }

        public void ApplyTheme(Theme t)
        {
            theme = t;
            BackColor = t.Card;
            box.BackColor = t.Card;
            box.ForeColor = t.Text;
            NativeMethods.ScrollTheme(box, t.IsDark);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : theme.Bg);
            RectangleF r = new RectangleF(0, 0, Width, Height);
            Draw.Fill(g, r, Dpi.F(7), theme.Card);
            Draw.Stroke(g, r, Dpi.F(7), theme.Divider, 1f);
        }
    }

    public sealed class DropOverlay : FluentControl
    {
        public bool TwoZones;
        int hotZone = -1;

        public DropOverlay()
        {
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
            AllowDrop = true;
        }

        public int HotZone
        {
            get { return hotZone; }
            set
            {
                if (hotZone == value) return;
                hotZone = value;
                Invalidate();
            }
        }

        Rectangle[] Zones()
        {
            int pad = Dpi.S(2), gap = Dpi.S(12);
            Rectangle all = new Rectangle(pad, pad, Width - pad * 2, Height - pad * 2);
            if (!TwoZones) return new Rectangle[] { all };
            int w = (all.Width - gap) / 2;
            return new Rectangle[] { new Rectangle(all.X, all.Y, w, all.Height), new Rectangle(all.X + w + gap, all.Y, all.Width - w - gap, all.Height) };
        }

        public int ZoneAt(Point p)
        {
            Rectangle[] z = Zones();
            for (int i = 0; i < z.Length; i++) if (z[i].Contains(p)) return i;
            return TwoZones ? -1 : 0;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(theme.Bg);
            Rectangle[] z = Zones();
            for (int i = 0; i < z.Length; i++)
            {
                bool h = i == hotZone || z.Length == 1;
                Rectangle r = z[i];
                Draw.Fill(g, r, Dpi.F(8), h ? theme.AccentSoft : theme.Card);
                Draw.Stroke(g, r, Dpi.F(8), h ? theme.Accent : theme.Divider, h ? Dpi.F(2) : 1f);
                string title = "Drop to open";
                string sub = "PatchVice picks the page from the file type.";
                int s = Dpi.S(40);
                int cy = r.Y + r.Height / 2;
                Draw.Icon(g, Glyph.Open, new RectangleF(r.X + (r.Width - s) / 2f, cy - s - Dpi.S(14), s, s), h ? theme.Accent : theme.Text2);
                Draw.Text(g, title, Fonts.Title, new Rectangle(r.X, cy - Dpi.S(6), r.Width, Fonts.Title.Height), theme.Text, Draw.Line | TextFormatFlags.HorizontalCenter);
                Draw.Text(g, sub, Fonts.Ui, new Rectangle(r.X + Dpi.S(16), cy - Dpi.S(6) + Fonts.Title.Height + Dpi.S(4), r.Width - Dpi.S(32), Fonts.Ui.Height * 2 + 4), theme.Text2, Draw.Wrap | TextFormatFlags.HorizontalCenter);
            }
        }
    }

    public sealed class MenuRenderer : ToolStripProfessionalRenderer
    {
        public Theme Theme = Theme.Light();

        public MenuRenderer() : base(new ProfessionalColorTable())
        {
            RoundedEdges = false;
        }

        // A bar of buttons on a page, as opposed to a menu or a drop-down list.
        static bool IsBar(ToolStrip s)
        {
            return !(s is ToolStripDropDown);
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(IsBar(e.ToolStrip) ? Theme.Bg : Theme.Card)) e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Enabled || !(e.Item.Selected || e.Item.Pressed)) return;
            Rectangle r = new Rectangle(0, 1, e.Item.Width, e.Item.Height - 2);
            Draw.Fill(e.Graphics, r, Dpi.F(4), Theme.Over(Theme.Bg, e.Item.Pressed ? Theme.Pressed : Theme.Hover));
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (IsBar(e.ToolStrip))
            {
                using (Pen bp = new Pen(Theme.Divider)) e.Graphics.DrawLine(bp, 0, e.ToolStrip.Height - 1, e.ToolStrip.Width, e.ToolStrip.Height - 1);
                return;
            }
            using (Pen p = new Pen(Theme.IsDark ? Theme.Hex(0x454545) : Theme.Hex(0xD6D6D6)))
                e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
        {
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            Rectangle r = new Rectangle(Dpi.S(4), 1, e.Item.Width - Dpi.S(8), e.Item.Height - 2);
            Draw.Fill(e.Graphics, r, Dpi.F(4), Theme.Over(Theme.Card, Theme.Hover));
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            ToolStripMenuItem mi = e.Item as ToolStripMenuItem;
            bool shortcut = mi != null && !string.IsNullOrEmpty(mi.ShortcutKeyDisplayString) && e.Text == mi.ShortcutKeyDisplayString;
            e.TextColor = !e.Item.Enabled ? Theme.Text3 : shortcut ? Theme.Text3 : Theme.Text;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using (Pen p = new Pen(Theme.Divider)) e.Graphics.DrawLine(p, Dpi.S(8), y, e.Item.Width - Dpi.S(8), y);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Rectangle r = e.ImageRectangle;
            int s = Dpi.S(14);
            Draw.Icon(e.Graphics, Glyph.Check, new RectangleF(r.X + (r.Width - s) / 2f, r.Y + (r.Height - s) / 2f, s, s), Theme.Accent);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Theme.Text2;
            base.OnRenderArrow(e);
        }
    }
}
