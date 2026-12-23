namespace PatchVice
{
    using System;
    using System.Drawing;
    using System.Windows.Forms;

    // The row above the list of updates: filter, the show-all tick, Select recommended / none, Install selected and the count.
    public sealed class UpdatesBar : Panel, IMeasured, IThemed
    {
        public readonly FluentTextBox Search = new FluentTextBox(Glyph.Search, "Filter updates (Ctrl+F)");
        public readonly CheckBox ShowAll = new CheckBox();
        public readonly FlatButton Recommended, None, Install;
        // 1.5 (B1): saves the list as CSV; also there when the PC is read only.
        public readonly FlatButton Export;
        public Action OnExport;
        readonly Label summary = new Label();
        bool placing;
        // False: read only, no buttons.
        public bool Editable = true;

        public UpdatesBar(Action recommended, Action none, Action install)
        {
            Height = Dpi.S(90);
            Search.AccessibleName = "Filter updates";
            ShowAll.Text = "Show up to date and not for this PC";
            ShowAll.AutoSize = true;
            ShowAll.AccessibleName = "Show up to date and not for this PC";
            Recommended = LocalUi.Head("Select recommended", Glyph.Check, false, delegate { recommended(); });
            None = LocalUi.Head("Select none", Glyph.Close, false, delegate { none(); });
            Install = LocalUi.Head("Install selected", Glyph.Download, true, delegate { install(); });
            Export = LocalUi.Head("Export CSV", Glyph.Save, false, delegate { if (OnExport != null) OnExport(); }); // 1.5 (B1)
            Export.AccessibleName = "Export the updates to a CSV file";
            summary.AutoSize = false;
            summary.Tag = "muted";
            summary.AccessibleName = "Selection";
            Controls.Add(Search);
            Controls.Add(ShowAll);
            Controls.Add(Recommended);
            Controls.Add(None);
            Controls.Add(Export);
            Controls.Add(Install);
            Controls.Add(summary);
        }

        public string Summary
        {
            get { return summary.Text; }
            set { if (summary.Text != value) { summary.Text = value; summary.AccessibleDescription = value; } }
        }

        int Flow(int width, bool place)
        {
            int gap = Dpi.S(10), y = 0;
            int sw = Math.Min(Dpi.S(300), width);
            if (place) Search.SetBounds(0, y, sw, Search.Height);
            int x = sw + Dpi.S(16);
            Size cs = ShowAll.GetPreferredSize(Size.Empty);
            int rowH = Search.Height;
            if (x + cs.Width > width) { y += rowH + gap; x = 0; }
            if (place) ShowAll.Location = new Point(x, y + (Search.Height - cs.Height) / 2);
            y += rowH + gap;
            x = 0;
            FlatButton[] bs = Editable ? new FlatButton[] { Recommended, None, Export } : new FlatButton[0]; // 1.5 (B1)
            int bh = Recommended.Height;
            if (!Editable)
            {
                int lh0 = Fonts.Ui.Height + Dpi.S(4);
                // 1.5 (B1): the export is offered without the install buttons.
                if (place) Export.Location = new Point(0, y);
                y += Export.Height + gap;
                if (place) summary.SetBounds(0, y, width, lh0);
                return y + lh0;
            }
            foreach (FlatButton b in bs)
            {
                if (x > 0 && x + b.Width > width) { x = 0; y += bh + gap; }
                if (place) b.Location = new Point(x, y);
                x += b.Width + gap;
            }
            // Install goes to the right edge when it fits on the row, else under.
            if (x + Install.Width > width) { x = 0; y += bh + gap; if (place) Install.Location = new Point(0, y); }
            else if (place) Install.Location = new Point(width - Install.Width, y);
            int lh = Fonts.Ui.Height + Dpi.S(4);
            int free = (x + Install.Width <= width ? width - Install.Width - gap : width) - x;
            if (x > 0 && x + Install.Width <= width && free >= Dpi.S(200))
            {
                // the count sits between the buttons and Install
                if (place) summary.SetBounds(x + Dpi.S(6), y + (bh - lh) / 2, free - Dpi.S(6), lh);
                return y + bh;
            }
            y += bh + gap;
            if (place) summary.SetBounds(0, y, width, lh);
            return y + lh;
        }

        public int Measure(int width) { return Flow(width, false); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (placing || Width <= 0 || Install == null || summary == null) return;
            placing = true;
            try { Flow(Width, true); }
            finally { placing = false; }
        }

        public void ApplyTheme(Theme t)
        {
            BackColor = t.Bg;
            ForeColor = t.Text;
            ShowAll.ForeColor = t.Text;
            ShowAll.BackColor = t.Bg;
            summary.ForeColor = t.Text2;
            summary.BackColor = t.Bg;
            Search.ApplyTheme(t);
            Recommended.ApplyTheme(t);
            None.ApplyTheme(t);
            Install.ApplyTheme(t);
            Export.ApplyTheme(t);
        }
    }
}
