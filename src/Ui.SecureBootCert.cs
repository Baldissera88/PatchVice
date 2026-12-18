namespace PatchVice
{
    using System;
    using System.Threading.Tasks;
    using System.Windows.Forms;

    // The Secure Boot certificates on Home and on the BIOS settings page: the words and the colour of the bar, and the reading in the background.
    public static class SecureBootCertUi
    {
        // One bar: the name, what it means, the steps and what to do.
        public static string Message(SecureBootCertState s, bool withSteps)
        {
            if (s == null) return "";
            string t = "Secure Boot certificates (2023): " + s.Label + ". " + s.Text;
            if (withSteps && s.Status != SecureBootCertStatus.Updated && s.Status != SecureBootCertStatus.NotUefi && s.Status != SecureBootCertStatus.SecureBootOff && s.Status != SecureBootCertStatus.Unknown)
                t += " Steps: " + SecureBootCertService.StepsLine(s) + ".";
            if (!string.IsNullOrEmpty(s.NextAction) && s.Status != SecureBootCertStatus.Updated) t += " " + s.NextAction;
            return t;
        }

        public static int Tone(SecureBootCertState s)
        {
            if (s == null) return Chips.Accent;
            switch (s.Status)
            {
                case SecureBootCertStatus.Updated: return Chips.Good;
                case SecureBootCertStatus.Error: return Chips.Bad;
                case SecureBootCertStatus.SecureBootOff:
                case SecureBootCertStatus.NotUefi:
                case SecureBootCertStatus.Unknown: return Chips.Accent;
            }
            return Chips.Warn;
        }

        // Reads on a worker thread and calls done on the thread of the control. Nothing when the policy turns the check off.
        public static void Load(Control owner, ScanResult scan, Action<SecureBootCertResult> done)
        {
            if (!Policy.SecureBootCertCheck) { done(null); return; }
            if (DemoMode.Active)
            {
                SecureBootCertResult d = null;
                try { d = SecureBootCertService.Check(scan); }
                catch (Exception) { d = null; }
                done(d);
                return;
            }
            if (!owner.IsHandleCreated) { done(null); return; }
            Task.Run(delegate
            {
                SecureBootCertResult r = null;
                try { r = SecureBootCertService.Check(scan); }
                catch (Exception) { r = null; }
                try
                {
                    owner.BeginInvoke((MethodInvoker)delegate
                    {
                        if (owner.IsDisposed) return;
                        done(r);
                    });
                }
                catch (Exception) { }
            });
        }
    }
}
