namespace PatchVice
{
    using System;
    using System.Windows.Forms;

    // What a page of the new layout gives the shell.
    public interface IShellPage : IThemed
    {
        string Id { get; }
        string Title { get; }
        // Dock=Fill panel.
        Control View { get; }
        // Optional Dock=Top strip above the page; null if none.
        Control Head { get; }

        void Activate(ShellContext ctx, string state);
        void Deactivate();
        string SaveState();
        bool HandleKey(Keys keyData);
        bool FocusSearch();
        // Puts the keyboard focus on the first control of the page.
        void FocusFirst();
        // Reads the state of the window again while the page is shown.
        void RefreshPage();
        void Shot(ShotRequest r);

        event EventHandler StateChanged;
    }

    // Defaults for a page: everything is a no-op. Dock=Fill.
    public abstract class ShellPage : Panel, IShellPage
    {
        protected ShellContext Ctx;
        protected Theme Theme = Theme.Light();

        protected ShellPage()
        {
            Dock = DockStyle.Fill;
            DoubleBuffered = true;
        }

        public abstract string Id { get; }
        public abstract string Title { get; }
        public virtual Control View { get { return this; } }
        public virtual Control Head { get { return null; } }

        public virtual void Activate(ShellContext ctx, string state) { Ctx = ctx; }
        public virtual void Deactivate() { }
        public virtual string SaveState() { return null; }
        public virtual bool HandleKey(Keys keyData) { return false; }
        public virtual bool FocusSearch() { return false; }
        public virtual void FocusFirst() { }
        public virtual void RefreshPage() { }
        public virtual void Shot(ShotRequest r) { }

        public event EventHandler StateChanged;

        protected void RaiseStateChanged()
        {
            EventHandler h = StateChanged;
            if (h != null) h(this, EventArgs.Empty);
        }

        public virtual void ApplyTheme(Theme t)
        {
            Theme = t;
            BackColor = t.Bg;
            ForeColor = t.Text;
            Invalidate();
        }
    }

    public sealed class ShotRequest
    {
        public string Select;
    }

    // What the shell gives every page.
    public sealed class ShellContext
    {
        public Func<Theme> Theme;
        // Place id, state: ShowPlace(id, state, true).
        public Action<string, string> Go;
        public Action<string> Note;
        // A screenshot: no reading of this PC.
        public Func<bool> IsShot;
    }
}

namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Windows.Forms;

    // A control that scrolls what is in it, so the mouse wheel over a child of it can scroll it.
    public interface IScrollHost
    {
        void ScrollBy(int delta);
    }

    // The strip over a page: a title, a line under it and controls at the right.
    public sealed class PageHead : FluentControl
    {
        public string Title = "", Subtitle = "";
        public readonly List<Control> RightSide = new List<Control>();
        // A small chip after the title (Home shows the version in it). Empty for none.
        public string ChipText = "";
        public int ChipTone = Chips.Neutral;

        public void SetChip(string text, int tone)
        {
            text = text ?? "";
            if (ChipText == text && ChipTone == tone) return;
            ChipText = text;
            ChipTone = tone;
            UpdateAccess(); // 1.6.3
            Invalidate();
        }

        // 1.6.3: what the chip means, shown when the mouse rests on it and read out by a screen reader.
        public string ChipTip = "";
        ToolTip tip;
        Rectangle chipAt;
        bool overChip;

        public void SetChipTip(string text)
        {
            ChipTip = text ?? "";
            UpdateAccess();
        }

        void UpdateAccess()
        {
            if (ChipTip.Length == 0) return;
            AccessibleName = Title.Length > 0 ? Title + ", " + ChipText : ChipText;
            AccessibleDescription = ChipTip;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool over = ChipTip.Length > 0 && chipAt.Contains(e.Location);
            if (over != overChip)
            {
                overChip = over;
                if (tip == null) tip = new ToolTip();
                tip.SetToolTip(this, over ? ChipTip : null);
            }
            base.OnMouseMove(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && tip != null) tip.Dispose();
            base.Dispose(disposing);
        }

        public PageHead()
        {
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
            Height = Dpi.S(68);
        }

        public void Set(string title, string subtitle)
        {
            title = title ?? "";
            subtitle = subtitle ?? "";
            if (Title == title && Subtitle == subtitle) return;
            Title = title;
            Subtitle = subtitle;
            UpdateAccess(); // 1.6.3
            Invalidate();
        }

        // Controls at the right, the first one given at the far right.
        public void AddRight(Control c)
        {
            RightSide.Add(c);
            Controls.Add(c);
            PerformLayout();
        }

        public override void ApplyTheme(Theme t)
        {
            base.ApplyTheme(t);
            BackColor = t.Bg;
            foreach (Control c in RightSide) { IThemed th = c as IThemed; if (th != null) th.ApplyTheme(t); }
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            int x = Width - Dpi.S(24);
            foreach (Control c in RightSide)
            {
                if (!c.Visible) continue;
                c.Location = new Point(Math.Max(0, x - c.Width), (Height - c.Height) / 2);
                x -= c.Width + Dpi.S(8);
            }
        }

        int RightEdge
        {
            get
            {
                int x = Width - Dpi.S(24);
                foreach (Control c in RightSide) if (c.Visible) x -= c.Width + Dpi.S(8);
                return x;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(theme.Bg);
            int tw = Math.Max(0, RightEdge - Dpi.S(28));
            Draw.Text(g, Title, Fonts.Title, new Rectangle(Dpi.S(26), Dpi.S(10), tw, Fonts.Title.Height + 2), theme.Text, Draw.Line);
            chipAt = Rectangle.Empty; // 1.6.3
            if (ChipText.Length > 0)
            {
                int cx = Dpi.S(26) + Draw.Measure(Title, Fonts.Title).Width + Dpi.S(10);
                int cy = Dpi.S(10) + (Fonts.Title.Height - Chips.Height) / 2 + 1;
                if (cx + Chips.Width(ChipText) < RightEdge)
                {
                    Chips.Paint(g, theme, ChipText, ChipTone, cx, cy);
                    chipAt = new Rectangle(cx, cy, Chips.Width(ChipText), Chips.Height); // 1.6.3
                }
            }
            Draw.Text(g, Subtitle, Fonts.Ui, new Rectangle(Dpi.S(28), Dpi.S(10) + Fonts.Title.Height + Dpi.S(4), tw, Fonts.Ui.Height + 2), theme.Text2, Draw.Line);
        }
    }

    // A page that scrolls: its children are placed by LayoutContent from the top of the content, moved up by ScrollY.
    public abstract class ScrollPage : ShellPage, IScrollHost
    {
        protected int ScrollY, ContentH;
        readonly HashSet<Control> tracked = new HashSet<Control>();

        // Places the children, starting at -ScrollY, and gives the height of the content.
        protected abstract int LayoutContent();

        public void ScrollBy(int delta)
        {
            int max = Math.Max(0, ContentH - Height);
            int n = Math.Max(0, Math.Min(max, ScrollY - delta / 120 * Dpi.S(60)));
            if (n == ScrollY) return;
            ScrollY = n;
            PerformLayout();
            Invalidate();
        }

        // The wheel over a child of the page scrolls the page.
        protected void Track(Control c)
        {
            if (!tracked.Add(c)) return;
            c.MouseWheel += delegate (object s, MouseEventArgs e)
            {
                HandledMouseEventArgs h = e as HandledMouseEventArgs;
                if (h != null) h.Handled = true;
                ScrollBy(e.Delta);
            };
            foreach (Control k in c.Controls) Track(k);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            ScrollBy(e.Delta);
            base.OnMouseWheel(e);
        }

        public void ResetScroll()
        {
            ScrollY = 0;
            PerformLayout();
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            if (Width <= 0 || Height <= 0) return;
            ContentH = LayoutContent();
            int max = Math.Max(0, ContentH - Height);
            if (ScrollY > max)
            {
                ScrollY = max;
                ContentH = LayoutContent();
            }
            Invalidate();
        }

        protected void PaintScrollBar(Graphics g)
        {
            if (ContentH <= Height) return;
            float track = Height - Dpi.S(16);
            float len = Math.Max(Dpi.S(28), track * Height / ContentH);
            float top = Dpi.S(8) + (track - len) * ScrollY / Math.Max(1, ContentH - Height);
            Draw.Fill(g, new RectangleF(Width - Dpi.S(7), top, Dpi.S(4), len), Dpi.F(2), Theme.Thumb);
        }
    }
}
