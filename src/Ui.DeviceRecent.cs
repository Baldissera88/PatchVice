namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Windows.Forms;

    // The last installs on the Home page: a few lines, newest first.
    public sealed class RecentCard : FluentControl, IMeasured
    {
        readonly List<HistoryEntry> rows = new List<HistoryEntry>();
        public event EventHandler MoreClicked;
        bool moreHot;

        public RecentCard()
        {
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
            AccessibleRole = AccessibleRole.StaticText;
            AccessibleName = "Recent installs";
        }

        public void Set(IEnumerable<HistoryEntry> entries, int max)
        {
            rows.Clear();
            if (entries != null) foreach (HistoryEntry e in entries) { if (rows.Count >= max) break; rows.Add(e); }
            AccessibleName = rows.Count == 0 ? "Recent installs: nothing installed yet" : "Recent installs: " + rows.Count;
            Invalidate();
            if (Parent != null) Parent.PerformLayout();
        }

        int RowH { get { return Dpi.S(34); } }
        int HeadH { get { return Dpi.S(46); } }

        public int Measure(int width)
        {
            return HeadH + (rows.Count == 0 ? Dpi.S(36) : rows.Count * RowH + Dpi.S(8));
        }

        Rectangle MoreRect()
        {
            return new Rectangle(Width - Dpi.S(130), 0, Dpi.S(116), HeadH);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool h = rows.Count > 0 && MoreRect().Contains(e.Location);
            if (h != moreHot) { moreHot = h; Cursor = h ? Cursors.Hand : Cursors.Default; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (moreHot) { moreHot = false; Cursor = Cursors.Default; Invalidate(); }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (rows.Count > 0 && MoreRect().Contains(e.Location) && MoreClicked != null) MoreClicked(this, EventArgs.Empty);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Surface);
            Draw.Card(g, ClientRectangle, theme);
            Draw.Text(g, "Recent installs", Fonts.UiSemibold, new Rectangle(Dpi.S(20), 0, Width - Dpi.S(160), HeadH), theme.Text, Draw.Line);
            if (rows.Count > 0)
                Draw.Text(g, "See all history", Fonts.Small, MoreRect(), moreHot ? theme.AccentHover : theme.Accent, Draw.Line | TextFormatFlags.Right);
            if (rows.Count == 0)
            {
                Draw.Text(g, "Nothing has been installed by PatchVice on this PC yet.", Fonts.Ui, new Rectangle(Dpi.S(20), HeadH - Dpi.S(6), Width - Dpi.S(40), Dpi.S(30)), theme.Text2, Draw.Line);
                return;
            }
            int y = HeadH - Dpi.S(4);
            bool narrow = Width < Dpi.S(560);
            foreach (HistoryEntry h in rows)
            {
                using (Pen p = new Pen(theme.Divider)) g.DrawLine(p, Dpi.S(20), y, Width - Dpi.S(20), y);
                string result = PcText.ResultText(h.Result);
                int tone = PcText.ResultTone(h.Result);
                int ct = tone == 0 ? Chips.Good : tone == 1 ? Chips.Warn : tone == 2 ? Chips.Bad : Chips.Neutral;
                int cw = Chips.Width(result);
                int dateW = narrow ? 0 : Dpi.S(112);
                if (!narrow) Draw.Text(g, h.Time.ToString("d MMM yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture), Fonts.Small, new Rectangle(Dpi.S(20), y, dateW, RowH), theme.Text3, Draw.Line);
                Draw.Text(g, h.Title, Fonts.Ui, new Rectangle(Dpi.S(20) + dateW, y, Width - Dpi.S(40) - dateW - cw - Dpi.S(12), RowH), theme.Text, Draw.Line);
                Chips.Paint(g, theme, result, ct, Width - Dpi.S(20) - cw, y + (RowH - Chips.Height) / 2);
                y += RowH;
            }
        }
    }
}
