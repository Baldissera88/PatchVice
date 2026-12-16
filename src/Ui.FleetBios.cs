namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Text;
    using System.Threading;
    using System.Windows.Forms;

    // The newest BIOS of each model (from the vendor catalog) and the system id that Dell and some HP models need.
    public sealed partial class FleetPage
    {
        OsChoice SelectedOs()
        {
            int i = cmbOs == null ? 0 : cmbOs.SelectedIndex;
            return i >= 0 && i < OsChoice.All.Length ? OsChoice.All[i] : OsChoice.Default;
        }

        void FindNewest(List<FleetModel> models)
        {
            if (fleet == null || models.Count == 0 || IsBusy) return;
            bool single = models.Count == 1;
            Dictionary<string, string> typed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (FleetModel m in models)
            {
                string id = demo ? null : SystemIdStore.Get(m.Vendor, m.Model);
                if (single && m.Vendor == Vendor.Dell && string.IsNullOrEmpty(id) && !demo)
                {
                    id = AskSystemId(m, null);
                    if (id == null) return;
                    SystemIdStore.Set(m.Vendor, m.Model, id);
                }
                if (!string.IsNullOrEmpty(id)) typed[ModelKey(m)] = id;
            }
            OsChoice os = SelectedOs();
            Dictionary<string, BiosLookupResult> results = new Dictionary<string, BiosLookupResult>(StringComparer.OrdinalIgnoreCase);
            string what = single ? "Looking up the newest BIOS of " + models[0].Model : "Looking up the newest BIOS of " + models.Count + " models";
            Run(what, delegate (IJob job)
            {
                HpPlatforms hp = null;
                bool hpTried = false;
                for (int i = 0; i < models.Count; i++)
                {
                    job.Cancel.ThrowIfCancellationRequested();
                    FleetModel m = models[i];
                    job.Progress(single ? -1 : i * 100 / models.Count, "Looking up " + m.Model + (single ? "" : " (" + (i + 1) + " of " + models.Count + ")"));
                    BiosLookupResult r;
                    if (demo)
                    {
                        r = new BiosLookupResult();
                        r.Newest = DemoFleet.Newest(m);
                        if (r.Newest == null) r.Note = "The demo catalog has no BIOS for " + m.Model + ".";
                    }
                    else
                    {
                        string id;
                        typed.TryGetValue(ModelKey(m), out id);
                        if (m.Vendor == Vendor.HP && string.IsNullOrEmpty(id) && !hpTried)
                        {
                            hpTried = true;
                            try { hp = AdminCatalogs.HpPlatformList(job.Cancel); }
                            catch (OperationCanceledException) { throw; }
                            catch (Exception ex) { job.Log("HP platform list: " + ex.Message); }
                        }
                        try { r = BiosLookup.ForModel(m, id, hp, os, AdminCatalogs.For(m.Vendor), AdminCatalogs.Source(), job.Cancel); }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex)
                        {
                            r = new BiosLookupResult();
                            r.Note = "The catalog could not be read: " + ex.Message;
                        }
                    }
                    lock (results) results[ModelKey(m)] = r;
                }
            }, delegate
            {
                int found = 0;
                List<string> problems = new List<string>();
                foreach (FleetModel m in models)
                {
                    BiosLookupResult r;
                    string key = ModelKey(m);
                    if (!results.TryGetValue(key, out r)) continue;
                    if (!string.IsNullOrEmpty(r.Newest)) { newest[key] = r.Newest; lookupNotes.Remove(key); found++; if (!string.IsNullOrEmpty(r.Note)) lookupNotes[key] = r.Note; }
                    else
                    {
                        newest.Remove(key);
                        lookupNotes[key] = r.Note ?? "No BIOS found.";
                        problems.Add(m.Model + ": " + lookupNotes[key]);
                    }
                }
                ApplyMarks();
                FillAll();
                if (found == models.Count) ShowDone(single ? "The newest BIOS of " + models[0].Model + " is " + newest[ModelKey(models[0])] + "." : "Found the newest BIOS for all " + found + " models.");
                else if (found > 0) ShowResult(ResultKind.Info, "Found the newest BIOS for " + found + " of " + models.Count + " models.", problems[0] + (problems.Count > 1 ? " (" + (problems.Count - 1) + " more: select a model to see why.)" : ""));
                else ShowResult(ResultKind.Failed, single ? "The newest BIOS of " + models[0].Model + " was not found." : "No newest BIOS was found.", problems.Count > 0 ? problems[0] : "");
            });
        }

        void ChangeSystemId()
        {
            FleetModel m = current;
            if (m == null || m.Vendor == Vendor.Lenovo) return;
            string id = AskSystemId(m, SystemIdOf(m));
            if (id == null) return;
            if (!demo) SystemIdStore.Set(m.Vendor, m.Model, id);
            newest.Remove(ModelKey(m));
            lookupNotes.Remove(ModelKey(m));
            ApplyMarks();
            FillAll();
            ShowModelNote();
            if (id.Length > 0) ShowDone(id + " is kept for " + m.Model + ". Choose Find the newest BIOS to use it.");
            else ShowDone("The system id of " + m.Model + " was removed.");
        }

        // A window to type the system id of a model, with a way to find it in the vendor's own list. Returns the id (possibly
        // empty to remove it), or null when cancelled.
        string AskSystemId(FleetModel m, string present)
        {
            string result = null;
            bool dell = m.Vendor == Vendor.Dell;
            using (Form f = Dlg.Make(dell ? "Dell system id" : "HP platform id"))
            {
                FieldGrid g = new FieldGrid();
                Label head = new Label();
                head.AutoSize = true;
                head.MaximumSize = new Size(Dpi.S(520), 0);
                head.Margin = new Padding(0, 0, 0, 8);
                head.Text = dell
                    ? "Intune does not tell the system id (SystemSKU) of a Dell model, and the Dell catalog needs it. Type it for " + m.Model + ", or find it in Dell's list."
                    : "PatchVice could not match the name " + m.Model + " to an HP platform. Type the 4 character platform id, or find it in HP's list.";
                g.Full(head);
                ComboBox id = new ComboBox();
                id.DropDownStyle = ComboBoxStyle.DropDown;
                id.Text = present ?? "";
                id.AccessibleName = "System id";
                Button find = Ui.Button(dell ? "Find in Dell's list" : "Find in HP's list", null);
                find.AccessibleName = "Find the system id in the vendor's list";
                g.Add("System id", id, find);
                Label state = new Label();
                state.AutoSize = true;
                state.Tag = "muted";
                state.MaximumSize = new Size(Dpi.S(520), 0);
                state.Margin = new Padding(0, 2, 0, 6);
                g.Full(state);
                Label hint = new Label();
                hint.AutoSize = true;
                hint.Tag = "muted";
                hint.MaximumSize = new Size(Dpi.S(520), 0);
                hint.Text = dell
                    ? "To read it from a PC of this model: run PatchVice on it (Home shows the system id), or run (Get-CimInstance Win32_ComputerSystem).SystemSKUNumber in PowerShell."
                    : "To read it from a PC of this model: run PatchVice on it, or run (Get-CimInstance Win32_BaseBoard).Product in PowerShell.";
                g.Full(hint);
                Button ok = Ui.Primary("Keep", null);
                Button cancel = Ui.Button("Cancel", null);
                cancel.DialogResult = DialogResult.Cancel;
                ok.Click += delegate
                {
                    string t = id.Text.Trim();
                    if (t.Length > 0)
                    {
                        string bad = SystemIdStore.Problem(m.Vendor, t);
                        if (bad != null) { state.Text = bad; return; }
                    }
                    result = t.ToUpperInvariant();
                    f.DialogResult = DialogResult.OK;
                };
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                g.Full(Ui.Row(ok, cancel));
                find.Click += delegate
                {
                    find.Enabled = false;
                    state.Text = "Looking in the vendor's list...";
                    string model = m.Model;
                    Vendor v = m.Vendor;
                    bool isDemo = demo;
                    Dlg.Work<List<string>>(f, delegate { return SuggestIds(v, model, isDemo); }, delegate (List<string> found)
                    {
                        find.Enabled = true;
                        id.Items.Clear();
                        foreach (string s in found) id.Items.Add(s);
                        if (found.Count == 0) state.Text = "The list has no model that looks like " + model + ". Type the id.";
                        else
                        {
                            state.Text = found.Count == 1 ? "Found one." : "Found " + found.Count + ". Choose one from the list.";
                            id.SelectedIndex = 0;
                        }
                    }, delegate (Exception ex) { find.Enabled = true; state.Text = "Could not read the list: " + Dlg.Plain(ex); });
                };
                id.SelectedIndexChanged += delegate
                {
                    string t = id.Text;
                    int sp = t.IndexOf(' ');
                    if (sp > 0) id.Text = t.Substring(0, sp);
                };
                Dlg.Fit(f, g, 520);
                f.ShowDialog(FindForm());
            }
            return result;
        }

        // "0BDA  Latitude 7440" lines from the driver pack catalog of Dell, or the platform list of HP.
        static List<string> SuggestIds(Vendor v, string model, bool isDemo)
        {
            List<string> l = new List<string>();
            if (v == Vendor.Dell)
            {
                List<DriverPackInfo> packs = isDemo ? DemoFleet.DriverPacks(Vendor.Dell) : AdminCatalogs.LoadPacks(Vendor.Dell, CancellationToken.None, new List<string>());
                foreach (DriverPackInfo p in PackageWork.MatchPacks(packs, model, null))
                    foreach (string id in p.SystemIds)
                    {
                        string line = id + "  " + p.Model;
                        if (!l.Contains(line)) l.Add(line);
                    }
                return l;
            }
            HpPlatforms hp = isDemo ? null : AdminCatalogs.HpPlatformList(CancellationToken.None);
            if (hp != null)
                foreach (HpPlatform p in hp.FindByProductName(model))
                    l.Add(p.SystemId + "  " + (p.ProductNames.Count > 0 ? p.ProductNames[0] : ""));
            return l;
        }
    }
}
