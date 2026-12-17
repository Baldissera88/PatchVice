namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;

    // From a real ASUS desktop: a restart banner that said too much, the unsupported make listed twice, placeholder serial numbers,
    // and "ASUS PC" for a board that has a name.
    public static class AsusFixesTests
    {
        public static void TestPlaceholderSerialsAreNotShown()
        {
            string[] bad = { null, "", "   ", "System Serial Number", "system serial number", "To be filled by O.E.M.", "Default string", "0", "Not Applicable", "N/A", "None",
                "0000000000", "xxxxxxxx", "-----", "FFFFFFFF", "Not Specified", "\0\0" };
            foreach (string s in bad) T.Check(InventoryRules.CleanSerial(s) == null, "placeholder: [" + (s ?? "null") + "]");
            T.Equal("5CG1234ABC", InventoryRules.CleanSerial(" 5CG1234ABC "), "a real serial is trimmed and kept");
            T.Equal("PF3ABCDE", InventoryRules.CleanSerial("PF3ABCDE"), "Lenovo");
            T.Equal("1", InventoryRules.CleanSerial("1"), "a single digit other than 0 is kept");
            T.Equal("D3000X1", InventoryRules.CleanSerial("D3000X1"), "zeros inside are fine");
        }

        public static void TestSerialIsHiddenEverywhere()
        {
            DeviceInfo d = new DeviceInfo();
            d.Vendor = Vendor.Unknown; d.Manufacturer = "ASUSTeK COMPUTER INC."; d.ComputerName = "PC1";
            d.SerialNumber = "System Serial Number";
            T.Check(PcText.SerialText(d) == null, "text helper");
            string ticket = PcReport.Ticket(d, null, new List<HistoryEntry>());
            T.Check(ticket.IndexOf("serial", StringComparison.OrdinalIgnoreCase) < 0, "the ticket has no serial: " + ticket);
            d.SerialNumber = "ABC123456";
            T.Check(PcReport.Ticket(d, null, new List<HistoryEntry>()).Contains("serial ABC123456"), "a real serial is in the ticket");
            T.Equal("ABC123456", PcText.SerialText(d), "real serial");
            ScanResult scan = new ScanResult();
            scan.Device = d;
            d.SerialNumber = "To be filled by O.E.M.";
            string html = PcReport.Html(d, scan, new List<HistoryEntry>(), DateTime.Now);
            T.Check(html.IndexOf("O.E.M", StringComparison.OrdinalIgnoreCase) < 0, "the HTML report has no placeholder");
            FleetDevice fd = new FleetDevice();
            T.Check(InventoryRules.CleanSerial("Default string") == null && fd.Serial == null, "fleet serial helper");
        }

        public static void TestBoardNameForUnsupportedMakers()
        {
            T.Equal("ASUS PRIME B650-PLUS", InventoryRules.BoardName("ASUSTeK COMPUTER INC.", "PRIME B650-PLUS"), "ASUS board");
            T.Equal("MSI MAG B650 TOMAHAWK", InventoryRules.BoardName("Micro-Star International Co., Ltd.", "MAG B650 TOMAHAWK"), "MSI board");
            T.Equal("Gigabyte B550 AORUS", InventoryRules.BoardName("Gigabyte Technology Co., Ltd.", "B550 AORUS"), "Gigabyte board");
            T.Equal("Acme Z1", InventoryRules.BoardName("Acme Computer Inc.", "Z1"), "unknown maker loses the company words");
            T.Equal("ASUS PRIME X", InventoryRules.BoardName("ASUS", "ASUS PRIME X"), "product that holds the maker: as is");
            T.Check(InventoryRules.BoardName("ASUSTeK COMPUTER INC.", "Default string") == null, "a placeholder board gives nothing");
            T.Equal("ASUS", InventoryRules.ShortMaker("ASUSTeK COMPUTER INC."), "short maker");

            DeviceInfo d = new DeviceInfo();
            d.Vendor = Vendor.Unknown; d.Manufacturer = "ASUSTeK COMPUTER INC."; d.Model = null;
            d.BaseBoardManufacturer = "ASUSTeK COMPUTER INC."; d.BaseBoardProduct = "PRIME B650-PLUS";
            T.Equal("ASUS PRIME B650-PLUS", PcText.ModelText(d), "the board instead of ASUS PC");
            d.BaseBoardManufacturer = null;
            T.Equal("ASUS PRIME B650-PLUS", PcText.ModelText(d), "the maker of the computer when the board's is missing");
            d.BaseBoardProduct = null;
            T.Equal("ASUSTeK COMPUTER INC. PC", PcText.ModelText(d), "no board: as before");
            d.Model = "ROG Strix G15";
            d.FriendlyModel = "ROG Strix G15";
            d.BaseBoardProduct = "G513QY";
            T.Equal("ASUSTeK COMPUTER INC. ROG Strix G15", PcText.ModelText(d), "a real model wins over the board");
            DeviceInfo dell = new DeviceInfo();
            dell.Vendor = Vendor.Dell; dell.Manufacturer = "Dell Inc."; dell.BaseBoardProduct = "0ABC";
            T.Equal("Dell PC", PcText.ModelText(dell), "supported makers never show a board");
        }

        public static void TestUnsupportedMessageIsListedOnce()
        {
            ScanResult r = new ScanResult();
            r.Supported = false;
            r.UnsupportedReason = "This PC is not a Dell, HP or Lenovo (ASUSTeK COMPUTER INC.), so there is no vendor catalog for it.";
            r.Warnings.Add(r.UnsupportedReason);
            r.Warnings.Add("Something else was noted.");
            List<string> notes = PcText.NotesOf(r);
            T.Equal(1, notes.Count, "the reason is the headline of the status, not a note");
            T.Equal("Something else was noted.", notes[0], "other notes stay");
            r.Supported = true;
            T.Equal(2, PcText.NotesOf(r).Count, "a supported PC lists every note");
            T.Equal(0, PcText.NotesOf(null).Count, "no scan");
            ScanResult only = new ScanResult();
            only.Supported = false;
            only.UnsupportedReason = "x";
            only.Warnings.Add("x");
            T.Equal(0, PcText.NotesOf(only).Count, "no notes card at all when the reason is all there is");
        }

        public static void TestRestartBannerText()
        {
            string src = System.IO.File.ReadAllText(SrcFile("Ui.PageHome.cs"));
            T.Check(src.Contains("A restart is waiting on this PC. Drivers and software still install; BIOS and firmware wait for the restart."), "new banner text");
            T.Check(!src.Contains("Restart it before you install more updates"), "the old text is gone");
        }

        static string SrcFile(string name)
        {
            string d = System.IO.Directory.GetCurrentDirectory();
            for (int i = 0; i < 5 && d != null; i++)
            {
                string p = System.IO.Path.Combine(System.IO.Path.Combine(d, "src"), name);
                if (System.IO.File.Exists(p)) return p;
                d = System.IO.Path.GetDirectoryName(d);
            }
            throw new System.IO.FileNotFoundException(name);
        }
    }
}
