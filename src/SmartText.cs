namespace PatchVice
{
    using System;
    using System.Globalization;

    // Plain English words for dates, times and counts in Smart updates. The caller gives "now", so tests are exact. 24 hour clock.
    public static class SmartText
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string Clock(DateTime t)
        {
            return t.ToString("HH:mm", Inv);
        }

        public static string Clock(int minutesAfterMidnight)
        {
            int m = Math.Max(0, Math.Min(24 * 60 - 1, minutesAfterMidnight));
            return (m / 60).ToString("00", Inv) + ":" + (m % 60).ToString("00", Inv);
        }

        // "today", "tomorrow", "yesterday" or "Wednesday 23 Dec".
        public static string Day(DateTime t, DateTime now)
        {
            int diff = (int)Math.Round((t.Date - now.Date).TotalDays);
            if (diff == 0) return "today";
            if (diff == 1) return "tomorrow";
            if (diff == -1) return "yesterday";
            return t.ToString("dddd d MMM", Inv);
        }

        // "today at 09:00", "tonight at 17:00" (today, 17:00 or later), "Wednesday 23 Dec at 17:00".
        public static string At(DateTime t, DateTime now)
        {
            string day = Day(t, now);
            if (day == "today" && t.Hour >= 17) day = "tonight";
            return day + " at " + Clock(t);
        }

        public static string Plural(int n, string one, string many)
        {
            return n == 1 ? one : many;
        }

        // "1 update", "3 updates".
        public static string Count(int n, string noun)
        {
            return n.ToString(Inv) + " " + noun + (n == 1 ? "" : "s");
        }

        // "15 minutes", "2 hours", "3 days".
        public static string Span(TimeSpan s)
        {
            double min = Math.Max(0, s.TotalMinutes);
            if (min < 90) return Count((int)Math.Max(1, Math.Round(min)), "minute");
            if (min < 48 * 60) return Count((int)Math.Round(min / 60), "hour");
            return Count((int)Math.Round(min / 1440), "day");
        }
    }
}
