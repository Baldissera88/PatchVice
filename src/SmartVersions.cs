namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;

    // The versions of PatchVice that run on this PC: the installed one, the agent (from its last status) and the notifiers (from their
    // choice files). A part that runs another version than the installed one for more than 10 minutes gets a warning.

    public sealed class RunningVersion
    {
        public string Version;
        public DateTime At;
    }

    public sealed class SmartVersionView
    {
        public string Installed;
        // When the installed file was put there (null when it is not known: then nothing is warned about).
        public DateTime? InstalledSince;
        public string Agent;
        public DateTime? AgentAt;
        public List<RunningVersion> Notifiers = new List<RunningVersion>();
    }

    public sealed class SmartVersionRow
    {
        public string Name;
        public string Version;
        public string Detail;
        public bool Warn;
    }

    public static class SmartVersionRules
    {
        // More than this since the install, and a part still on another version is reported.
        public static readonly TimeSpan Grace = TimeSpan.FromMinutes(10);
        // A notifier whose choice file is older than this is not running (or is asleep); it is not compared.
        public static readonly TimeSpan Alive = TimeSpan.FromMinutes(30);

        public static bool Same(string a, string b)
        {
            return string.Equals(AppShadowRules.ShortVersion(a), AppShadowRules.ShortVersion(b), StringComparison.OrdinalIgnoreCase);
        }

        // True when the part runs another version, and the installed one has been there for more than 10 minutes.
        public static bool Differs(string installed, string running, DateTime? installedSince, DateTime now)
        {
            if (string.IsNullOrEmpty(installed) || string.IsNullOrEmpty(running) || Same(installed, running)) return false;
            return installedSince.HasValue && now - installedSince.Value > Grace;
        }

        public static bool IsAlive(RunningVersion r, DateTime now)
        {
            return r != null && now - r.At <= Alive && r.At <= now.AddMinutes(5);
        }

        public static List<SmartVersionRow> Rows(SmartVersionView v, DateTime now)
        {
            List<SmartVersionRow> rows = new List<SmartVersionRow>();
            if (v == null) return rows;
            SmartVersionRow i = new SmartVersionRow();
            i.Name = "Installed";
            i.Version = v.Installed ?? "unknown";
            rows.Add(i);

            SmartVersionRow a = new SmartVersionRow();
            a.Name = "Smart updates agent";
            if (string.IsNullOrEmpty(v.Agent))
            {
                a.Version = "not recorded yet";
                a.Detail = "It records its version the next time it runs.";
            }
            else
            {
                a.Version = v.Agent;
                a.Detail = v.AgentAt.HasValue ? "Last run " + v.AgentAt.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + "." : null;
                a.Warn = Differs(v.Installed, v.Agent, v.InstalledSince, now);
                if (a.Warn) a.Detail = "Last ran as " + v.Agent + ". It uses the installed version at its next run.";
            }
            rows.Add(a);

            bool any = false;
            foreach (RunningVersion n in v.Notifiers)
            {
                if (!IsAlive(n, now)) continue;
                any = true;
                SmartVersionRow r = new SmartVersionRow();
                r.Name = "Tray notifier";
                r.Version = n.Version;
                r.Warn = Differs(v.Installed, n.Version, v.InstalledSince, now);
                r.Detail = r.Warn ? "It switches to the installed version by itself. If it does not, sign out and in again." : null;
                rows.Add(r);
            }
            if (!any)
            {
                SmartVersionRow r = new SmartVersionRow();
                r.Name = "Tray notifier";
                r.Version = "not seen running";
                rows.Add(r);
            }
            return rows;
        }

        // The sentences for the warnings (none when everything runs the installed version).
        public static List<string> Warnings(SmartVersionView v, DateTime now)
        {
            List<string> l = new List<string>();
            if (v == null) return l;
            if (Differs(v.Installed, v.Agent, v.InstalledSince, now))
                l.Add("The Smart updates agent last ran as PatchVice " + v.Agent + ", but " + v.Installed + " has been installed for more than 10 minutes. It uses the installed version at its next run.");
            foreach (RunningVersion n in v.Notifiers)
                if (IsAlive(n, now) && Differs(v.Installed, n.Version, v.InstalledSince, now))
                    l.Add("A tray notifier still runs PatchVice " + n.Version + ", but " + v.Installed + " has been installed for more than 10 minutes. It switches by itself; if it does not, sign out and in again.");
            return l;
        }

        // The lines of /smartstatus.
        public static List<string> Lines(SmartVersionView v, DateTime now)
        {
            List<string> l = new List<string>();
            if (v == null) return l;
            foreach (SmartVersionRow r in Rows(v, now))
                l.Add("Version, " + r.Name.ToLowerInvariant() + ": " + r.Version + (string.IsNullOrEmpty(r.Detail) || r.Warn ? "" : ". " + r.Detail));
            foreach (string w in Warnings(v, now)) l.Add("Warning: " + w);
            return l;
        }

        // The notifiers, from the choice files of the users. A file that is not valid is skipped; a file without a version (an older
        // notifier) is skipped too.
        public static List<RunningVersion> ReadNotifiers(string usersFolder, Func<string, UserChoice> read)
        {
            List<RunningVersion> l = new List<RunningVersion>();
            try
            {
                if (string.IsNullOrEmpty(usersFolder) || !Directory.Exists(usersFolder)) return l;
                int n = 0;
                foreach (string f in Directory.GetFiles(usersFolder, "*.json"))
                {
                    if (++n > 50) break;
                    UserChoice c = null;
                    try { c = read(f); }
                    catch (Exception) { }
                    if (c == null || string.IsNullOrEmpty(c.NotifierVersion)) continue;
                    RunningVersion r = new RunningVersion();
                    r.Version = c.NotifierVersion;
                    r.At = c.WrittenAt;
                    l.Add(r);
                }
            }
            catch (Exception) { }
            return l;
        }

        // Adds the notifier of this user's own file when the folder listing did not find it (same version and time = same file).
        public static void AddOwn(List<RunningVersion> list, string ownFile, Func<string, UserChoice> read)
        {
            if (list == null || string.IsNullOrEmpty(ownFile)) return;
            UserChoice c = null;
            try { c = read(ownFile); }
            catch (Exception) { }
            if (c == null || string.IsNullOrEmpty(c.NotifierVersion)) return;
            foreach (RunningVersion r in list)
                if (r.Version == c.NotifierVersion && r.At == c.WrittenAt) return;
            RunningVersion n = new RunningVersion();
            n.Version = c.NotifierVersion;
            n.At = c.WrittenAt;
            list.Add(n);
        }

        // The view for this PC: the installed file and when it was put there, the last status and the choice files.
        public static SmartVersionView ReadHere(SmartStatus status)
        {
            SmartVersionView v = new SmartVersionView();
            v.Installed = AppInfo.Version;
            try
            {
                string exe = AppInfo.Location;
                if (!string.IsNullOrEmpty(exe) && File.Exists(exe)) v.InstalledSince = File.GetCreationTime(exe);
            }
            catch (Exception) { }
            if (status != null)
            {
                v.Agent = SmartStatusExtra.AgentVersion(status);
                v.AgentAt = status.WrittenAt;
            }
            v.Notifiers = ReadNotifiers(SmartPaths.UsersFolder, delegate (string f) { return SmartChoiceFile.Read(f); });
            // Users may create their own file in that folder but not list it, so a window without administrator rights sees no files.
            // Its own file it can read by name.
            string own = null;
            try { own = SmartChoiceFile.FileFor(SmartPaths.UsersFolder, System.Security.Principal.WindowsIdentity.GetCurrent().User.Value); }
            catch (Exception) { }
            AddOwn(v.Notifiers, own, delegate (string f) { return SmartChoiceFile.Read(f); });
            // A file nobody can read is no reason to say the tray is gone: a running copy shows by its name.
            bool alive = false;
            foreach (RunningVersion r in v.Notifiers) if (IsAlive(r, DateTime.Now)) alive = true;
            if (!alive)
            {
                try
                {
                    List<string> names = new List<string>();
                    foreach (System.Diagnostics.Process pr in System.Diagnostics.Process.GetProcesses())
                        using (pr) names.Add(pr.ProcessName);
                    v.Notifiers.AddRange(NotifiersFromProcessNames(names, DateTime.Now));
                }
                catch (Exception) { }
            }
            return v;
        }

        // "PatchVice-notify-1.4.2" -> a notifier of version 1.4.2 seen now. Names with another shape are ignored.
        public static List<RunningVersion> NotifiersFromProcessNames(IEnumerable<string> names, DateTime now)
        {
            List<RunningVersion> l = new List<RunningVersion>();
            const string prefix = "PatchVice-notify-";
            if (names == null) return l;
            foreach (string n in names)
            {
                if (n == null || !n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                string ver = SmartStatusExtra.CleanVersion(n.Substring(prefix.Length));
                if (ver == null) continue;
                RunningVersion r = new RunningVersion();
                r.Version = ver;
                r.At = now;
                l.Add(r);
            }
            return l;
        }
    }
}
