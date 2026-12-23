namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Text;

    // The fixed words of the Central page.
    public static class CentralText
    {
        public const string What = "The central store is one place for your whole organization: a folder on a file share, or an Azure storage account. The PCs write their reports there and read approvals, holds and settings from it. Who may read and change what is decided by the share or by Azure, not by PatchVice.";
        public const string HowToEnter = "Enter a folder such as \\\\server\\PatchViceCentral, or the address of a storage account such as https://contosopatchvice.blob.core.windows.net. To make a new store, open the Setup tab first.";
        public const string SetByPolicy = "Set by your administrator";

        // The roles table of the architecture: role, reports, approvals and holds, settings.
        public static readonly string[][] Roles =
        {
            new string[] { "PatchVice Admins", "Read and remove", "Read and change", "Read and change" },
            new string[] { "PatchVice Operators", "Read", "Read and change", "Read" },
            new string[] { "PatchVice Readers", "Read", "Read", "Read" },
            new string[] { "The PCs", "Write their own report", "Read", "Read" }
        };

        // Where the store is, never with a query or a user name.
        public static string Where(string location)
        {
            switch (CentralLocation.KindOf(location))
            {
                case CentralLocationKind.Folder: return "Folder " + location.Trim();
                case CentralLocationKind.Azure: return "Azure storage account " + AzureAccountRules.Normalize(location);
                case CentralLocationKind.None: return "No central store is set.";
                default: return "The address of the central store cannot be used. Only a folder, or a storage account of the public Azure cloud (blob.core.windows.net), is supported for now.";
            }
        }

        // What to set on the PCs and on the administrators' PCs.
        public static string PolicyValues(bool azure, string name, string share)
        {
            StringBuilder b = new StringBuilder();
            if (azure)
            {
                string account = string.IsNullOrEmpty(name) ? "<account>" : name;
                string host = "https://" + account + ".blob.core.windows.net";
                b.AppendLine("On the PCs (the script prints the full addresses, with their keys):");
                b.AppendLine("StatusDrop = " + host + "/pv-status?<create and write key>");
                b.AppendLine("ApprovalFeed = " + host + "/pv-control/" + ApprovalFeed.FileName + "?<read key>");
                b.AppendLine("HoldFeed = " + host + "/pv-control/" + HoldFeed.FileName + "?<read key>");
                b.AppendLine("SettingsFeed = " + host + "/pv-config/" + CentralSettings.FileName + "?<read key>");
                b.AppendLine("RequireApproval = 1   (only for approve first)");
                b.AppendLine();
                b.AppendLine("On the administrators' PCs:");
                b.AppendLine("CentralStore = " + host);
                b.AppendLine("CentralClientId = <the client ID the script prints>");
                b.AppendLine("CentralTenant = <your tenant ID>");
            }
            else
            {
                string server = string.IsNullOrEmpty(name) ? "<server>" : name;
                string root = "\\\\" + server + "\\" + (string.IsNullOrEmpty(share) ? "PatchViceCentral" : share);
                b.AppendLine("On the PCs:");
                b.AppendLine("StatusDrop = " + root + "\\status");
                b.AppendLine("ApprovalFeed = " + root + "\\control");
                b.AppendLine("HoldFeed = " + root + "\\control");
                b.AppendLine("SettingsFeed = " + root + "\\config");
                b.AppendLine("RequireApproval = 1   (only for approve first)");
                b.AppendLine();
                b.AppendLine("On the administrators' PCs:");
                b.AppendLine("CentralStore = " + root);
            }
            return b.ToString();
        }
    }
}
