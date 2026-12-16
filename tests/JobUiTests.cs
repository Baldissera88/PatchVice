namespace PatchVice.Tests
{
    using System;
    using System.Windows.Forms;

    // The parts that every page shares while a job runs: the busy guard and the result banner.
    public static class JobUiTests
    {
        public static void Run()
        {
            // Mono on Linux needs an X server to make a control.
            if (Type.GetType("Mono.Runtime") != null && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
            {
                T.Skip("JobUiTests: no display");
                return;
            }
            if (Fonts.Ui == null) Fonts.Init();
            Panel page = new Panel();
            Button starter = new Button();
            starter.Text = "Build";
            Button other = new Button();
            TextBox box = new TextBox();
            Button already = new Button();
            already.Enabled = false;
            FlatButton flat = new FlatButton("Check", Glyph.Check);
            ListView list = new ListView();
            Panel nested = new Panel();
            CheckBox check = new CheckBox();
            nested.Controls.Add(check);
            page.Controls.AddRange(new Control[] { starter, other, box, already, flat, list, nested });

            BusyGuard g = BusyGuard.Start(starter, "Building…", null, page);
            T.Check(!starter.Enabled, "guard: the starter cannot be pressed again");
            T.Check(starter.Text.StartsWith("Building.", StringComparison.Ordinal), "guard: the starter shows the busy label");
            T.Check(!other.Enabled, "guard: another button is off");
            T.Check(!flat.Enabled, "guard: a flat button is off");
            T.Check(!check.Enabled, "guard: a check box in a panel is off");
            T.Check(box.ReadOnly, "guard: a text box is read-only, not greyed");
            T.Check(box.Enabled, "guard: a text box stays enabled so it stays readable");
            T.Check(list.Enabled, "guard: a list stays enabled so it can be read and scrolled");
            g.Release();
            T.Equal("Build", starter.Text, "release: the starter has its text again");
            T.Check(starter.Enabled && other.Enabled && flat.Enabled && check.Enabled, "release: the controls are on again");
            T.Check(!box.ReadOnly, "release: the text box can be edited again");
            T.Check(!already.Enabled, "release: a control that was off before stays off");

            Panel keep = new Panel();
            Button inKeep = new Button();
            keep.Controls.Add(inKeep);
            page.Controls.Add(keep);
            g = BusyGuard.Start(flat, "Publishing…", keep, page);
            T.Check(flat.Working && flat.Text == "Publishing…", "guard: a flat starter shows the busy label");
            T.Check(inKeep.Enabled, "guard: a part that is kept stays on");
            T.Check(!other.Enabled, "guard: the rest is off");
            g.Release();
            T.Check(!flat.Working && flat.Text == "Check" && flat.Enabled, "release: the flat starter is back");

            ResultBanner b = new ResultBanner();
            T.Check(!b.Showing, "banner: hidden at first");
            b.Show(ResultKind.Done, "Built Example.msi.", "Test it next.", new ResultAction("One", null), new ResultAction("Two", null), new ResultAction("Three", null), new ResultAction("Four", null));
            T.Check(b.Showing && b.Kind == ResultKind.Done, "banner: shows a success");
            T.Equal("Built Example.msi.", b.Title, "banner: title");
            T.Equal("Test it next.", b.Detail, "banner: detail");
            T.Equal(3, CountButtons(b) - 1, "banner: three buttons at most, and Close");
            b.Show(ResultKind.Failed, "It failed.", "", null);
            T.Equal(1, CountButtons(b) - 1 + 1, "banner: the buttons of the last result are gone");
            T.Check(b.Kind == ResultKind.Failed, "banner: shows a failure");
            b.Clear();
            T.Check(!b.Showing, "banner: clear hides it");
        }

        static int CountButtons(Control c)
        {
            int n = 0;
            foreach (Control k in c.Controls) if (k is FlatButton) n++;
            return n;
        }
    }
}
