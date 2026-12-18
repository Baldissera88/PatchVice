namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics.Eventing.Reader;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Text.RegularExpressions;
    using System.Threading;
    using Microsoft.Win32;

    // What the reader needs from the PC. The real one is WindowsSecureBootSource; tests give a fake. Everything is read only.
    public interface ISecureBootCertSource
    {
        // True: Windows started in UEFI mode. Null: not known.
        bool? BootedUefi();
        // A value under HKLM\SYSTEM\CurrentControlSet\Control\SecureBoot (subKey "", "State" or "Servicing"); null when missing.
        object RegistryValue(string subKey, string name);
        // The newest events of TPM-WMI with the ids of SecureBootCertRules.EventIds, newest first. Null: could not be read.
        List<SecureBootCertEvent> Events(int max);
        // Present and enabled state of the Secure-Boot-Update task: present is null when not known.
        void Task(out bool? present, out bool? enabled);
        // The raw content of the firmware variable "KEK" or "db"; null with a reason when it cannot be read (not an administrator, no UEFI).
        byte[] FirmwareVariable(string name, out string problem);
        bool IsAdmin { get; }
    }

    // Starts the update of the certificates. Only the Smart agent calls it, only when the policy SecureBootCertUpdate is on.
    public interface ISecureBootCertWriter
    {
        // Sets AvailableUpdates. Null when done, else a plain sentence.
        string SetAvailableUpdates(long value);
        // Starts the task Secure-Boot-Update. Null when done, else a plain sentence.
        string StartTask();
    }

    public static class SecureBootCertReader
    {
        public const string RegKey = @"SYSTEM\CurrentControlSet\Control\SecureBoot";
        public const int MaxEvents = 30;

        // A registry number: DWORD (also read as unsigned), QWORD, or a text with a number (also 0x...).
        public static long? Number(object v)
        {
            if (v == null) return null;
            if (v is int) return (uint)(int)v;
            if (v is uint) return (uint)v;
            if (v is long) return (long)v;
            if (v is ulong) return (long)(ulong)v;
            string s = v as string;
            if (s == null) return null;
            s = s.Trim();
            long n;
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return long.TryParse(s.Substring(2), System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out n) ? (long?)n : null;
            return long.TryParse(s, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out n) ? (long?)n : null;
        }

        static string Text(object v)
        {
            string s = v as string;
            if (s == null) return null;
            s = s.Trim();
            return s.Length == 0 || s.Length > 64 ? null : s;
        }

        // Reads everything. readVariables: also read the firmware variables (administrator only; never changes them).
        public static SecureBootCertSnapshot Read(ISecureBootCertSource src, bool readVariables)
        {
            SecureBootCertSnapshot s = new SecureBootCertSnapshot();
            if (src == null) return s;
            try { s.UefiBoot = src.BootedUefi(); }
            catch (Exception) { s.UefiBoot = null; }
            object enabled = Value(src, "State", "UEFISecureBootEnabled");
            long? en = Number(enabled);
            if (en.HasValue) s.SecureBootEnabled = en.Value != 0;
            if (!s.UefiBoot.HasValue && en.HasValue) s.UefiBoot = true;
            s.AvailableUpdates = Number(Value(src, "", "AvailableUpdates"));
            s.AvailableUpdatesPolicy = Number(Value(src, "", "AvailableUpdatesPolicy"));
            s.HighConfidenceOptOut = Number(Value(src, "", "HighConfidenceOptOut"));
            s.ServicingStatus = Text(Value(src, "Servicing", "UEFICA2023Status"));
            s.ServicingError = Number(Value(src, "Servicing", "UEFICA2023Error"));
            s.ServicingErrorEvent = Number(Value(src, "Servicing", "UEFICA2023ErrorEvent"));
            s.Capable = Number(Value(src, "Servicing", "WindowsUEFICA2023Capable"));
            try
            {
                bool? present, enabledTask;
                src.Task(out present, out enabledTask);
                s.TaskPresent = present;
                s.TaskEnabled = present == true ? enabledTask : null;
            }
            catch (Exception) { }
            try
            {
                List<SecureBootCertEvent> ev = src.Events(MaxEvents);
                if (ev != null)
                {
                    ev.Sort(delegate (SecureBootCertEvent a, SecureBootCertEvent b) { return b.Time.CompareTo(a.Time); });
                    s.Events = ev;
                }
                else s.Warnings.Add("The Secure Boot events could not be read.");
            }
            catch (Exception) { s.Warnings.Add("The Secure Boot events could not be read."); }
            if (readVariables && s.SecureBootEnabled != false && s.UefiBoot != false) ReadVariables(src, s);
            return s;
        }

        static object Value(ISecureBootCertSource src, string sub, string name)
        {
            try { return src.RegistryValue(sub, name); }
            catch (Exception) { return null; }
        }

        static void ReadVariables(ISecureBootCertSource src, SecureBootCertSnapshot s)
        {
            string p1, p2;
            byte[] kek, db;
            try { kek = src.FirmwareVariable("KEK", out p1); db = src.FirmwareVariable("db", out p2); }
            catch (Exception) { s.Warnings.Add("The firmware certificates could not be read."); return; }
            if (kek == null || db == null)
            {
                s.Warnings.Add("The firmware certificates were not read: " + (p1 ?? p2 ?? "not available") + ".");
                return;
            }
            int skipped1, skipped2;
            bool bad1, bad2;
            s.KekNames = EfiSignatureList.CommonNames(kek, out skipped1, out bad1);
            s.DbNames = EfiSignatureList.CommonNames(db, out skipped2, out bad2);
            s.VariablesRead = true;
            if (bad1 || bad2 || skipped1 + skipped2 > 0) s.Warnings.Add("Some firmware certificates could not be read.");
        }
    }

    // The task XML (schtasks /query /tn ... /xml): is the task enabled? Language independent.
    public static class SecureBootTaskRules
    {
        static readonly Regex Settings = new Regex("<Settings[^>]*>(.*?)</Settings>", RegexOptions.Singleline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex Disabled = new Regex("<Enabled>\\s*false\\s*</Enabled>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // present: true when the output is a task definition. enabled: false when the settings say Enabled false (default true).
        public static void Parse(int exitCode, string output, out bool? present, out bool? enabled)
        {
            present = null; enabled = null;
            string o = output ?? "";
            if (exitCode == 0 && o.IndexOf("<Task", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                present = true;
                Match m = Settings.Match(o);
                enabled = !(m.Success && Disabled.IsMatch(m.Groups[1].Value));
            }
        }
    }

    public sealed class WindowsSecureBootSource : ISecureBootCertSource
    {
        readonly IProcessRunner runner;

        public WindowsSecureBootSource() : this(new PatchProcess()) { }
        public WindowsSecureBootSource(IProcessRunner runner) { this.runner = runner; }

        public bool IsAdmin { get { return ProgramDataAcl.IsAdmin(); } }

        public bool? BootedUefi()
        {
            return new BiosPlatform().BootedUefi();
        }

        public object RegistryValue(string subKey, string name)
        {
            try
            {
                using (RegistryKey b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = b.OpenSubKey(string.IsNullOrEmpty(subKey) ? SecureBootCertReader.RegKey : SecureBootCertReader.RegKey + "\\" + subKey))
                {
                    return k == null ? null : k.GetValue(name);
                }
            }
            catch (Exception) { return null; }
        }

        public List<SecureBootCertEvent> Events(int max)
        {
            if (Path.DirectorySeparatorChar != '\\') return null;
            List<string> ids = new List<string>();
            foreach (int id in SecureBootCertRules.EventIds) ids.Add("EventID=" + id);
            string query = "*[System[Provider[@Name='" + SecureBootCertRules.ProviderName + "'] and (" + string.Join(" or ", ids.ToArray()) + ")]]";
            List<SecureBootCertEvent> list = new List<SecureBootCertEvent>();
            try
            {
                EventLogQuery q = new EventLogQuery("System", PathType.LogName, query);
                q.ReverseDirection = true;
                using (EventLogReader r = new EventLogReader(q))
                {
                    EventRecord e;
                    while (list.Count < max && (e = r.ReadEvent()) != null)
                    {
                        using (e)
                        {
                            if (e.TimeCreated.HasValue) list.Add(new SecureBootCertEvent(e.Id, e.TimeCreated.Value));
                        }
                    }
                }
                return list;
            }
            catch (EventLogNotFoundException) { return list; }
            catch (Exception) { return null; }
        }

        public void Task(out bool? present, out bool? enabled)
        {
            present = null; enabled = null;
            if (Path.DirectorySeparatorChar != '\\') return;
            string exe = PatchProcessRules.ResolveSystemTool("schtasks.exe");
            ProcessResult r = runner.Run(exe, "/query /tn \"" + SecureBootCertRules.TaskPath + "\" /xml", null, 15000, CancellationToken.None, null);
            if (r == null || !r.Started) return;
            SecureBootTaskRules.Parse(r.ExitCode, r.Output, out present, out enabled);
            if (present.HasValue) return;
            // The query failed. The task file tells whether it is there (the folder must be readable, else it is not known).
            try
            {
                string win = Environment.GetEnvironmentVariable("SystemRoot");
                if (string.IsNullOrEmpty(win)) return;
                string dir = Path.Combine(win, @"System32\Tasks\Microsoft\Windows\PI");
                if (!Directory.Exists(dir)) return;
                present = File.Exists(Path.Combine(dir, "Secure-Boot-Update"));
                if (present == false) enabled = null;
            }
            catch (Exception) { present = null; }
        }

        public byte[] FirmwareVariable(string name, out string problem)
        {
            problem = null;
            if (Path.DirectorySeparatorChar != '\\') { problem = "this is not Windows"; return null; }
            if (!IsAdmin) { problem = "reading them needs administrator rights"; return null; }
            string guid = name == "db" ? "{d719b2cb-3d3a-4596-a3bc-dad00e67656f}" : "{8be4df61-93ca-11d2-aa0d-00e098032b8c}";
            return Firmware.Read(name, guid, out problem);
        }
    }

    // GetFirmwareEnvironmentVariableEx with SeSystemEnvironmentPrivilege switched on for that one call only.
    static class Firmware
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetFirmwareEnvironmentVariableExW(string name, string guid, byte[] buffer, uint size, out uint attributes);

        [DllImport("kernel32.dll")]
        static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr h);

        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool LookupPrivilegeValueW(string system, string name, out long luid);

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct TokenPrivileges
        {
            public uint Count;
            public long Luid;
            public uint Attributes;
        }

        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TokenPrivileges state, uint length, ref TokenPrivileges previous, out uint returned);

        const uint TokenAdjustPrivileges = 0x20, TokenQuery = 0x8, PrivEnabled = 2;
        const int ErrorInsufficientBuffer = 122;

        // wasOn: the privilege was switched on already before this call (then it is left on afterwards, see Read).
        static bool SetPrivilege(bool on, out bool wasOn)
        {
            wasOn = false;
            IntPtr token = IntPtr.Zero;
            try
            {
                if (!OpenProcessToken(GetCurrentProcess(), TokenAdjustPrivileges | TokenQuery, out token)) return false;
                TokenPrivileges tp = new TokenPrivileges();
                tp.Count = 1;
                tp.Attributes = on ? PrivEnabled : 0;
                if (!LookupPrivilegeValueW(null, "SeSystemEnvironmentPrivilege", out tp.Luid)) return false;
                TokenPrivileges before = new TokenPrivileges();
                uint returned;
                if (!AdjustTokenPrivileges(token, false, ref tp, (uint)Marshal.SizeOf(typeof(TokenPrivileges)), ref before, out returned)) return false;
                // AdjustTokenPrivileges succeeds with ERROR_NOT_ALL_ASSIGNED (1300) when the account does not hold the privilege.
                if (Marshal.GetLastWin32Error() != 0) return false;
                // The previous state lists only the privileges that this call changed: none listed means it was as asked already.
                wasOn = on ? (before.Count == 0 || (before.Attributes & PrivEnabled) != 0) : (before.Count > 0 && (before.Attributes & PrivEnabled) != 0);
                return true;
            }
            finally
            {
                if (token != IntPtr.Zero) CloseHandle(token);
            }
        }

        public static byte[] Read(string name, string guid, out string problem)
        {
            problem = null;
            try
            {
                bool wasOn;
                if (!SetPrivilege(true, out wasOn)) { problem = "the privilege to read firmware variables is not available"; return null; }
                try
                {
                    int size = 64 * 1024;
                    for (int tries = 0; tries < 5; tries++)
                    {
                        byte[] buf = new byte[size];
                        uint attr;
                        uint got = GetFirmwareEnvironmentVariableExW(name, guid, buf, (uint)buf.Length, out attr);
                        if (got > 0)
                        {
                            byte[] r = new byte[got];
                            Array.Copy(buf, r, (int)got);
                            return r;
                        }
                        int err = Marshal.GetLastWin32Error();
                        if (err == ErrorInsufficientBuffer && size < 1024 * 1024) { size *= 4; continue; }
                        problem = err == 1 ? "this PC does not start in UEFI mode" : "the variable " + name + " could not be read (error " + err + ")";
                        return null;
                    }
                    problem = "the variable " + name + " is larger than expected";
                    return null;
                }
                finally { bool ignored; if (!wasOn) SetPrivilege(false, out ignored); }
            }
            catch (DllNotFoundException) { problem = "firmware variables are not available here"; return null; }
            catch (EntryPointNotFoundException) { problem = "firmware variables are not available here"; return null; }
            catch (Exception ex) { problem = ex.Message; return null; }
        }
    }

    public sealed class WindowsSecureBootWriter : ISecureBootCertWriter
    {
        readonly IProcessRunner runner;

        public WindowsSecureBootWriter() : this(new PatchProcess()) { }
        public WindowsSecureBootWriter(IProcessRunner runner) { this.runner = runner; }

        public string SetAvailableUpdates(long value)
        {
            try
            {
                using (RegistryKey b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = b.OpenSubKey(SecureBootCertReader.RegKey, true))
                {
                    if (k == null) return "The Secure Boot registry key was not found.";
                    k.SetValue("AvailableUpdates", unchecked((int)value), RegistryValueKind.DWord);
                }
                return null;
            }
            catch (Exception ex) { return "AvailableUpdates could not be set: " + ex.Message; }
        }

        public string StartTask()
        {
            string exe = PatchProcessRules.ResolveSystemTool("schtasks.exe");
            ProcessResult r = runner.Run(exe, "/run /tn \"" + SecureBootCertRules.TaskPath + "\"", null, 30000, CancellationToken.None, null);
            if (r == null || !r.Started) return "The task Secure-Boot-Update could not be started" + (r != null && r.Error != null ? ": " + r.Error : ".");
            return r.ExitCode == 0 ? null : "The task Secure-Boot-Update could not be started (exit code " + r.ExitCode + ").";
        }
    }
}
