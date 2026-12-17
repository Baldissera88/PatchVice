namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Drawing;
    using System.Text;
    using System.Windows.Forms;
    using Microsoft.Win32;

    // Facts about this installation, for About and for Copy details.
    public static class SysInfo
    {
        public static List<string[]> Details()
        {
            List<string[]> d = new List<string[]>();
            d.Add(new string[] { "Version", AppInfo.Version });
            d.Add(new string[] { "Developer", AppInfo.Developer });
            d.Add(new string[] { ".NET Framework", NetVersion() });
            d.Add(new string[] { "Windows", WindowsVersion() });
            d.Add(new string[] { "Process", (Environment.Is64BitProcess ? "64-bit" : "32-bit") + ", " + Environment.ProcessorCount + " logical processors" });
            d.Add(new string[] { "Computer", Environment.MachineName });
            d.Add(new string[] { "Program", AppInfo.Location });
            d.Add(new string[] { "Settings", Settings.Location });
            d.Add(new string[] { "Fonts", Fonts.UiName + ", " + Fonts.MonoName });
            return d;
        }

        public static string NetVersion()
        {
            try
            {
                using (RegistryKey hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = hk.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
                {
                    object v = k == null ? null : k.GetValue("Release");
                    if (v is int)
                    {
                        int r = (int)v;
                        string name = r >= 533320 ? "4.8.1" : r >= 528040 ? "4.8" : r >= 461808 ? "4.7.2" : r >= 461308 ? "4.7.1" : r >= 460798 ? "4.7" :
                            r >= 394802 ? "4.6.2" : r >= 394254 ? "4.6.1" : r >= 393295 ? "4.6" : r >= 379893 ? "4.5.2" : r >= 378675 ? "4.5.1" : "4.5";
                        return name + " (release " + r + ")";
                    }
                }
            }
            catch (Exception) { }
            return "CLR " + Environment.Version;
        }

        public static string WindowsVersion()
        {
            try
            {
                using (RegistryKey hk = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = hk.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (k != null)
                    {
                        string name = k.GetValue("ProductName") as string ?? "Windows";
                        string disp = k.GetValue("DisplayVersion") as string ?? k.GetValue("ReleaseId") as string ?? "";
                        string build = k.GetValue("CurrentBuild") as string ?? "";
                        object ubr = k.GetValue("UBR");
                        int b;
                        if (int.TryParse(build, out b) && b >= 22000 && name.StartsWith("Windows 10", StringComparison.Ordinal)) name = "Windows 11" + name.Substring(10);
                        string s = name;
                        if (disp.Length > 0) s += " " + disp;
                        if (build.Length > 0) s += " (build " + build + (ubr is int ? "." + ubr : "") + ")";
                        return s;
                    }
                }
            }
            catch (Exception) { }
            return Environment.OSVersion.VersionString;
        }
    }

    // The texts of the Help pages: what PatchVice does, its keyboard shortcuts and its command line.
    public static class HelpTexts
    {
        public const string Blurb = "BIOS, driver, firmware and software updates for Dell, HP and Lenovo PCs, from the vendors' own catalogs. PatchVice shows what is installed and what is newer, installs it safely (checked downloads, BIOS last, AC power and BitLocker handled), keeps a history, and helps an administrator roll updates out with Intune and Configuration Manager.";

        public const string Privacy = "Your data stays on this PC. PatchVice reads the model, BIOS, driver and software lists of this PC and writes only its own logs and the files you choose. It goes on the internet for the vendor catalogs and downloads (Dell, HP and Lenovo hosts only, or the mirror your administrator set), where the model of the PC is part of the address; every download is checked against the vendor's hash before it runs. For updates, when it opens (at most once in 4 hours) and every 6 hours while it is open, it asks GitHub for the latest version, and when you select Install it downloads that version from GitHub and checks it against the checksums of the release. The Fleet and Packages pages use Intune after you sign in. Anonymous usage data is off until you turn it on under Settings > Privacy: then, once a day, PatchVice sends the version, the Windows build, which pages and features you used and the type of a crash to the author, and never paths, file names, tenant or group names, or names of computers, users or domains. Tokens for Intune are kept encrypted for your Windows account only.";

        public const string Licence = "PatchVice is released under the Vice Tools License: free to use, also at work and for customers, but the code may not be copied or changed.";

        public const string Notes = "BIOS, driver and firmware packages are made and signed by Dell, HP and Lenovo. PatchVice only finds, checks and starts them. It does not need Dell Command Update, HP Image Assistant or Lenovo System Update.";

        public static readonly string[][] Shortcuts =
        {
            new string[] { "Ctrl+K", "The command palette: find a page, an action, a recent file or a setting by typing" },
            new string[] { "Ctrl+O", "Open an .intunewin file on the Packages page" },
            new string[] { "Alt+1 to Alt+7", "Go to the pages of the sidebar: Home, Updates, Drivers, Software, History, Fleet, Packages" },
            new string[] { "Alt+Left / Alt+Right", "Back and Forward through the pages you visited" },
            new string[] { "Ctrl+B", "Fold or unfold the sidebar" },
            new string[] { "Ctrl+J", "Open or close the Activity panel" },
            new string[] { "Ctrl+,", "Settings" },
            new string[] { "F1", "The Help menu" },
            new string[] { "Esc", "Close the palette or a window" }
        };

        // Every way to start PatchVice.
        public static readonly string[][] CommandLine =
        {
            new string[] { "PatchVice.exe", "Start on Home, or on the page you used last" },
            new string[] { "PatchVice.exe <file>", "Open an .intunewin file on Packages" },
            new string[] { "--page <id>", "Open a page: home, updates, drivers, software, history, fleet, packages, settings" },
            new string[] { "--theme <name>", "Use this theme for this run only: Light, Dark, Vice, Terminal, Amber or Synthwave. System follows Windows" },
            new string[] { "--fold", "Start with the sidebar folded (this run only)" },
            new string[] { "--size WxH", "The size of the window, for example 1400x900" },
            new string[] { "--", "The rest are file names, also one that starts with --" },
            new string[] { "--shot <file.png> [--size WxH] [--scale <n>]", "Save a picture of the window with made-up data and exit. Nothing is saved in this run" },
            new string[] { "/scan, /install, /detect", "No window, for Intune and Configuration Manager: scan this PC, install updates, or exit 1 when updates are available. Exit codes: 0 done, 1 updates found, 3010 reboot needed, 2 failed, 4 not supported" },
            new string[] { "Example", "PatchVice.exe --page updates --theme vice" }
        };
    }

    // About PatchVice, Keyboard shortcuts and Command line: pages with cards, opened from the Help menu.
    public sealed class AboutForm : PageForm
    {
        public const string AboutPart = "about", ShortcutsPart = "shortcuts", CommandLinePart = "commandline";
        public event Action<UpdateInfo> InstallRequested;
        public event EventHandler WhatsNewRequested;
        readonly KeyTable cli;
        SettingRow rowUpdate;
        FlatButton bUpdate;
        UpdateInfo update;

        public static string TitleFor(string part)
        {
            return part == CommandLinePart ? "Command line" : part == ShortcutsPart ? "Keyboard shortcuts" : "About PatchVice";
        }

        public AboutForm(Theme t, string part, UpdateInfo known) : base(TitleFor(part), t)
        {
            update = known;
            if (part == CommandLinePart)
            {
                Add(new SectionTitle("Command line"));
                cli = new KeyTable(true, HelpTexts.CommandLine);
                Add(cli);
                Add(new SettingRow(Glyph.Info, "Spaces and unknown options", "Quote a path that has spaces. PatchVice ignores an option it does not know and says so in the Activity panel. Several windows can run at once.", null));
            }
            else if (part == ShortcutsPart)
            {
                Add(new SectionTitle("Keyboard shortcuts"));
                Add(new KeyTable(false, HelpTexts.Shortcuts));
            }
            else BuildAbout();
            if (part == ShortcutsPart) return;

            FlatButton bCopy = new FlatButton("Copy details", Glyph.Copy);
            bCopy.Outline = true;
            bCopy.Dock = DockStyle.Left;
            bCopy.ApplyTheme(t);
            bCopy.Click += Safe.Wrap(delegate
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("PatchVice ").Append(AppInfo.Version).Append(" (built ").Append(AppInfo.BuildDate).Append(") by ").Append(AppInfo.Developer).Append("\r\n");
                foreach (string[] kv in SysInfo.Details()) sb.Append(kv[0]).Append(": ").Append(kv[1]).Append("\r\n");
                if (cli != null) sb.Append("\r\n").Append(cli.AsText());
                bCopy.Text = Menus.Copy(sb.ToString()) ? "Copied" : "Clipboard busy";
            });
            footer.Controls.Add(bCopy);
        }

        void BuildAbout()
        {
            AboutHero hero = new AboutHero();
            hero.Version = "Version " + AppInfo.Version;
            hero.Detail = "Built " + AppInfo.BuildDate;
            hero.Developer = AppInfo.Developer;
            hero.Blurb = HelpTexts.Blurb;
            hero.License = "Vice Tools License  \u00b7  Part of the Vice tools, with LogVice, TrackVice and PolicyVice";
            Add(hero);

            Add(new SectionTitle("Privacy"));
            Add(new SettingRow(Glyph.Shield, "Your files stay where they are", HelpTexts.Privacy, null));

            Add(new SectionTitle("License"));
            FlatButton bLicense = SmallButton("Open", delegate { try { Process.Start(AppInfo.Repo + "/blob/main/LICENSE"); } catch (Exception) { Safe.Say("Could not open the license"); } });
            Add(new SettingRow(Glyph.File, "Vice Tools License", HelpTexts.Licence, bLicense));
            Add(new SettingRow(Glyph.Info, "Other software", HelpTexts.Notes, null));

            Add(new SectionTitle("Updates"));
            bUpdate = SmallButton("Check now", delegate { UpdateClicked(); });
            rowUpdate = new SettingRow(Glyph.Live, "Updates", "Releases are published on GitHub: " + Updates.ReleasesUrl, bUpdate);
            Add(rowUpdate);
            FlatButton bNotes = SmallButton("Show", delegate { if (WhatsNewRequested != null) WhatsNewRequested(this, EventArgs.Empty); });
            Add(new SettingRow(Glyph.Text, "What's new", "Read what changed in this version and the ones before it.", bNotes));
            FlatButton bPage = SmallButton("Open", delegate { try { Process.Start(Updates.ReleasesUrl); } catch (Exception) { Safe.Say("Could not open " + Updates.ReleasesUrl); } });
            Add(new SettingRow(Glyph.Github, "PatchVice on GitHub", "The releases, the source and the issues.", bPage));
            if (update != null) ShowUpdate(update);
        }

        void UpdateClicked()
        {
            if (update != null && update.Newer)
            {
                if (update.CanInstall && InstallRequested != null) InstallRequested(update);
                else try { Process.Start(update.Url); } catch (Exception) { }
                return;
            }
            bUpdate.Enabled = false;
            SetUpdateText("Checking GitHub\u2026", "Checking\u2026");
            Updates.CheckAsync(delegate (UpdateInfo r)
            {
                if (IsDisposed || !IsHandleCreated) return;
                try { BeginInvoke((Action)delegate { bUpdate.Enabled = true; ShowUpdate(r); }); } catch (InvalidOperationException) { }
            });
        }

        public void ShowUpdate(UpdateInfo r)
        {
            update = r;
            if (r == null || rowUpdate == null) return;
            if (r.Error != null) SetUpdateText(r.Error + " Releases are published on " + Updates.ReleasesUrl, "Check now");
            else if (r.Newer) SetUpdateText("PatchVice " + r.Latest + " is available. You have " + AppInfo.Version + ". " + (r.CanInstall ? "Install downloads it from GitHub, checks it against the release's checksum and installs it. PatchVice then opens again with the file you had open." : "Download opens the release page."), (r.CanInstall ? "Install " : "Download ") + r.Latest);
            else SetUpdateText("You have the latest version, " + AppInfo.Version + ".", "Check now");
        }

        void SetUpdateText(string desc, string button)
        {
            rowUpdate.Desc = desc;
            bUpdate.Text = button;
            bUpdate.Compact = true;
            bUpdate.AutoWidth();
            bUpdate.Width += Dpi.S(8);
            rowUpdate.PerformLayout();
            Relayout();
            rowUpdate.Invalidate();
        }
    }

    // The Help menu and the pages under it.
    public sealed partial class MainForm
    {
        public const string GuideUrl = AppInfo.Repo + "/blob/main/docs/GUIDE.md";

        void ShowHelpMenu()
        {
            Rectangle r = sidebar.BoundsOf(ShellSidebar.HelpId);
            ContextMenuStrip m = Menus.New(theme);
            Menus.Add(m, "Guide", delegate { OpenLink(GuideUrl); });
            Menus.Add(m, "Keyboard shortcuts", delegate { ShowAbout(AboutForm.ShortcutsPart); });
            Menus.Add(m, "What's new", delegate { ShowAllNotes(); });
            Menus.Separator(m);
            string why = FeedbackBlocked();
            ToolStripMenuItem report = Menus.Add(m, "Report a problem", delegate { OpenProblem(); });
            ToolStripMenuItem feature = Menus.Add(m, "Suggest a feature", delegate { OpenFeature(); });
            if (why != null)
            {
                report.Enabled = feature.Enabled = false;
                report.ToolTipText = feature.ToolTipText = why;
            }
            Menus.Add(m, "Usage data", delegate { ShowUsage(); });
            string blocked = Updates.Blocked;
            ToolStripMenuItem check = Menus.Add(m, "Check for updates", delegate { CheckForUpdates(); });
            if (blocked != null)
            {
                check.Enabled = false;
                check.ToolTipText = blocked;
            }
            Menus.Separator(m);
            Menus.Add(m, "About " + AppInfo.Name, delegate { ShowAbout(AboutForm.AboutPart); });
            m.Show(sidebar, new Point(r.Right + Dpi.S(4), Math.Max(0, r.Bottom - m.PreferredSize.Height)));
        }

        void OpenLink(string url)
        {
            try { Process.Start(url); }
            catch (Exception) { Note("Could not open " + url); }
        }

        AboutForm MakeAbout(string part)
        {
            AboutForm f = new AboutForm(theme, part, pendingUpdate);
            f.InstallRequested += delegate (UpdateInfo u) { f.Close(); InstallUpdate(u); };
            f.WhatsNewRequested += delegate { ShowAllNotes(); };
            return f;
        }

        void ShowAbout(string part)
        {
            using (AboutForm f = MakeAbout(part)) f.ShowDialog(this);
        }

        // ---------- what's new ----------

        string notesSince;

        // At the start: after an upgrade, Home says what changed.
        void CheckUpgraded()
        {
            string last = Settings.Get(PrefKeys.LastVersion);
            if (IsShot) return;
            bool known = !string.IsNullOrEmpty(last) || Settings.Get(PrefKeys.WelcomeSeen) != null || RecentFiles.List().Count > 0;
            if (last != AppInfo.Version) Settings.Set(PrefKeys.LastVersion, AppInfo.Version);
            if (!known || last == AppInfo.Version) return;
            if (!string.IsNullOrEmpty(last) && !Updates.IsNewer(AppInfo.Version, last)) return;
            notesSince = string.IsNullOrEmpty(last) ? null : last;
            UpgradeMessage = AppInfo.Name + " was updated to " + AppInfo.Version + (notesSince != null ? " from " + notesSince : "") + ".";
        }

        // Set when this start follows an upgrade. Home shows it with a button for What's new.
        public string UpgradeMessage;

        void ShowWhatsNew()
        {
            UpgradeMessage = null;
            string md = notesSince != null ? ReleaseNotes.Sections(ReleaseNotes.Changelog, notesSince, AppInfo.Version) : ReleaseNotes.Section(ReleaseNotes.Changelog, AppInfo.Version);
            ShowNotes("What's new", "What's new in " + AppInfo.Name + " " + AppInfo.Version, notesSince != null ? "Everything that changed since " + notesSince + "." : "", md);
        }

        void ShowAllNotes()
        {
            Telemetry.Count("whatsnew_open");
            ShowNotes("What's new", "What's new in " + AppInfo.Name, "You have " + AppInfo.Version + ". The newest versions are listed first.", ReleaseNotes.Sections(ReleaseNotes.Changelog, null, AppInfo.Version));
        }

        void ShowNotes(string caption, string title, string text, string md)
        {
            using (NotesForm f = new NotesForm(theme, caption, title, text, md))
            {
                f.AddButton("Full changelog", DialogResult.Retry, false);
                if (f.ShowDialog(this) == DialogResult.Retry) OpenLink(ReleaseNotes.ChangelogUrl);
            }
        }

        // ---------- updates and usage data ----------

        // Help > Check for updates: asks GitHub now and says what it found.
        void CheckForUpdates()
        {
            string blocked = Updates.Blocked;
            if (blocked != null) { Note(blocked); return; }
            Note("Checking GitHub for updates\u2026");
            Updates.CheckAsync(delegate (UpdateInfo r)
            {
                SafeInvoke(delegate
                {
                    if (r.Error != null) { Note(r.Error); return; }
                    UpdatesUi.Last = r;
                    if (r.Newer) { UpdateFound(r); Note("PatchVice " + r.Latest + " is out. You have " + AppInfo.Version + "."); }
                    else Note("You have the latest version, " + AppInfo.Version + ".");
                });
            });
        }

        // Help > Usage data: what it is, the choice, and the exact text of the next message.
        void ShowUsage()
        {
            Telemetry.Count("usage_preview");
            using (UsageForm f = new UsageForm(theme, Telemetry.Data, Telemetry.ShotDemo ? UsageData.SampleId : null)) f.ShowDialog(this);
        }
    }
}
