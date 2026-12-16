namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Windows.Forms;

    // The cards of the Smart updates page.

    public enum SmartLineStyle { Normal, Strong, Muted }

    public sealed class SmartLine
    {
        public string Text;
        public SmartLineStyle Style;

        public SmartLine(string text, SmartLineStyle style)
        {
            Text = text;
            Style = style;
        }
    }

    // A card with a title, an optional chip, some lines of text and buttons.
    public sealed class SmartInfoCard : FluentControl, IMeasured
    {
        public string Title = "";
        public string Chip;
        public int ChipTone = Chips.Accent;
        readonly List<SmartLine> lines = new List<SmartLine>();
        readonly List<FlatButton> buttons = new List<FlatButton>();

        public SmartInfoCard(string title)
        {
            Title = title;
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
            AccessibleRole = AccessibleRole.Grouping;
            AccessibleName = title;
        }

        public List<SmartLine> Lines { get { return lines; } }
        public List<FlatButton> Buttons { get { return buttons; } }

        public void SetLines(params SmartLine[] l)
        {
            lines.Clear();
            lines.AddRange(l);
            AccessibleDescription = Describe();
            Invalidate();
            if (Parent != null) Parent.PerformLayout();
        }

        public string Describe()
        {
            List<string> t = new List<string>();
            if (Chip != null) t.Add(Chip);
            foreach (SmartLine l in lines) t.Add(l.Text);
            return string.Join(" ", t.ToArray());
        }

        public FlatButton AddButton(FlatButton b)
        {
            buttons.Add(b);
            Controls.Add(b);
            return b;
        }

        int Pad { get { return Dpi.S(20); } }

        static Font FontOf(SmartLine l)
        {
            return l.Style == SmartLineStyle.Strong ? Fonts.UiSemibold : l.Style == SmartLineStyle.Muted ? Fonts.Small : Fonts.Ui;
        }

        int Flow(int width, bool place)
        {
            int tw = width - 2 * Pad;
            int y = Dpi.S(14) + Fonts.UiSemibold.Height + Dpi.S(8);
            foreach (SmartLine l in lines)
            {
                if (string.IsNullOrEmpty(l.Text)) continue;
                y += Draw.WrapHeight(l.Text, FontOf(l), tw) + Dpi.S(4);
            }
            bool any = false;
            int x = Pad, rowH = 0, gap = Dpi.S(8);
            y += Dpi.S(4);
            foreach (FlatButton b in buttons)
            {
                if (!b.Visible) continue;
                any = true;
                if (x > Pad && x + b.Width > width - Pad) { x = Pad; y += rowH + gap; rowH = 0; }
                if (place) b.Location = new Point(x, y);
                x += b.Width + gap;
                rowH = Math.Max(rowH, b.Height);
            }
            return any ? y + rowH + Dpi.S(16) : y + Dpi.S(8);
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
            int th = Fonts.UiSemibold.Height;
            int tw = Draw.Measure(Title, Fonts.UiSemibold).Width + 2;
            Draw.Text(g, Title, Fonts.UiSemibold, new Rectangle(Pad, Dpi.S(14), Math.Min(tw, Width - 2 * Pad), th + 2), theme.Text, Draw.Line);
            if (Chip != null && Pad + tw + Dpi.S(10) + Chips.Width(Chip) < Width - Pad)
                Chips.Paint(g, theme, Chip, ChipTone, Pad + tw + Dpi.S(10), Dpi.S(14) + (th - Chips.Height) / 2);
            int y = Dpi.S(14) + th + Dpi.S(8);
            int w = Width - 2 * Pad;
            foreach (SmartLine l in lines)
            {
                if (string.IsNullOrEmpty(l.Text)) continue;
                Font f = FontOf(l);
                int h = Draw.WrapHeight(l.Text, f, w);
                Draw.Text(g, l.Text, f, new Rectangle(Pad, y, w, h + 2), l.Style == SmartLineStyle.Muted ? theme.Text2 : theme.Text, Draw.Wrap);
                y += h + Dpi.S(4);
            }
        }
    }

    public sealed class SmartRow
    {
        // A heading row (a group): its chip is the label.
        public bool Header;
        public string Primary, Secondary, Right, Chip;
        public int ChipTone = Chips.Neutral;
    }

    // A card with a title and rows: what waits, what was installed, what the health check found.
    public sealed class SmartListCard : FluentControl, IMeasured
    {
        public string Title = "";
        public string Empty = "";
        readonly List<SmartRow> rows = new List<SmartRow>();
        readonly List<FlatButton> buttons = new List<FlatButton>();

        public SmartListCard(string title)
        {
            Title = title;
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
            AccessibleRole = AccessibleRole.List;
            AccessibleName = title;
        }

        public List<SmartRow> Rows { get { return rows; } }
        public List<FlatButton> Buttons { get { return buttons; } }

        // A button along the bottom edge of the card.
        public FlatButton AddButton(FlatButton b)
        {
            buttons.Add(b);
            Controls.Add(b);
            return b;
        }

        int ButtonRoom()
        {
            int h = 0;
            foreach (FlatButton b in buttons) if (b.Visible) h = Math.Max(h, b.Height);
            return h == 0 ? 0 : h + Dpi.S(14);
        }

        public override void ApplyTheme(Theme t)
        {
            base.ApplyTheme(t);
            foreach (FlatButton b in buttons) b.ApplyTheme(t);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int x = Pad, bottom = Height - Dpi.S(14);
            foreach (FlatButton b in buttons)
            {
                if (!b.Visible) continue;
                b.Location = new Point(x, bottom - b.Height);
                x += b.Width + Dpi.S(8);
            }
        }

        public void SetRows(List<SmartRow> r)
        {
            rows.Clear();
            if (r != null) rows.AddRange(r);
            List<string> t = new List<string>();
            foreach (SmartRow x in rows) t.Add(((x.Primary ?? "") + " " + (x.Chip ?? "") + " " + (x.Secondary ?? "")).Trim());
            AccessibleDescription = rows.Count == 0 ? Empty : string.Join(". ", t.ToArray());
            Invalidate();
            if (Parent != null) Parent.PerformLayout();
        }

        int Pad { get { return Dpi.S(20); } }

        int RightWidth(SmartRow r)
        {
            return string.IsNullOrEmpty(r.Right) ? 0 : Draw.Measure(r.Right, Fonts.Small).Width + Dpi.S(12);
        }

        int ChipRoom(SmartRow r)
        {
            return r.Header || string.IsNullOrEmpty(r.Chip) ? 0 : Chips.Width(r.Chip) + Dpi.S(8);
        }

        int RowHeight(SmartRow r, int width)
        {
            if (r.Header) return Dpi.S(8) + Chips.Height + Dpi.S(6);
            int tw = width - 2 * Pad;
            int h = Dpi.S(8) + Fonts.Ui.Height;
            if (!string.IsNullOrEmpty(r.Secondary)) h += Dpi.S(2) + Draw.WrapHeight(r.Secondary, Fonts.Small, tw);
            return h + Dpi.S(8);
        }

        int TopY { get { return Dpi.S(14) + Fonts.UiSemibold.Height + Dpi.S(6); } }

        public int Measure(int width)
        {
            int y = TopY;
            if (rows.Count == 0) return y + Math.Max(Fonts.Ui.Height, Draw.WrapHeight(Empty, Fonts.Ui, width - 2 * Pad)) + Dpi.S(16) + ButtonRoom();
            foreach (SmartRow r in rows) y += RowHeight(r, width);
            return y + Dpi.S(10) + ButtonRoom();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Surface);
            Draw.Card(g, ClientRectangle, theme);
            Draw.Text(g, Title, Fonts.UiSemibold, new Rectangle(Pad, Dpi.S(14), Width - 2 * Pad, Fonts.UiSemibold.Height + 2), theme.Text, Draw.Line);
            int y = TopY;
            if (rows.Count == 0)
            {
                int eh = Draw.WrapHeight(Empty, Fonts.Ui, Width - 2 * Pad);
                Draw.Text(g, Empty, Fonts.Ui, new Rectangle(Pad, y, Width - 2 * Pad, eh + 2), theme.Text2, Draw.Wrap);
                return;
            }
            bool first = true;
            foreach (SmartRow r in rows)
            {
                int h = RowHeight(r, Width);
                if (r.Header)
                {
                    if (!first) using (Pen p = new Pen(theme.Divider)) g.DrawLine(p, Pad, y, Width - Pad, y);
                    Chips.Paint(g, theme, r.Chip ?? "", r.ChipTone, Pad, y + Dpi.S(8));
                    if (!string.IsNullOrEmpty(r.Primary))
                        Draw.Text(g, r.Primary, Fonts.Small, new Rectangle(Pad + Chips.Width(r.Chip ?? "") + Dpi.S(8), y + Dpi.S(8), Width - 2 * Pad, Chips.Height), theme.Text2, Draw.Line);
                }
                else
                {
                    int rw = RightWidth(r);
                    int cw = ChipRoom(r);
                    int pw = Math.Max(Dpi.S(60), Width - 2 * Pad - rw - cw);
                    Rectangle pr = new Rectangle(Pad, y + Dpi.S(8), pw, Fonts.Ui.Height);
                    Draw.Text(g, r.Primary, Fonts.Ui, pr, theme.Text, Draw.Line);
                    int used = Math.Min(pw, Draw.Measure(r.Primary ?? "", Fonts.Ui).Width);
                    if (cw > 0) Chips.Paint(g, theme, r.Chip, r.ChipTone, Pad + used + Dpi.S(8), y + Dpi.S(8) + (Fonts.Ui.Height - Chips.Height) / 2);
                    if (rw > 0) Draw.Text(g, r.Right, Fonts.Small, new Rectangle(Width - Pad - rw, y + Dpi.S(8), rw, Fonts.Ui.Height), theme.Text2, Draw.Line | TextFormatFlags.Right);
                    if (!string.IsNullOrEmpty(r.Secondary))
                    {
                        int sh = Draw.WrapHeight(r.Secondary, Fonts.Small, Width - 2 * Pad);
                        Draw.Text(g, r.Secondary, Fonts.Small, new Rectangle(Pad, y + Dpi.S(8) + Fonts.Ui.Height + Dpi.S(2), Width - 2 * Pad, sh + 2), theme.Text2, Draw.Wrap);
                    }
                }
                first = false;
                y += h;
            }
        }
    }

    // The card of a notice on a made-up desktop, for screenshots of the notice.
    public sealed class SmartNoticePreview : FluentControl, IMeasured
    {
        public readonly SmartNoticeView View = new SmartNoticeView();

        public SmartNoticePreview()
        {
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
            Controls.Add(View);
        }

        public int Measure(int width) { return Math.Max(Dpi.S(360), View.Measure(Math.Min(SmartNoticeHost.CardWidth, width - Dpi.S(32))) + Dpi.S(120)); }

        public override void ApplyTheme(Theme t)
        {
            base.ApplyTheme(t);
            View.ApplyTheme(t);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int w = Math.Min(SmartNoticeHost.CardWidth, Width - Dpi.S(32));
            int h = View.Measure(w);
            View.SetBounds(Width - w - Dpi.S(16), Height - h - Dpi.S(56), w, h);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Surface);
            RectangleF r = new RectangleF(0, 0, Width, Height);
            Draw.Fill(g, r, Dpi.F(6), theme.CardAlt);
            Draw.Stroke(g, r, Dpi.F(6), theme.Divider, 1f);
            // A taskbar with the tray at the right.
            int bar = Dpi.S(40);
            using (SolidBrush b = new SolidBrush(Theme.Mix(theme.CardAlt, theme.Text, 0.12f))) g.FillRectangle(b, 1, Height - bar - 1, Width - 2, bar);
            Draw.AppMark(g, new RectangleF(Width - Dpi.S(150), Height - bar + Dpi.S(8), Dpi.S(24), Dpi.S(24)), theme);
            Draw.Text(g, "14:05", Fonts.Small, new Rectangle(Width - Dpi.S(70), Height - bar - 1, Dpi.S(56), bar), theme.Text, Draw.Line | TextFormatFlags.Right);
        }
    }
}
