namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;

    // One entry of the recent list: a path, the page that opened it, when, and whether it is pinned.
    public sealed class RecentItem
    {
        public string Path, PageId;
        public DateTime Utc;
        public bool Pinned;

        public string Label
        {
            get
            {
                string t = (Path ?? "").TrimEnd('\\', '/');
                string n = t.Substring(t.LastIndexOfAny(new char[] { '\\', '/' }) + 1);
                return string.IsNullOrEmpty(n) ? Path : n;
            }
        }

        // The folder the file is in, for the second line of a row.
        public string Detail
        {
            get
            {
                try
                {
                    string d = System.IO.Path.GetDirectoryName((Path ?? "").TrimEnd('\\', '/'));
                    return d ?? "";
                }
                catch (Exception) { return ""; }
            }
        }
    }

    // The recent list. Stored as one string per entry in PrefKeys.Recent: "P|<page id>|<ticks>|<path>", with "-" for an entry
    // that is not pinned. The path comes last. Pinned entries come first, then the others, each group newest first.
    // The pure functions (Parse, Format, Ordered, Added, ...) work on lists and are tested; List, Add, Pin, Remove and Clear
    // read and write the settings.
    public static class RecentFiles
    {
        public const int Max = 20;

        public static RecentItem Parse(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            string[] part = raw.Split(new char[] { '|' }, 4);
            if (part.Length != 4 || part[3].Length == 0) return null;
            long ticks;
            RecentItem e = new RecentItem();
            e.Pinned = part[0] == "P";
            e.PageId = part[1];
            if (long.TryParse(part[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks) && ticks > 0 && ticks <= DateTime.MaxValue.Ticks)
                e.Utc = new DateTime(ticks, DateTimeKind.Utc);
            else e.Utc = DateTime.MinValue;
            e.Path = part[3];
            return e;
        }

        public static string Format(RecentItem e)
        {
            return (e.Pinned ? "P" : "-") + "|" + (e.PageId ?? "").Replace("|", "") + "|" + e.Utc.Ticks.ToString(CultureInfo.InvariantCulture) + "|" + e.Path;
        }

        public static List<RecentItem> ParseAll(IEnumerable<string> raw)
        {
            List<RecentItem> list = new List<RecentItem>();
            if (raw == null) return list;
            foreach (string r in raw)
            {
                RecentItem e = Parse(r);
                if (e != null) list.Add(e);
            }
            return Ordered(list);
        }

        public static List<string> FormatAll(List<RecentItem> list)
        {
            List<string> raw = new List<string>();
            foreach (RecentItem e in list) raw.Add(Format(e));
            return raw;
        }

        // Pinned entries first, then the others, each group newest first. Equal times keep their order.
        public static List<RecentItem> Ordered(List<RecentItem> list)
        {
            List<RecentItem> o = new List<RecentItem>();
            foreach (RecentItem e in Newest(list, true)) o.Add(e);
            foreach (RecentItem e in Newest(list, false)) o.Add(e);
            return o;
        }

        static List<RecentItem> Newest(List<RecentItem> list, bool pinned)
        {
            List<RecentItem> l = new List<RecentItem>();
            foreach (RecentItem e in list)
                if (e.Pinned == pinned)
                {
                    int at = l.Count;
                    while (at > 0 && l[at - 1].Utc < e.Utc) at--;
                    l.Insert(at, e);
                }
            return l;
        }

        static int IndexOf(List<RecentItem> list, string path)
        {
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i].Path, path, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        // Puts the path on top. A pinned entry stays pinned. Only the newest others are kept, so that there are at most Max entries.
        public static List<RecentItem> Added(List<RecentItem> list, string path, string pageId, DateTime utc)
        {
            List<RecentItem> next = new List<RecentItem>(list);
            if (string.IsNullOrEmpty(path)) return Ordered(next);
            int at = IndexOf(next, path);
            RecentItem e = new RecentItem();
            if (at >= 0)
            {
                e.Pinned = next[at].Pinned;
                next.RemoveAt(at);
            }
            e.Path = path;
            e.PageId = pageId;
            e.Utc = utc;
            next.Add(e);
            next = Ordered(next);
            while (next.Count > Max)
            {
                int drop = -1;
                for (int i = next.Count - 1; i >= 0; i--)
                    if (!next[i].Pinned) { drop = i; break; }
                if (drop < 0) break;
                next.RemoveAt(drop);
            }
            return next;
        }

        public static List<RecentItem> Pinned(List<RecentItem> list, string path, bool pinned)
        {
            List<RecentItem> next = new List<RecentItem>(list);
            int at = IndexOf(next, path);
            if (at >= 0) next[at].Pinned = pinned;
            return Ordered(next);
        }

        public static List<RecentItem> Removed(List<RecentItem> list, string path)
        {
            List<RecentItem> next = new List<RecentItem>(list);
            int at = IndexOf(next, path);
            if (at >= 0) next.RemoveAt(at);
            return next;
        }

        // Entries that contain every word of the text in their name, folder or page id.
        public static List<RecentItem> Search(List<RecentItem> list, string text)
        {
            string[] words = (text ?? "").Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return new List<RecentItem>(list);
            List<RecentItem> found = new List<RecentItem>();
            foreach (RecentItem e in list)
            {
                string hay = e.Label + "\n" + e.Detail + "\n" + e.PageId;
                bool all = true;
                foreach (string w in words)
                    if (hay.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0) { all = false; break; }
                if (all) found.Add(e);
            }
            return found;
        }

        // ---------- the stored list ----------

        public static List<RecentItem> List()
        {
            return ParseAll(Settings.GetList(PrefKeys.Recent));
        }

        static void Save(List<RecentItem> list)
        {
            Settings.SetList(PrefKeys.Recent, FormatAll(list));
        }

        public static void Add(string path, string pageId)
        {
            if (Settings.ReadOnly || string.IsNullOrEmpty(path)) return;
            Save(Added(List(), path, pageId, DateTime.UtcNow));
        }

        public static void Pin(string path, bool pinned)
        {
            if (Settings.ReadOnly) return;
            Save(Pinned(List(), path, pinned));
        }

        public static void Remove(string path)
        {
            if (Settings.ReadOnly) return;
            Save(Removed(List(), path));
        }

        // The entries that are not pinned, removed. Pins stay until they are unpinned or removed one by one.
        public static List<RecentItem> Cleared(List<RecentItem> list)
        {
            List<RecentItem> next = new List<RecentItem>();
            foreach (RecentItem e in list) if (e.Pinned) next.Add(e);
            return Ordered(next);
        }

        public static void Clear()
        {
            if (Settings.ReadOnly) return;
            List<RecentItem> left = Cleared(List());
            if (left.Count == 0) Settings.Remove(PrefKeys.Recent);
            else Save(left);
        }
    }
}
