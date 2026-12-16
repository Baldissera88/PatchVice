namespace PatchVice
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Windows.Forms;

    // The themed details lists of Drivers, Software and History.
    internal static class PcLists
    {
        // Columns are "Title|width" or "Title|width|r". fill: the column that takes the width that is left.
        public static ListView Make(string accessibleName, int fill, params string[] columns)
        {
            ListView lv = new ListView();
            lv.View = View.Details;
            lv.FullRowSelect = true;
            lv.HideSelection = false;
            lv.MultiSelect = true;
            lv.GridLines = false;
            lv.AccessibleName = accessibleName;
            lv.AccessibleRole = AccessibleRole.List;
            foreach (string c in columns)
            {
                string[] p = c.Split('|');
                ColumnHeader h = lv.Columns.Add(p[0], Dpi.S(p.Length > 1 ? int.Parse(p[1]) : 120));
                if (p.Length > 2 && p[2] == "r") h.TextAlign = HorizontalAlignment.Right;
            }
            ListKit.Attach(lv);
            ListKit.FillColumn(lv, fill);
            lv.ColumnClick += delegate (object s, ColumnClickEventArgs e) { SortBy(lv, e.Column); };
            lv.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.Control && e.KeyCode == Keys.C) { CopySelection(lv); e.Handled = true; e.SuppressKeyPress = true; }
                else if (e.Control && e.KeyCode == Keys.A) { SelectAll(lv); e.Handled = true; }
            };
            return lv;
        }

        public static void SelectAll(ListView lv)
        {
            lv.BeginUpdate();
            foreach (ListViewItem i in lv.Items) i.Selected = true;
            lv.EndUpdate();
        }

        // The selected rows as tab separated text.
        public static string SelectionText(ListView lv)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            foreach (ListViewItem i in lv.SelectedItems)
            {
                for (int k = 0; k < i.SubItems.Count; k++)
                {
                    if (k > 0) sb.Append('\t');
                    sb.Append(i.SubItems[k].Text);
                }
                sb.AppendLine();
            }
            return sb.ToString().TrimEnd();
        }

        public static void CopySelection(ListView lv)
        {
            string t = SelectionText(lv);
            if (t.Length > 0) Menus.Copy(t);
        }

        // A row. A cell that sorts differently from its text: "text\u0001key".
        public static ListViewItem Row(object tag, params string[] cells)
        {
            ListViewItem it = new ListViewItem(Text(cells[0]));
            it.Tag = tag;
            Key(it.SubItems[0], cells[0]);
            for (int i = 1; i < cells.Length; i++)
            {
                ListViewItem.ListViewSubItem s = it.SubItems.Add(Text(cells[i]));
                Key(s, cells[i]);
            }
            return it;
        }

        static string Text(string c)
        {
            if (c == null) return "";
            int k = c.IndexOf('\u0001');
            return k < 0 ? c : c.Substring(0, k);
        }

        static void Key(ListViewItem.ListViewSubItem s, string c)
        {
            int k = c == null ? -1 : c.IndexOf('\u0001');
            if (k >= 0) s.Tag = c.Substring(k + 1);
        }

        public static string DateCell(DateTime? d)
        {
            return d.HasValue ? PcText.FormatDate(d) + "\u0001" + d.Value.ToString("yyyyMMddHHmm") : "";
        }

        sealed class Sorter : IComparer
        {
            public int Column;
            public bool Down;

            public int Compare(object a, object b)
            {
                ListViewItem x = (ListViewItem)a, y = (ListViewItem)b;
                string sx = Cell(x), sy = Cell(y);
                int r = string.Compare(sx, sy, StringComparison.OrdinalIgnoreCase);
                return Down ? -r : r;
            }

            string Cell(ListViewItem it)
            {
                if (Column >= it.SubItems.Count) return "";
                ListViewItem.ListViewSubItem s = it.SubItems[Column];
                return s.Tag as string ?? s.Text;
            }
        }

        static void SortBy(ListView lv, int column)
        {
            Sorter s = lv.ListViewItemSorter as Sorter;
            if (s == null) { s = new Sorter(); s.Column = -1; }
            s.Down = s.Column == column && !s.Down;
            s.Column = column;
            lv.ListViewItemSorter = s;
            lv.Sort();
        }

        // Fills the list again and keeps the selected tag when it is still there.
        public static void Fill(ListView lv, List<ListViewItem> items)
        {
            object keep = lv.SelectedItems.Count > 0 ? lv.SelectedItems[0].Tag : null;
            lv.BeginUpdate();
            try
            {
                lv.Items.Clear();
                lv.Items.AddRange(items.ToArray());
                if (keep != null)
                    foreach (ListViewItem it in items) if (it.Tag == keep) { it.Selected = true; it.EnsureVisible(); break; }
            }
            finally { lv.EndUpdate(); }
        }
    }

    // The row above a list: filter, an optional tick, buttons and a count.
    public sealed class ListBar : Panel, IMeasured, IThemed
    {
        public readonly FluentTextBox Search;
        public readonly CheckBox Toggle = new CheckBox();
        readonly List<FlatButton> buttons = new List<FlatButton>();
        readonly Label count = new Label();
        bool placing, ready;

        public ListBar(string searchCue, string toggleText)
        {
            Search = new FluentTextBox(Glyph.Search, searchCue);
            Search.AccessibleName = searchCue;
            Toggle.Text = toggleText ?? "";
            Toggle.AutoSize = true;
            Toggle.AccessibleName = toggleText ?? "";
            Toggle.Visible = !string.IsNullOrEmpty(toggleText);
            count.Tag = "muted";
            count.AutoSize = false;
            count.AccessibleName = "Count";
            Controls.Add(Search);
            Controls.Add(Toggle);
            Controls.Add(count);
            ready = true;
        }

        public FlatButton Add(FlatButton b)
        {
            buttons.Add(b);
            Controls.Add(b);
            return b;
        }

        public string Count
        {
            get { return count.Text; }
            set { if (count.Text != value) { count.Text = value; count.AccessibleDescription = value; } }
        }

        int Flow(int width, bool place)
        {
            int gap = Dpi.S(10), y = 0;
            int sw = Math.Min(Dpi.S(300), width);
            if (place) Search.SetBounds(0, y, sw, Search.Height);
            int x = sw + Dpi.S(16);
            int rowH = Search.Height;
            if (Toggle.Visible)
            {
                Size cs = Toggle.GetPreferredSize(Size.Empty);
                if (x + cs.Width > width) { y += rowH + gap; x = 0; }
                if (place) Toggle.Location = new Point(x, y + (rowH - cs.Height) / 2);
                x += cs.Width + Dpi.S(12);
            }
            y += rowH + gap;
            x = 0;
            int bh = 0;
            bool any = false;
            foreach (FlatButton b in buttons)
            {
                if (!b.Wanted) continue;
                any = true;
                bh = Math.Max(bh, b.Height);
                if (x > 0 && x + b.Width > width) { x = 0; y += bh + gap; }
                if (place) b.Location = new Point(x, y);
                x += b.Width + gap;
            }
            int lh = Fonts.Ui.Height + Dpi.S(4);
            if (any && width - x >= Dpi.S(220))
            {
                if (place) count.SetBounds(x + Dpi.S(6), y + (bh - lh) / 2, width - x - Dpi.S(6), lh);
                return y + bh;
            }
            if (any) y += bh + gap;
            if (place) count.SetBounds(0, y, width, lh);
            return y + lh;
        }

        public int Measure(int width) { return Flow(width, false); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (placing || !ready || Width <= 0) return;
            placing = true;
            try { Flow(Width, true); }
            finally { placing = false; }
        }

        public void ApplyTheme(Theme t)
        {
            BackColor = t.Bg;
            ForeColor = t.Text;
            Toggle.ForeColor = t.Text;
            Toggle.BackColor = t.Bg;
            count.ForeColor = t.Text2;
            count.BackColor = t.Bg;
            Search.ApplyTheme(t);
            foreach (FlatButton b in buttons) b.ApplyTheme(t);
        }
    }

    // What Drivers, Software and History share: a column of notes and the bar at the top, and a list that fills the rest.
    public abstract class PcListPage : PcPage
    {
        protected readonly PcColumn Stack = new PcColumn();

        protected PcListPage()
        {
            Body.AutoScroll = false;
        }

        // The list(s) must be added to Body before Stack (a control that fills is added first).
        protected void Finish()
        {
            Body.Controls.Add(Stack);
        }

        protected static Handoff Hand(string action, string id)
        {
            Handoff h = new Handoff();
            h.Action = action;
            if (id != null) h.Paths = new string[] { id };
            return h;
        }
    }
}
