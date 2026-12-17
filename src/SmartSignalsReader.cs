namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Management;
    using System.Runtime.InteropServices;
    using System.Security.Principal;
    using System.Text;
    using Microsoft.Win32;

    // Where Windows said a restart is pending, before they are put together. PatchVice's own marker is kept apart on purpose:
    // that restart is ours, not Windows'.
    public sealed class PendingSources
    {
        public bool Cbs;
        public bool WindowsUpdate;
        public bool Orchestrator;
        public string[] FileRenames;
        // ConfigMgr client answer; null when the client is not there.
        public bool? ConfigMgr;
        public bool OwnMarker;
    }

    // One session of WTSEnumerateSessions, with its user as far as Windows could tell.
    public sealed class SessionRow
    {
        // WTS_CONNECTSTATE_CLASS: 0 active, 1 connected, 4 disconnected, 6 listen, ...
        public const int Listen = 6;
        public int Id;
        public int State;
        // WTSUserName; empty or null for a session without a user.
        public string User;
        // The SID of the user, or null when it could not be found.
        public string Sid;
        // WTSDomainName; may be empty. Used with User to find the SID when the token cannot be read (not SYSTEM).
        public string Domain;
    }

    // The decisions behind the signals, without Windows calls, so every rule has a test.
    public static class SmartSignalRules
    {
        // Stands for a signed-in user whose SID Windows did not give (or for "could not ask Windows"). It is never a SID, so it has
        // no choice file and no notice program: the PC counts as signed in, and a forced restart waits.
        public const string UnknownUser = "unknown-user";

        // The signed-in users of the sessions. Session 0 (services) and listeners do not count. Every other session with a user counts,
        // whatever its state (active, locked, disconnected, switched away), and a user without a SID counts as UnknownUser. Null
        // (Windows could not list the sessions): UnknownUser, never "nobody".
        public static List<string> SignedInUsers(List<SessionRow> rows)
        {
            return SignedInUsers(rows, null);
        }

        // The account names to try for a session whose token could not be read: DOMAIN\user, then the user name alone.
        public static List<string> AccountNames(SessionRow r)
        {
            List<string> l = new List<string>();
            if (r == null || string.IsNullOrWhiteSpace(r.User)) return l;
            string u = r.User.Trim();
            if (!string.IsNullOrWhiteSpace(r.Domain)) l.Add(r.Domain.Trim() + "\\" + u);
            l.Add(u);
            return l;
        }

        // translate: an account name to its SID (NTAccount.Translate), null when Windows cannot. Used only when the token gave no SID, as
        // when the agent is started by hand from an elevated console and not as SYSTEM. If that fails too, the user stays unknown.
        public static List<string> SignedInUsers(List<SessionRow> rows, Func<string, string> translate)
        {
            List<string> l = new List<string>();
            if (rows == null) { l.Add(UnknownUser); return l; }
            foreach (SessionRow r in rows)
            {
                if (r == null || r.Id == 0 || r.State == SessionRow.Listen) continue;
                bool hasUser = !string.IsNullOrEmpty(r.User) && r.User.Trim().Length > 0;
                string sid = SmartPaths.IsSid(r.Sid) ? r.Sid : null;
                if (sid == null && hasUser && translate != null)
                    foreach (string name in AccountNames(r))
                    {
                        string t = null;
                        try { t = translate(name); }
                        catch (Exception) { }
                        if (SmartPaths.IsSid(t)) { sid = t; break; }
                    }
                if (sid != null) { if (!l.Contains(sid)) l.Add(sid); }
                else if (hasUser && !l.Contains(UnknownUser)) l.Add(UnknownUser);
            }
            return l;
        }

        // A choice file older than this says nothing about now.
        public const int ChoiceMaxAgeMinutes = 10;

        public static bool IsFresh(DateTime writtenAt, DateTime now)
        {
            return writtenAt <= now.AddMinutes(2) && now - writtenAt <= TimeSpan.FromMinutes(ChoiceMaxAgeMinutes);
        }

        // CapabilityAccessManager: a start time and no stop time means the microphone or camera is in use now.
        public static bool InUse(long lastUsedStart, long lastUsedStop)
        {
            return lastUsedStart != 0 && lastUsedStop == 0;
        }

        // The same, but an entry that says "in use" for longer than the notifier's limit (12 hours) is left over from an app that
        // crashed: it would otherwise block every install and restart on the PC for good.
        public static bool InUse(long lastUsedStart, long lastUsedStop, DateTime nowUtc)
        {
            if (!InUse(lastUsedStart, lastUsedStop)) return false;
            try { return nowUtc - DateTime.FromFileTimeUtc(lastUsedStart) <= SmartPresenceRules.StaleAfter; }
            catch (ArgumentOutOfRangeException) { return false; }
        }

        // NLM_CONNECTION_COST: 0 unknown, 1 unrestricted, 2 fixed, 4 variable, 0x10000 over the data limit, 0x40000 roaming.
        public static bool? IsMetered(uint cost)
        {
            if (cost == 0) return null;
            return (cost & (2u | 4u | 0x10000u | 0x40000u)) != 0;
        }

        // Windows needs a restart, for a reason other than PatchVice's own.
        public static bool WindowsPending(PendingSources s)
        {
            if (s == null) return false;
            if (s.Cbs || s.WindowsUpdate || s.Orchestrator) return true;
            if (InventoryRules.HasPendingRenames(s.FileRenames)) return true;
            return s.ConfigMgr == true;
        }

        // One line of plain text from a user's file: no control characters, short.
        public static string CleanReason(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            StringBuilder b = new StringBuilder();
            foreach (char c in text.Trim())
            {
                if (b.Length >= 60) break;
                if (c < ' ' || c == '\u007f') continue;
                b.Append(c);
            }
            string r = b.ToString().Trim();
            return r.Length == 0 ? null : r;
        }

        // Puts what the signed-in users said (choice files, already read strictly) and the call check into the signals.
        // A user without a fresh file is not known to be idle, locked or free, so those stay null.
        public static void ApplyUsers(SmartSignals s, List<string> sids, Dictionary<string, UserChoice> choices, bool inCall, DateTime now)
        {
            s.UserSignedIn = sids.Count > 0;
            s.UserBusy = null;
            s.UserBusyReason = null;
            s.SessionLocked = null;
            s.IdleMinutes = null;
            if (sids.Count == 0) return;
            int fresh = 0, busyKnown = 0, lockedKnown = 0, idleKnown = 0;
            bool anyBusy = false, allLocked = true, anyUnlocked = false;
            int minIdle = int.MaxValue;
            string reason = null;
            foreach (string sid in sids)
            {
                UserChoice c;
                if (!choices.TryGetValue(sid, out c) || c == null || !IsFresh(c.WrittenAt, now)) continue;
                fresh++;
                if (c.Busy.HasValue)
                {
                    busyKnown++;
                    if (c.Busy.Value) { anyBusy = true; if (reason == null) reason = CleanReason(c.BusyReason); }
                }
                if (c.Locked.HasValue)
                {
                    lockedKnown++;
                    if (!c.Locked.Value) { allLocked = false; anyUnlocked = true; }
                }
                if (c.IdleMinutes.HasValue)
                {
                    idleKnown++;
                    if (c.IdleMinutes.Value < minIdle) minIdle = c.IdleMinutes.Value;
                }
            }
            if (inCall) { s.UserBusy = true; s.UserBusyReason = "in a call"; }
            else if (anyBusy) { s.UserBusy = true; s.UserBusyReason = reason ?? "busy"; }
            else if (busyKnown == sids.Count) s.UserBusy = false;
            if (anyUnlocked) s.SessionLocked = false;
            else if (lockedKnown == sids.Count && allLocked) s.SessionLocked = true;
            if (idleKnown == sids.Count && minIdle != int.MaxValue) s.IdleMinutes = minIdle;
        }
    }

    // Reads the signals from this PC. The agent asks it once per cycle.
    public interface ISmartSignalsSource
    {
        SmartSignals Read();
        // The strictly parsed files of the signed-in users, as read by the last Read (for the restart choice).
        List<UserChoice> Choices { get; }
    }

    // Optional: the signed-in users, so a forced restart can tell a user without a notice program from no user at all.
    public interface ISmartSignalsUsers
    {
        List<string> SignedInUsers { get; }
    }

    public sealed class SmartSignalsReader : ISmartSignalsSource, ISmartSignalsUsers
    {
        List<string> signedIn;
        readonly Func<string, string, DateTime, UserChoice> loadChoice;
        readonly List<UserChoice> choices = new List<UserChoice>();

        // loadChoice(sid, path, now): the strict parser (SmartStateStore.LoadChoice); null for a missing or bad file.
        public SmartSignalsReader(Func<string, string, DateTime, UserChoice> loadChoice)
        {
            this.loadChoice = loadChoice;
        }

        public List<UserChoice> Choices { get { return choices; } }
        public List<string> SignedInUsers { get { return signedIn; } }

        public SmartSignals Read()
        {
            SmartSignals s = new SmartSignals();
            s.Now = DateTime.Now;
            choices.Clear();
            PowerState p = Power.Read();
            if (p != null) { s.OnAc = p.OnAc; s.HasBattery = p.HasBattery; s.BatteryPercent = p.Percent; }
            s.Metered = ReadMetered();
            s.WindowsRestartPending = SmartSignalRules.WindowsPending(ReadPending());
            s.LastBoot = ReadLastBoot();
            List<string> sids = SignedInSids();
            signedIn = new List<string>(sids);
            Dictionary<string, UserChoice> byUser = new Dictionary<string, UserChoice>();
            bool inCall = false;
            foreach (string sid in sids)
            {
                try
                {
                    string file = SmartPaths.ChoiceFile(sid);
                    UserChoice c = file != null && File.Exists(file) && loadChoice != null ? loadChoice(sid, file, s.Now) : null;
                    if (c != null) { byUser[sid] = c; choices.Add(c); }
                }
                catch (Exception) { }
                if (!inCall && MediaInUse(sid)) inCall = true;
            }
            SmartSignalRules.ApplyUsers(s, sids, byUser, inCall, s.Now);
            return s;
        }

        // The signed-in users right now (UnknownUser when Windows cannot tell), for a check in the middle of a run.
        public static List<string> CurrentSignedIn()
        {
            try { return SignedInSids(); }
            catch (Exception) { return SmartSignalRules.SignedInUsers(null); }
        }

        // ---------- Windows only ----------

        [ComImport, Guid("DCB00008-570F-4A9B-8D69-199FDBA5723B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface INetworkCostManager
        {
            [PreserveSig] int GetCost(out uint pCost, IntPtr pDestIPAddr);
            [PreserveSig] int GetDataPlanStatus(IntPtr pDataPlanStatus, IntPtr pDestIPAddr);
            [PreserveSig] int SetDestinationAddresses(uint length, IntPtr pDestIPAddrList, [MarshalAs(UnmanagedType.VariantBool)] bool append);
        }

        static bool? ReadMetered()
        {
            if (Path.DirectorySeparatorChar != '\\') return null;
            try
            {
                Type t = Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"));
                if (t == null) return null;
                object o = Activator.CreateInstance(t);
                try
                {
                    INetworkCostManager m = (INetworkCostManager)o;
                    uint cost;
                    if (m.GetCost(out cost, IntPtr.Zero) != 0) return null;
                    return SmartSignalRules.IsMetered(cost);
                }
                finally { if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); }
            }
            catch (Exception) { return null; }
        }

        static bool RegKeyExists(RegistryKey hklm, string path, bool needsContent)
        {
            try
            {
                using (RegistryKey k = hklm.OpenSubKey(path))
                {
                    if (k == null) return false;
                    return !needsContent || k.SubKeyCount > 0 || k.ValueCount > 0;
                }
            }
            catch (Exception) { return false; }
        }

        static PendingSources ReadPending()
        {
            PendingSources p = new PendingSources();
            if (Path.DirectorySeparatorChar != '\\') return p;
            try
            {
                using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                {
                    p.Cbs = RegKeyExists(hklm, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending", false);
                    p.WindowsUpdate = RegKeyExists(hklm, @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired", false);
                    p.Orchestrator = RegKeyExists(hklm, @"SOFTWARE\Microsoft\WindowsUpdate\Orchestrator\RebootRequired", true);
                    p.OwnMarker = RegKeyExists(hklm, InventoryRules.RebootMarkerKey, false);
                    try
                    {
                        using (RegistryKey k = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager"))
                            if (k != null) p.FileRenames = k.GetValue("PendingFileRenameOperations") as string[];
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
            p.ConfigMgr = ReadConfigMgrPending();
            return p;
        }

        static bool? ReadConfigMgrPending()
        {
            try
            {
                using (ManagementClass c = new ManagementClass(new ManagementScope(@"\\.\root\ccm\ClientSDK"), new ManagementPath("CCM_ClientUtilities"), null))
                using (ManagementBaseObject r = c.InvokeMethod("DetermineIfRebootPending", null, null))
                {
                    if (r == null) return null;
                    bool pending = r["RebootPending"] is bool && (bool)r["RebootPending"];
                    bool hard = r["IsHardRebootPending"] is bool && (bool)r["IsHardRebootPending"];
                    return pending || hard;
                }
            }
            catch (Exception) { return null; }
        }

        static DateTime? ReadLastBoot()
        {
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT LastBootUpTime FROM Win32_OperatingSystem"))
                using (ManagementObjectCollection c = s.Get())
                    foreach (ManagementBaseObject o in c)
                        using (o)
                        {
                            string raw = o["LastBootUpTime"] as string;
                            if (!string.IsNullOrEmpty(raw)) return ManagementDateTimeConverter.ToDateTime(raw);
                        }
            }
            catch (Exception) { }
            // WMI broken: the uptime still says when Windows started. Without a boot time a pending restart would never end.
            if (Path.DirectorySeparatorChar != '\\') return null;
            try { return DateTime.Now - TimeSpan.FromMilliseconds(GetTickCount64()); }
            catch (Exception) { return null; }
        }

        [DllImport("kernel32.dll")]
        static extern ulong GetTickCount64();

        // Microphone or camera in use by anyone with a session: treated as a call, with or without the notifier.
        static bool MediaInUse(string sid)
        {
            if (Path.DirectorySeparatorChar != '\\') return false;
            try
            {
                using (RegistryKey users = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64))
                foreach (string cap in new string[] { "microphone", "webcam" })
                {
                    using (RegistryKey root = users.OpenSubKey(sid + @"\Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\" + cap))
                    {
                        if (root == null) continue;
                        if (AnyInUse(root, 0)) return true;
                    }
                }
            }
            catch (Exception) { }
            return false;
        }

        static bool AnyInUse(RegistryKey k, int depth)
        {
            if (depth > 2) return false;
            try
            {
                object a = k.GetValue("LastUsedTimeStart");
                object b = k.GetValue("LastUsedTimeStop");
                if (a is long && SmartSignalRules.InUse((long)a, b is long ? (long)b : 1, DateTime.UtcNow)) return true;
                foreach (string name in k.GetSubKeyNames())
                    using (RegistryKey sub = k.OpenSubKey(name))
                        if (sub != null && AnyInUse(sub, depth + 1)) return true;
            }
            catch (Exception) { }
            return false;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WtsSessionInfo
        {
            public int SessionId;
            public IntPtr WinStationName;
            public int State;
        }

        [DllImport("wtsapi32.dll", SetLastError = true)]
        static extern bool WTSEnumerateSessions(IntPtr server, int reserved, int version, out IntPtr info, out int count);
        [DllImport("wtsapi32.dll")]
        static extern void WTSFreeMemory(IntPtr p);
        [DllImport("wtsapi32.dll", SetLastError = true)]
        static extern bool WTSQueryUserToken(int sessionId, out IntPtr token);
        [DllImport("wtsapi32.dll", SetLastError = true)]
        static extern bool WTSQuerySessionInformation(IntPtr server, int sessionId, int infoClass, out IntPtr buffer, out int bytes);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr h);

        // The SIDs of people with a session (active, disconnected, locked, switched away). When Windows cannot say who is signed
        // in, the answer holds a placeholder (SmartSignalRules.UnknownUser), so nobody is taken for "nobody signed in".
        static List<string> SignedInSids()
        {
            if (Path.DirectorySeparatorChar != '\\') return new List<string>();
            List<SessionRow> rows = new List<SessionRow>();
            IntPtr info = IntPtr.Zero;
            try
            {
                int count;
                if (!WTSEnumerateSessions(IntPtr.Zero, 0, 1, out info, out count)) return SmartSignalRules.SignedInUsers(null);
                int size = Marshal.SizeOf(typeof(WtsSessionInfo));
                for (int i = 0; i < count; i++)
                {
                    WtsSessionInfo w = (WtsSessionInfo)Marshal.PtrToStructure(new IntPtr(info.ToInt64() + (long)i * size), typeof(WtsSessionInfo));
                    SessionRow r = new SessionRow();
                    r.Id = w.SessionId;
                    r.State = w.State;
                    if (w.SessionId != 0 && w.State != SessionRow.Listen)
                    {
                        r.User = Query(w.SessionId, 5);
                        r.Domain = Query(w.SessionId, 7);
                        r.Sid = SidOfSession(w.SessionId);
                    }
                    rows.Add(r);
                }
            }
            catch (Exception) { return SmartSignalRules.SignedInUsers(null); }
            finally { if (info != IntPtr.Zero) WTSFreeMemory(info); }
            return SmartSignalRules.SignedInUsers(rows, TranslateAccount);
        }

        static string TranslateAccount(string name)
        {
            try { return ((SecurityIdentifier)new NTAccount(name).Translate(typeof(SecurityIdentifier))).Value; }
            catch (Exception) { return null; }
        }

        static string SidOfSession(int session)
        {
            IntPtr token;
            if (WTSQueryUserToken(session, out token))
            {
                try
                {
                    using (WindowsIdentity id = new WindowsIdentity(token))
                        return id.User == null ? null : id.User.Value;
                }
                catch (Exception) { }
                finally { CloseHandle(token); }
            }
            // No token (not SYSTEM): the rule resolves the user name and domain of the session.
            return null;
        }

        static string Query(int session, int infoClass)
        {
            IntPtr buf = IntPtr.Zero;
            try
            {
                int bytes;
                if (!WTSQuerySessionInformation(IntPtr.Zero, session, infoClass, out buf, out bytes)) return null;
                return Marshal.PtrToStringUni(buf);
            }
            catch (Exception) { return null; }
            finally { if (buf != IntPtr.Zero) WTSFreeMemory(buf); }
        }
    }
}
