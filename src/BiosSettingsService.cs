namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Threading;

    // What the page, the command line and the integrator see of the BIOS settings of this PC.
    public sealed class BiosReport
    {
        public Vendor Vendor;
        public BiosReadResult Read;
        public List<BiosSettingState> States = new List<BiosSettingState>();
        public BiosPlan Plan = new BiosPlan();
        public bool Enforce;
        public bool ConfiguredByPolicy;
        public bool PasswordAvailable;
        public bool? BootedUefi;
        public List<string> Warnings = new List<string>();
        public string Error { get { return Read == null ? null : Read.Error; } }
        public bool NotSupported { get { return Read != null && Read.NotSupported; } }
        public int Differing { get { return BiosSettingsEngine.DifferingCount(States); } }
    }

    public static class BiosSettingsService
    {
        // Tests and the demo replace these.
        public static Func<Vendor, IBiosSettingsProvider> ProviderFactory = DefaultProvider;
        public static Func<IBiosPlatform> PlatformFactory = delegate { return new BiosPlatform(); };
        public static Func<IBiosBitLocker> BitLockerFactory = delegate { return new BiosBitLocker(); };
        public static Func<IBiosFileAcl> AclFactory = delegate { return new BiosFileAcl(); };
        public static Func<Dictionary<string, string>> DesiredSource = Policy.BiosWantedAll;
        public static Func<bool> EnforceSource = delegate { return Policy.BiosSettingsEnforce; };
        public static Func<string> PasswordFileSource = delegate { return Policy.BiosPasswordFile; };

        public static IBiosSettingsProvider DefaultProvider(Vendor v)
        {
            switch (v)
            {
                case Vendor.Dell: return new DellBiosProvider(new BiosWmi());
                case Vendor.HP: return new HpBiosProvider(new BiosWmi());
                case Vendor.Lenovo: return new LenovoBiosProvider(new BiosWmi());
            }
            return null;
        }

        // Reads the BIOS, compares it with the policy and plans. password: the one typed by an administrator (null: use the policy file, if any).
        public static BiosReport Report(Vendor vendor, string typedPassword)
        {
            BiosReport rep = new BiosReport();
            rep.Vendor = vendor;
            rep.Enforce = EnforceSource();
            Dictionary<string, string> desired = DesiredSource() ?? new Dictionary<string, string>();
            rep.ConfiguredByPolicy = desired.Count > 0;
            IBiosSettingsProvider provider = ProviderFactory(vendor);
            if (provider == null)
            {
                rep.Read = new BiosReadResult();
                rep.Read.Vendor = vendor;
                rep.Read.NotSupported = true;
            }
            else
            {
                try { rep.Read = provider.Read(); }
                catch (Exception ex)
                {
                    rep.Read = new BiosReadResult();
                    rep.Read.Vendor = vendor;
                    rep.Read.Error = "The BIOS settings could not be read: " + BiosSecrets.Message(ex, typedPassword);
                }
            }
            if (!string.IsNullOrEmpty(typedPassword)) rep.PasswordAvailable = true;
            else
            {
                string file = PasswordFileSource();
                if (!string.IsNullOrEmpty(file))
                {
                    string problem;
                    string pw = BiosPasswordFile.Read(file, true, AclFactory(), null, out problem);
                    rep.PasswordAvailable = pw != null;
                    if (problem != null) rep.Warnings.Add(problem);
                }
            }
            try { rep.BootedUefi = PlatformFactory().BootedUefi(); }
            catch (Exception) { rep.BootedUefi = null; }
            BiosContext ctx = Context(rep);
            rep.States = BiosSettingsEngine.Compare(rep.Read, vendor, desired, ctx);
            rep.Plan = BiosSettingsEngine.Plan(rep.States, rep.Read, vendor, ctx);
            return rep;
        }

        static BiosContext Context(BiosReport rep)
        {
            BiosContext c = new BiosContext();
            c.BootedUefi = rep.BootedUefi;
            c.PasswordAvailable = rep.PasswordAvailable;
            return c;
        }

        // For the integrator: right before a restart that PatchVice makes anyway. Does nothing unless the policy says enforce. Reads the BIOS
        // again, plans again, suspends BitLocker for one restart and writes. Returns null when there was nothing to do.
        public static BiosApplyOutcome EnforceBeforeRestart(Vendor vendor, CancellationToken cancel, Action<string> log)
        {
            if (!EnforceSource()) return null;
            string password = null;
            string file = PasswordFileSource();
            if (!string.IsNullOrEmpty(file))
            {
                string problem;
                password = BiosPasswordFile.Read(file, true, AclFactory(), null, out problem);
                if (problem != null && log != null) log("BIOS settings: " + problem);
            }
            BiosReport rep = Report(vendor, password);
            if (rep.Plan.Changes.Count == 0) return null;
            return Write(vendor, rep, password, cancel, log);
        }

        // For the page and /biossettings /apply: needs confirmed = true, which the caller sets only after the person said yes.
        public static BiosApplyOutcome ApplyConfirmed(Vendor vendor, string typedPassword, bool confirmed, CancellationToken cancel, Action<string> log)
        {
            if (!confirmed)
            {
                BiosApplyOutcome n = new BiosApplyOutcome();
                n.Aborted = true;
                n.Text = "Nothing was changed: the change needs a confirmation.";
                return n;
            }
            string password = typedPassword;
            if (string.IsNullOrEmpty(password) && !string.IsNullOrEmpty(PasswordFileSource()))
            {
                string problem;
                password = BiosPasswordFile.Read(PasswordFileSource(), true, AclFactory(), null, out problem);
                if (problem != null && log != null) log("BIOS settings: " + problem);
            }
            BiosReport rep = Report(vendor, password);
            return Write(vendor, rep, password, cancel, log);
        }

        static BiosApplyOutcome Write(Vendor vendor, BiosReport rep, string password, CancellationToken cancel, Action<string> log)
        {
            if (rep.Error != null)
            {
                BiosApplyOutcome e = new BiosApplyOutcome();
                e.Aborted = true;
                e.Text = rep.Error;
                return e;
            }
            IBiosSettingsProvider provider = ProviderFactory(vendor);
            return BiosSettingsEngine.ApplyNow(provider, rep.Plan, password, BitLockerFactory(), cancel, log);
        }
    }
}
