namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Security.Cryptography.X509Certificates;
    using System.Text.RegularExpressions;

    public sealed class TrustResult
    {
        public bool Valid;
        // The subject of the signing certificate, e.g. "CN=Dell Inc., O=Dell Inc., L=Round Rock, S=Texas, C=US".
        public string Subject;
        public string Message;
    }

    public static class TrustRules
    {
        // Plain words for the WinVerifyTrust result codes people meet.
        public static string MessageFor(int hr)
        {
            uint c = unchecked((uint)hr);
            switch (c)
            {
                case 0: return "The signature is valid.";
                case 0x800B0100: return "The file is not signed.";
                case 0x800B0101: return "The signing certificate has expired.";
                case 0x800B0109: return "The signing certificate does not chain to a trusted root.";
                case 0x800B010A: return "The signing certificate chain could not be built.";
                case 0x800B0111: return "The signer is explicitly not trusted on this PC.";
                case 0x800B0004: return "The signer is not trusted on this PC.";
                case 0x80096010: return "The file has been changed after it was signed.";
                case 0x80096019: return "The signing certificate is not allowed for code signing.";
                case 0x80092026: return "The signature is not valid.";
                case 0x80096004: return "The signature of the file is not valid.";
                case 0x80004005: return "The signature could not be checked.";
                default: return "The signature check failed (0x" + c.ToString("X8") + ").";
            }
        }

        // The O= and CN= values of a certificate subject.
        public static List<string> Names(string subject)
        {
            List<string> l = new List<string>();
            if (string.IsNullOrEmpty(subject)) return l;
            foreach (Match m in Regex.Matches(subject, "(?:^|,\\s*)(?:CN|O)=(\"(?:[^\"]|\"\")*\"|[^,]*)", RegexOptions.IgnoreCase))
            {
                string v = m.Groups[1].Value.Trim();
                if (v.Length >= 2 && v[0] == '"' && v[v.Length - 1] == '"') v = v.Substring(1, v.Length - 2).Replace("\"\"", "\"");
                if (v.Length > 0) l.Add(v);
            }
            return l;
        }

        // Microsoft-signed catalogs are accepted for HP by default; the list can be changed.
        public static string[] DefaultExtra(Vendor v)
        {
            if (v == Vendor.HP) return new string[] { "Microsoft Corporation" };
            return new string[0];
        }

        static bool StartsWord(string name, string prefix)
        {
            if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
            if (name.Length == prefix.Length) return true;
            char c = name[prefix.Length];
            return !char.IsLetterOrDigit(c);
        }

        // True when the signer is the vendor (or in the extra list). "Dell Inc.", "Dell Technologies Inc.", "HP Inc.",
        // "Hewlett-Packard Company" and "Lenovo" match; "Dellwood Ltd" does not.
        public static bool SubjectMatchesVendor(Vendor vendor, string subject, IEnumerable<string> extraAccepted)
        {
            List<string> names = Names(subject);
            foreach (string n in names)
            {
                switch (vendor)
                {
                    case Vendor.Dell: if (StartsWord(n, "Dell")) return true; break;
                    case Vendor.HP: if (StartsWord(n, "HP") || StartsWord(n, "Hewlett")) return true; break;
                    case Vendor.Lenovo: if (StartsWord(n, "Lenovo")) return true; break;
                }
                if (extraAccepted != null)
                    foreach (string e in extraAccepted)
                        if (!string.IsNullOrEmpty(e) && string.Equals(n, e, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }

    // The Authenticode signature of a file (catalog cabs).
    public static class Trust
    {
        static readonly Guid GenericVerifyV2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FD430C7");

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        sealed class WintrustFileInfo
        {
            public uint cbStruct = (uint)Marshal.SizeOf(typeof(WintrustFileInfo));
            public string pcwszFilePath;
            public IntPtr hFile = IntPtr.Zero;
            public IntPtr pgKnownSubject = IntPtr.Zero;
        }

        [StructLayout(LayoutKind.Sequential)]
        sealed class WintrustData
        {
            public uint cbStruct = (uint)Marshal.SizeOf(typeof(WintrustData));
            public IntPtr pPolicyCallbackData = IntPtr.Zero;
            public IntPtr pSIPClientData = IntPtr.Zero;
            public uint dwUIChoice = 2;          // WTD_UI_NONE
            public uint fdwRevocationChecks = 0; // WTD_REVOKE_NONE
            public uint dwUnionChoice = 1;       // WTD_CHOICE_FILE
            public IntPtr pFile = IntPtr.Zero;
            public uint dwStateAction = 0;       // WTD_STATEACTION_IGNORE
            public IntPtr hWVTStateData = IntPtr.Zero;
            public IntPtr pwszURLReference = IntPtr.Zero;
            public uint dwProvFlags = 0x00000010; // WTD_REVOCATION_CHECK_NONE: no online revocation lookup
            public uint dwUIContext = 0;
            public IntPtr pSignatureSettings = IntPtr.Zero;
        }

        [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid action, WintrustData data);

        // Checks the Authenticode signature of a file. Never throws.
        public static TrustResult Check(string file)
        {
            TrustResult r = new TrustResult();
            if (string.IsNullOrEmpty(file) || !File.Exists(file))
            {
                r.Message = "The file to check was not found.";
                return r;
            }
            if (Path.DirectorySeparatorChar != '\\')
            {
                r.Message = "Signatures can only be checked on Windows.";
                return r;
            }
            IntPtr fi = IntPtr.Zero;
            try
            {
                WintrustFileInfo info = new WintrustFileInfo();
                info.pcwszFilePath = Path.GetFullPath(file);
                fi = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WintrustFileInfo)));
                Marshal.StructureToPtr(info, fi, false);
                WintrustData data = new WintrustData();
                data.pFile = fi;
                data.dwStateAction = 1; // WTD_STATEACTION_VERIFY
                int hr;
                try { hr = WinVerifyTrust(new IntPtr(-1), GenericVerifyV2, data); }
                finally
                {
                    data.dwStateAction = 2; // WTD_STATEACTION_CLOSE
                    try { WinVerifyTrust(new IntPtr(-1), GenericVerifyV2, data); } catch (Exception) { }
                }
                r.Valid = hr == 0;
                r.Message = TrustRules.MessageFor(hr);
                if (r.Valid || hr != unchecked((int)0x800B0100)) r.Subject = SubjectOf(file);
            }
            catch (Exception ex)
            {
                r.Valid = false;
                r.Message = "The signature could not be checked: " + ex.Message;
            }
            finally
            {
                if (fi != IntPtr.Zero)
                {
                    try { Marshal.FreeHGlobal(fi); } catch (Exception) { }
                }
            }
            return r;
        }

        static string SubjectOf(string file)
        {
            try { return X509Certificate.CreateFromSignedFile(file).Subject; }
            catch (Exception) { return null; }
        }

        // Valid signature and signed by the vendor (or by one of the extra names).
        public static TrustResult CheckVendor(string file, Vendor vendor, IEnumerable<string> extraAccepted)
        {
            TrustResult r = Check(file);
            if (!r.Valid) return r;
            if (!TrustRules.SubjectMatchesVendor(vendor, r.Subject, extraAccepted ?? TrustRules.DefaultExtra(vendor)))
            {
                r.Valid = false;
                r.Message = "The file is signed, but not by " + Vendors.Name(vendor) + " (signer: " + (r.Subject ?? "unknown") + ").";
            }
            return r;
        }
    }
}
