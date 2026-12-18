namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;

    public static class VendorCompareEngineTests
    {
        static UpdateFinding F(string id, string title, string version, UpdateKind kind, UpdateState state)
        {
            UpdateFinding f = new UpdateFinding();
            f.Update = new CatalogUpdate();
            f.Update.Id = id;
            f.Update.Title = title;
            f.Update.Version = version;
            f.Update.Kind = kind;
            f.State = state;
            return f;
        }

        static VendorItem V(string id, string title, string version, UpdateKind kind)
        {
            VendorItem v = new VendorItem();
            v.Id = id; v.Title = title; v.Version = version; v.Kind = kind;
            return v;
        }

        static VendorReport R(Vendor vendor, string tool, params VendorItem[] items)
        {
            VendorReport r = new VendorReport();
            r.Vendor = vendor;
            r.ToolName = tool;
            r.Items.AddRange(items);
            return r;
        }

        static CompareContext Ctx(Vendor v, string tool)
        {
            CompareContext c = new CompareContext();
            c.Vendor = v;
            c.ToolName = tool;
            c.Now = new DateTime(2026, 3, 5, 10, 0, 0);
            return c;
        }

        static CompareRow Find(CompareResult r, string title)
        {
            foreach (CompareRow w in r.Rows) if (w.Title == title) return w;
            return null;
        }

        public static void TestMatchById()
        {
            List<UpdateFinding> f = new List<UpdateFinding>();
            f.Add(F("RYKP3", "Latitude 7440 System BIOS", "1.12.0", UpdateKind.Bios, UpdateState.Available));
            f.Add(F("NX92P", "Intel Wi-Fi 6E AX211", "23.60.0.5", UpdateKind.Driver, UpdateState.Available));
            VendorReport vr = R(Vendor.Dell, "Dell Command Update", V("rykp3", "Dell Latitude 7440 System BIOS", "1.12.0,A03", UpdateKind.Bios), V("NX92P", "Different words entirely", "23.60.0.5", UpdateKind.Driver));
            CompareResult r = VendorCompareEngine.Compare(vr, f, Ctx(Vendor.Dell, "Dell Command Update"));
            T.Equal(2, r.Both, "id: both match by id, case-insensitive");
            T.Equal(0, r.OnlyPatchVice + r.OnlyVendor + r.Different, "id: nothing else");
            T.Equal("PatchVice found 2, Dell Command Update found 2: 2 the same, 0 only PatchVice, 0 only Dell Command Update.", r.Summary, "id: summary");
        }

        public static void TestMatchHpSoftpaq()
        {
            List<UpdateFinding> f = new List<UpdateFinding>();
            f.Add(F("sp150988", "Intel Wi-Fi 6E AX211 Driver", "23.60.0.5", UpdateKind.Driver, UpdateState.Available));
            VendorReport vr = R(Vendor.HP, "HP Image Assistant", V("SP150988", "x", "23.60.0.5", UpdateKind.Driver));
            T.Equal(1, VendorCompareEngine.Compare(vr, f, Ctx(Vendor.HP, "HP Image Assistant")).Both, "hp: SP and sp match");
            vr = R(Vendor.HP, "HP Image Assistant", V("150988", "x", "23.60.0.5", UpdateKind.Driver));
            T.Equal(1, VendorCompareEngine.Compare(vr, f, Ctx(Vendor.HP, "HP Image Assistant")).Both, "hp: number without sp matches");
            T.Equal("150988", VendorCompareEngine.NormId("sp0150988", Vendor.HP), "hp: leading zeros go");
            T.Check(VendorCompareEngine.NormId("abc", Vendor.HP) == null, "hp: a non-number is no id");
            T.Equal("r1xku43w", VendorCompareEngine.NormId("R1XKU43W.xml", Vendor.Lenovo), "lenovo: id without .xml");
        }

        public static void TestMatchByTitle()
        {
            List<UpdateFinding> f = new List<UpdateFinding>();
            f.Add(F("A1", "Intel Management Engine Components Installer", "2442.8.6.0", UpdateKind.Driver, UpdateState.Available));
            f.Add(F("A2", "Dell Latitude 7440 System BIOS", "1.12.0", UpdateKind.Bios, UpdateState.Available));
            VendorReport vr = R(Vendor.Dell, "Dell Command Update",
                V("ZZ1", "Intel Management Engine Components Installer", "2442.8.6.0", UpdateKind.Driver),
                V("ZZ2", "Latitude 7440 System BIOS", "1.12.0", UpdateKind.Bios));
            CompareResult r = VendorCompareEngine.Compare(vr, f, Ctx(Vendor.Dell, "Dell Command Update"));
            T.Equal(2, r.Both, "title: same words or the shorter inside the longer (3 words)");
            // Two different Intel drivers do not match.
            f.Clear();
            f.Add(F("B1", "Intel Wi-Fi 7260 Driver", "1.0.0", UpdateKind.Driver, UpdateState.Available));
            vr = R(Vendor.Dell, "Dell Command Update", V("ZZ3", "Intel Wi-Fi 9260 Driver", "1.0.0", UpdateKind.Driver));
            r = VendorCompareEngine.Compare(vr, f, Ctx(Vendor.Dell, "Dell Command Update"));
            T.Equal(0, r.Both, "title: a different model number does not match");
            T.Equal(1, r.OnlyPatchVice, "title: so each is alone");
            T.Equal(1, r.OnlyVendor, "title: so each is alone (vendor)");
        }

        public static void TestDifferentVersion()
        {
            List<UpdateFinding> f = new List<UpdateFinding>();
            f.Add(F("R1", "BIOS Alpha", "1.12.0", UpdateKind.Bios, UpdateState.Available));
            f.Add(F("R2", "Driver Beta", "2.0.0", UpdateKind.Driver, UpdateState.Available));
            f.Add(F("R3", "Driver Gamma", "A05", UpdateKind.Driver, UpdateState.Available));
            VendorReport vr = R(Vendor.Dell, "Dell Command Update", V("R1", "BIOS Alpha", "1.14.0", UpdateKind.Bios), V("R2", "Driver Beta", "1.9.0", UpdateKind.Driver), V("R3", "Driver Gamma", "2.1", UpdateKind.Driver));
            CompareResult r = VendorCompareEngine.Compare(vr, f, Ctx(Vendor.Dell, "Dell Command Update"));
            T.Equal(3, r.Different, "different: three");
            T.Check(Find(r, "BIOS Alpha").Reason.Contains("lists a newer version") && Find(r, "BIOS Alpha").Reason.Contains("never goes back"), "different: tool newer, the never-older rule is named");
            T.Check(Find(r, "Driver Beta").Reason.Contains("PatchVice's catalog has a newer version"), "different: PatchVice newer");
            T.Check(Find(r, "Driver Gamma").Reason.Contains("written differently"), "different: not comparable");
            T.Equal("PatchVice found 3, Dell Command Update found 3: 0 the same, 3 with a different version, 0 only PatchVice, 0 only Dell Command Update.", r.Summary, "different: summary names them");
            T.Check(VendorCompareEngine.SameVersion("1.12", "1.12.0") == true, "same version: 1.12 is 1.12.0");
        }

        public static void TestOnlyVendorReasons()
        {
            List<UpdateFinding> f = new List<UpdateFinding>();
            UpdateFinding older = F("U1", "Audio Driver", "6.0.1", UpdateKind.Driver, UpdateState.UpToDate); older.InstalledVersion = "6.0.9";
            UpdateFinding rule = F("U2", "Chipset Driver", "10.1.0", UpdateKind.Driver, UpdateState.UpToDate); rule.InstalledVersion = "10.1.0";
            UpdateFinding na = F("U3", "Thunderbolt Controller", "1.0", UpdateKind.Firmware, UpdateState.NotApplicable); na.Reason = "No Thunderbolt 4 controller in this PC.";
            UpdateFinding unk = F("U4", "Touchpad Driver", "3.0", UpdateKind.Driver, UpdateState.Unknown);
            f.Add(older); f.Add(rule); f.Add(na); f.Add(unk);
            CompareContext ctx = Ctx(Vendor.Dell, "Dell Command Update");
            ctx.AllowsKind = delegate (UpdateKind k) { return k != UpdateKind.Software && k != UpdateKind.Bios; };
            ctx.Holds.Add("Held Driver");
            VendorReport vr = R(Vendor.Dell, "Dell Command Update",
                V("U1", "Audio Driver", "6.0.1", UpdateKind.Driver),
                V("U2", "Chipset Driver", "10.1.0", UpdateKind.Driver),
                V("U3", "Thunderbolt Controller", "1.0", UpdateKind.Firmware),
                V("U4", "Touchpad Driver", "3.0", UpdateKind.Driver),
                V("X5", "Dell Optimizer", "6.1", UpdateKind.Software),
                V("X6", "System BIOS", "1.0", UpdateKind.Bios),
                V("X7", "Held Driver Pack", "2.0", UpdateKind.Driver),
                V("X8", "Mystery Driver", "9.9", UpdateKind.Driver));
            CompareResult r = VendorCompareEngine.Compare(vr, f, ctx);
            T.Equal(8, r.OnlyVendor, "reasons: all eight are only the tool");
            T.Check(Find(r, "Audio Driver").Reason.Contains("never installs an older version"), "reasons: never-older rule");
            T.Check(Find(r, "Chipset Driver").Reason.Contains("detection rule says it is already installed"), "reasons: detection rule");
            T.Check(Find(r, "Thunderbolt Controller").Reason.Contains("not for this PC's hardware") && Find(r, "Thunderbolt Controller").Reason.Contains("No Thunderbolt 4"), "reasons: not applicable with the rule's words");
            T.Check(Find(r, "Touchpad Driver").Reason.Contains("cannot tell which version"), "reasons: unknown");
            T.Check(Find(r, "Dell Optimizer").Reason.Contains("Software updates are turned off for PatchVice by policy"), "reasons: AllowedKinds");
            T.Check(Find(r, "System BIOS").Reason.Contains("BIOS updates are turned off"), "reasons: BIOS policy");
            T.Check(Find(r, "Held Driver Pack").Reason.Contains("hold"), "reasons: hold");
            T.Check(Find(r, "Mystery Driver").Reason.Contains("not in the Dell catalog"), "reasons: not in the catalog");
        }

        public static void TestUpToDateNewerVendor()
        {
            List<UpdateFinding> f = new List<UpdateFinding>();
            UpdateFinding u = F("U1", "Audio Driver", "6.0.9", UpdateKind.Driver, UpdateState.UpToDate); u.InstalledVersion = "6.0.9";
            f.Add(u);
            VendorReport vr = R(Vendor.Dell, "Dell Command Update", V("U1", "Audio Driver", "6.1.0", UpdateKind.Driver));
            CompareResult r = VendorCompareEngine.Compare(vr, f, Ctx(Vendor.Dell, "Dell Command Update"));
            T.Check(r.Rows[0].Reason.Contains("nothing newer") && r.Rows[0].Reason.Contains("6.1.0"), "reasons: the tool has a newer one than the catalog");
        }

        public static void TestOnlyPatchVice()
        {
            List<UpdateFinding> f = new List<UpdateFinding>();
            f.Add(F("P1", "Fresh Driver", "1.0", UpdateKind.Driver, UpdateState.Available));
            f.Add(F("P2", "Firmware Thing", "1.0", UpdateKind.Firmware, UpdateState.Available));
            f.Add(F("P3", "Held One", "1.0", UpdateKind.Driver, UpdateState.Available));
            UpdateFinding pend = F("P4", "Pending", "1.0", UpdateKind.Driver, UpdateState.Available); pend.RestartPending = true;
            f.Add(pend);
            f.Add(F("P5", "Not counted", "1.0", UpdateKind.Driver, UpdateState.UpToDate));
            CompareContext ctx = Ctx(Vendor.HP, "HP Image Assistant");
            ctx.AllowsKind = delegate (UpdateKind k) { return k != UpdateKind.Firmware; };
            ctx.Holds.Add("P3");
            CompareResult r = VendorCompareEngine.Compare(R(Vendor.HP, "HP Image Assistant"), f, ctx);
            T.Equal(3, r.PatchViceCount, "only PatchVice: three are available (a pending restart and up to date do not count)");
            T.Equal(3, r.OnlyPatchVice, "only PatchVice: three rows");
            T.Check(Find(r, "Fresh Driver").Reason.Contains("HP Image Assistant did not list it"), "only PatchVice: plain reason");
            T.Check(Find(r, "Firmware Thing").Reason.Contains("Firmware updates are turned off by policy"), "only PatchVice: policy");
            T.Check(Find(r, "Held One").Reason.Contains("hold"), "only PatchVice: hold");
        }

        public static void TestSummaryExample()
        {
            List<UpdateFinding> f = new List<UpdateFinding>();
            List<VendorItem> items = new List<VendorItem>();
            for (int i = 0; i < 11; i++)
            {
                f.Add(F("S" + i, "Same item " + i + " thing", "1.0", UpdateKind.Driver, UpdateState.Available));
                items.Add(V("S" + i, "Same item " + i + " thing", "1.0", UpdateKind.Driver));
            }
            for (int i = 0; i < 3; i++) f.Add(F("P" + i, "Only PV " + i + " item", "1.0", UpdateKind.Driver, UpdateState.Available));
            items.Add(V("Z1", "Vendor only widget", "2.0", UpdateKind.Software));
            VendorReport vr = R(Vendor.Dell, "Dell Command Update", items.ToArray());
            CompareResult r = VendorCompareEngine.Compare(vr, f, Ctx(Vendor.Dell, "Dell Command Update"));
            T.Equal("PatchVice found 14, Dell Command Update found 12: 11 the same, 3 only PatchVice, 1 only Dell Command Update.", r.Summary, "summary: the example of the brief");
            T.Equal(CompareStatus.OnlyVendor, r.Rows[0].Status, "order: what differs comes first");
            T.Equal(CompareStatus.OnlyPatchVice, r.Rows[1].Status, "order: only PatchVice after only the tool");
            T.Equal(CompareStatus.Both, r.Rows[r.Rows.Count - 1].Status, "order: the same last");
        }

        public static void TestDuplicatesAndNulls()
        {
            List<UpdateFinding> f = new List<UpdateFinding>();
            f.Add(null);
            f.Add(new UpdateFinding());
            f.Add(F("D1", "Dup Item Here", "1.0", UpdateKind.Driver, UpdateState.Available));
            VendorReport vr = R(Vendor.Dell, "Dell Command Update", V("D1", "Dup Item Here", "1.0", UpdateKind.Driver), V("D1", "Dup Item Here", "1.0", UpdateKind.Driver), null);
            CompareResult r = VendorCompareEngine.Compare(vr, f, null);
            T.Equal(1, r.VendorCount, "dups: the same id and version counts once");
            T.Equal(1, r.Both, "dups: one match");
            CompareResult none = VendorCompareEngine.Compare(null, null, null);
            T.Equal(0, none.Rows.Count, "null: nothing, no crash");
        }

        public static void TestHistoryOnly()
        {
            List<UpdateFinding> f = new List<UpdateFinding>();
            f.Add(F("L1", "Some Lenovo Driver", "1.0", UpdateKind.Driver, UpdateState.Available));
            VendorReport vr = R(Vendor.Lenovo, "Lenovo System Update", V("a", "old package", "1", UpdateKind.Driver), V("b", "older package", "1", UpdateKind.Driver));
            vr.HistoryOnly = true;
            CompareResult r = VendorCompareEngine.Compare(vr, f, Ctx(Vendor.Lenovo, "Lenovo System Update"));
            T.Check(r.HistoryOnly && r.VendorCount == 0, "history: no vendor list");
            T.Check(r.Summary.Contains("cannot list what it would install") && r.Summary.Contains("installed 2 packages earlier"), "history: summary says so");
            T.Equal(1, r.OnlyPatchVice, "history: PatchVice's item is listed");
            T.Check(r.Rows[0].Reason.StartsWith("Not compared", StringComparison.Ordinal), "history: the row says not compared");
        }

        static CompareResult Sample()
        {
            List<UpdateFinding> f = new List<UpdateFinding>();
            f.Add(F("A1", "=HYPERLINK(\"http://evil\")", "1.0", UpdateKind.Driver, UpdateState.Available));
            f.Add(F("A2", "Title with <script>alert(1)</script> & \"quotes\"", "2.0", UpdateKind.Driver, UpdateState.Available));
            VendorReport vr = R(Vendor.Dell, "Dell Command Update", V("A2", "x", "2.1", UpdateKind.Driver), V("Q9", "Item, with comma", "1", UpdateKind.Driver));
            return VendorCompareEngine.Compare(vr, f, Ctx(Vendor.Dell, "Dell Command Update"));
        }

        public static void TestCsv()
        {
            string csv = VendorCompareEngine.Csv(Sample());
            string[] lines = csv.Split(new string[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
            T.Equal(4, lines.Length, "csv: header and three rows");
            T.Check(lines[0].StartsWith("Result,Update,Kind,PatchVice id,PatchVice version,Dell Command Update id", StringComparison.Ordinal), "csv: header");
            T.Check(csv.Contains("'=HYPERLINK") && !csv.Contains(",=HYPERLINK"), "csv: a formula cannot start a cell");
            T.Check(csv.Contains("\"Item, with comma\""), "csv: a comma is quoted");
            T.Check(csv.Contains("Only Dell Command Update"), "csv: result words");
        }

        public static void TestHtml()
        {
            CompareResult r = Sample();
            string html = VendorCompareEngine.Html(r, "Latitude 7440 <test>", "1.4.0");
            string lower = html.ToLowerInvariant();
            T.Check(!lower.Contains("<script"), "html: no script element");
            T.Check(!lower.Contains("javascript:") && !lower.Contains("onclick") && !lower.Contains("onerror") && !lower.Contains("<img") && !lower.Contains("<link") && !lower.Contains("href=") && !lower.Contains("src="), "html: no script hooks, links or pictures");
            T.Check(lower.Contains("<style>") && lower.Contains("</html>"), "html: inline style, a whole page");
            T.Check(html.Contains("&lt;script&gt;alert(1)&lt;/script&gt;"), "html: the title is encoded");
            T.Check(html.Contains("Latitude 7440 &lt;test&gt;"), "html: the PC label is encoded");
            T.Check(html.Contains(WebUtilityEncode(r.Summary)), "html: the summary is there");
            T.Check(html.Contains("Only Dell Command Update"), "html: result chips");
        }

        static string WebUtilityEncode(string s) { return System.Net.WebUtility.HtmlEncode(s); }

        public static void TestJson()
        {
            string j = VendorCompareEngine.Json(Sample(), "1.4.0", new DateTime(2026, 3, 5, 10, 0, 0));
            Dictionary<string, object> d = Json.Parse(j) as Dictionary<string, object>;
            T.Check(d != null, "json: parses");
            T.Equal("Dell", Json.Get(d, "vendor"), "json: vendor");
            Dictionary<string, object> c = Json.Get(d, "counts") as Dictionary<string, object>;
            T.Equal(1L, Json.Long(Json.Get(c, "onlyPatchVice")), "json: counts");
            List<object> rows = Json.Get(d, "rows") as List<object>;
            T.Equal(3, rows.Count, "json: rows");
        }

        public static void TestPolicyGetters()
        {
            Func<string, object> old = Policy.Source;
            try
            {
                Policy.Source = delegate (string n) { return null; };
                T.Check(Policy.CompareHpiaPath == null, "policy: no HPIA path by default");
                T.Check(!Policy.SwitchDisableServices, "policy: services are not touched by default");
                Policy.Source = delegate (string n) { return n == "CompareHpiaPath" ? (object)"  \"D:\\Tools\\HPIA\"  " : n == "SwitchDisableServices" ? (object)1 : null; };
                T.Equal(@"D:\Tools\HPIA", Policy.CompareHpiaPath, "policy: HPIA path trimmed");
                T.Check(Policy.SwitchDisableServices, "policy: services switch on");
                Policy.Source = delegate (string n) { return n == "CompareHpiaPath" ? (object)"C:\\x\u0001y" : n == "SwitchDisableServices" ? (object)"1" : null; };
                T.Check(Policy.CompareHpiaPath == null, "policy: a control character voids the path");
                T.Check(!Policy.SwitchDisableServices, "policy: a string 1 is not the DWORD");
                Policy.Source = delegate (string n) { return n == "CompareHpiaPath" ? (object)(new string('a', 300)) : null; };
                T.Check(Policy.CompareHpiaPath == null, "policy: too long");
            }
            finally { Policy.Source = old; }
        }
    }
}
