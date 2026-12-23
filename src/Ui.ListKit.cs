namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Runtime.CompilerServices;
    using System.Runtime.InteropServices;
    using System.Windows.Forms;

    // The parts of the list and grid theming that all pages share: a header strip in one colour all the way to the right,
    // columns that fill the width, comfortable rows.
    internal static class ListKit
    {
        static readonly ConditionalWeakTable<ListView, ListState> states = new ConditionalWeakTable<ListView, ListState>();

        sealed class ListState
        {
            public List<double> Weights = new List<double>();
            public bool Fitting, Attached;
            // The column that takes the width that is left. -1: all columns share the width by their own widths.
            public int Fill = -1;
            public int FillMin = 120;
            // A dense list with many columns: smaller text and less room at the sides of each cell.
            public bool Compact;
            public HeaderPaint Header;
            // The widths Fit set last. A width change to one of these is Fit's own and not a drag by the user.
            public int[] Applied;
        }

        public static int RowHeight { get { return Dpi.S(28); } }
        public static int HeaderHeight { get { return Dpi.S(30); } }

        // Draws the details view of the list in the colours of the theme and makes it fill its width. Safe to call again.
        static ListState StateOf(ListView lv)
        {
            ListState st;
            if (!states.TryGetValue(lv, out st))
            {
                st = new ListState();
                states.Add(lv, st);
            }
            return st;
        }

        // One column takes the width that is left, and the others keep their width.
        public static void FillColumn(ListView lv, int column)
        {
            StateOf(lv).Fill = column;
        }

        // The same, with the width that column keeps when the list is narrow.
        public static void FillColumn(ListView lv, int column, int minWidth)
        {
            ListState st = StateOf(lv);
            st.Fill = column;
            st.FillMin = minWidth;
        }

        // For a list with many columns that must fit side by side.
        public static void Compact(ListView lv)
        {
            StateOf(lv).Compact = true;
            if (Fonts.Small != null) lv.Font = Fonts.Small;
        }

        static int Inset(ListView lv)
        {
            ListState st;
            return Dpi.S(states.TryGetValue(lv, out st) && st.Compact ? 5 : 8);
        }

        public static void Attach(ListView lv)
        {
            ListState st = StateOf(lv);
            if (st.Attached) return;
            st.Attached = true;
            lv.OwnerDraw = true;
            lv.DrawColumnHeader += DrawHeader;
            lv.DrawItem += delegate (object s, DrawListViewItemEventArgs e) { e.DrawDefault = lv.View != View.Details; };
            lv.DrawSubItem += DrawCell;
            if (lv.SmallImageList == null)
            {
                // The height of the images sets the height of the rows.
                ImageList rows = new ImageList();
                rows.ImageSize = new Size(1, RowHeight);
                lv.SmallImageList = rows;
            }
            lv.ClientSizeChanged += delegate { Fit(lv); };
            lv.VisibleChanged += delegate { if (lv.Visible) Fit(lv); }; // 1.5.1: a list filled on a hidden tab fits when it is shown
            lv.HandleCreated += delegate { HookHeader(lv); Fit(lv); };
            lv.HandleDestroyed += delegate { ReleaseHeader(lv); };
            lv.ColumnWidthChanged += delegate (object s, ColumnWidthChangedEventArgs e)
            {
                ListState x;
                if (!states.TryGetValue(lv, out x) || x.Fitting) return;
                // The list may report a width change after Fit has returned. When the column has the width Fit gave it, the user did not
                // pull it, and taking it as a pull would keep the squeezed widths of a narrow window as the shares for good.
                if (x.Applied != null && e.ColumnIndex >= 0 && e.ColumnIndex < x.Applied.Length && e.ColumnIndex < lv.Columns.Count
                    && lv.Columns[e.ColumnIndex].Width == x.Applied[e.ColumnIndex]) return;
                // The user pulled a column: keep the new widths as the shares, and let the last column take what is left.
                x.Weights.Clear();
                Fit(lv);
            };
            if (lv.IsHandleCreated) { HookHeader(lv); Fit(lv); }
        }

        static Theme Th()
        {
            return UiStyle.Current ?? Theme.Light();
        }

        static void DrawHeader(object sender, DrawListViewColumnHeaderEventArgs e)
        {
            ListView lv = (ListView)sender;
            Theme th = Th();
            using (SolidBrush br = new SolidBrush(th.Header)) e.Graphics.FillRectangle(br, e.Bounds);
            using (Pen p = new Pen(th.Divider))
            {
                e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                if (e.ColumnIndex < lv.Columns.Count - 1) e.Graphics.DrawLine(p, e.Bounds.Right - 1, e.Bounds.Top + Dpi.S(6), e.Bounds.Right - 1, e.Bounds.Bottom - Dpi.S(6));
            }
            TextFormatFlags f = Draw.Line | TextFormatFlags.EndEllipsis;
            if (e.Header.TextAlign == HorizontalAlignment.Right) f |= TextFormatFlags.Right;
            int pad = Inset(lv);
            ListState st;
            Font font = states.TryGetValue(lv, out st) && st.Compact ? Fonts.SmallSemibold : Fonts.UiSemibold;
            Draw.Text(e.Graphics, e.Header.Text, font, new Rectangle(e.Bounds.X + pad, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 2 * pad), e.Bounds.Height), th.Text2, f);
        }

        static void DrawCell(object sender, DrawListViewSubItemEventArgs e)
        {
            ListView lv = (ListView)sender;
            Theme th = Th();
            bool sel = e.Item.Selected;
            Color back = sel ? th.AccentSoft : (e.Item.BackColor.IsEmpty || e.Item.BackColor == SystemColors.Window ? th.Card : e.Item.BackColor);
            using (SolidBrush br = new SolidBrush(back)) e.Graphics.FillRectangle(br, e.Bounds);
            using (Pen p = new Pen(th.Divider)) e.Graphics.DrawLine(p, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            Rectangle r = e.Bounds;
            if (e.ColumnIndex == 0 && lv.SmallImageList != null && e.Item.ImageIndex >= 0 && e.Item.ImageIndex < lv.SmallImageList.Images.Count)
            {
                Image im = lv.SmallImageList.Images[e.Item.ImageIndex];
                e.Graphics.DrawImage(im, r.X + Dpi.S(6), r.Y + Math.Max(0, (r.Height - im.Height) / 2), im.Width, im.Height);
                r = new Rectangle(r.X + im.Width + Dpi.S(6), r.Y, Math.Max(0, r.Width - im.Width - Dpi.S(6)), r.Height);
            }
            Color fore = e.Item.ForeColor.IsEmpty || e.Item.ForeColor == SystemColors.WindowText ? th.Text : e.Item.ForeColor;
            TextFormatFlags f = Draw.Line | TextFormatFlags.EndEllipsis;
            if (e.ColumnIndex < lv.Columns.Count && lv.Columns[e.ColumnIndex].TextAlign == HorizontalAlignment.Right) f |= TextFormatFlags.Right;
            int pad = Inset(lv);
            Draw.Text(e.Graphics, e.SubItem.Text, lv.Font, new Rectangle(r.X + pad, r.Y, Math.Max(0, r.Width - 2 * pad), r.Height), fore, f);
        }

        // The columns keep their shares of the width, and together they fill the list, so the header has no empty end.
        public static void Fit(ListView lv)
        {
            ListState st;
            if (!states.TryGetValue(lv, out st) || st.Fitting) return;
            int n = lv.Columns.Count;
            int client = ClientWidth(lv); // 1.5.1
            if (n == 0 || lv.View != View.Details || client <= Dpi.S(40)) return;
            st.Fitting = true;
            try
            {
                if (st.Weights.Count != n)
                {
                    st.Weights.Clear();
                    for (int i = 0; i < n; i++) st.Weights.Add(Math.Max(1, lv.Columns[i].Width));
                }
                // The columns add up to the client width exactly.
                int width = client - DrawnScrollBar(lv);
                int min = Dpi.S(40);
                int fill = st.Fill >= 0 && st.Fill < n ? st.Fill : -1;
                int[] w = new int[n];
                if (fill >= 0)
                {
                    int others = 0;
                    for (int i = 0; i < n; i++) if (i != fill) others += Math.Max(min, (int)st.Weights[i]);
                    int least = Dpi.S(st.FillMin);
                    int room = Math.Max(least, width - others);
                    // A dense list keeps its widths in a narrow window and scrolls sideways; squeezed further, its cells could not be read.
                    double scale = others + room > width && others > 0 ? Math.Max(st.Compact ? 1.0 : 0.7, (double)(width - least) / others) : 1.0;
                    int used = 0;
                    for (int i = 0; i < n; i++)
                    {
                        if (i == fill) continue;
                        w[i] = Math.Max(min, (int)Math.Round(Math.Max(min, st.Weights[i]) * scale));
                        used += w[i];
                    }
                    w[fill] = Math.Max(least, width - used);
                }
                else
                {
                    double total = 0;
                    foreach (double x in st.Weights) total += x;
                    int used = 0;
                    for (int i = 0; i < n; i++)
                    {
                        w[i] = i == n - 1 ? Math.Max(min, width - used) : Math.Max(min, (int)Math.Round(st.Weights[i] / total * width));
                        used += w[i];
                    }
                }
                st.Applied = (int[])w.Clone();
                for (int i = 0; i < n; i++) if (lv.Columns[i].Width != w[i]) lv.Columns[i].Width = w[i];
                lv.Invalidate();
            }
            finally { st.Fitting = false; }
        }

        // 1.5.1: on Windows the native list is asked. The size that WinForms remembers can be the one from before the scroll bar came
        // or went, which leaves an empty strip after the last column.
        static int ClientWidth(ListView lv)
        {
            if (Environment.OSVersion.Platform == PlatformID.Win32NT && lv.IsHandleCreated)
            {
                try
                {
                    ListNative.RECT rc;
                    if (ListNative.GetClientRect(lv.Handle, out rc)) return rc.Right - rc.Left;
                }
                catch (Exception) { }
            }
            return lv.ClientSize.Width;
        }

        // Windows takes its scroll bar out of the client width of a list. Mono draws it on top, so there the columns leave room.
        static int DrawnScrollBar(ListView lv)
        {
            if (Environment.OSVersion.Platform == PlatformID.Win32NT) return 0;
            return HeaderHeight + lv.Items.Count * RowHeight > lv.ClientSize.Height ? SystemInformation.VerticalScrollBarWidth : 0;
        }

        static void HookHeader(ListView lv)
        {
            ListState st;
            if (!states.TryGetValue(lv, out st)) return;
            ReleaseHeader(lv);
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
            try
            {
                IntPtr h = ListNative.SendMessage(lv.Handle, 0x101F, IntPtr.Zero, IntPtr.Zero);
                if (h == IntPtr.Zero) return;
                st.Header = new HeaderPaint();
                st.Header.AssignHandle(h);
            }
            catch (Exception) { st.Header = null; }
        }

        static void ReleaseHeader(ListView lv)
        {
            ListState st;
            if (!states.TryGetValue(lv, out st) || st.Header == null) return;
            try { st.Header.ReleaseHandle(); } catch (Exception) { }
            st.Header = null;
        }

        // The native header paints the empty strip after the last column itself. This paints it in the colour of the theme.
        sealed class HeaderPaint : NativeWindow
        {
            const int WM_ERASEBKGND = 0x14, WM_PAINT = 0x0F, HDM_GETITEMCOUNT = 0x1200, HDM_GETITEMRECT = 0x1207;

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_ERASEBKGND)
                {
                    try
                    {
                        ListNative.RECT rc;
                        if (ListNative.GetClientRect(Handle, out rc))
                        {
                            using (Graphics g = Graphics.FromHdc(m.WParam))
                            using (SolidBrush br = new SolidBrush(Th().Header))
                                g.FillRectangle(br, rc.Left, rc.Top, rc.Right - rc.Left, rc.Bottom - rc.Top);
                            m.Result = (IntPtr)1;
                            return;
                        }
                    }
                    catch (Exception) { }
                }
                base.WndProc(ref m);
                if (m.Msg == WM_PAINT) PaintEnd();
            }

            void PaintEnd()
            {
                try
                {
                    int count = (int)ListNative.SendMessage(Handle, HDM_GETITEMCOUNT, IntPtr.Zero, IntPtr.Zero);
                    ListNative.RECT client;
                    if (count <= 0 || !ListNative.GetClientRect(Handle, out client)) return;
                    ListNative.RECT last = new ListNative.RECT();
                    if (ListNative.SendMessage(Handle, HDM_GETITEMRECT, (IntPtr)(count - 1), ref last) == IntPtr.Zero) return;
                    if (last.Right >= client.Right) return;
                    Theme th = Th();
                    using (Graphics g = Graphics.FromHwnd(Handle))
                    {
                        using (SolidBrush br = new SolidBrush(th.Header)) g.FillRectangle(br, last.Right, client.Top, client.Right - last.Right, client.Bottom - client.Top);
                        using (Pen p = new Pen(th.Divider)) g.DrawLine(p, last.Right, client.Bottom - 1, client.Right, client.Bottom - 1);
                    }
                }
                catch (Exception) { }
            }
        }

        // --- grids ---

        static readonly ConditionalWeakTable<DataGridView, object> grids = new ConditionalWeakTable<DataGridView, object>();

        // The grid has the colours of the theme behind and after its columns, its last column fills the width, and its rows are comfortable.
        public static void AttachGrid(DataGridView g)
        {
            object o;
            if (!grids.TryGetValue(g, out o))
            {
                grids.Add(g, g);
                g.ColumnAdded += delegate { FillLast(g); };
                g.ColumnDisplayIndexChanged += delegate { FillLast(g); };
                g.HandleCreated += delegate { FillLast(g); };
            }
            g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            g.ColumnHeadersHeight = HeaderHeight;
            g.RowTemplate.Height = RowHeight;
            g.RowHeadersVisible = g.RowHeadersVisible && g.RowHeadersWidth > 0;
            FillLast(g);
        }

        public static void PadCells(DataGridViewCellStyle s)
        {
            s.Padding = new Padding(Dpi.S(6), Dpi.S(3), Dpi.S(6), Dpi.S(3));
        }

        static void FillLast(DataGridView g)
        {
            DataGridViewColumn last = null;
            foreach (DataGridViewColumn c in g.Columns)
                if (c.Visible && (last == null || c.DisplayIndex > last.DisplayIndex)) last = c;
            if (last == null || last.AutoSizeMode == DataGridViewAutoSizeColumnMode.Fill) return;
            if (last.MinimumWidth < Dpi.S(60)) last.MinimumWidth = Dpi.S(60);
            last.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
        }
    }

    internal static class ListNative
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref RECT lParam);

        [DllImport("user32.dll")]
        public static extern bool GetClientRect(IntPtr hWnd, out RECT rect);
    }
}
