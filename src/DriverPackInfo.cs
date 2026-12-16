namespace PatchVice
{
    using System;
    using System.Collections.Generic;

    // One driver pack for OS deployment (Dell, HP, Lenovo). Filled by the vendor's driver pack catalog parser.
    public sealed class DriverPackInfo
    {
        public Vendor Vendor;
        // The model name people know, e.g. "Latitude 7440".
        public string Model;
        // The vendor ids of the models the pack covers (Dell SystemSKU, HP platform id, Lenovo machine type).
        public List<string> SystemIds = new List<string>();
        // "Windows 11", "Windows 10", "WinPE".
        public string Os;
        // "x64", "arm64" or "x86".
        public string Arch;
        public string Version;
        public DateTime? ReleaseDate;
        public string Url;
        public string FileName;
        public long Size;
        // Upper case hex.
        public string Sha256;
        public string Md5;
        // Run first to unpack the download into %DIR%. Placeholders as in CatalogUpdate.InstallCommand.
        public string ExtractCommand;
        // "Win" for a pack for the full OS, "WinPE" for a pack for the setup environment.
        public string PackType;
    }
}
