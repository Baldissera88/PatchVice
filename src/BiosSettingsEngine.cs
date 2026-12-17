namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Threading;

    // What the engine needs to know about this PC besides the BIOS.
    public sealed class BiosContext
    {
        // Windows started in UEFI mode (null: not known).
        public bool? BootedUefi;
        // A BIOS password is at hand (from the policy file, or typed by the administrator).
        public bool PasswordAvailable;
    }

    // One change that is planned: the vendor name and the vendor value, taken from what the BIOS allows.
    public sealed class BiosChange
    {
        public string Name;
        public string VendorName;
        public string From;
        public string VendorValue;
        public string To;
        public bool NeedsPresence;
    }

    public sealed class BiosPlan
    {
        public List<BiosChange> Changes = new List<BiosChange>();
        // Differing settings that are not changed, with the reason in Text.
        public List<BiosSettingState> Blocked = new List<BiosSettingState>();
        public bool HasChanges { get { return Changes.Count > 0; } }
        // Every change suspends BitLocker for one restart.
        public bool NeedsBitLockerSuspend { get { return Changes.Count > 0; } }
        public bool NeedsPresence
        {
            get { foreach (BiosChange c in Changes) if (c.NeedsPresence) return true; return false; }
        }
    }

    public sealed class BiosChangeResult
    {
        public string Name;
        public BiosCode Code;
        public string Text;
    }

    public sealed class BiosApplyOutcome
    {
        public List<BiosChangeResult> Results = new List<BiosChangeResult>();
        public int Applied;
        public int Failed;
        // True when something was written: it takes effect after a restart.
        public bool RestartNeeded { get { return Applied > 0; } }
        public bool BitLockerSuspended;
        public bool NeedsPresence;
        public bool Cancelled;
        // Nothing was tried (BitLocker, confirmation or the plan stopped it).
        public bool Aborted;
        public string Text;
        public bool Ok { get { return !Aborted && Failed == 0 && !Cancelled; } }
    }

    // The pure part: compare what the BIOS has with what the policy wants, plan the changes with the safety rules, and
    // write them through a provider.
    public static class BiosSettingsEngine
    {
        // The words of the three ends of a setting for one sentence: "on", "off" or the value.
        static string Words(string normalized)
        {
            if (string.Equals(normalized, "On", StringComparison.OrdinalIgnoreCase)) return "on";
            if (string.Equals(normalized, "Off", StringComparison.OrdinalIgnoreCase)) return "off";
            return normalized == null ? "not known" : "\"" + normalized + "\"";
        }

        static string Name(string n)
        {
            return BiosNames.Title(n);
        }

        // One state per setting that PatchVice knows, in the order of BiosNames.All. desired: normalized name to "On", "Off" or a vendor
        // value; a name that is missing or empty is not configured.
        public static List<BiosSettingState> Compare(BiosReadResult read, Vendor vendor, IDictionary<string, string> desired, BiosContext ctx)
        {
            if (ctx == null) ctx = new BiosContext();
            List<BiosSettingState> list = new List<BiosSettingState>();
            foreach (string name in BiosNames.All) list.Add(One(read, vendor, name, Wanted(desired, name), ctx));
            return list;
        }

        static string Wanted(IDictionary<string, string> desired, string name)
        {
            string v;
            if (desired == null || !desired.TryGetValue(name, out v) || string.IsNullOrWhiteSpace(v)) return null;
            return v.Trim();
        }

        static BiosSettingState One(BiosReadResult read, Vendor vendor, string name, string wanted, BiosContext ctx)
        {
            BiosSettingState s = new BiosSettingState();
            s.Name = name;
            s.Desired = wanted;
            s.NeedsPresence = BiosNames.NeedsPresence(name);
            string title = Name(name);
            BiosMapEntry entry = BiosSettingsMap.For(vendor, name);
            BiosRawSetting raw = BiosSettingsMap.Resolve(entry, read);
            if (read == null || read.NotSupported || raw == null)
            {
                s.Status = BiosSettingStatus.NotSupported;
                s.Text = read != null && read.NotSupported
                    ? "This PC's BIOS has no settings interface that PatchVice can use."
                    : title + " is not available through the BIOS of this PC.";
                return s;
            }
            s.VendorName = raw.Name;
            s.Current = raw.Current;
            s.Allowed = new List<string>(raw.Allowed);
            s.CurrentNormalized = BiosSettingsMap.Normalize(entry, raw.Current);
            if (name == BiosNames.AdminPasswordSet) s.CurrentNormalized = raw.Current;
            if (raw.NeedsPresence) s.NeedsPresence = true;

            if (BiosNames.IsReadOnly(name))
            {
                s.Status = BiosSettingStatus.ReadOnly;
                if (wanted == null) s.Text = "Shown only. PatchVice does not change this setting.";
                else if (BiosSettingsMap.Same(entry, raw.Current, wanted)) { s.Status = BiosSettingStatus.Ok; s.Text = title + " is as your administrator wants it."; }
                else s.Text = title + " is " + Words(s.CurrentNormalized) + "; your administrator wants " + Words(wanted) + ". PatchVice does not change this setting.";
                return s;
            }
            if (wanted == null)
            {
                s.Status = BiosSettingStatus.Unknown;
                s.Text = "No wanted value is set.";
                return s;
            }
            if (BiosSettingsMap.Same(entry, raw.Current, wanted))
            {
                s.Status = BiosSettingStatus.Ok;
                s.Text = title + " is " + Words(s.CurrentNormalized) + ", as your administrator wants.";
                return s;
            }

            string differs = title + " is " + Words(s.CurrentNormalized) + "; your administrator wants " + Words(wanted) + ".";
            if (read.ManagedBySureAdmin)
            {
                s.Status = BiosSettingStatus.Refused;
                s.Text = differs + " This BIOS is managed by Sure Admin, so PatchVice does not change it.";
                return s;
            }
            if (raw.ReadOnly)
            {
                s.Status = BiosSettingStatus.Refused;
                s.Text = differs + " The BIOS does not allow this setting to be changed.";
                return s;
            }
            string write = BiosSettingsMap.ValueToWrite(entry, raw, wanted);
            if (write == null)
            {
                s.Status = BiosSettingStatus.Refused;
                s.Text = raw.Allowed.Count == 0
                    ? differs + " The BIOS did not say which values it allows, so nothing is written."
                    : differs + " The BIOS does not allow " + Words(wanted) + " here (it allows: " + string.Join(", ", raw.Allowed.ToArray()) + ").";
                return s;
            }
            string refusal = SafetyRefusal(read, vendor, name, entry, write, ctx);
            if (refusal != null)
            {
                s.Status = BiosSettingStatus.Refused;
                s.Text = differs + " " + refusal;
                return s;
            }
            if (read.AdminPasswordSet == true && !ctx.PasswordAvailable)
            {
                s.Status = BiosSettingStatus.NeedsPassword;
                s.Text = differs + " This needs the BIOS password.";
                return s;
            }
            s.Status = BiosSettingStatus.Differs;
            s.Text = differs;
            return s;
        }

        // The rules that keep a PC from not starting. Null when the change may go on.
        static string SafetyRefusal(BiosReadResult read, Vendor vendor, string name, BiosMapEntry entry, string writeValue, BiosContext ctx)
        {
            if (BiosNames.IsReadOnly(name)) return "PatchVice does not change this setting.";
            if (name != BiosNames.SecureBoot) return null;
            if (BiosSettingsMap.Normalize(entry, writeValue) != "On") return "PatchVice only turns Secure Boot on, never off.";
            if (ctx.BootedUefi == false) return "Can't: Windows started in legacy mode, so the PC would not boot with Secure Boot on.";
            if (ctx.BootedUefi == null) return "Can't: it is not known if Windows started in UEFI mode, so the PC might not boot.";
            BiosMapEntry csm = BiosSettingsMap.For(vendor, BiosNames.Csm);
            BiosRawSetting c = BiosSettingsMap.Resolve(csm, read);
            if (c != null && BiosSettingsMap.Normalize(csm, c.Current) == "On")
                return "Can't: legacy boot (CSM) is on, so the PC would not boot with Secure Boot on. Turn legacy boot off first.";
            return null;
        }

        // The changes to write, from the compared states. Everything that is not a plain Differs is left out and listed as blocked.
        // The rules are checked again here: a read only setting, Sure Admin, a value the BIOS does not allow and Secure Boot towards
        // Off or on a legacy PC are never planned, whatever the states say.
        public static BiosPlan Plan(IList<BiosSettingState> states, BiosReadResult read, Vendor vendor, BiosContext ctx)
        {
            if (ctx == null) ctx = new BiosContext();
            BiosPlan plan = new BiosPlan();
            if (states == null) return plan;
            foreach (BiosSettingState s in states)
            {
                if (s == null) continue;
                if (s.Status != BiosSettingStatus.Differs)
                {
                    if (s.Status == BiosSettingStatus.Refused || s.Status == BiosSettingStatus.NeedsPassword || (s.Status == BiosSettingStatus.ReadOnly && s.Desired != null)) plan.Blocked.Add(s);
                    continue;
                }
                BiosMapEntry entry = BiosSettingsMap.For(vendor, s.Name);
                BiosRawSetting raw = BiosSettingsMap.Resolve(entry, read);
                string write = raw == null ? null : BiosSettingsMap.ValueToWrite(entry, raw, s.Desired);
                string why = null;
                if (read == null || read.NotSupported || entry == null || raw == null) why = "Not available.";
                else if (read.ManagedBySureAdmin) why = "This BIOS is managed by Sure Admin, so PatchVice does not change it.";
                else if (raw.ReadOnly) why = "The BIOS does not allow this setting to be changed.";
                else if (write == null) why = "The BIOS does not allow that value.";
                else why = SafetyRefusal(read, vendor, s.Name, entry, write, ctx);
                if (why == null && read.AdminPasswordSet == true && !ctx.PasswordAvailable) why = "This needs the BIOS password.";
                if (why != null)
                {
                    BiosSettingState b = Copy(s);
                    b.Status = why.IndexOf("password", StringComparison.OrdinalIgnoreCase) >= 0 ? BiosSettingStatus.NeedsPassword : BiosSettingStatus.Refused;
                    b.Text = s.Text + " " + why;
                    plan.Blocked.Add(b);
                    continue;
                }
                BiosChange c = new BiosChange();
                c.Name = s.Name;
                c.VendorName = raw.Name;
                c.From = raw.Current;
                c.VendorValue = write;
                c.To = BiosSettingsMap.Normalize(entry, write);
                c.NeedsPresence = s.NeedsPresence;
                plan.Changes.Add(c);
            }
            return plan;
        }

        static BiosSettingState Copy(BiosSettingState s)
        {
            BiosSettingState c = new BiosSettingState();
            c.Name = s.Name; c.VendorName = s.VendorName; c.Current = s.Current; c.Allowed = new List<string>(s.Allowed);
            c.CurrentNormalized = s.CurrentNormalized; c.Desired = s.Desired; c.Status = s.Status; c.Text = s.Text; c.NeedsPresence = s.NeedsPresence;
            return c;
        }

        // How many settings differ from what is wanted and are not at the wanted value: the number for the status line (bios=).
        public static int DifferingCount(IList<BiosSettingState> states)
        {
            int n = 0;
            if (states == null) return 0;
            foreach (BiosSettingState s in states)
                if (s != null && (s.Status == BiosSettingStatus.Differs || s.Status == BiosSettingStatus.NeedsPassword || s.Status == BiosSettingStatus.Refused)) n++;
            return n;
        }

        // How many of them PatchVice can change.
        public static int ChangeableCount(IList<BiosSettingState> states)
        {
            int n = 0;
            if (states == null) return 0;
            foreach (BiosSettingState s in states) if (s != null && s.Status == BiosSettingStatus.Differs) n++;
            return n;
        }

        // Writes the plan. The integrator calls this right before a restart that PatchVice makes anyway; the page and /biossettings /apply
        // call it only after the person confirmed. BitLocker is suspended for one restart first; if that fails, nothing is written. After
        // a wrong password (AccessDenied) it stops at once, so that the BIOS does not lock. The password is never in a result or a log line.
        public static BiosApplyOutcome ApplyNow(IBiosSettingsProvider provider, BiosPlan plan, string password, IBiosBitLocker bitLocker, CancellationToken cancel, Action<string> log)
        {
            BiosApplyOutcome o = new BiosApplyOutcome();
            Action<string> say = delegate (string t) { if (log != null) { try { log(BiosSecrets.Scrub(t, password)); } catch (Exception) { } } };
            if (plan == null || plan.Changes.Count == 0)
            {
                o.Aborted = true;
                o.Text = "There is nothing to change.";
                return o;
            }
            if (provider == null)
            {
                o.Aborted = true;
                o.Text = "This PC has no BIOS settings interface that PatchVice can use.";
                return o;
            }
            o.NeedsPresence = plan.NeedsPresence;
            bool suspended = false;
            if (bitLocker != null)
            {
                bool? on = bitLocker.ProtectionOn();
                if (on != false)
                {
                    string err = bitLocker.SuspendOneRestart();
                    if (err != null)
                    {
                        o.Aborted = true;
                        o.Text = "BitLocker could not be suspended (" + BiosSecrets.Scrub(err, password) + "), so no BIOS setting was changed. After a BIOS change the PC would ask for the recovery key.";
                        say(o.Text);
                        return o;
                    }
                    suspended = true;
                    say("BitLocker is suspended for one restart.");
                }
            }
            foreach (BiosChange c in plan.Changes)
            {
                if (cancel.IsCancellationRequested) { o.Cancelled = true; break; }
                BiosApplyResult r;
                try { r = provider.Apply(c.VendorName, c.VendorValue, password); }
                catch (Exception ex) { r = BiosApplyResult.Of(BiosCode.Failed, BiosSecrets.Message(ex, password)); }
                if (r == null) r = BiosApplyResult.Of(BiosCode.Unknown, "No answer from the BIOS.");
                BiosChangeResult cr = new BiosChangeResult();
                cr.Name = c.Name;
                cr.Code = r.Code;
                cr.Text = BiosSecrets.Scrub(r.Text, password);
                o.Results.Add(cr);
                if (r.Ok) { o.Applied++; say(BiosNames.Title(c.Name) + ": set to " + c.To + "."); }
                else
                {
                    o.Failed++;
                    say(BiosNames.Title(c.Name) + ": not changed (" + cr.Text + ").");
                    if (r.Code == BiosCode.AccessDenied || r.Code == BiosCode.ManagedBySureAdmin) break;
                }
            }
            if (suspended && o.Applied == 0 && bitLocker != null)
            {
                string back = bitLocker.Resume();
                say(back == null ? "Nothing was changed; BitLocker protection is on again." : "Nothing was changed; BitLocker protection could not be turned on again (" + BiosSecrets.Scrub(back, password) + ").");
                suspended = back != null;
            }
            o.BitLockerSuspended = suspended;
            o.Text = Summary(o);
            return o;
        }

        public static string Summary(BiosApplyOutcome o)
        {
            if (o.Aborted) return o.Text;
            if (o.Applied == 0)
            {
                if (o.Cancelled) return "Stopped. No BIOS setting was changed.";
                string first = o.Results.Count > 0 ? o.Results[0].Text : "";
                return "No BIOS setting was changed" + (string.IsNullOrEmpty(first) ? "." : ": " + first);
            }
            string t = o.Applied + (o.Applied == 1 ? " BIOS setting was" : " BIOS settings were") + " written. The change takes effect after a restart";
            if (o.BitLockerSuspended) t += "; BitLocker is suspended for one restart";
            t += ".";
            if (o.Failed > 0) t += " " + o.Failed + (o.Failed == 1 ? " setting was" : " settings were") + " not changed.";
            if (o.NeedsPresence) t += " The BIOS may ask someone at the PC to confirm a change at the next start.";
            return t;
        }
    }
}
