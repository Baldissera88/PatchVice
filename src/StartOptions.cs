namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Globalization;

    // What was given on the command line for this run Unknown options are not an error: they are kept in
    // Ignored, and the Activity panel says so.
    public sealed class StartOptions
    {
        public string[] Paths = new string[0];
        // --page <id>
        public string Page;
        // --theme <name>: this run only.
        public string Theme;
        // --fold: the sidebar starts folded (this run only).
        public bool Fold;
        // --size WxH
        public Size Size;
        // --shot <file.png>: draw the window into a PNG with made-up data and exit. Nothing is saved in this run.
        public string Shot;
        // --scale <percent>: the display scale of a screenshot, such as 150.
        public string Scale;
        // --demo [dell|hp|lenovo]: open with a made-up PC; nothing is read from this PC and nothing is installed.
        public bool Demo;
        public string DemoVendor;
        // --select <text>: what a screenshot shows when a page has more than one state (such as an update step).
        public string Select;
        // Options that were not understood, each with the reason.
        public readonly List<string> Ignored = new List<string>();

        static readonly string[] WithValue = { "--page", "--theme", "--size", "--shot", "--scale", "--select" };

        // A sentence about the ignored options, or null.
        public string IgnoredNote()
        {
            if (Ignored.Count == 0) return null;
            return (Ignored.Count == 1 ? "Ignored this command line option: " : "Ignored these command line options: ") + string.Join("; ", Ignored.ToArray());
        }

        public static StartOptions Parse(string[] args)
        {
            StartOptions o = new StartOptions();
            List<string> paths = new List<string>();
            args = Split(args ?? new string[0]);
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i] ?? "";
                // -- ends the options: the rest are file names, also one that starts with --.
                if (a == "--")
                {
                    for (i++; i < args.Length; i++) if (!string.IsNullOrEmpty(args[i])) paths.Add(args[i].Trim('"'));
                    break;
                }
                string low = a.ToLowerInvariant();
                bool more = i + 1 < args.Length && !IsOption(args[i + 1]);
                if (low == "--fold") o.Fold = true;
                else if (low == "--demo")
                {
                    o.Demo = true;
                    string next = i + 1 < args.Length ? (args[i + 1] ?? "").ToLowerInvariant() : "";
                    if (next == "dell" || next == "hp" || next == "lenovo") { o.DemoVendor = next; i++; }
                }
                else if (low == "--page" && more) o.Page = args[++i].ToLowerInvariant();
                else if (low == "--theme" && more) o.Theme = args[++i];
                else if (low == "--shot" && more) o.Shot = args[++i];
                else if (low == "--scale" && more) o.Scale = args[++i];
                else if (low == "--select" && more) o.Select = args[++i];
                else if (low == "--size" && more)
                {
                    string v = args[++i];
                    string[] wh = v.ToLowerInvariant().Split('x');
                    int w, h;
                    if (wh.Length == 2 && int.TryParse(wh[0], NumberStyles.None, CultureInfo.InvariantCulture, out w)
                        && int.TryParse(wh[1], NumberStyles.None, CultureInfo.InvariantCulture, out h) && w >= 400 && h >= 300 && w <= 8000 && h <= 8000)
                        o.Size = new Size(w, h);
                    else o.Ignored.Add("--size " + v + " (use WxH, for example 1400x900)");
                }
                else if (a.StartsWith("--", StringComparison.Ordinal) && a.Length > 2)
                {
                    if (Array.IndexOf(WithValue, low) >= 0) o.Ignored.Add(a + " (needs a value)");
                    else o.Ignored.Add(a);
                }
                else if (a.Length > 0) paths.Add(a.Trim('"'));
            }
            o.Paths = paths.ToArray();
            return o;
        }

        static bool IsOption(string a)
        {
            return a != null && a.StartsWith("--", StringComparison.Ordinal) && a.Length > 2;
        }

        // --page=updates is the same as --page analyze.
        static string[] Split(string[] args)
        {
            List<string> list = new List<string>();
            bool ended = false;
            foreach (string a in args)
            {
                if (ended || a == "--") { ended = true; list.Add(a); continue; }
                int eq = a == null || !a.StartsWith("--", StringComparison.Ordinal) ? -1 : a.IndexOf('=');
                if (eq > 2 && (Array.IndexOf(WithValue, a.Substring(0, eq).ToLowerInvariant()) >= 0 || a.Substring(0, eq).ToLowerInvariant() == "--demo"))
                {
                    list.Add(a.Substring(0, eq));
                    list.Add(a.Substring(eq + 1));
                }
                else list.Add(a);
            }
            return list.ToArray();
        }
    }
}
