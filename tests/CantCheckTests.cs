namespace PatchVice.Tests
{
    public static class CantCheckTests
    {
        static UpdateFinding Make(UpdateState s, string reason)
        {
            UpdateFinding f = new UpdateFinding();
            f.Update = new CatalogUpdate();
            f.State = s;
            f.Reason = reason;
            return f;
        }

        public static void TestChipSaysCantCheck()
        {
            T.Equal("Can't check", PcText.StateText(UpdateState.Unknown), "chip of an unknown state");
            T.Equal("New", PcText.StateText(UpdateState.Available), "other chips are unchanged");
            T.Equal("Not for this PC", PcText.StateText(UpdateState.NotApplicable), "other chips are unchanged");
        }

        public static void TestLineStartsWithWhatToDo()
        {
            string w = PcText.ListWhy(Make(UpdateState.Unknown, "Lenovo gives no install check."));
            T.Check(w.StartsWith(PcText.ManualHint + " Lenovo gives no install check."), "hint first, then the reason: " + w);
            T.Equal("Not for another drive.", PcText.ListWhy(Make(UpdateState.NotApplicable, "Not for another drive.")), "no hint on Not for this PC");
            T.Equal("Newer.", PcText.ListWhy(Make(UpdateState.Available, "Newer.")), "no hint on New");
        }
    }
}
