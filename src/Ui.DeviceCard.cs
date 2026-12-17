namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Windows.Forms;

    // The card of the Home page: which PC this is, and what PatchVice knows about it.
    public sealed class DeviceCard : FluentControl, IMeasured
    {
        sealed class Cell
        {
            public string Label, Value;
            public int Tone = -1;
        }

        readonly List<Cell> cells = new List<Cell>();
        string title = "This PC", subtitle = "";
        bool restart;

        public DeviceCard()
        {
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
            AccessibleRole = AccessibleRole.StaticText;
            AccessibleName = "This PC";
        }

        // The scan time and the catalog line come from the page: they are not part of the device.
        public void Set(DeviceInfo d, DateTime? scannedAt, string catalogText, bool restartNeeded)
        {
            cells.Clear();
            restart = restartNeeded;
            if (d == null)
            {
                title = "This PC";
                subtitle = "Not read yet";
                AccessibleName = "This PC, not read yet";
                Invalidate();
                if (Parent != null) Parent.PerformLayout();
                return;
            }
            title = PcText.ModelText(d);
            List<string> sub = new List<string>();
            if (!string.IsNullOrEmpty(d.ComputerName)) sub.Add(d.ComputerName);
            string serial = PcText.SerialText(d);
            if (serial != null) sub.Add("serial " + serial);
            if (!string.IsNullOrEmpty(d.SystemId)) sub.Add("model id " + d.SystemId);
            subtitle = string.Join("  ·  ", sub.ToArray());
            Add("BIOS", PcText.BiosText(d));
            Add("Windows", PcText.WindowsText(d));
            Add("BitLocker", d.BitLockerProtectionOn.HasValue ? (d.BitLockerProtectionOn.Value ? "On" : "Off") : "Not known");
            Cell pw = Add("Power", PcText.PowerText(d));
            if (d.OnAcPower == false) pw.Tone = Chips.Warn;
            Add("Manufacturer", (d.Manufacturer ?? "").Trim());
            Add("Last scan", scannedAt.HasValue ? PcText.Ago(scannedAt.Value, DateTime.Now) + ", " + PcText.FormatDateTime(scannedAt.Value) : "Not scanned yet");
            if (!string.IsNullOrEmpty(catalogText)) Add("Catalog", catalogText);
            if (d.EcVersion != null) Add("Embedded controller", d.EcVersion);
            AccessibleName = "This PC: " + title + ". " + subtitle;
            Invalidate();
            if (Parent != null) Parent.PerformLayout();
        }

        Cell Add(string label, string value)
        {
            Cell c = new Cell();
            c.Label = label;
            c.Value = string.IsNullOrEmpty(value) ? "Not known" : value;
            cells.Add(c);
            return c;
        }

        int Columns(int width)
        {
            int inner = width - Dpi.S(40);
            if (inner >= Dpi.S(860)) return 4;
            if (inner >= Dpi.S(600)) return 3;
            if (inner >= Dpi.S(380)) return 2;
            return 1;
        }

        int CellH { get { return Dpi.S(46); } }

        int HeaderH { get { return Dpi.S(64); } }

        public int Measure(int width)
        {
            int cols = Columns(width);
            int rows = (cells.Count + cols - 1) / cols;
            return Dpi.S(16) + HeaderH + (rows > 0 ? Dpi.S(8) + rows * CellH : 0) + Dpi.S(12);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Surface);
            Draw.Card(g, ClientRectangle, theme);
            int x = Dpi.S(20), y = Dpi.S(16);
            // the mark: a rounded square with a laptop-like glyph
            int m = Dpi.S(48);
            RectangleF mark = new RectangleF(x, y, m, m);
            Draw.Fill(g, mark, Dpi.F(9), theme.AccentSoft);
            Draw.Icon(g, Glyph.Computer, new RectangleF(x + Dpi.S(12), y + Dpi.S(12), Dpi.S(24), Dpi.S(24)), theme.Accent);
            int tx = x + m + Dpi.S(16);
            int chipW = restart ? Chips.Width("Restart pending") + Dpi.S(8) : 0;
            int tw = Math.Max(Dpi.S(100), Width - tx - Dpi.S(20) - chipW);
            Draw.Text(g, title, Fonts.Title, new Rectangle(tx, y - Dpi.S(2), tw, Fonts.Title.Height + 4), theme.Text, Draw.Line);
            Draw.Text(g, subtitle, Fonts.Ui, new Rectangle(tx, y + Fonts.Title.Height + Dpi.S(2), tw, Fonts.Ui.Height + 2), theme.Text2, Draw.Line);
            if (restart) Chips.Paint(g, theme, "Restart pending", Chips.Warn, Width - Dpi.S(20) - Chips.Width("Restart pending"), y + Dpi.S(4));
            int cols = Columns(Width);
            int top = y + HeaderH + Dpi.S(8);
            int cw = (Width - Dpi.S(40)) / cols;
            using (Pen p = new Pen(theme.Divider)) g.DrawLine(p, x, top - Dpi.S(6), Width - Dpi.S(20), top - Dpi.S(6));
            for (int i = 0; i < cells.Count; i++)
            {
                Cell c = cells[i];
                int cx = x + (i % cols) * cw, cy = top + (i / cols) * CellH;
                int w = cw - Dpi.S(12);
                Draw.Text(g, c.Label, Fonts.Small, new Rectangle(cx, cy + Dpi.S(2), w, Fonts.Small.Height + 2), theme.Text3, Draw.Line);
                Color col = c.Tone == Chips.Warn ? theme.WarnFg : theme.Text;
                Draw.Text(g, c.Value, Fonts.Ui, new Rectangle(cx, cy + Dpi.S(2) + Fonts.Small.Height + Dpi.S(2), w, Fonts.Ui.Height + 2), col, Draw.Line);
            }
        }
    }
}
