namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Text;
    using System.Windows.Forms;

    // Small builders that the Fleet and Packages pages share.
    internal static class AdminUi
    {
        // A details list for a card. Columns are "Title|width" or "Title|width|r" (right aligned). fill: the column that takes
        // the width that is left.
        public static ListView List(string accessibleName, int height, int fill, bool multi, params string[] columns)
        {
            ListView lv = new ListView();
            lv.View = View.Details;
            lv.FullRowSelect = true;
            lv.HideSelection = false;
            lv.MultiSelect = multi;
            lv.GridLines = false;
            lv.Height = Dpi.S(height);
            lv.Dock = DockStyle.Fill;
            lv.Margin = new Padding(0, 4, 0, 4);
            lv.AccessibleName = accessibleName;
            lv.AccessibleRole = AccessibleRole.List;
            foreach (string c in columns)
            {
                string[] p = c.Split('|');
                ColumnHeader h = lv.Columns.Add(p[0], Dpi.S(p.Length > 1 ? int.Parse(p[1]) : 120));
                if (p.Length > 2 && p[2] == "r") h.TextAlign = HorizontalAlignment.Right;
            }
            ListKit.FillColumn(lv, fill);
            lv.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.Control && e.KeyCode == Keys.C) { CopySelection(lv); e.Handled = true; e.SuppressKeyPress = true; }
                else if (e.Control && e.KeyCode == Keys.A && lv.MultiSelect) { SelectAll(lv); e.Handled = true; }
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
            StringBuilder sb = new StringBuilder();
            foreach (ListViewItem i in lv.SelectedItems)
            {
                for (int k = 0; k < i.SubItems.Count; k++)
                {
                    if (k > 0) sb.Append('\t');
                    sb.Append(i.SubItems[k].Text);
                }
                sb.AppendLine();
            }
            return sb.ToString();
        }

        public static void CopySelection(ListView lv)
        {
            string t = SelectionText(lv);
            if (t.Length > 0) Menus.Copy(t);
        }

        public static ListViewItem Row(object tag, params string[] cells)
        {
            ListViewItem i = new ListViewItem(cells[0]);
            for (int k = 1; k < cells.Length; k++) i.SubItems.Add(cells[k] ?? "");
            i.Tag = tag;
            return i;
        }

        public static TextBox Text(string accessibleName, string value, int width)
        {
            TextBox t = Ui.Text(value);
            t.AccessibleName = accessibleName;
            if (width > 0) t.Width = Dpi.S(width);
            return t;
        }

        public static Button Button(string text, string accessibleName, EventHandler click)
        {
            Button b = Ui.Button(text, click);
            b.AccessibleName = accessibleName ?? text;
            return b;
        }

        public static Button Primary(string text, string accessibleName, EventHandler click)
        {
            Button b = Ui.Primary(text, click);
            b.AccessibleName = accessibleName ?? text;
            return b;
        }

        public static ComboBox Combo(string accessibleName, params string[] items)
        {
            ComboBox c = Ui.Combo(items);
            c.AccessibleName = accessibleName;
            return c;
        }

        public static Label Caption(string text)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.Margin = new Padding(0, 6, 4, 0);
            return l;
        }

        // A line of explaining text that wraps at the width the page gives it.
        public static Label Note(string text, List<Label> wraps)
        {
            Label l = LocalUi.Muted(text);
            if (wraps != null) wraps.Add(l);
            return l;
        }

        public static Label Line(string text, string tag, List<Label> wraps)
        {
            Label l = new Label();
            l.Text = text;
            l.Tag = tag;
            l.AutoSize = true;
            l.MaximumSize = new Size(Dpi.S(900), 0);
            l.Margin = new Padding(0, 2, 0, 4);
            if (wraps != null) wraps.Add(l);
            return l;
        }

        // Lets the wrapping labels follow the width of the page.
        public static void FollowWidth(Control body, List<Label> wraps)
        {
            Action fit = delegate
            {
                int w = Math.Max(Dpi.S(240), body.ClientSize.Width - Dpi.S(26 * 2 + 16 * 2 + 18));
                foreach (Label l in wraps) l.MaximumSize = new Size(w, 0);
            };
            body.SizeChanged += delegate { fit(); };
            fit();
        }

        public static string SaveCsvPath(IWin32Window owner, string fileName)
        {
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Filter = "CSV file (*.csv)|*.csv|All files (*.*)|*.*";
                d.FileName = fileName;
                d.OverwritePrompt = true;
                return d.ShowDialog(owner) == DialogResult.OK ? d.FileName : null;
            }
        }

        public static char ListSeparator()
        {
            string s = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ListSeparator;
            return string.IsNullOrEmpty(s) ? ',' : s[0];
        }

        // A numbered, short list of names for a confirmation: the first few, then "and 7 more".
        public static string NameList(IList<string> names, int max)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < names.Count && i < max; i++) sb.AppendLine("  " + names[i]);
            if (names.Count > max) sb.AppendLine("  and " + (names.Count - max) + " more");
            return sb.ToString().TrimEnd();
        }
    }
}
