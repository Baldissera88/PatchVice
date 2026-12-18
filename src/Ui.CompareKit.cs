namespace PatchVice
{
    using System;
    using System.Drawing;
    using System.Windows.Forms;

    // The row above the list of the Compare page: the filter chips and how many rows show.
    public sealed class CompareFilterBar : Panel, IMeasured, IThemed
    {
        public readonly Segmented Chips;
        readonly Label count = new Label();

        public CompareFilterBar()
        {
            Chips = new Segmented("All", "Both", "Only PatchVice", "Only the vendor tool", "Different version");
            Chips.AccessibleName = "Show rows: all, both, only PatchVice, only the vendor tool, different version";
            count.Tag = "muted";
            count.AutoSize = false;
            count.AccessibleName = "Rows shown";
            Controls.Add(Chips);
            Controls.Add(count);
        }

        public string Count
        {
            get { return count.Text; }
            set { if (count.Text != value) { count.Text = value; count.AccessibleDescription = value; } }
        }

        public int Measure(int width) { return Chips.Height + Dpi.S(2); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Width <= 0) return;
            Chips.Location = new Point(0, 0);
            int x = Chips.Width + Dpi.S(14);
            int lh = Fonts.Ui.Height + Dpi.S(4);
            count.SetBounds(x, (Chips.Height - lh) / 2, Math.Max(0, Width - x), lh);
        }

        public void ApplyTheme(Theme t)
        {
            BackColor = t.Bg;
            ForeColor = t.Text;
            count.ForeColor = t.Text2;
            count.BackColor = t.Bg;
            Chips.ApplyTheme(t);
        }
    }
}
