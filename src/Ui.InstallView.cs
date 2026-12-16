namespace PatchVice
{
    using System;
    using System.Drawing;
    using System.Windows.Forms;

    // The card that shows an install while it runs and after it: the headline, the overall bar and one line per update.
    public sealed class InstallRows : FluentControl, IMeasured
    {
        InstallSession session;
        string headline = "", detail = "";
        int tone = Chips.Accent;
        bool done;

        public InstallRows()
        {
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
            AccessibleRole = AccessibleRole.Grouping;
            AccessibleName = "Install progress";
        }

        public InstallSession Session { get { return session; } }

        public void Begin(InstallSession s)
        {
            session = s;
            done = false;
            tone = Chips.Accent;
            headline = "Installing";
            detail = "";
            Changed();
        }

        // While it runs.
        public void Tick()
        {
            if (session == null || done) return;
            headline = session.Current();
            detail = session.CancelRequested ? "Stopping after this update. The running installer is not interrupted." : "";
            Changed();
        }

        public void Finish(InstallSummary s)
        {
            done = true;
            tone = Chips.OfTone(s.Tone);
            headline = s.Headline;
            detail = s.Detail;
            Changed();
        }

        void Changed()
        {
            AccessibleDescription = headline + (detail.Length > 0 ? ". " + detail : "");
            Invalidate();
        }

        int RowH { get { return Dpi.S(40); } }

        int HeadH(int width)
        {
            int tw = Math.Max(Dpi.S(100), width - Dpi.S(40));
            int h = Dpi.S(16) + Fonts.UiSemibold.Height + Dpi.S(8);
            if (detail.Length > 0) h += Draw.WrapHeight(detail, Fonts.Ui, tw) + Dpi.S(6);
            return h + Dpi.S(6) + Dpi.S(8) + Dpi.S(14);
        }

        public int Measure(int width)
        {
            int n = session == null ? 0 : session.Count;
            return HeadH(width) + n * RowH + Dpi.S(10);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Surface);
            Draw.Card(g, ClientRectangle, theme);
            int x = Dpi.S(20), w = Width - Dpi.S(40);
            int y = Dpi.S(16);
            Draw.Text(g, headline, Fonts.UiSemibold, new Rectangle(x, y, w, Fonts.UiSemibold.Height + 2), theme.Text, Draw.Line);
            y += Fonts.UiSemibold.Height + Dpi.S(8);
            if (detail.Length > 0)
            {
                int h = Draw.WrapHeight(detail, Fonts.Ui, w);
                Draw.Text(g, detail, Fonts.Ui, new Rectangle(x, y, w, h + 2), theme.Text2, Draw.Wrap);
                y += h + Dpi.S(6);
            }
            // the overall bar
            int pct = session == null ? 0 : (done ? (tone == Chips.Good ? 100 : session.Overall) : session.Overall);
            RectangleF track = new RectangleF(x, y, w, Dpi.S(6));
            Draw.Fill(g, track, Dpi.F(3), theme.Divider);
            if (pct > 0)
            {
                Color fill = done ? (tone == Chips.Good ? theme.OkFg : tone == Chips.Bad ? theme.ErrFg : tone == Chips.Warn ? theme.WarnFg : theme.Accent) : theme.Accent;
                Draw.Fill(g, new RectangleF(x, y, Math.Max(Dpi.S(6), w * pct / 100f), Dpi.S(6)), Dpi.F(3), fill);
            }
            y += Dpi.S(6) + Dpi.S(8);
            Draw.Text(g, pct + "%", Fonts.Small, new Rectangle(x, y, w, Fonts.Small.Height + 2), theme.Text2, Draw.Line);
            y = HeadH(Width);
            if (session == null) return;
            foreach (InstallSession.Line l in session.Lines)
            {
                using (Pen p = new Pen(theme.Divider)) g.DrawLine(p, x, y, x + w, y);
                PaintLine(g, l, x, y, w);
                y += RowH;
            }
        }

        void PaintLine(Graphics g, InstallSession.Line l, int x, int y, int w)
        {
            string chip;
            int ctone;
            if (l.Outcome != null)
            {
                chip = PcText.ResultText(l.Outcome.Result);
                ctone = PcText.ResultTone(l.Outcome.Result) + 1;
            }
            else if (l.Finished) { chip = "Done"; ctone = Chips.Good; }
            else if (l.Step == "Waiting") { chip = session.CancelRequested ? "Will not run" : "Waiting"; ctone = Chips.Neutral; }
            else
            {
                chip = PcText.StepText(l.Step);
                if (l.Step == "Downloading" && l.Percent > 0) chip += " " + l.Percent + "%";
                ctone = Chips.Accent;
            }
            int cw = Chips.Width(chip);
            Chips.Paint(g, theme, chip, ctone, x + w - cw, y + (RowH - Chips.Height) / 2);
            int tw = Math.Max(Dpi.S(60), w - cw - Dpi.S(14));
            Draw.Text(g, l.Finding.Update.Title, Fonts.Ui, new Rectangle(x, y, tw, RowH), l.Step == "Waiting" && !l.Finished ? theme.Text2 : theme.Text, Draw.Line);
        }
    }
}
