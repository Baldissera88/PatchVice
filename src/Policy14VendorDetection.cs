namespace PatchVice
{
    // HKLM\SOFTWARE\Policies\PatchVice   RunVendorDetection   DWORD, default 1 (not set = on): PatchVice may run the signed detection program
    // that a Lenovo package lists (as Lenovo System Update does) during a scan. 0 = never. Details in docs/1.4-parts/D-lenovo-detection.md.
    public static partial class Policy
    {
        public const string RunVendorDetectionName = "RunVendorDetection";

        public static bool RunVendorDetection { get { return FlagOn(Read(RunVendorDetectionName), true); } }
    }
}
