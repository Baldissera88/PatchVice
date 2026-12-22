namespace PatchVice.Tests
{
    public static class TypedTimeTests
    {
        static int Min(string s)
        {
            int m;
            return SmartText.TryParseClock(s, out m) ? m : -1;
        }

        public static void TestTypedTimesAreRead()
        {
            T.Equal(12 * 60 + 15, Min("12:15"), "12:15");
            T.Equal(9 * 60 + 5, Min("9:05"), "9:05");
            T.Equal(9 * 60 + 5, Min("9.05"), "9.05");
            T.Equal(9 * 60 + 5, Min("0905"), "0905");
            T.Equal(9 * 60 + 5, Min("905"), "905");
            T.Equal(17 * 60, Min("17"), "17");
            T.Equal(0, Min("0:00"), "midnight");
            T.Equal(23 * 60 + 59, Min(" 23:59 "), "spaces are ignored");
        }

        public static void TestWrongTimesAreRefused()
        {
            string[] bad = { "", "  ", "24:00", "12:60", "abc", "12:", ":30", "12:345", "1:2:3", "-1:00", "99" };
            foreach (string b in bad) T.Equal(-1, Min(b), "refused: '" + b + "'");
            T.Equal(-1, Min(null), "null");
        }
    }
}
