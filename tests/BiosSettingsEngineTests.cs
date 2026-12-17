namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;

    // Fakes shared by the BIOS settings tests.
    public sealed class FakeBiosWmi : IBiosWmi
    {
        public Dictionary<string, List<Dictionary<string, object>>> Rows = new Dictionary<string, List<Dictionary<string, object>>>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> MissingNamespaces = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public BiosWmiProblem? FailAll;
        public List<string> Calls = new List<string>();
        public Dictionary<string, object> LastArgs;
        public Func<string, string, Dictionary<string, object>, Dictionary<string, object>> OnCall;
        public string ThrowOnCall;

        public static Dictionary<string, object> Row(params object[] kv)
        {
            Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i + 1 < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
            return d;
        }

        public FakeBiosWmi Add(string ns, string cls, Dictionary<string, object> row)
        {
            string key = ns + "|" + cls;
            if (!Rows.ContainsKey(key)) Rows[key] = new List<Dictionary<string, object>>();
            Rows[key].Add(row);
            return this;
        }

        public List<Dictionary<string, object>> Query(string ns, string className)
        {
            if (FailAll.HasValue) throw new BiosWmiException(FailAll.Value, "failed");
            if (MissingNamespaces.Contains(ns)) throw new BiosWmiException(BiosWmiProblem.NamespaceMissing, "no namespace");
            List<Dictionary<string, object>> l;
            if (!Rows.TryGetValue(ns + "|" + className, out l)) throw new BiosWmiException(BiosWmiProblem.ClassMissing, "no class");
            return l;
        }

        public Dictionary<string, object> Call(string ns, string className, string method, Dictionary<string, object> args)
        {
            if (MissingNamespaces.Contains(ns)) throw new BiosWmiException(BiosWmiProblem.NamespaceMissing, "no namespace");
            if (ThrowOnCall != null) throw new BiosWmiException(BiosWmiProblem.Other, ThrowOnCall);
            Calls.Add(className + "." + method);
            LastArgs = args;
            if (OnCall != null) return OnCall(className, method, args);
            return new Dictionary<string, object>();
        }
    }

    public sealed class FakeBiosProvider : IBiosSettingsProvider
    {
        public Vendor V = Vendor.Dell;
        public BiosReadResult Result = new BiosReadResult();
        public List<string> Applied = new List<string>();
        public Func<string, string, BiosApplyResult> OnApply;
        public Vendor Vendor { get { return V; } }
        public int Reads;
        public BiosReadResult Read() { Reads++; return Result; }
        public BiosApplyResult Apply(string n, string v, string pw)
        {
            Applied.Add(n + "=" + v + (pw != null ? "|pw" : ""));
            if (OnApply != null) return OnApply(n, v);
            return BiosProviderText.Result(BiosCode.Ok);
        }
    }

    public sealed class FakeBiosBitLocker : IBiosBitLocker
    {
        public bool? On = true;
        public string SuspendError;
        public List<string> Log = new List<string>();
        public bool? ProtectionOn() { Log.Add("state"); return On; }
        public string SuspendOneRestart() { Log.Add("suspend"); return SuspendError; }
        public string Resume() { Log.Add("resume"); return null; }
    }

    public sealed class FakeBiosPlatform : IBiosPlatform
    {
        public bool? Uefi = true;
        public bool? BootedUefi() { return Uefi; }
    }

    public static class BiosKit
    {
        // A Dell BIOS with typical enumeration rows.
        public static BiosReadResult Dell(string secureBoot, string legacy, bool? adminPw)
        {
            BiosReadResult r = new BiosReadResult();
            r.Vendor = Vendor.Dell;
            string[] ed = { "Enabled", "Disabled" };
            r.Settings.Add(new BiosRawSetting("SecureBoot", secureBoot, ed));
            r.Settings.Add(new BiosRawSetting("TpmSecurity", "Enabled", ed));
            r.Settings.Add(new BiosRawSetting("Virtualization", "Disabled", ed));
            r.Settings.Add(new BiosRawSetting("VtForDirectIo", "Enabled", ed));
            r.Settings.Add(new BiosRawSetting("WakeOnLan", "Disabled", "Disabled", "LanOnly", "LanWlan"));
            r.Settings.Add(new BiosRawSetting("UsbBootSupport", "Enabled", ed));
            if (legacy != null) r.Settings.Add(new BiosRawSetting("LegacyOrom", legacy, ed));
            r.Settings.Add(new BiosRawSetting("BootSequence", "UEFI: NVMe", new string[0]) { ReadOnly = true });
            r.AdminPasswordSet = adminPw;
            if (adminPw.HasValue) r.Settings.Add(new BiosRawSetting(BiosSettingsMap.AdminPasswordRaw, adminPw.Value ? "Yes" : "No", "Yes", "No") { ReadOnly = true });
            return r;
        }

        public static Dictionary<string, string> Want(params string[] kv)
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            for (int i = 0; i + 1 < kv.Length; i += 2) d[kv[i]] = kv[i + 1];
            return d;
        }

        public static BiosSettingState State(List<BiosSettingState> l, string name)
        {
            foreach (BiosSettingState s in l) if (s.Name == name) return s;
            return null;
        }

        public static BiosContext Ctx(bool? uefi, bool pw)
        {
            BiosContext c = new BiosContext();
            c.BootedUefi = uefi;
            c.PasswordAvailable = pw;
            return c;
        }
    }

    public static class BiosSettingsEngineTests
    {
        static List<BiosSettingState> Cmp(BiosReadResult r, Dictionary<string, string> want, bool? uefi, bool pw)
        {
            return BiosSettingsEngine.Compare(r, Vendor.Dell, want, BiosKit.Ctx(uefi, pw));
        }

        public static void TestCompareStatuses()
        {
            BiosReadResult r = BiosKit.Dell("Disabled", "Disabled", false);
            List<BiosSettingState> l = Cmp(r, BiosKit.Want(BiosNames.Virtualization, "On", BiosNames.VtD, "On", BiosNames.BootFromUsb, "Off", BiosNames.BootFromNetwork, "Off"), true, false);
            T.Equal(BiosNames.All.Length, l.Count, "compare: one state per known setting");
            T.Equal(BiosSettingStatus.Differs, BiosKit.State(l, BiosNames.Virtualization).Status, "compare: virtualization differs");
            T.Equal("Off", BiosKit.State(l, BiosNames.Virtualization).CurrentNormalized, "compare: normalized current");
            T.Equal("Disabled", BiosKit.State(l, BiosNames.Virtualization).Current, "compare: vendor current");
            T.Equal("Virtualization", BiosKit.State(l, BiosNames.Virtualization).VendorName, "compare: vendor name");
            T.Equal(BiosSettingStatus.Ok, BiosKit.State(l, BiosNames.VtD).Status, "compare: vtd matches");
            T.Equal(BiosSettingStatus.Differs, BiosKit.State(l, BiosNames.BootFromUsb).Status, "compare: usb boot differs");
            T.Equal(BiosSettingStatus.NotSupported, BiosKit.State(l, BiosNames.BootFromNetwork).Status, "compare: setting the BIOS lacks is not supported");
            T.Equal(BiosSettingStatus.Unknown, BiosKit.State(l, BiosNames.WakeOnLan).Status, "compare: not configured");
            T.Check(BiosKit.State(l, BiosNames.Virtualization).Text.Contains("your administrator wants on"), "compare: plain text says what is wanted: " + BiosKit.State(l, BiosNames.Virtualization).Text);
            T.Equal(2, BiosSettingsEngine.DifferingCount(l), "compare: two differ");
            T.Equal(2, BiosSettingsEngine.ChangeableCount(l), "compare: two can be changed");
        }

        public static void TestVendorValueIsAccepted()
        {
            BiosReadResult r = BiosKit.Dell("Disabled", "Disabled", false);
            List<BiosSettingState> l = Cmp(r, BiosKit.Want(BiosNames.Virtualization, "Disabled", BiosNames.WakeOnLan, "LanWlan"), true, false);
            T.Equal(BiosSettingStatus.Ok, BiosKit.State(l, BiosNames.Virtualization).Status, "compare: a vendor value that means off matches");
            T.Equal(BiosSettingStatus.Differs, BiosKit.State(l, BiosNames.WakeOnLan).Status, "compare: a vendor value for Wake on LAN");
            BiosPlan p = BiosSettingsEngine.Plan(l, r, Vendor.Dell, BiosKit.Ctx(true, false));
            T.Equal(1, p.Changes.Count, "plan: one change");
            T.Equal("LanWlan", p.Changes[0].VendorValue, "plan: the vendor value is written as the BIOS lists it");
        }

        public static void TestWakeOnLanOnWritesLanOnly()
        {
            BiosReadResult r = BiosKit.Dell("Enabled", "Disabled", false);
            BiosPlan p = BiosSettingsEngine.Plan(Cmp(r, BiosKit.Want(BiosNames.WakeOnLan, "On"), true, false), r, Vendor.Dell, BiosKit.Ctx(true, false));
            T.Equal("LanOnly", p.Changes[0].VendorValue, "plan: On for Wake on LAN is LanOnly");
        }

        public static void TestReadOnlySettings()
        {
            BiosReadResult r = BiosKit.Dell("Enabled", "Disabled", true);
            List<BiosSettingState> l = Cmp(r, BiosKit.Want(BiosNames.Tpm, "Off", BiosNames.AdminPasswordSet, "No", BiosNames.BootOrder, "x"), true, true);
            foreach (string n in new string[] { BiosNames.Tpm, BiosNames.AdminPasswordSet, BiosNames.BootOrder })
            {
                BiosSettingState s = BiosKit.State(l, n);
                T.Equal(BiosSettingStatus.ReadOnly, s.Status, "readonly: " + n + " stays read only");
            }
            T.Check(BiosKit.State(l, BiosNames.Tpm).Text.Contains("does not change"), "readonly: text says PatchVice does not change it");
            BiosPlan p = BiosSettingsEngine.Plan(l, r, Vendor.Dell, BiosKit.Ctx(true, true));
            T.Equal(0, p.Changes.Count, "readonly: nothing planned");
            T.Equal(3, p.Blocked.Count, "readonly: listed as blocked");
            T.Equal(BiosSettingStatus.ReadOnly, BiosKit.State(Cmp(r, new Dictionary<string, string>(), true, true), BiosNames.Tpm).Status, "readonly: no policy still read only");
        }

        public static void TestPlanNeverPlansReadOnlyEvenWhenStatesSayDiffers()
        {
            BiosReadResult r = BiosKit.Dell("Enabled", "Disabled", false);
            List<BiosSettingState> l = Cmp(r, BiosKit.Want(BiosNames.Tpm, "Off"), true, false);
            BiosSettingState s = BiosKit.State(l, BiosNames.Tpm);
            s.Status = BiosSettingStatus.Differs;
            BiosPlan p = BiosSettingsEngine.Plan(l, r, Vendor.Dell, BiosKit.Ctx(true, false));
            T.Equal(0, p.Changes.Count, "plan: a forged Differs for the TPM is not planned");
            T.Equal(1, p.Blocked.Count, "plan: and is blocked");
        }

        public static void TestSecureBootRules()
        {
            // Towards On on a UEFI PC with legacy off: planned, with the presence flag.
            BiosReadResult r = BiosKit.Dell("Disabled", "Disabled", false);
            List<BiosSettingState> l = Cmp(r, BiosKit.Want(BiosNames.SecureBoot, "On"), true, false);
            T.Equal(BiosSettingStatus.Differs, BiosKit.State(l, BiosNames.SecureBoot).Status, "secureboot: on, uefi, legacy off");
            BiosPlan p = BiosSettingsEngine.Plan(l, r, Vendor.Dell, BiosKit.Ctx(true, false));
            T.Equal(1, p.Changes.Count, "secureboot: planned");
            T.Check(p.Changes[0].NeedsPresence && p.NeedsPresence, "secureboot: needs presence");
            T.Check(p.NeedsBitLockerSuspend, "secureboot: needs the BitLocker suspend");

            // Legacy mode.
            l = Cmp(r, BiosKit.Want(BiosNames.SecureBoot, "On"), false, false);
            T.Equal(BiosSettingStatus.Refused, BiosKit.State(l, BiosNames.SecureBoot).Status, "secureboot: legacy Windows is refused");
            T.Check(BiosKit.State(l, BiosNames.SecureBoot).Text.Contains("would not boot"), "secureboot: text says the PC would not boot");
            T.Equal(0, BiosSettingsEngine.Plan(l, r, Vendor.Dell, BiosKit.Ctx(false, false)).Changes.Count, "secureboot: nothing planned in legacy mode");
            // Not known.
            l = Cmp(r, BiosKit.Want(BiosNames.SecureBoot, "On"), null, false);
            T.Equal(BiosSettingStatus.Refused, BiosKit.State(l, BiosNames.SecureBoot).Status, "secureboot: unknown firmware type is refused");
            // CSM on.
            BiosReadResult csm = BiosKit.Dell("Disabled", "Enabled", false);
            l = Cmp(csm, BiosKit.Want(BiosNames.SecureBoot, "On"), true, false);
            T.Equal(BiosSettingStatus.Refused, BiosKit.State(l, BiosNames.SecureBoot).Status, "secureboot: legacy option ROMs on is refused");
            T.Check(BiosKit.State(l, BiosNames.SecureBoot).Text.Contains("legacy boot"), "secureboot: text names legacy boot");
            T.Equal(0, BiosSettingsEngine.Plan(l, csm, Vendor.Dell, BiosKit.Ctx(true, false)).Changes.Count, "secureboot: nothing planned with CSM on");
            // Never towards Off.
            BiosReadResult on = BiosKit.Dell("Enabled", "Disabled", false);
            l = Cmp(on, BiosKit.Want(BiosNames.SecureBoot, "Off"), true, false);
            T.Equal(BiosSettingStatus.Refused, BiosKit.State(l, BiosNames.SecureBoot).Status, "secureboot: never towards off");
            T.Equal(0, BiosSettingsEngine.Plan(l, on, Vendor.Dell, BiosKit.Ctx(true, false)).Changes.Count, "secureboot: off is not planned");
            // Forged Differs for Off is refused by the plan too.
            BiosSettingsEngine.Compare(on, Vendor.Dell, BiosKit.Want(BiosNames.SecureBoot, "Off"), BiosKit.Ctx(true, false));
            List<BiosSettingState> forged = Cmp(on, BiosKit.Want(BiosNames.SecureBoot, "Off"), true, false);
            BiosKit.State(forged, BiosNames.SecureBoot).Status = BiosSettingStatus.Differs;
            T.Equal(0, BiosSettingsEngine.Plan(forged, on, Vendor.Dell, BiosKit.Ctx(true, false)).Changes.Count, "secureboot: forged state towards off is not planned");
        }

        public static void TestSureAdminRefuses()
        {
            BiosReadResult r = BiosKit.Dell("Disabled", "Disabled", false);
            r.ManagedBySureAdmin = true;
            List<BiosSettingState> l = Cmp(r, BiosKit.Want(BiosNames.Virtualization, "On"), true, true);
            BiosSettingState s = BiosKit.State(l, BiosNames.Virtualization);
            T.Equal(BiosSettingStatus.Refused, s.Status, "sure admin: refused");
            T.Check(s.Text.Contains("Sure Admin"), "sure admin: text");
            T.Equal(0, BiosSettingsEngine.Plan(l, r, Vendor.Dell, BiosKit.Ctx(true, true)).Changes.Count, "sure admin: nothing planned");
        }

        public static void TestValueNotAllowedAndBiosReadOnly()
        {
            BiosReadResult r = BiosKit.Dell("Disabled", "Disabled", false);
            List<BiosSettingState> l = Cmp(r, BiosKit.Want(BiosNames.WakeOnLan, "Sometimes", BiosNames.Virtualization, "On"), true, false);
            T.Equal(BiosSettingStatus.Refused, BiosKit.State(l, BiosNames.WakeOnLan).Status, "allowed: a value the BIOS does not list is refused");
            T.Check(BiosKit.State(l, BiosNames.WakeOnLan).Text.Contains("allows"), "allowed: text lists what is allowed");
            // The BIOS gives no list: nothing is guessed.
            BiosReadResult empty = BiosKit.Dell("Disabled", "Disabled", false);
            empty.Find("Virtualization").Allowed.Clear();
            l = Cmp(empty, BiosKit.Want(BiosNames.Virtualization, "On"), true, false);
            T.Equal(BiosSettingStatus.Refused, BiosKit.State(l, BiosNames.Virtualization).Status, "allowed: no list, no write");
            // A setting the BIOS says is read only.
            BiosReadResult ro = BiosKit.Dell("Disabled", "Disabled", false);
            ro.Find("Virtualization").ReadOnly = true;
            l = Cmp(ro, BiosKit.Want(BiosNames.Virtualization, "On"), true, false);
            T.Equal(BiosSettingStatus.Refused, BiosKit.State(l, BiosNames.Virtualization).Status, "allowed: BIOS read only is refused");
        }

        public static void TestNeedsPassword()
        {
            BiosReadResult r = BiosKit.Dell("Disabled", "Disabled", true);
            List<BiosSettingState> l = Cmp(r, BiosKit.Want(BiosNames.Virtualization, "On"), true, false);
            T.Equal(BiosSettingStatus.NeedsPassword, BiosKit.State(l, BiosNames.Virtualization).Status, "password: needed");
            T.Check(BiosKit.State(l, BiosNames.Virtualization).Text.Contains("BIOS password"), "password: text");
            BiosPlan p = BiosSettingsEngine.Plan(l, r, Vendor.Dell, BiosKit.Ctx(true, false));
            T.Equal(0, p.Changes.Count, "password: nothing planned without it");
            T.Equal(1, p.Blocked.Count, "password: blocked");
            l = Cmp(r, BiosKit.Want(BiosNames.Virtualization, "On"), true, true);
            T.Equal(BiosSettingStatus.Differs, BiosKit.State(l, BiosNames.Virtualization).Status, "password: with it, it can be changed");
            // A forged Differs without a password is not planned.
            List<BiosSettingState> f = Cmp(r, BiosKit.Want(BiosNames.Virtualization, "On"), true, false);
            BiosKit.State(f, BiosNames.Virtualization).Status = BiosSettingStatus.Differs;
            T.Equal(0, BiosSettingsEngine.Plan(f, r, Vendor.Dell, BiosKit.Ctx(true, false)).Changes.Count, "password: forged state without a password is not planned");
        }

        public static void TestNotSupportedBios()
        {
            BiosReadResult r = new BiosReadResult();
            r.NotSupported = true;
            List<BiosSettingState> l = Cmp(r, BiosKit.Want(BiosNames.Virtualization, "On"), true, false);
            T.Equal(BiosSettingStatus.NotSupported, BiosKit.State(l, BiosNames.Virtualization).Status, "unsupported: every setting");
            T.Equal(0, BiosSettingsEngine.DifferingCount(l), "unsupported: none differ");
        }

        // ---- ApplyNow ----

        static BiosPlan TwoChanges(out FakeBiosProvider p)
        {
            BiosReadResult r = BiosKit.Dell("Disabled", "Disabled", false);
            p = new FakeBiosProvider();
            p.Result = r;
            return BiosSettingsEngine.Plan(Cmp(r, BiosKit.Want(BiosNames.Virtualization, "On", BiosNames.BootFromUsb, "Off"), true, false), r, Vendor.Dell, BiosKit.Ctx(true, false));
        }

        public static void TestApplySuspendsBitLockerFirst()
        {
            FakeBiosProvider p;
            BiosPlan plan = TwoChanges(out p);
            FakeBiosBitLocker bl = new FakeBiosBitLocker();
            List<string> log = new List<string>();
            BiosApplyOutcome o = BiosSettingsEngine.ApplyNow(p, plan, null, bl, CancellationToken.None, log.Add);
            T.Equal("state,suspend", string.Join(",", bl.Log.ToArray()), "apply: BitLocker is suspended once");
            T.Equal(2, p.Applied.Count, "apply: both written");
            T.Equal(2, o.Applied, "apply: outcome counts");
            T.Check(o.Ok && o.RestartNeeded && o.BitLockerSuspended, "apply: ok, restart needed, BitLocker suspended");
            T.Check(o.Text.Contains("after a restart") && o.Text.Contains("BitLocker is suspended for one restart"), "apply: the person is told: " + o.Text);
        }

        public static void TestApplyStopsWhenBitLockerCannotBeSuspended()
        {
            FakeBiosProvider p;
            BiosPlan plan = TwoChanges(out p);
            FakeBiosBitLocker bl = new FakeBiosBitLocker();
            bl.SuspendError = "access denied";
            BiosApplyOutcome o = BiosSettingsEngine.ApplyNow(p, plan, null, bl, CancellationToken.None, null);
            T.Equal(0, p.Applied.Count, "bitlocker: nothing written when it cannot be suspended");
            T.Check(o.Aborted && !o.RestartNeeded, "bitlocker: aborted");
            // BitLocker off: no suspend.
            bl = new FakeBiosBitLocker();
            bl.On = false;
            o = BiosSettingsEngine.ApplyNow(p, plan, null, bl, CancellationToken.None, null);
            T.Equal("state", string.Join(",", bl.Log.ToArray()), "bitlocker: off means no suspend");
            T.Equal(2, o.Applied, "bitlocker: written");
            T.Check(!o.BitLockerSuspended, "bitlocker: not suspended when off");
        }

        public static void TestApplyStopsAfterWrongPassword()
        {
            FakeBiosProvider p;
            BiosPlan plan = TwoChanges(out p);
            p.OnApply = delegate (string n, string v) { return BiosProviderText.Result(BiosCode.AccessDenied); };
            FakeBiosBitLocker bl = new FakeBiosBitLocker();
            BiosApplyOutcome o = BiosSettingsEngine.ApplyNow(p, plan, "wrong", bl, CancellationToken.None, null);
            T.Equal(1, p.Applied.Count, "password: stops after the first access denied");
            T.Equal(0, o.Applied, "password: nothing applied");
            T.Equal("state,suspend,resume", string.Join(",", bl.Log.ToArray()), "password: BitLocker is turned on again when nothing was written");
            T.Check(!o.BitLockerSuspended, "password: not suspended in the end");
        }

        public static void TestApplyPasswordNeverInLogsOrResults()
        {
            FakeBiosProvider p;
            BiosPlan plan = TwoChanges(out p);
            const string pw = "S3cret-Pw!";
            p.OnApply = delegate (string n, string v) { throw new InvalidOperationException("failed with " + pw); };
            List<string> log = new List<string>();
            BiosApplyOutcome o = BiosSettingsEngine.ApplyNow(p, plan, pw, new FakeBiosBitLocker(), CancellationToken.None, log.Add);
            string all = o.Text + string.Join("|", log.ToArray());
            foreach (BiosChangeResult r in o.Results) all += r.Text;
            T.Check(!all.Contains(pw), "secrets: the password is not in the outcome or the log");
            T.Check(all.Contains("****"), "secrets: it is masked");
            T.Equal("a ****", BiosSecrets.Scrub("a " + pw, pw), "secrets: Scrub");
            T.Check(!BiosSecrets.Message(new Exception("x " + pw), pw).Contains(pw), "secrets: Message");
        }

        public static void TestApplyCancelAndNothing()
        {
            FakeBiosProvider p;
            BiosPlan plan = TwoChanges(out p);
            CancellationTokenSource cts = new CancellationTokenSource();
            cts.Cancel();
            BiosApplyOutcome o = BiosSettingsEngine.ApplyNow(p, plan, null, new FakeBiosBitLocker(), cts.Token, null);
            T.Equal(0, p.Applied.Count, "cancel: nothing written");
            T.Check(o.Cancelled, "cancel: reported");
            o = BiosSettingsEngine.ApplyNow(p, new BiosPlan(), null, new FakeBiosBitLocker(), CancellationToken.None, null);
            T.Check(o.Aborted && o.Text.Contains("nothing to change"), "apply: an empty plan does nothing");
            o = BiosSettingsEngine.ApplyNow(null, plan, null, new FakeBiosBitLocker(), CancellationToken.None, null);
            T.Check(o.Aborted, "apply: no provider");
        }

        public static void TestApplyPartialFailureIsSaid()
        {
            FakeBiosProvider p;
            BiosPlan plan = TwoChanges(out p);
            int n = 0;
            p.OnApply = delegate (string a, string b) { return n++ == 0 ? BiosProviderText.Result(BiosCode.Ok) : BiosProviderText.Result(BiosCode.Invalid); };
            BiosApplyOutcome o = BiosSettingsEngine.ApplyNow(p, plan, null, new FakeBiosBitLocker(), CancellationToken.None, null);
            T.Equal(1, o.Applied, "partial: one written");
            T.Equal(1, o.Failed, "partial: one failed");
            T.Check(!o.Ok && o.RestartNeeded, "partial: not ok, restart needed");
            T.Check(o.Text.Contains("not changed"), "partial: text says one was not changed: " + o.Text);
        }

        // ---- service ----

        static void Fakes(FakeBiosProvider p, bool enforce, Dictionary<string, string> want, out FakeBiosBitLocker bl)
        {
            FakeBiosBitLocker b = new FakeBiosBitLocker();
            bl = b;
            BiosSettingsService.ProviderFactory = delegate (Vendor v) { return p; };
            BiosSettingsService.PlatformFactory = delegate { return new FakeBiosPlatform(); };
            BiosSettingsService.BitLockerFactory = delegate { return b; };
            BiosSettingsService.DesiredSource = delegate { return want; };
            BiosSettingsService.EnforceSource = delegate { return enforce; };
            BiosSettingsService.PasswordFileSource = delegate { return null; };
        }

        static void Restore()
        {
            BiosSettingsService.ProviderFactory = BiosSettingsService.DefaultProvider;
            BiosSettingsService.PlatformFactory = delegate { return new BiosPlatform(); };
            BiosSettingsService.BitLockerFactory = delegate { return new BiosBitLocker(); };
            BiosSettingsService.DesiredSource = Policy.BiosWantedAll;
            BiosSettingsService.EnforceSource = delegate { return Policy.BiosSettingsEnforce; };
            BiosSettingsService.PasswordFileSource = delegate { return Policy.BiosPasswordFile; };
        }

        public static void TestServiceReportOnlyDoesNotWrite()
        {
            try
            {
                FakeBiosProvider p = new FakeBiosProvider();
                p.Result = BiosKit.Dell("Disabled", "Disabled", false);
                FakeBiosBitLocker bl;
                Fakes(p, false, BiosKit.Want(BiosNames.Virtualization, "On"), out bl);
                BiosReport rep = BiosSettingsService.Report(Vendor.Dell, null);
                T.Equal(1, rep.Differing, "service: one differs");
                T.Check(rep.Plan.HasChanges && !rep.Enforce && rep.ConfiguredByPolicy, "service: planned, report only");
                BiosApplyOutcome o = BiosSettingsService.EnforceBeforeRestart(Vendor.Dell, CancellationToken.None, null);
                T.Check(o == null && p.Applied.Count == 0, "service: report only never writes at a restart");
                o = BiosSettingsService.ApplyConfirmed(Vendor.Dell, null, false, CancellationToken.None, null);
                T.Check(o.Aborted && p.Applied.Count == 0, "service: apply without confirmation does nothing");
                o = BiosSettingsService.ApplyConfirmed(Vendor.Dell, null, true, CancellationToken.None, null);
                T.Equal(1, p.Applied.Count, "service: confirmed apply writes");
                T.Check(o.RestartNeeded, "service: restart needed");
            }
            finally { Restore(); }
        }

        public static void TestServiceEnforceWritesBeforeRestart()
        {
            try
            {
                FakeBiosProvider p = new FakeBiosProvider();
                p.Result = BiosKit.Dell("Disabled", "Disabled", false);
                FakeBiosBitLocker bl;
                Fakes(p, true, BiosKit.Want(BiosNames.Virtualization, "On"), out bl);
                BiosApplyOutcome o = BiosSettingsService.EnforceBeforeRestart(Vendor.Dell, CancellationToken.None, null);
                T.Check(o != null && o.Applied == 1, "enforce: written");
                T.Check(bl.Log.Contains("suspend"), "enforce: BitLocker suspended");
                p.Result = BiosKit.Dell("Enabled", "Disabled", false);
                p.Result.Find("Virtualization").Current = "Enabled";
                p.Applied.Clear();
                T.Check(BiosSettingsService.EnforceBeforeRestart(Vendor.Dell, CancellationToken.None, null) == null && p.Applied.Count == 0, "enforce: nothing to do returns null");
            }
            finally { Restore(); }
        }

        public static void TestServiceReadError()
        {
            try
            {
                FakeBiosProvider p = new FakeBiosProvider();
                p.Result = new BiosReadResult();
                p.Result.Error = "Reading the BIOS settings needs administrator rights.";
                FakeBiosBitLocker bl;
                Fakes(p, true, BiosKit.Want(BiosNames.Virtualization, "On"), out bl);
                BiosReport rep = BiosSettingsService.Report(Vendor.Dell, null);
                T.Check(rep.Error != null && !rep.Plan.HasChanges, "service: a read error plans nothing");
                BiosApplyOutcome o = BiosSettingsService.ApplyConfirmed(Vendor.Dell, null, true, CancellationToken.None, null);
                T.Check(o.Aborted && p.Applied.Count == 0, "service: and writes nothing");
            }
            finally { Restore(); }
        }

        // ---- command line ----

        static CliDeps Deps(List<string> said, bool admin)
        {
            CliDeps d = new CliDeps();
            DeviceInfo di = new DeviceInfo();
            di.Vendor = Vendor.Dell;
            di.IsAdmin = admin;
            d.ReadDevice = delegate { return di; };
            d.Stdout = said.Add;
            d.Version = "1.3.0";
            d.Now = delegate { return new DateTime(2026, 12, 18, 10, 0, 0); };
            return d;
        }

        public static void TestCliParse()
        {
            CliArgs a = PatchCli.Parse(new string[] { "/biossettings" });
            T.Check(a.Error == null && a.Mode == CliMode.BiosSettings && !a.BiosApply, "cli: /biossettings");
            a = PatchCli.Parse(new string[] { "/biossettings", "/json" });
            T.Check(a.Error == null && a.JsonFile == "-", "cli: /json without a file goes to the console");
            a = PatchCli.Parse(new string[] { "/biossettings", "/json", "out.json" });
            T.Equal("out.json", a.JsonFile, "cli: /json with a file");
            a = PatchCli.Parse(new string[] { "/biossettings", "/apply", "/confirm", "/biospassword-file", "pw.txt" });
            T.Check(a.BiosApply && a.Confirm && a.BiosPasswordFile == "pw.txt", "cli: /apply /confirm /biospassword-file");
            a = PatchCli.Parse(new string[] { "/scan", "/json" });
            T.Check(a.Error != null, "cli: /json still needs a file for /scan");
            T.Check(Cli.Handles(new string[] { "/biossettings" }), "cli: the program takes /biossettings");
        }

        public static void TestCliReportAndApply()
        {
            try
            {
                FakeBiosProvider p = new FakeBiosProvider();
                p.Result = BiosKit.Dell("Disabled", "Disabled", false);
                FakeBiosBitLocker bl;
                Fakes(p, false, BiosKit.Want(BiosNames.Virtualization, "On", BiosNames.VtD, "On"), out bl);
                List<string> said = new List<string>();
                int code = PatchCli.Run(new string[] { "/biossettings" }, Deps(said, true));
                string text = string.Join("\n", said.ToArray());
                T.Equal(PatchCli.ExitUpdatesFound, code, "cli: exit 1 when settings differ");
                T.Check(text.Contains("Virtualization") && text.Contains("Differs") && text.Contains("report only"), "cli: table: " + text);
                said.Clear();
                code = PatchCli.Run(new string[] { "/biossettings", "/json" }, Deps(said, true));
                T.Check(said.Count == 1 && said[0].Contains("\"mode\": \"biossettings\"") && said[0].Contains("\"status\": \"Differs\""), "cli: json on the console");
                said.Clear();
                code = PatchCli.Run(new string[] { "/biossettings", "/apply" }, Deps(said, true));
                T.Equal(PatchCli.ExitFailed, code, "cli: apply without /confirm fails");
                T.Equal(0, p.Applied.Count, "cli: apply without /confirm writes nothing");
                said.Clear();
                code = PatchCli.Run(new string[] { "/biossettings", "/apply", "/confirm" }, Deps(said, false));
                T.Equal(PatchCli.ExitFailed, code, "cli: apply needs an administrator");
                T.Equal(0, p.Applied.Count, "cli: and writes nothing");
                said.Clear();
                code = PatchCli.Run(new string[] { "/biossettings", "/apply", "/confirm" }, Deps(said, true));
                T.Equal(PatchCli.ExitRebootNeeded, code, "cli: written, restart needed");
                T.Equal(1, p.Applied.Count, "cli: one written");
                T.Check(string.Join("\n", said.ToArray()).Contains("after a restart"), "cli: tells that it takes effect after a restart");
                // Nothing differs now.
                p.Result.Find("Virtualization").Current = "Enabled";
                said.Clear();
                T.Equal(PatchCli.ExitOk, PatchCli.Run(new string[] { "/biossettings" }, Deps(said, true)), "cli: exit 0 when all is as wanted");
                // Not supported.
                BiosReadResult ns = new BiosReadResult(); ns.NotSupported = true; p.Result = ns;
                said.Clear();
                T.Equal(PatchCli.ExitNotSupported, PatchCli.Run(new string[] { "/biossettings" }, Deps(said, true)), "cli: exit 4 when the PC has no interface");
            }
            finally { Restore(); }
        }

        public static void TestDemoWorksForEveryVendor()
        {
            try
            {
                foreach (Vendor v in new Vendor[] { Vendor.Dell, Vendor.HP, Vendor.Lenovo })
                {
                    DemoBiosSettings.Install(v);
                    BiosReport r = BiosSettingsService.Report(v, null);
                    T.Check(r.Error == null && !r.NotSupported, "demo: " + v + " reads");
                    T.Equal(BiosNames.All.Length, r.States.Count, "demo: " + v + " states");
                    T.Check(r.Differing > 0, "demo: " + v + " has something that differs");
                    bool ok = false, ro = false;
                    foreach (BiosSettingState s in r.States) { if (s.Status == BiosSettingStatus.Ok) ok = true; if (s.Status == BiosSettingStatus.ReadOnly) ro = true; }
                    T.Check(ok && ro, "demo: " + v + " shows OK and read only rows");
                }
            }
            finally { Restore(); }
        }
    }
}
