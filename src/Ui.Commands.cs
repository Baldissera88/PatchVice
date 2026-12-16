namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Windows.Forms;

    // The command palette of the main window: Ctrl+K or the search box of the top bar. It only starts what the window already
    // does: it goes to a page, runs an action of the page that shows, opens a recent file, changes the theme, opens a Help
    // page or goes to a setting. The list is built each time the palette opens, so the current state decides what is enabled.
    public sealed partial class MainForm
    {
        CommandPaletteView palette;
        List<CommandEntry> paletteEntries = new List<CommandEntry>();
        Control paletteFocus;

        void BuildPalette()
        {
            palette = new CommandPaletteView();
            palette.Source = PaletteFor;
            palette.Chosen += delegate (CommandEntry e)
            {
                Action run = e.Tag as Action;
                if (run == null) return;
                Telemetry.Count(UsageCounters.Palette);
                // After the palette is gone, so a window it opens does not open over it.
                BeginInvoke((MethodInvoker)delegate { Safe.Run(run); });
            };
            palette.Dismissed += delegate
            {
                try { if (paletteFocus != null && !paletteFocus.IsDisposed && paletteFocus.Visible && paletteFocus.CanFocus) paletteFocus.Focus(); } catch (Exception) { }
                paletteFocus = null;
            };
            Controls.Add(palette);
            palette.ApplyTheme(theme);
            // The picture of the window behind it no longer fits when the window changes.
            Resize += delegate { if (palette.IsOpen) palette.Dismiss(); };
        }

        void TogglePalette()
        {
            if (palette == null) return;
            if (palette.IsOpen) palette.Dismiss();
            else OpenPalette("");
        }

        // The keys of the open palette that never reach its text box. Tab moves like the arrows, and does not leave it.
        bool PaletteKey(Keys keyData)
        {
            switch (keyData)
            {
                case Keys.Control | Keys.K: case Keys.Control | Keys.P: case Keys.Escape: palette.Dismiss(); return true;
                case Keys.Tab: palette.MoveBy(1); return true;
                case Keys.Shift | Keys.Tab: palette.MoveBy(-1); return true;
                case Keys.F1: case Keys.F5: return true;
            }
            return false;
        }

        void OpenPalette(string text)
        {
            if (palette == null) return;
            Telemetry.Count("palette_open");
            paletteEntries = CommandList();
            paletteFocus = ActiveControl;
            palette.Animate = !IsShot;
            palette.Open(this, text);
        }

        List<CommandEntry> PaletteFor(string query, int max)
        {
            List<CommandEntry> all = new List<CommandEntry>();
            all.AddRange(paletteEntries);
            if (CommandSearch.Words(query).Length > 0)
            {
                int n = 0;
                foreach (SettingDef d in SettingsCatalog.Search(query))
                {
                    if (++n > 8) break;
                    SettingDef def = d;
                    SettingPage sp = SettingsCatalog.Page(d.Page);
                    CommandEntry e = Entry(CommandGroups.Settings, d.Title, sp != null ? sp.Title : "", "", delegate { ShowSettings(def.Page, def.Id); });
                    e.Found = n;
                    e.Glyph = Glyph.Gear;
                    all.Add(e);
                }
                foreach (ISettingsSection s in SettingsRegistry.Create())
                {
                    ISettingsSection section = s;
                    CommandEntry e = Entry(CommandGroups.Settings, s.Title, s.Summary, s.Keywords, delegate { ShowSettings(section.Id, null); });
                    e.Glyph = Glyph.Gear;
                    all.Add(e);
                }
            }
            return CommandSearch.Search(query, all, Math.Min(max, CommandSearch.MaxResults));
        }

        static CommandEntry Entry(string group, string title, string detail, string keywords, Action run)
        {
            CommandEntry e = new CommandEntry();
            e.Group = group;
            e.Title = title;
            e.Detail = detail;
            e.Keywords = keywords;
            e.Tag = run;
            return e;
        }

        static CommandEntry Cmd(string group, string title, string detail, string keywords, string hint, Glyph glyph, Action run)
        {
            CommandEntry e = Entry(group, title, detail, keywords, run);
            e.Hint = hint ?? "";
            e.Glyph = glyph;
            return e;
        }

        // Opens the Settings page on a section or on one setting.
        void ShowSettings(string section, string setting)
        {
            string state = PlaceState.Make("section", section);
            if (setting != null) state = PlaceState.Make("section", section, "setting", setting);
            ShowPage(PageIds.Settings, state, true, null);
        }

        List<CommandEntry> CommandList()
        {
            List<CommandEntry> l = new List<CommandEntry>();
            CommandEntry c;

            // Go to
            foreach (PageInfo p in PageRegistry.All)
            {
                if (PageRegistry.HiddenByPolicy(p)) continue;
                PageInfo info = p;
                string problem = PageRegistry.Problem(p);
                c = Cmd(CommandGroups.GoTo, p.Title, problem != null ? "Not available in this build" : p.Hint, p.Keywords, p.Keys ?? "", p.Glyph, delegate { ShowPage(info.Id, null, true, null); });
                l.Add(c);
            }

            // Actions on the page that shows
            if (active != null)
            {
                List<PageCommand> own = null;
                try { own = active.Commands(); }
                catch (Exception) { }
                if (own != null)
                    foreach (PageCommand pc in own)
                    {
                        PageCommand cmd = pc;
                        if (cmd == null || cmd.Run == null) continue;
                        c = Cmd(CommandGroups.Actions, cmd.Title, cmd.Detail, cmd.Keywords, cmd.Shortcut, Glyph.None, cmd.Run);
                        c.Enabled = cmd.Enabled;
                        c.GroupLabel = "Actions on " + active.Title;
                        l.Add(c);
                    }
            }

            // Open
            l.Add(Cmd(CommandGroups.Open, "Open a file or folder", "PatchVice picks the page from the file type", "open file folder browse", "Ctrl+O", Glyph.Open, delegate { OpenDialog(); }));

            // Recent
            int shown = 0;
            foreach (RecentItem r in RecentFiles.List())
            {
                if (++shown > RecentFiles.Max) break;
                RecentItem item = r;
                PageInfo target = PageRegistry.Find(item.PageId);
                c = Cmd(CommandGroups.Recent, item.Label, item.Detail, "recent open " + (item.Pinned ? "pinned " : "") + (target != null ? target.Title : ""), "", Glyph.Recent, delegate { OpenRecent(item); });
                l.Add(c);
            }

            // PatchVice
            foreach (string n in Palettes.Choices)
            {
                string name = n;
                if (string.Equals(name, Theme.SavedName(), StringComparison.OrdinalIgnoreCase)) continue;
                l.Add(Cmd(CommandGroups.PatchVice, "Theme: " + name, name == "System" ? "Follow the Windows app mode" : "Change the colours of PatchVice", "colour color dark light appearance", "", Glyph.Palette, delegate { SetThemeName(name); Note("Theme: " + name + "."); }));
            }
            l.Add(Cmd(CommandGroups.PatchVice, sidebar.Folded ? "Unfold the sidebar" : "Fold the sidebar", "Show only the icons of the sidebar", "sidebar collapse icons", "Ctrl+B", Glyph.Back, delegate { ToggleSidebar(); }));
            l.Add(Cmd(CommandGroups.PatchVice, activity.IsOpen ? "Close the Activity panel" : "Open the Activity panel", "What PatchVice did, line by line", "log activity messages", "Ctrl+J", Glyph.Rows, delegate { activity.Toggle(); }));
            c = Cmd(CommandGroups.PatchVice, "Back", "The page before", "previous history", "Alt+Left", Glyph.Back, delegate { NavGo(false); });
            c.Enabled = places.CanBack;
            l.Add(c);
            c = Cmd(CommandGroups.PatchVice, "Forward", "The page after", "next history", "Alt+Right", Glyph.Forward, delegate { NavGo(true); });
            c.Enabled = places.CanForward;
            l.Add(c);
            l.Add(Cmd(CommandGroups.PatchVice, "What's new", "Every version, newest first", "changelog release notes", "", Glyph.Info, delegate { ShowAllNotes(); }));
            l.Add(Cmd(CommandGroups.PatchVice, "Keyboard shortcuts", "Every key PatchVice knows", "keys hotkeys", "", Glyph.Keyboard, delegate { ShowAbout(AboutForm.ShortcutsPart); }));
            l.Add(Cmd(CommandGroups.PatchVice, "Command line", "Every way to start PatchVice", "arguments options", "", Glyph.Code, delegate { ShowAbout(AboutForm.CommandLinePart); }));
            l.Add(Cmd(CommandGroups.PatchVice, "About " + AppInfo.Name, "The version, the license and where to find the source", "version", "", Glyph.Info, delegate { ShowAbout(AboutForm.AboutPart); }));
            c = Cmd(CommandGroups.PatchVice, "Check for updates", "Ask GitHub for the latest version", "update version release", "", Glyph.Reload, delegate { CheckForUpdates(); });
            c.Enabled = Updates.Blocked == null;
            l.Add(c);
            string why = FeedbackBlocked();
            c = Cmd(CommandGroups.PatchVice, "Report a problem", "Open a prepared GitHub issue or e-mail", "bug issue feedback", "", Glyph.Help, delegate { OpenProblem(); });
            c.Enabled = why == null;
            l.Add(c);
            c = Cmd(CommandGroups.PatchVice, "Suggest a feature", "Open a prepared GitHub issue or e-mail", "idea request feedback", "", Glyph.Help, delegate { OpenFeature(); });
            c.Enabled = why == null;
            l.Add(c);
            l.Add(Cmd(CommandGroups.PatchVice, "Usage data", "What anonymous usage data is, and what would be sent", "telemetry analytics privacy", "", Glyph.Shield, delegate { ShowUsage(); }));
            return l;
        }

        void OpenRecent(RecentItem item)
        {
            if (item == null) return;
            if (!File.Exists(item.Path) && !Directory.Exists(item.Path))
            {
                Note(item.Label + " is not there any more.");
                return;
            }
            string route = PageRegistry.Find(item.PageId) != null ? item.PageId : FileRoutes.PageFor(item.Path);
            if (ShowPage(route, null, true, Handoff.ForPath(item.Path))) AddRecent(item.Path, route);
        }
    }
}
