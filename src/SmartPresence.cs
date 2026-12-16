namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.InteropServices;

    // What /notify knows about the person at the PC: in a call, presenting, full screen, idle, locked.
    // The rules are plain functions of numbers (tested); the Windows calls are behind IPresenceProbes.

    // One app's use of the microphone or camera, from the CapabilityAccessManager consent store.
    public sealed class ConsentEntry
    {
        public string App;
        // FILETIME values. In use now: Start is set and Stop is 0.
        public long Start;
        public long Stop;
    }

    public interface IPresenceProbes
    {
        // The SHQueryUserNotificationState value, or 0 when it is not known.
        int NotificationState();
        List<ConsentEntry> Microphone();
        List<ConsentEntry> Camera();
        // Milliseconds since the last keyboard or mouse input, or null when not known.
        long? IdleMilliseconds();
        bool SessionLocked();
    }

    public sealed class PresenceReading
    {
        public bool Busy;
        public string BusyReason;
        public int? IdleMinutes;
        public bool Locked;
    }

    public static class SmartPresenceRules
    {
        // SHQueryUserNotificationState values (QUERY_USER_NOTIFICATION_STATE).
        public const int NotPresent = 1, Busy = 2, D3dFullScreen = 3, Presentation = 4, AcceptsNotifications = 5, QuietTime = 6, App = 7;

        // A microphone or camera entry that says "in use" for longer than this is taken as left over from a crash.
        public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(12);

        // The words for a notification state, or null when the user can be disturbed.
        public static string ReasonForState(int state)
        {
            switch (state)
            {
                case Busy: return "full screen";
                case D3dFullScreen: return "a full-screen game or video";
                case Presentation: return "presenting";
                case App: return "a full-screen app";
                default: return null;
            }
        }

        // Start != 0 and Stop == 0: the device is in use now. An old entry is ignored.
        public static bool InUse(ConsentEntry e, DateTime nowUtc)
        {
            if (e == null || e.Start == 0 || e.Stop != 0) return false;
            try
            {
                DateTime started = DateTime.FromFileTimeUtc(e.Start);
                if (nowUtc - started > StaleAfter) return false;
            }
            catch (ArgumentOutOfRangeException) { return false; }
            return true;
        }

        public static bool AnyInUse(IEnumerable<ConsentEntry> entries, DateTime nowUtc)
        {
            if (entries == null) return false;
            foreach (ConsentEntry e in entries) if (InUse(e, nowUtc)) return true;
            return false;
        }

        // Whole minutes of idle time from the milliseconds. Null stays null; a negative value counts as 0.
        public static int? IdleMinutes(long? ms)
        {
            if (!ms.HasValue) return null;
            if (ms.Value <= 0) return 0;
            long m = ms.Value / 60000L;
            return m > int.MaxValue ? int.MaxValue : (int)m;
        }

        // Idle time from two tick counts that wrap after 49 days (GetTickCount and LASTINPUTINFO.dwTime).
        public static long IdleMillisecondsFromTicks(uint nowTick, uint lastInputTick)
        {
            return unchecked((uint)(nowTick - lastInputTick));
        }

        // One reading from the raw values. Presenting wins over a call, a call over full screen.
        public static PresenceReading Read(int state, bool micInUse, bool camInUse, long? idleMs, bool locked)
        {
            PresenceReading r = new PresenceReading();
            r.Locked = locked;
            r.IdleMinutes = IdleMinutes(idleMs);
            string reason = null;
            if (state == Presentation) reason = ReasonForState(state);
            else if (micInUse || camInUse) reason = "in a call";
            else reason = ReasonForState(state);
            r.Busy = reason != null;
            r.BusyReason = reason;
            return r;
        }
    }

    // Takes one reading from the probes.
    public sealed class SmartPresence
    {
        readonly IPresenceProbes probes;
        readonly Func<DateTime> nowUtc;

        public SmartPresence(IPresenceProbes probes, Func<DateTime> nowUtc)
        {
            this.probes = probes;
            this.nowUtc = nowUtc ?? delegate { return DateTime.UtcNow; };
        }

        public SmartPresence() : this(new WindowsPresenceProbes(), null) { }

        public PresenceReading Sample()
        {
            DateTime now = nowUtc();
            int state = 0;
            bool mic = false, cam = false, locked = false;
            long? idle = null;
            try { state = probes.NotificationState(); } catch (Exception) { }
            try { mic = SmartPresenceRules.AnyInUse(probes.Microphone(), now); } catch (Exception) { }
            try { cam = SmartPresenceRules.AnyInUse(probes.Camera(), now); } catch (Exception) { }
            try { idle = probes.IdleMilliseconds(); } catch (Exception) { }
            try { locked = probes.SessionLocked(); } catch (Exception) { }
            return SmartPresenceRules.Read(state, mic, cam, idle, locked);
        }
    }

    // The real probes. The lock state comes from the session switch events (needs a message loop, which /notify has).
    public sealed class WindowsPresenceProbes : IPresenceProbes, IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct LASTINPUTINFO
        {
            public uint cbSize;
            public uint dwTime;
        }

        [DllImport("shell32.dll")]
        static extern int SHQueryUserNotificationState(out int state);

        [DllImport("user32.dll")]
        static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

        [DllImport("kernel32.dll")]
        static extern uint GetTickCount();

        const string ConsentRoot = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\";

        volatile bool locked;
        bool hooked;

        public WindowsPresenceProbes()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
            try
            {
                Microsoft.Win32.SystemEvents.SessionSwitch += OnSwitch;
                hooked = true;
            }
            catch (Exception) { }
        }

        void OnSwitch(object sender, Microsoft.Win32.SessionSwitchEventArgs e)
        {
            switch (e.Reason)
            {
                case Microsoft.Win32.SessionSwitchReason.SessionLock:
                case Microsoft.Win32.SessionSwitchReason.ConsoleDisconnect:
                case Microsoft.Win32.SessionSwitchReason.RemoteDisconnect:
                    locked = true;
                    break;
                case Microsoft.Win32.SessionSwitchReason.SessionUnlock:
                case Microsoft.Win32.SessionSwitchReason.SessionLogon:
                case Microsoft.Win32.SessionSwitchReason.ConsoleConnect:
                case Microsoft.Win32.SessionSwitchReason.RemoteConnect:
                    locked = false;
                    break;
            }
        }

        public void Dispose()
        {
            if (!hooked) return;
            hooked = false;
            try { Microsoft.Win32.SystemEvents.SessionSwitch -= OnSwitch; } catch (Exception) { }
        }

        public int NotificationState()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return 0;
            int s;
            return SHQueryUserNotificationState(out s) == 0 ? s : 0;
        }

        public long? IdleMilliseconds()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return null;
            LASTINPUTINFO info = new LASTINPUTINFO();
            info.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
            if (!GetLastInputInfo(ref info)) return null;
            return SmartPresenceRules.IdleMillisecondsFromTicks(GetTickCount(), info.dwTime);
        }

        public bool SessionLocked()
        {
            return locked;
        }

        public List<ConsentEntry> Microphone() { return Consent("microphone"); }
        public List<ConsentEntry> Camera() { return Consent("webcam"); }

        // Packaged apps are keys under the capability; desktop apps are under NonPackaged.
        static List<ConsentEntry> Consent(string capability)
        {
            List<ConsentEntry> list = new List<ConsentEntry>();
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return list;
            try
            {
                using (Microsoft.Win32.RegistryKey root = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ConsentRoot + capability))
                {
                    if (root == null) return list;
                    foreach (string name in root.GetSubKeyNames())
                    {
                        using (Microsoft.Win32.RegistryKey k = root.OpenSubKey(name))
                        {
                            if (k == null) continue;
                            if (string.Equals(name, "NonPackaged", StringComparison.OrdinalIgnoreCase))
                            {
                                foreach (string app in k.GetSubKeyNames())
                                {
                                    using (Microsoft.Win32.RegistryKey a = k.OpenSubKey(app)) Add(list, app, a);
                                }
                            }
                            else Add(list, name, k);
                        }
                    }
                }
            }
            catch (Exception) { }
            return list;
        }

        static void Add(List<ConsentEntry> list, string app, Microsoft.Win32.RegistryKey k)
        {
            if (k == null) return;
            ConsentEntry e = new ConsentEntry();
            e.App = app;
            e.Start = AsLong(k.GetValue("LastUsedTimeStart"));
            e.Stop = AsLong(k.GetValue("LastUsedTimeStop"));
            list.Add(e);
        }

        static long AsLong(object v)
        {
            if (v is long) return (long)v;
            if (v is int) return (int)v;
            if (v is byte[])
            {
                byte[] b = (byte[])v;
                if (b.Length >= 8) return BitConverter.ToInt64(b, 0);
            }
            return 0;
        }
    }
}
