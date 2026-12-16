namespace PatchVice
{
    using System;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.Windows.Forms;

    // What a themed scroll bar needs to know about the thing it scrolls.
    public interface IScrollSource
    {
        int ScrollView { get; }
        int ScrollContent { get; }
        int ScrollPos { get; }
        void ScrollTo(int pos);
        bool ScrollShown { get; }
    }

    // The vertical scroll position of a scrolling panel.
    sealed class PanelScroll : IScrollSource
    {
        readonly ScrollableControl target;

        public PanelScroll(ScrollableControl target)
        {
            this.target = target;
        }

        public int ScrollView { get { return target.ClientSize.Height; } }
        public int ScrollContent { get { return target.DisplayRectangle.Height; } }
        public int ScrollPos { get { return -target.AutoScrollPosition.Y; } }
        public bool ScrollShown { get { return target.Visible && target.VerticalScroll.Visible; } }

        public void ScrollTo(int pos)
        {
            target.AutoScrollPosition = new Point(-target.AutoScrollPosition.X, Math.Max(0, pos));
        }
    }

    // A scroll bar in the colours of the theme. It lies over the right edge of what it scrolls: a scrolling panel, which keeps
    // doing the scrolling and whose Windows bar is covered, or a control that scrolls itself. Nothing changes size for it.
    public sealed class ThemedScroll : Control
    {
        readonly Control target;
        readonly IScrollSource source;
        readonly Func<Theme> theme;
        readonly Timer watch = new Timer();
        int seenPos = -1, seenView = -1, seenContent = -1;
        bool hot, dragging;
        int grab;

        ThemedScroll(Control target, IScrollSource source, Func<Theme> theme)
        {
            this.target = target;
            this.source = source;
            this.theme = theme;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            Visible = false;
            // Wheel, keys and code move the content without telling anyone, so the bar looks a few times a second.
            watch.Interval = 60;
            watch.Tick += delegate { Sync(); };
        }

        // Puts a themed bar over the vertical scroll bar of a panel. Safe to call before the panel has a parent.
        public static ThemedScroll Attach(ScrollableControl target, Func<Theme> theme)
        {
            ThemedScroll bar = Attach(target, new PanelScroll(target), theme);
            target.Scroll += delegate { bar.Sync(); };
            return bar;
        }

        // The same for a control that scrolls itself and says where it is.
        public static ThemedScroll Attach(Control target, IScrollSource source, Func<Theme> theme)
        {
            ThemedScroll bar = new ThemedScroll(target, source, theme);
            EventHandler place = delegate { bar.Place(); };
            target.ParentChanged += place;
            target.Resize += place;
            target.Move += place;
            target.VisibleChanged += place;
            target.Disposed += delegate { bar.watch.Stop(); bar.watch.Dispose(); if (!bar.IsDisposed) bar.Dispose(); };
            target.HandleCreated += delegate { bar.Place(); bar.watch.Start(); };
            bar.Place();
            return bar;
        }

        void Place()
        {
            try
            {
                Control p = target.Parent;
                if (p == null || IsDisposed) return;
                if (Parent != p)
                {
                    if (Parent != null) Parent.Controls.Remove(this);
                    p.Controls.Add(this);
                }
                int w = SystemInformation.VerticalScrollBarWidth;
                Bounds = new Rectangle(target.Right - w, target.Top, w, target.Height);
                BringToFront();
                Sync();
            }
            catch (Exception) { }
        }

        void Sync()
        {
            try
            {
                if (IsDisposed || target.IsDisposed) return;
                int pos = source.ScrollPos, view = source.ScrollView, content = source.ScrollContent;
                bool show = source.ScrollShown && content > view;
                if (Visible != show)
                {
                    Visible = show;
                    if (show) { Place(); return; }
                }
                if (pos == seenPos && view == seenView && content == seenContent) return;
                seenPos = pos;
                seenView = view;
                seenContent = content;
                Invalidate();
            }
            catch (Exception) { }
        }

        bool ThumbRect(out Rectangle r)
        {
            int start, length;
            r = Rectangle.Empty;
            if (!ScrollMath.Thumb(Height, source.ScrollView, source.ScrollContent, source.ScrollPos, Dpi.S(28), out start, out length)) return false;
            int w = hot || dragging ? Dpi.S(8) : Dpi.S(5);
            r = new Rectangle(Width - w - Dpi.S(4), start + Dpi.S(2), w, Math.Max(Dpi.S(8), length - Dpi.S(4)));
            return true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme t = theme();
            Graphics g = e.Graphics;
            g.Clear(Under());
            Rectangle r;
            if (!ThumbRect(out r)) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color c = dragging ? t.Accent : hot ? t.AccentHover : t.Text3;
            Draw.Fill(g, new RectangleF(r.X, r.Y, r.Width, r.Height), r.Width / 2f, c);
        }

        // The colour of what the bar lies on, so that it covers the Windows bar without a seam.
        Color Under()
        {
            return target.BackColor.A == 255 && !target.BackColor.IsEmpty ? target.BackColor : theme().Bg;
        }

        void MoveTo(int pos)
        {
            source.ScrollTo(pos);
            Sync();
        }

        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int start, length;
            if (!ScrollMath.Thumb(Height, source.ScrollView, source.ScrollContent, source.ScrollPos, Dpi.S(28), out start, out length)) return;
            if (e.Y >= start && e.Y < start + length)
            {
                dragging = true;
                grab = e.Y - start;
                Capture = true;
                Invalidate();
            }
            else
                // A click beside the thumb moves one page that way.
                MoveTo(source.ScrollPos + (e.Y < start ? -1 : 1) * Math.Max(Dpi.S(40), source.ScrollView - Dpi.S(40)));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!dragging) return;
            int start, length;
            if (!ScrollMath.Thumb(Height, source.ScrollView, source.ScrollContent, source.ScrollPos, Dpi.S(28), out start, out length)) return;
            MoveTo(ScrollMath.Position(Height, source.ScrollView, source.ScrollContent, e.Y - grab, length));
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!dragging) return;
            dragging = false;
            Capture = false;
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            HandledMouseEventArgs h = e as HandledMouseEventArgs;
            if (h != null) h.Handled = true;
            MoveTo(source.ScrollPos - ScrollMath.Wheel(e.Delta, Dpi.S(80)));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { watch.Stop(); watch.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
