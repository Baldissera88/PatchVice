namespace PatchVice
{
    using System;
    using System.Collections.Generic;

    // The state a page keeps for Back: "key=value;key=value". Values have no semicolon.
    public static class PlaceState
    {
        public static string Get(string state, string key)
        {
            if (string.IsNullOrEmpty(state) || key == null) return null;
            foreach (string part in state.Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq > 0 && string.Equals(part.Substring(0, eq), key, StringComparison.Ordinal))
                {
                    string v = part.Substring(eq + 1);
                    return v.Length == 0 ? null : v;
                }
            }
            return null;
        }

        public static string Make(params string[] keyValues)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i + 1 < keyValues.Length; i += 2)
            {
                if (string.IsNullOrEmpty(keyValues[i + 1])) continue;
                if (sb.Length > 0) sb.Append(';');
                sb.Append(keyValues[i]).Append('=').Append(keyValues[i + 1].Replace(';', ','));
            }
            return sb.Length == 0 ? null : sb.ToString();
        }
    }

    // When the sidebar folds to icons by itself.
    public static class ShellFold
    {
        public const int AutoBelow = 1200;

        public static bool ShouldFold(int clientWidth, bool saved, double scale)
        {
            return ShouldFold(clientWidth, saved, scale, false);
        }

        // openedNarrow: Ctrl+B opened the sidebar in a narrow window, for this session.
        public static bool ShouldFold(int clientWidth, bool saved, double scale, bool openedNarrow)
        {
            if (IsNarrow(clientWidth, scale)) return !openedNarrow;
            return saved;
        }

        public static bool IsNarrow(int clientWidth, double scale)
        {
            if (scale <= 0) scale = 1;
            return clientWidth < AutoBelow * scale;
        }
    }

    // What was shown, for Back and Forward: a page and what it saved with SaveState.
    public sealed class PlaceEntry
    {
        public string PageId, State;

        public string Key
        {
            get { return PageId ?? ""; }
        }

        public static PlaceEntry ForPage(string id, string state)
        {
            PlaceEntry e = new PlaceEntry();
            e.PageId = id;
            e.State = state;
            return e;
        }
    }

    // A browser-like history of the pages. Visiting a new page drops what was ahead; the page already shown is replaced.
    public sealed class PlaceHistory
    {
        public const int Max = 50;
        readonly List<PlaceEntry> items = new List<PlaceEntry>();
        int pos = -1;

        public PlaceEntry Current
        {
            get { return pos >= 0 && pos < items.Count ? items[pos] : null; }
        }

        public int Count
        {
            get { return items.Count; }
        }

        public bool CanBack
        {
            get { return pos > 0; }
        }

        public bool CanForward
        {
            get { return pos >= 0 && pos < items.Count - 1; }
        }

        public void Visit(PlaceEntry e)
        {
            if (e == null) return;
            PlaceEntry cur = Current;
            if (cur != null && cur.Key == e.Key) { items[pos] = e; return; }
            if (pos < items.Count - 1) items.RemoveRange(pos + 1, items.Count - pos - 1);
            items.Add(e);
            while (items.Count > Max) items.RemoveAt(0);
            pos = items.Count - 1;
        }

        public PlaceEntry Back()
        {
            if (!CanBack) return null;
            pos--;
            return Current;
        }

        public PlaceEntry Forward()
        {
            if (!CanForward) return null;
            pos++;
            return Current;
        }

        public void Clear()
        {
            items.Clear();
            pos = -1;
        }

        // Takes a page out of the history, for a page that turned out not to be available.
        public void RemovePage(string pageId)
        {
            int newPos = -1;
            List<PlaceEntry> keep = new List<PlaceEntry>();
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].PageId == pageId) { if (i <= pos && keep.Count > 0) newPos = keep.Count - 1; continue; }
                keep.Add(items[i]);
                if (i <= pos) newPos = keep.Count - 1;
            }
            items.Clear();
            items.AddRange(keep);
            pos = items.Count == 0 ? -1 : Math.Max(0, newPos);
        }
    }

    // How the sidebar fits the height of the window.
    public static class SidebarFit
    {
        public const int Pages = 13;   // 1.5: Central, Remote PC
        public const int Groups = 3;
        // The rows below the pages: Help and Fold (Settings is a page, counted in Pages).
        public const int BottomRows = 2;

        // Sets the row height (36, 32 or 28 px, scaled), whether the group labels show and whether the middle zone has to
        // scroll. The labels go first, then the rows scroll.
        public static void Fit(int height, float scale, out int rowH, out bool labels, out bool scrolls)
        {
            Fit(height, scale, false, out rowH, out labels, out scrolls);
        }

        // folded: the sidebar shows icons only, so there are no group labels, only a thin gap between the groups.
        public static void Fit(int height, float scale, bool folded, out int rowH, out bool labels, out bool scrolls)
        {
            if (scale <= 0) scale = 1;
            labels = !folded;
            scrolls = false;
            int[] sizes = { 36, 32, 28 };
            if (!folded)
            {
                foreach (int s in sizes)
                {
                    rowH = (int)Math.Round(s * scale);
                    if (Need(rowH, scale, true) <= height) return;
                }
            }
            labels = false;
            foreach (int s in sizes)
            {
                rowH = (int)Math.Round(s * scale);
                if (Need(rowH, scale, false) <= height) return;
            }
            rowH = (int)Math.Round(28 * scale);
            scrolls = true;
        }

        // The height of the whole sidebar: the brand on top, the pages above Settings in the middle zone, the bottom zone (Settings, Help, Fold).
        public static int Need(int rowH, float scale, bool labels)
        {
            int middle = (Pages - 1) * rowH + (labels ? Groups * (int)Math.Round(26 * scale) : 3 * (int)Math.Round(8 * scale));
            return (int)Math.Round((14 + 28 + 10) * scale) + middle + (1 + BottomRows) * rowH + (int)Math.Round(10 * scale);
        }
    }

    // How much of the top bar shows at a width.
    public static class TopBarFit
    {
        public const int Full = 0, Compact = 1, Tight = 2;

        public static int Mode(int width, float scale)
        {
            if (scale <= 0) scale = 1;
            if (width >= 1000 * scale) return Full;
            if (width >= 760 * scale) return Compact;
            return Tight;
        }
    }

    // The keys of the shell. System.Windows.Forms.Keys values, so this file needs no reference to Windows Forms.
    public static class ShellKeys
    {
        const int Control = 0x20000, Alt = 0x40000, Comma = 0xBC;

        // "Alt+1" to "Alt+9" (PatchVice uses 1 to 7) or "Ctrl+," for a key that opens a page, else null. PageRegistry has the page for each text.
        public static string PageKey(int keyData)
        {
            int mods = keyData & ~0xFFFF;
            int code = keyData & 0xFFFF;
            if (mods == Alt && code >= 0x31 && code <= 0x39) return "Alt+" + (char)code;
            if (mods == Control && code == Comma) return "Ctrl+,";
            return null;
        }
    }
}
