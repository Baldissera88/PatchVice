using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace PatchVice
{
    // The Entra sign-in of this run: who is signed in, and the ways to sign in and out.
    public static class SignInState
    {
        public static event EventHandler Changed;
        static int restoring;
        // Screenshots only: shows a made-up sign-in, so the page can be photographed without an account.
        static bool shotAccount;

        public static void UseShotAccount()
        {
            shotAccount = true;
            Raise();
        }

        public static void Raise()
        {
            EventHandler h = Changed;
            if (h != null) h(null, EventArgs.Empty);
        }

        public static bool SignedIn
        {
            get
            {
                if (shotAccount) return true;
                Account a = Account.Current;
                return a != null && a.SignedIn;
            }
        }

        public static string Describe()
        {
            if (shotAccount) return "Signed in as alex@example.onmicrosoft.com (example.onmicrosoft.com)";
            Account a = Account.Current;
            if (a == null || !a.SignedIn) return "Not signed in";
            string who = !string.IsNullOrEmpty(a.Upn) ? a.Upn : (a.DisplayName ?? "your account");
            string tenant = !string.IsNullOrEmpty(a.TenantId) ? a.TenantId : a.Tenant;
            return "Signed in as " + who + " (" + tenant + ")";
        }

        public static void SignOut()
        {
            Account a = Account.Current;
            try
            {
                if (a != null) a.SignOut();
                else
                {
                    AccountStore store = AccountStore.Default();
                    string t = store.LatestTenant();
                    if (t != null) store.Delete(t);
                }
            }
            catch (Exception) { }
            Account.Current = null;
            Raise();
        }

        // Signs in again from the saved sign-in, when Stay signed in is on. Quiet when there is none.
        public static void RestoreQuietly(Control ui)
        {
            if (SignInConfig.Disabled || SignedIn || !Settings.GetBool(PrefKeys.StaySignedIn, true)) return;
            if (Interlocked.Exchange(ref restoring, 1) == 1) return;
            Dlg.Work<Account>(ui, delegate
            {
                try
                {
                    Account a = SignInConfig.NewAccount();
                    return a.TryRestore() ? a : null;
                }
                finally
                {
                    // Dlg.Work drops its callbacks when the page has no window any more, so the flag is also cleared here
                    // and a later page can try again.
                    if (ui.IsDisposed || !ui.IsHandleCreated) Interlocked.Exchange(ref restoring, 0);
                }
            }, delegate (Account a)
            {
                restoring = 0;
                if (a != null && Account.Current == null)
                {
                    Account.Current = a;
                    Raise();
                }
            }, delegate { restoring = 0; });
        }

        // The sign-in page of Microsoft only: https and a Microsoft host.
        public static bool IsMicrosoftLink(string url)
        {
            Uri u;
            if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out u)) return false;
            if (u.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(u.UserInfo) || !u.IsDefaultPort) return false;
            string h = u.Host.ToLowerInvariant();
            return h == "microsoft.com" || h.EndsWith(".microsoft.com", StringComparison.Ordinal) || h == "microsoftonline.com" || h.EndsWith(".microsoftonline.com", StringComparison.Ordinal);
        }

        public static void OpenLink(string url)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(url);
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (Exception) { }
        }
    }

    // The window of one sign-in: through the browser, or with a code.
    public static class SignInDialog
    {
        static void Shrink(Form f, FieldGrid g)
        {
            g.Dock = DockStyle.Top;
            f.ClientSize = new Size(f.ClientSize.Width, g.GetPreferredSize(new Size(f.ClientSize.Width - Dpi.S(32), 0)).Height + Dpi.S(32));
        }

        // True when the person is signed in afterwards.
        public static bool Show(IWin32Window owner, bool selectAccount)
        {
            return Show(owner, selectAccount, null, null);
        }

        // 1.5 (D1): the same window for another sign-in. make gives a signed-out account and signedIn takes it
        // afterwards; both null is the Intune sign-in.
        public static bool Show(IWin32Window owner, bool selectAccount, Func<Account> make, Action<Account> signedIn)
        {
            if (SignInConfig.Disabled)
            {
                Ui.Notify(owner, "Signing in to Entra is turned off by your administrator.", AppInfo.Name);
                return false;
            }
            bool done = false;
            bool closed = false;
            string link = null;
            ManualResetEvent stop = new ManualResetEvent(false);
            using (Form f = Dlg.Make("Sign in to Microsoft Entra"))
            {
                FieldGrid g = new FieldGrid();
                Label status = new Label();
                status.AutoSize = true;
                status.MaximumSize = new Size(Dpi.S(440), 0);
                status.Margin = new Padding(0, 0, 0, 8);
                status.Text = "Waiting for the sign-in page of Microsoft in your browser. Finish signing in there and come back.";
                g.Full(status);
                Label code = new Label();
                code.Font = Fonts.MonoTitle;
                code.AutoSize = true;
                code.Text = "ABCD1234";
                g.Full(code);
                Button copy = Ui.Button("Copy", null);
                Button open = Ui.Button("Open the page", null);
                FlowLayoutPanel linkRow = Ui.Row(copy, open);
                g.Full(linkRow);
                Button other = Ui.Button("Use a code instead", null);
                Button again = Ui.Button("Try again", null);
                Button cancel = Ui.Button("Cancel", null);
                FlowLayoutPanel buttons = Ui.Row(again, other, cancel);
                g.Full(buttons);
                Dlg.Fit(f, g, 460);

                code.Visible = false;
                linkRow.Visible = false;
                again.Visible = false;
                Shrink(f, g);

                Action<Action> ui = delegate (Action a)
                {
                    try
                    {
                        if (!f.IsDisposed && f.IsHandleCreated)
                            f.BeginInvoke((MethodInvoker)delegate { if (!closed && !f.IsDisposed) { a(); Shrink(f, g); } });
                    }
                    catch (Exception) { }
                };

                Action<bool> start = null;
                start = delegate (bool useCode)
                {
                    stop.Set();
                    ManualResetEvent mine = new ManualResetEvent(false);
                    stop = mine;
                    code.Visible = false;
                    linkRow.Visible = false;
                    again.Visible = false;
                    other.Visible = !useCode;
                    other.Enabled = true;
                    status.Text = useCode ? "Asking Microsoft for a code..." : "Opening the sign-in page of Microsoft in your browser...";
                    Thread t = new Thread(delegate ()
                    {
                        Account acc = make == null ? SignInConfig.NewAccount() : make(); // 1.5 (D1)
                        try
                        {
                            bool needCode = useCode;
                            if (!needCode)
                            {
                                BrowserSession s = null;
                                try
                                {
                                    Account old = make == null ? Account.Current : CentralAuth.Current; // 1.5 (D1)
                                    s = acc.StartBrowser(old != null && !selectAccount ? old.Upn : null, selectAccount);
                                }
                                catch (SignInFallbackException ex)
                                {
                                    string why = ex.Message;
                                    ui(delegate { status.Text = why + " Using a code instead."; });
                                    needCode = true;
                                }
                                if (s != null)
                                {
                                    if (!BrowserAuth.IsLoginLink(s.Url))
                                    {
                                        s.Dispose();
                                        throw new GraphException("The sign-in address was not the Microsoft sign-in page, so it was not opened.");
                                    }
                                    string url = s.Url;
                                    ui(delegate
                                    {
                                        link = url;
                                        status.Text = "Finish signing in in your browser, then come back here. This window closes by itself.";
                                        linkRow.Visible = true;
                                        copy.Text = "Copy the link";
                                        open.Text = "Open the page again";
                                        SignInState.OpenLink(url);
                                    });
                                    acc.WaitBrowser(s, mine, 300);
                                }
                            }
                            if (needCode)
                            {
                                DeviceCode d = acc.Start();
                                string verify = SignInState.IsMicrosoftLink(d.VerificationUri) ? d.VerificationUri : "https://microsoft.com/devicelogin";
                                ui(delegate
                                {
                                    link = d.UserCode;
                                    status.Text = "Open " + verify + " on any device, enter this code and sign in.";
                                    code.Text = d.UserCode;
                                    code.Visible = true;
                                    linkRow.Visible = true;
                                    copy.Text = "Copy the code";
                                    open.Text = "Open the page";
                                    other.Visible = false;
                                    open.Tag = verify;
                                });
                                acc.Wait(d, mine);
                            }
                            bool viaCode = needCode;
                            ui(delegate
                            {
                                if (make == null) Account.Current = acc; // 1.5 (D1)
                                acc.SetStaySignedIn(Settings.GetBool(PrefKeys.StaySignedIn, true));
                                Usage.Count(viaCode ? UsageCounters.SignInFallback : UsageCounters.SignIn);
                                done = true;
                                if (make == null) SignInState.Raise();
                                else if (signedIn != null) signedIn(acc);
                                f.DialogResult = DialogResult.OK;
                            });
                        }
                        catch (OperationCanceledException) { }
                        catch (Exception ex)
                        {
                            string text = make == null ? Dlg.Plain(ex) : CentralAuth.ErrorText(ex); // 1.5 (D1)
                            ui(delegate
                            {
                                status.Text = text;
                                code.Visible = false;
                                linkRow.Visible = false;
                                again.Visible = true;
                                other.Visible = !useCode;
                            });
                        }
                    });
                    t.IsBackground = true;
                    t.Start();
                };

                copy.Click += delegate
                {
                    try { if (link != null) Clipboard.SetText(link); }
                    catch (Exception) { }
                };
                open.Click += delegate
                {
                    string url = open.Tag as string ?? link;
                    if (url != null && (BrowserAuth.IsLoginLink(url) || SignInState.IsMicrosoftLink(url))) SignInState.OpenLink(url);
                };
                other.Click += delegate { start(true); };
                again.Click += delegate { start(SignInConfig.CurrentMethod() == SignInMethods.DeviceCode); };
                cancel.Click += delegate { f.DialogResult = DialogResult.Cancel; };
                f.CancelButton = cancel;
                f.FormClosing += delegate { closed = true; stop.Set(); };
                f.Shown += delegate { start(SignInConfig.CurrentMethod() == SignInMethods.DeviceCode); };
                f.ShowDialog(owner);
            }
            return done;
        }
    }

    // "Signed in as ..." with the buttons to sign in and out. Used on the Publish page and in Settings.
    public sealed class SignInStrip : FlowLayoutPanel
    {
        readonly Label text = new Label();
        readonly Button signIn;
        readonly Button switchAccount;
        readonly Button signOut;
        readonly EventHandler changed;

        public SignInStrip()
        {
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            WrapContents = false;
            Margin = new Padding(0);
            text.AutoSize = true;
            text.Anchor = AnchorStyles.Left;
            text.Margin = new Padding(0, 6, 14, 4);
            signIn = Ui.Button("Sign in", delegate { SignInDialog.Show(FindForm(), false); });
            switchAccount = Ui.Button("Switch account", delegate { SignInDialog.Show(FindForm(), true); });
            signOut = Ui.Button("Sign out", delegate { SignInState.SignOut(); });
            foreach (Control c in new Control[] { text, signIn, switchAccount, signOut })
            {
                if (c != text) c.Margin = new Padding(0, 2, 8, 2);
                Controls.Add(c);
            }
            changed = delegate { if (IsHandleCreated) BeginInvoke((MethodInvoker)Update_); else Update_(); };
            SignInState.Changed += changed;
            Update_();
        }

        void Update_()
        {
            if (IsDisposed) return;
            bool disabled = SignInConfig.Disabled;
            bool on = SignInState.SignedIn;
            text.Text = disabled ? "Signing in is turned off by your administrator." : SignInState.Describe();
            signIn.Visible = !on;
            signIn.Enabled = !disabled;
            switchAccount.Visible = on;
            signOut.Visible = on;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) SignInState.Changed -= changed;
            base.Dispose(disposing);
        }
    }

    // The sign-in block of the Settings page.
    public sealed class SignInSettings : ISettingsSection
    {
        public string Id { get { return "signin"; } }
        public string Title { get { return "Sign in to Intune"; } }
        public string Summary { get { return "How PatchVice signs in to Microsoft Entra to publish apps."; } }
        public string Keywords { get { return "intune entra azure sign in login microsoft graph tenant client id device code browser group publish account"; } }

        public Control Create(IAppHost host)
        {
            FieldGrid g = new FieldGrid();
            g.Dock = DockStyle.Top;
            if (SignInConfig.Disabled)
            {
                g.Full(new SettingRow(Glyph.Shield, "Managed by your organization", "Publish to Intune is turned off (DisableGraphSignIn).", null));
                return g;
            }
            g.Full(new SignInStrip());

            Segmented method = new Segmented("Browser", "Device code");
            method.Selected = SignInConfig.CurrentMethod() == SignInMethods.DeviceCode ? 1 : 0;
            method.Changed += delegate { Settings.Set(PrefKeys.SignInMethod, method.Selected == 1 ? SignInMethods.DeviceCode : SignInMethods.Browser); };
            g.Add("Method", Ui.Row(method));
            g.Note("Browser opens the Microsoft sign-in page on this PC. Device code shows a code to type on any device, for a PC without a browser or a proxy that blocks local sign-in.");

            FluentToggle stay = new FluentToggle();
            stay.SetSilently(Settings.GetBool(PrefKeys.StaySignedIn, true));
            stay.Changed += delegate
            {
                Settings.SetBool(PrefKeys.StaySignedIn, stay.On);
                Account a = Account.Current;
                if (a != null && a.SignedIn) a.SetStaySignedIn(stay.On);
            };
            g.Add("Stay signed in", Ui.Row(stay));
            g.Note("Keeps the sign-in on this PC for the next start, protected for your Windows account. Turn it off on a shared PC.");

            FluentToggle groups = new FluentToggle();
            groups.SetSilently(Settings.GetBool(PrefKeys.LookUpGroups, false));
            groups.Changed += delegate { Settings.SetBool(PrefKeys.LookUpGroups, groups.On); };
            g.Add("Look up groups", Ui.Row(groups));
            g.Note("Lets you search Entra groups by name when you assign an app. It asks for one more permission, so sign in again after you change it. Off: you paste the group ID.");

            TextBox client = g.Add("Client ID", Ui.Text(Settings.Get(PrefKeys.GraphClientId) ?? ""));
            TextBox tenant = g.Add("Tenant", Ui.Text(Settings.Get(PrefKeys.GraphTenant) ?? ""));
            bool policyClient = Policy.Has(PolicyNames.GraphClientId);
            bool policyTenant = Policy.Has(PolicyNames.GraphTenant);
            if (policyClient) { client.Text = SignInConfig.CurrentClientId(); client.Enabled = false; }
            if (policyTenant) { tenant.Text = SignInConfig.CurrentTenant(); tenant.Enabled = false; }
            client.Leave += delegate
            {
                string v = client.Text.Trim();
                if (v.Length == 0) Settings.Remove(PrefKeys.GraphClientId);
                else if (Guids.IsGuid(v)) Settings.Set(PrefKeys.GraphClientId, Guids.Clean(v));
                else { Ui.Notify(client.FindForm(), "The client ID has to be a GUID, like 1b2c3d4e-0000-4000-8000-0123456789ab. The old value was kept.", AppInfo.Name); client.Text = Settings.Get(PrefKeys.GraphClientId) ?? ""; }
            };
            tenant.Leave += delegate
            {
                string v = tenant.Text.Trim();
                if (v.Length == 0) Settings.Remove(PrefKeys.GraphTenant);
                else if (SignInConfig.NormalizeTenant(v) != "organizations") Settings.Set(PrefKeys.GraphTenant, SignInConfig.NormalizeTenant(v));
                else { Ui.Notify(tenant.FindForm(), "Enter a tenant ID or a domain like example.onmicrosoft.com. The old value was kept.", AppInfo.Name); tenant.Text = Settings.Get(PrefKeys.GraphTenant) ?? ""; }
            };
            if (policyClient || policyTenant) g.Note("A value that is shown but not editable is set by your administrator.");
            g.Note("Leave the client ID empty to use the Microsoft Graph Command Line Tools app, and the tenant empty to sign in to any work account. " +
                "To use your own app registration: a public client with the redirect address http://localhost, public client flows turned on for device code, and the delegated permission DeviceManagementApps.ReadWrite.All" +
                " (and GroupMember.Read.All for Look up groups) with admin consent.");
            return g;
        }
    }
}
