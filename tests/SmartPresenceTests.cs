namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;

    public static class SmartPresenceTests
    {
        sealed class Fake : IPresenceProbes
        {
            public int State;
            public List<ConsentEntry> Mic = new List<ConsentEntry>(), Cam = new List<ConsentEntry>();
            public long? Idle;
            public bool Locked;
            public bool Throw;
            public int NotificationState() { if (Throw) throw new InvalidOperationException(); return State; }
            public List<ConsentEntry> Microphone() { return Mic; }
            public List<ConsentEntry> Camera() { return Cam; }
            public long? IdleMilliseconds() { return Idle; }
            public bool SessionLocked() { return Locked; }
        }

        static ConsentEntry Entry(DateTime startUtc, long stop)
        {
            ConsentEntry e = new ConsentEntry();
            e.App = "app";
            e.Start = startUtc.ToFileTimeUtc();
            e.Stop = stop;
            return e;
        }

        static readonly DateTime Now = new DateTime(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc);

        public static void TestStateMapping()
        {
            T.Equal("full screen", SmartPresenceRules.ReasonForState(SmartPresenceRules.Busy), "presence: QUNS_BUSY");
            T.Equal("a full-screen game or video", SmartPresenceRules.ReasonForState(SmartPresenceRules.D3dFullScreen), "presence: D3D");
            T.Equal("presenting", SmartPresenceRules.ReasonForState(SmartPresenceRules.Presentation), "presence: presentation");
            T.Equal("a full-screen app", SmartPresenceRules.ReasonForState(SmartPresenceRules.App), "presence: app");
            T.Check(SmartPresenceRules.ReasonForState(SmartPresenceRules.AcceptsNotifications) == null, "presence: accepts notifications is free");
            T.Check(SmartPresenceRules.ReasonForState(SmartPresenceRules.NotPresent) == null, "presence: not present is not busy");
            T.Check(SmartPresenceRules.ReasonForState(0) == null, "presence: unknown is free");
        }

        public static void TestConsent()
        {
            T.Check(SmartPresenceRules.InUse(Entry(Now.AddMinutes(-5), 0), Now), "presence: start set, stop 0 is in use");
            T.Check(!SmartPresenceRules.InUse(Entry(Now.AddMinutes(-5), Now.AddMinutes(-1).ToFileTimeUtc()), Now), "presence: stop set is not in use");
            ConsentEntry never = new ConsentEntry();
            T.Check(!SmartPresenceRules.InUse(never, Now), "presence: never used");
            T.Check(!SmartPresenceRules.InUse(Entry(Now.AddHours(-13), 0), Now), "presence: a 13 hour old entry is left over");
            T.Check(!SmartPresenceRules.InUse(null, Now), "presence: null entry");
            ConsentEntry bad = new ConsentEntry();
            bad.Start = long.MaxValue;
            T.Check(!SmartPresenceRules.InUse(bad, Now), "presence: a nonsense time is not in use");
        }

        public static void TestIdle()
        {
            T.Equal(0, SmartPresenceRules.IdleMinutes(59999), "presence: under a minute");
            T.Equal(15, SmartPresenceRules.IdleMinutes(15L * 60000 + 5), "presence: 15 minutes");
            T.Check(SmartPresenceRules.IdleMinutes(null) == null, "presence: idle unknown");
            T.Equal(0, SmartPresenceRules.IdleMinutes(-5), "presence: negative idle");
            T.Equal(5000L, SmartPresenceRules.IdleMillisecondsFromTicks(10000, 5000), "presence: tick difference");
            T.Equal(2000L, SmartPresenceRules.IdleMillisecondsFromTicks(1000, uint.MaxValue - 999), "presence: tick wrap");
        }

        public static void TestReadingPriority()
        {
            PresenceReading r = SmartPresenceRules.Read(SmartPresenceRules.Presentation, true, false, 0, false);
            T.Equal("presenting", r.BusyReason, "presence: presenting wins over a call");
            r = SmartPresenceRules.Read(SmartPresenceRules.D3dFullScreen, true, false, 0, false);
            T.Equal("in a call", r.BusyReason, "presence: a call wins over full screen");
            r = SmartPresenceRules.Read(SmartPresenceRules.AcceptsNotifications, false, true, 120000, true);
            T.Check(r.Busy && r.BusyReason == "in a call" && r.IdleMinutes == 2 && r.Locked, "presence: camera is a call, idle and lock carried");
            r = SmartPresenceRules.Read(SmartPresenceRules.AcceptsNotifications, false, false, null, false);
            T.Check(!r.Busy && r.BusyReason == null && r.IdleMinutes == null, "presence: free");
        }

        public static void TestSample()
        {
            Fake f = new Fake();
            f.State = SmartPresenceRules.Busy;
            f.Idle = 3 * 60000;
            f.Locked = true;
            SmartPresence p = new SmartPresence(f, delegate { return Now; });
            PresenceReading r = p.Sample();
            T.Check(r.Busy && r.BusyReason == "full screen" && r.IdleMinutes == 3 && r.Locked, "presence: sample from probes");
            f.State = 5;
            f.Mic.Add(Entry(Now.AddMinutes(-2), 0));
            T.Equal("in a call", p.Sample().BusyReason, "presence: microphone in use");
            f.Mic.Clear();
            f.Throw = true;
            r = p.Sample();
            T.Check(!r.Busy, "presence: a failing probe is not busy");
        }
    }
}
