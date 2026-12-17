namespace PatchVice.Tests
{
    using System.Collections.Generic;

    // Lenovo writes hardware ids without the bus; Lenovo System Update matches them inside the full id (seen on a ThinkPad 21KS:
    // the Intel AX211 Bluetooth driver depends on the Wi-Fi card "VEN_8086&DEV_51CA&SUBSYS_231417AA").
    public static class LenovoBareIdTests
    {
        static InstalledDriver Dev(params string[] ids)
        {
            InstalledDriver d = new InstalledDriver();
            d.HardwareIds = new List<string>(ids);
            return d;
        }

        public static void TestBareIdMatchesInsideTheFullId()
        {
            InstalledDriver wifi = Dev("PCI\\VEN_8086&DEV_51CA&SUBSYS_231417AA&REV_00", "PCI\\VEN_8086&DEV_51CA&SUBSYS_231417AA", "PCI\\VEN_8086&DEV_51CA");
            T.Check(HardwareMatch.Rank("VEN_8086&DEV_51CA&SUBSYS_231417AA", wifi) >= 3, "Wi-Fi card found by the id without PCI\\");
            InstalledDriver audio = Dev("HDAUDIO\\FUNC_01&VEN_10EC&DEV_0257&SUBSYS_17AA2316&REV_1000", "HDAUDIO\\FUNC_01&VEN_10EC&DEV_0257&SUBSYS_17AA2316");
            T.Check(HardwareMatch.Rank("VEN_10EC&DEV_0257", audio) >= 2, "audio codec found after FUNC_01&");
            T.Equal(1, HardwareMatch.Rank("VEN_10EC", audio), "maker only is a weak match");
            T.Equal(0, HardwareMatch.Rank("VEN_10EC&DEV_025", audio), "no match in the middle of a value");
            T.Equal(0, HardwareMatch.Rank("VEN_8086&DEV_51CA&SUBSYS_231417AA", Dev("PCI\\VEN_8086&DEV_51CA&SUBSYS_00748086&REV_00")), "another SUBSYS is another device");
            T.Equal(0, HardwareMatch.Rank("EN_8086&DEV_51CA", wifi), "a cut name does not match");
        }

        public static void TestPrefixedIdsStayAsBefore()
        {
            InstalledDriver bt = Dev("USB\\VID_8087&PID_0033&REV_0000", "USB\\VID_8087&PID_0033");
            T.Check(HardwareMatch.Rank("USB\\VID_8087&PID_0033", bt) >= 2, "full id still matches");
            T.Equal(0, HardwareMatch.Rank("PCI\\VID_8087&PID_0033", bt), "another bus does not match");
        }
    }
}
