using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;

namespace PatchVice
{
    // Windows and helpers that the Packages page and the sign-in use: themed dialogs, the rule editor, the pickers and the progress view.
    public static class Dlg
    {
        public static Theme Cur
        {
            get { return UiStyle.Current ?? Theme.Chosen(); }
        }

        // An empty window with the colours of the theme.
        public static Form Make(string title)
        {
            Theme t = Cur;
            Form f = new Form();
            f.Text = title;
            f.Font = Fonts.Ui;
            f.FormBorderStyle = FormBorderStyle.FixedDialog;
            f.MinimizeBox = false;
            f.MaximizeBox = false;
            f.ShowInTaskbar = false;
            f.StartPosition = FormStartPosition.CenterParent;
            f.Padding = new Padding(Dpi.S(16));
            f.BackColor = t.Bg;
            f.ForeColor = t.Text;
            return f;
        }

        // Puts the grid in the window, styles it and sizes the window to it.
        public static void Fit(Form f, FieldGrid g, int minWidth)
        {
            Theme t = Cur;
            g.MinimumSize = new Size(Dpi.S(minWidth), 0);
            f.Controls.Add(g);
            UiStyle.Apply(f, t);
            Size want = g.GetPreferredSize(new Size(Dpi.S(minWidth), 0));
            g.Dock = DockStyle.Fill;
            f.ClientSize = new Size(Math.Max(Dpi.S(minWidth), want.Width) + Dpi.S(32), want.Height + Dpi.S(32));
            f.HandleCreated += delegate { NativeMethods.StyleWindow(f.Handle, t); };
        }

        // Styles a window whose controls are placed by hand.
        public static void Finish(Form f)
        {
            Theme t = Cur;
            UiStyle.Apply(f, t);
            f.HandleCreated += delegate { NativeMethods.StyleWindow(f.Handle, t); };
        }

        // A question with buttons. Returns the index of the button that was chosen, or -1 when the window was closed.
        // The first button is the main one.
        public static int Choose(IWin32Window owner, string title, string text, params string[] buttons)
        {
            using (Form f = Make(title))
            {
                FieldGrid g = new FieldGrid();
                Label l = new Label();
                l.Text = text;
                l.AutoSize = true;
                l.MaximumSize = new Size(Dpi.S(480), 0);
                l.Margin = new Padding(0, 0, 0, 12);
                g.Full(l);
                int picked = -1;
                List<Control> row = new List<Control>();
                for (int i = 0; i < buttons.Length; i++)
                {
                    int index = i;
                    EventHandler click = delegate { picked = index; f.DialogResult = DialogResult.OK; };
                    Button b = i == 0 ? Ui.Primary(buttons[i], click) : Ui.Button(buttons[i], click);
                    row.Add(b);
                    if (i == 0) f.AcceptButton = b;
                }
                g.Full(Ui.Row(row.ToArray()));
                Fit(f, g, 380);
                f.ShowDialog(owner);
                return picked;
            }
        }

