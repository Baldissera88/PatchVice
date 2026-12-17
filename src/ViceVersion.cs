namespace PatchVice
{
    using System;
    using System.Globalization;
    using System.Text;

    // The version card of the start page, the same in every Vice app: what is installed, how, when it was last checked, and what the
    // update check found. This file holds no window code and no app name, so it can be copied as it is into the other Vice apps.
    // The app supplies its name, its version and the facts (see VersionGlue in Ui.VersionCard.cs for PatchVice).

    // What the card says about updates.
    public enum VersionKind
    {
        // No check has been made yet.
        NotChecked,
        Checking,
        UpToDate,
        Available,
        // No network, GitHub not reachable, or no release published yet.
        CouldNotCheck,
        // The administrator turned the check off (policy).
        OffByPolicy,
        // The person turned "Check for updates when the app opens" off, and nothing was checked by hand.
        OffInSettings,
        // The device may not check now (screenshot, Windows PE, setup, task sequence, SYSTEM).
        Blocked,
        // A newer version was installed while this window runs from a copy: restart to use it.
        RestartNeeded,
        // The installed file is gone: this window can only be closed.
        Uninstalled
    }

    public enum VersionInstallKind
    {
        Msi,
        Portable
    }

    // The facts a card is built from. Plain data: the app fills it in.
    public sealed class VersionFacts
    {
        public string AppName = "";
        public string Installed = "";
        public VersionInstallKind InstallKind = VersionInstallKind.Portable;
        // The folder of the program file.
        public string Folder = "";
        public bool PolicyOff;
        // The reason the device may not check now, or null.
        public string BlockedReason;
        public bool SettingOn = true;
        public bool Checking;
        // "ok" or "failed" after a check, null when none was made.
        public string Outcome;
        public string Latest = "";
        public string Notes = "";
        public bool LatestIsNewer;
        // True when the Update button can start the update (the files are known, or can be looked up again).
        public bool CanUpdate = true;
        public DateTime? LastTriedUtc;
        // The window runs from a copy of the program file, so that an update never waits for it to close.
        public bool RunningFromCopy;
        // The version that is installed now, when it is newer than the one running (the window runs from a copy). Else empty.
        public string RestartTo = "";
        public bool Uninstalled;
    }

    // What the card shows: all its words, ready.
    public sealed class VersionStatus
    {
        public VersionKind Kind;
        public string AppName = "";
        public string Installed = "";
        public string Latest = "";
        public string Notes = "";
        public VersionInstallKind InstallKind;
        public string Folder = "";
        public string BlockedReason = "";
        public bool CanUpdate;
        public DateTime? LastTriedUtc;
        public bool RunningFromCopy;
        public string RestartTo = "";

        public static VersionStatus Build(VersionFacts f)
        {
            VersionStatus s = new VersionStatus();
            s.AppName = f.AppName ?? "";
            s.Installed = f.Installed ?? "";
            s.InstallKind = f.InstallKind;
            s.Folder = f.Folder ?? "";
            s.LastTriedUtc = f.LastTriedUtc;
            s.Latest = f.Latest ?? "";
            s.CanUpdate = f.CanUpdate;
            s.RunningFromCopy = f.RunningFromCopy;
            s.RestartTo = f.RestartTo ?? "";
            if (f.Uninstalled) { s.Kind = VersionKind.Uninstalled; return s; }
            if (s.RestartTo.Length > 0) { s.Kind = VersionKind.RestartNeeded; return s; }
            if (f.PolicyOff) { s.Kind = VersionKind.OffByPolicy; return s; }
            if (!string.IsNullOrEmpty(f.BlockedReason)) { s.Kind = VersionKind.Blocked; s.BlockedReason = f.BlockedReason; return s; }
            if (f.Checking) { s.Kind = VersionKind.Checking; return s; }
            if (f.Outcome == "failed") { s.Kind = VersionKind.CouldNotCheck; return s; }
            if (f.Outcome == "ok")
            {
                if (f.LatestIsNewer && s.Latest.Length > 0) { s.Kind = VersionKind.Available; s.Notes = VersionNotes.Short(f.Notes); }
                else s.Kind = VersionKind.UpToDate;
                return s;
            }
            s.Kind = f.SettingOn ? VersionKind.NotChecked : VersionKind.OffInSettings;
            return s;
        }

        // "PatchVice 1.2.4"
        public string Title
        {
            get { return (AppName + " " + Installed).Trim(); }
        }

        // "Installed with the MSI in C:\Program Files\PatchVice" or "Portable, running from C:\Tools\PatchVice"
        public string InstallText
        {
            get
            {
                if (InstallKind == VersionInstallKind.Msi) return "Installed with the MSI" + (Folder.Length > 0 ? " in " + Folder : "");
                return "Portable" + (Folder.Length > 0 ? ", running from " + Folder : "");
            }
        }

        // A small line under the install text, only when the window runs from a copy.
        public string CopyText
        {
            get { return RunningFromCopy ? "Running from a copy so updates never wait for you to close " + AppName : ""; }
        }

        // "Last checked for updates: today at 08:59"
        public string LastCheckedText(DateTime nowLocal)
        {
            if (!LastTriedUtc.HasValue) return "Not checked for updates yet";
            return "Last checked for updates: " + When(LastTriedUtc.Value.ToLocalTime(), nowLocal);
        }

        // "today at 08:59", "yesterday at 21:30", "12 December 2026 at 08:59". English words, so that the text does not change with the PC.
        public static string When(DateTime local, DateTime nowLocal)
        {
            string time = local.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (local.Date == nowLocal.Date) return "today at " + time;
            if (local.Date == nowLocal.Date.AddDays(-1)) return "yesterday at " + time;
            return local.ToString("d MMMM yyyy", CultureInfo.InvariantCulture) + " at " + time;
        }

        // The line of the status. Never empty.
        public string StatusText
        {
            get
            {
                switch (Kind)
                {
                    case VersionKind.UpToDate: return "Up to date";
                    case VersionKind.Available: return AppName + " " + Latest + " is available";
                    case VersionKind.CouldNotCheck: return "Could not check for updates (no connection or GitHub not reachable)";
                    case VersionKind.OffByPolicy: return "Update check is turned off by your administrator";
                    case VersionKind.OffInSettings: return "Checking for updates when " + AppName + " opens is turned off in Settings";
                    case VersionKind.Blocked: return string.IsNullOrEmpty(BlockedReason) ? "Update check is not available now" : BlockedReason;
                    case VersionKind.Checking: return "Checking for updates\u2026";
                    case VersionKind.RestartNeeded: return "Restart " + AppName + " to use " + RestartTo;
                    case VersionKind.Uninstalled: return AppName + " was uninstalled. Close this window.";
                    default: return "Not checked yet";
                }
            }
        }

        // The words of the button next to the status, or null for none: Update, Try again, Check now.
        public string ButtonText
        {
            get
            {
                switch (Kind)
                {
                    case VersionKind.RestartNeeded: return "Restart " + AppName;
                    case VersionKind.Available: return CanUpdate ? "Update" : "Release page";
                    case VersionKind.CouldNotCheck: return "Try again";
                    case VersionKind.OffInSettings: return "Check now";
                    case VersionKind.NotChecked: return "Check now";
                    default: return null;
                }
            }
        }

        // One text for a screen reader.
        public string Spoken(DateTime nowLocal)
        {
            string s = Title + ". " + InstallText + ". " + (CopyText.Length > 0 ? CopyText + ". " : "") + (Kind == VersionKind.OffByPolicy || Kind == VersionKind.RestartNeeded || Kind == VersionKind.Uninstalled ? "" : LastCheckedText(nowLocal) + ". ") + StatusText + ".";
            if (Kind == VersionKind.Available && Notes.Length > 0) s += " Release notes: " + Notes.Replace("\n", " ");
            return s;
        }
    }

    // When the app may ask GitHub. Pure rules; the app passes what it knows.
    public static class VersionCheckSchedule
    {
        // At most one check when the app opens in this time.
        public static readonly TimeSpan MinGap = TimeSpan.FromHours(4);

        // gui: the app opens with its window. A command-line mode (/scan, /install, /agent, /notify and the like) never checks.
        // policyOff: the administrator turned the check off: nothing is sent. settingOn: "Check for updates when the app opens".
        public static bool DueOnOpen(bool gui, bool settingOn, bool policyOff, DateTime? lastTriedUtc, DateTime nowUtc)
        {
            if (!gui || policyOff || !settingOn) return false;
            return Due(lastTriedUtc, nowUtc);
        }

        // True when no check was made, or the last one is MinGap old. A clock set back counts as due.
        public static bool Due(DateTime? lastTriedUtc, DateTime nowUtc)
        {
            if (!lastTriedUtc.HasValue) return true;
            TimeSpan age = nowUtc - lastTriedUtc.Value;
            return age >= MinGap || age < TimeSpan.Zero;
        }
    }

    // How the app was installed: with its MSI, or run from a folder.
    public static class VersionInstall
    {
        // installDir: InstallDir under the product's key of HKLM, or null. folder: where the program file is.
        // programFiles: the Program Files folders of this PC.
        public static VersionInstallKind Detect(string installDir, string folder, params string[] programFiles)
        {
            if (!string.IsNullOrEmpty(installDir)) return SameFolder(installDir, folder) ? VersionInstallKind.Msi : VersionInstallKind.Portable;
            if (programFiles != null)
                foreach (string pf in programFiles)
                    if (Under(folder, pf)) return VersionInstallKind.Msi;
            return VersionInstallKind.Portable;
        }

        public static bool SameFolder(string a, string b)
        {
            string x = Norm(a), y = Norm(b);
            return x.Length > 0 && string.Equals(x, y, StringComparison.OrdinalIgnoreCase);
        }

        static bool Under(string folder, string root)
        {
            string f = Norm(folder), r = Norm(root);
            if (f.Length == 0 || r.Length == 0) return false;
            return f.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase);
        }

        static string Norm(string p)
        {
            if (string.IsNullOrEmpty(p)) return "";
            return p.Trim().Replace('/', '\\').TrimEnd('\\');
        }
    }

    // Release notes for a small card: plain text only, a few lines, nothing that can run or look like a link.
    public static class VersionNotes
    {
        public const int MaxChars = 480;
        public const int MaxLines = 6;
        const int MaxLineChars = 160;

        public static string Short(string raw)
        {
            return Short(raw, MaxChars, MaxLines);
        }

        public static string Short(string raw, int maxChars, int maxLines)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            // Never work on more than the start of a long text.
            if (raw.Length > 20000) raw = raw.Substring(0, 20000);
            string[] lines = raw.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            StringBuilder sb = new StringBuilder();
            int count = 0;
            bool cut = false;
            foreach (string l0 in lines)
            {
                string l = Line(l0);
                if (l.Length == 0) continue;
                if (count >= maxLines) { cut = true; break; }
                if (l.Length > MaxLineChars) l = l.Substring(0, MaxLineChars).TrimEnd() + "\u2026";
                int gap = sb.Length > 0 ? 1 : 0;
                if (sb.Length + gap + l.Length > maxChars)
                {
                    int room = maxChars - sb.Length - gap;
                    if (room > 20)
                    {
                        if (gap > 0) sb.Append('\n');
                        sb.Append(l.Substring(0, room).TrimEnd()).Append('\u2026');
                    }
                    else cut = true;
                    break;
                }
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(l);
                count++;
            }
            string result = sb.ToString();
            if (cut && !result.EndsWith("\u2026", StringComparison.Ordinal) && result.Length > 0) result += "\n\u2026";
            return result;
        }

        // One line of markdown as plain text; empty when the line carries nothing to read (a table row, a rule, a heading of the changelog).
        static string Line(string s)
        {
            StringBuilder b = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                if (c == '\t') b.Append(' ');
                else if (char.IsControl(c) || IsHidden(c)) continue;
                else b.Append(c);
            }
            string t = b.ToString().Trim();
            if (t.Length == 0 || t.StartsWith("|", StringComparison.Ordinal) || t.StartsWith("---", StringComparison.Ordinal) || t.StartsWith("***", StringComparison.Ordinal)) return "";
            if (t.StartsWith("<!--", StringComparison.Ordinal)) return "";
            // The title of the release ("## PatchVice 1.3.0") is already in the status line.
            if (t.StartsWith("# ", StringComparison.Ordinal) || t.StartsWith("## ", StringComparison.Ordinal)) return "";
            t = t.TrimStart('#', ' ');
            if (t.StartsWith("- ", StringComparison.Ordinal) || t.StartsWith("* ", StringComparison.Ordinal)) t = "\u2022 " + t.Substring(2).TrimStart();
            t = Links(t);
            t = Tags(t);
            t = Urls(t);
            t = t.Replace("**", "").Replace("__", "").Replace("`", "");
            t = System.Text.RegularExpressions.Regex.Replace(t, " {2,}", " ").Trim();
            if (t == "\u2022") return "";
            return t;
        }

        // [text](address) becomes text.
        static string Links(string s)
        {
            return System.Text.RegularExpressions.Regex.Replace(s, "!?\\[([^\\]]*)\\]\\([^)]*\\)", "$1");
        }

        // Anything between < and > (HTML) goes.
        static string Tags(string s)
        {
            return System.Text.RegularExpressions.Regex.Replace(s, "<[^>]{0,200}>", "");
        }

        // A bare address is not shown: the card is text, not a link.
        static string Urls(string s)
        {
            return System.Text.RegularExpressions.Regex.Replace(s, "(?i)\\b(https?|ftp|file)://\\S+", "");
        }

        // Zero-width, direction-changing and other characters that hide or reorder text.
        static bool IsHidden(char c)
        {
            return (c >= '\u200B' && c <= '\u200F') || (c >= '\u202A' && c <= '\u202E') || (c >= '\u2060' && c <= '\u2064') || (c >= '\u2066' && c <= '\u2069') || c == '\uFEFF' || c == '\u00AD';
        }
    }
}
