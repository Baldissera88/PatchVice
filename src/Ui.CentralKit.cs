namespace PatchVice
{
    using System;
    using System.Windows.Forms;

    // Opening the central store and signing in to it, for the Central and Fleet pages.
    internal static class CentralUi
    {
        // The store of the policy or the setting. Nothing is asked and nothing goes over the network here; a call to an Azure
        // store without a sign-in is refused by the store.
        public static ICentralStore OpenStore()
        {
            return CentralLocation.Open(CentralSettingsKeys.CurrentStore(), Token, null);
        }

        // Called on a worker thread: restores a saved sign-in when there is one.
        static string Token()
        {
            CentralAuth.Restore(null);
            return CentralAuth.Token();
        }

        // True when the person is signed in to the storage account afterwards.
        public static bool SignIn(IWin32Window owner, bool selectAccount)
        {
            return SignInDialog.Show(owner, selectAccount, delegate { return CentralAuth.NewAccount(null); }, delegate (Account a) { CentralAuth.Current = a; });
        }

        // One line of text, or null when cancelled.
        public static string AskText(IWin32Window owner, string title, string label, string value)
        {
            using (Form f = Dlg.Make(title))
            {
                FieldGrid g = new FieldGrid();
                TextBox box = g.Add(label, Ui.Text(value ?? ""));
                box.MaxLength = CentralSettings.MaxGroupNameLength;
                box.AccessibleName = label;
                Button ok = Ui.Primary("OK", delegate { f.DialogResult = DialogResult.OK; });
                Button cancel = Ui.Button("Cancel", delegate { f.DialogResult = DialogResult.Cancel; });
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                g.Full(Ui.Row(ok, cancel));
                Dlg.Fit(f, g, 380);
                return f.ShowDialog(owner) == DialogResult.OK ? box.Text.Trim() : null;
            }
        }
    }
}
