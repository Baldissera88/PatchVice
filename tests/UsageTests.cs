namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;

    // Anonymous usage data and Export.
    public static class UsageTests
    {
        sealed class FakeReg : IRegSource
        {
            public readonly Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            public string[] SubKeys(string path) { return new string[0]; }

            public string Value(string path, string name)
            {
                string v;
                return Values.TryGetValue(path + "|" + name, out v) ? v : null;
            }
        }

        public static void Run()
        {
            UsageConnection();
            UsageDecisions();
            UsageIdAndOff();
            UsageCountersWork();
            UsageSending();
            UsageCrashAndContent();
            UsageNamesInSource();
            UsageSettingsAndPolicy();
        }

        const string TestKey = "6f1c2d3e-4a5b-4c6d-8e7f-0a1b2c3d4e5f";
        const string TestConnection = "InstrumentationKey=" + TestKey + ";IngestionEndpoint=https://westeurope-5.in.applicationinsights.azure.com/;LiveEndpoint=https://westeurope.livediagnostics.monitor.azure.com/";

        sealed class UsageRig
        {
            public MemorySettingStore Store = new MemorySettingStore();
            public FakeReg Reg = new FakeReg();
            public DateTime Now = new DateTime(2026, 12, 5, 9, 0, 0);
            public UsageData Data;
            public List<string> Posted = new List<string>();
            public List<string> Urls = new List<string>();
            public bool Accept = true;

            public UsageRig(bool connection)
            {
                Data = Make(connection);
            }

            public UsageData Make(bool connection)
            {
                UsageData d = new UsageData(Store, Reg, connection ? ConnectionInfo.Parse(TestConnection) : null, delegate { return Now; });
                d.Post = delegate (string url, string body) { Urls.Add(url); Posted.Add(body); return Accept; };
                d.Env = delegate
                {
                    UsageEnvironment e = new UsageEnvironment();
                    e.Version = "3.0.0"; e.WindowsBuild = "26100"; e.WindowsVersion = "24H2"; e.DotNetRelease = "533320"; e.Theme = "vice"; e.Language = "en-US"; e.InstallType = "msi";
                    return e;
                };
                return d;
            }
        }

        static UsageEnvironment RealEnvironment()
        {
            return UsageEnvironment.Read(new FakeReg(), "vice", "exe");
        }

        static void UsageConnection()
        {
            ConnectionInfo c = ConnectionInfo.Parse(TestConnection);
            T.Check(c != null && c.InstrumentationKey == TestKey && c.IngestionEndpoint == "https://westeurope-5.in.applicationinsights.azure.com/", "the connection string gives the instrumentation key and the ingestion endpoint");
            T.Check(c.TrackUrl == "https://westeurope-5.in.applicationinsights.azure.com/v2/track", "events go to <endpoint>v2/track");
            T.Check(c.EnvelopeName == "Microsoft.ApplicationInsights.6f1c2d3e4a5b4c6d8e7f0a1b2c3d4e5f.Event", "the envelope name holds the key without dashes");
            ConnectionInfo low = ConnectionInfo.Parse("ingestionendpoint=https://x.example/ai;instrumentationkey=" + TestKey);
            T.Check(low != null && low.IngestionEndpoint == "https://x.example/ai/", "names are not case sensitive and the endpoint ends with a slash");
            ConnectionInfo noEp = ConnectionInfo.Parse("InstrumentationKey=" + TestKey);
            T.Check(noEp != null && noEp.IngestionEndpoint == ConnectionInfo.DefaultEndpoint, "a connection string without an endpoint uses the default one");
            T.Check(ConnectionInfo.Parse("") == null && ConnectionInfo.Parse(null) == null, "an empty connection string means no usage data");
            T.Check(ConnectionInfo.Parse("IngestionEndpoint=https://x.example/") == null && ConnectionInfo.Parse("InstrumentationKey=not-a-guid") == null, "a connection string without a valid key means no usage data");
            T.Check(ConnectionInfo.Parse("InstrumentationKey=" + TestKey + ";IngestionEndpoint=http://x.example/") == null, "an endpoint that is not HTTPS is refused");
        }

        static void UsageDecisions()
        {
            UsageRig r = new UsageRig(true);
            T.Check(r.Data.Available && !r.Data.IsOn && r.Data.NeedsQuestion, "nothing saved means not asked yet, and off");
            r.Data.Count("starts");
            T.Check(r.Data.Counted("starts") == 0 && r.Store.Get(UsageData.CountsKey) == null, "off counts nothing and writes nothing");
            T.Check(!r.Data.SendPending(r.Now) && r.Posted.Count == 0, "off sends nothing");
            r.Data.SetOn(false);
            T.Check(!r.Data.IsOn && !r.Data.NeedsQuestion && r.Store.Get(UsageData.StateKey) == "off", "No thanks is kept and the question is not asked again");
            r.Data.SetOn(true);
            T.Check(r.Data.IsOn && r.Data.InstallId != null && r.Data.InstallId.Length == 36, "turning on makes an install ID that is a GUID");

            UsageRig none = new UsageRig(false);
            none.Data.SetOn(true);
            T.Check(!none.Data.Available && !none.Data.IsOn && !none.Data.NeedsQuestion && none.Store.Get(UsageData.StateKey) == null, "without a connection string there is no question and it cannot be turned on");

            UsageRig pol = new UsageRig(true);
            pol.Data.SetOn(true);
            pol.Reg.Values[UsageData.PolicyKey + "|" + UsageData.PolicyValue] = "1";
            pol.Data.Count("starts");
            T.Check(pol.Data.PolicyOff && !pol.Data.IsOn && !pol.Data.NeedsQuestion, "the policy turns it off even when the user turned it on, and locks the question");
            T.Check(!pol.Data.SendPending(pol.Now) && pol.Posted.Count == 0, "under the policy nothing is sent");
            UsageRig pol2 = new UsageRig(true);
            pol2.Reg.Values[UsageData.PolicyKey + "|" + UsageData.PolicyValue] = "1";
            pol2.Data.SetOn(true);
            T.Check(!pol2.Data.IsOn && pol2.Store.Get(UsageData.StateKey) == null && pol2.Store.Get(UsageData.IdKey) == null, "under the policy it cannot be turned on");
            pol2.Reg.Values[UsageData.PolicyKey + "|" + UsageData.PolicyValue] = "0";
            T.Check(pol2.Data.NeedsQuestion, "a policy value of 0 does not lock it");
        }

        static void UsageIdAndOff()
        {
            UsageRig r = new UsageRig(true);
            r.Data.SetOn(true);
            string first = r.Data.InstallId;
            r.Data.Count("starts");
            r.Data.Flush();
            r.Store.Set(UsageData.CrashKey, "System.Exception|PatchVice.X.Y");
            r.Store.Set(UsageData.PendingKey, "2026-12-04:starts=2");
            r.Data.SetOn(false);
            bool gone = r.Store.Get(UsageData.IdKey) == null && r.Store.Get(UsageData.DayKey) == null && r.Store.Get(UsageData.CountsKey) == null
                && r.Store.Get(UsageData.PendingKey) == null && r.Store.Get(UsageData.CrashKey) == null;
            T.Check(gone, "turning off deletes the install ID, the counts and the crash that waited");
            r.Data.SetOn(true);
            T.Check(r.Data.InstallId != null && r.Data.InstallId != first, "turning on again makes a new install ID");
            string again = r.Data.InstallId;
            r.Data.SetOn(true);
            T.Check(r.Data.InstallId == again, "turning on twice keeps the ID");
        }

        static void UsageCountersWork()
        {
            UsageRig r = new UsageRig(true);
            r.Data.SetOn(true);
            r.Data.Count("starts");
            r.Data.Count("scan_run");
            r.Data.Count("scan_run");
            r.Data.Count("not_a_counter");
            T.Check(r.Data.Counted("scan_run") == 2 && r.Data.Counted("not_a_counter") == 0, "a name that is not in the list is not counted");
            T.Check(r.Store.Get(UsageData.CountsKey) == "" || r.Store.Get(UsageData.CountsKey) == null, "counts are not written on every count");
            r.Now = r.Now.AddMinutes(2);
            r.Data.Count("scan_run");
            T.Check(r.Store.Get(UsageData.CountsKey).Contains("scan_run=3"), "counts are written when a minute has passed");
            r.Data.Count("install_run");
            r.Data.Flush();
            T.Check(r.Store.Get(UsageData.CountsKey).Contains("install_run=1"), "Flush writes at exit");

            UsageData restarted = r.Make(true);
            restarted.Load();
            restarted.Count("scan_run");
            T.Check(restarted.Counted("scan_run") == 4 && restarted.Counted("install_run") == 1 && restarted.Counted("starts") == 1, "the counts of the day survive a restart");

            r.Now = r.Now.AddDays(1);
            UsageData next = r.Make(true);
            next.Load();
            T.Check(next.Counted("scan_run") == 0 && next.PendingDays().Count == 1 && next.PendingDays()[0] == "2026-12-05", "a later day starts at zero and the day before waits to be sent");
            next.Count("starts");
            T.Check(r.Store.Get(UsageData.DayKey) == "2026-12-06", "the stored day follows the clock");
        }

        static void UsageSending()
        {
            UsageRig r = new UsageRig(true);
            r.Data.SetOn(true);
            r.Data.Count("starts");
            r.Data.Count("report_export");
            r.Data.Count("report_export");
            r.Data.Flush();
            T.Check(r.Data.SendPending(r.Now) && r.Posted.Count == 0, "nothing is sent for the day that is not over");
            r.Now = r.Now.AddDays(1);
            r.Accept = false;
            UsageData d2 = r.Make(true);
            d2.Load();
            T.Check(!d2.SendPending(r.Now) && r.Posted.Count == 1 && d2.PendingDays().Count == 1, "a failed send keeps the day to try again at the next start");
            r.Accept = true;
            T.Check(d2.SendPending(r.Now) && r.Posted.Count == 2 && d2.PendingDays().Count == 0, "a send that works removes the day");
            T.Check(r.Urls[1] == "https://westeurope-5.in.applicationinsights.azure.com/v2/track", "the message goes to the ingestion endpoint");
            Dictionary<string, object> env = FirstEnvelope(r.Posted[1]);
            Dictionary<string, object> bd = (Dictionary<string, object>)((Dictionary<string, object>)env["data"])["baseData"];
            Dictionary<string, object> meas = (Dictionary<string, object>)bd["measurements"];
            Dictionary<string, object> props = (Dictionary<string, object>)bd["properties"];
            T.Check((string)bd["name"] == "DailyUsage" && Convert.ToInt32(meas["report_export"]) == 2 && Convert.ToInt32(meas["starts"]) == 1, "the day is sent as DailyUsage with its counts");
            T.Check((string)props["day"] == "2026-12-05" && (string)props["windowsBuild"] == "26100" && (string)props["installType"] == "msi", "the properties hold the day, the Windows build and the install type");
            Dictionary<string, object> tags = (Dictionary<string, object>)env["tags"];
            T.Check((string)tags["ai.cloud.roleInstance"] == "PatchVice" && (string)tags["ai.location.ip"] == "0.0.0.0" && (string)tags["ai.internal.sdkVersion"] == "patchvice:3.0.0", "no computer name is filled in and the IP is zeroed");
            T.Check((string)tags["ai.user.id"] == r.Data.InstallId && ((string)tags["ai.session.id"]).EndsWith("_2026-12-05", StringComparison.Ordinal), "the user ID is the install ID and the session is the install ID and the day");

            UsageRig old = new UsageRig(true);
            old.Data.SetOn(true);
            old.Store.Set(UsageData.PendingKey, "2026-11-20:starts=4|2026-11-30:starts=2|2026-12-04:starts=1");
            UsageData od = old.Make(true);
            od.Load();
            List<string> days = od.PendingDays();
            T.Check(days.Count == 2 && days[0] == "2026-11-30" && days[1] == "2026-12-04", "counts older than 7 days are dropped");
        }

        static Dictionary<string, object> FirstEnvelope(string body)
        {
            List<object> list = (List<object>)Json.Parse(body);
            return (Dictionary<string, object>)list[0];
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void CrashLocal()
        {
            throw new InvalidOperationException(@"Could not read C:\Users\someone\secret.log at \\FILESRV01\logs line 'password=hunter2'");
        }

        static void UsageCrashAndContent()
        {
            Exception caught = null;
            try { CrashLocal(); } catch (Exception ex) { caught = ex; }
            string text = UsageData.CrashText(caught);
            string[] parts = text.Split('|');
            bool frames = parts.Length >= 2 && parts.Length <= 9;
            for (int i = 1; i < parts.Length; i++) if (!parts[i].StartsWith("PatchVice.", StringComparison.Ordinal)) frames = false;
            T.Check(parts[0] == "System.InvalidOperationException" && frames, "a crash is the exception type and up to 8 frames of PatchVice");
            T.Check(!text.Contains("secret") && !text.Contains("hunter2") && !text.Contains("FILESRV01") && !text.Contains(":\\"), "a crash holds no message, path or line text");
            T.Check(text.Contains("CrashLocal"), "the frames are named Class.Method");

            UsageRig r = new UsageRig(true);
            r.Data.SetOn(true);
            r.Data.RecordCrash(caught);
            T.Check(r.Store.Get(UsageData.CrashKey) == text, "a crash is stored for the next start");
            UsageData next = r.Make(true);
            next.Load();
            T.Check(next.SendPending(r.Now) && r.Posted.Count == 1 && r.Store.Get(UsageData.CrashKey) == null, "a stored crash is sent at the next start, then removed");
            Dictionary<string, object> bd = (Dictionary<string, object>)((Dictionary<string, object>)FirstEnvelope(r.Posted[0])["data"])["baseData"];
            Dictionary<string, object> props = (Dictionary<string, object>)bd["properties"];
            T.Check((string)bd["name"] == "Crash" && (string)props["exception"] == "System.InvalidOperationException" && ((string)props["frames"]).Contains("PatchVice.Tests.UsageTests.CrashLocal"), "the crash event has the type and the frames");
            UsageRig off = new UsageRig(true);
            off.Data.RecordCrash(caught);
            T.Check(off.Store.Get(UsageData.CrashKey) == null, "when usage data is off a crash is not stored");

            // Everything that can be sent, with every counter and a crash, holds only the allowed names and nothing about this PC.
            UsageRig all = new UsageRig(true);
            all.Data.SetOn(true);
            foreach (string name in UsageNames.Counters) all.Data.Count(name);
            all.Data.RecordCrash(caught);
            all.Data.Env = delegate { return RealEnvironment(); };
            string id;
            bool today;
            string pretty = all.Data.Preview(new DateTime(2026, 12, 5, 8, 0, 0, DateTimeKind.Utc), out id, out today);
            all.Now = all.Now.AddDays(1);
            UsageData sender = all.Make(true);
            sender.Env = delegate { return RealEnvironment(); };
            sender.Load();
            sender.SendPending(all.Now);
            string body = all.Posted.Count > 0 ? all.Posted[0] : "";
            T.Check(body.Length > 0 && pretty.Length > 0, "a message with every counter and a crash is built");
            bool names = true;
            string bad = "";
            foreach (object o in (List<object>)Json.Parse(body))
            {
                Dictionary<string, object> env = (Dictionary<string, object>)o;
                Dictionary<string, object> data = (Dictionary<string, object>)env["data"];
                Dictionary<string, object> b2 = (Dictionary<string, object>)data["baseData"];
                foreach (string k in ((Dictionary<string, object>)b2["properties"]).Keys) if (Array.IndexOf(UsageNames.Properties, k) < 0) { names = false; bad += k + " "; }
                foreach (string k in ((Dictionary<string, object>)b2["measurements"]).Keys) if (!UsageNames.IsCounter(k)) { names = false; bad += k + " "; }
                foreach (string k in ((Dictionary<string, object>)env["tags"]).Keys) if (Array.IndexOf(UsageNames.Tags, k) < 0) { names = false; bad += k + " "; }
            }
            T.Check(names, "an envelope has only the allowed property, measurement and tag names " + bad);
            string[] secrets = { Environment.MachineName, Environment.UserName, Environment.UserDomainName };
            bool clean = true;
            foreach (string s in secrets)
                if (!string.IsNullOrEmpty(s) && s.Length >= 4 && (body.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0 || pretty.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0)) { clean = false; bad = s; }
            T.Check(clean, "the JSON never holds the computer name, the user name or the domain name");
            T.Check(!body.Contains(":\\\\") && !pretty.Contains(":\\\\") && !body.Contains("\\\\\\\\") && !pretty.Contains("\\\\\\\\"), "the JSON holds no drive letter path and no UNC path");
            T.Check(!Regex.IsMatch(body, @"[A-Za-z]:\\") && !Regex.IsMatch(body, @"\\\\[A-Za-z0-9]"), "no text in the JSON looks like a path");
            bool rt = false;
            try { rt = Json.Parse(pretty) is List<object>; } catch (Exception) { }
            T.Check(rt, "the pretty printed text is the same JSON");
            T.Check(pretty.Contains("\r\n  {") && pretty.Contains("\"measurements\": {"), "the preview is indented");
        }

        static void UsageNamesInSource()
        {
            string src = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(typeof(UsageTests).Assembly.Location)), "..", "src");
            if (!Directory.Exists(src)) src = "src";
            bool found = false, ok = true;
            string bad = "";
            foreach (string f in Directory.GetFiles(src, "*.cs"))
                foreach (Match m in Regex.Matches(File.ReadAllText(f), "Telemetry\\.Count\\(\"([a-z_]+)\"\\)"))
                {
                    found = true;
                    if (!UsageNames.IsCounter(m.Groups[1].Value)) { ok = false; bad += m.Groups[1].Value + " "; }
                }
            T.Check(found && ok, "every name given to Telemetry.Count is in the fixed list " + bad);

            // The list of counters holds the shell counters and every constant of UsageCounters, found by reflection.
            bool every = true;
            string missing = "";
            foreach (System.Reflection.FieldInfo fi in typeof(UsageCounters).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
            {
                string v = (string)fi.GetRawConstantValue();
                if (v == UsageCounters.PageShown) continue;
                if (!UsageNames.IsCounter(v)) { every = false; missing += v + " "; }
            }
            T.Check(every, "every constant of UsageCounters is a counter " + missing);
            bool pages = true;
            foreach (string id in PageIds.All) if (!UsageNames.IsCounter(UsageNames.PageCounter(id))) pages = false;
            T.Check(pages && UsageNames.PageCounter("drivers") == "page_drivers", "every page has a counter, with an underscore for each dash");
            bool unique = true;
            HashSet<string> seen = new HashSet<string>();
            foreach (string c in UsageNames.Counters) if (!seen.Add(c)) unique = false;
            T.Check(unique, "no counter is listed twice");
            bool clean = true;
            foreach (string c in UsageNames.Counters)
                if (!Regex.IsMatch(c, "^[a-z0-9_]+$")) clean = false;
            T.Check(clean, "a counter name is lower case letters, digits and underscores only");
        }

        static void UsageSettingsAndPolicy()
        {
            SettingDef d = SettingsCatalog.Find("usagedata");
            T.Check(d != null && d.Page == SettingsCatalog.Privacy && d.Title == "Send anonymous usage data", "Settings > Privacy has the usage data toggle");
            bool found = false;
            foreach (SettingDef s in SettingsCatalog.Search("usage data telemetry analytics statistics anonymous")) if (s.Id == "usagedata") found = true;
            T.Check(found, "the usage data setting is found by its search words");
            T.Check(!d.Resettable, "a missing choice is not a default that Reset changes");
            T.Check(UsageData.PolicyKey == @"HKLM\SOFTWARE\Policies\PatchVice" && UsageData.PolicyValue == PolicyNames.DisableUsageData, "the usage data policy is the one in PolicyNames");
            T.Check(!UsageText.What.Contains("log") && !UsageText.Question.Contains("LogVice"), "the texts about usage data are about PatchVice");
        }
    }
}
