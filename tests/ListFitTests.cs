namespace PatchVice.Tests
{
    using System;
    using System.Windows.Forms;

    // The columns of a list keep their shares: a narrow window must not make them narrow for good.
    public static class ListFitTests
    {
        public static void TestColumnsRecoverWhenTheWindowGrows()
        {
            if (Type.GetType("Mono.Runtime") != null && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))) { T.Skip("ListFitTests: no display"); return; }
            using (Form f = new Form())
            {
                ListView lv = PcLists.Make("Test", 3, "A|250", "B|100", "C|100", "Wide|200");
                lv.Dock = DockStyle.Fill;
                f.Controls.Add(lv);
                f.Width = 1200; f.Height = 500;
                f.Show();
                ListKit.Fit(lv);
                int a1 = lv.Columns[0].Width;
                f.Width = 500;
                Application.DoEvents();
                ListKit.Fit(lv);
                T.Check(lv.Columns[0].Width < a1, "narrow: the first column gives way");
                Application.DoEvents();
                f.Width = 1200;
                Application.DoEvents();
                ListKit.Fit(lv);
                Application.DoEvents();
                T.Check(lv.Columns[0].Width >= a1 - 2, "wide again: the first column is as wide as before (" + lv.Columns[0].Width + " vs " + a1 + ")");
                int sum = 0;
                for (int i = 0; i < lv.Columns.Count; i++) sum += lv.Columns[i].Width;
                T.Check(Math.Abs(sum - lv.ClientSize.Width) <= 2, "the columns fill the list");
                f.Width = 300;
                Application.DoEvents();
                ListKit.Fit(lv);
                T.Check(lv.Columns[0].Width >= Dpi.S(250) * 7 / 10 - 2, "very narrow: no column shrinks to a few pixels (" + lv.Columns[0].Width + ")");
                f.Close();
            }
        }

        // A dense list with many columns does not squeeze them: it scrolls sideways.
        public static void TestCompactListKeepsItsWidths()
        {
            if (Type.GetType("Mono.Runtime") != null && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))) { T.Skip("ListFitTests: no display"); return; }
            using (Form f = new Form())
            {
                ListView lv = PcLists.Make("Test", 2, "A|250", "B|200", "Wide|300");
                ListKit.FillColumn(lv, 2, 60);
                ListKit.Compact(lv);
                lv.Dock = DockStyle.Fill;
                f.Controls.Add(lv);
                f.Width = 900; f.Height = 500;
                f.Show();
                ListKit.Fit(lv);
                T.Check(lv.Columns[2].Width > Dpi.S(300), "wide: the fill column takes what is left");
                f.Width = 400;
                Application.DoEvents();
                ListKit.Fit(lv);
                T.Check(lv.Columns[0].Width == Dpi.S(250) && lv.Columns[1].Width == Dpi.S(200), "narrow: the other columns keep their widths");
                T.Check(lv.Columns[2].Width == Dpi.S(60), "narrow: the fill column keeps its least width");
                f.Close();
            }
        }
    }
}
