namespace PatchVice
{
    using System;
    using System.Collections.Generic;

    // Made-up reports for the Holds tab (screenshots and the demo): the 120 demo PCs of DemoFleetSmart, with the updates they installed
    // and the ones that failed. Names of the updates are made up too.
    public static class DemoFleetHolds
    {
        public const string BadBios = "lenovo:n3xgt12w";
        public const string BadDriver = "dell:4gk7w";
        public const string Flaky = "hp:sp148211";
        public const string Fine = "dell:r7p2y";
        public const string Docks = "lenovo:n3xtd05w";
        public const string Pinned = "hp:sp147990";

        public static List<SmartDevice> Devices()
        {
            List<SmartDevice> l = DemoFleetSmart.Devices();
            int pilot = 0, early = 0, broad = 0;
            foreach (SmartDevice d in l)
            {
                Pv1Status s = d.Status;
                if (s == null) continue;
                s.FailedKeys = new List<string>();
                s.InstalledKeys = new List<string>();
                if (s.Ring == "Pilot")
                {
                    pilot++;
                    s.InstalledKeys.Add(Fine);
                    // The bad BIOS failed on 3 of the Pilot PCs, the driver on 2 of them.
                    if (pilot <= 3) s.FailedKeys.Add(BadBios); else s.InstalledKeys.Add(BadBios);
                    if (pilot % 5 == 0) s.FailedKeys.Add(BadDriver); else if (pilot % 5 == 1) s.InstalledKeys.Add(BadDriver);
                    if (pilot == 4) s.FailedKeys.Add(Pinned); else if (pilot % 2 == 0) s.InstalledKeys.Add(Pinned);
                }
                else if (s.Ring == "Early")
                {
                    early++;
                    s.InstalledKeys.Add(Fine);
                    if (early % 4 == 0) s.InstalledKeys.Add(Docks);
                    if (early == 2) s.FailedKeys.Add(Flaky); else if (early % 3 == 0) s.InstalledKeys.Add(Flaky);
                    if (early == 7) s.FailedKeys.Add(BadDriver);
                }
                else
                {
                    broad++;
                    if (broad % 6 == 0) s.InstalledKeys.Add(Fine);
                    if (broad == 3) s.FailedKeys.Add(Docks);
                }
            }
            return l;
        }

        public static FleetHoldOverrides Overrides()
        {
            FleetHoldOverrides o = new FleetHoldOverrides();
            FleetHoldOverride p = new FleetHoldOverride();
            p.Key = Pinned; p.Mode = FleetHoldOverride.Pin; p.PinnedHold = true; p.PinnedText = "Pinned: failed on 1 of 6 Pilot PCs, kept until the vendor fixes it"; p.At = DemoFleet.Now.ToUniversalTime();
            o.Set(p);
            return o;
        }
    }
}
