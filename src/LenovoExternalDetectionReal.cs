namespace PatchVice
{
    using System;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Security.Cryptography.X509Certificates;
    using System.Threading;

    // The real download folder, downloader and signature check for Lenovo's detection programs (Windows).
    public static class LenovoDetectionReal
    {
        public static readonly IDetectionFiles Files = new RealFiles();
        public static readonly IDetectionSignature Signature = new RealSignature();

        // Admin-only when PatchVice is elevated (Downloads under ProgramData), else a per-user folder.
        public static string Folder()
        {
            bool admin = ProgramDataAcl.IsAdmin();
            string root = admin ? ProgramDataAcl.Downloads : ProgramDataAcl.UserCache;
            if (admin) { try { ProgramDataAcl.Ensure(); } catch (Exception) { } }
            return WinPath.Combine(root, "LenovoDetect");
        }

        sealed class RealFiles : IDetectionFiles, IDetectionHold
        {
            // FileShare.Read: nobody can write, rename or delete the file while it is held; Windows can still start it.
            public IDisposable Hold(string file)
            {
                return new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            }

            public string Download(CatalogUpdate package, PackageFile file, CancellationToken cancel)
            {
                CatalogUpdate one = new CatalogUpdate();
                one.Vendor = Vendor.Lenovo;
                one.Id = (package.Id ?? "package") + "-detect";
                one.DownloadUrl = file.Url;
                one.FileName = file.FileName;
                one.Size = file.Size;
                one.Sha256 = file.Sha256;
                one.Md5 = file.Md5;
                string root = Folder();
                Downloader d = new Downloader(new PatchHttp(Policy.MirrorHosts(), PcSettings.ProxyUrl), root);
                if (ProgramDataAcl.IsAdmin())
                {
                    // Elevated or SYSTEM: the program runs only from a folder that no user can change, every folder down to it.
                    string dir = d.DirFor(one);
                    Directory.CreateDirectory(dir);
                    string[] chain = { ProgramDataAcl.Root, ProgramDataAcl.Downloads, root, WinPath.GetDirectoryName(dir), dir };
                    foreach (string c in chain)
                        if (!ShadowSafety.IsAdminOnly(c)) throw new InvalidOperationException("the folder " + c + " is not for administrators only");
                }
                return d.Download(one, null, cancel).MainFile;
            }

            public string Hash(string file, bool md5) { return Downloader.Hash(file, md5, CancellationToken.None); }
        }

        sealed class RealSignature : IDetectionSignature
        {
            public DetectSignature Check(string file)
            {
                DetectSignature r = new DetectSignature();
                if (!File.Exists(file)) { r.Message = "the file is missing"; return r; }
                int hr = WinTrustCall.Verify(file, true);
                uint u = unchecked((uint)hr);
                // No revocation list in the cache (offline): the rest of the chain is checked without a revocation answer.
                if (u == 0x80092012 || u == 0x80092013) hr = WinTrustCall.Verify(file, false);
                r.Valid = hr == 0;
                r.Message = TrustRules.MessageFor(hr);
                if (r.Valid)
                {
                    try { r.Subject = X509Certificate.CreateFromSignedFile(file).Subject; }
                    catch (Exception) { r.Valid = false; r.Message = "the signer could not be read"; }
                }
                return r;
            }
        }

        // WinVerifyTrust, WINTRUST_ACTION_GENERIC_VERIFY_V2, no UI. cacheRevocation: the whole chain is checked for revocation, from
        // the cache only (no network).
        static class WinTrustCall
        {
            static readonly Guid GenericVerifyV2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FD430C7");

            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            sealed class FileInfo
            {
                public uint cbStruct = (uint)Marshal.SizeOf(typeof(FileInfo));
                public string pcwszFilePath;
                public IntPtr hFile = IntPtr.Zero;
                public IntPtr pgKnownSubject = IntPtr.Zero;
            }

            [StructLayout(LayoutKind.Sequential)]
            sealed class Data
            {
                public uint cbStruct = (uint)Marshal.SizeOf(typeof(Data));
                public IntPtr pPolicyCallbackData = IntPtr.Zero;
                public IntPtr pSIPClientData = IntPtr.Zero;
                public uint dwUIChoice = 2;            // WTD_UI_NONE
                public uint fdwRevocationChecks = 1;   // WTD_REVOKE_WHOLECHAIN
                public uint dwUnionChoice = 1;         // WTD_CHOICE_FILE
                public IntPtr pFile = IntPtr.Zero;
                public uint dwStateAction = 0;
                public IntPtr hWVTStateData = IntPtr.Zero;
                public IntPtr pwszURLReference = IntPtr.Zero;
                public uint dwProvFlags = 0x1000;      // WTD_CACHE_ONLY_URL_RETRIEVAL
                public uint dwUIContext = 0;
                public IntPtr pSignatureSettings = IntPtr.Zero;
            }

            [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
            static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid action, Data data);

            public static int Verify(string file, bool revocationFromCache)
            {
                IntPtr fi = IntPtr.Zero;
                try
                {
                    FileInfo info = new FileInfo();
                    info.pcwszFilePath = Path.GetFullPath(file);
                    fi = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(FileInfo)));
                    Marshal.StructureToPtr(info, fi, false);
                    Data data = new Data();
                    data.pFile = fi;
                    if (!revocationFromCache) { data.fdwRevocationChecks = 0; data.dwProvFlags = 0x10; }
                    data.dwStateAction = 1; // WTD_STATEACTION_VERIFY
                    try { return WinVerifyTrust(new IntPtr(-1), GenericVerifyV2, data); }
                    finally
                    {
                        data.dwStateAction = 2; // WTD_STATEACTION_CLOSE
                        try { WinVerifyTrust(new IntPtr(-1), GenericVerifyV2, data); } catch (Exception) { }
                    }
                }
                catch (Exception) { return unchecked((int)0x80004005); }
                finally { if (fi != IntPtr.Zero) { try { Marshal.FreeHGlobal(fi); } catch (Exception) { } } }
            }
        }
    }
}
