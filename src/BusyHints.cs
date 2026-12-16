namespace PatchVice
{
    using System;

    // Words for the busy strip: how long a job has run, a hint when a wait is long, and the note when it ends.
    public static class BusyHints
    {
        // 5 s, "1 min 12 s", "2 min", "1 h 3 min".
        public static string Elapsed(int seconds)
        {
            if (seconds < 0) seconds = 0;
            if (seconds < 60) return seconds + " s";
            int min = seconds / 60, s = seconds % 60;
            if (min < 60) return s == 0 ? min + " min" : min + " min " + s + " s";
            int h = min / 60;
            min = min % 60;
            return min == 0 ? h + " h" : h + " h " + min + " min";
        }

        // A hint for a wait that the app cannot measure, or null. text is what the job says, seconds how long it has run.
        public static string For(string text, int seconds)
        {
            string t = (text ?? "").ToLowerInvariant();
            // Publish to Intune says it itself, with the time.
            if (t.IndexOf("intune is processing", StringComparison.Ordinal) >= 0 || t.IndexOf("waiting for intune", StringComparison.Ordinal) >= 0) return null;
            // A BIOS update runs the vendor flash tool: it can take several minutes and the PC restarts.
            if (t.IndexOf("bios", StringComparison.Ordinal) >= 0 && t.IndexOf("install", StringComparison.Ordinal) >= 0 && seconds >= 20)
                return "A BIOS update takes several minutes and the PC restarts. Keep it on AC power and do not turn it off.";
            if (t.IndexOf("install", StringComparison.Ordinal) >= 0 && seconds >= 60) return "Still installing - " + Elapsed(seconds) + ". Large installers can take several minutes.";
            if (t.IndexOf("download", StringComparison.Ordinal) >= 0 && seconds >= 30) return "Still downloading. A slow network or a large file takes a while. You can cancel.";
            if (t.IndexOf("publish", StringComparison.Ordinal) >= 0 && seconds >= 45) return "Intune is still processing the upload. This can take a few minutes.";
            if (seconds >= 30) return "Still working. PatchVice has not stopped.";
            return null;
        }

        // The label of the button that started a job: "Installing Dell Latitude BIOS 1.24.0..." gives "Installing...", and
        // "Reading PC-01" gives "Reading PC-01..." (a short name is kept, a long text or a file name is not).
        public static string ButtonLabel(string busyText)
        {
            string t = (busyText ?? "").Trim().TrimEnd('.', '\u2026', ' ');
            if (t.Length == 0) return "Working\u2026";
            int sp = t.IndexOf(' ');
            if (sp < 0) return t + "\u2026";
            string first = t.Substring(0, sp);
            string rest = t.Substring(sp + 1).Trim();
            // Only a verb like "Building" or "Reading" makes a button label. "Waiting for the PC to restart" does not.
            if (!first.EndsWith("ing", StringComparison.OrdinalIgnoreCase))
                return t.IndexOf("wait", StringComparison.OrdinalIgnoreCase) >= 0 ? "Waiting\u2026" : "Working\u2026";
            if (rest.Length > 0 && rest.Length <= 12 && rest.IndexOf(' ') < 0 && rest.IndexOf('.') < 0 && rest.IndexOf('\\') < 0 && rest.IndexOf('/') < 0)
                return first + " " + rest + "\u2026";
            return first + "\u2026";
        }

        // What Publish to Intune says while it waits for Intune. step is "upload" (the upload address) or "commit" (the file is
        // processed). Words with the time, so that a wait of minutes is not mistaken for a stop.
        public static string IntuneWait(string step, int seconds)
        {
            if (step == "upload") return "Waiting for Intune to prepare the upload - " + Elapsed(seconds);
            if (step == "commit") return "Intune is processing the file - " + Elapsed(seconds) + ". This can take a few minutes for large apps.";
            return null;
        }

        // 5.4 MB, 210 MB, 1.2 GB: for the progress text of a download.
        public static string Size(long bytes)
        {
            if (bytes < 0) bytes = 0;
            double mb = bytes / (1024.0 * 1024.0);
            if (mb >= 1024) return (mb / 1024.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " GB";
            if (mb >= 100) return Math.Round(mb).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " MB";
            if (mb >= 0.1) return mb.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " MB";
            return Math.Max(1, bytes / 1024).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " KB";
        }

        // "Building Example Notes.msi..." gives "Building Example Notes.msi did not finish."
        public static string Failed(string busyText)
        {
            string t = Core(busyText);
            return t.Length == 0 ? "It did not finish." : Upper(t) + " did not finish.";
        }

        // "It was cancelled: building Example Notes.msi."
        public static string Cancelled(string busyText)
        {
            string t = Core(busyText);
            return t.Length == 0 ? "It was cancelled." : "Cancelled: " + char.ToLowerInvariant(t[0]) + t.Substring(1) + ".";
        }

        static string Core(string busyText)
        {
            return (busyText ?? "").Trim().TrimEnd('.', '\u2026', ' ');
        }

        static string Upper(string t)
        {
            return t.Length == 0 ? t : char.ToUpperInvariant(t[0]) + t.Substring(1);
        }

        // "Downloading Example Notes..." gives "Done: downloading Example Notes."
        public static string Done(string busyText)
        {
            string t = (busyText ?? "").Trim().TrimEnd('.', '…', ' ');
            if (t.Length == 0) return "Done.";
            return "Done: " + char.ToLowerInvariant(t[0]) + t.Substring(1) + ".";
        }
    }
}
