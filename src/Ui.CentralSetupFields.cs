namespace PatchVice
{
    using System;
    using System.Windows.Forms;

    // 1.6 (W): the boxes for a store that is to be set up, used by the Setup tab and by the guided set-up.
    internal sealed class CentralSetupFields
    {
        public readonly FieldGrid Azure = Parts.Grid(), Share = Parts.Grid();
        readonly TextBox account, resourceGroup, region, keysEnd, tenantId, subscription, server, sharePath, shareName;
        // A name that shows up in the policy values has changed.
        public event Action NameChanged;

        public CentralSetupFields(CentralSetupInput v)
        {
            account = Box(Azure, "Storage account", "Storage account", v.Account);
            resourceGroup = Box(Azure, "Resource group", "Resource group", v.ResourceGroup);
            region = Box(Azure, "Azure region", "Azure region", v.Region);
            keysEnd = Box(Azure, "Keys of the PCs end", "End date of the keys of the PCs, as year-month-day", v.KeysEnd);
            tenantId = Box(Azure, "Tenant ID (optional)", "Tenant ID", v.TenantId);
            subscription = Box(Azure, "Subscription ID (optional)", "Subscription ID", v.SubscriptionId);
            server = Box(Share, "Server name", "Server name", v.Server);
            sharePath = Box(Share, "Folder on the server", "Folder on the server", v.SharePath);
            shareName = Box(Share, "Share name", "Share name", v.ShareName);
            foreach (TextBox t in new TextBox[] { account, server, shareName })
                t.TextChanged += delegate { if (NameChanged != null) NameChanged(); };
        }

        static TextBox Box(FieldGrid g, string label, string accessibleName, string value)
        {
            TextBox t = g.Add(label, Ui.Text(value));
            t.AccessibleName = accessibleName;
            t.Width = Dpi.S(360);
            t.MaxLength = 260;
            return t;
        }

        public void Show(bool azure)
        {
            Azure.Visible = azure;
            Share.Visible = !azure;
        }

        // What is in the boxes now.
        public CentralSetupInput Input(bool azure)
        {
            CentralSetupInput v = new CentralSetupInput();
            v.Azure = azure;
            v.Account = account.Text.Trim();
            v.ResourceGroup = resourceGroup.Text.Trim();
            v.Region = region.Text.Trim();
            v.KeysEnd = keysEnd.Text.Trim();
            v.TenantId = tenantId.Text.Trim();
            v.SubscriptionId = subscription.Text.Trim();
            v.Server = server.Text.Trim();
            v.SharePath = sharePath.Text.Trim();
            v.ShareName = shareName.Text.Trim();
            return v;
        }

        // Asks where to save and writes the script. Null when cancelled.
        public static string AskAndSave(IWin32Window owner, string fileName, string script)
        {
            string path;
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Filter = "PowerShell script (*.ps1)|*.ps1|All files (*.*)|*.*";
                d.FileName = fileName;
                d.OverwritePrompt = true;
                path = d.ShowDialog(owner) == DialogResult.OK ? d.FileName : null;
            }
            if (path != null) CentralGuide.WriteScript(path, script);
            return path;
        }
    }
}
