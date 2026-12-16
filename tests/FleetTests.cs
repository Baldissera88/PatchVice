namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;

    public static class FleetTests
    {
        static readonly Action<int> NoSleep = delegate (int s) { };

        static string Guid(int n) { return n.ToString("D8") + "-0000-0000-0000-000000000000"; }

        // A tenant of count Dell devices (one list page per 999), with a BIOS version per device taken from the map.
        static FakeGraph Tenant(int count, Dictionary<string, string> bios, Func<string, int> statusFor)
        {
            FakeGraph g = new FakeGraph();
            g.Handler = delegate (string m, string p, string b)
            {
                if (m == "GET")
                {
                    List<object> vals = new List<object>();
                    for (int i = 0; i < count; i++)
                        vals.Add(new AdminJsonObject().Add("id", Guid(i)).Add("deviceName", "PC" + i).Add("manufacturer", "Dell Inc.").Add("model", "Latitude 7440").Add("lastSyncDateTime", "2026-12-15T08:30:00Z"));
                    return new AdminJsonObject().Add("value", vals).ToString();
                }
                List<object> rs = AdminJson.Arr(AdminJson.Get(AdminJson.Obj(AdminJson.Parse(b)), "requests"));
                if (rs.Count > 20) throw new Exception("batch too big");
                List<object> outp = new List<object>();
                foreach (object o in rs)
                {
                    Dictionary<string, object> r = AdminJson.Obj(o);
                    string url = AdminJson.Str(r, "url");
                    string id = url.Substring(url.LastIndexOf('/') + 1, 36);
                    int st = statusFor == null ? 200 : statusFor(id);
                    string v;
                    bios.TryGetValue(id, out v);
                    AdminJsonObject body = st == 200
                        ? new AdminJsonObject().Add("id", id).Add("hardwareInformation", new AdminJsonObject().Add("systemManagementBIOSVersion", v))
                        : new AdminJsonObject().Add("error", new AdminJsonObject().Add("message", "boom"));
                    outp.Add(new AdminJsonObject().Add("id", AdminJson.Str(r, "id")).Add("status", st).Add("body", body));
                }
                return new AdminJsonObject().Add("responses", outp).ToString();
            };
            return g;
        }

        public static void TestReadGroupsModels()
        {
            // The fixtures: 2 Dell, 1 HP, 2 Lenovo, 1 virtual machine.
            FakeGraph g = new FakeGraph();
            g.Handler = delegate (string m, string p, string b)
            {
                if (m == "GET") return p.Contains("skiptoken=page2") ? AdminKit.Fixture("managed-devices-2.json") : AdminKit.Fixture("managed-devices-1.json");
                string full = AdminKit.Fixture("batch-response.json");
                // Answer by the ids asked for, in the order of the fixture (ids 0..3 are devices 1-4; the rest get nothing).
                Dictionary<string, AdminBatchItem> map = AdminGraphSession.ParseBatch(full);
                List<object> outp = new List<object>();
                foreach (object o in AdminJson.Arr(AdminJson.Get(AdminJson.Obj(AdminJson.Parse(b)), "requests")))
                {
                    string url = AdminJson.Str(AdminJson.Obj(o), "url");
                    string id = url.Substring(url.LastIndexOf('/') + 1, 36);
                    string n = id[0] == '1' ? "0" : id[0] == '2' ? "1" : id[0] == '3' ? "2" : id[0] == '4' ? "3" : "4";
                    outp.Add(new AdminJsonObject().Add("id", AdminJson.Str(AdminJson.Obj(o), "id")).Add("status", map[n].Status).Add("body", map[n].Body));
                }
                return new AdminJsonObject().Add("responses", outp).ToString();
            };
            List<int> prog = new List<int>();
            FleetResult r = FleetReader.Read(g, new FleetOptions { Sleep = NoSleep }, delegate (int d, int t) { prog.Add(d); }, CancellationToken.None);
            AdminKit.Eq(6, r.Devices.Count, "devices");
            AdminKit.Ok(g.Calls[0].Contains("$filter=operatingSystem%20eq%20'Windows'") && g.Calls[0].Contains("$select=id,deviceName,manufacturer,model,serialNumber,lastSyncDateTime,osVersion,userPrincipalName") && g.Calls[0].Contains("$top="), "list query");
            AdminKit.Eq(1, g.Count("POST beta/$batch"), "one batch for five readable devices");
            AdminKit.Eq(4, r.Models.Count, "models: Dell, HP, Lenovo 21HD, Unknown");
            FleetModel dell = r.Models[0];
            AdminKit.Eq(Vendor.Dell, dell.Vendor, "biggest first or Dell");
            FleetModel len = null, hp = null, vm = null;
            foreach (FleetModel m in r.Models) { if (m.Vendor == Vendor.Lenovo) len = m; if (m.Vendor == Vendor.HP) hp = m; if (m.Vendor == Vendor.Unknown) vm = m; }
            AdminKit.Eq("21HD", len.Model, "Lenovo is grouped by machine type");
            AdminKit.Eq("21HD", len.SystemIdGuess, "Lenovo id guess");
            AdminKit.Eq(2, len.DeviceCount, "two Lenovo");
            AdminKit.Eq(2, len.ModelNames.Count, "both full model strings kept");
            AdminKit.Ok(hp.SystemIdGuess == null && dell.SystemIdGuess == null, "Dell and HP need a lookup");
            AdminKit.Eq("T76 Ver. 01.15.00", r.Devices[2].BiosRaw, "HP raw");
            AdminKit.Eq("01.15.00", r.Devices[2].BiosVersion, "HP comparable");
            AdminKit.Eq("1.43", r.Devices[3].BiosVersion, "Lenovo comparable");
            AdminKit.Eq(1, dell.BiosVersions["1.15.0"], "Dell versions counted");
            AdminKit.Eq(1, dell.BiosVersions["1.16.0"], "Dell versions counted");
            AdminKit.Ok(r.Devices[4].BiosProblem.Contains("no longer"), "404 text");
            AdminKit.Eq(Vendor.Unknown, vm.Vendor, "virtual machine");
            AdminKit.Ok(vm.Devices[0].BiosVersion == null && vm.Devices[0].BiosProblem == null, "virtual machines are not read");
            AdminKit.Eq("not null", prog.Count > 0 ? "not null" : "null", "progress was reported");
            AdminKit.Eq(5, prog[prog.Count - 1], "progress ends at the devices read");
            AdminKit.Ok(r.Warnings.Count == 1, "one warning for the device that could not be read");
        }

        public static void TestMaxDevices()
        {
            FakeGraph g = Tenant(25, new Dictionary<string, string>(), null);
            FleetResult r = FleetReader.Read(g, new FleetOptions { MaxDevices = 10, ReadBios = false, Sleep = NoSleep }, null, CancellationToken.None);
            AdminKit.Eq(10, r.Devices.Count, "cut at the limit");
            AdminKit.Ok(r.Truncated, "truncated flag");
            AdminKit.Ok(r.Warnings[0].Contains("10"), "warning says the limit");
            AdminKit.Eq(0, g.Count("POST"), "ReadBios false makes no batch call");
            FleetResult r2 = FleetReader.Read(Tenant(10, new Dictionary<string, string>(), null), new FleetOptions { MaxDevices = 10, ReadBios = false }, null, CancellationToken.None);
            AdminKit.Ok(!r2.Truncated && r2.Devices.Count == 10, "exactly the limit is not truncated");
        }

        public static void TestBatchesOfTwenty()
        {
            Dictionary<string, string> bios = new Dictionary<string, string>();
            for (int i = 0; i < 45; i++) bios[Guid(i)] = "1." + i + ".0";
            FakeGraph g = Tenant(45, bios, null);
            FleetResult r = FleetReader.Read(g, new FleetOptions { Sleep = NoSleep }, null, CancellationToken.None);
            AdminKit.Eq(3, g.Count("POST beta/$batch"), "20 + 20 + 5");
            AdminKit.Eq(1, g.Bodies.FindAll(delegate (string b) { return b != null && AdminJson.Arr(AdminJson.Get(AdminJson.Obj(AdminJson.Parse(b)), "requests")).Count == 5; }).Count, "one batch of 5");
            AdminKit.Eq("1.44.0", r.Devices[44].BiosVersion, "last device read");
            AdminKit.Ok(g.Calls[1].StartsWith("POST beta/$batch"), "batch path");
        }

        public static void TestParallelBatches()
        {
            Dictionary<string, string> bios = new Dictionary<string, string>();
            for (int i = 0; i < 130; i++) bios[Guid(i)] = "2." + i + ".0";
            FakeGraph g = Tenant(130, bios, null);
            FleetResult r = FleetReader.Read(g, new FleetOptions { Concurrency = 3, Sleep = NoSleep }, null, CancellationToken.None);
            AdminKit.Eq(7, g.Count("POST"), "seven batches");
            int missing = 0;
            for (int i = 0; i < 130; i++) if (r.Devices[i].BiosVersion != "2." + i + ".0") missing++;
            AdminKit.Eq(0, missing, "every device has its own BIOS");
        }

        public static void TestBatchFailures()
        {
            Dictionary<string, string> bios = new Dictionary<string, string>();
            for (int i = 0; i < 3; i++) bios[Guid(i)] = "1.0." + i;
            FakeGraph g = Tenant(3, bios, delegate (string id) { return id == Guid(1) ? 403 : id == Guid(2) ? 500 : 200; });
            FleetResult r = FleetReader.Read(g, new FleetOptions { Sleep = NoSleep }, null, CancellationToken.None);
            AdminKit.Eq("1.0.0", r.Devices[0].BiosVersion, "good one read");
            AdminKit.Ok(r.Devices[1].BiosProblem.Contains("permission"), "403 text");
            AdminKit.Ok(r.Devices[2].BiosProblem.Contains("500") && r.Devices[2].BiosProblem.Contains("boom"), "500 text with Graph's message");

            // The whole batch is refused: stop and tell.
            FakeGraph g2 = Tenant(3, bios, null);
            Func<string, string, string, string> inner = g2.Handler;
            g2.Handler = delegate (string m, string p, string b) { if (m == "POST") throw new AdminGraphException(403, "no"); return inner(m, p, b); };
            AdminKit.Throws<AdminGraphException>(delegate { FleetReader.Read(g2, new FleetOptions { Sleep = NoSleep }, null, CancellationToken.None); }, "403 on the batch call stops the read");

            // A device without BIOS data in Intune.
            FakeGraph g3 = Tenant(2, new Dictionary<string, string>(), null);
            FleetResult r3 = FleetReader.Read(g3, new FleetOptions { Sleep = NoSleep }, null, CancellationToken.None);
            AdminKit.Ok(r3.Devices[0].BiosProblem.Contains("no BIOS"), "no BIOS reported");
            AdminKit.Eq("Not reported", new List<string>(r3.Models[0].BiosVersions.Keys)[0], "counted as not reported");
        }

        public static void TestCancel()
        {
            Dictionary<string, string> bios = new Dictionary<string, string>();
            for (int i = 0; i < 60; i++) bios[Guid(i)] = "1.0";
            FakeGraph g = Tenant(60, bios, null);
            CancellationTokenSource cts = new CancellationTokenSource();
            AdminKit.Throws<OperationCanceledException>(delegate
            {
                FleetReader.Read(g, new FleetOptions { Sleep = NoSleep }, delegate (int d, int t) { cts.Cancel(); }, cts.Token);
            }, "cancelled");
            AdminKit.Eq(1, g.Count("POST"), "no more batches after cancel");
        }

        public static void TestCacheReuse()
        {
            string dir = AdminKit.TempDir();
            try
            {
                string file = Path.Combine(dir, "sub" + Path.DirectorySeparatorChar + "fleet.json");
                Dictionary<string, string> bios = new Dictionary<string, string>();
                for (int i = 0; i < 5; i++) bios[Guid(i)] = "T76 Ver. 01.1" + i + ".00";
                DateTime t0 = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);
                DateTime clock = t0;
                FleetOptions o = new FleetOptions { CacheFile = file, CacheHours = 24, Sleep = NoSleep, UtcNow = delegate { return clock; } };
                FakeGraph g1 = Tenant(5, bios, null);
                FleetResult r1 = FleetReader.Read(g1, o, null, CancellationToken.None);
                AdminKit.Eq(1, g1.Count("POST"), "first read asks Intune");
                AdminKit.Ok(File.Exists(file), "cache written");
                AdminKit.Eq(0, r1.FromCacheCount, "nothing from cache yet");

                clock = t0.AddHours(3);
                FakeGraph g2 = Tenant(5, bios, null);
                FleetResult r2 = FleetReader.Read(g2, o, null, CancellationToken.None);
                AdminKit.Eq(0, g2.Count("POST"), "values younger than 24 hours are reused");
                AdminKit.Eq(5, r2.FromCacheCount, "five from cache");
                AdminKit.Eq("01.13.00", r2.Devices[3].BiosVersion, "cached value");
                AdminKit.Ok(r2.Devices[3].FromCache, "marked as cached");

                clock = t0.AddHours(25);
                FakeGraph g3 = Tenant(5, bios, null);
                FleetReader.Read(g3, o, null, CancellationToken.None);
                AdminKit.Eq(1, g3.Count("POST"), "old values are read again");

                // A new device is the only one asked for.
                clock = t0.AddHours(26);
                FakeGraph g4 = Tenant(6, bios, null);
                bios[Guid(5)] = "1.99";
                FleetResult r4 = FleetReader.Read(g4, o, null, CancellationToken.None);
                AdminKit.Eq(1, g4.Count("POST"), "one batch");
                AdminKit.Eq(1, AdminJson.Arr(AdminJson.Get(AdminJson.Obj(AdminJson.Parse(g4.Bodies[1])), "requests")).Count, "only the new device was asked for");
                AdminKit.Eq(5, r4.FromCacheCount, "the rest from cache");

                FleetResult loaded = FleetCache.Load(file);
                AdminKit.Eq(6, loaded.Devices.Count, "cache loads");
                AdminKit.Eq("1.99", loaded.Devices[5].BiosVersion, "cache keeps the new value");

                // A cache with CacheHours 0 is written but not used.
                FakeGraph g5 = Tenant(6, bios, null);
                FleetOptions o0 = new FleetOptions { CacheFile = file, CacheHours = 0, Sleep = NoSleep, UtcNow = delegate { return clock; } };
                FleetReader.Read(g5, o0, null, CancellationToken.None);
                AdminKit.Eq(1, g5.Count("POST"), "no reuse with 0 hours");
            }
            finally { Directory.Delete(dir, true); }
        }

        public static void TestCacheDamagedOrMissing()
        {
            string dir = AdminKit.TempDir();
            try
            {
                string file = Path.Combine(dir, "bad.json");
                AdminKit.Ok(FleetCache.Load(file) == null, "missing file");
                File.WriteAllText(file, "{ not json");
                AdminKit.Ok(FleetCache.Load(file) == null, "damaged file");
                File.WriteAllText(file, "{\"format\":99,\"devices\":[]}");
                AdminKit.Ok(FleetCache.Load(file) == null, "unknown format");
                File.WriteAllText(file, "{\"format\":1,\"devices\":[{\"name\":\"no id\"},{\"id\":\"x\",\"manufacturer\":\"HP\",\"bios\":\"T76 Ver. 01.15.00\"}]}");
                FleetResult r = FleetCache.Load(file);
                AdminKit.Eq(1, r.Devices.Count, "entry without id skipped");
                AdminKit.Eq("01.15.00", r.Devices[0].BiosVersion, "comparable recomputed");
                // The read still works with a damaged cache.
                File.WriteAllText(file, "garbage");
                FleetResult r2 = FleetReader.Read(Tenant(2, new Dictionary<string, string>(), null), new FleetOptions { CacheFile = file, Sleep = NoSleep }, null, CancellationToken.None);
                AdminKit.Eq(2, r2.Devices.Count, "read with damaged cache");
                AdminKit.Ok(FleetCache.Load(file) != null, "cache replaced");
            }
            finally { Directory.Delete(dir, true); }
        }

        static FleetModel Model(Vendor v, string name, params string[] biosRaw)
        {
            FleetModel m = new FleetModel();
            m.Vendor = v; m.Model = name;
            foreach (string raw in biosRaw)
            {
                FleetDevice d = new FleetDevice();
                d.Id = Guid(m.Devices.Count + name.Length); d.Name = "PC" + m.Devices.Count; d.Vendor = v; d.Model = name;
                d.BiosRaw = raw; d.BiosVersion = raw == null ? null : Versions.BiosComparable(raw);
                m.Devices.Add(d); m.DeviceCount++;
            }
            return m;
        }

        public static void TestCompare()
        {
            FleetResult r = new FleetResult();
            r.Models.Add(Model(Vendor.Dell, "Latitude 7440", "1.15.0", "1.16.0", "1.17.2", null));
            r.Models.Add(Model(Vendor.HP, "HP EliteBook", "T76 Ver. 01.15.00", "T76 Ver. 01.17.00"));
            r.Models.Add(Model(Vendor.Lenovo, "21HD", "N3QET43W (1.43 )", "N3QET40W (1.40 )"));
            r.Models.Add(Model(Vendor.Lenovo, "20XW", "M4EKT28A"));
            r.Models.Add(Model(Vendor.Dell, "Nothing", "1.0"));
            FleetCompare.Mark(r, delegate (FleetModel m)
            {
                switch (m.Model)
                {
                    case "Latitude 7440": return "1.16.0";
                    case "HP EliteBook": return "01.17.00";
                    case "21HD": return "N3QET43W (1.43 )";
                    case "20XW": return "1.30";
                    default: return null;
                }
            });
            FleetModel dell = r.Models[0];
            AdminKit.Eq(1, dell.Behind, "Dell behind");
            AdminKit.Eq(2, dell.UpToDate, "Dell current or newer");
            AdminKit.Eq(1, dell.Unknown, "Dell without a reading");
            AdminKit.Eq(FleetStatus.Behind, dell.Devices[0].Status, "1.15.0 is behind 1.16.0");
            AdminKit.Ok(dell.Devices[0].StatusText.Contains("1.15.0") && dell.Devices[0].StatusText.Contains("1.16.0"), "plain reason");
            AdminKit.Ok(dell.Devices[2].StatusText.Contains("newer"), "newer than catalog");
            AdminKit.Eq(FleetStatus.Unknown, dell.Devices[3].Status, "no reading");
            AdminKit.Eq(1, r.Models[1].Behind, "HP behind");
            AdminKit.Eq(1, r.Models[2].Behind, "Lenovo 1.40 behind 1.43");
            AdminKit.Eq("1.43", r.Models[2].Devices[0].BiosVersion, "Lenovo compares by the bracket part");
            AdminKit.Eq(FleetStatus.UpToDate, r.Models[2].Devices[0].Status, "Lenovo current");
            AdminKit.Eq(FleetStatus.Unknown, r.Models[3].Devices[0].Status, "different forms are never called behind");
            AdminKit.Ok(r.Models[3].Devices[0].StatusText.Contains("Cannot compare"), "reason");
            AdminKit.Eq(FleetStatus.NotChecked, r.Models[4].Devices[0].Status, "no catalog answer");
            FleetCompare.Mark(r, delegate (FleetModel m) { throw new InvalidOperationException("catalog down"); });
            AdminKit.Eq(FleetStatus.NotChecked, r.Models[0].Devices[0].Status, "a failing lookup leaves devices not checked");
        }

        public static void TestCsvGuardsFormulas()
        {
            AdminKit.Eq("'=1+1", FleetCsv.Cell("=1+1", ','), "equals");
            AdminKit.Eq("'+1", FleetCsv.Cell("+1", ','), "plus");
            AdminKit.Eq("'-1", FleetCsv.Cell("-1", ','), "minus");
            AdminKit.Eq("'@SUM(A1)", FleetCsv.Cell("@SUM(A1)", ','), "at");
            AdminKit.Eq("\"a,b\"", FleetCsv.Cell("a,b", ','), "comma quoted");
            AdminKit.Eq("a,b", FleetCsv.Cell("a,b", ';'), "comma is free with a semicolon");
            AdminKit.Eq("\"say \"\"hi\"\"\"", FleetCsv.Cell("say \"hi\"", ','), "quotes doubled");
            AdminKit.Eq("\"'=x,y\"", FleetCsv.Cell("=x,y", ','), "guard then quote");
            AdminKit.Eq("", FleetCsv.Cell(null, ','), "null");

            FleetResult r = new FleetResult();
            FleetModel m = Model(Vendor.Dell, "Latitude 7440", "1.15.0");
            m.Devices[0].User = "=cmd|' /C calc'!A0";
            m.Devices[0].Name = "PC,1";
            r.Devices.AddRange(m.Devices);
            m.BiosVersions["1.15.0"] = 1;
            r.Models.Add(m);
            FleetCompare.Mark(r, delegate (FleetModel x) { return "1.16.0"; });
            string csv = FleetCsv.Devices(r, ',');
            string[] lines = csv.Split(new string[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
            AdminKit.Eq(2, lines.Length, "header and one row");
            AdminKit.Ok(lines[0].StartsWith("Device,User,Vendor,Model"), "header");
            AdminKit.Ok(lines[1].Contains("\"PC,1\"") && lines[1].Contains("'=cmd|"), "row is guarded and quoted");
            AdminKit.Ok(lines[1].Contains(",Behind,"), "status");
            string models = FleetCsv.Models(r, ',');
            AdminKit.Ok(models.Contains("Latitude 7440") && models.Contains("1.15.0 x1"), "model rows");
        }
    }
}
