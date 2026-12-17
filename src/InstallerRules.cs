namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.Globalization;
    using System.Text.RegularExpressions;

    // The pure rules of the installer: order, command text, password masking and exit codes.
    public static class InstallerRules
    {
        // A restart that is already waiting blocks a BIOS or firmware flash, not a driver, software or dock install.
        public static bool BlockedByPendingRestart(UpdateKind k)
        {
            return k == UpdateKind.Bios || k == UpdateKind.Firmware;
        }

        public static string PendingRestartBlockText(UpdateKind k)
        {
            return "Restart this PC first. A restart is already waiting, and a " + (k == UpdateKind.Bios ? "BIOS" : "firmware") +
                " update must not run on top of it. Run PatchVice again after the restart.";
        }

        public const string PendingRestartNote = " A restart was already waiting on this PC; this update finishes with that restart.";

        public static bool IsRunLast(CatalogUpdate u)
        {
            string v;
            return u.Extra != null && u.Extra.TryGetValue("RunLast", out v) && string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
        }

        public static bool ExtraTrue(CatalogUpdate u, string key)
        {
            string v;
            return u.Extra != null && u.Extra.TryGetValue(key, out v) && string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
        }

        // The exit code after which the queue stops because the package restarts the PC itself (Dell: 6).
        public static int? StopAfterCode(CatalogUpdate u)
        {
            string v;
            int n;
            if (u.Extra != null && u.Extra.TryGetValue("StopAfterCode", out v) && int.TryParse((v ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return n;
            return null;
        }

        // Install order: by kind (Driver ... Bios), the RunLast ones at the very end, Requires first. Equal ones keep their order.
        public static List<UpdateFinding> Order(List<UpdateFinding> items)
        {
            List<KeyValuePair<int, UpdateFinding>> idx = new List<KeyValuePair<int, UpdateFinding>>();
            for (int i = 0; i < items.Count; i++)
                if (items[i] != null && items[i].Update != null) idx.Add(new KeyValuePair<int, UpdateFinding>(i, items[i]));
            idx.Sort(delegate (KeyValuePair<int, UpdateFinding> a, KeyValuePair<int, UpdateFinding> b)
            {
                int x = (IsRunLast(a.Value.Update) ? 1 : 0).CompareTo(IsRunLast(b.Value.Update) ? 1 : 0);
                if (x != 0) return x;
                x = ((int)a.Value.Update.Kind).CompareTo((int)b.Value.Update.Kind);
                if (x != 0) return x;
                return a.Key.CompareTo(b.Key);
            });
            List<UpdateFinding> sorted = new List<UpdateFinding>();
            foreach (KeyValuePair<int, UpdateFinding> p in idx) sorted.Add(p.Value);
            List<UpdateFinding> result = new List<UpdateFinding>();
            HashSet<UpdateFinding> placed = new HashSet<UpdateFinding>();
            HashSet<UpdateFinding> visiting = new HashSet<UpdateFinding>();
            foreach (UpdateFinding f in sorted) Visit(f, sorted, placed, visiting, result);
            return result;
        }

        static void Visit(UpdateFinding f, List<UpdateFinding> all, HashSet<UpdateFinding> placed, HashSet<UpdateFinding> visiting, List<UpdateFinding> result)
        {
            if (placed.Contains(f) || visiting.Contains(f)) return;
            visiting.Add(f);
            if (f.Update.Requires != null)
            {
                foreach (string req in f.Update.Requires)
                {
                    foreach (UpdateFinding other in all)
                        if (!ReferenceEquals(other, f) && string.Equals(other.Update.Id, req, StringComparison.OrdinalIgnoreCase))
                            Visit(other, all, placed, visiting, result);
                }
            }
            visiting.Remove(f);
            placed.Add(f);
            result.Add(f);
        }

        static readonly Regex Placeholder = new Regex("%(FILE|DIR|PACKAGEPATH|LOG|PASSWORD|PWDBIN)%", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Fills %FILE% (always quoted), %DIR% and %PACKAGEPATH% (the folder), %LOG%, %PASSWORD% and %PWDBIN%.
        // A value is never searched again for placeholders. A %FILE% that is already between quotes is not quoted twice.
        public static string Substitute(string template, string file, string dir, string log, string password, string pwdBin)
        {
            if (template == null) return null;
            return Placeholder.Replace(template, delegate (Match m)
            {
                switch (m.Groups[1].Value.ToUpperInvariant())
                {
                    case "FILE":
                        bool quoted = m.Index > 0 && template[m.Index - 1] == '"' && m.Index + m.Length < template.Length && template[m.Index + m.Length] == '"';
                        return quoted ? (file ?? "") : "\"" + (file ?? "") + "\"";
                    case "DIR": case "PACKAGEPATH": return (dir ?? "").TrimEnd('\\');
                    case "LOG": return log ?? "";
                    case "PASSWORD": return password ?? "";
                    case "PWDBIN": return pwdBin ?? "";
                }
                return m.Value;
            });
        }

        public static string Mask(string text, string secret)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(secret)) return text;
            return text.Replace(secret, "****");
        }

        // A password with a quote, a space or a control character cannot be put on a command line safely (/p=%PASSWORD% is
        // not quoted, so a space would split it and the vendor tool would try a wrong password, which counts towards a lockout).
        public static bool PasswordUsable(string password)
        {
            if (string.IsNullOrEmpty(password)) return true;
            foreach (char c in password)
                if (c == '"' || c < 0x20 || c == 0x7f || char.IsWhiteSpace(c)) return false;
            return true;
        }

        // Maps an exit code. Order: the code that stops the queue, restart (3010 and 1641 always, and the vendor's restart codes), success,
        // not applicable. When a vendor gave no list, 0 is success. message is plain words for the user and the history.
        public static InstallResult MapExit(CatalogUpdate u, int code, out string message)
        {
            int? stop = StopAfterCode(u);
            string text = null;
            if (u.ExitCodeText != null) u.ExitCodeText.TryGetValue(code, out text);
            if (stop.HasValue && stop.Value == code)
            {
                message = "Installed " + VersionText(u) + ". The PC is restarting now.";
                return InstallResult.RebootInitiated;
            }
            // A restart code always means a restart, for every vendor, also when the catalog lists it among the success codes
            // (Lenovo's list can be "0,3010"). Otherwise the restart would be missed and the driver reported as in use.
            bool rebootListed = u.RebootCodes != null && u.RebootCodes.Count > 0;
            if (code == 3010 || code == 1641 || (rebootListed && u.RebootCodes.Contains(code)))
            {
                message = "Installed " + VersionText(u) + ". Restart the PC to finish.";
                return InstallResult.SuccessReboot;
            }
            bool successListed = u.SuccessCodes != null && u.SuccessCodes.Count > 0;
            if ((successListed && u.SuccessCodes.Contains(code)) || (!successListed && code == 0))
            {
                message = "Installed " + VersionText(u) + ".";
                return InstallResult.Success;
            }
            if (u.NotApplicableCodes != null && u.NotApplicableCodes.Contains(code))
            {
                message = string.IsNullOrEmpty(text) ? "Not needed on this PC (exit code " + code + ")." : text;
                return InstallResult.NotApplicable;
            }
            message = "Failed with exit code " + code + (string.IsNullOrEmpty(text) ? WindowsText(code) : ": " + text);
            return InstallResult.Failed;
        }

        static string VersionText(CatalogUpdate u)
        {
            return string.IsNullOrEmpty(u.Version) ? (u.Title ?? u.Id ?? "the update") : u.Version;
        }

        static string WindowsText(int code)
        {
            if (code < 2 || code > 15999) return ".";
            try
            {
                string m = new Win32Exception(code).Message;
                if (!string.IsNullOrEmpty(m) && m.IndexOf("Unknown", StringComparison.OrdinalIgnoreCase) < 0) return ": " + m.Trim();
            }
            catch (Exception) { }
            return ".";
        }

        public static string BiosPowerProblem(PowerState p, int minPercent, bool allowOnBattery)
        {
            if (p == null)
                return allowOnBattery ? null : "The power state of this PC could not be read, so the BIOS update did not start.";
            bool maybeBattery = p.HasBattery != false;
            if (!maybeBattery) return null;
            if (p.OnAc != true && !allowOnBattery)
                return "Connect the charger first. A BIOS or firmware update must not run on battery.";
            if (p.Percent.HasValue && p.Percent.Value < minPercent)
                return "The battery is at " + p.Percent.Value + " %. A BIOS or firmware update needs at least " + minPercent + " %. Charge the PC first.";
            return null;
        }
    }
}
