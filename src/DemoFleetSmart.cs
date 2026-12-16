namespace PatchVice
{
    using System;
    using System.Collections.Generic;

    // Made-up Smart updates status for the 120 demo devices (screenshots and the demo): the lines go through the real PV1 reader.
    public static class DemoFleetSmart
    {
        public static List<SmartScript> Scripts()
        {
            List<SmartScript> l = new List<SmartScript>();
            l.Add(Script("5b1c0a10-2d3e-4f50-8a61-7b8c9d0e1f21", "PatchVice Smart updates status", "1.1.0"));
            l.Add(Script("5b1c0a10-2d3e-4f50-8a61-7b8c9d0e1f22", "Windows - Disk cleanup", "2"));
            return l;
        }

        static SmartScript Script(string id, string name, string version)
        {
            SmartScript s = new SmartScript();
            s.Id = id;
            s.Name = name;
            s.Publisher = "Vice Lab";
            s.Version = version;
            return s;
        }

        public static List<SmartDevice> Devices()
        {
            DateTime now = DemoFleet.Now;
            List<SmartDevice> l = new List<SmartDevice>();
            int i = 0;
            foreach (FleetDevice f in DemoFleet.Fleet().Devices)
            {
                i++;
                SmartDevice d = new SmartDevice();
                d.Id = f.Id;
                d.Name = f.Name;
                d.Model = f.Model;
                d.Manufacturer = f.Manufacturer;
                d.User = f.User;
                d.DetectionState = "success";
                bool silent = i % 37 == 5;
                bool stale = i % 23 == 7;
                d.LastReport = (silent ? now.AddDays(-5 - i % 3) : stale ? now.AddDays(-4) : now.AddHours(-(i % 20) - 1)).ToUniversalTime();
                if (!silent)
                {
                    Pv1Status s = new Pv1Status();
                    s.Ring = i % 10 == 0 ? "Pilot" : i % 10 <= 3 ? "Early" : "Broad";
                    s.Schedule = s.Ring == "Pilot" && i % 20 == 0 ? "Daily" : s.Ring == "Broad" && i % 9 == 0 ? "Monthly" : "Weekly";
                    s.On = i % 31 != 4;
                    s.Waiting = (i * 7) % 6;
                    s.Installed = (i * 5) % 4;
                    s.Held = i % 13 == 0 ? 1 : 0;
                    s.Health = i % 29 == 3 ? 1 : 0;
                    s.RestartPending = i % 4 == 0;
                    if (s.RestartPending == true)
                        s.Deadline = i % 17 == 0 ? now.AddHours(-6 - i % 5) : now.AddHours(12 + (i % 5) * 9);
                    s.Run = d.LastReport.Value.ToLocalTime().AddMinutes(-3);
                    if (i % 41 == 6) s.Error = "The Thunderbolt firmware could not be downloaded (0x80072EE7).";
                    s.Summary = s.Waiting + (s.Waiting == 1 ? " update waits" : " updates wait") + ", " + s.Installed + " installed." +
                        (s.RestartPending == true ? " A restart is needed." : "");
                    d.Status = Pv1.Parse(Pv1.Line(s));
                }
                l.Add(d);
            }
            return l;
        }
    }
}
