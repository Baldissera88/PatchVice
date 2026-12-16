namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Drawing;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Windows.Forms;

    public sealed class NotesView : FluentControl
    {
        sealed class Piece
        {
            public string Text;
            public Font Font;
            public int Tone;
            public Rectangle Bounds;
            public string Url;
        }

        static readonly Regex RxToken = new Regex(@"\S+|\s+");
        const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoClipping;
        readonly List<Piece> pieces = new List<Piece>();
        readonly Dictionary<Font, Dictionary<string, int>> widths = new Dictionary<Font, Dictionary<string, int>>();
        List<NoteBlock> blocks = new List<NoteBlock>();
        string source = "";
        int laidOut = -1;
        string hotUrl;
        Font h1, h2;

        public NotesView()
        {
            TabStop = true;
        }

        public string Markdown
        {
            get { return source; }
            set
            {
                source = value ?? "";
                blocks = ReleaseNotes.Parse(source);
                laidOut = -1;
                LayoutNotes();
            }
        }

        Font H1
        {
            get { return h1 ?? (h1 = new Font(Fonts.UiSemibold.FontFamily, 13f, Fonts.UiSemibold.Style)); }
        }

        Font H2
        {
            get { return h2 ?? (h2 = new Font(Fonts.UiSemibold.FontFamily, 10.5f, Fonts.UiSemibold.Style)); }
        }

        // The heading fonts are this view's own; What's new makes one view for each version.
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (h1 != null) { h1.Dispose(); h1 = null; }
                if (h2 != null) { h2.Dispose(); h2 = null; }
                widths.Clear();
            }
            base.Dispose(disposing);
        }

        int TextWidth(string s, Font f)
        {
            Dictionary<string, int> d;
            if (!widths.TryGetValue(f, out d)) { d = new Dictionary<string, int>(StringComparer.Ordinal); widths[f] = d; }
            int w;
            if (!d.TryGetValue(s, out w))
            {
                w = s == " " ? Draw.Measure("a a", f).Width - Draw.Measure("aa", f).Width : Draw.Measure(s, f).Width;
                d[s] = w;
            }
            return w;
        }

        static int LineHeight(Font f)
        {
            return f.Height + Dpi.S(4);
        }

        public void LayoutNotes()
        {
            int w = ClientSize.Width;
            if (w <= 0) return;
            pieces.Clear();
            int y = Dpi.S(2);
            bool first = true;
            NoteKind prev = NoteKind.Paragraph;
            foreach (NoteBlock b in blocks)
            {
                if (!first && prev == NoteKind.Row && b.Kind != NoteKind.Row) y += Dpi.S(8);
                switch (b.Kind)
                {
                    case NoteKind.Heading:
                        if (!first) y += Dpi.S(20);
                        y = Flow(b.Runs, 0, w, y, H1, 0, true) + Dpi.S(6);
                        break;
                    case NoteKind.Subheading:
                        if (!first) y += Dpi.S(10);
                        y = Flow(b.Runs, 0, w, y, H2, 0, true) + Dpi.S(4);
                        break;
                    case NoteKind.Paragraph:
                        y = Flow(b.Runs, 0, w, y, Fonts.Ui, 0, false) + Dpi.S(8);
                        break;
                    case NoteKind.Bullet:
                        {
                            int indent = Dpi.S(20) * (b.Depth + 1);
                            Piece dot = new Piece();
                            dot.Text = b.Depth == 0 ? ((char)0x2022).ToString() : ((char)0x2013).ToString();
                            dot.Font = Fonts.Ui;
                            dot.Tone = 1;
                            dot.Bounds = new Rectangle(indent - Dpi.S(14), y, Dpi.S(12), LineHeight(Fonts.Ui));
                            pieces.Add(dot);
                            y = Flow(b.Runs, indent, w - indent, y, Fonts.Ui, 0, false) + Dpi.S(4);
                            break;
                        }
                    case NoteKind.Row:
                        {
                            int col = Math.Min(Dpi.S(150), w / 3);
                            int y1 = Flow(b.Cells[0], 0, col - Dpi.S(8), y, Fonts.Ui, 1, false);
                            List<NoteRun> rest = new List<NoteRun>();
                            for (int k = 1; k < b.Cells.Count; k++)
                            {
                                if (k > 1) { NoteRun gap = new NoteRun(); gap.Text = "   "; rest.Add(gap); }
                                rest.AddRange(b.Cells[k]);
                            }
                            int y2 = rest.Count > 0 ? Flow(rest, col, w - col, y, Fonts.Ui, 0, false) : y1;
                            y = Math.Max(y1, y2) + Dpi.S(2);
                            break;
                        }
                    case NoteKind.Code:
                        foreach (string line in b.Lines)
                        {
                            Piece p = new Piece();
                            p.Text = line;
                            p.Font = Fonts.MonoSmall;
                            p.Tone = 1;
                            p.Bounds = new Rectangle(Dpi.S(12), y, Math.Max(1, TextWidth(line.Length == 0 ? " " : line, Fonts.MonoSmall) + 2), LineHeight(Fonts.MonoSmall));
                            pieces.Add(p);
                            y += LineHeight(Fonts.MonoSmall);
                        }
                        y += Dpi.S(8);
                        break;
                }
                first = false;
                prev = b.Kind;
            }
            laidOut = w;
            int h = y + Dpi.S(6);
            if (Height != h) Height = h;
            Invalidate();
        }

        // Lays the words of the runs out from left to right, from x0, and wraps at x0 + width. The text is left aligned and the gaps
        // between words are the gaps of the font: all the words of a run on one line are drawn as one piece of text.
        int Flow(List<NoteRun> runs, int x0, int width, int y, Font baseFont, int tone, bool heading)
        {
            int line = LineHeight(baseFont);
            int x = x0;
            bool space = false;
            Piece cur = null;
            foreach (NoteRun r in runs)
            {
                Font f = r.Code ? Fonts.MonoSmall : r.Bold && !heading ? Fonts.UiSemibold : baseFont;
                int t = r.Url != null ? 2 : tone;
                foreach (Match m in RxToken.Matches(r.Text ?? ""))
                {
                    if (char.IsWhiteSpace(m.Value[0])) { space = true; continue; }
                    // A word wider than the line (a long path or address) is broken where it must, so no part is cut off.
                    List<string> parts;
                    if (TextWidth(m.Value, f) > width) parts = BreakWord(m.Value, width, delegate (string part) { return TextWidth(part, f); });
                    else parts = new List<string> { m.Value };
                    for (int k = 0; k < parts.Count; k++)
                    {
                        string tok = parts[k];
                        int tw = TextWidth(tok, f);
                        int gap = space && x > x0 ? TextWidth(" ", f) : 0;
                        space = false;
                        if ((k > 0 || x + gap + tw > x0 + width) && x > x0)
                        {
                            y += line;
                            x = x0;
                            gap = 0;
                            cur = null;
                        }
                        if (cur != null && gap > 0 && cur.Font == f && cur.Tone == t && cur.Url == r.Url)
                        {
                            cur.Text += " " + tok;
                            cur.Bounds.Width += gap + tw;
                        }
                        else
                        {
                            cur = new Piece();
                            cur.Text = tok;
                            cur.Font = f;
                            cur.Tone = t;
                            cur.Url = r.Url;
                            cur.Bounds = new Rectangle(x + gap, y, tw + 1, line);
                            pieces.Add(cur);
                        }
                        x += gap + tw;
                    }
                }
            }
            return y + line;
        }

        // Breaks a word that is wider than width into parts that each fit, at least one character each.
        public static List<string> BreakWord(string word, int width, Func<string, int> measure)
        {
            List<string> parts = new List<string>();
            int start = 0;
            while (start < word.Length)
            {
                int len = 1;
                while (start + len < word.Length && measure(word.Substring(start, len + 1)) <= width) len++;
                parts.Add(word.Substring(start, len));
                start += len;
            }
            return parts;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (ClientSize.Width != laidOut) LayoutNotes();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Surface);
            Rectangle clip = e.ClipRectangle;
            foreach (Piece p in pieces)
            {
                if (p.Bounds.Bottom < clip.Top || p.Bounds.Top > clip.Bottom) continue;
                Color c = p.Tone == 1 ? theme.Text2 : p.Tone == 2 ? theme.Accent : theme.Text;
                TextRenderer.DrawText(g, p.Text, p.Font, p.Bounds, c, Flags);
                if (p.Url != null && p.Url == hotUrl)
                    using (Pen pen = new Pen(c)) g.DrawLine(pen, p.Bounds.Left, p.Bounds.Bottom - Dpi.S(4), p.Bounds.Right - 1, p.Bounds.Bottom - Dpi.S(4));
            }
        }

        string UrlAt(Point pt)
        {
            foreach (Piece p in pieces)
                if (p.Url != null && p.Bounds.Contains(pt)) return p.Url;
            return null;
        }

        static bool IsWebLink(string url)
        {
            return url != null && (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            string u = UrlAt(e.Location);
            if (!IsWebLink(u)) u = null;
            if (u == hotUrl) return;
            hotUrl = u;
            Cursor = u != null ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hotUrl == null) return;
            hotUrl = null;
            Cursor = Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            Focus();
            string u = UrlAt(e.Location);
            if (e.Button == MouseButtons.Left && IsWebLink(u)) try { Process.Start(u); } catch (Exception) { }
        }

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Up:
                case Keys.Down:
                case Keys.PageUp:
                case Keys.PageDown:
                case Keys.Home:
                case Keys.End:
                    return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            ScrollableControl host = Parent as ScrollableControl;
            if (e.Control && e.KeyCode == Keys.C)
            {
                try { Clipboard.SetText(source); } catch (Exception) { }
                e.Handled = true;
                return;
            }
            if (host == null) return;
            int page = Math.Max(Dpi.S(40), host.ClientSize.Height - Dpi.S(40));
            int step = Dpi.S(40);
            int top = -host.AutoScrollPosition.Y;
            switch (e.KeyCode)
            {
                case Keys.Up: top -= step; break;
                case Keys.Down: top += step; break;
                case Keys.PageUp: top -= page; break;
                case Keys.PageDown: top += page; break;
                case Keys.Home: top = 0; break;
                case Keys.End: top = Height; break;
                default: return;
            }
            host.AutoScrollPosition = new Point(0, Math.Max(0, top));
            e.Handled = true;
        }
    }

    public sealed class InfoBar : FluentControl
    {
        public readonly FlatButton Action;
        readonly FlatButton dismiss;
        string message = "";

        public InfoBar()
        {
            Action = new FlatButton("What's new", Glyph.None);
            Action.Outline = true;
            dismiss = new FlatButton("", Glyph.Close);
            dismiss.Click += delegate { Visible = false; };
            Controls.Add(Action);
            Controls.Add(dismiss);
            Height = Dpi.S(48);
        }

        public string Message
        {
            get { return message; }
            set { message = value ?? ""; Invalidate(); }
        }

        public void SetTips(ToolTip tips)
        {
            tips.SetToolTip(dismiss, "Close");
        }

        public override void ApplyTheme(Theme t)
        {
            base.ApplyTheme(t);
            BackColor = t.AccentSoft;
            Action.ApplyTheme(t);
            dismiss.ApplyTheme(t);
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            if (Action == null || dismiss == null) return;
            int h = Height - 1;
            dismiss.Location = new Point(Width - Dpi.S(12) - dismiss.Width, (h - dismiss.Height) / 2);
            Action.Location = new Point(dismiss.Left - Dpi.S(8) - Action.Width, (h - Action.Height) / 2);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(theme.AccentSoft);
            int s = Dpi.S(18);
            int h = Height - 1;
            Draw.Icon(g, Glyph.Info, new RectangleF(Dpi.S(20), (h - s) / 2f, s, s), theme.Accent);
            int x = Dpi.S(50);
            int right = Action != null ? Action.Left : Width;
            Draw.Text(g, message, Fonts.Ui, new Rectangle(x, 0, Math.Max(0, right - Dpi.S(12) - x), h), theme.Text, Draw.Line);
            using (Pen p = new Pen(theme.Divider)) g.DrawLine(p, 0, Height - 1, Width, Height - 1);
        }
    }

    // A paragraph of text above the cards of a page.
    public sealed class IntroText : FluentControl, IMeasured
    {
        public IntroText(string text)
        {
            Text = text ?? "";
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
        }

        public int Measure(int width)
        {
            return Draw.WrapHeight(Text, Fonts.Ui, Math.Max(Dpi.S(80), width - Dpi.S(4))) + Dpi.S(6);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Surface);
            Draw.Text(e.Graphics, Text, Fonts.Ui, new Rectangle(Dpi.S(2), 0, Math.Max(0, Width - Dpi.S(4)), Height), theme.Text2, Draw.Wrap);
        }
    }

    // What's new: a title, a line of text, and each version in its own card, newest first, like the version list of TrackVice.
    public sealed class NotesForm : PageForm
    {
        public NotesForm(Theme t, string caption, string title, string text, string notes) : base(caption, t)
        {
            Size = new Size(Dpi.S(720), Dpi.S(660));
            Add(new SectionTitle(title));
            if (!string.IsNullOrEmpty(text)) Add(new IntroText(text));
            List<ReleaseNotes.NoteVersion> list = ReleaseNotes.Versions(notes, AppInfo.Version);
            if (list.Count == 0) { Add(new NotesCard(notes)); return; }
            // A window can only be so tall (32,767 pixels), and the whole changelog is taller than that: the newest versions are
            // shown, and the rest are one click away.
            int shown = Math.Min(list.Count, MaxVersions);
            for (int i = 0; i < shown; i++)
            {
                ReleaseNotes.NoteVersion v = list[i];
                Add(new SectionTitle(v.Title + (v.Current ? " (this version)" : "")));
                Add(new NotesCard(v.Body, v.Date));
            }
            if (list.Count > shown)
            {
                Add(new SectionTitle("Older versions"));
                Add(new NotesCard(OlderText(list.Count - shown)));
            }
        }

        public const int MaxVersions = 6;

        public static string OlderText(int count)
        {
            return (count == 1 ? "1 older version is" : count + " older versions are") + " in the [changelog on GitHub](" + Feedback.RepoUrl + "/blob/main/CHANGELOG.md).";
        }

        // Docked from the right, after Close: the first one given ends up next to Close.
        public FlatButton AddButton(string text, DialogResult result, bool primary)
        {
            return Footer(text, primary, delegate { DialogResult = result; Close(); });
        }
    }
}
