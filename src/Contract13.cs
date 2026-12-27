namespace PatchVice
{
    using System;
    using System.Collections.Generic;

    // The shared model of PatchVice 1.3 (docs/dev/ARCHITECTURE-1.3.md, with "Decisions from the review"). C# 5, .NET 4.5.

    // ---------- Advisories ----------

    public enum AdvisoryConfidence
    {
        // The vendor's package text mentions the CVE; PatchVice says "mentions", not "fixes".
        Mentions,
        // A machine-readable advisory (Intel CSAF) names the fixed version.
        Fixes
    }

    public sealed class Advisory
    {
        // CVE-2026-1234, INTEL-SA-01234, DSA-2026-123, HPSBHF03950, LEN-123456.
        public string Id;
        public Vendor Vendor;
        public string Title;
        public List<string> Cves = new List<string>();
        // 0 when not known.
        public double Cvss;
        public Severity Severity;
        public bool KnownExploited;
        public string Url;
        public DateTime? Published;
        public AdvisoryConfidence Confidence;
    }

    // Advisories per update (key SmartKeys.Of(update)), next to a scan result; the findings themselves keep their meaning.
    public sealed class AdvisoryMap
    {
        public Dictionary<string, List<Advisory>> ByUpdate = new Dictionary<string, List<Advisory>>(StringComparer.OrdinalIgnoreCase);
        public DateTime BuiltAt = DateTime.Now;
        public List<string> Warnings = new List<string>();

        public List<Advisory> For(CatalogUpdate u)
        {
            List<Advisory> l;
            return u != null && ByUpdate.TryGetValue(SmartKeys.Of(u), out l) ? l : new List<Advisory>();
        }
    }

    // ---------- BIOS settings ----------

    public enum BiosSettingStatus { Ok, Differs, NeedsPassword, NotSupported, ReadOnly, Refused, Unknown }

    public sealed class BiosSettingState
    {
        // The normalized name: SecureBoot, Tpm, TpmActivation, Virtualization, VtD, KernelDmaProtection, BootFromUsb,
        // BootFromNetwork, WakeOnLan, ThunderboltSecurity, AdminPasswordSet, BootOrder.
        public string Name;
        // The vendor's own setting name and value.
        public string VendorName;
        public string Current;
        public List<string> Allowed = new List<string>();
        // Normalized current value: "On", "Off" or the vendor value.
        public string CurrentNormalized;
        // From policy; null when not configured.
        public string Desired;
        public BiosSettingStatus Status;
        // Plain words: "Secure Boot is off; your administrator wants it on."
        public string Text;
        // Changing it can raise a physical-presence prompt at the next boot (TPM, Secure Boot on some models).
        public bool NeedsPresence;
    }

    // ---------- Rollback ----------

    // The driver a device had before PatchVice installed a newer one.
    public sealed class RollbackRecord
    {
        public string DeviceInstanceId;
        public string MatchingDeviceId;
        // oemNN.inf at the time (numbers get reused) and its driver store folder + original INF name, which identify it.
        public string PublishedInf;
        public string StoreFolder;
        public string OriginalInf;
        public string Version;
        public DateTime? Date;
        public string Provider;
        // A copy made with pnputil /export-driver, when there was room.
        public string BackupFolder;
    }
}
