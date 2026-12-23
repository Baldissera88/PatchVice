namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Windows.Forms;

    // The list of updates, grouped by kind. A row has a tick box, the title, the version change and chips; a click opens the details
    // under the row. The control is as high as its rows, so the page scrolls it. Everything is painted here, from the theme.
    public sealed class UpdateList : FluentControl, IMeasured
    {
        sealed class Row
        {
            public bool Header;
            public UpdateKind Kind;
            public UpdateFinding F;
            public int Y, H;
            // Header: the findings of the group.
            public List<UpdateFinding> Members = new List<UpdateFinding>();
        }

        sealed class Link
        {
            public Rectangle Box;
            public string Action;
            public UpdateFinding F;
        }

        readonly List<Row> rows = new List<Row>();
        readonly List<Link> links = new List<Link>();
        readonly HashSet<UpdateKind> collapsed = new HashSet<UpdateKind>();
        UpdateFinding expanded, current;
        int hover = -1;
        int hoverLink = -1;
        readonly ToolTip tip = new ToolTip(); // 1.5.1
        bool checksShown = true;
        string emptyText = "";

        public event EventHandler TicksChanged;
        public event EventHandler CurrentChanged;
        // A link in the details: "vendor", "notes", "copy-url", "copy-hash", "copy-details".
        public event Action<UpdateFinding, string> LinkClicked;
        // The security advisories of an update (AdvisoryState.For); null shows none. Links in the details have the action "open:<https url>".
        public Func<CatalogUpdate, List<Advisory>> AdvisoryFor;
        // The page scrolls this part into view.
        public event Action<Rectangle> EnsureVisible;
        public event EventHandler HeightChanged;

        public UpdateList()
        {
            TabStop = true;
            AccessibleRole = AccessibleRole.List;
            AccessibleName = "Updates";
            SetStyle(ControlStyles.Selectable, true);
            Height = Dpi.S(80);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) tip.Dispose(); // 1.5.1
            base.Dispose(disposing);
        }

        public string EmptyText
        {
            get { return emptyText; }
            set { emptyText = value ?? ""; Invalidate(); }
        }

        public bool ChecksShown
        {
            get { return checksShown; }
            set { if (checksShown == value) return; checksShown = value; Invalidate(); }
        }

        public UpdateFinding Current
        {
            get { return current; }
        }

        public UpdateFinding Expanded
        {
            get { return expanded; }
        }

        public int RowCount { get { return rows.Count; } }

        int ItemH { get { return Dpi.S(54); } }
        int HeadH { get { return Dpi.S(38); } }
        int Pad { get { return Dpi.S(16); } }

        // ---------- the data ----------

        public void SetData(IList<UpdateFinding> visible)
        {
            UpdateFinding keepCurrent = current;
            rows.Clear();
            if (visible != null)
            {
                foreach (UpdateKind k in PcText.ListOrder)
                {
                    Row head = null;
                    foreach (UpdateFinding f in visible)
                    {
                        if (f.Update.Kind != k) continue;
                        if (head == null)
                        {
                            head = new Row();
                            head.Header = true;
                            head.Kind = k;
                            rows.Add(head);
                        }
                        head.Members.Add(f);
                        if (!collapsed.Contains(k))
                        {
                            Row r = new Row();
                            r.Kind = k;
                            r.F = f;
                            rows.Add(r);
                        }
                    }
                }
            }
            bool found = false;
            foreach (Row r in rows) if (r.F != null && r.F == expanded) found = true;
            if (!found) expanded = null;
            current = null;
            foreach (Row r in rows) if (r.F != null && r.F == keepCurrent) current = keepCurrent;
            if (current == null && rows.Count > 0) current = rows[0].F;
            Relayout();
        }

        // Rows and their heights for the width. Sets the height of the control.
        void Relayout()
        {
            int y = 0;
            foreach (Row r in rows)
            {
                r.Y = y;
                r.H = r.Header ? HeadH : ItemH + (r.F == expanded ? DetailsHeight(r.F, Width) : 0);
                y += r.H;
            }
            int h = rows.Count == 0 ? Dpi.S(96) : y;
            if (Height != h)
            {
                Height = h;
                if (HeightChanged != null) HeightChanged(this, EventArgs.Empty);
            }
            Invalidate();
        }

        public int Measure(int width)
        {
            return Height;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (rows.Count > 0) Relayout();
        }

        // ---------- the details ----------

        List<KeyValuePair<string, string>> Facts(UpdateFinding f)
        {
            CatalogUpdate u = f.Update;
            List<KeyValuePair<string, string>> l = new List<KeyValuePair<string, string>>();
            Add(l, "Vendor id", u.Id);
            Add(l, "Category", u.Category);
            Add(l, "Matched device", f.MatchedDriver != null ? f.MatchedDriver.DeviceName : null);
            string hw = f.MatchedHardwareId;
            if (string.IsNullOrEmpty(hw) && u.HardwareIds != null && u.HardwareIds.Count > 0) hw = u.HardwareIds[0];
            Add(l, "Hardware id", hw);
            Add(l, "Released", PcText.FormatDate(u.ReleaseDate));
            Add(l, "Size", PcText.FormatSize(u.Size));
            Add(l, "Restart", PcText.RebootText(u));
            Add(l, "Download", u.DownloadUrl);
            if (!string.IsNullOrEmpty(u.Sha256)) Add(l, "SHA256", u.Sha256);
            else if (!string.IsNullOrEmpty(u.Md5)) Add(l, "MD5", u.Md5);
            return l;
        }

        static void Add(List<KeyValuePair<string, string>> l, string k, string v)
        {
            if (!string.IsNullOrEmpty(v)) l.Add(new KeyValuePair<string, string>(k, v));
        }

        bool TwoColumns(int width)
        {
            return width - Pad * 2 >= Dpi.S(700);
        }

        int DetailsHeight(UpdateFinding f, int width)
        {
            int tw = Math.Max(Dpi.S(120), width - Pad * 2 - Dpi.S(40));
            int h = Dpi.S(6);
            h += Draw.WrapHeight(PcText.ListWhy(f), Fonts.Ui, tw) + Dpi.S(6);
            if (!string.IsNullOrEmpty(f.Update.Description)) h += Draw.WrapHeight(f.Update.Description, Fonts.Ui, tw) + Dpi.S(6);
            int n = Facts(f).Count;
            int cols = TwoColumns(width) ? 2 : 1;
            h += ((n + cols - 1) / cols) * Dpi.S(24) + Dpi.S(8);
            h += Dpi.S(32);
            List<Advisory> adv = Advis(f.Update);
            if (adv.Count > 0) h += Dpi.S(26) + Math.Min(adv.Count, MaxAdvisoryLines) * Dpi.S(24) + (adv.Count > MaxAdvisoryLines ? Dpi.S(24) : 0);
            return h + Dpi.S(8);
        }

        const int MaxAdvisoryLines = 6;

        List<Advisory> Advis(CatalogUpdate u)
        {
            List<Advisory> l = AdvisoryFor == null ? null : AdvisoryFor(u);
            return l ?? new List<Advisory>();
        }

        static Advisory Worst(List<Advisory> l)
        {
            List<Advisory> s = new List<Advisory>(l);
            AdvisoryRules.Sort(s);
            return s[0];
        }

        // ---------- ticks ----------

        void Notify()
        {
            if (TicksChanged != null) TicksChanged(this, EventArgs.Empty);
            Invalidate();
        }

        static bool CanTick(UpdateFinding f)
        {
            return f.State == UpdateState.Available && !f.RestartPending;
        }

        public void ToggleTick(UpdateFinding f)
        {
            if (f == null || !checksShown || !CanTick(f)) return;
            f.Selected = !f.Selected;
            Notify();
        }

        void ToggleGroup(Row head)
        {
            if (!checksShown) return;
            bool any = false, all = true;
            foreach (UpdateFinding f in head.Members) if (CanTick(f)) { any = true; if (!f.Selected) all = false; }
            if (!any) return;
            foreach (UpdateFinding f in head.Members) if (CanTick(f)) f.Selected = !all;
            Notify();
        }

        public void SetAll(Func<UpdateFinding, bool> pick)
        {
            foreach (Row r in rows)
                if (r.Header) foreach (UpdateFinding f in r.Members) if (CanTick(f)) f.Selected = pick(f);
            Notify();
        }

        // ---------- opening ----------

        public void Expand(UpdateFinding f)
        {
            if (f == null) return;
            // A group that is closed is opened first.
            if (collapsed.Contains(f.Update.Kind))
            {
                collapsed.Remove(f.Update.Kind);
                List<UpdateFinding> all = new List<UpdateFinding>();
                foreach (Row r in rows) if (r.Header && r.Kind == f.Update.Kind) all.AddRange(r.Members);
                Rebuild(all, f.Update.Kind);
            }
            SetCurrent(f);
            expanded = f;
            Relayout();
            AnnounceCurrent();
            ScrollToCurrent();
        }

        // Rebuilds the rows after a group was opened, from the members of every group.
        void Rebuild(List<UpdateFinding> opened, UpdateKind kind)
        {
            List<UpdateFinding> all = new List<UpdateFinding>();
            foreach (Row r in rows) if (r.Header) all.AddRange(r.Members);
            SetData(all);
        }

        void ToggleExpand(UpdateFinding f)
        {
            expanded = expanded == f ? null : f;
            Relayout();
            ScrollToCurrent();
        }

        void SetCurrent(UpdateFinding f)
        {
            if (current == f) return;
            current = f;
            if (CurrentChanged != null) CurrentChanged(this, EventArgs.Empty);
            Invalidate();
        }

        int IndexOfCurrent()
        {
            for (int i = 0; i < rows.Count; i++) if (rows[i].F != null && rows[i].F == current) return i;
            return -1;
        }

        void ScrollToCurrent()
        {
            int i = IndexOfCurrent();
            if (i < 0 || EnsureVisible == null) return;
            Row r = rows[i];
            EnsureVisible(new Rectangle(0, r.Y, Width, r.H));
        }

        void AnnounceCurrent()
        {
            if (current == null) return;
            AccessibleDescription = current.Update.Title + ", " + PcText.StateText(current) + ", " + PcText.SeverityText(current.Update.Severity) + (current.Selected ? ", ticked" : "");
            string cannot = PcText.CannotTickWhy(current); // 1.5.1
            if (cannot != null) AccessibleDescription += ". " + cannot;
            try { AccessibilityNotifyClients(AccessibleEvents.NameChange, -1); } catch (Exception) { }
        }

        // ---------- the mouse ----------

        int RowAt(int y)
        {
            for (int i = 0; i < rows.Count; i++) if (y >= rows[i].Y && y < rows[i].Y + rows[i].H) return i;
            return -1;
        }

        Rectangle CheckRect(Row r)
        {
            int s = Dpi.S(18);
            int top = r.Header ? r.Y + (HeadH - s) / 2 : r.Y + (ItemH - s) / 2;
            return new Rectangle(Pad + (r.Header ? Dpi.S(24) : 0), top, s, s);
        }

        Rectangle ChevronRect(Row r)
        {
            return new Rectangle(Pad - Dpi.S(4), r.Y, Dpi.S(28), HeadH);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int i = RowAt(e.Y);
            int l = LinkAt(e.Location);
            if (i != hover || l != hoverLink)
            {
                // 1.5.1: the row that cannot be ticked says why.
                if (i != hover) tip.SetToolTip(this, (i >= 0 ? PcText.CannotTickWhy(rows[i].F) : null) ?? "");
                hover = i;
                hoverLink = l;
                Cursor = l >= 0 || (i >= 0 && rows[i].Header) || (i >= 0 && rows[i].F != null && e.Y < rows[i].Y + ItemH) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            tip.SetToolTip(this, ""); // 1.5.1
            if (hover != -1 || hoverLink != -1) { hover = -1; hoverLink = -1; Cursor = Cursors.Default; Invalidate(); }
            base.OnMouseLeave(e);
        }

        int LinkAt(Point p)
        {
            for (int i = 0; i < links.Count; i++) if (links[i].Box.Contains(p)) return i;
            return -1;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            int l = LinkAt(e.Location);
            if (l >= 0)
            {
                Link k = links[l];
                if (LinkClicked != null) LinkClicked(k.F, k.Action);
                return;
            }
            int i = RowAt(e.Y);
            if (i < 0) return;
            Row r = rows[i];
            if (r.Header)
            {
                if (CheckRect(r).Contains(e.Location)) { ToggleGroup(r); return; }
                ToggleGroupOpen(r);
                return;
            }
            SetCurrent(r.F);
            if (CheckRect(r).Contains(e.X, e.Y) || (checksShown && CanTick(r.F) && e.X < Pad + Dpi.S(34) && e.Y < r.Y + ItemH)) { ToggleTick(r.F); AnnounceCurrent(); return; }
            if (e.Y < r.Y + ItemH) { ToggleExpand(r.F); AnnounceCurrent(); }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Right) return;
            int i = RowAt(e.Y);
            if (i < 0 || rows[i].F == null) return;
            SetCurrent(rows[i].F);
            ContextRequested(e.Location);
        }

        public event Action<UpdateFinding, Point> ContextMenuRequested;

        void ContextRequested(Point p)
        {
            if (ContextMenuRequested != null && current != null) ContextMenuRequested(current, p);
        }

        void ToggleGroupOpen(Row head)
        {
            if (collapsed.Contains(head.Kind)) collapsed.Remove(head.Kind); else collapsed.Add(head.Kind);
            List<UpdateFinding> all = new List<UpdateFinding>();
            foreach (Row r in rows) if (r.Header) all.AddRange(r.Members);
            SetData(all);
        }

        // ---------- the keyboard ----------

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Up: case Keys.Down: case Keys.Home: case Keys.End: case Keys.PageUp: case Keys.PageDown:
                case Keys.Left: case Keys.Right: case Keys.Space: case Keys.Enter:
                    return true;
            }
            return base.IsInputKey(keyData);
        }

        void MoveRow(int to)
        {
            if (rows.Count == 0) return;
            to = Math.Max(0, Math.Min(rows.Count - 1, to));
            SetCurrentRow(to);
        }

        int curHeader = -1;

        void SetCurrentRow(int i)
        {
            Row r = rows[i];
            if (r.Header) { curHeader = i; SetCurrent(null); Invalidate(); ScrollRow(r); }
            else { curHeader = -1; SetCurrent(r.F); AnnounceCurrent(); ScrollRow(r); }
        }

        void ScrollRow(Row r)
        {
            if (EnsureVisible != null) EnsureVisible(new Rectangle(0, r.Y, Width, r.H));
        }

        int CurrentRow()
        {
            if (curHeader >= 0 && curHeader < rows.Count && current == null) return curHeader;
            int i = IndexOfCurrent();
            return i >= 0 ? i : 0;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (rows.Count == 0) return;
            int i = CurrentRow();
            Row r = rows[i];
            if (e.Control && e.KeyCode == Keys.A)
            {
                SetAll(delegate (UpdateFinding f) { return true; });
                e.Handled = true;
                return;
            }
            switch (e.KeyCode)
            {
                case Keys.Down: MoveRow(i + 1); break;
                case Keys.Up: MoveRow(i - 1); break;
                case Keys.Home: MoveRow(0); break;
                case Keys.End: MoveRow(rows.Count - 1); break;
                case Keys.PageDown: MoveRow(i + 8); break;
                case Keys.PageUp: MoveRow(i - 8); break;
                case Keys.Space:
                    if (r.Header) ToggleGroup(r); else { ToggleTick(r.F); AnnounceCurrent(); }
                    break;
                case Keys.Enter:
                    if (r.Header) ToggleGroupOpen(r); else ToggleExpand(r.F);
                    break;
                case Keys.Right:
                    if (r.Header && collapsed.Contains(r.Kind)) ToggleGroupOpen(r);
                    else if (r.F != null && expanded != r.F) ToggleExpand(r.F);
                    break;
                case Keys.Left:
                    if (r.F != null && expanded == r.F) ToggleExpand(r.F);
                    else if (r.F != null) { for (int k = i - 1; k >= 0; k--) if (rows[k].Header) { MoveRow(k); break; } }
                    else if (r.Header && !collapsed.Contains(r.Kind)) ToggleGroupOpen(r);
                    break;
                default: return;
            }
            e.Handled = true;
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        // ---------- painting ----------

        void PaintCheck(Graphics g, Rectangle box, int state, bool enabled)
        {
            // state: 0 off, 1 on, 2 some
            RectangleF r = new RectangleF(box.X, box.Y, box.Width, box.Height);
            float rad = Dpi.F(4);
            // 1.5.1: a box that cannot be ticked is filled grey, so it does not look like an empty one.
            if (!enabled) { Draw.Fill(g, r, rad, Theme.Mix(theme.Card, theme.Text3, 0.28f)); Draw.Stroke(g, r, rad, Theme.Mix(theme.Card, theme.Text3, 0.45f), 1f); return; }
            if (state == 0) { Draw.Stroke(g, r, rad, theme.Text3, 1.3f); return; }
            Draw.Fill(g, r, rad, theme.Accent);
            if (state == 1) Draw.Icon(g, Glyph.Check, new RectangleF(box.X + 1, box.Y + 1, box.Width - 2, box.Height - 2), theme.OnAccent);
            else using (Pen p = new Pen(theme.OnAccent, Dpi.F(1.8f))) g.DrawLine(p, box.X + Dpi.S(4), box.Y + box.Height / 2, box.Right - Dpi.S(4), box.Y + box.Height / 2);
        }

        Font Num(Font f) { return theme.Num(f); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Surface);
            links.Clear();
            RectangleF all = new RectangleF(0, 0, Width, Height);
            Draw.Fill(g, all, Dpi.F(7), theme.Card);
            Rectangle clip = e.ClipRectangle;
            using (System.Drawing.Drawing2D.GraphicsPath path = Draw.Round(all, Dpi.F(7)))
            {
                Region old = g.Clip;
                g.SetClip(path, System.Drawing.Drawing2D.CombineMode.Intersect);
                if (rows.Count == 0) PaintEmpty(g);
                for (int i = 0; i < rows.Count; i++)
                {
                    Row r = rows[i];
                    if (r.Y + r.H < clip.Top - Dpi.S(2) || r.Y > clip.Bottom + Dpi.S(2))
                    {
                        // Links of rows that are not painted now stay out; their hit boxes are not needed until the row is drawn.
                        continue;
                    }
                    if (r.Header) PaintHeader(g, r, i); else PaintItem(g, r, i);
                }
                g.Clip = old;
            }
            Draw.Stroke(g, all, Dpi.F(7), theme.Divider, 1f);
        }

        void PaintEmpty(Graphics g)
        {
            Draw.Text(g, emptyText, Fonts.Ui, new Rectangle(Pad, 0, Width - Pad * 2, Height), theme.Text2, TextFormatFlags.HorizontalCenter | Draw.Line);
        }

        void PaintHeader(Graphics g, Row r, int index)
        {
            Rectangle bounds = new Rectangle(0, r.Y, Width, r.H);
            using (SolidBrush b = new SolidBrush(theme.Header)) g.FillRectangle(b, bounds);
            using (Pen p = new Pen(theme.Divider))
            {
                if (r.Y > 0) g.DrawLine(p, 0, r.Y, Width, r.Y);
                g.DrawLine(p, 0, r.Y + r.H - 1, Width, r.Y + r.H - 1);
            }
            bool closed = collapsed.Contains(r.Kind);
            Rectangle cv = ChevronRect(r);
            RectangleF chev = new RectangleF(cv.X + Dpi.S(6), cv.Y + (HeadH - Dpi.S(14)) / 2f, Dpi.S(14), Dpi.S(14));
            System.Drawing.Drawing2D.GraphicsState gs = g.Save();
            if (closed)
            {
                g.TranslateTransform(chev.X + chev.Width / 2, chev.Y + chev.Height / 2);
                g.RotateTransform(-90);
                g.TranslateTransform(-(chev.X + chev.Width / 2), -(chev.Y + chev.Height / 2));
            }
            Draw.Icon(g, Glyph.Chevron, chev, theme.Text2);
            g.Restore(gs);
            int tickable = 0, ticked = 0, news = 0, rest = 0;
            foreach (UpdateFinding f in r.Members)
            {
                if (f.State == UpdateState.Available) news++; else rest++;
                if (CanTick(f)) { tickable++; if (f.Selected) ticked++; }
            }
            int x = Pad;
            if (checksShown)
            {
                x = Pad + Dpi.S(24);
                PaintCheck(g, CheckRect(r), tickable == 0 ? 0 : ticked == 0 ? 0 : ticked == tickable ? 1 : 2, tickable > 0);
                x += Dpi.S(30);
            }
            else x = Pad + Dpi.S(26);
            string title = PcText.GroupTitle(r.Kind);
            Draw.Text(g, title, Fonts.UiSemibold, new Rectangle(x, r.Y, Dpi.S(160), HeadH), theme.Text, Draw.Line);
            int tw = Draw.Measure(title, Fonts.UiSemibold).Width;
            string sub = news > 0 ? news + " new" + (rest > 0 ? ", " + rest + " other" : "") : rest + (rest == 1 ? " item" : " items");
            Draw.Text(g, sub, Fonts.Small, new Rectangle(x + tw + Dpi.S(10), r.Y, Width - x - tw - Dpi.S(30), HeadH), theme.Text2, Draw.Line);
            if (Focused && ShowFocusCues && curHeader == index && current == null)
                Draw.Stroke(g, new RectangleF(Dpi.S(2), r.Y + 1, Width - Dpi.S(4), HeadH - 2), Dpi.F(4), theme.Accent, Dpi.F(1.5f));
        }

        void PaintItem(Graphics g, Row r, int index)
        {
            UpdateFinding f = r.F;
            CatalogUpdate u = f.Update;
            bool cur = f == current;
            Color back = theme.Card;
            if (index == hover && hoverLink < 0) back = Theme.Over(back, theme.Hover);
            if (cur) back = Theme.Mix(back, theme.AccentSoft, 0.55f);
            using (SolidBrush b = new SolidBrush(back)) g.FillRectangle(b, 0, r.Y, Width, r.H);
            if (f.Selected && f.State == UpdateState.Available && !f.RestartPending)
                using (SolidBrush b = new SolidBrush(theme.Accent)) g.FillRectangle(b, 0, r.Y + Dpi.S(8), Dpi.S(3), ItemH - Dpi.S(16));
            using (Pen p = new Pen(theme.Divider)) g.DrawLine(p, 0, r.Y + r.H - 1, Width, r.Y + r.H - 1);

            bool tickable = CanTick(f);
            int x = Pad;
            if (checksShown)
            {
                PaintCheck(g, CheckRect(r), f.Selected && tickable ? 1 : 0, tickable);
                x += Dpi.S(34);
            }
            else x += Dpi.S(4);

            // the chips at the right
            int right = Width - Pad;
            bool narrow = Width < Dpi.S(560);
            string stateText = PcText.StateText(f);
            int sw = Chips.Width(stateText);
            int cy = r.Y + (ItemH - Chips.Height) / 2;
            right -= sw;
            Chips.Paint(g, theme, stateText, Chips.StateTone(f), right, cy);
            if (!narrow && f.State == UpdateState.Available)
            {
                string sev = PcText.SeverityText(u.Severity);
                int vw = Chips.Width(sev);
                right -= vw + Dpi.S(6);
                Chips.Paint(g, theme, sev, Chips.SeverityTone(u.Severity), right, cy);
            }
            List<Advisory> adv = f.State == UpdateState.Available ? Advis(u) : null;
            if (adv != null && adv.Count > 0 && !narrow)
            {
                string full = AdvisoryRules.ChipLine(Worst(adv)) + (adv.Count > 1 ? " (+" + (adv.Count - 1) + ")" : "");
                string st = Chips.Width(full) + Dpi.S(240) <= right - x ? full : "Security";
                right -= Chips.Width(st) + Dpi.S(6);
                Chips.Paint(g, theme, st, AdvisoryRules.ChipIsRed(adv) ? Chips.Bad : Chips.Warn, right, cy);
            }
            int textW = Math.Max(Dpi.S(80), right - x - Dpi.S(14));
            Color titleColor = f.State == UpdateState.Available || f.State == UpdateState.Unknown ? theme.Text : theme.Text2;
            Draw.Text(g, u.Title, Fonts.UiSemibold, new Rectangle(x, r.Y + Dpi.S(8), textW, Fonts.UiSemibold.Height + 2), titleColor, Draw.Line);
            string line2;
            if (f.State == UpdateState.NotApplicable || f.State == UpdateState.Unknown || f.RestartPending) line2 = PcText.ListWhy(f);
            else
            {
                List<string> parts = new List<string>();
                string vc = PcText.VersionChange(f);
                if (f.State == UpdateState.UpToDate && !string.IsNullOrEmpty(f.InstalledVersion)) vc = "Installed " + f.InstalledVersion;
                if (!string.IsNullOrEmpty(vc)) parts.Add(vc);
                if (u.ReleaseDate.HasValue) parts.Add(PcText.FormatDate(u.ReleaseDate));
                string size = PcText.FormatSize(u.Size);
                if (size.Length > 0) parts.Add(size);
                if (f.State == UpdateState.Available && (u.Reboot != RebootBehavior.None || u.RebootRequired)) parts.Add("restart needed");
                line2 = string.Join("  ·  ", parts.ToArray());
            }
            Draw.Text(g, line2, Num(Fonts.Small), new Rectangle(x, r.Y + Dpi.S(8) + Fonts.UiSemibold.Height + Dpi.S(3), textW, Fonts.Small.Height + 2), theme.Text2, Draw.Line);
            if (cur && Focused && ShowFocusCues)
                Draw.Stroke(g, new RectangleF(Dpi.S(2), r.Y + 1, Width - Dpi.S(4), ItemH - 2), Dpi.F(4), theme.Accent, Dpi.F(1.5f));
            if (f == expanded) PaintDetails(g, r, f);
        }

        void PaintDetails(Graphics g, Row r, UpdateFinding f)
        {
            CatalogUpdate u = f.Update;
            int x = Pad + Dpi.S(34), y = r.Y + ItemH;
            int tw = Math.Max(Dpi.S(120), Width - x - Pad);
            Rectangle area = new Rectangle(Pad, y, Width - Pad * 2, r.H - ItemH - Dpi.S(8));
            Draw.Fill(g, new RectangleF(area.X, area.Y, area.Width, area.Height), Dpi.F(6), theme.CardAlt);
            x = area.X + Dpi.S(16);
            tw = Math.Max(Dpi.S(100), area.Width - Dpi.S(32));
            y = area.Y + Dpi.S(8);
            string why = PcText.ListWhy(f);
            int h = Draw.WrapHeight(why, Fonts.Ui, tw);
            Draw.Text(g, why, Fonts.Ui, new Rectangle(x, y, tw, h + 2), theme.Text, Draw.Wrap);
            y += h + Dpi.S(6);
            if (!string.IsNullOrEmpty(u.Description))
            {
                h = Draw.WrapHeight(u.Description, Fonts.Ui, tw);
                Draw.Text(g, u.Description, Fonts.Ui, new Rectangle(x, y, tw, h + 2), theme.Text2, Draw.Wrap);
                y += h + Dpi.S(6);
            }
            List<KeyValuePair<string, string>> facts = Facts(f);
            int cols = TwoColumns(Width) ? 2 : 1;
            int cw = tw / cols;
            int labelW = Dpi.S(104);
            for (int i = 0; i < facts.Count; i++)
            {
                int cx = x + (i % cols) * cw, cy = y + (i / cols) * Dpi.S(24);
                Draw.Text(g, facts[i].Key, Fonts.Small, new Rectangle(cx, cy, labelW, Dpi.S(22)), theme.Text3, Draw.Line);
                bool mono = facts[i].Key == "Hardware id" || facts[i].Key == "SHA256" || facts[i].Key == "MD5" || facts[i].Key == "Vendor id";
                Draw.Text(g, facts[i].Value, mono ? Fonts.MonoSmall : Fonts.Ui, new Rectangle(cx + labelW, cy, cw - labelW - Dpi.S(14), Dpi.S(22)), theme.Text, Draw.Line);
            }
            y += ((facts.Count + cols - 1) / cols) * Dpi.S(24) + Dpi.S(10);
            List<Advisory> adv = Advis(u);
            if (adv.Count > 0)
            {
                Draw.Text(g, "Security", Fonts.SmallSemibold, new Rectangle(x, y, tw, Dpi.S(22)), theme.Text3, Draw.Line);
                y += Dpi.S(26);
                List<Advisory> sorted = new List<Advisory>(adv);
                AdvisoryRules.Sort(sorted);
                for (int i = 0; i < sorted.Count && i < MaxAdvisoryLines; i++)
                {
                    string page = AdvisoryState.OpenUrlOf(sorted[i]);
                    int lw = page == null ? 0 : Draw.Measure("Open page", Fonts.Ui).Width + Dpi.S(20);
                    Draw.Text(g, AdvisoryRules.DetailLine(sorted[i]), Fonts.Ui, new Rectangle(x, y, Math.Max(Dpi.S(80), tw - lw), Dpi.S(22)), AdvisoryRules.BandOf(sorted[i]) == AdvisoryBand.Critical ? theme.ErrFg : theme.Text, Draw.Line);
                    if (page != null) PaintLink(g, f, "open:" + page, "Open page", x + tw - lw + Dpi.S(10), y);
                    y += Dpi.S(24);
                }
                if (sorted.Count > MaxAdvisoryLines)
                {
                    Draw.Text(g, "and " + (sorted.Count - MaxAdvisoryLines) + " more", Fonts.Small, new Rectangle(x, y, tw, Dpi.S(22)), theme.Text3, Draw.Line);
                    y += Dpi.S(24);
                }
            }
            int lx = x;
            // 1.5.1: for an update PatchVice cannot check, the link says it is the place to look.
            if (f.State == UpdateState.Unknown && VendorPage.Of(u) != null) lx = PaintLink(g, f, "vendor", VendorPage.LinkText, lx, y) + Dpi.S(18);
            else if (SafeUrl(u.ReleaseNotesUrl)) lx = PaintLink(g, f, "notes", "Open release notes", lx, y) + Dpi.S(18);
            if (!string.IsNullOrEmpty(u.DownloadUrl)) lx = PaintLink(g, f, "copy-url", "Copy download link", lx, y) + Dpi.S(18);
            if (!string.IsNullOrEmpty(u.Sha256) || !string.IsNullOrEmpty(u.Md5)) lx = PaintLink(g, f, "copy-hash", "Copy hash", lx, y) + Dpi.S(18);
            PaintLink(g, f, "copy-details", "Copy details", lx, y);
        }

        static bool SafeUrl(string url)
        {
            Uri u;
            return !string.IsNullOrEmpty(url) && Uri.TryCreate(url, UriKind.Absolute, out u) && u.Scheme == Uri.UriSchemeHttps;
        }

        int PaintLink(Graphics g, UpdateFinding f, string action, string text, int x, int y)
        {
            int w = Draw.Measure(text, Fonts.Ui).Width + 2;
            Rectangle box = new Rectangle(x, y, w, Dpi.S(22));
            Link k = new Link();
            k.Box = box;
            k.Action = action;
            k.F = f;
            links.Add(k);
            bool hot = links.Count - 1 == hoverLink;
            Draw.Text(g, text, Fonts.Ui, box, hot ? theme.AccentHover : theme.Accent, Draw.Line);
            if (hot) using (Pen p = new Pen(theme.AccentHover)) g.DrawLine(p, box.X, box.Bottom - Dpi.S(2), box.Right, box.Bottom - Dpi.S(2));
            return x + w;
        }

        // The text of the details of one update, for Copy details.
        public static string DetailsText(UpdateFinding f)
        {
            if (f == null) return "";
            CatalogUpdate u = f.Update;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.AppendLine(u.Title);
            sb.AppendLine(Vendors.KindName(u.Kind) + ", " + PcText.StateText(f) + ", " + PcText.SeverityText(u.Severity));
            if (!string.IsNullOrEmpty(PcText.VersionChangeAscii(f))) sb.AppendLine("Version: " + PcText.VersionChangeAscii(f));
            sb.AppendLine(PcText.WhyText(f));
            if (!string.IsNullOrEmpty(u.Id)) sb.AppendLine("Vendor id: " + u.Id);
            if (!string.IsNullOrEmpty(u.Category)) sb.AppendLine("Category: " + u.Category);
            if (f.MatchedDriver != null) sb.AppendLine("Matched device: " + f.MatchedDriver.DeviceName);
            if (!string.IsNullOrEmpty(f.MatchedHardwareId)) sb.AppendLine("Hardware id: " + f.MatchedHardwareId);
            if (u.ReleaseDate.HasValue) sb.AppendLine("Released: " + PcText.FormatDate(u.ReleaseDate));
            if (u.Size > 0) sb.AppendLine("Size: " + PcText.FormatSize(u.Size));
            sb.AppendLine(PcText.RebootText(u));
            if (!string.IsNullOrEmpty(u.DownloadUrl)) sb.AppendLine("Download: " + u.DownloadUrl);
            if (!string.IsNullOrEmpty(u.Sha256)) sb.AppendLine("SHA256: " + u.Sha256);
            else if (!string.IsNullOrEmpty(u.Md5)) sb.AppendLine("MD5: " + u.Md5);
            if (!string.IsNullOrEmpty(u.ReleaseNotesUrl)) sb.AppendLine("Release notes: " + u.ReleaseNotesUrl);
            foreach (string line in AdvisoryState.DetailLines(u)) sb.AppendLine(line);
            return sb.ToString().TrimEnd();
        }
    }
}
