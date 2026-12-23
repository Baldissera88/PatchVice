namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    // A central store in memory, with the names, sizes and versions of the real ones. For the demo, screenshots and tests.
    public sealed class MemoryCentralStore : ICentralStore
    {
        sealed class Item
        {
            public string Text;
            public int Version;
            public DateTime Modified;
        }

        readonly Dictionary<string, Item> files = new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase);
        int version;
        public string Name = "Demo store (nothing is sent or saved)";
        // Set by tests: a part that refuses writes.
        public Func<CentralPart, bool> DenyWrite;

        static string Id(CentralPart part, string name) { return CentralNames.Folder(part) + "/" + name; }

        public string Describe() { return Name; }

        public CentralFile Read(CentralPart part, string name)
        {
            CentralNames.Check(part, name);
            lock (files)
            {
                Item i;
                if (!files.TryGetValue(Id(part, name), out i)) return null;
                CentralFile f = new CentralFile();
                f.Name = name;
                f.Text = i.Text;
                f.ETag = i.Version.ToString(CultureInfo.InvariantCulture);
                f.ModifiedUtc = i.Modified;
                return f;
            }
        }

        public void Write(CentralPart part, string name, string text, string ifMatch)
        {
            CentralNames.Check(part, name);
            CentralNames.CheckSize(part, Encoding.UTF8.GetByteCount(text ?? ""));
            if (DenyWrite != null && DenyWrite(part)) throw new CentralDeniedException(CentralNames.Denied(part, true));
            lock (files)
            {
                Item i;
                bool there = files.TryGetValue(Id(part, name), out i);
                if (ifMatch == null ? there : !there || i.Version.ToString(CultureInfo.InvariantCulture) != ifMatch) throw new CentralConflictException(CentralNames.Changed);
                Put(part, name, text);
            }
        }

        // Writes whatever was there, as another person or a PC would.
        public void Put(CentralPart part, string name, string text)
        {
            lock (files)
            {
                Item i = new Item();
                i.Text = text ?? "";
                i.Version = ++version;
                i.Modified = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(version);
                files[Id(part, name)] = i;
            }
        }

        public List<CentralEntry> List(CentralPart part)
        {
            List<CentralEntry> l = new List<CentralEntry>();
            string prefix = CentralNames.Folder(part) + "/";
            lock (files)
                foreach (KeyValuePair<string, Item> kv in files)
                {
                    if (!kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    CentralEntry e = new CentralEntry();
                    e.Name = kv.Key.Substring(prefix.Length);
                    e.Size = Encoding.UTF8.GetByteCount(kv.Value.Text);
                    e.ModifiedUtc = kv.Value.Modified;
                    l.Add(e);
                }
            return l;
        }

        public void Delete(CentralPart part, string name)
        {
            CentralNames.Check(part, name);
            if (DenyWrite != null && DenyWrite(part)) throw new CentralDeniedException(CentralNames.Denied(part, true));
            lock (files) files.Remove(Id(part, name));
        }
    }

    // The made-up store of the Central page: the PCs of the demo fleet report into it.
    public static class DemoCentral
    {
        sealed class Update
        {
            public string Key, Title, Version, Old;
            public UpdateKind Kind;

            public Update(string key, string title, UpdateKind kind, string old, string version)
            {
                Key = key; Title = title; Kind = kind; Old = old; Version = version;
            }
        }

        static readonly Update[] Updates =
        {
            new Update(DemoFleetHolds.BadBios, "ThinkPad system BIOS", UpdateKind.Bios, "1.40", "1.43"),
            new Update(DemoFleetHolds.BadDriver, "Intel Wi-Fi driver", UpdateKind.Driver, "23.40.0", "23.60.1"),
            new Update(DemoFleetHolds.Flaky, "HP Thunderbolt controller firmware", UpdateKind.Firmware, "1.38", "1.41"),
            new Update(DemoFleetHolds.Fine, "Realtek audio driver", UpdateKind.Driver, "6.0.9600.1", "6.0.9700.1"),
            new Update(DemoFleetHolds.Docks, "ThinkPad dock firmware", UpdateKind.Dock, "3.7.1", "3.7.2"),
            new Update(DemoFleetHolds.Pinned, "HP graphics driver", UpdateKind.Driver, "31.0.101.4502", "31.0.101.5186")
        };

        // 1.6 (R): one update for each other state of the Rollout tab: done, not started and paused.
        static readonly Update Everywhere = new Update("dell:c5p1n", "Intel chipset driver", UpdateKind.Driver, "10.1.19", "10.1.20");
        static readonly Update Fresh = new Update("hp:sp150211", "HP hotkey software", UpdateKind.Software, "2.1.0", "2.2.0");
        static readonly Update Stopped = new Update("lenovo:n40pf06w", "ThinkPad power firmware", UpdateKind.Firmware, "1.06", "1.08");

        static Update Find(string key)
        {
            foreach (Update u in Updates) if (u.Key == key) return u;
            return null;
        }

        public static List<FleetReport> Reports()
        {
            List<FleetReport> l = new List<FleetReport>();
            int n = 0;
            foreach (SmartDevice d in DemoFleetHolds.Devices())
            {
                Pv1Status s = d.Status;
                if (s == null) continue;
                n++;
                FleetReport r = new FleetReport();
                r.Device = d.Name.ToUpperInvariant();
                r.Vendor = d.Manufacturer;
                r.Model = d.Model;
                r.PatchVice = AppInfo.Version;
                r.Written = d.LastReport.HasValue ? d.LastReport.Value : DemoFleet.Now.ToUniversalTime();
                r.Mode = s.Mode;
                r.Ring = s.Ring;
                r.Schedule = s.Schedule;
                r.On = s.On == true;
                r.Held = s.Held ?? 0;
                r.RestartPending = s.RestartPending == true;
                r.Deadline = s.Deadline.HasValue ? (DateTime?)s.Deadline.Value.ToUniversalTime() : null;
                r.Health = s.Health ?? 0;
                r.Error = s.Error;
                r.Conflicts = s.Conflicts == null ? new List<string>() : new List<string>(s.Conflicts);
                r.Cves = s.Cves;
                r.BiosDiffers = s.Bios;
                r.SecureBoot = s.Sbc;
                if (n % 47 == 9) r.PolicyGroup = "Pilot users";
                int day = 1;
                foreach (string key in s.InstalledKeys) r.Recent.Add(Recent(Find(key), day++ % 9 + 1, FleetReportRecent.Installed));
                foreach (string key in s.FailedKeys) r.Recent.Add(Recent(Find(key), day++ % 9 + 1, FleetReportRecent.Failed));
                if (s.Ring == "Pilot")
                {
                    if (n % 3 == 0) r.Items.Add(Item(Updates[4], WaitReason.RestartWindow, "Waits for the restart window on Wednesday at 17:00."));
                }
                else if (r.On)
                {
                    foreach (Update u in Updates)
                    {
                        bool has = r.Recent.Exists(delegate (FleetReportRecent e) { return e.Key == u.Key; });
                        if (!has && (u.Key == DemoFleetHolds.Fine || (u.Key == DemoFleetHolds.BadDriver && n % 3 == 0) || (u.Key == DemoFleetHolds.Docks && n % 5 == 0)))
                            r.Items.Add(Item(u, WaitReason.NeedsApproval, ApprovalMerge.WaitText));
                    }
                    if (n % 7 == 2) r.Items.Add(Item(Updates[2], WaitReason.RingWait, "Waits 14 days after its release."));
                    // The reports name the kind of an update only in the plan, so the held BIOS and the newest graphics driver wait on a few PCs.
                    if (n % 11 == 4 && !r.Recent.Exists(delegate (FleetReportRecent e) { return e.Key == Updates[0].Key; }))
                        r.Items.Add(Item(Updates[0], WaitReason.Held, "Your administrator holds this update on all PCs."));
                    if (n % 13 == 5 && !r.Recent.Exists(delegate (FleetReportRecent e) { return e.Key == Updates[5].Key; }))
                        r.Items.Add(Item(Updates[5], WaitReason.RingWait, "Waits 14 days after its release."));
                }
                // 1.6 (R)
                if (r.On && n % 4 == 1) r.Recent.Add(Recent(Everywhere, n % 9 + 2, FleetReportRecent.Installed));
                if (r.On && s.Ring != "Pilot" && n % 9 == 1) r.Items.Add(Item(Fresh, WaitReason.RingWait, "Waits 14 days after its release."));
                if (r.On && s.Ring == "Broad" && n % 7 == 3)
                {
                    FleetReportItem paused = Item(Stopped, WaitReason.None, "Paused by your administrator: checking a problem with docks.");
                    paused.Reason = CentralRollout.PausedReason;
                    r.Items.Add(paused);
                }
                // One PC with the older PatchVice, and one that had to cut its list.
                r.RecentCut = n == 5 ? (bool?)null : n == 8;
                r.Waiting = r.Items.Count;
                r.Installed = s.InstalledKeys.Count;
                int approval = 0;
                foreach (FleetReportItem i in r.Items) if (i.Reason == WaitReason.NeedsApproval.ToString()) approval++;
                r.AwaitingApproval = s.Ring == "Pilot" ? (int?)null : approval;
                r.Summary = r.Waiting + (r.Waiting == 1 ? " update waits" : " updates wait") + ", " + r.Installed + " installed." + (r.RestartPending ? " A restart is needed." : "");
                l.Add(r);
            }
            return l;
        }

        static FleetReportRecent Recent(Update u, int daysAgo, string result)
        {
            FleetReportRecent e = new FleetReportRecent();
            e.Key = u.Key;
            e.Title = u.Title;
            e.Version = u.Version;
            e.When = DemoFleet.Now.ToUniversalTime().AddDays(-daysAgo);
            e.Result = result;
            // 1.6 (R)
            e.Kind = u.Kind.ToString();
            e.Released = Released(u);
            if (result == FleetReportRecent.Installed) e.Cves = Cves(u);
            return e;
        }

        // 1.6 (R): made-up release dates and advisory numbers.
        static DateTime Released(Update u)
        {
            int days = u == Fresh ? 5 : u.Key == DemoFleetHolds.BadDriver ? 41 : u.Kind == UpdateKind.Bios ? 34 : 27;
            return DateTime.SpecifyKind(DemoFleet.Now.Date.AddDays(-days), DateTimeKind.Utc);
        }

        static List<string> Cves(Update u)
        {
            if (u.Key == DemoFleetHolds.BadDriver) return new List<string> { "CVE-2026-20111", "CVE-2026-20112" };
            if (u.Key == DemoFleetHolds.Docks) return new List<string> { "CVE-2026-31007" };
            if (u == Everywhere) return new List<string> { "CVE-2026-28904" };
            return new List<string>();
        }

        static FleetReportItem Item(Update u, WaitReason reason, string text)
        {
            FleetReportItem i = new FleetReportItem();
            i.Key = u.Key;
            i.Title = u.Title;
            i.Kind = u.Kind.ToString();
            i.Version = u.Version;
            i.InstalledVersion = u.Old;
            i.Severity = Severity.Recommended.ToString();
            i.Action = SmartAction.Wait.ToString();
            i.Reason = reason.ToString();
            i.Text = text;
            i.NeedsRestart = u.Kind == UpdateKind.Bios;
            i.Released = Released(u); // 1.6 (R)
            return i;
        }

        public static MemoryCentralStore Store()
        {
            MemoryCentralStore store = new MemoryCentralStore();
            foreach (FleetReport r in Reports()) store.Put(CentralPart.Status, r.Device + ".json", r.ToJson());
            DateTime now = DemoFleet.Now.ToUniversalTime();

            ApprovalFeed a = new ApprovalFeed();
            a.Generated = now.AddDays(-1);
            ApprovalEntry e = new ApprovalEntry();
            e.Key = DemoFleetHolds.Docks;
            e.Version = "3.7.2";
            e.By = "sam@example.onmicrosoft.com";
            e.At = now.AddDays(-2);
            e.Note = "Checked with the new docks";
            a.Approved.Add(e);
            store.Put(CentralPart.Control, CentralNames.Approvals, a.ToJson());

            HoldFeed h = new HoldFeed();
            h.Generated = now.AddDays(-1);
            HoldFeedEntry held = new HoldFeedEntry();
            held.Key = DemoFleetHolds.BadBios;
            held.Reason = "failed on 3 of 12 Pilot PCs";
            held.Until = now.AddDays(12);
            h.Holds.Add(held);
            store.Put(CentralPart.Control, CentralNames.Holds, h.ToJson());

            CentralSettings c = CentralSettingsEdit.Empty();
            c.Generated = now.AddDays(-7);
            c.By = "sam@example.onmicrosoft.com";
            CentralSettingsEdit.Set(c, null, "SmartMode", "On");
            CentralSettingsEdit.Set(c, null, "Ring", "Broad");
            CentralSettingsEdit.Set(c, null, "RestartSchedule", "Weekly");
            CentralSettingsEdit.Set(c, null, "RestartDay", "Wednesday");
            CentralSettingsEdit.Set(c, null, "RestartWindowStart", "17:00");
            CentralSettingsEdit.AddGroup(c, "Office");
            CentralSettingsEdit.Set(c, "Office", "Ring", "Early");
            CentralSettingsEdit.AddGroup(c, "Workshop");
            CentralSettingsEdit.Set(c, "Workshop", "SmartMode", "ReportOnly");
            int n = 0;
            foreach (SmartDevice d in DemoFleetSmart.Devices())
            {
                n++;
                if (n % 4 == 1) CentralSettingsEdit.SetDevice(c, d.Name, "Office");
                else if (n % 17 == 3) CentralSettingsEdit.SetDevice(c, d.Name, "Workshop");
            }
            store.Put(CentralPart.Config, CentralNames.Settings, c.ToJson());

            CentralDescription desc = new CentralDescription();
            desc.Name = "Vice Lab";
            store.Put(CentralPart.Config, CentralNames.Description, desc.ToJson());
            return store;
        }
    }
}
