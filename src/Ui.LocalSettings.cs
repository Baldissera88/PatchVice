namespace PatchVice
{
    using System;
    using System.Drawing;
    using System.IO;
    using System.Windows.Forms;

    // Small pieces that pages and settings share.
    internal static class LocalUi
    {
        public static TextBox ReadOnlyBox()
        {
            TextBox t = new TextBox();
            t.ReadOnly = true;
            return t;
        }

        public static Button CopyButton(TextBox source)
        {
            return Ui.Button("Copy", delegate { if (source.Text.Length > 0) Menus.Copy(source.Text); });
        }

        public static Label Muted(string text)
        {
            Label l = new Label();
            l.Text = text;
            l.Tag = "muted";
            l.AutoSize = true;
            l.MaximumSize = new Size(Dpi.S(900), 0);
            l.Margin = new Padding(0, 2, 0, 6);
            return l;
        }

        public static FlatButton Head(string text, Glyph glyph, bool primary, EventHandler click)
        {
            FlatButton b = new FlatButton(text, glyph);
            b.Primary = primary;
            b.Outline = !primary;
            b.Click += click;
            return b;
        }

        public static NumericUpDown Number(int min, int max, int value, int width)
        {
            NumericUpDown n = new NumericUpDown();
            n.Minimum = min;
            n.Maximum = max;
            n.Value = Math.Max(min, Math.Min(max, value));
            n.Width = Dpi.S(width);
            return n;
        }

        public static string OpenFolder(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && (Directory.Exists(path) || File.Exists(path)))
                {
                    System.Diagnostics.Process.Start(path);
                    return null;
                }
                return "The folder was not found.";
            }
            catch (Exception ex) { return ex.Message; }
        }
    }
}
