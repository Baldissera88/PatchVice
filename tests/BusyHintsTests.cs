namespace PatchVice.Tests
{
    public static class BusyHintsTests
    {
        public static void Run()
        {
            T.Equal("Waiting\u2026", BusyHints.ButtonLabel("Waiting for you to confirm"), "label: a sentence that is not a verb says Waiting");
            T.Equal("Working\u2026", BusyHints.ButtonLabel("Example Notes 4.2.1.msi"), "label: a name says Working");

            T.Equal("5 s", BusyHints.Elapsed(5), "elapsed: seconds");
            T.Equal("1 min 12 s", BusyHints.Elapsed(72), "elapsed: minute and seconds");
            T.Equal("2 min", BusyHints.Elapsed(120), "elapsed: whole minutes");
            T.Equal("1 h 3 min", BusyHints.Elapsed(3780), "elapsed: hours");
            T.Equal("0 s", BusyHints.Elapsed(-4), "elapsed: never negative");
            T.Check(BusyHints.For("Installing the BIOS update", 30).Contains("PC restarts"), "hint: BIOS install");
            T.Check(BusyHints.For("Installing the BIOS update", 5) == null, "hint: BIOS install, none at first");
            T.Check(BusyHints.For("Installing 3 drivers", 130).StartsWith("Still installing - 2 min 10 s", System.StringComparison.Ordinal), "hint: long install");
            T.Check(BusyHints.For("Downloading Example Notes", 5) == null, "hint: none at first");
            T.Check(BusyHints.For("Downloading Example Notes", 40).Contains("downloading"), "hint: long download");
            T.Check(BusyHints.For("Building x.msi", 31).Contains("Still working"), "hint: generic");
            T.Equal("Done: downloading Example Notes.", BusyHints.Done("Downloading Example Notes..."), "done text");
            T.Equal("Done.", BusyHints.Done(null), "done text: empty");
            T.Equal("Building\u2026", BusyHints.ButtonLabel("Building Example Notes 4.2.1.msi..."), "button label: long text keeps the verb");
            T.Equal("Reading PC-01\u2026", BusyHints.ButtonLabel("Reading PC-01"), "button label: a short name is kept");
            T.Equal("Signing\u2026", BusyHints.ButtonLabel("Signing 2 files"), "button label: a count is not kept");
            T.Equal("Downloading\u2026", BusyHints.ButtonLabel("Downloading"), "button label: one word");
            T.Equal("Working\u2026", BusyHints.ButtonLabel(null), "button label: empty");
            T.Equal("Publishing\u2026", BusyHints.ButtonLabel("Publishing Example Notes 4.2.0"), "button label: publishing");
            T.Equal("Waiting for Intune to prepare the upload - 40 s", BusyHints.IntuneWait("upload", 40), "intune wait: upload");
            T.Equal("Intune is processing the file - 1 min 5 s. This can take a few minutes for large apps.", BusyHints.IntuneWait("commit", 65), "intune wait: commit");
            T.Check(BusyHints.IntuneWait("upload", 3) == "Waiting for Intune to prepare the upload - 3 s", "intune wait: upload at the start");
            T.Check(BusyHints.IntuneWait("other", 3) == null, "intune wait: other steps have none");
            T.Check(BusyHints.For("Publishing X: Intune is processing the file - 1 min 5 s", 90) == null, "hint: Publish says it itself");
            T.Equal("Building Example.msi did not finish.", BusyHints.Failed("Building Example.msi..."), "failed text");
            T.Equal("It did not finish.", BusyHints.Failed(""), "failed text: empty");
            T.Equal("Cancelled: building Example.msi.", BusyHints.Cancelled("Building Example.msi..."), "cancelled text");
            T.Equal("95 MB", BusyHints.Size(95L * 1024 * 1024), "size: MB");
            T.Equal("5.4 MB", BusyHints.Size((long)(5.4 * 1024 * 1024)), "size: MB with a decimal");
            T.Equal("210 MB", BusyHints.Size(210L * 1024 * 1024), "size: 210 MB");
            T.Equal("1.5 GB", BusyHints.Size(1536L * 1024 * 1024), "size: GB");
            T.Equal("12 KB", BusyHints.Size(12 * 1024), "size: KB");
        }
    }
}
