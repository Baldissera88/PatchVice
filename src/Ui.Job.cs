namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Windows.Forms;

    public enum ResultKind { Done, Failed, Info }

    // A button in a result banner: the way on from the result (Open folder, Open in ..., the next step).
    public sealed class ResultAction
    {
        public readonly string Text;
        public readonly Glyph Glyph;
        public readonly Action Click;

        public ResultAction(string text, Action click) : this(text, Glyph.None, click) { }

        public ResultAction(string text, Glyph glyph, Action click)
        {
            Text = text;
            Glyph = glyph;
            Click = click;
        }
    }

    // The same result strip on every page: under the page head, a line that says how a job ended (green for done, red for
    // failed, amber for a note), what to do when it failed, and up to two buttons to go on. Close removes it.
    public sealed class ResultBanner : Panel, IThemed
    {
        Theme theme = Theme.Light();
        ResultKind kind;
        string title = "", detail = "";
        readonly List<FlatButton> buttons = new List<FlatButton>();
        readonly FlatButton close = new FlatButton("", Glyph.Close);

        static int Side { get { return Dpi.S(26); } }

        public ResultBanner()
        {
            Dock = DockStyle.Top;
            Visible = false;
            Height = Dpi.S(56);
            DoubleBuffered = true;
            AccessibleName = "Result";
            AccessibleRole = AccessibleRole.Alert;
            close.Compact = true;
            close.AccessibleName = "Close the result";
            close.Click += delegate { Clear(); };
            Controls.Add(close);
            Resize += delegate { Relayout(); };
        }

        public ResultKind Kind { get { return kind; } }
        public string Title { get { return title; } }
        public string Detail { get { return detail; } }
        public bool Showing { get { return Visible; } }

        public void Clear()
        {
            if (!Visible && buttons.Count == 0) return;
            foreach (FlatButton b in buttons) { Controls.Remove(b); b.Dispose(); }
            buttons.Clear();
            title = detail = "";
            Visible = false;
        }

        public void Show(ResultKind k, string headline, string todo, params ResultAction[] actions)
        {
            foreach (FlatButton b in buttons) { Controls.Remove(b); b.Dispose(); }
            buttons.Clear();
            kind = k;
            title = headline ?? "";
            detail = todo ?? "";
            AccessibleDescription = (title + " " + detail).Trim();
            int n = 0;
            if (actions != null)
                foreach (ResultAction a in actions)
                {
                    if (a == null || n >= 3) continue;
                    ResultAction act = a;
                    FlatButton b = new FlatButton(a.Text, a.Glyph);
                    b.Outline = true;
                    b.Primary = n == 0 && k == ResultKind.Done;
                    b.Click += delegate { if (act.Click != null) Safe.Run(act.Click); };
                    b.ApplyTheme(theme);
                    buttons.Add(b);
                    Controls.Add(b);
                    n++;
                }
            Visible = true;
            Relayout();
            Invalidate();
        }

        Color Edge { get { return kind == ResultKind.Done ? theme.OkFg : kind == ResultKind.Failed ? theme.ErrFg : theme.WarnFg; } }

        Color Back
        {
            get
            {
                if (kind == ResultKind.Done) return Theme.Mix(theme.Bg, theme.OkFg, theme.IsDark ? 0.16f : 0.10f);
                return kind == ResultKind.Failed ? theme.ErrBg : theme.WarnBg;
            }
        }

        int TextLeft { get { return Side + Dpi.S(46); } }

        int ButtonsWidth
        {
            get
            {
                int w = 0;
                foreach (FlatButton b in buttons) w += b.Width + Dpi.S(8);
                return w;
            }
        }

        Rectangle TextArea()
        {
            int right = Width - Side - Dpi.S(40) - ButtonsWidth;
            return new Rectangle(TextLeft, 0, Math.Max(Dpi.S(80), right - TextLeft), 0);
        }

        // The text decides the height: a headline and a second line that may wrap.
        void Relayout()
        {
            if (!Visible || Width <= 0) return;
            Rectangle ta = TextArea();
            Size hs = TextRenderer.MeasureText(title, Fonts.UiSemibold, new Size(ta.Width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
            int h = hs.Height;
            if (detail.Length > 0)
                h += Dpi.S(2) + TextRenderer.MeasureText(detail, Fonts.Ui, new Size(ta.Width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding).Height;
            int total = Math.Max(Dpi.S(52), h + Dpi.S(26));
            if (Height != total) Height = total;
            int right = Width - Side - Dpi.S(8);
            close.Location = new Point(right - close.Width, Dpi.S(5) + (Height - Dpi.S(10) - close.Height) / 2);
            right = close.Left - Dpi.S(8);
            for (int i = buttons.Count - 1; i >= 0; i--)
            {
                FlatButton b = buttons[i];
                b.Location = new Point(right - b.Width, Dpi.S(5) + (Height - Dpi.S(10) - b.Height) / 2);
                right = b.Left - Dpi.S(8);
            }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(theme.Bg);
            if (!Visible) return;
            RectangleF r = new RectangleF(Side, Dpi.S(5), Width - 2 * Side, Height - Dpi.S(10));
            float rad = Dpi.F(6);
            Draw.Fill(g, r, rad, Back);
            using (SolidBrush eb = new SolidBrush(Edge))
                g.FillRectangle(eb, r.X, r.Y + rad, Dpi.F(4), r.Height - 2 * rad);
            int gs = Dpi.S(20);
            Glyph gl = kind == ResultKind.Done ? Glyph.Check : kind == ResultKind.Failed ? Glyph.Warning : Glyph.Info;
            Draw.Icon(g, gl, new RectangleF(Side + Dpi.S(16), r.Y + Dpi.S(11), gs, gs), Edge);
            Rectangle ta = TextArea();
            int top = (int)r.Y + Dpi.S(10);
            Size hs = TextRenderer.MeasureText(title, Fonts.UiSemibold, new Size(ta.Width, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, title, Fonts.UiSemibold, new Rectangle(ta.X, top, ta.Width, hs.Height), theme.Text, TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
            if (detail.Length > 0)
                TextRenderer.DrawText(g, detail, Fonts.Ui, new Rectangle(ta.X, top + hs.Height + Dpi.S(2), ta.Width, Height), theme.Text2, TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
        }

        public void ApplyTheme(Theme t)
        {
            theme = t;
            BackColor = t.Bg;
            close.ApplyTheme(t);
            foreach (FlatButton b in buttons) b.ApplyTheme(t);
            Relayout();
            Invalidate(true);
        }
    }

    public static class ResultActions
    {
        // Opens a folder, or shows a file selected in its folder. Null when it worked, else a sentence for the banner.
        public static string Reveal(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return "There is no folder to open.";
                if (System.IO.File.Exists(path)) { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + path + "\""); return null; }
                if (System.IO.Directory.Exists(path)) { System.Diagnostics.Process.Start("explorer.exe", "\"" + path + "\""); return null; }
                return "The folder was not found: " + path;
            }
            catch (Exception ex) { return ex.Message; }
        }

        // Opens a file with the program Windows has for it.
        public static string Launch(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return "The file was not found: " + path;
                System.Diagnostics.Process.Start(path);
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }
    }

    // Remembers which button was pressed last, so that a job can show its busy label on the button that started it.
    public static class ButtonPress
    {
        static Control last;
        static int at;
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, object> hooked = new System.Runtime.CompilerServices.ConditionalWeakTable<Control, object>();

        static void Note(object sender, EventArgs e)
        {
            last = sender as Control;
            at = Environment.TickCount;
        }

        // Listens on every button under root, and on those added later.
        public static void Hook(Control root)
        {
            if (root == null) return;
            object o;
            if (!hooked.TryGetValue(root, out o))
            {
                hooked.Add(root, new object());
                if (root is Button || root is FlatButton)
                {
                    root.MouseDown += Note;
                    root.KeyDown += delegate (object s, KeyEventArgs a) { if (a.KeyCode == Keys.Space || a.KeyCode == Keys.Enter) Note(s, a); };
                }
                else root.ControlAdded += delegate (object s, ControlEventArgs a) { Hook(a.Control); };
            }
            foreach (Control c in root.Controls) Hook(c);
        }

        // The button that was pressed in the last 3 seconds under one of the roots, or null.
        public static Control Recent(params Control[] roots)
        {
            if (last == null || unchecked(Environment.TickCount - at) > 3000 || last.IsDisposed) return null;
            foreach (Control r in roots)
                if (r != null && (r == last.Parent || r.Contains(last))) return last;
            return null;
        }
    }

    // While a job of a page runs: the button that started it shows the busy label, and the controls that would get in the way
    // are turned off. Lists, labels and read-only text stay as they are, so the page can still be read and scrolled.
    public sealed class BusyGuard
    {
        readonly List<Control> turnedOff = new List<Control>();
        readonly List<TextBoxBase> madeReadOnly = new List<TextBoxBase>();
        readonly List<DataGridView> madeReadOnlyGrids = new List<DataGridView>();
        Control starter;
        string starterText;
        Timer spin;
        int frame;

        // Dots that grow and shrink after the label. Plain dots draw in every font, also where symbol glyphs are missing.
        static readonly string[] Frames = { ".", "..", "...", ".." };

        Control keep;

        // keep: a part of the page that stays as it is (the progress view of Publish, with its own Cancel).
        public static BusyGuard Start(Control starter, string label, Control keep, params Control[] roots)
        {
            BusyGuard g = new BusyGuard();
            g.keep = keep;
            FlatButton fb = starter as FlatButton;
            Button b = starter as Button;
            if (fb != null) { g.starter = fb; fb.StartWork(label); }
            else if (b != null)
            {
                g.starter = b;
                g.starterText = b.Text;
                g.Spin(b, label);
                b.Enabled = false;
            }
            foreach (Control r in roots) g.Walk(r);
            return g;
        }

        void Spin(Button b, string label)
        {
            string baseText = (label ?? "").TrimEnd('\u2026', '.', ' ');
            b.Text = baseText + Frames[0];
            spin = new Timer();
            spin.Interval = 350;
            spin.Tick += delegate
            {
                frame = (frame + 1) % Frames.Length;
                b.Text = baseText + Frames[frame];
            };
            spin.Start();
        }

        void Walk(Control c)
        {
            if (c == null) return;
            foreach (Control k in c.Controls)
            {
                if (k == starter || k == keep) continue;
                TextBoxBase tb = k as TextBoxBase;
                if (tb != null)
                {
                    if (!tb.ReadOnly) { tb.ReadOnly = true; madeReadOnly.Add(tb); }
                    continue;
                }
                DataGridView dg = k as DataGridView;
                if (dg != null)
                {
                    // The grid stays readable and scrolls, but no cell can be changed meanwhile.
                    if (!dg.ReadOnly) { dg.ReadOnly = true; madeReadOnlyGrids.Add(dg); }
                    continue;
                }
                bool input = k is ButtonBase || k is FlatButton || k is FluentButton || k is ComboBox || k is NumericUpDown || k is DateTimePicker
                    || k is FluentToggle || k is Segmented;
                if (input)
                {
                    if (k.Enabled) { k.Enabled = false; turnedOff.Add(k); }
                    continue;
                }
                // The result banner keeps its buttons, they are the way on from the last job.
                if (k is ResultBanner || k is ListView || k is ListBox) continue;
                Walk(k);
            }
        }

        public void Release()
        {
            if (spin != null) { spin.Stop(); spin.Dispose(); spin = null; }
            FlatButton fb = starter as FlatButton;
            Button b = starter as Button;
            if (fb != null) fb.StopWork();
            else if (b != null && !b.IsDisposed) { b.Text = starterText; b.Enabled = true; }
            starter = null;
            foreach (Control c in turnedOff) if (!c.IsDisposed) c.Enabled = true;
            foreach (TextBoxBase t in madeReadOnly) if (!t.IsDisposed) t.ReadOnly = false;
            foreach (DataGridView dg in madeReadOnlyGrids) if (!dg.IsDisposed) dg.ReadOnly = false;
            madeReadOnlyGrids.Clear();
            turnedOff.Clear();
            madeReadOnly.Clear();
        }
    }
}
