namespace PatchVice
{
    using System;
    using System.Drawing;
    using System.Windows.Forms;

    // The theme choice in Settings: one tile per theme, each with a small sample of its colours, four to a row.
    public sealed class ThemePicker : FlatControl, IFitWidth
    {
        int PerRow = 4;
        readonly string[] names;
        readonly Theme[] samples;
        int sel, hotIdx = -1;
        public event EventHandler Changed;

        public ThemePicker(string[] names)
        {
            this.names = names;
            samples = new Theme[names.Length];
            for (int i = 0; i < names.Length; i++) samples[i] = Palettes.Find(names[i]) != null ? Theme.Named(names[i]) : null;
            TabStop = true;
            Cursor = Cursors.Hand;
            int rows = (names.Length + PerRow - 1) / PerRow;
            Width = Dpi.S(6) + PerRow * TileW();
            Height = Dpi.S(6) + rows * TileH();
        }

        // Fewer tiles per row when the room is short, so the picker never runs past its card.
        public void FitWidth(int avail)
        {
            int per = Math.Max(2, Math.Min(4, (avail - Dpi.S(6)) / TileW()));
            if (per == PerRow && Height > 0) return;
            PerRow = per;
            int rows = (names.Length + PerRow - 1) / PerRow;
            Width = Dpi.S(6) + PerRow * TileW();
            Height = Dpi.S(6) + rows * TileH();
            Invalidate();
        }

        static int TileW() { return Dpi.S(108); }
        static int TileH() { return Dpi.S(34); }

        public string SelectedName
        {
            get { return names[sel]; }
            set
            {
                int i = Array.FindIndex(names, delegate(string n) { return string.Equals(n, value, StringComparison.OrdinalIgnoreCase); });
                Selected = i < 0 ? 0 : i;
            }
        }

        public int Selected
        {
            get { return sel; }
            set
            {
                if (value < 0 || value >= names.Length || value == sel) return;
                sel = value;
                Invalidate();
                if (Changed != null) Changed(this, EventArgs.Empty);
            }
        }

        Rectangle TileRect(int i)
        {
            return new Rectangle(Dpi.S(3) + (i % PerRow) * TileW(), Dpi.S(3) + (i / PerRow) * TileH(), TileW(), TileH());
        }

        int IndexAt(Point p)
        {
            for (int i = 0; i < names.Length; i++) if (TileRect(i).Contains(p)) return i;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int i = IndexAt(e.Location);
            if (i != hotIdx) { hotIdx = i; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hotIdx = -1;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            int i = IndexAt(e.Location);
            if (i >= 0 && e.Button == MouseButtons.Left) Selected = i;
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys k = keyData & Keys.KeyCode;
            return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            int to = sel;
            if (e.KeyCode == Keys.Left) to = sel - 1;
            else if (e.KeyCode == Keys.Right) to = sel + 1;
            else if (e.KeyCode == Keys.Up) to = sel - PerRow;
            else if (e.KeyCode == Keys.Down) to = sel + PerRow;
            if (to != sel)
            {
                Selected = Math.Max(0, Math.Min(names.Length - 1, to));
                e.Handled = true;
            }
            base.OnKeyDown(e);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : T.Card);
            RectangleF outer = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Draw.Fill(g, outer, Dpi.F(5), T.Field);
            Draw.Stroke(g, new RectangleF(0, 0, Width, Height), Dpi.F(5), T.FieldStroke, 1f);
            for (int i = 0; i < names.Length; i++)
            {
                Rectangle r = TileRect(i);
                RectangleF rf = new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2);
                if (i == sel)
                {
                    Draw.Fill(g, rf, Dpi.F(4), Theme.Mix(T.Field, T.Accent, T.IsDark ? 0.22f : 0.13f));
                    Draw.Stroke(g, rf, Dpi.F(4), T.Accent, 1f);
                }
                else if (i == hotIdx) Draw.Fill(g, rf, Dpi.F(4), Theme.Over(T.Field, T.Hover));
                int s = Dpi.S(18);
                Rectangle sw = new Rectangle(r.X + Dpi.S(8), r.Y + (r.Height - s) / 2, s, s);
                Sample(g, sw, samples[i]);
                Rectangle tr = new Rectangle(sw.Right + Dpi.S(8), r.Y, r.Right - sw.Right - Dpi.S(12), r.Height);
                Draw.Text(g, names[i], i == sel ? Fonts.UiSemibold : Fonts.Ui, tr, i == sel ? T.Accent : T.Text, Draw.Line);
            }
            if (Focused && ShowFocusCues) Draw.Stroke(g, new RectangleF(0, 0, Width, Height), Dpi.F(5), T.Text, 2f);
        }

        // The theme's card with a bar in its accent and a dot in its done colour. System shows Light and Dark side by side.
        void Sample(Graphics g, Rectangle r, Theme t)
        {
            if (t == null)
            {
                Theme l = Theme.Light(), d = Theme.Dark();
                using (SolidBrush b = new SolidBrush(l.Card)) g.FillRectangle(b, r.X, r.Y, r.Width / 2, r.Height);
                using (SolidBrush b = new SolidBrush(d.Card)) g.FillRectangle(b, r.X + r.Width / 2, r.Y, r.Width - r.Width / 2, r.Height);
                using (Pen p = new Pen(T.FieldStroke)) g.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);
                return;
            }
            using (SolidBrush b = new SolidBrush(t.Bg)) g.FillRectangle(b, r);
            using (SolidBrush b = new SolidBrush(t.Accent)) g.FillRectangle(b, r.X + Dpi.S(3), r.Y + Dpi.S(4), r.Width - Dpi.S(6), Dpi.S(3));
            using (SolidBrush b = new SolidBrush(t.Text2)) g.FillRectangle(b, r.X + Dpi.S(3), r.Y + Dpi.S(9), r.Width - Dpi.S(9), Dpi.S(2));
            using (SolidBrush b = new SolidBrush(t.OkFg)) g.FillRectangle(b, r.X + Dpi.S(3), r.Bottom - Dpi.S(6), Dpi.S(4), Dpi.S(3));
            using (SolidBrush b = new SolidBrush(t.ErrFg)) g.FillRectangle(b, r.X + Dpi.S(9), r.Bottom - Dpi.S(6), Dpi.S(4), Dpi.S(3));
            using (Pen p = new Pen(T.FieldStroke)) g.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);
        }
    }
}
