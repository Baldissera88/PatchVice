namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Drawing.Imaging;
    using System.IO;
    using System.Windows.Forms;

    // --shot <png>: draw the window with made-up data into a PNG for the documents, then exit. Nothing is saved in this run,
    // nothing is read from the network and no update check runs. --page chooses what shows, --select what is picked on it.
    public sealed partial class MainForm
    {
        System.Windows.Forms.Timer shotTimer;
        Form shotPage;
        int shotTicks;

        // The ids --page takes besides the pages, in a --shot run (dialogs and parts of dialogs).
        static readonly string[] ShotDialogIds =
        {
            "palette", "welcome", "welcome-theme", "welcome-usage", AboutForm.AboutPart, AboutForm.ShortcutsPart, AboutForm.CommandLinePart,
            "whatsnew", "usage", "update", "updating", "updating-failed", "update-note", "feedback", "feature"
        };

        bool badPage;

        static string Plain(string text)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            foreach (char c in text ?? "") if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }

        // The id of the page that --page names: the id itself, or the same without hyphens ("msicompare"), or the title
        // ("Fleet"). A shot run also takes the ids of its dialogs. Null, with a line in the Activity panel, when
        // there is no such page.
        string ResolvePage(string given)
        {
            if (given == null) return null;
            if (PageRegistry.Find(given) != null) return given;
            if (IsShot && Array.IndexOf(ShotDialogIds, given) >= 0) return given;
            string plain = Plain(given);
            foreach (PageInfo p in PageRegistry.All)
                if (plain.Length > 0 && (Plain(p.Id) == plain || Plain(p.Title) == plain)) return p.Id;
            badPage = true;
            Log("Ignored: --page " + given + " (unknown page, use one of: " + string.Join(", ", PageIds.All) + ")");
            return null;
        }

        // Called when the window is shown, in a --shot run.
        void StartShot()
        {
            if (badPage)
            {
                Console.Error.WriteLine("Unknown page for --page. Use one of: " + string.Join(", ", PageIds.All));
                Environment.ExitCode = 2;
                Close();
                return;
            }
            string page = options.Page ?? PageIds.Home;
            try { ShotShow(page); }
            catch (Exception ex) { Console.Error.WriteLine("Screenshot page failed: " + ex.Message); }
            shotTimer = new System.Windows.Forms.Timer();
            shotTimer.Interval = 300;
            shotTimer.Tick += delegate { ShotTick(); };
            shotTimer.Start();
        }

        void ShotTick()
        {
            // A page may still be filling in: a short wait, so the controls and the text are drawn.
            if (++shotTicks < 5) return;
            shotTimer.Stop();
            try { ShotSave(); }
            catch (Exception ex) { Console.Error.WriteLine("Screenshot failed: " + ex.Message); }
            Close();
        }

        void ShotShow(string page)
        {
            ShotRequest req = new ShotRequest();
            req.Select = options.Select;
            PageInfo info = PageRegistry.Find(page);
            if (info != null)
            {
                string state = null;
                if (page == PageIds.Settings && options.Select != null) state = PlaceState.Make("section", options.Select);
                if (ShowPage(page, state, true, null) && active != null) active.Shot(req);
                else if (active == null) ShowPage(PageIds.Home, null, true, null);
                SyncShell();
            }
            else
            {
                ShowPage(PageIds.Home, null, true, null);
                if (active != null) active.Shot(req);
                ShotDialog(page);
            }
            // Keep the pointer out of the picture, so nothing shows as hovered.
            try { Cursor.Position = new Point(Screen.PrimaryScreen.Bounds.Right - 2, Screen.PrimaryScreen.Bounds.Bottom - 2); } catch (Exception) { }
        }

        void ShotDialog(string page)
        {
            if (page == "palette")
            {
                palette.Animate = false;
                OpenPalette(options.Select ?? "");
            }
            else if (page == "welcome" || page == "welcome-theme" || page == "welcome-usage")
            {
                WelcomeForm w = new WelcomeForm(theme, Theme.SavedName(), true);
                w.ShowStep(page == "welcome" ? 0 : page == "welcome-theme" ? 1 : 2);
                ShowShotPage(w, true);
            }
            else if (page == AboutForm.AboutPart || page == AboutForm.ShortcutsPart || page == AboutForm.CommandLinePart)
                ShowShotPage(MakeAbout(page), true);
            else if (page == "whatsnew")
                ShowShotPage(new NotesForm(theme, "What's new", "What's new in PatchVice", "You have " + AppInfo.Version + ". The newest versions are listed first.", ReleaseNotes.Sections(ReleaseNotes.Changelog, null, AppInfo.Version)), true);
            else if (page == "usage") ShowShotPage(ShotUsage(), true);
            else if (page == "update") ShowShotPage(ShotUpdate(page), true);
            else if (page == "updating" || page == "updating-failed") ShowShotPage(ShotUpdate(page), false);
            else if (page == "update-note") ShotUpdate(page);
            else if (page == "feedback" || page == "feature") ShowShotPage(ShotFeedback(page), true);
        }

        // Usage data with made-up counts and a made-up install ID, so the page shows what a used one looks like.
        Form ShotUsage()
        {
            MemorySettingStore store = new MemorySettingStore();
            store.Set(UsageData.StateKey, "on");
            store.Set(UsageData.IdKey, "7b0c1e52-3f8a-4d19-9a64-5e2d8c01b7f3");
            store.Set(UsageData.PendingKey, "2026-12-04:starts=3;page_updates=9;page_drivers=4;page_history=3;scan_run=7;install_run=3;intunewin_create=2;palette_open=5;palette_run=4;settings=1");
            UsageData u = new UsageData(store, new LiveRegistry(), Telemetry.Info, delegate { return new DateTime(2026, 12, 5, 9, 30, 0); });
            string themeName = theme.Name;
            u.Env = delegate
            {
                UsageEnvironment e = new UsageEnvironment();
                e.Version = AppInfo.Version; e.WindowsBuild = "26100"; e.WindowsVersion = "24H2"; e.DotNetRelease = "533320";
                e.Theme = themeName; e.Language = "en-US"; e.InstallType = "msi";
                return e;
            };
            return new UsageForm(theme, u, null);
        }

        void ShowShotPage(Form f, bool fit)
        {
            if (f == null) return;
            shotPage = f;
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(Left + Dpi.S(40), Top + Dpi.S(30));
            if (fit && !options.Size.IsEmpty) f.Size = new Size(Math.Min(f.Width, Width - Dpi.S(80)), Math.Min(f.Height, Height - Dpi.S(60)));
            f.Show(this);
            Application.DoEvents();
        }

        void ShotSave()
        {
            string path = options.Shot;
            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            Refresh();
            Rectangle area = shotPage != null ? shotPage.RectangleToScreen(shotPage.ClientRectangle) : RectangleToScreen(ClientRectangle);
            using (Bitmap bmp = new Bitmap(Math.Max(1, area.Width), Math.Max(1, area.Height)))
            {
                // The picture is taken from the screen: DrawToBitmap does not draw the controls of a form on Mono.
                try
                {
                    using (Graphics g = Graphics.FromImage(bmp)) g.CopyFromScreen(area.Location, Point.Empty, area.Size);
                }
                catch (Exception)
                {
                    DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                }
                bmp.Save(path, ImageFormat.Png);
            }
        }
    }
}
