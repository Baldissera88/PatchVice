namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Management;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Security.AccessControl;
    using System.Security.Principal;
    using Microsoft.Win32;

    // The real WMI of this PC for the BIOS providers (System.Management, in this process). Windows only; on other systems every
    // call throws "namespace missing", so a provider reports "not supported".
    public sealed class BiosWmi : IBiosWmi
    {
        static BiosWmiException Map(Exception ex)
        {
            ManagementException me = ex as ManagementException;
            if (me != null)
            {
                if (me.ErrorCode == ManagementStatus.InvalidNamespace || me.ErrorCode == ManagementStatus.NotFound) return new BiosWmiException(BiosWmiProblem.NamespaceMissing, me.Message);
                if (me.ErrorCode == ManagementStatus.InvalidClass) return new BiosWmiException(BiosWmiProblem.ClassMissing, me.Message);
                if (me.ErrorCode == ManagementStatus.AccessDenied) return new BiosWmiException(BiosWmiProblem.AccessDenied, me.Message);
                return new BiosWmiException(BiosWmiProblem.Other, me.Message);
            }
            if (ex is UnauthorizedAccessException) return new BiosWmiException(BiosWmiProblem.AccessDenied, ex.Message);
            if (ex is COMException || ex is PlatformNotSupportedException || ex is DllNotFoundException || ex is TypeInitializationException || ex is NotImplementedException)
                return new BiosWmiException(BiosWmiProblem.NamespaceMissing, ex.Message);
            return new BiosWmiException(BiosWmiProblem.Other, ex.Message);
        }

        static ManagementScope Connect(string ns)
        {
            ManagementScope scope = new ManagementScope(@"\\.\" + ns);
            scope.Connect();
            return scope;
        }

        static Dictionary<string, object> Bag(ManagementBaseObject o)
        {
            Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (PropertyData p in o.Properties) d[p.Name] = p.Value;
            return d;
        }

        public List<Dictionary<string, object>> Query(string ns, string className)
        {
            try
            {
                ManagementScope scope = Connect(ns);
                List<Dictionary<string, object>> rows = new List<Dictionary<string, object>>();
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM " + className)))
                using (ManagementObjectCollection c = s.Get())
                {
                    foreach (ManagementBaseObject o in c) using (o) rows.Add(Bag(o));
                }
                return rows;
            }
            catch (BiosWmiException) { throw; }
            catch (Exception ex) { throw Map(ex); }
        }

        public Dictionary<string, object> Call(string ns, string className, string method, Dictionary<string, object> args)
        {
            try
            {
                ManagementScope scope = Connect(ns);
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM " + className)))
                using (ManagementObjectCollection c = s.Get())
                {
                    foreach (ManagementObject o in c)
                    {
                        using (o)
                        {
                            ManagementBaseObject inp = o.GetMethodParameters(method);
                            if (args != null && inp != null) foreach (KeyValuePair<string, object> kv in args) inp[kv.Key] = kv.Value;
                            using (ManagementBaseObject outp = o.InvokeMethod(method, inp, null))
                            {
                                return outp == null ? new Dictionary<string, object>() : Bag(outp);
                            }
                        }
                    }
                }
                throw new BiosWmiException(BiosWmiProblem.ClassMissing, className + " has no instance.");
            }
            catch (BiosWmiException) { throw; }
            catch (Exception ex) { throw Map(ex); }
        }
    }

    // Did Windows start in UEFI mode: the registry value PEFirmwareType (1 BIOS, 2 UEFI), else GetFirmwareType.
    public sealed class BiosPlatform : IBiosPlatform
    {
        [DllImport("kernel32.dll")]
        static extern bool GetFirmwareType(out int firmwareType);

        public static bool? FromType(long? type)
        {
            if (type == 2) return true;
            if (type == 1) return false;
            return null;
        }

        public bool? BootedUefi()
        {
            if (Path.DirectorySeparatorChar != '\\') return null;
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control"))
                {
                    object v = k == null ? null : k.GetValue("PEFirmwareType");
                    if (v != null)
                    {
                        bool? r = FromType(Convert.ToInt64(v));
                        if (r.HasValue) return r;
                    }
                }
            }
            catch (Exception) { }
            try
            {
                int t;
                if (GetFirmwareType(out t)) return FromType(t);
            }
            catch (Exception) { }
            return null;
        }
    }

    // BitLocker of the system drive through WMI (Win32_EncryptableVolume): DisableKeyProtectors(1) is "suspend for one restart".
    public sealed class BiosBitLocker : IBiosBitLocker
    {
        const string Ns = @"root\CIMV2\Security\MicrosoftVolumeEncryption";

        public bool? ProtectionOn()
        {
            string w;
            return BitLocker.ReadSystemDrive(out w);
        }

        string Run(string method, Dictionary<string, object> args)
        {
            string drive = BitLocker.SystemDrive();
            try
            {
                ManagementScope scope = new ManagementScope(@"\\.\" + Ns);
                scope.Connect();
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM Win32_EncryptableVolume")))
                using (ManagementObjectCollection c = s.Get())
                {
                    foreach (ManagementObject o in c)
                    {
                        using (o)
                        {
                            object letter = o["DriveLetter"];
                            if (letter == null || !string.Equals(letter.ToString().Trim(), drive, StringComparison.OrdinalIgnoreCase)) continue;
                            ManagementBaseObject inp = args == null ? null : o.GetMethodParameters(method);
                            if (args != null) foreach (KeyValuePair<string, object> kv in args) inp[kv.Key] = kv.Value;
                            using (ManagementBaseObject outp = o.InvokeMethod(method, inp, null))
                            {
                                long code = outp == null || outp["ReturnValue"] == null ? 0 : Convert.ToInt64(outp["ReturnValue"]);
                                return code == 0 ? null : "error code 0x" + code.ToString("X8");
                            }
                        }
                    }
                }
                return "BitLocker does not manage " + drive + ".";
            }
            catch (Exception ex) { return ex.Message; }
        }

        public string SuspendOneRestart()
        {
            Dictionary<string, object> a = new Dictionary<string, object>();
            a["DisableCount"] = (uint)1;
            return Run("DisableKeyProtectors", a);
        }

        public string Resume()
        {
            return Run("EnableKeyProtectors", null);
        }
    }

    // The password file of the policy: a text file only administrators can read. Never logged.
    public interface IBiosFileAcl
    {
        // The owner as a SID string, or null. A list of the SIDs that may read the file (null: not known).
        string Owner(string path);
        List<string> Readers(string path);
    }

    public sealed class BiosFileAcl : IBiosFileAcl
    {
        public string Owner(string path) { return SmartPaths.OwnerOf(path); }

        public List<string> Readers(string path)
        {
            if (Path.DirectorySeparatorChar != '\\') return null;
            try
            {
                List<string> l = new List<string>();
                FileSecurity fs = File.GetAccessControl(path, AccessControlSections.Access);
                foreach (FileSystemAccessRule r in fs.GetAccessRules(true, true, typeof(SecurityIdentifier)))
                {
                    if (r.AccessControlType != AccessControlType.Allow) continue;
                    if ((r.FileSystemRights & (FileSystemRights.ReadData | FileSystemRights.FullControl | FileSystemRights.Read)) == 0) continue;
                    l.Add(r.IdentityReference.Value);
                }
                return l;
            }
            catch (Exception) { return null; }
        }
    }

    public static class BiosPasswordFile
    {
        // SIDs that must not be able to read the file: Everyone, Users, Authenticated Users, Guests, Interactive, and Domain Users
        // (any S-1-5-21-...-513, see IsWide).
        static readonly string[] Wide = { "S-1-1-0", "S-1-5-32-545", "S-1-5-11", "S-1-5-32-546", "S-1-5-4" };

        public static bool IsWide(string sid)
        {
            if (string.IsNullOrEmpty(sid)) return false;
            if (Array.IndexOf(Wide, sid) >= 0) return true;
            return sid.StartsWith("S-1-5-21-", StringComparison.Ordinal) && (sid.EndsWith("-513", StringComparison.Ordinal) || sid.EndsWith("-514", StringComparison.Ordinal));
        }

        // Reads the password from a text file (first line). strict: from the policy, so the owner must be SYSTEM, the Administrators or
        // TrustedInstaller and no wide group may read it. Returns null and a plain reason when it must not be used. The reason never
        // holds the content.
        public static string Read(string path, bool strict, IBiosFileAcl acl, Func<string, string> readAll, out string problem)
        {
            problem = null;
            if (string.IsNullOrWhiteSpace(path)) { problem = "No BIOS password file is named."; return null; }
            string p = path.Trim().Trim('"');
            if (p.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)) { problem = "The BIOS settings interface needs the password as text. A .bin file is not used here."; return null; }
            if (acl != null)
            {
                string owner = acl.Owner(p);
                string me = null;
                if (!strict)
                {
                    try { using (WindowsIdentity id = WindowsIdentity.GetCurrent()) me = id.User == null ? null : id.User.Value; }
                    catch (Exception) { }
                }
                if (owner != null && !ProgramDataAcl.IsTrustedOwner(owner, me))
                {
                    problem = "The BIOS password file is not owned by an administrator, so it is not used.";
                    return null;
                }
                if (owner == null && strict) { problem = "The owner of the BIOS password file is not known, so it is not used."; return null; }
                if (strict)
                {
                    List<string> readers = acl.Readers(p);
                    if (readers != null)
                        foreach (string sid in readers)
                            if (IsWide(sid)) { problem = "Users can read the BIOS password file, so it is not used. Let only administrators and SYSTEM read it."; return null; }
                }
            }
            string text;
            try { text = readAll != null ? readAll(p) : File.ReadAllText(p); }
            catch (FileNotFoundException) { problem = "The BIOS password file was not found."; return null; }
            catch (DirectoryNotFoundException) { problem = "The BIOS password file was not found."; return null; }
            catch (Exception) { problem = "The BIOS password file could not be read."; return null; }
            if (text == null) { problem = "The BIOS password file could not be read."; return null; }
            string first = null;
            foreach (string line in text.Replace("\uFEFF", "").Split('\n'))
            {
                string t = line.TrimEnd('\r');
                if (t.Trim().Length > 0) { first = t; break; }
            }
            if (first == null) { problem = "The BIOS password file is empty."; return null; }
            return first;
        }
    }
}
