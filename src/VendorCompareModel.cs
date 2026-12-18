namespace PatchVice
{
    using System;
    using System.Collections.Generic;

    // 1.4: PatchVice against the vendor tools. The types of the Compare page, /compare and the Switch part.

    // One update that a vendor tool lists. Everything in it comes from a report file: it is data, never a command.
    public sealed class VendorItem
    {
        public string Id;
        public string Title;
        public string Version;
        public string Installed;
        public string Category;
        public string Type;
        public string Urgency;
        public DateTime? Date;
        public UpdateKind Kind = UpdateKind.Other;
    }

    // What one vendor tool said. Items is what it would install. HistoryOnly: the tool can not list that (Lenovo System Update and
    // Commercial Vantage have no list mode), so Items holds what it installed earlier, as information.
    public sealed class VendorReport
    {
        public Vendor Vendor;
        // A source id of SmartConflicts (DellCommandUpdate, HpImageAssistant, LenovoThinInstaller, LenovoSystemUpdate, LenovoVantage).
        public string ToolId;
        public string ToolName;
        public List<VendorItem> Items = new List<VendorItem>();
        public bool HistoryOnly;
        public bool Ran;
        public string Error;
        public List<string> Notes = new List<string>();
        public DateTime At = DateTime.Now;
        public string ReportFolder;
    }

    // One vendor tool on this PC: found or not, and what can be done with it.
    public sealed class VendorToolStatus
    {
        public string Id;
        public string Name;
        public Vendor Vendor;
        public bool Installed;
        public string Version;
        // The command line program that lists updates (dcu-cli.exe, HPImageAssistant.exe, ThinInstaller.exe), or null.
        public string CliPath;
        // The tool has a list mode that /compare /run can use.
        public bool CanList;
        public bool Scheduled;
        public string Evidence;
        public string Note;
    }

    public enum CompareStatus { Both, OnlyPatchVice, OnlyVendor, DifferentVersion }

    public sealed class CompareRow
    {
        public CompareStatus Status;
        public string Title;
        public string Kind;
        public string PatchViceId, VendorId;
        public string PatchViceVersion, VendorVersion;
        public string Installed;
        // Plain words: why the two lists differ here (empty for Both).
        public string Reason;
    }

    public sealed class CompareResult
    {
        public Vendor Vendor;
        public string ToolName;
        public List<CompareRow> Rows = new List<CompareRow>();
        public int PatchViceCount, VendorCount;
        public int Both, OnlyPatchVice, OnlyVendor, Different;
        public bool HistoryOnly;
        public string Summary;
        public List<string> Notes = new List<string>();
        public DateTime At = DateTime.Now;

        public int Count(CompareStatus s)
        {
            switch (s)
            {
                case CompareStatus.Both: return Both;
                case CompareStatus.OnlyPatchVice: return OnlyPatchVice;
                case CompareStatus.OnlyVendor: return OnlyVendor;
                default: return Different;
            }
        }
    }

    // What the engine needs to know besides the two lists: the policy that hides updates from PatchVice.
    public sealed class CompareContext
    {
        public Vendor Vendor;
        public string ToolName;
        // Whether PatchVice may offer a kind (AllowedKinds, DisableBiosUpdates). Null: all.
        public Func<UpdateKind, bool> AllowsKind;
        // Smart holds: vendor ids or words in titles.
        public List<string> Holds = new List<string>();
        public DateTime Now = DateTime.Now;
    }
}
