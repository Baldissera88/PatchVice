namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Drawing;
    using System.Windows.Forms;

    // A card with a title, a short description and a text box to type in.
    public sealed class FieldBox : Panel, IThemed, IMeasured
    {
        Theme theme = Theme.Light();
        readonly string title, desc;
        readonly int lines;
        public readonly TextBox Box = new TextBox();

        public FieldBox(string title, string desc, int lines)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            this.title = title;
            this.desc = desc;
            this.lines = Math.Max(1, lines);
            Box.Multiline = this.lines > 1;
            Box.AcceptsReturn = this.lines > 1;
            Box.ScrollBars = this.lines > 1 ? ScrollBars.Vertical : ScrollBars.None;
            Box.BorderStyle = BorderStyle.FixedSingle;
            Box.Font = Fonts.Ui;
            Controls.Add(Box);
        }

        public string Value
        {
            get { return Box.Text.Trim(); }
        }

        int TextW(int width)
        {
            return Math.Max(Dpi.S(80), width - Dpi.S(40));
        }

        int BoxTop(int width)
        {
            int y = Dpi.S(12) + Fonts.Ui.Height;
            if (!string.IsNullOrEmpty(desc)) y += Dpi.S(2) + Draw.WrapHeight(desc, Fonts.Small, TextW(width));
            return y + Dpi.S(8);
        }

        int BoxH
        {
            get { return lines > 1 ? Fonts.Ui.Height * lines + Dpi.S(8) : Fonts.Ui.Height + Dpi.S(8); }
        }

        public int Measure(int width)
        {
            return BoxTop(width) + BoxH + Dpi.S(14);
        }

        public void ApplyTheme(Theme t)
        {
            theme = t;
            BackColor = t.Card;
            Box.BackColor = t.Field;
            Box.ForeColor = t.Text;
            Invalidate();
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            Box.SetBounds(Dpi.S(20), BoxTop(Width), TextW(Width), BoxH);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : theme.Bg);
            Draw.Card(g, ClientRectangle, theme);
            int y = Dpi.S(12);
            Draw.Text(g, title, Fonts.Ui, new Rectangle(Dpi.S(20), y, TextW(Width), Fonts.Ui.Height), theme.Text, Draw.Line);
            y += Fonts.Ui.Height + Dpi.S(2);
            if (!string.IsNullOrEmpty(desc))
            {
                int dh = Draw.WrapHeight(desc, Fonts.Small, TextW(Width));
                Draw.Text(g, desc, Fonts.Small, new Rectangle(Dpi.S(20), y, TextW(Width), dh + 2), theme.Text2, Draw.Wrap);
            }
        }
    }

    // A card that lists fields and their values: what goes along with a report.
    public sealed class FieldList : FlatControl, IMeasured
    {
        List<FeedbackField> rows = new List<FeedbackField>();

        public FieldList()
        {
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
        }

        public void SetRows(List<FeedbackField> list)
        {
            rows = list ?? new List<FeedbackField>();
            Invalidate();
        }

        int LabelW(int width)
        {
            int w = 0;
            foreach (FeedbackField f in rows) w = Math.Max(w, Draw.Measure(f.Label, Fonts.SmallSemibold).Width + Dpi.S(20));
            return Math.Min(w, width / 3);
        }

        static Font ValueFont(FeedbackField f)
        {
            return Fonts.Ui;
        }

        int RowH(FeedbackField f, int width)
        {
            int vw = Math.Max(Dpi.S(60), width - Dpi.S(40) - LabelW(width));
            return Math.Max(Fonts.Ui.Height, Draw.WrapHeight(f.Value.Length > 0 ? f.Value : "-", ValueFont(f), vw)) + Dpi.S(10);
        }

        public int Measure(int width)
        {
            int h = Dpi.S(16);
            foreach (FeedbackField f in rows) h += RowH(f, width);
            return h;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(T.Bg);
            Draw.Card(g, ClientRectangle, T);
            int lw = LabelW(Width);
            int vx = Dpi.S(20) + lw;
            int vw = Math.Max(Dpi.S(60), Width - vx - Dpi.S(20));
            int y = Dpi.S(8);
            foreach (FeedbackField f in rows)
            {
                int h = RowH(f, Width);
                Draw.Text(g, f.Label, Fonts.SmallSemibold, new Rectangle(Dpi.S(20), y + Dpi.S(5), lw - Dpi.S(8), Fonts.Ui.Height), T.Text2, Draw.Line);
                string v = f.Value.Length > 0 ? f.Value : "-";
                Draw.Text(g, v, ValueFont(f), new Rectangle(vx, y + Dpi.S(5), vw, h), T.Text, Draw.Wrap);
                y += h;
            }
        }
    }

    // The pages under Help that open a GitHub issue or an e-mail, filled in with what is on the page.
    public abstract class FeedbackPage : PageForm
    {
        readonly SettingRow result;

        protected FeedbackPage(string title, Theme t) : base(title, t)
        {
            Size = new Size(Dpi.S(800), Dpi.S(720));
            result = new SettingRow(Glyph.Info, "Nothing has left this PC", "", null);
        }

        protected void AddResultRow()
        {
            Add(result);
        }

        protected void Said(string title, string text)
        {
            result.Title = title;
            result.Desc = text;
            result.Invalidate();
            Relayout();
        }

        protected void Secondary()
        {
            CloseAs("Close", false);
        }

        // Opens the link in the browser or mail program. When the text was cut to fit, the whole text goes on the clipboard.
        protected void OpenLink(string url, string where, string fullText)
        {
            bool cut = url.IndexOf(Feedback.Escape(Feedback.CutNote), StringComparison.Ordinal) >= 0;
            try { Process.Start(url); }
            catch (Exception)
            {
                bool copied = Menus.Copy(fullText);
                Said("Could not open " + where, copied ? "The text is on the clipboard. Paste it into an e-mail to " + Feedback.Email + " or a new issue on " + Feedback.RepoUrl + "." : "Write to " + Feedback.Email + ".");
                return;
            }
            if (cut && Menus.Copy(fullText)) Said("Opened " + where, "Some text was too long for the link and was cut. The whole text is on the clipboard: paste the rest in yourself. You send it; PatchVice sent nothing.");
            else Said("Opened " + where, "Look it through and send it there. PatchVice sent nothing.");
        }

        // Opens an e-mail when Windows has a program for it. Without one, the text is copied and a page says so.
        protected void OpenMail(string url, string fullText)
        {
            MailResult r = MailHandler.Open(new LiveRegistry(), url, fullText, delegate (string u) { Process.Start(u); }, Menus.Copy);
            if (r.Outcome == MailOutcome.Opened)
            {
                bool cut = url.IndexOf(Feedback.Escape(Feedback.CutNote), StringComparison.Ordinal) >= 0;
                if (cut && Menus.Copy(fullText)) Said("Opened an e-mail to " + Feedback.Email, "Some text was too long for the link and was cut. The whole text is on the clipboard: paste the rest in yourself. You send it; PatchVice sent nothing.");
                else Said("Opened an e-mail to " + Feedback.Email, "Look it through and send it there. PatchVice sent nothing.");
                return;
            }
            Said("There is no e-mail program on this PC", r.Copied ? MailHandler.NoProgramMessage : "Write to " + Feedback.Email + ".");
            using (NoMailDialog d = new NoMailDialog(theme, r.Copied)) d.ShowDialog(this);
        }
    }

    // Shown when Windows has no program for e-mail links. The text is already on the clipboard.
    public sealed class NoMailDialog : FeedbackPage
    {
        public NoMailDialog(Theme t, bool copied) : base("No e-mail program", t)
        {
            Size = new Size(Dpi.S(640), Dpi.S(250));
            MinimumSize = new Size(Dpi.S(480), Dpi.S(230));
            Add(new SettingRow(Glyph.Info, "No e-mail program", copied
                ? MailHandler.NoProgramMessage + ". You can also copy the address, or open a new issue on GitHub."
                : "The text could not be copied. Write to " + Feedback.Email + ", or open a new issue on GitHub.", null));
            Secondary();
            Footer("Copy address", true, delegate { Menus.Copy(Feedback.Email); });
        }
    }

    // Help > Report a problem.
    public sealed class ProblemDialog : FeedbackPage
    {
        readonly FieldBox fWhat, fExpected, fSteps, fActivity;
        readonly ProblemReport filled;

        public ProblemDialog(Theme t, ProblemReport report) : base("Report a problem", t)
        {
            filled = report;
            Add(new SettingRow(Glyph.Shield, "PatchVice sends nothing by itself", "The buttons open a GitHub issue in your browser, or an e-mail in your mail program, filled in with what is on this page. You look it through and send it. The last lines of the Activity panel go along, and you can change them first. They can hold file names; nothing else from your files is added. Anonymous usage data is separate from this report and off until you turn it on in Settings.", null));
            Add(new SectionTitle("In your words"));
            fWhat = new FieldBox("What happened", "What PatchVice did, or the message it showed.", 4);
            fExpected = new FieldBox("What you expected", null, 3);
            fSteps = new FieldBox("Steps to repeat it", "For example: Open Updates, press Scan, the scan stops with an error.", 4);
            Add(fWhat);
            Add(fExpected);
            Add(fSteps);
            Add(new SectionTitle("Filled in by PatchVice, and sent along"));
            FieldList list = new FieldList();
            list.SetRows(report.Filled());
            Add(list);
            fActivity = new FieldBox("Last lines of the Activity panel", "What PatchVice did before the problem. Look it through: remove a line if you do not want it sent. It can hold file names.", 7);
            fActivity.Box.Text = (report.Activity ?? "").Replace("\n", "\r\n");
            Add(fActivity);
            AddResultRow();
            Secondary();
            Footer("Open an e-mail", false, delegate { ProblemReport r = Report(); OpenMail(r.MailUrl(), Feedback.Body(r.Fields())); });
            Footer("Open a GitHub issue", true, delegate { ProblemReport r = Report(); OpenLink(r.IssueUrl(), "a new issue on GitHub", Feedback.Body(r.Fields())); });
        }

        public void Fill(string what, string expected, string steps)
        {
            fWhat.Box.Text = what ?? "";
            fExpected.Box.Text = expected ?? "";
            fSteps.Box.Text = steps ?? "";
        }

        ProblemReport Report()
        {
            ProblemReport r = ProblemReport.Make(filled.Version, filled.Windows, filled.DotNet, filled.Theme, filled.Page, fActivity.Value);
            r.What = fWhat.Value;
            r.Expected = fExpected.Value;
            r.Steps = fSteps.Value;
            return r;
        }
    }

    // Help > Suggest a feature.
    public sealed class FeatureDialog : FeedbackPage
    {
        readonly FieldBox fWhat, fWhy, fHow;

        public FeatureDialog(Theme t) : base("Suggest a feature", t)
        {
            Add(new SettingRow(Glyph.Info, "A wish for PatchVice", "Say what you would like, why, and how you would use it. The buttons open a GitHub issue or an e-mail with this text. You send it; PatchVice sends nothing by itself and adds nothing.", null));
            fWhat = new FieldBox("What you would like", null, 4);
            fWhy = new FieldBox("Why", "What it would solve, or what takes too long today.", 3);
            fHow = new FieldBox("How you would use it", null, 3);
            Add(fWhat);
            Add(fWhy);
            Add(fHow);
            AddResultRow();
            Secondary();
            Footer("Open an e-mail", false, delegate { FeatureWish w = Wish(); OpenMail(w.MailUrl(), Feedback.Body(w.Fields())); });
            Footer("Open a GitHub issue", true, delegate { FeatureWish w = Wish(); OpenLink(w.IssueUrl(), "a new issue on GitHub", Feedback.Body(w.Fields())); });
        }

        public void Fill(string what, string why, string how)
        {
            fWhat.Box.Text = what ?? "";
            fWhy.Box.Text = why ?? "";
            fHow.Box.Text = how ?? "";
        }

        FeatureWish Wish()
        {
            FeatureWish w = new FeatureWish();
            w.What = fWhat.Value;
            w.Why = fWhy.Value;
            w.How = fHow.Value;
            return w;
        }
    }

    public sealed partial class MainForm
    {
        // Why Report a problem and Suggest a feature are not offered on this device now, or null.
        string FeedbackBlocked()
        {
            if (IsShot) return null;
            UpdateContext c = new UpdateContext();
            c.Window = true;
            bool system = false, ts = false;
            try
            {
                using (System.Security.Principal.WindowsIdentity id = System.Security.Principal.WindowsIdentity.GetCurrent()) system = id.IsSystem;
            }
            catch (Exception) { }
            try
            {
                foreach (string n in new string[] { "TSManager", "TsProgressUI" })
                {
                    Process[] ps = Process.GetProcessesByName(n);
                    if (ps.Length > 0) ts = true;
                    foreach (Process p in ps) p.Dispose();
                }
            }
            catch (Exception) { }
            try { UpdateGate.ReadDevice(c, new LiveRegistry(), Environment.UserName, system, ts); }
            catch (Exception) { }
            return FeedbackGate.Reason(c);
        }

        ProblemReport MakeProblem()
        {
            string page = active != null ? active.Title : "";
            return ProblemReport.Make(AppInfo.Version, SysInfo.WindowsVersion(), SysInfo.NetVersion(), theme.Name, page, string.Join("\n", activity.Last(ProblemReport.ActivityLines).ToArray()));
        }

        void OpenProblem()
        {
            if (FeedbackBlocked() != null) return;
            using (ProblemDialog d = new ProblemDialog(theme, MakeProblem())) d.ShowDialog(this);
        }

        void OpenFeature()
        {
            if (FeedbackBlocked() != null) return;
            using (FeatureDialog d = new FeatureDialog(theme)) d.ShowDialog(this);
        }

        // Screenshots of the two pages, with made-up data.
        Form ShotFeedback(string page)
        {
            if (page == "feature")
            {
                FeatureDialog fd = new FeatureDialog(theme);
                fd.Fill("Add a Skip this update button to the Updates page.", "A BIOS update I do not want is offered again at every scan.", "After a scan on a Latitude 7440, to hide the BIOS update for a month.");
                return fd;
            }
            ProblemDialog pd = new ProblemDialog(theme, ProblemReport.Make(AppInfo.Version, "Windows 11 Enterprise 24H2 (26100.2605)", ".NET Framework 4.8.1", theme.Name, "Updates",
                "10:41:07  PatchVice " + AppInfo.Version + ". Press Ctrl+K to find a page or a command.\n10:41:20  Scanning this PC.\n10:41:44  Reading the Dell catalog..."));
            pd.Fill("The scan stops with an error and no updates are listed.", "The updates for this PC.", "1. Open Updates\r\n2. Press Scan");
            return pd;
        }
    }
}
