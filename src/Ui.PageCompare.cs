namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using System.Windows.Forms;

    // Compare: PatchVice against the vendor tool of this PC (Dell Command Update, HP Image Assistant, Lenovo), and the way to switch to PatchVice.
    // Only reads: the vendor tool is asked to list, never to install. "Turn off vendor updates" disables its scheduled update tasks, after a confirmation,
    // and Undo puts them back.
    public sealed class ComparePage : PcPage
    {
        readonly PcColumn col = new PcColumn();
        readonly NoticeBar readOnly, adminBar, problemBar;
        readonly TextCard tools, summary, current, suggestion;
        readonly ActionCard runCard, switchCard;
        readonly CompareFilterBar filter = new CompareFilterBar();
        readonly System.Windows.Forms.ListView list;
        readonly FlatButton run, csv, html, turnOff, undo, copyReg, copyPolicy, copyUninstall, saveReg;
        CompareDeps deps;
        Vendor vendor = Vendor.Unknown;
        List<VendorToolStatus> toolList = new List<VendorToolStatus>();
        CompareResult result;
        SwitchReport switchReport;
        List<CompareRow> shown = new List<CompareRow>();
        bool reading, started;

        public override string Id { get { return PageIds.Compare; } }
        public override string Title { get { return "Compare"; } }
        public override string Hint { get { return "PatchVice against Dell Command Update, HP Image Assistant and Lenovo tools: what each finds, and how to switch to PatchVice."; } }

        public ComparePage()
        {
            readOnly = ReadOnlyBar();
            adminBar = new NoticeBar("Comparing with Dell Command Update and turning off vendor updates need administrator rights. You can read everything else here as you are.", Chips.Warn, Glyph.Shield, null, null);
            problemBar = new NoticeBar("", Chips.Warn, Glyph.Info, null, null);
            readOnly.Visible = Policy.ReadOnly;
            adminBar.Visible = false;
            problemBar.Visible = false;

            tools = new TextCard("Vendor update tools on this PC", "Looking...");
            summary = new TextCard("Comparison", "Run the comparison to put PatchVice's list next to the list of the vendor tool. The tool is only asked to list; nothing is installed.");
            current = new TextCard("What the vendor tools are set to", "");
            suggestion = new TextCard("Suggested PatchVice settings", "");

            run = LocalUi.Head("Run comparison", Glyph.Merge, true, delegate { RunCompare(); });
            run.AccessibleName = "Ask the vendor tool what it would install and compare it with PatchVice";
            csv = LocalUi.Head("Export CSV", Glyph.Save, false, delegate { ExportCsv(); });
            csv.AccessibleName = "Save the comparison as a CSV file";
            html = LocalUi.Head("Export HTML report", Glyph.Save, false, delegate { ExportHtml(); });
            html.AccessibleName = "Save the comparison as an HTML report for a customer";
            runCard = new ActionCard("Compare with the vendor tool");
            runCard.Add(run);
            runCard.Add(csv);
            runCard.Add(html);

            filter.Chips.Changed += delegate { FillList(); };
            list = PcLists.Make("Comparison of PatchVice and the vendor tool", 5, "Result|190", "Update|250", "Kind|80", "PatchVice|100", "Vendor tool|100", "Why|520");
            list.Height = Dpi.S(340);
            list.SelectedIndexChanged += delegate { UpdateButtons(); };

            turnOff = LocalUi.Head("Turn off vendor updates", Glyph.Stop, true, delegate { TurnOff(); });
            turnOff.AccessibleName = "Turn off the update tasks of the vendor tools";
            undo = LocalUi.Head("Undo", Glyph.Back, false, delegate { Undo(); });
            undo.AccessibleName = "Put back what Turn off vendor updates changed";
            copyReg = LocalUi.Head("Copy .reg", Glyph.Copy, false, delegate { CopyText(switchReport == null ? null : switchReport.RegText, "The .reg text is copied."); });
            copyPolicy = LocalUi.Head("Copy policy text", Glyph.Copy, false, delegate { CopyText(switchReport == null ? null : switchReport.PolicyText, "The policy text is copied."); });
            copyUninstall = LocalUi.Head("Copy uninstall commands", Glyph.Copy, false, delegate { CopyText(UninstallText(), "The uninstall commands are copied. PatchVice does not run them."); });
            saveReg = LocalUi.Head("Save .reg", Glyph.Save, false, delegate { SaveReg(); });
            switchCard = new ActionCard("Switch to PatchVice");
            switchCard.Add(turnOff);
            switchCard.Add(undo);
            switchCard.Add(copyReg);
            switchCard.Add(saveReg);
            switchCard.Add(copyPolicy);
            switchCard.Add(copyUninstall);

            col.Add(readOnly);
            col.Add(adminBar);
            col.Add(problemBar);
            col.Add(tools);
            col.Add(runCard);
            col.Add(summary);
            col.Add(filter);
            col.Add(list);
            col.Add(new PcHeading("Switch to PatchVice"));
            col.Add(current);
            col.Add(suggestion);
            col.Add(switchCard);
            Body.Controls.Add(col);
            UpdateButtons();
        }

        public override void Activate(ShellContext ctx, string state)
        {
            base.Activate(ctx, state);
            if (!started) { started = true; Load(); }
        }

        public override void RefreshPage() { Load(); }

        public override void FocusFirst() { run.Focus(); }

        // ---------- reading what is on this PC ----------

        CompareDeps Deps()
        {
            if (deps == null) deps = Demo ? VendorCompareDemo.Demo(vendor) : CompareDeps.Real();
            return deps;
        }

        Vendor ThisVendor()
        {
            if (Demo) return DemoMode.Vendor;
            DeviceInfo d = ScanState.Device;
            if (d != null && d.Vendor != Vendor.Unknown) return d.Vendor;
            return SmartConflictsReal.ThisVendor();
        }

        void Load()
        {
            if (reading) return;
            vendor = ThisVendor();
            deps = null;
            if (Demo)
            {
                CompareDeps d = Deps();
                toolList = d.Tools(vendor);
                switchReport = d.SwitchReportWithState(vendor, null);
                ShowAll();
                return;
            }
            reading = true;
            tools.Set("Vendor update tools on this PC", "Looking...");
            Task.Run(delegate
            {
                List<VendorToolStatus> t = new List<VendorToolStatus>();
                SwitchReport sr = null;
                try
                {
                    CompareDeps d = Deps();
                    t = d.Tools(vendor);
                    sr = d.SwitchReportWithState(vendor, null);
                }
                catch (Exception) { }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (IsDisposed) return;
                        reading = false;
                        toolList = t;
                        switchReport = sr;
                        ShowAll();
                    });
                }
                catch (Exception) { reading = false; }
            });
        }

        static string ToolLine(VendorToolStatus t)
        {
            if (!t.Installed) return t.Name + ": not found";
            StringBuilder b = new StringBuilder(t.Name + ": found");
            if (!string.IsNullOrEmpty(t.Version)) b.Append(" (" + t.Version + ")");
            if (t.Scheduled) b.Append(", it also updates on a schedule");
            if (!t.CanList) b.Append(", no list mode");
            if (!string.IsNullOrEmpty(t.Note)) b.Append(". " + t.Note);
            return b.ToString();
        }

        void ShowAll()
        {
            if (vendor == Vendor.Unknown)
                tools.Set("Vendor update tools on this PC", "This PC is not a Dell, HP or Lenovo, so there is no vendor tool to compare with.");
            else
            {
                List<string> l = new List<string>();
                foreach (VendorToolStatus t in toolList) l.Add(ToolLine(t));
                tools.Set("Vendor update tools on this PC (" + Vendors.Name(vendor) + ")", l.Count == 0 ? "None found." : string.Join("\r\n", l.ToArray()));
            }
            bool adminNeeded = !Wiring.IsAdmin;
            adminBar.Visible = adminNeeded && vendor != Vendor.Unknown;
            if (switchReport != null)
            {
                current.Set("What the vendor tools are set to", SettingsText(switchReport));
                suggestion.Set("Suggested PatchVice settings", SuggestionText(switchReport));
            }
            else
            {
                current.Set("What the vendor tools are set to", "Not read.");
                suggestion.Set("Suggested PatchVice settings", "");
            }
            FillList();
            UpdateButtons();
            col.Place();
        }

        static string SettingsText(SwitchReport r)
        {
            if (!r.AnyVendorTool) return "No vendor update tool was found on this PC, so there is nothing to switch off.";
            StringBuilder b = new StringBuilder();
            foreach (SwitchTool t in r.Tools)
            {
                if (b.Length > 0) b.Append("\r\n");
                b.Append(t.Name + ":");
                int n = 0;
                foreach (SwitchSetting s in t.Settings) { if (++n > 6) { b.Append("  ..."); break; } b.Append("  " + s.Name + " = " + s.Value + ";"); }
                if (t.Settings.Count == 0) b.Append("  no settings found");
                if (t.Tasks.Count > 0) b.Append("  " + t.Tasks.Count + (t.Tasks.Count == 1 ? " update task" : " update tasks") + " on this PC");
                foreach (string note in t.Notes) b.Append("\r\n    " + note);
            }
            return b.ToString();
        }

        static string SuggestionText(SwitchReport r)
        {
            StringBuilder b = new StringBuilder();
            if (!r.Suggestion.Any) b.Append("Nothing to carry over: PatchVice's own defaults are fine.");
            foreach (string w in r.Suggestion.Why) { if (b.Length > 0) b.Append("\r\n"); b.Append(w); }
            if (r.Suggestion.Any) { b.Append("\r\n\r\n"); b.Append(r.PolicyText); }
            string what;
            if (r.Tasks.Count == 0 && r.Services.Count == 0) what = "Turn off vendor updates would change nothing: no update task of a vendor tool was found.";
            else
            {
                List<string> tl = new List<string>();
                foreach (SwitchTask t in r.Tasks) tl.Add(t.Path);
                what = "Turn off vendor updates would disable " + (tl.Count == 1 ? "this task" : tl.Count + " tasks") + ": " + string.Join(", ", tl.ToArray()) + ". Nothing is uninstalled; Undo puts it back.";
                if (r.Services.Count > 0 && !r.ServicesAllowed) what += " The update service is left alone (your policy SwitchDisableServices is not on).";
            }
            b.Append("\r\n\r\n" + what);
            return b.ToString();
        }

        string UninstallText()
        {
            if (switchReport == null) return null;
            StringBuilder b = new StringBuilder();
            foreach (SwitchTool t in switchReport.Tools)
                if (t.UninstallText != null) b.AppendLine(t.Name + ": " + t.UninstallText);
            return b.Length == 0 ? null : b.ToString().TrimEnd();
        }

        // ---------- the comparison ----------

        void RunCompare()
        {
            if (IsBusy || vendor == Vendor.Unknown) return;
            ClearResult();
            if (Demo)
            {
                result = VendorCompareDemo.Result(vendor);
                ShowCompared();
                return;
            }
            VendorToolStatus pick = VendorCompareService.Pick(toolList);
            if (pick == null)
            {
                problemBar.Message = toolList.Count > 0 && toolList[0].Note != null ? toolList[0].Note : "No vendor update tool was found on this PC, so there is nothing to compare with.";
                problemBar.Visible = true;
                col.Place();
                return;
            }
            CancellationTokenSource cts = new CancellationTokenSource();
            Work w = BeginWork("Asking " + pick.Name + " what it would install", delegate { cts.Cancel(); }, run, null);
            Vendor v = vendor;
            CompareDeps d = Deps();
            Task.Run(delegate
            {
                VendorReport rep = null;
                string err = null;
                CompareResult r = null;
                try
                {
                    r = d.RunCompare(v, cts.Token, delegate (string s) { Post(w, s); }, out rep, out err);
                }
                catch (Exception ex) { err = ex.Message; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (IsDisposed) return;
                        EndWork(w);
                        if (r == null)
                        {
                            problemBar.Message = err ?? "The comparison did not finish.";
                            problemBar.Visible = true;
                            ShowResult(ResultKind.Info, "The comparison did not finish.", err ?? "");
                            col.Place();
                            return;
                        }
                        result = r;
                        ShowCompared();
                    });
                }
                catch (Exception) { }
            });
        }

        void Post(Work w, string text)
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate { if (!IsDisposed && IsBusy) SetWork(w, text.TrimEnd('.', ' ') + "...", -1); });
            }
            catch (Exception) { }
        }

        void ShowCompared()
        {
            problemBar.Visible = false;
            StringBuilder b = new StringBuilder(result.Summary);
            foreach (string n in result.Notes) b.Append("\r\n" + n);
            summary.Set("Comparison", b.ToString());
            FillList();
            UpdateButtons();
            col.Place();
        }

        static int Tone(CompareStatus s)
        {
            switch (s)
            {
                case CompareStatus.Both: return Chips.Good;
                case CompareStatus.OnlyPatchVice: return Chips.Accent;
                case CompareStatus.OnlyVendor: return Chips.Warn;
                default: return Chips.Warn;
            }
        }

        void FillList()
        {
            Theme th = Dlg.Cur;
            shown = new List<CompareRow>();
            if (result != null)
            {
                int sel = filter.Chips.Selected;
                foreach (CompareRow r in result.Rows)
                {
                    if (sel == 1 && r.Status != CompareStatus.Both) continue;
                    if (sel == 2 && r.Status != CompareStatus.OnlyPatchVice) continue;
                    if (sel == 3 && r.Status != CompareStatus.OnlyVendor) continue;
                    if (sel == 4 && r.Status != CompareStatus.DifferentVersion) continue;
                    shown.Add(r);
                }
            }
            string tool = result != null ? result.ToolName : null;
            List<ListViewItem> items = new List<ListViewItem>();
            foreach (CompareRow r in shown)
            {
                ListViewItem it = PcLists.Row(r, VendorCompareEngine.StatusWord(r.Status, tool), r.Title ?? "", r.Kind ?? "", r.PatchViceVersion ?? "", r.VendorVersion ?? "", r.Reason ?? "");
                int tone = Tone(r.Status);
                it.SubItems[0].ForeColor = tone == Chips.Good ? th.OkFg : tone == Chips.Warn ? th.WarnFg : th.Accent;
                it.UseItemStyleForSubItems = false;
                items.Add(it);
            }
            PcLists.Fill(list, items);
            filter.Count = result == null ? "" : shown.Count + " of " + result.Rows.Count + " rows";
        }

        void UpdateButtons()
        {
            bool canList = VendorCompareService.Pick(toolList) != null;
            run.Enabled = vendor != Vendor.Unknown && canList && !IsBusy;
            csv.Enabled = result != null;
            html.Enabled = result != null;
            bool admin = Wiring.IsAdmin && !Policy.ReadOnly;
            bool anyTask = switchReport != null && (switchReport.Tasks.Count > 0 || (switchReport.ServicesAllowed && switchReport.Services.Count > 0));
            turnOff.Enabled = admin && anyTask && !IsBusy;
            bool record = false;
            try { record = Deps().Store != null && VendorSwitchApply.HasRecord(Deps().Store); }
            catch (Exception) { }
            undo.Enabled = Wiring.IsAdmin && record && !IsBusy;
            copyReg.Enabled = switchReport != null;
            saveReg.Enabled = switchReport != null;
            copyPolicy.Enabled = switchReport != null;
            copyUninstall.Enabled = UninstallText() != null;
        }

        // ---------- export ----------

        string PcLabel()
        {
            DeviceInfo d = ScanState.Device;
            if (d != null && !string.IsNullOrEmpty(d.FriendlyModel ?? d.Model)) return (d.FriendlyModel ?? d.Model) + (string.IsNullOrEmpty(d.ComputerName) ? "" : " (" + d.ComputerName + ")");
            return Vendors.Name(vendor) + " PC";
        }

        void ExportCsv()
        {
            if (result == null) return;
            string path = SaveText("Save the comparison", StampName("PatchVice-compare", ".csv"), "CSV file (*.csv)|*.csv", VendorCompareEngine.Csv(result));
            if (path != null) ShowDone("The comparison is saved.", OpenFolderAction(path, "Open the folder"));
        }

        void ExportHtml()
        {
            if (result == null) return;
            string path = SaveText("Save the report", StampName("PatchVice-compare", ".html"), "HTML file (*.html)|*.html", VendorCompareEngine.Html(result, PcLabel(), AppInfo.Version));
            if (path != null) ShowDone("The report is saved. It is one file with no scripts: you can mail it.", OpenFolderAction(path, "Open the folder"));
        }

        void SaveReg()
        {
            if (switchReport == null) return;
            string path = SaveText("Save the suggested settings", "PatchVice-smart-suggested.reg", "Registry file (*.reg)|*.reg", switchReport.RegText);
            if (path != null) ShowDone("The suggested settings are saved. Look at them before you import them.", OpenFolderAction(path, "Open the folder"));
        }

        void CopyText(string text, string done)
        {
            if (string.IsNullOrEmpty(text)) return;
            Menus.Copy(text);
            ShowDone(done);
        }

        // ---------- switching ----------

        void TurnOff()
        {
            if (switchReport == null || IsBusy) return;
            if (Policy.ReadOnly) { ShowResult(ResultKind.Info, "Changes are switched off by your administrator (read only).", ""); return; }
            List<string> items = new List<string>();
            foreach (SwitchTask t in switchReport.Tasks) if (t.Enabled) items.Add("\u2022  task " + t.Path);
            if (switchReport.ServicesAllowed) foreach (SwitchService s in switchReport.Services) items.Add("\u2022  service " + s.Name + " (start type " + s.StartType + " to disabled)");
            if (items.Count == 0) { ShowResult(ResultKind.Info, "There is nothing to turn off: the update tasks of the vendor tools are off already.", ""); return; }
            string ask = "Turn off " + items.Count + (items.Count == 1 ? " item?" : " items?") + "\r\n\r\n" + string.Join("\r\n", items.ToArray())
                + "\r\n\r\nPatchVice writes down what it changes. Undo puts it back. Nothing is uninstalled.";
            if (MessageBox.Show(FindForm(), ask, "Turn off vendor updates", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            CompareDeps d = Deps();
            SwitchOutcome o = d.TurnOff(switchReport, true);
            ShowOutcome(o);
        }

        void Undo()
        {
            if (IsBusy) return;
            ShowOutcome(Deps().Undo());
        }

        void ShowOutcome(SwitchOutcome o)
        {
            string detail = string.Join("\r\n", o.Done.ToArray());
            if (o.Errors.Count > 0) detail += (detail.Length > 0 ? "\r\n" : "") + string.Join("\r\n", o.Errors.ToArray());
            if (o.Ok && o.Done.Count > 0) ShowDone(o.Text, detail);
            else if (o.Ok || o.NeedsConfirm || o.NeedsAdmin || o.Refused) ShowResult(ResultKind.Info, o.Text, detail);
            else ShowResult(ResultKind.Failed, o.Text, detail);
            try { switchReport = Deps().SwitchReportWithState(vendor, null); }
            catch (Exception) { }
            ShowAll();
        }

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            l.Add(new PageCommand("Run the comparison with the vendor tool", "Asks the tool to list", delegate { RunCompare(); }));
            l.Add(new PageCommand("Read the vendor tools again", "Reads this PC", delegate { Load(); }));
            return l;
        }

        public override void Shot(ShotRequest r)
        {
            Load();
            result = VendorCompareDemo.Result(vendor == Vendor.Unknown ? DemoMode.Vendor : vendor);
            ShowCompared();
            if (list.Items.Count > 0) list.Items[0].Selected = true;
        }
    }
}
