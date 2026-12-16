namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.Windows.Forms;

    // What a screen reader sees of a control PatchVice paints itself: its role, state and value, and for a row of
    // choices (tabs, segments, settings subjects, themes) each choice as an item that can be selected.
    public sealed class PaintedAccessible : Control.ControlAccessibleObject
    {
        readonly Control owner;
        readonly AccessibleRole role;
        public Func<AccessibleStates> States;
        public Func<string> ValueText;
        public MethodInvoker Act;
        public string ActName = "Press";
        public Func<int> Count;
        public Func<int, string> ItemName;
        public Func<int, Rectangle> ItemBounds;
        public Func<int, bool> ItemSelected;
        public Action<int> Pick;
        public AccessibleRole ItemRole = AccessibleRole.ListItem;
        // The item the arrow keys are on, when that is not the selected one (null: the selected item has the focus).
        public Func<int> FocusedItem;

        public PaintedAccessible(Control owner, AccessibleRole role) : base(owner)
        {
            this.owner = owner;
            this.role = role;
        }

        public override AccessibleRole Role
        {
            get { return owner.AccessibleRole != AccessibleRole.Default ? owner.AccessibleRole : role; }
        }

        public override AccessibleStates State
        {
            get
            {
                AccessibleStates s = base.State;
                try { if (States != null) s |= States(); }
                catch (Exception) { }
                return s;
            }
        }

        public override string Value
        {
            get
            {
                try { if (ValueText != null) return ValueText(); }
                catch (Exception) { }
                return base.Value;
            }
            set { base.Value = value; }
        }

        public override string DefaultAction
        {
            get { return Act != null ? ActName : base.DefaultAction; }
        }

        public override void DoDefaultAction()
        {
            if (Act != null) Safe.Run(delegate { Act(); });
            else base.DoDefaultAction();
        }

        int Items
        {
            get
            {
                try { return Count != null ? Count() : -1; }
                catch (Exception) { return 0; }
            }
        }

        bool HasFocus(int i, bool on)
        {
            if (FocusedItem == null) return on;
            try { return FocusedItem() == i; }
            catch (Exception) { return on; }
        }

        public override AccessibleObject GetFocused()
        {
            if (FocusedItem == null || !owner.Focused) return base.GetFocused();
            int i;
            try { i = FocusedItem(); }
            catch (Exception) { return base.GetFocused(); }
            return i >= 0 && i < Items ? new Item(this, i) : base.GetFocused();
        }

        public override int GetChildCount()
        {
            return Count != null ? Items : base.GetChildCount();
        }

        public override AccessibleObject GetChild(int index)
        {
            if (Count == null) return base.GetChild(index);
            return index >= 0 && index < Items ? new Item(this, index) : null;
        }

        sealed class Item : AccessibleObject
        {
            readonly PaintedAccessible list;
            readonly int i;

            public Item(PaintedAccessible list, int i)
            {
                this.list = list;
                this.i = i;
            }

            bool On
            {
                get
                {
                    try { return list.ItemSelected != null && list.ItemSelected(i); }
                    catch (Exception) { return false; }
                }
            }

            public override string Name
            {
                get
                {
                    try { return list.ItemName != null ? list.ItemName(i) : ""; }
                    catch (Exception) { return ""; }
                }
                set { }
            }

            public override AccessibleRole Role { get { return list.ItemRole; } }
            public override AccessibleObject Parent { get { return list; } }

            public override AccessibleStates State
            {
                get
                {
                    AccessibleStates s = AccessibleStates.Selectable | AccessibleStates.Focusable;
                    if (On) s |= list.ItemRole == AccessibleRole.RadioButton || list.ItemRole == AccessibleRole.CheckButton ? AccessibleStates.Checked : AccessibleStates.Selected;
                    if (list.owner.Focused && list.HasFocus(i, On)) s |= AccessibleStates.Focused;
                    return s;
                }
            }

            public override Rectangle Bounds
            {
                get
                {
                    try { return list.ItemBounds != null && list.owner.IsHandleCreated ? list.owner.RectangleToScreen(list.ItemBounds(i)) : Rectangle.Empty; }
                    catch (Exception) { return Rectangle.Empty; }
                }
            }

            public override string DefaultAction { get { return "Select"; } }

            public override void DoDefaultAction()
            {
                if (list.Pick != null) Safe.Run(delegate { list.Pick(i); });
            }

            public override void Select(AccessibleSelection flags)
            {
                if ((flags & (AccessibleSelection.TakeSelection | AccessibleSelection.AddSelection)) != 0) DoDefaultAction();
                if ((flags & AccessibleSelection.TakeFocus) != 0) list.owner.Focus();
            }
        }
    }

    // The sidebar: the pages in groups, then Settings, Help and Fold at the bottom.
    public sealed class ShellSidebar : FlatControl
    {
        sealed class Item
        {
            public string Id, Label, Key, Problem;
            public Glyph Glyph;
            // The page, or null for Help and Fold.
            public PageInfo Info;
            public bool Bottom;
        }

        // A row of the middle zone: a group label (It null) or an item. Top is in content coordinates.
        sealed class Entry
        {
            public Item It;
            public string Text;
            public int Top, H;
        }

        public const string HelpId = "help", FoldId = "fold";

        readonly List<Item> items = new List<Item>();
        readonly List<Entry> middle = new List<Entry>();
        readonly ToolTip tip = new ToolTip();
        string selected = PageIds.Home;
        int hotRow = -1, cursor, rowH, scrollY, middleH;
        bool folded, labels = true, scrolls;
        bool dragging;
        int grab;
        public event Action<string> Picked;
        // The pages that have a job running: a pulsing dot beside them, also when another page shows.
        readonly HashSet<string> busyPages = new HashSet<string>();
        readonly Timer pulse = new Timer();
        int pulsePhase;

        public void SetBusyPages(IEnumerable<string> ids)
        {
            busyPages.Clear();
            if (ids != null) foreach (string id in ids) busyPages.Add(id);
            if (busyPages.Count > 0) { if (!pulse.Enabled) pulse.Start(); }
            else pulse.Stop();
            Invalidate();
        }

        public ShellSidebar()
        {
            pulse.Interval = 120;
            pulse.Tick += delegate { pulsePhase++; Invalidate(); };
            TabStop = true;
            Cursor = Cursors.Hand;
            AccessibleName = "Main";
            Dock = DockStyle.Left;
            Width = OpenWidth;
            rowH = Dpi.S(36);
            Build();
        }

        public static int OpenWidth { get { return Dpi.S(212); } }
        public static int FoldedWidth { get { return Dpi.S(56); } }

        // Makes the rows again from the registry: after a policy changed or a page turned out to be missing.
        public void Build()
        {
            items.Clear();
            foreach (PageInfo p in PageRegistry.All)
            {
                if (PageRegistry.HiddenByPolicy(p)) continue;
                Item i = new Item();
                i.Id = p.Id;
                i.Label = p.Title;
                i.Key = p.Keys;
                i.Glyph = p.Glyph;
                i.Info = p;
                i.Bottom = p.Group == PageGroups.Bottom;
                i.Problem = PageRegistry.Problem(p);
                items.Add(i);
            }
            Item help = new Item();
            help.Id = HelpId;
            help.Label = "Help";
            help.Key = "F1";
            help.Glyph = Glyph.Help;
            help.Bottom = true;
            items.Add(help);
            Item fold = new Item();
            fold.Id = FoldId;
            fold.Label = "Fold to icons";
            fold.Key = "Ctrl+B";
            fold.Glyph = Glyph.Back;
            fold.Bottom = true;
            items.Add(fold);
            LayoutRows();
            Invalidate();
        }

        public bool Folded
        {
            get { return folded; }
            set
            {
                if (folded == value && Width == (value ? FoldedWidth : OpenWidth)) return;
                folded = value;
                Width = folded ? FoldedWidth : OpenWidth;
                FitHeight();
                Invalidate();
            }
        }

        public string Selected
        {
            get { return selected; }
            set { if (selected == value) return; selected = value; EnsureVisible(selected); Invalidate(); }
        }

        public bool LabelsShown { get { return labels && !folded; } }
        public bool Scrolls { get { return scrolls; } }
        public int RowHeight { get { return rowH; } }

        // Row height, group labels and scrolling for the height of the window (SidebarFit).
        public void FitHeight()
        {
            int h;
            bool lab, sc;
            SidebarFit.Fit(Height, Dpi.Scale, folded, out h, out lab, out sc);
            if (h == rowH && lab == labels && sc == scrolls && middle.Count > 0) return;
            rowH = h;
            labels = lab;
            scrolls = sc;
            LayoutRows();
            Invalidate();
        }

        int FirstTop { get { return Dpi.S(14) + Dpi.S(28) + Dpi.S(10); } }
        int LabelGap { get { return Dpi.S(26); } }
        int BottomCount { get { int n = 0; foreach (Item i in items) if (i.Bottom) n++; return n; } }
        int ViewBottom { get { return Height - Dpi.S(10) - BottomCount * rowH; } }
        int ViewHeight { get { return Math.Max(0, ViewBottom - FirstTop); } }

        void LayoutRows()
        {
            middle.Clear();
            int y = 0;
            string group = null;
            bool showLabels = labels && !folded;
            foreach (Item it in items)
            {
                if (it.Bottom) continue;
                if (it.Info != null && it.Info.Group != group)
                {
                    bool first = group == null;
                    group = it.Info.Group;
                    int gap = showLabels ? LabelGap : (first ? 0 : Dpi.S(8));
                    if (gap > 0)
                    {
                        Entry l = new Entry();
                        l.Text = showLabels ? group.ToUpperInvariant() : null;
                        l.Top = y;
                        l.H = gap;
                        middle.Add(l);
                        y += gap;
                    }
                }
                Entry e = new Entry();
                e.It = it;
                e.Top = y;
                e.H = rowH;
                middle.Add(e);
                y += rowH;
            }
            middleH = y;
            int max = Math.Max(0, middleH - ViewHeight);
            if (scrollY > max) scrollY = max;
            if (!scrolls) scrollY = 0;
        }

        List<Item> Shown()
        {
            return items;
        }

        Rectangle RowRect(Item it)
        {
            if (it.Bottom)
            {
                int n = 0;
                foreach (Item k in items)
                {
                    if (!k.Bottom) continue;
                    if (k == it) break;
                    n++;
                }
                int top = ViewBottom + n * rowH;
                return new Rectangle(Dpi.S(8), top, Math.Max(0, Width - Dpi.S(16)), rowH - Dpi.S(4));
            }
            foreach (Entry e in middle)
                if (e.It == it)
                    return new Rectangle(Dpi.S(8), FirstTop + e.Top - scrollY, Math.Max(0, Width - Dpi.S(16)), rowH - Dpi.S(4));
            return Rectangle.Empty;
        }

        bool InView(Rectangle r, Item it)
        {
            if (it.Bottom) return true;
            return r.Bottom > FirstTop && r.Top < ViewBottom;
        }

        public Rectangle BoundsOf(string id)
        {
            foreach (Item it in items) if (it.Id == id) return RowRect(it);
            return Rectangle.Empty;
        }

        Item ItemAt(Point p)
        {
            foreach (Item it in items)
            {
                Rectangle r = RowRect(it);
                if (r.Contains(p) && InView(r, it) && (it.Bottom || (p.Y >= FirstTop && p.Y < ViewBottom))) return it;
            }
            return null;
        }

        void EnsureVisible(string id)
        {
            if (!scrolls) return;
            foreach (Entry e in middle)
            {
                if (e.It == null || e.It.Id != id) continue;
                int vh = ViewHeight;
                if (e.Top < scrollY) scrollY = e.Top;
                else if (e.Top + rowH > scrollY + vh) scrollY = e.Top + rowH - vh;
                return;
            }
        }

        bool Disabled(Item it)
        {
            return it.Problem != null;
        }

        string LabelOf(Item it)
        {
            return it.Id == FoldId && folded ? "Unfold" : it.Label;
        }

        string TipOf(Item it)
        {
            if (it.Problem != null) return it.Problem;
            string t = LabelOf(it);
            return it.Key != null ? t + " (" + it.Key + ")" : t;
        }

        void Pick(Item it)
        {
            if (it == null) return;
            cursor = items.IndexOf(it);
            if (Picked != null) Picked(it.Id);
        }

        protected override AccessibleObject CreateAccessibilityInstance()
        {
            PaintedAccessible a = new PaintedAccessible(this, AccessibleRole.List);
            a.Count = delegate { return items.Count; };
            a.ItemName = delegate (int i) { return i < items.Count ? LabelOf(items[i]) + (items[i].Problem != null ? ", not available" : "") : ""; };
            a.ItemBounds = delegate (int i) { return i < items.Count ? RowRect(items[i]) : Rectangle.Empty; };
            a.ItemSelected = delegate (int i) { return i < items.Count && items[i].Id == selected; };
            a.Pick = delegate (int i) { if (i >= 0 && i < items.Count) Pick(items[i]); };
            a.FocusedItem = delegate { return cursor; };
            a.ValueText = delegate { foreach (Item i in items) if (i.Id == selected) return i.Label; return ""; };
            return a;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            FitHeight();
            LayoutRows();
            Invalidate();
        }

        Rectangle ThumbRect()
        {
            int start, length;
            if (!scrolls || !ScrollMath.Thumb(ViewHeight, ViewHeight, middleH, scrollY, Dpi.S(24), out start, out length)) return Rectangle.Empty;
            return new Rectangle(Width - Dpi.S(8), FirstTop + start, Dpi.S(4), length);
        }

        void PaintItem(Graphics g, Item it, Rectangle r, bool isHot)
        {
            bool sel = it.Id == selected;
            bool off = Disabled(it);
            if (sel)
            {
                Draw.Fill(g, r, Dpi.F(8), Theme.Mix(T.Bg, T.Accent, T.IsDark ? 0.22f : 0.13f));
                Draw.Fill(g, new RectangleF(r.X, r.Y + Dpi.S(8), Dpi.S(3), r.Height - Dpi.S(16)), 1.5f, T.Accent);
            }
            else if (isHot && !off) Draw.Fill(g, r, Dpi.F(8), Theme.Over(T.Bg, T.Hover));
            Color fg = off ? T.Text3 : sel ? T.Text : T.Text2;
            Font f = sel ? Fonts.UiSemibold : Fonts.Ui;
            bool fold = it.Id == FoldId;
            int gs = Dpi.S(18);
            Glyph glyph = fold ? (folded ? Glyph.Forward : Glyph.Back) : it.Glyph;
            Color gc = fold ? T.Text3 : sel ? T.Accent : fg;
            bool working = busyPages.Contains(it.Id);
            int dot = Dpi.S(8);
            int alpha = (int)(255 * (0.4f + 0.6f * (float)Math.Abs(Math.Sin(pulsePhase * 0.35))));
            if (folded)
            {
                Draw.Icon(g, glyph, new RectangleF(r.X + (r.Width - gs) / 2f, r.Y + (r.Height - gs) / 2f, gs, gs), gc);
                if (working) using (SolidBrush b = new SolidBrush(Color.FromArgb(alpha, T.Accent))) g.FillEllipse(b, r.Right - Dpi.S(14), r.Y + Dpi.S(6), dot, dot);
                return;
            }
            int x = r.X + Dpi.S(14);
            Draw.Icon(g, glyph, new RectangleF(x - Dpi.S(2), r.Y + (r.Height - gs) / 2f, gs, gs), gc);
            x += Dpi.S(28);
            int right = r.Right - Dpi.S(8);
            if (it.Key != null && !off && rowH >= Dpi.S(30) && !it.Bottom && sel == false && isHot)
            {
                int kw = Draw.Measure(it.Key, Fonts.Small).Width;
                Draw.Text(g, it.Key, Fonts.Small, new Rectangle(right - kw, r.Y, kw, r.Height), T.Text3, Draw.Line);
                right -= kw + Dpi.S(6);
            }
            if (working)
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(alpha, T.Accent))) g.FillEllipse(b, right - dot - Dpi.S(4), r.Y + (r.Height - dot) / 2, dot, dot);
                right -= dot + Dpi.S(10);
            }
            Draw.Text(g, LabelOf(it), f, new Rectangle(x, r.Y, Math.Max(0, right - x), r.Height), fold ? T.Text3 : fg, Draw.Line);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(T.Bg);
            using (Pen p = new Pen(T.Divider)) g.DrawLine(p, Width - 1, 0, Width - 1, Height);
            RectangleF mark = new RectangleF(folded ? (FoldedWidth - Dpi.S(28)) / 2f : Dpi.S(20), Dpi.S(14), Dpi.S(28), Dpi.S(28));
            Draw.AppMark(g, mark, T);
            if (!folded) Draw.Text(g, "PatchVice", Fonts.Title, new Rectangle((int)mark.Right + Dpi.S(10), (int)mark.Y - Dpi.S(2), Width - (int)mark.Right - Dpi.S(16), (int)mark.Height + Dpi.S(4)), T.Text, Draw.Line);
            Item hotItem = hotRow >= 0 && hotRow < items.Count ? items[hotRow] : null;

            GraphicsState st = g.Save();
            g.SetClip(new Rectangle(0, FirstTop - Dpi.S(2), Width - 1, Math.Max(0, ViewHeight + Dpi.S(2))));
            foreach (Entry en in middle)
            {
                int y = FirstTop + en.Top - scrollY;
                if (y + en.H < FirstTop || y > ViewBottom) continue;
                if (en.It == null)
                {
                    if (en.Text != null)
                        Draw.Text(g, en.Text, Fonts.SmallSemibold, new Rectangle(Dpi.S(22), y + Dpi.S(6), Width - Dpi.S(30), en.H - Dpi.S(6)), T.Text3, Draw.Line);
                    else
                        using (Pen p = new Pen(T.Divider)) g.DrawLine(p, Dpi.S(18), y + en.H / 2, Width - Dpi.S(18), y + en.H / 2);
                    continue;
                }
                PaintItem(g, en.It, RowRect(en.It), en.It == hotItem);
            }
            g.Restore(st);
            Rectangle thumb = ThumbRect();
            if (!thumb.IsEmpty) Draw.Fill(g, thumb, thumb.Width / 2f, dragging ? T.Accent : T.Text3);
            using (Pen p = new Pen(T.Divider)) g.DrawLine(p, Dpi.S(14), ViewBottom - Dpi.S(1), Width - Dpi.S(14), ViewBottom - Dpi.S(1));
            foreach (Item it in items) if (it.Bottom) PaintItem(g, it, RowRect(it), it == hotItem);
            if (Focused && ShowFocusCues && cursor >= 0 && cursor < items.Count)
            {
                Rectangle fr = RowRect(items[cursor]);
                if (InView(fr, items[cursor])) Draw.Stroke(g, fr, Dpi.F(8), T.Text, 2f);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging)
            {
                int start, length;
                if (ScrollMath.Thumb(ViewHeight, ViewHeight, middleH, scrollY, Dpi.S(24), out start, out length))
                {
                    scrollY = ScrollMath.Position(ViewHeight, ViewHeight, middleH, e.Y - FirstTop - grab, length);
                    Invalidate();
                }
                return;
            }
            Item it = ItemAt(e.Location);
            int i = it == null ? -1 : items.IndexOf(it);
            if (i != hotRow)
            {
                hotRow = i;
                Invalidate();
                tip.SetToolTip(this, it != null && (folded || Disabled(it) || it.Key != null) ? TipOf(it) : null);
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hotRow = -1;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Rectangle th = ThumbRect();
            if (e.Button == MouseButtons.Left && !th.IsEmpty && new Rectangle(th.X - Dpi.S(4), th.Y, th.Width + Dpi.S(8), th.Height).Contains(e.Location))
            {
                dragging = true;
                grab = e.Y - th.Y;
                Capture = true;
                Invalidate();
                return;
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (dragging) { dragging = false; Capture = false; Invalidate(); return; }
            base.OnMouseUp(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (scrolls)
            {
                int max = Math.Max(0, middleH - ViewHeight);
                scrollY = Math.Max(0, Math.Min(max, scrollY - ScrollMath.Wheel(e.Delta, rowH * 2)));
                Invalidate();
            }
            base.OnMouseWheel(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) Pick(ItemAt(e.Location));
            base.OnMouseClick(e);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys k = keyData & Keys.KeyCode;
            return k == Keys.Up || k == Keys.Down || k == Keys.Enter || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Up) { MoveCursor(-1); e.Handled = true; }
            else if (e.KeyCode == Keys.Down) { MoveCursor(1); e.Handled = true; }
            else if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { if (cursor >= 0 && cursor < items.Count) Pick(items[cursor]); e.Handled = true; }
            base.OnKeyDown(e);
        }

        // The arrow keys move the cursor; a screen reader hears the item it is on.
        void MoveCursor(int d)
        {
            cursor = Math.Max(0, Math.Min(items.Count - 1, cursor + d));
            EnsureVisible(items[cursor].Id);
            Invalidate();
            if (IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.Focus, cursor);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            for (int i = 0; i < items.Count; i++) if (items[i].Id == selected) cursor = i;
            Invalidate();
            base.OnGotFocus(e);
        }

        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { tip.Dispose(); pulse.Dispose(); }
            base.Dispose(disposing);
        }
    }

    // The page and the file in the top bar, like "Packages > Example.intunewin".
    public sealed class ShellCrumb : FlatControl
    {
        string page = "", file = "", note = "";
        readonly Timer noteTimer = new Timer();

        public ShellCrumb()
        {
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
            Height = Dpi.S(32);
            AccessibleRole = AccessibleRole.StaticText;
            AccessibleName = "Where you are";
            noteTimer.Interval = 4500;
            noteTimer.Tick += delegate { noteTimer.Stop(); note = ""; Invalidate(); };
        }

        // A short note in place of the path, which goes away by itself.
        public void Say(string text)
        {
            note = text ?? "";
            noteTimer.Stop();
            if (note.Length > 0) noteTimer.Start();
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) noteTimer.Dispose();
            base.Dispose(disposing);
        }

        public string AllText
        {
            get { return file.Length > 0 ? page + " > " + file : page; }
        }

        public void Set(string pageTitle, string fileName)
        {
            pageTitle = pageTitle ?? "";
            fileName = fileName ?? "";
            if (page == pageTitle && file == fileName) return;
            page = pageTitle;
            file = fileName;
            AccessibleName = AllText;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Surface);
            if (note.Length > 0)
            {
                Draw.Text(g, note, Fonts.Ui, new Rectangle(Dpi.S(2), 0, Math.Max(0, Width - Dpi.S(4)), Height), T.Accent, Draw.Line);
                return;
            }
            bool hasFile = file.Length > 0;
            int pw = Draw.Measure(page, hasFile ? Fonts.Ui : Fonts.UiSemibold).Width + Dpi.S(4);
            Font pf = hasFile ? Fonts.Ui : Fonts.UiSemibold;
            if (!hasFile)
            {
                Draw.Text(g, page, pf, new Rectangle(Dpi.S(2), 0, Math.Max(0, Width - Dpi.S(4)), Height), T.Text, Draw.Line);
                return;
            }
            int sep = Dpi.S(18);
            int pageW = Math.Min(pw, Math.Max(Dpi.S(48), Width / 3));
            Draw.Text(g, page, pf, new Rectangle(Dpi.S(2), 0, pageW, Height), T.Text2, Draw.Line);
            Draw.Text(g, "›", Fonts.Ui, new Rectangle(Dpi.S(2) + pageW, 0, sep, Height), T.Text3, Draw.Line | TextFormatFlags.HorizontalCenter);
            int fx = Dpi.S(2) + pageW + sep;
            Draw.Text(g, file, Fonts.UiSemibold, new Rectangle(fx, 0, Math.Max(0, Width - fx), Height), T.Text, Draw.Line);
        }
    }

    // The one search of the window. A click, Enter, Space or a typed letter opens the command palette.
    public sealed class ShellSearchBox : FlatControl
    {
        public const string Label = "Search pages and commands";
        public const string KeyHint = "Ctrl K";
        // The text to start the palette with: empty, or the letter that was typed.
        public event Action<string> OpenRequested;

        public ShellSearchBox()
        {
            Height = Dpi.S(30);
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
            AccessibleName = "Search pages and commands (Ctrl+K)";
        }

        static int KeyWidth
        {
            get { return TextRenderer.MeasureText(KeyHint, Fonts.Small, Size.Empty, TextFormatFlags.NoPadding).Width + Dpi.S(12); }
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            Raise("");
        }

        void Raise(string text)
        {
            if (OpenRequested != null) OpenRequested(text);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { Raise(""); e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            if (!char.IsControl(e.KeyChar) && e.KeyChar != ' ')
            {
                Raise(e.KeyChar.ToString());
                e.Handled = true;
            }
            base.OnKeyPress(e);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : T.Bg);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            bool focus = Focused && ShowFocusCues;
            Draw.Fill(g, r, Dpi.F(8), down ? T.Pressed : hover ? Theme.Over(T.Field, T.Hover) : T.Field);
            Draw.Stroke(g, r, Dpi.F(8), focus ? T.Accent : hover ? T.Text3 : T.FieldStroke, focus ? 1.5f : 1f);
            int gs = Dpi.S(14);
            Draw.Icon(g, Glyph.Search, new RectangleF(Dpi.S(10), (Height - gs) / 2f, gs, gs), hover ? T.Text2 : T.Text3);
            bool keys = Width >= Dpi.S(190);
            int kw = keys ? KeyWidth : 0;
            if (Width >= Dpi.S(96))
            {
                string label = Width >= Dpi.S(230) ? Label : "Search";
                TextRenderer.DrawText(g, label, Fonts.Small, new Rectangle(Dpi.S(30), 0, Math.Max(0, Width - Dpi.S(30) - kw - Dpi.S(16)), Height), T.Text3, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            }
            if (keys)
            {
                RectangleF k = new RectangleF(Width - kw - Dpi.S(7) + 0.5f, Height / 2f - Dpi.S(9) + 0.5f, kw - 1f, Dpi.S(18) - 1f);
                Draw.Stroke(g, k, Dpi.F(5), T.Divider, 1f);
                TextRenderer.DrawText(g, KeyHint, Fonts.Small, Rectangle.Round(k), T.Text3, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }
    }

    // The bar over every page: Back and Forward, Open, where you are, the search and the theme button.
    public sealed class ShellTopBar : Panel, IThemed
    {
        public readonly FlatButton Back = new FlatButton("", Glyph.Back);
        public readonly FlatButton Forward = new FlatButton("", Glyph.Forward);
        public readonly FlatButton OpenButton = new FlatButton("Open", Glyph.Open);
        public readonly FlatButton ThemeButton = new FlatButton("", Glyph.Palette);
        public readonly ShellCrumb Crumb = new ShellCrumb();
        public readonly ShellSearchBox Search = new ShellSearchBox();
        readonly ToolTip tip = new ToolTip();
        Theme theme = Theme.Light();
        int mode;
        bool placing;

        public ShellTopBar()
        {
            Dock = DockStyle.Top;
            Height = Dpi.S(48);
            DoubleBuffered = true;
            AccessibleName = "Top bar";
            foreach (FlatButton b in new FlatButton[] { Back, Forward, OpenButton, ThemeButton }) { b.Compact = true; b.AutoWidth(); }
            Back.AccessibleName = "Back";
            Forward.AccessibleName = "Forward";
            ThemeButton.AccessibleName = "Theme";
            tip.SetToolTip(Back, "Back (Alt+Left, or the mouse back button)");
            tip.SetToolTip(Forward, "Forward (Alt+Right)");
            tip.SetToolTip(OpenButton, "Open a file or folder (Ctrl+O). PatchVice picks the page from the file type.");
            Controls.Add(Back);
            Controls.Add(Forward);
            Controls.Add(OpenButton);
            Controls.Add(Crumb);
            Controls.Add(Search);
            Controls.Add(ThemeButton);
            Place();
        }

        public void SetTheme(string name)
        {
            tip.SetToolTip(ThemeButton, "Theme: " + name + ". Click for the next one, right-click to pick.");
        }

        public void SetCrumb(string page, string file)
        {
            Crumb.Set(page, file);
            Place();
        }

        public int Mode { get { return mode; } }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Place();
        }

        void SetText(FlatButton b, string text)
        {
            if (b.Text == text) return;
            b.Text = text;
            b.AutoWidth();
        }

        // Left: Back, Forward, Open. Right: theme. Between: where you are and the search.
        public void Place()
        {
            if (placing || Search == null || Width <= 0) return;
            placing = true;
            try
            {
                mode = TopBarFit.Mode(Width, Dpi.Scale);
                bool full = mode == TopBarFit.Full;
                SetText(OpenButton, full ? "Open" : "");
                int pad = Dpi.S(16), gap = Dpi.S(8);
                int x = pad;
                Back.Location = new Point(x, (Height - Back.Height) / 2);
                x = Back.Right + Dpi.S(2);
                Forward.Location = new Point(x, (Height - Forward.Height) / 2);
                x = Forward.Right + gap;
                OpenButton.Location = new Point(x, (Height - OpenButton.Height) / 2);
                x = OpenButton.Right + gap + Dpi.S(4);
                int right = Width - pad;
                ThemeButton.Location = new Point(right - ThemeButton.Width, (Height - ThemeButton.Height) / 2);
                right = ThemeButton.Left - gap;
                int room = right - x;
                int sw, cw;
                bool crumb = mode != TopBarFit.Tight;
                if (!crumb) { sw = Math.Max(Dpi.S(100), Math.Min(Dpi.S(140), room)); cw = 0; }
                else
                {
                    sw = Math.Max(Dpi.S(160), Math.Min(Dpi.S(420), (int)(room * 0.4)));
                    cw = Math.Max(0, room - sw - gap);
                    if (cw < Dpi.S(90)) { sw = Math.Max(Dpi.S(100), room); cw = 0; crumb = false; }
                }
                Crumb.Visible = crumb;
                if (crumb) Crumb.SetBounds(x, (Height - Crumb.Height) / 2, cw, Crumb.Height);
                Search.SetBounds(right - sw, (Height - Search.Height) / 2, sw, Search.Height);
                Invalidate();
            }
            finally { placing = false; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(theme.Bg);
            using (Pen p = new Pen(theme.Divider)) g.DrawLine(p, 0, Height - 1, Width, Height - 1);
        }

        public void ApplyTheme(Theme t)
        {
            theme = t;
            BackColor = t.Bg;
            ForeColor = t.Text;
            foreach (Control c in Controls) { IThemed th = c as IThemed; if (th != null) th.ApplyTheme(t); }
            Place();
            Invalidate(true);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tip.Dispose();
            base.Dispose(disposing);
        }
    }
}