        // Runs work on a pool thread and calls done or fail on the UI thread of ui.
        public static void Work<T>(Control ui, Func<T> work, Action<T> done, Action<Exception> fail)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                T result = default(T);
                Exception error = null;
                try { result = work(); }
                catch (Exception ex) { error = ex; }
                try
                {
                    if (ui.IsDisposed || !ui.IsHandleCreated) return;
                    ui.BeginInvoke((MethodInvoker)delegate
                    {
                        if (ui.IsDisposed) return;
                        if (error != null) { if (fail != null) fail(error); }
                        else if (done != null) done(result);
                    });
                }
                catch (Exception) { }
            });
        }

        public static string Plain(Exception ex)
        {
            return GraphErrors.Sentence(ex);
        }
    }

    // The words for the enums, and one line for a rule.
    public static class Labels
    {
        public static readonly string[] Ops = { "Equals", "Not equal to", "Greater than", "Greater than or equal to", "Less than", "Less than or equal to" };
        public static readonly string[] FileChecks = { "File or folder exists", "File or folder does not exist", "Version", "Size in MB", "Date modified", "Date created" };
        public static readonly string[] RegistryChecks = { "Key or value exists", "Key or value does not exist", "String comparison", "Integer comparison", "Version comparison" };
        public static readonly string[] Outputs = { "String", "Date and time", "Integer", "Floating point", "Version", "Boolean" };
        public static readonly string[] ReturnKinds = { "Success", "Soft reboot", "Hard reboot", "Retry", "Failed" };
        public static readonly string[] Intents = { "Required", "Available", "Uninstall" };
        public static readonly string[] Notifications = { "Show all", "Show only reboot", "Hide all" };
        public static readonly string[] NotificationValues = { "showAll", "showReboot", "hideAll" };

        // The operator at 0..5 in Ops as a CompareOp, and back.
        public static CompareOp OpAt(int i) { return (CompareOp)(i + 1); }
        public static int OpIndex(CompareOp op) { return op == CompareOp.NotConfigured ? 0 : (int)op - 1; }

        public static string Op(CompareOp op)
        {
            return op == CompareOp.NotConfigured ? "" : Ops[OpIndex(op)].ToLowerInvariant();
        }

        public static string Rule(AppRule r)
        {
            string t;
            switch (r.Kind)
            {
                case RuleKind.MsiProductCode:
                    t = "MSI product code " + r.ProductCode;
                    if (r.Op != CompareOp.NotConfigured) t += ", version " + Op(r.Op) + " " + r.Value;
                    return t;
                case RuleKind.File:
                    t = "File: " + (r.Path ?? "").TrimEnd('\\') + "\\" + r.FileOrFolder + ", " + FileChecks[(int)r.FileCheck].ToLowerInvariant();
                    if (r.FileCheck != FileCheck.Exists && r.FileCheck != FileCheck.DoesNotExist) t += " " + Op(r.Op) + " " + r.Value;
                    return t;
                case RuleKind.Registry:
                    t = "Registry: " + r.KeyPath + (string.IsNullOrEmpty(r.ValueName) ? "" : "\\" + r.ValueName) + ", " + RegistryChecks[(int)r.RegistryCheck].ToLowerInvariant();
                    if (r.RegistryCheck != RegistryCheck.Exists && r.RegistryCheck != RegistryCheck.DoesNotExist) t += " " + Op(r.Op) + " " + r.Value;
                    return t;
            }
            string name = !string.IsNullOrWhiteSpace(r.DisplayName) ? r.DisplayName : FirstLine(r.ScriptText);
            t = "Script: " + name;
            if (r.Output != ScriptOutput.None) t += ", " + Outputs[(int)r.Output - 1].ToLowerInvariant() + " " + Op(r.Op) + " " + r.Value;
            return t;
        }

        static string FirstLine(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "(empty)";
            foreach (string line in s.Replace("\r", "").Split('\n'))
                if (line.Trim().Length > 0) return line.Trim().Length > 60 ? line.Trim().Substring(0, 57) + "..." : line.Trim();
            return "(empty)";
        }

        public static string Assignment(AppAssignment a)
        {
            string who = a.Target == AssignmentTarget.AllDevices ? "All devices" : a.Target == AssignmentTarget.AllUsers ? "All users" : (string.IsNullOrEmpty(a.GroupName) ? a.GroupId : a.GroupName);
            return who;
        }
    }

    // Adds and edits one detection or requirement rule.
    public static class RuleEditorForm
    {
        // The changed clone of rule, or null when cancelled.
        public static AppRule Edit(IWin32Window owner, AppRule rule, bool requirement)
        {
            AppRule r = rule.Clone();
            using (Form f = Dlg.Make((requirement ? "Requirement rule: " : "Detection rule: ") + KindName(r.Kind)))
            {
                FieldGrid g = new FieldGrid();
                TextBox code = null, path = null, file = null, key = null, valueName = null, script = null, value = null, scriptName = null;
                ComboBox check = null, op = null, output = null;
                CheckBox c32 = null, as32 = null, sig = null, asUser = null;

                switch (r.Kind)
                {
                    case RuleKind.MsiProductCode:
                        code = g.Add("Product code", Ui.Text(r.ProductCode));
                        g.Note("The MSI product code in braces, like {6F1C0A52-3B17-4B52-9E0A-5C1B7B8D2A10}. Intune looks for the app with this code.");
                        op = g.Add("Product version", Ui.Combo(AnyAnd(Labels.Ops)));
                        op.SelectedIndex = r.Op == CompareOp.NotConfigured ? 0 : Labels.OpIndex(r.Op) + 1;
                        value = g.Add("Version", Ui.Text(r.Value));
                        op.SelectedIndexChanged += delegate { value.Enabled = op.SelectedIndex > 0; };
                        value.Enabled = op.SelectedIndex > 0;
                        break;
                    case RuleKind.File:
                        path = g.Add("Folder", Ui.Text(r.Path));
                        file = g.Add("File or folder name", Ui.Text(r.FileOrFolder));
                        check = g.Add("Detection method", Ui.Combo(Labels.FileChecks));
                        check.SelectedIndex = (int)r.FileCheck;
                        op = g.Add("Operator", Ui.Combo(Labels.Ops));
                        op.SelectedIndex = Math.Max(0, Labels.OpIndex(r.Op));
                        value = g.Add("Value", Ui.Text(r.Value));
                        c32 = g.Add(null, Ui.Check("Check the 32-bit folders on 64-bit PCs", r.Check32On64));
                        g.Note("Use Windows folders like C:\\Program Files\\Example Notes or %ProgramFiles%\\Example Notes. A date is written like 2026-01-31T00:00:00Z.");
                        check.SelectedIndexChanged += delegate { SetCompare(check.SelectedIndex > 1, op, value); };
                        SetCompare(check.SelectedIndex > 1, op, value);
                        break;
                    case RuleKind.Registry:
                        key = g.Add("Key path", Ui.Text(r.KeyPath));
                        valueName = g.Add("Value name", Ui.Text(r.ValueName));
                        check = g.Add("Detection method", Ui.Combo(Labels.RegistryChecks));
                        check.SelectedIndex = (int)r.RegistryCheck;
                        op = g.Add("Operator", Ui.Combo(Labels.Ops));
                        op.SelectedIndex = Math.Max(0, Labels.OpIndex(r.Op));
                        value = g.Add("Value", Ui.Text(r.Value));
                        c32 = g.Add(null, Ui.Check("Check the 32-bit registry on 64-bit PCs", r.Check32On64));
                        g.Note("The key starts with a hive name, like HKEY_LOCAL_MACHINE\\SOFTWARE\\Example Software\\Example Notes.");
                        check.SelectedIndexChanged += delegate { SetCompare(check.SelectedIndex > 1, op, value); };
                        SetCompare(check.SelectedIndex > 1, op, value);
                        break;
                    default:
                        if (requirement) scriptName = g.Add("Script name", Ui.Text(r.DisplayName));
                        script = g.Add("Script", Ui.Text(r.ScriptText));
                        script.Multiline = true;
                        script.AcceptsReturn = true;
                        script.AcceptsTab = true;
                        script.WordWrap = false;
                        script.ScrollBars = ScrollBars.Both;
                        script.Font = Fonts.Mono;
                        script.Height = Dpi.S(180);
                        script.Text = (r.ScriptText ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n");
                        if (requirement)
                        {
                            output = g.Add("Output data type", Ui.Combo(Labels.Outputs));
                            output.SelectedIndex = r.Output == ScriptOutput.None ? 0 : (int)r.Output - 1;
                            op = g.Add("Operator", Ui.Combo(Labels.Ops));
                            op.SelectedIndex = Math.Max(0, Labels.OpIndex(r.Op));
                            value = g.Add("Value", Ui.Text(r.Value));
                            asUser = g.Add(null, Ui.Check("Run the script as the signed-in user", r.RunAsUser));
                        }
                        else g.Note("The app counts as detected when the script ends with exit code 0 and writes something to the output.");
                        as32 = g.Add(null, Ui.Check("Run the script in 32-bit PowerShell", r.RunAs32Bit));
                        sig = g.Add(null, Ui.Check("Check the script signature", r.EnforceSignatureCheck));
                        break;
                }

                Button ok = Ui.Primary("OK", null);
                Button cancel = Ui.Button("Cancel", null);
                cancel.DialogResult = DialogResult.Cancel;
                ok.Click += delegate
                {
                    AppRule n = r.Clone();
                    switch (r.Kind)
                    {
                        case RuleKind.MsiProductCode:
                            n.ProductCode = code.Text.Trim();
                            n.Op = op.SelectedIndex == 0 ? CompareOp.NotConfigured : Labels.OpAt(op.SelectedIndex - 1);
                            n.Value = n.Op == CompareOp.NotConfigured ? null : value.Text.Trim();
                            break;
                        case RuleKind.File:
                            n.Path = path.Text.Trim();
                            n.FileOrFolder = file.Text.Trim();
                            n.FileCheck = (FileCheck)check.SelectedIndex;
                            bool fc = check.SelectedIndex > 1;
                            n.Op = fc ? Labels.OpAt(op.SelectedIndex) : CompareOp.NotConfigured;
                            n.Value = fc ? value.Text.Trim() : null;
                            n.Check32On64 = c32.Checked;
                            break;
                        case RuleKind.Registry:
                            n.KeyPath = key.Text.Trim();
                            n.ValueName = valueName.Text.Trim();
                            n.RegistryCheck = (RegistryCheck)check.SelectedIndex;
                            bool rc = check.SelectedIndex > 1;
                            n.Op = rc ? Labels.OpAt(op.SelectedIndex) : CompareOp.NotConfigured;
                            n.Value = rc ? value.Text.Trim() : null;
                            n.Check32On64 = c32.Checked;
                            break;
                        default:
                            n.ScriptText = script.Text.Replace("\r\n", "\n");
                            n.RunAs32Bit = as32.Checked;
                            n.EnforceSignatureCheck = sig.Checked;
                            if (requirement)
                            {
                                n.DisplayName = scriptName.Text.Trim();
                                n.Output = (ScriptOutput)(output.SelectedIndex + 1);
                                n.Op = Labels.OpAt(op.SelectedIndex);
                                n.Value = value.Text.Trim();
                                n.RunAsUser = asUser.Checked;
                            }
                            break;
                    }
                    string problem = ProblemOf(n, requirement);
                    if (problem != null) { Ui.Notify(f, problem, AppInfo.Name); return; }
                    r = n;
                    f.DialogResult = DialogResult.OK;
                };
                f.AcceptButton = r.Kind == RuleKind.Script ? null : ok;
                f.CancelButton = cancel;
                g.Full(Ui.Row(ok, cancel));
                Dlg.Fit(f, g, r.Kind == RuleKind.Script ? 620 : 520);
                return f.ShowDialog(owner) == DialogResult.OK ? r : null;
            }
        }

        static string[] AnyAnd(string[] ops)
        {
            string[] a = new string[ops.Length + 1];
            a[0] = "Any version";
            Array.Copy(ops, 0, a, 1, ops.Length);
            return a;
        }

        static void SetCompare(bool on, ComboBox op, TextBox value)
        {
            op.Enabled = on;
            value.Enabled = on;
        }

        static string KindName(RuleKind k)
        {
            switch (k)
            {
                case RuleKind.MsiProductCode: return "MSI product code";
                case RuleKind.File: return "file";
                case RuleKind.Registry: return "registry";
            }
            return "script";
        }

        // The first problem that IntuneAppJson finds in the rule, or null.
        public static string ProblemOf(AppRule rule, bool requirement)
        {
            AppPackage p = new AppPackage();
            if (requirement) p.Requirements.Add(rule); else p.Detection.Add(rule);
            string prefix = requirement ? "Requirement rule 1: " : "Detection rule 1: ";
            foreach (string s in IntuneAppJson.Problems(p, null))
                if (s.StartsWith(prefix, StringComparison.Ordinal)) return s.Substring(prefix.Length, 1).ToUpperInvariant() + s.Substring(prefix.Length + 1);
            return null;
        }
    }

    // One return code and what it means.
    public static class ReturnCodeForm
    {
        public static ReturnCode Edit(IWin32Window owner, ReturnCode c)
        {
            ReturnCode result = null;
            using (Form f = Dlg.Make("Return code"))
            {
                FieldGrid g = new FieldGrid();
                TextBox code = g.Add("Code", Ui.Text(c == null ? "" : c.Code.ToString(CultureInfo.InvariantCulture)));
                ComboBox kind = g.Add("Meaning", Ui.Combo(Labels.ReturnKinds));
                kind.SelectedIndex = c == null ? 0 : (int)c.Kind;
                Button ok = Ui.Primary("OK", null);
                Button cancel = Ui.Button("Cancel", null);
                cancel.DialogResult = DialogResult.Cancel;
                ok.Click += delegate
                {
                    int n;
                    if (!int.TryParse(code.Text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n))
                    {
                        Ui.Notify(f, "Enter the return code as a whole number, like 3010.", AppInfo.Name);
                        return;
                    }
                    result = new ReturnCode(n, (ReturnCodeKind)kind.SelectedIndex);
                    f.DialogResult = DialogResult.OK;
                };
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                g.Full(Ui.Row(ok, cancel));
                Dlg.Fit(f, g, 340);
                f.ShowDialog(owner);
            }
            return result;
        }
    }

    // Picks one of the Win32 apps that are in Intune.
    public static class AppPickerForm
    {
        // The loader runs on a pool thread. Returns the chosen app or null.
        public static IntuneAppInfo Pick(IWin32Window owner, string title, Func<List<IntuneAppInfo>> loader)
        {
            IntuneAppInfo chosen = null;
            using (Form f = Dlg.Make(title))
            {
                f.ClientSize = new Size(Dpi.S(640), Dpi.S(440));
                TextBox search = new TextBox();
                search.SetBounds(Dpi.S(16), Dpi.S(16), Dpi.S(608), search.Height);
                search.Text = "";
                Label status = new Label();
                status.Text = "Loading the apps from Intune...";
                status.Tag = "muted";
                status.AutoSize = true;
                status.Location = new Point(Dpi.S(16), Dpi.S(48));
                ListView list = new ListView();
                list.View = View.Details;
                list.FullRowSelect = true;
                list.HideSelection = false;
                list.MultiSelect = false;
                list.Columns.Add("Name", Dpi.S(250));
                list.Columns.Add("Version", Dpi.S(90));
                list.Columns.Add("Publisher", Dpi.S(180));
                list.Columns.Add("Changed", Dpi.S(80));
                list.SetBounds(Dpi.S(16), Dpi.S(72), Dpi.S(608), Dpi.S(300));
                Button ok = Ui.Primary("Choose", null);
                Button cancel = Ui.Button("Cancel", null);
                cancel.DialogResult = DialogResult.Cancel;
                ok.Enabled = false;
                ok.Location = new Point(Dpi.S(16), Dpi.S(390));
                cancel.Location = new Point(Dpi.S(16) + ok.Width + Dpi.S(8), Dpi.S(390));
                f.Controls.AddRange(new Control[] { search, status, list, ok, cancel });
                f.CancelButton = cancel;
                f.AcceptButton = ok;
                List<IntuneAppInfo> all = new List<IntuneAppInfo>();
                Action refill = delegate
                {
                    list.BeginUpdate();
                    list.Items.Clear();
                    foreach (IntuneAppInfo a in IntuneApps.Filter(all, search.Text))
                    {
                        ListViewItem it = new ListViewItem(a.DisplayName ?? "");
                        it.SubItems.Add(a.DisplayVersion ?? "");
                        it.SubItems.Add(a.Publisher ?? "");
                        it.SubItems.Add(a.LastModifiedUtc.HasValue ? a.LastModifiedUtc.Value.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "");
                        it.Tag = a;
                        list.Items.Add(it);
                    }
                    list.EndUpdate();
                };
                search.TextChanged += delegate { refill(); };
                list.SelectedIndexChanged += delegate { ok.Enabled = list.SelectedItems.Count == 1; };
                list.DoubleClick += delegate { if (list.SelectedItems.Count == 1) ok.PerformClick(); };
                ok.Click += delegate
                {
                    if (list.SelectedItems.Count != 1) return;
                    chosen = (IntuneAppInfo)list.SelectedItems[0].Tag;
                    f.DialogResult = DialogResult.OK;
                };
                Dlg.Finish(f);
                f.Shown += delegate
                {
                    Dlg.Work<List<IntuneAppInfo>>(f, loader, delegate (List<IntuneAppInfo> apps)
                    {
                        all = apps ?? new List<IntuneAppInfo>();
                        status.Text = all.Count == 0 ? "There are no Win32 apps in Intune yet." : all.Count + " Win32 apps. Type to search.";
                        refill();
                    }, delegate (Exception ex) { status.Text = Dlg.Plain(ex); });
                    search.Focus();
                };
                f.ShowDialog(owner);
            }
            return chosen;
        }
    }

    // Adds or edits one assignment.
    public static class AssignmentForm
    {
        // find searches the groups by name; null when Look up groups is off (then the person pastes the group ID).
        public static AppAssignment Edit(IWin32Window owner, AppAssignment a, Func<string, List<GroupInfo>> find)
        {
            AppAssignment r = a == null ? new AppAssignment() : a.Clone();
            AppAssignment result = null;
            using (Form f = Dlg.Make("Assignment"))
            {
                FieldGrid g = new FieldGrid();
                ComboBox intent = g.Add("Intent", Ui.Combo(Labels.Intents));
                intent.SelectedIndex = (int)r.Intent;
                ComboBox target = g.Add("Assign to", Ui.Combo("A group", "All devices", "All users"));
                target.SelectedIndex = (int)r.Target;
                Button findBtn = Ui.Button("Find...", null);
                TextBox groupName = g.Add("Group name", Ui.Text(r.GroupName), find != null ? findBtn : null);
                TextBox groupId = g.Add("Group ID", Ui.Text(r.GroupId));
                CheckBox exclude = g.Add(null, Ui.Check("Exclude this group", r.Exclude));
                ComboBox notify = g.Add("Notifications", Ui.Combo(Labels.Notifications));
                int ni = Array.IndexOf(Labels.NotificationValues, r.Notifications);
                notify.SelectedIndex = ni < 0 ? 0 : ni;
                if (find == null) g.Note("Paste the object ID of the group from Microsoft Entra. Turn on Look up groups in Settings to search by name.");
                Action sync = delegate
                {
                    bool grp = target.SelectedIndex == 0;
                    groupName.Enabled = grp;
                    groupId.Enabled = grp;
                    findBtn.Enabled = grp;
                    exclude.Enabled = grp;
                    if (!grp) exclude.Checked = false;
                };
                target.SelectedIndexChanged += delegate { sync(); };
                sync();
                findBtn.Click += delegate
                {
                    GroupInfo gi = GroupPickerForm.Pick(f, find);
                    if (gi != null) { groupName.Text = gi.DisplayName; groupId.Text = gi.Id; }
                };
                Button ok = Ui.Primary("OK", null);
                Button cancel = Ui.Button("Cancel", null);
                cancel.DialogResult = DialogResult.Cancel;
                ok.Click += delegate
                {
                    AppAssignment n = r.Clone();
                    n.Intent = (AssignmentIntent)intent.SelectedIndex;
                    n.Target = (AssignmentTarget)target.SelectedIndex;
                    n.Notifications = Labels.NotificationValues[notify.SelectedIndex];
                    if (n.Target == AssignmentTarget.Group)
                    {
                        string id = Guids.Clean(groupId.Text);
                        if (id == null) { Ui.Notify(f, "Enter the group ID as a GUID, like 1b2c3d4e-0000-4000-8000-0123456789ab, or use Find.", AppInfo.Name); return; }
                        n.GroupId = id.ToLowerInvariant();
                        n.GroupName = groupName.Text.Trim();
                        n.Exclude = exclude.Checked;
                    }
                    else
                    {
                        n.GroupId = null;
                        n.GroupName = null;
                        n.Exclude = false;
                        if (n.Target == AssignmentTarget.AllDevices && n.Intent == AssignmentIntent.Available)
                        {
                            Ui.Notify(f, "Available is for users. Choose All users or a user group, or change the intent to Required.", AppInfo.Name);
                            return;
                        }
                    }
                    result = n;
                    f.DialogResult = DialogResult.OK;
                };
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                g.Full(Ui.Row(ok, cancel));
                Dlg.Fit(f, g, 460);
                f.ShowDialog(owner);
            }
            return result;
        }
    }

    // Looks up groups by name.
    public static class GroupPickerForm
    {
        public static GroupInfo Pick(IWin32Window owner, Func<string, List<GroupInfo>> find)
        {
            GroupInfo chosen = null;
            using (Form f = Dlg.Make("Find a group"))
            {
                f.ClientSize = new Size(Dpi.S(560), Dpi.S(380));
                TextBox text = new TextBox();
                text.SetBounds(Dpi.S(16), Dpi.S(16), Dpi.S(400), text.Height);
                Button go = Ui.Button("Search", null);
                go.Location = new Point(Dpi.S(424), Dpi.S(15));
                Label status = new Label();
                status.Text = "Type part of the group name.";
                status.Tag = "muted";
                status.AutoSize = true;
                status.Location = new Point(Dpi.S(16), Dpi.S(48));
                ListView list = new ListView();
                list.View = View.Details;
                list.FullRowSelect = true;
                list.HideSelection = false;
                list.MultiSelect = false;
                list.Columns.Add("Name", Dpi.S(220));
                list.Columns.Add("Description", Dpi.S(300));
                list.SetBounds(Dpi.S(16), Dpi.S(72), Dpi.S(528), Dpi.S(236));
                Button ok = Ui.Primary("Choose", null);
                Button cancel = Ui.Button("Cancel", null);
                cancel.DialogResult = DialogResult.Cancel;
                ok.Enabled = false;
                ok.Location = new Point(Dpi.S(16), Dpi.S(326));
                cancel.Location = new Point(Dpi.S(16) + ok.Width + Dpi.S(8), Dpi.S(326));
                f.Controls.AddRange(new Control[] { text, go, status, list, ok, cancel });
                f.CancelButton = cancel;
                go.Click += delegate
                {
                    string q = text.Text.Trim();
                    if (q.Length == 0) return;
                    go.Enabled = false;
                    status.Text = "Searching...";
                    Dlg.Work<List<GroupInfo>>(f, delegate { return find(q); }, delegate (List<GroupInfo> groups)
                    {
                        go.Enabled = true;
                        list.Items.Clear();
                        foreach (GroupInfo gi in groups)
                        {
                            ListViewItem it = new ListViewItem(gi.DisplayName ?? "");
                            it.SubItems.Add(gi.Description ?? "");
                            it.Tag = gi;
                            list.Items.Add(it);
                        }
                        status.Text = groups.Count == 0 ? "No group has that name." : groups.Count + " groups.";
                    }, delegate (Exception ex) { go.Enabled = true; status.Text = Dlg.Plain(ex); });
                };
                f.AcceptButton = go;
                list.SelectedIndexChanged += delegate { ok.Enabled = list.SelectedItems.Count == 1; };
                list.DoubleClick += delegate { if (list.SelectedItems.Count == 1) ok.PerformClick(); };
                ok.Click += delegate
                {
                    if (list.SelectedItems.Count != 1) return;
                    chosen = (GroupInfo)list.SelectedItems[0].Tag;
                    f.DialogResult = DialogResult.OK;
                };
                Dlg.Finish(f);
                f.ShowDialog(owner);
            }
            return chosen;
        }
    }

    // The steps of a publish and how far each one is. Drawn by hand so that it follows the theme.
    public sealed class StepList : FluentControl
    {
        readonly List<string> titles = new List<string>();
        readonly List<PublishStepState> states = new List<PublishStepState>();
        readonly List<PublishStep> steps = new List<PublishStep>();
        int percent = -1;
        string detail = "";

        public StepList()
        {
            TabStop = false;
            Height = Dpi.S(40);
        }

        public void Setup(string mode, bool assign)
        {
            titles.Clear();
            states.Clear();
            steps.Clear();
            foreach (PublishStep s in IntunePublisher.StepsFor(mode, assign))
            {
                if (s == PublishStep.Done) continue;
                steps.Add(s);
                titles.Add(IntunePublisher.StepTitle(s, mode));
                states.Add(PublishStepState.Pending);
            }
            percent = -1;
            detail = "";
            Height = Dpi.S(34) * Math.Max(1, titles.Count) + Dpi.S(8);
            Invalidate();
        }

        public void Set(PublishStep step, PublishStepState state)
        {
            int i = steps.IndexOf(step);
            if (i >= 0) states[i] = state;
            if (state == PublishStepState.Running) { percent = -1; detail = ""; }
            Invalidate();
        }

        public void Progress(int p, string text)
        {
            percent = p;
            detail = text ?? "";
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Surface);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int rowH = Dpi.S(34);
            for (int i = 0; i < titles.Count; i++)
            {
                int y = Dpi.S(4) + i * rowH;
                float d = Dpi.F(18);
                RectangleF dot = new RectangleF(Dpi.S(4), y + (rowH - d) / 2f, d, d);
                PublishStepState st = states[i];
                Color text = theme.Text;
                if (st == PublishStepState.Pending || st == PublishStepState.Skipped)
                {
                    using (Pen p = new Pen(theme.Text3, 1.5f)) g.DrawEllipse(p, dot);
                    text = theme.Text3;
                }
                else if (st == PublishStepState.Running)
                {
                    using (SolidBrush b = new SolidBrush(theme.Accent)) g.FillEllipse(b, dot);
                    using (SolidBrush b = new SolidBrush(theme.OnAccent)) g.FillEllipse(b, dot.X + d * 0.34f, dot.Y + d * 0.34f, d * 0.32f, d * 0.32f);
                }
                else if (st == PublishStepState.Done)
                {
                    using (SolidBrush b = new SolidBrush(theme.OkFg)) g.FillEllipse(b, dot);
                    using (Pen p = new Pen(Color.White, 2f))
                    {
                        g.DrawLine(p, dot.X + d * 0.28f, dot.Y + d * 0.52f, dot.X + d * 0.44f, dot.Y + d * 0.68f);
                        g.DrawLine(p, dot.X + d * 0.44f, dot.Y + d * 0.68f, dot.X + d * 0.74f, dot.Y + d * 0.32f);
                    }
                }
                else
                {
                    using (SolidBrush b = new SolidBrush(theme.ErrFg)) g.FillEllipse(b, dot);
                    using (Pen p = new Pen(Color.White, 2f))
                    {
                        g.DrawLine(p, dot.X + d * 0.32f, dot.Y + d * 0.32f, dot.X + d * 0.68f, dot.Y + d * 0.68f);
                        g.DrawLine(p, dot.X + d * 0.68f, dot.Y + d * 0.32f, dot.X + d * 0.32f, dot.Y + d * 0.68f);
                    }
                }
                Font font = st == PublishStepState.Running ? Fonts.UiSemibold : Fonts.Ui;
                Rectangle tr = new Rectangle(Dpi.S(34), y, Width - Dpi.S(40), rowH);
                string line = titles[i];
                if (st == PublishStepState.Running && detail.Length > 0)
                    line += "  " + (percent >= 0 ? percent + "%  " : "") + detail;
                Draw.Text(g, line, font, tr, text, Draw.Line);
            }
        }
    }

    // A thin bar that shows a percentage, or slides when the length is not known.
    public sealed class PercentBar : FluentControl
    {
        int value = -1;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        float pos;

        public PercentBar()
        {
            Height = Dpi.S(6);
            TabStop = false;
            timer.Interval = 30;
            timer.Tick += delegate { pos += 0.015f; if (pos > 1.2f) pos = -0.3f; Invalidate(); };
        }

        public int Value
        {
            get { return value; }
            set
            {
                this.value = value;
                if (value < 0 && Visible && !timer.Enabled) timer.Start();
                else if (value >= 0) timer.Stop();
                Invalidate();
            }
        }

        public void Stop()
        {
            timer.Stop();
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) timer.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Surface);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            RectangleF track = new RectangleF(0, 0, Width, Height);
            Draw.Fill(g, track, Height / 2f, theme.Divider);
            if (value >= 0)
            {
                float w = Math.Max(Height, Width * Math.Min(100, value) / 100f);
                Draw.Fill(g, new RectangleF(0, 0, w, Height), Height / 2f, theme.Accent);
            }
            else if (timer.Enabled)
            {
                float w = Width * 0.3f;
                float x = pos * Width;
                Draw.Fill(g, new RectangleF(Math.Max(0, x), 0, Math.Min(w, Width - Math.Max(0, x)), Height), Height / 2f, theme.Accent);
            }
        }
    }
}
