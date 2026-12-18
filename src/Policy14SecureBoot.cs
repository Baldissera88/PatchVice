namespace PatchVice
{
    using System;

    // The policies of the Secure Boot certificates (PatchVice 1.4).
    //   HKLM\SOFTWARE\Policies\PatchVice          SecureBootCertCheck   DWORD, default 1: read and show the state of the 2023 certificates
    //   HKLM\SOFTWARE\Policies\PatchVice\Smart    SecureBootCertUpdate  DWORD, default 0: Smart updates may start the Windows update of the
    //                                             certificates (AvailableUpdates = 0x5944), only before a restart it makes anyway
    public static partial class Policy
    {
        public const string SecureBootCertCheckName = "SecureBootCertCheck";
        public const string SecureBootCertUpdateName = "SecureBootCertUpdate";

        // Show the state of the Secure Boot certificates (Home, BIOS settings, /secureboot, PV1 sbc=). Reading only. Default on.
        public static bool SecureBootCertCheck { get { return FlagOn(Read(SecureBootCertCheckName), true); } }

        // Smart updates may start the certificate update on a PC where nothing is set yet. Default off.
        public static bool SecureBootCertUpdate { get { return FlagOn(SmartValue(SecureBootCertUpdateName), false); } }
    }
}
