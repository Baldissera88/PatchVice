namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Windows.Forms;

    // A rounded card on the page: an optional title and the content under it. The standard controls inside get the colours of the card.
    public sealed class Card : TableLayoutPanel, IThemed
    {
        Theme theme = Theme.Light();
        readonly Label title;

        public Card(string heading, Control content)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            ColumnCount = 1;
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Dock = DockStyle.Top;
            Margin = new Padding(0);
            Padding = new Padding(Dpi.S(16), Dpi.S(10), Dpi.S(16), Dpi.S(12));
            int row = 0;
            if (!string.IsNullOrEmpty(heading))
            {
                title = new Label();
                title.Text = heading;
                title.Font = Fonts.UiSemibold;
                title.AutoSize = true;
                title.Margin = new Padding(0, Dpi.S(2), 0, Dpi.S(4));
                RowStyles.Add(new RowStyle(SizeType.AutoSize));
                Controls.Add(title, 0, row++);
            }
            content.Dock = DockStyle.Fill;
            content.Margin = new Padding(0);
            RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(content, 0, row);
        }

        public void ApplyTheme(Theme t)
        {
            theme = t;
            BackColor = t.Card;
            Retag(this);
            UiStyle.Apply(this, t);
            Invalidate();
        }

        // Layout panels in a card take the colour of the card, not of the page.
        static void Retag(Control c)
        {
            foreach (Control k in c.Controls)
            {
                if ((k is Panel || k is TableLayoutPanel || k is FlowLayoutPanel) && !(k is Card) && k.Tag == null && !(k is IThemed)) k.Tag = "card";
                Retag(k);
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : theme.Bg);
            RectangleF r = new RectangleF(0, 0, Width - 1, Height - 1);
            Draw.Fill(g, r, Dpi.F(7), theme.Card);
            Draw.Stroke(g, r, Dpi.F(7), theme.Divider, 1f);
        }
    }

    // A card that fills the space it is given, for a list or a grid.
    public sealed class PanelCard : Panel, IThemed
    {
        Theme theme = Theme.Light();

        public PanelCard(Control content)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Dock = DockStyle.Fill;
            Padding = new Padding(Dpi.S(6));
            content.Dock = DockStyle.Fill;
            Controls.Add(content);
        }

        public void ApplyTheme(Theme t)
        {
            theme = t;
            BackColor = t.Card;
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : theme.Bg);
            RectangleF r = new RectangleF(0, 0, Width - 1, Height - 1);
            Draw.Fill(g, r, Dpi.F(7), theme.Card);
            Draw.Stroke(g, r, Dpi.F(7), theme.Divider, 1f);
        }
    }

    // Cards one under the other, each as wide as the page.
    public sealed class PageStack : TableLayoutPanel
    {
        int row;

        public PageStack()
        {
            ColumnCount = 1;
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Dock = DockStyle.Top;
            Margin = new Padding(0);
        }

        public T Add<T>(T c) where T : Control
        {
            RowStyles.Add(new RowStyle(SizeType.AutoSize));
            c.Dock = DockStyle.Fill;
            c.Margin = new Padding(0, 0, 0, Dpi.S(12));
            Controls.Add(c, 0, row++);
            return c;
        }
    }

    // Places its children left to right and wraps them, and sets its own height to fit.
    public sealed class WrapRow : Panel
    {
        public WrapRow()
        {
            Margin = new Padding(0);
            Height = Dpi.S(36);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int gap = Dpi.S(8), x = 0, y = 0, rowH = 0;
            int w = Math.Max(Width, Dpi.S(200));
            foreach (Control c in Controls)
            {
                if (!c.Visible) continue;
                if (x > 0 && x + c.Width > w) { x = 0; y += rowH + Dpi.S(6); rowH = 0; }
                c.Location = new Point(x, y);
                x += c.Width + gap;
                rowH = Math.Max(rowH, c.Height);
            }
            int h = y + rowH + Dpi.S(2);
            if (h != Height) Height = h;
        }
    }

    // Small builders for the parts the classic pages share.
    public static class Parts
    {
        // A field grid with a label column of the same width on every card.
        public static FieldGrid Grid()
        {
            FieldGrid g = new FieldGrid();
            g.ColumnStyles[0] = new ColumnStyle(SizeType.Absolute, Dpi.S(150));
            return g;
        }

        public static FlatButton Head(string text, Glyph glyph, Action click)
        {
            FlatButton b = new FlatButton(text, glyph);
            b.Primary = true;
            if (click != null) b.Click += delegate { click(); };
            return b;
        }

        public static FlatButton Side(string text, Glyph glyph, Action click)
        {
            FlatButton b = new FlatButton(text, glyph);
            b.Outline = true;
            if (click != null) b.Click += delegate { click(); };
            return b;
        }

        // Action buttons that wrap to the next line when the page is narrow.
        public static Control Wrap(params Control[] controls)
        {
            WrapRow f = new WrapRow();
            f.Dock = DockStyle.Fill;
            foreach (Control c in controls) f.Controls.Add(c);
            return f;
        }

        // A card with a grid and, under it, buttons.
        public static Card CardOf(string title, params Control[] stacked)
        {
            TableLayoutPanel t = new TableLayoutPanel();
            t.ColumnCount = 1;
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            t.AutoSize = true;
            t.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            t.Margin = new Padding(0);
            foreach (Control c in stacked)
            {
                t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                c.Dock = DockStyle.Fill;
                t.Controls.Add(c);
            }
            return new Card(title, t);
        }

        // UiStyle gives a grid a new default cell style without a font. Set it again after the theme is applied.
        public static void FixGrid(DataGridView g)
        {
            if (g.DefaultCellStyle.Font == null) g.DefaultCellStyle.Font = Fonts.Ui;
            if (g.AlternatingRowsDefaultCellStyle.Font == null) g.AlternatingRowsDefaultCellStyle.Font = Fonts.Ui;
        }

        // A details list that draws itself in the colours of the theme, with the selected row in the soft accent colour.
        public static void ThemedList(ListView lv, Func<Theme> theme)
        {
            lv.Tag = "themed";
            ListKit.Attach(lv);
        }

        // The page text of a path for logs and notes.
        public static string Name(string path)
        {
            try { return System.IO.Path.GetFileName(path); }
            catch (Exception) { return path; }
        }

        public static string Clean(string s)
        {
            return (s ?? "").Trim().Trim('"');
        }
    }
}
