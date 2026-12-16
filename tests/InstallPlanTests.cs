namespace PatchVice.Tests
{
    using System.Collections.Generic;
    using System.Threading;

    public static class InstallPlanTests
    {
        static ScanResult Demo(Vendor v)
        {
            return DemoDevice.Scan(v, null, CancellationToken.None);
        }

        static List<UpdateFinding> Ticked(ScanResult r)
        {
            return PcText.Ticked(r.Findings);
        }

        public static void TestPlanOrdersBiosLastAndNamesPasswordMode()
        {
            ScanResult r = Demo(Vendor.Dell);
            r.Device.OnAcPower = true;
            r.Device.RebootPending = false;
            InstallPlan p = InstallPlan.Make(Ticked(r), r.Device, true, false, false, false, false);
            T.Check(p.Blocker == null, "no blocker: " + p.Blocker);
            T.Check(p.HasBios, "has bios");
            T.Equal(UpdateKind.Bios, p.Items[p.Items.Count - 1].Update.Kind, "bios last");
            T.Equal(InstallPlan.PasswordText, p.PasswordMode, "dell password text");
            T.Check(p.TotalSize > 0, "size");
            T.Check(p.NeedsRestart, "restart");

            ScanResult h = Demo(Vendor.HP);
            h.Device.OnAcPower = true;
            h.Device.RebootPending = false;
            T.Equal(InstallPlan.PasswordFile, InstallPlan.Make(Ticked(h), h.Device, true, false, false, false, false).PasswordMode, "hp password file");

            ScanResult l = Demo(Vendor.Lenovo);
            l.Device.OnAcPower = true;
            l.Device.RebootPending = false;
            T.Equal(InstallPlan.PasswordNone, InstallPlan.Make(Ticked(l), l.Device, true, false, false, false, false).PasswordMode, "lenovo none");
        }

        public static void TestPlanBlockers()
        {
            ScanResult r = Demo(Vendor.Dell);
            r.Device.OnAcPower = true;
            r.Device.RebootPending = false;
            List<UpdateFinding> t = Ticked(r);
            T.Check(InstallPlan.Make(t, r.Device, true, true, false, false, false).Blocker.StartsWith("Read only"), "read only");
            T.Check(InstallPlan.Make(t, r.Device, false, false, false, false, false).Blocker.Contains("administrator"), "admin");
            T.Check(InstallPlan.Make(t, r.Device, true, false, true, false, false).Blocker.Contains("BIOS"), "policy bios");
            T.Check(InstallPlan.Make(new List<UpdateFinding>(), r.Device, true, false, false, false, false).Blocker != null, "empty");

            r.Device.OnAcPower = false;
            r.Device.BatteryPercent = 80;
            T.Check(InstallPlan.Make(t, r.Device, true, false, false, false, false).Blocker.Contains("BIOS"), "bios on battery");
            T.Check(InstallPlan.Make(t, r.Device, true, false, false, true, true).Blocker.Contains("mains"), "policy ac wins over allow");
            T.Check(InstallPlan.Make(t, r.Device, true, false, false, false, true).Blocker == null, "allowed on battery");

            // Without the BIOS, battery is fine.
            List<UpdateFinding> noBios = t.FindAll(delegate (UpdateFinding f) { return f.Update.Kind != UpdateKind.Bios; });
            T.Check(InstallPlan.Make(noBios, r.Device, true, false, false, false, false).Blocker == null, "drivers on battery");

            r.Device.OnAcPower = true;
            r.Device.RebootPending = true;
            T.Check(InstallPlan.Make(t, r.Device, true, false, false, false, false).Blocker.Contains("restart"), "pending restart blocks bios");
            r.Device.RebootPending = false;
            r.Device.OnAcPower = null;
            r.Device.BatteryPercent = 12;
            T.Check(InstallPlan.Make(t, r.Device, true, false, false, false, false).Blocker.Contains("30%"), "low battery");
        }

        public static void TestSessionProgressAndCancel()
        {
            ScanResult r = Demo(Vendor.Dell);
            List<UpdateFinding> items = InstallerRules.Order(Ticked(r));
            InstallSession s = new InstallSession(items);
            T.Equal(0, s.Overall, "starts at 0");
            T.Check(s.RequestCancel(), "cancel with nothing running stops now");

            s = new InstallSession(items);
            InstallProgress p = new InstallProgress { Index = 1, Count = items.Count, Finding = items[0], Step = "Downloading", Percent = 50 };
            T.Check(!s.Apply(p), "no cancel asked");
            T.Check(s.Overall > 0 && s.Overall < 100, "partway");
            T.Check(s.RequestCancel(), "downloading can stop now");

            s = new InstallSession(items);
            s.Apply(new InstallProgress { Index = 1, Count = items.Count, Finding = items[0], Step = "Installing", Percent = 0 });
            T.Check(!s.RequestCancel(), "installing is not interrupted");
            T.Check(s.CancelRequested, "flag set");
            T.Check(s.Apply(new InstallProgress { Index = 1, Count = items.Count, Finding = items[0], Step = "Done", Percent = 100 }), "stop when that one ends");

            s = new InstallSession(items);
            foreach (UpdateFinding f in items) s.Apply(new InstallProgress { Finding = f, Step = "Done", Percent = 100 });
            T.Equal(100, s.Overall, "all done");
        }

        public static void TestSummary()
        {
            ScanResult r = Demo(Vendor.Dell);
            List<UpdateFinding> items = InstallerRules.Order(Ticked(r));
            List<InstallOutcome> ok = new List<InstallOutcome>();
            foreach (UpdateFinding f in items)
            {
                InstallOutcome o = new InstallOutcome();
                o.Finding = f;
                o.Result = f.Update.Kind == UpdateKind.Bios ? InstallResult.SuccessReboot : InstallResult.Success;
                ok.Add(o);
            }
            InstallSummary s = InstallSession.Summarize(ok, items.Count);
            T.Equal(StatusTone.Good, s.Tone, "good");
            T.Check(s.RestartNeeded && s.Detail.Contains("Restart"), "restart note");
            ok[0].Result = InstallResult.Failed;
            s = InstallSession.Summarize(ok, items.Count);
            T.Equal(StatusTone.Bad, s.Tone, "bad");
            T.Equal(1, s.Failed, "one failed");
            ok[0].Result = InstallResult.Cancelled;
            s = InstallSession.Summarize(ok, items.Count);
            T.Equal(StatusTone.Warn, s.Tone, "warn");
            T.Equal(1, s.NotRun, "one not run");
            s = InstallSession.Summarize(new List<InstallOutcome>(), 3);
            T.Equal(StatusTone.Info, s.Tone, "nothing");
            T.Equal(3, s.NotRun, "missing counted");
        }

        public static void TestConfirmText()
        {
            ScanResult r = Demo(Vendor.Dell);
            r.Device.OnAcPower = true;
            r.Device.RebootPending = false;
            InstallPlan p = InstallPlan.Make(Ticked(r), r.Device, true, false, false, false, false);
            T.Check(InstallConfirm.HeadText(p).StartsWith("Install " + p.Items.Count + " updates"), "head");
            string list = InstallConfirm.ListText(p, 2);
            T.Check(list.Contains("and " + (p.Items.Count - 2) + " more"), "more line");
            T.Check(!list.Contains("→"), "ascii arrows");
        }
    }
}
