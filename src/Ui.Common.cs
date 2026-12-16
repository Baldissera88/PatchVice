using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace PatchVice
{
    // A label | field | button grid that grows downwards. UiStyle gives its labels and fields the colours of the theme.
    public class FieldGrid : TableLayoutPanel
    {
        public FieldGrid()
        {
            ColumnCount = 3;
            ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Dock = DockStyle.Top;
            Margin = new Padding(0);
        }

        int row;

        public T Add<T>(string label, T field, Control extra) where T : Control
        {
            RowStyles.Add(new RowStyle(SizeType.AutoSize));
            if (label != null)
            {
                Label l = new Label();
                l.Text = label;
                l.AutoSize = true;
                l.Anchor = AnchorStyles.Left;
                l.Margin = new Padding(0, 6, 10, 4);
                Controls.Add(l, 0, row);
            }
            field.Margin = new Padding(0, 3, 4, 3);
            if (!(field is CheckBox) && !(field is FlowLayoutPanel)) field.Dock = DockStyle.Fill;
            Controls.Add(field, 1, row);
            if (extra == null) SetColumnSpan(field, 2);
            else
            {
                extra.Margin = new Padding(0, 2, 0, 2);
                Controls.Add(extra, 2, row);
            }
            row++;
            return field;
        }

        public T Add<T>(string label, T field) where T : Control { return Add(label, field, null); }

        public void Heading(string text)
        {
            RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Label l = new Label();
            l.Text = text;
            l.Font = Fonts.UiSemibold;
            l.AutoSize = true;
            l.Margin = new Padding(0, row == 0 ? 0 : 14, 0, 4);
            Controls.Add(l, 0, row);
            SetColumnSpan(l, 3);
            row++;
        }

        public void Note(string text)
        {
            RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Label l = new Label();
            l.Text = text;
            l.Tag = "muted";
            l.AutoSize = true;
            l.MaximumSize = new Size(Dpi.S(900), 0);
            l.Margin = new Padding(0, 2, 0, 6);
            Controls.Add(l, 0, row);
            SetColumnSpan(l, 3);
            row++;
        }

        public void Full(Control c)
        {
            RowStyles.Add(new RowStyle(SizeType.AutoSize));
            c.Margin = new Padding(0, 4, 0, 4);
            Controls.Add(c, 0, row);
            SetColumnSpan(c, 3);
            row++;
        }
    }

    // Small builders for the standard controls the pages use. UiStyle themes them.
    public static class Ui
    {
        public static TextBox Text(string value)
        {
            TextBox t = new TextBox();
            t.Text = value ?? "";
            return t;
        }

        public static Button Button(string text, EventHandler click)
        {
            Button b = new Button();
            b.Text = text;
            b.AutoSize = true;
            b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            b.Padding = new Padding(6, 1, 6, 1);
            b.UseVisualStyleBackColor = true;
            if (click != null) b.Click += click;
            return b;
        }

        // The main action of a page. UiStyle gives a button with this tag the accent colour.
        public static Button Primary(string text, EventHandler click)
        {
            Button b = Button(text, click);
            b.Tag = "primary";
            b.Padding = new Padding(12, 3, 12, 3);
            return b;
        }

        public static CheckBox Check(string text, bool value)
        {
            CheckBox c = new CheckBox();
            c.Text = text;
            c.Checked = value;
            c.AutoSize = true;
            return c;
        }

        public static ComboBox Combo(params string[] items)
        {
            ComboBox c = new ComboBox();
            c.DropDownStyle = ComboBoxStyle.DropDownList;
            c.Items.AddRange(items);
            if (items.Length > 0) c.SelectedIndex = 0;
            return c;
        }

        public static FlowLayoutPanel Row(params Control[] controls)
        {
            FlowLayoutPanel f = new FlowLayoutPanel();
            f.AutoSize = true;
            f.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            f.WrapContents = false;
            f.Margin = new Padding(0);
            foreach (Control c in controls)
            {
                c.Margin = new Padding(0, 2, 8, 2);
                f.Controls.Add(c);
            }
            return f;
        }

        public static TextBox Report()
        {
            TextBox t = new TextBox();
            t.Multiline = true;
            t.ReadOnly = true;
            t.ScrollBars = ScrollBars.Both;
            t.WordWrap = false;
            t.Font = Fonts.Mono;
            t.Dock = DockStyle.Fill;
            return t;
        }

        public static Button BrowseFile(TextBox target, string filter, bool save)
        {
            return Button("Browse...", delegate
            {
                FileDialog d = save ? (FileDialog)new SaveFileDialog() : new OpenFileDialog();
                d.Filter = filter;
                try
                {
                    if (target.Text.Length > 0)
                    {
                        d.InitialDirectory = Path.GetDirectoryName(Path.GetFullPath(target.Text));
                        d.FileName = Path.GetFileName(target.Text);
                    }
                }
                catch { }
                if (d.ShowDialog(target.FindForm()) == DialogResult.OK) target.Text = d.FileName;
                d.Dispose();
            });
        }

        public static Button BrowseFolder(TextBox target)
        {
            return Button("Browse...", delegate
            {
                using (FolderBrowserDialog d = new FolderBrowserDialog())
                {
                    if (Directory.Exists(target.Text)) d.SelectedPath = target.Text;
                    if (d.ShowDialog(target.FindForm()) == DialogResult.OK) target.Text = d.SelectedPath;
                }
            });
        }

        // A message in a window with the colours of the theme and one OK button.
        public static void Notify(IWin32Window owner, string text, string title)
        {
            using (Form f = new Form())
            {
                Theme t = UiStyle.Current ?? Theme.Chosen();
                f.Text = title;
                f.Font = Fonts.Ui;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MinimizeBox = false;
                f.MaximizeBox = false;
                f.ShowInTaskbar = false;
                f.StartPosition = FormStartPosition.CenterParent;
                f.Padding = new Padding(Dpi.S(16));
                f.BackColor = t.Bg;
                f.ForeColor = t.Text;
                FieldGrid g = new FieldGrid();
                g.MinimumSize = new Size(Dpi.S(380), 0);
                Label l = new Label();
                l.Text = text;
                l.AutoSize = true;
                l.MaximumSize = new Size(Dpi.S(480), 0);
                l.Margin = new Padding(0, 0, 0, 12);
                g.Full(l);
                Button ok = Primary("OK", null);
                ok.DialogResult = DialogResult.OK;
                g.Full(Row(ok));
                f.AcceptButton = ok;
                f.CancelButton = ok;
                f.Controls.Add(g);
                UiStyle.Apply(f, t);
                Size want = g.GetPreferredSize(new Size(Dpi.S(380), 0));
                g.Dock = DockStyle.Fill;
                f.ClientSize = new Size(Math.Max(Dpi.S(380), want.Width) + Dpi.S(32), want.Height + Dpi.S(32));
                f.HandleCreated += delegate { NativeMethods.StyleWindow(f.Handle, t); };
                f.ShowDialog(owner);
            }
        }

        public static string NewGuid() { return "{" + Guid.NewGuid().ToString().ToUpperInvariant() + "}"; }

        // Simple form with one text box per field. Returns null when cancelled.
        public static string[] Prompt(IWin32Window owner, string title, string[] labels, string[] values, string[] hints)
        {
            using (Form f = new Form())
            {
                f.Text = title;
                f.Font = Fonts.Ui;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MinimizeBox = false;
                f.MaximizeBox = false;
                f.StartPosition = FormStartPosition.CenterParent;
                f.AutoScaleMode = AutoScaleMode.Dpi;
                f.Padding = new Padding(12);
                f.AutoSize = true;
                f.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                FieldGrid g = new FieldGrid();
                g.MinimumSize = new Size(Dpi.S(480), 0);
                TextBox[] boxes = new TextBox[labels.Length];
                for (int i = 0; i < labels.Length; i++)
                {
                    boxes[i] = Text(values != null && i < values.Length ? values[i] : "");
                    boxes[i].Width = Dpi.S(360);
                    Label h = null;
                    if (hints != null && i < hints.Length && hints[i] != null)
                    {
                        h = new Label();
                        h.Text = hints[i];
                        h.AutoSize = true;
                        h.Tag = "muted";
                        h.Anchor = AnchorStyles.Left;
                    }
                    g.Add(labels[i], boxes[i], h);
                }
                Button ok = Button("OK", null);
                ok.DialogResult = DialogResult.OK;
                Button cancel = Button("Cancel", null);
                cancel.DialogResult = DialogResult.Cancel;
                FlowLayoutPanel buttons = Row(ok, cancel);
                g.Full(buttons);
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                f.Controls.Add(g);
                Theme t = UiStyle.Current ?? Theme.Chosen();
                f.BackColor = t.Bg;
                f.ForeColor = t.Text;
                UiStyle.Apply(f, t);
                f.HandleCreated += delegate { NativeMethods.StyleWindow(f.Handle, t); };
                if (f.ShowDialog(owner) != DialogResult.OK) return null;
                string[] result = new string[labels.Length];
                for (int i = 0; i < labels.Length; i++) result[i] = boxes[i].Text;
                return result;
            }
        }
    }
}
