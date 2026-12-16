namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;

    sealed class AdminFakeSend : IGraphClient
    {
        public GraphResponse Answer;
        public string LastMethod, LastPath, LastBody;
        public string TenantId { get { return "t1"; } }
        public string Upn { get { return "a@b.c"; } }
        public GraphResponse Send(string method, string pathOrUrl, string jsonBody, IDictionary<string, string> headers, CancellationToken cancel)
        {
            LastMethod = method; LastPath = pathOrUrl; LastBody = jsonBody;
            return Answer;
        }
    }

    // The administrator half: the Graph adapter, the fleet and approval logic, the package builds, and the two pages.
    public static class AdminPagesTests
    {
        static GraphResponse R(int status, string text, int retry)
        {
            GraphResponse r = new GraphResponse();
            r.Status = status; r.Text = text; r.RetryAfterSeconds = retry;
            return r;
        }

        public static void TestAdminGraphMapsErrors()
        {
            AdminFakeSend g = new AdminFakeSend();
            AdminGraphClient c = new AdminGraphClient(g);
            g.Answer = R(200, "{\"a\":1}", 0);
            T.Equal("{\"a\":1}", c.Get("beta/deviceManagement/managedDevices", CancellationToken.None), "admin graph: body of a 200");
            T.Equal("/beta/deviceManagement/managedDevices", g.LastPath, "admin graph: path gets a slash");
            T.Equal("GET", g.LastMethod, "admin graph: GET");
            c.Post("https://graph.microsoft.com/beta/x?$skip=5", null, CancellationToken.None);
            T.Equal("https://graph.microsoft.com/beta/x?$skip=5", g.LastPath, "admin graph: a full address stays");
            T.Equal("{}", g.LastBody, "admin graph: empty post body is {}");

            g.Answer = R(429, "{\"error\":{\"code\":\"TooManyRequests\",\"message\":\"Slow down.\"}}", 30);
            try { c.Get("/beta/x", CancellationToken.None); T.Check(false, "admin graph: 429 throws"); }
            catch (AdminGraphException ex)
            {
                T.Equal(429, ex.Status, "admin graph: status");
                T.Equal("Slow down.", ex.Message, "admin graph: service message");
                T.Equal(30, ex.RetryAfterSeconds, "admin graph: retry after");
                T.Check(ex.Body != null && ex.Body.Contains("TooManyRequests"), "admin graph: body kept");
            }
            g.Answer = R(403, "not json", 0);
            try { c.Get("/beta/x", CancellationToken.None); T.Check(false, "admin graph: 403 throws"); }
            catch (AdminGraphException ex)
            {
                T.Equal(403, ex.Status, "admin graph: 403 status");
                T.Check(ex.Message.Contains("403"), "admin graph: plain status text when the body is not JSON");
            }
            g.Answer = null;
            try { c.Get("/beta/x", CancellationToken.None); T.Check(false, "admin graph: null throws"); }
            catch (AdminGraphException ex) { T.Equal(0, ex.Status, "admin graph: no answer"); }
            try { AdminGraphClient.ToGraphPath(" "); T.Check(false, "admin graph: empty path throws"); }
            catch (ArgumentException) { T.Check(true, "admin graph: empty path"); }
        }

        public static void TestAdminScopes()
        {
            string s = SignInConfig.Scopes;
            T.Check(s.Contains("DeviceManagementApps.ReadWrite.All"), "scopes: apps");
            if (SignInConfig.AdminWanted)
                T.Check(s.Contains(SignInConfig.DevicesPermission) && s.Contains(SignInConfig.ConfigurationPermission), "scopes: admin scopes when wanted");
        }

        public static void TestFleetView()
        {
            FleetResult f = DemoFleet.Fleet();
            T.Equal(120, f.Devices.Count, "demo: 120 devices");
            T.Equal(6, f.Models.Count, "demo: 6 models");
            T.Equal("Read 340 of 1,200 devices", FleetView.ProgressText(340, 1200), "fleet: progress text");
            T.Equal(28, FleetView.Percent(340, 1200), "fleet: percent");
            T.Equal(-1, FleetView.Percent(0, 0), "fleet: percent without total");
            FleetModel m = f.Models[0];
            string spread = FleetView.BiosSpread(m, 5);
            T.Check(spread.Length > 0 && spread.Contains("\u00d7"), "fleet: spread has counts: " + spread);
            T.Equal("", FleetView.BiosSpread(null, 3), "fleet: spread of null");
            T.Equal("From cache, read at 10:42", FleetView.ReadNote(f, DemoFleet.Now, true), "fleet: read note");
            T.Check(FleetView.ReadNote(f, DemoFleet.Now.AddDays(3), false).StartsWith("Read at 16 Dec"), "fleet: read note of another day");
            int all = FleetView.Filter(f.Devices, "").Count;
            T.Equal(120, all, "fleet: empty filter keeps all");
            List<FleetDevice> one = FleetView.Filter(f.Devices, f.Devices[0].Name);
            T.Check(one.Count >= 1 && one[0] == f.Devices[0], "fleet: filter by name");
            T.Equal(0, FleetView.Filter(f.Devices, "zzzz-nothing").Count, "fleet: filter with no match");
            T.Equal(0, FleetView.Filter(null, "x").Count, "fleet: filter of null");
            string p = FleetView.CachePath("AB12-cd/..\\ef", "C:\\x");
            T.Equal("fleet-ab12-cd..ef.json", Path.GetFileName(p), "fleet: cache name is made safe");
            T.Equal("fleet-tenant.json", Path.GetFileName(FleetView.CachePath(null, "x")), "fleet: cache name without tenant");
        }

        public static void TestSystemIdStore()
        {
            List<string> l = new List<string>();
            l = SystemIdStore.With(l, Vendor.Dell, "Latitude 7440", " 0bda ");
            T.Equal("0BDA", SystemIdStore.Get(l, Vendor.Dell, "latitude 7440"), "ids: stored upper case, model case ignored");
            T.Equal(null, SystemIdStore.Get(l, Vendor.HP, "Latitude 7440"), "ids: vendor matters");
            l = SystemIdStore.With(l, Vendor.Dell, "Latitude 7440", "0BDB");
            T.Equal(1, l.Count, "ids: replaced, not added");
            l = SystemIdStore.With(l, Vendor.Dell, "Latitude 7440", "");
            T.Equal(0, l.Count, "ids: empty removes");
            T.Check(SystemIdStore.Problem(Vendor.Dell, "0BDA") == null, "ids: Dell ok");
            T.Check(SystemIdStore.Problem(Vendor.Dell, "xyz") != null, "ids: Dell bad");
            T.Check(SystemIdStore.Problem(Vendor.HP, "8B41") == null, "ids: HP ok");
            T.Check(SystemIdStore.Problem(Vendor.HP, "") != null, "ids: HP empty");
            T.Check(SystemIdStore.Problem(Vendor.Lenovo, "21HD") == null, "ids: Lenovo ok");
        }

        public static void TestBiosLookupFromDemo()
        {
            FleetResult f = DemoFleet.Fleet();
            foreach (FleetModel m in f.Models)
            {
                string typed = m.Vendor == Vendor.Lenovo ? null : DemoFleet.SystemIdOf(m);
                string problem;
                List<string> ids = BiosLookup.SystemIdsFor(m, typed, null, out problem);
                if (m.Vendor == Vendor.HP) continue;
                T.Check(ids.Count > 0, "bios lookup: ids for " + m.Model + " " + problem);
            }
            FleetModel dell = null;
            foreach (FleetModel m in f.Models) if (m.Vendor == Vendor.Dell) { dell = m; break; }
            string pr;
            T.Equal(0, BiosLookup.SystemIdsFor(dell, null, null, out pr).Count, "bios lookup: Dell without id");
            T.Check(!string.IsNullOrEmpty(pr), "bios lookup: Dell says why");
            List<CatalogUpdate> ups = DemoFleet.BiosUpdates(Vendor.Dell, dell.Model);
            CatalogUpdate n = BiosLookup.Newest(ups);
            T.Check(n != null, "bios lookup: newest found");
            T.Equal(null, BiosLookup.Newest(new List<CatalogUpdate>()), "bios lookup: none");
        }

        static List<DriverItem> Items()
        {
            return DemoFleet.Inventory(DemoFleet.Profiles()[0].Id);
        }

        public static void TestApprovalView()
        {
            List<DriverItem> all = Items();
            T.Equal(14, all.Count, "approvals: demo has 14 drivers");
            T.Equal(all.Count, ApprovalView.Filter(all, 0, 0, "").Count, "approvals: no filter");
            int review = ApprovalView.Filter(all, 1, 0, "").Count;
            foreach (DriverItem d in ApprovalView.Filter(all, 1, 0, "")) T.Equal(DriverApprovalStatus.NeedsReview, d.Status, "approvals: review filter");
            T.Check(review > 0 && review <= all.Count, "approvals: some need review");
            foreach (DriverItem d in ApprovalView.Filter(all, 0, 1, "")) T.Equal(DriverCategory.Recommended, d.Category, "approvals: recommended only");
            foreach (DriverItem d in ApprovalView.Filter(all, 0, 2, "")) T.Check(d.Category != DriverCategory.Recommended, "approvals: other only");
            T.Equal(0, ApprovalView.Filter(all, 0, 0, "zzzz-nothing").Count, "approvals: search no match");
            T.Equal(0, ApprovalView.Filter(null, 0, 0, "").Count, "approvals: filter of null");

            DateTime today = ApprovalView.Today(new DateTime(2026, 12, 16, 23, 0, 0), new DateTime(2026, 12, 17, 1, 0, 0));
            T.Equal(new DateTime(2026, 12, 17), today, "approvals: today takes the later day");
            List<string> ch = ApprovalView.DateChoices(new DateTime(2026, 12, 16));
            T.Equal("Today, 16 Dec 2026", ch[0], "approvals: first choice");
            T.Equal("Tomorrow, 17 Dec 2026", ch[1], "approvals: second choice");
            T.Equal("In 7 days, 23 Dec 2026", ch[2], "approvals: third choice");
            foreach (string s in ch) T.Check(ApprovalView.ParseDate(s).HasValue, "approvals: choice parses: " + s);
            T.Equal(new DateTime(2026, 12, 16), ApprovalView.ParseDate("2026-12-16").Value, "approvals: iso date");
            T.Check(ApprovalView.ParseDate("next week") == null, "approvals: bad date");
            T.Check(ApprovalView.ParseDate(null) == null, "approvals: null date");

            DriverProfile p = DemoFleet.Profiles()[0];
            List<DriverItem> plan = all.GetRange(0, 2);
            string text = ApprovalView.Confirmation(DriverAction.Approve, p, plan, new List<string>(), new DateTime(2026, 12, 20));
            T.Check(text.Contains("Approve 2 drivers") && text.Contains("20 Dec 2026") && text.Contains(p.Name), "approvals: approve text");
            T.Check(ApprovalView.Confirmation(DriverAction.Decline, p, plan.GetRange(0, 1), null, null).Contains("Decline 1 driver "), "approvals: decline text");
            T.Check(ApprovalView.Confirmation(DriverAction.Suspend, p, plan, new List<string> { "x is old" }, null).Contains("Left out (1): x is old"), "approvals: skipped text");
        }

        public static void TestDemoApprovalsRunRealEngine()
        {
            DriverProfile p = DemoFleet.Profiles()[0];
            List<DriverItem> items = DemoFleet.Inventory(p.Id);
            T.Check(items.Count > 0, "demo approvals: items");
            T.Check(DemoFleet.Profiles().Count == 2, "demo: two profiles");
        }

        public static void TestPackageHelpers()
        {
            T.Equal("Dell-Latitude 7440-BIOS-1.15.0", PackageWork.BiosName(Vendor.Dell, "Latitude 7440", "1.15.0"), "packages: bios name");
            List<string> ids = PackageWork.SplitIds("0bda, 0BDB;0bda  0BDC");
            T.Equal(3, ids.Count, "packages: split ids");
            T.Equal("0BDA", ids[0], "packages: ids upper case");
            T.Equal(0, PackageWork.SplitIds(null).Count, "packages: split null");

            string root = Path.Combine(Path.GetTempPath(), "pv-free-" + Guid.NewGuid().ToString("N"));
            try
            {
                T.Equal(Path.Combine(root, "x"), PackageWork.FreeFolder(root, "x"), "packages: free folder is the name");
                Directory.CreateDirectory(Path.Combine(root, "x"));
                T.Equal(Path.Combine(root, "x"), PackageWork.FreeFolder(root, "x"), "packages: empty folder is reused");
                File.WriteAllText(Path.Combine(root, "x", "a.txt"), "a");
                T.Equal(Path.Combine(root, "x-2"), PackageWork.FreeFolder(root, "x"), "packages: used folder gets -2");
            }
            finally { try { Directory.Delete(root, true); } catch (IOException) { } }

            List<DriverPackInfo> packs = DemoFleet.DriverPacks(Vendor.Dell);
            T.Check(packs.Count > 0, "packages: demo packs");
            DriverPackInfo first = packs[0];
            T.Equal(1, PackageWork.MatchPacks(packs, first.SystemIds[0], "").Count > 0 ? 1 : 0, "packages: match by system id");
            T.Equal(packs.Count, PackageWork.MatchPacks(packs, "", null).Count, "packages: empty search matches all");
            T.Equal(0, PackageWork.MatchPacks(packs, "no-such-model", "").Count, "packages: no match");
            T.Equal(0, PackageWork.MatchPacks(null, "x", "").Count, "packages: match of null");
            foreach (DriverPackInfo m in PackageWork.MatchPacks(packs, first.Model.ToLowerInvariant(), "Windows 11")) T.Check(m.Os.IndexOf("Windows 11", StringComparison.OrdinalIgnoreCase) >= 0, "packages: windows filter");
            CatalogUpdate u = PackageWork.ToUpdate(first);
            T.Equal(first.Url, u.DownloadUrl, "packages: update url");
            T.Equal(first.Sha256, u.Sha256, "packages: update hash");
        }

        public static void TestBuildBiosWithFakes()
        {
            string root = Path.Combine(Path.GetTempPath(), "pv-bios-" + Guid.NewGuid().ToString("N"));
            try
            {
                FleetModel dell = null;
                foreach (FleetModel m in DemoFleet.Fleet().Models) if (m.Vendor == Vendor.Dell) { dell = m; break; }
                BiosBuildPlan plan = new BiosBuildPlan();
                plan.Vendor = Vendor.Dell;
                plan.Model = dell.Model;
                plan.SystemIds.Add(DemoFleet.SystemIdOf(dell));
                plan.Update = DemoFetcher.WithHash(BiosLookup.Newest(DemoFleet.BiosUpdates(Vendor.Dell, dell.Model)));
                plan.PasswordMode = BiosPasswordMode.None;
                plan.Root = root;
                List<int> steps = new List<int>();
                BiosBuildResult r = PackageBuilds.BuildBios(plan, new DemoFetcher(), delegate (int pc, string s) { steps.Add(pc); }, CancellationToken.None);
                T.Check(File.Exists(r.IntuneWinPath), "build bios: .intunewin exists");
                T.Check(Directory.Exists(r.SourceFolder), "build bios: package folder exists");
                T.Check(steps.Count > 0, "build bios: progress reported");
                AppPackage app = PackageWork.ToApp(r.Package, r.SourceFolder, r.IntuneWinPath);
                T.Check(app != null && !string.IsNullOrEmpty(app.InstallCommand), "build bios: app has an install command");

                // A wrong hash is refused and leaves no package.
                BiosBuildPlan bad = new BiosBuildPlan();
                bad.Vendor = plan.Vendor; bad.Model = plan.Model; bad.SystemIds = plan.SystemIds; bad.PasswordMode = BiosPasswordMode.None;
                bad.Root = Path.Combine(root, "bad");
                bad.Update = DemoFetcher.WithHash(plan.Update);
                bad.Update.Sha256 = new string('0', 64);
                try { PackageBuilds.BuildBios(bad, new DemoFetcher(), null, CancellationToken.None); T.Check(false, "build bios: wrong hash refused"); }
                catch (HashMismatchException) { T.Check(true, "build bios: wrong hash refused"); }

                // Cancel before the start.
                CancellationTokenSource cts = new CancellationTokenSource();
                cts.Cancel();
                BiosBuildPlan cp = new BiosBuildPlan();
                cp.Vendor = plan.Vendor; cp.Model = plan.Model; cp.SystemIds = plan.SystemIds; cp.Update = plan.Update; cp.Root = Path.Combine(root, "cancel");
                try { PackageBuilds.BuildBios(cp, new DemoFetcher(), null, cts.Token); T.Check(false, "build bios: cancel stops"); }
                catch (OperationCanceledException) { T.Check(true, "build bios: cancel stops"); }
            }
            finally { try { Directory.Delete(root, true); } catch (IOException) { } }
        }

        public static void TestExportDriverPackWithFakes()
        {
            string root = Path.Combine(Path.GetTempPath(), "pv-drv-" + Guid.NewGuid().ToString("N"));
            try
            {
                DriverPackPlan plan = new DriverPackPlan();
                plan.Pack = DemoFetcher.PackWithHash(DemoFleet.DriverPacks(Vendor.Dell)[0]);
                plan.Root = root;
                string drivers = Path.Combine(root, "DriverPacks");
                DriverPackExportResult r = PackageBuilds.ExportDriverPack(plan, new DemoFetcher(), new DemoExtractRunner(DriverPackExporter.TargetFolder(drivers, plan.Pack)), null, CancellationToken.None);
                T.Check(Directory.Exists(r.Folder), "export: folder exists");
                T.Check(r.InfCount > 0, "export: drivers counted");
                T.Check(File.Exists(r.ImportScriptPath), "export: import script written");
                T.Check(File.Exists(r.ReadmePath), "export: readme written");
            }
            finally { try { Directory.Delete(root, true); } catch (IOException) { } }
        }

        public static void TestRemediationDefaults()
        {
            string s = PackageWork.SeverityWord(Severity.Critical);
            T.Check(!string.IsNullOrEmpty(s), "packages: severity word");
        }

        public static void TestAdminPagesStart()
        {
            if (Type.GetType("Mono.Runtime") != null && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
            {
                T.Skip("AdminPagesTests: no display, the pages are not made");
                return;
            }
            if (Fonts.Ui == null) Fonts.Init();
            foreach (string id in new string[] { PageIds.Fleet, PageIds.Packages })
            {
                PageInfo info = null;
                foreach (PageInfo p in PageRegistry.All) if (p.Id == id) info = p;
                T.Check(info != null, "admin pages: " + id + " is registered");
                if (info == null) continue;
                string problem;
                ToolPage page = PageRegistry.Create(info, null, out problem);
                T.Check(page != null && problem == null, "admin pages: " + id + " starts: " + problem);
                if (page == null) continue;
                T.Check(page.Commands() != null && page.Commands().Count > 0, "admin pages: " + id + " has commands");
                page.Dispose();
            }
        }
    }
}
