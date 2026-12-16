namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Windows.Forms;

    // The question on the start page: send anonymous usage data, or not. Asked once.
    public sealed class UsagePrompt : FlatControl, IMeasured
    {
        readonly FlatButton bOn = new FlatButton("Turn on", Glyph.None);
        readonly FlatButton bNo = new FlatButton("No thanks", Glyph.None);
        readonly FlatButton bWhat = new FlatButton("What is sent", Glyph.None);
        public event EventHandler TurnedOn, Declined, WhatRequested;

        public UsagePrompt()
        {
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
            bOn.Primary = true;
            bNo.Outline = true;
            bWhat.Outline = true;
            bOn.Click += delegate { if (TurnedOn != null) TurnedOn(this, EventArgs.Empty); };
            bNo.Click += delegate { if (Declined != null) Declined(this, EventArgs.Empty); };
            bWhat.Click += delegate { if (WhatRequested != null) WhatRequested(this, EventArgs.Empty); };
            Controls.Add(bOn);
            Controls.Add(bNo);
            Controls.Add(bWhat);
        }

        public IEnumerable<Control> Buttons
        {
            get { return new Control[] { bOn, bNo, bWhat }; }
        }

        int TextX
        {
            get { return Dpi.S(64); }
        }

        int TextW(int width)
        {
            return Math.Max(Dpi.S(80), width - TextX - Dpi.S(20));
        }

        int ButtonsW
        {
            get { return bOn.Width + bNo.Width + bWhat.Width + Dpi.S(16); }
        }

        int TextH(int width)
        {
            return Draw.WrapHeight(UsageText.Question, Fonts.Ui, TextW(width));
        }

        public int Measure(int width)
        {
            return Dpi.S(18) + Fonts.UiSemibold.Height + Dpi.S(6) + TextH(width) + Dpi.S(14) + bOn.Height + Dpi.S(18);
        }

        public override void ApplyTheme(Theme t)
        {
            base.ApplyTheme(t);
            bOn.ApplyTheme(t);
            bNo.ApplyTheme(t);
            bWhat.ApplyTheme(t);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int y = Height - Dpi.S(18) - bOn.Height;
            int x = TextX;
            bOn.Location = new Point(x, y);
            bNo.Location = new Point(bOn.Right + Dpi.S(8), y);
            bWhat.Location = new Point(bNo.Right + Dpi.S(8), y);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Surface);
            RectangleF r = new RectangleF(0, 0, Width, Height);
            Draw.Fill(g, r, Dpi.F(8), T.Card);
            Draw.Stroke(g, r, Dpi.F(8), T.Divider, 1f);
            Draw.Fill(g, new RectangleF(0, Dpi.S(10), Dpi.S(3), Height - Dpi.S(20)), 1.5f, T.Accent);
            int s = Dpi.S(26);
            Draw.Icon(g, Glyph.Shield, new RectangleF(Dpi.S(20), Dpi.S(18), s, s), T.Accent);
            int tw = TextW(Width);
            int y = Dpi.S(18);
            Draw.Text(g, UsageText.Title, Fonts.UiSemibold, new Rectangle(TextX, y, tw, Fonts.UiSemibold.Height + 2), T.Text, Draw.Line);
            y += Fonts.UiSemibold.Height + Dpi.S(6);
            Draw.Text(g, UsageText.Question, Fonts.Ui, new Rectangle(TextX, y, tw, TextH(Width) + 2), T.Text2, Draw.Wrap);
        }
    }

    // Settings > What is sent: the exact text of the next message, and the install ID.
    public sealed class UsageForm : PageForm
    {
        readonly string json;
        FlatButton copyButton;

        public UsageForm(Theme t, UsageData data, string sampleId) : base("What usage data holds", t)
        {
            Size = new Size(Dpi.S(1000), Dpi.S(720));
            string id;
            bool today;
            json = data.Preview(DateTime.UtcNow, out id, out today);
            if (sampleId != null) id = sampleId;
            bool on = data.IsOn || sampleId != null;
            Add(new SectionTitle("What is sent"));
            Add(new SettingRow(Glyph.Info, "Why PatchVice asks", UsageText.Why, null));
            SettingRow idRow = new SettingRow(Glyph.User, "Your anonymous install ID", on
                ? "A random number made when you turned usage data on. It is not made from anything on this PC, and it is deleted when you turn usage data off."
                : "Usage data is off, so there is no ID. A random one is made when you turn it on. The text below uses an empty one as an example.", null);
            idRow.Value = on ? id : "none";
            idRow.MonoValue = true;
            Add(idRow);
            Add(new SectionTitle(today ? "The message for today, as it would be sent tomorrow" : "The next message, exactly as it is sent"));
            Add(new TicketCard(json));
            Add(new SectionTitle("Details"));
            Add(new SettingRow(Glyph.Shield, "What is sent, and what never is", UsageText.What + " Nothing is sent from a screenshot run, as SYSTEM, in Windows PE, during Windows setup or the ESP, or while a task sequence runs.", null));
            Add(new SettingRow(Glyph.Code, "To the author of PatchVice, over HTTPS", on
                ? "Sent once a day, 20 seconds after PatchVice starts, for each earlier day that has not been sent. A crash is sent at the next start. If sending fails, PatchVice tries again at the next start and drops days older than 7."
                : "Nothing is sent while usage data is off. The counts above are empty because nothing is counted.", null));
            copyButton = Footer("Copy the text", false, delegate { copyButton.Text = Menus.Copy(json) ? "Copied" : "Clipboard busy"; });
        }
    }
}
