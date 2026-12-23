namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Security;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Threading;

    // The central store of PatchVice 1.5: three parts (reports of the PCs, approvals and holds, settings), on a file share
    // or in an Azure storage account. Everything read from it is untrusted data; who may write what is decided by the store.

    // status (one report per PC), control (approvals and holds), config (central settings and the description of the store).
    public enum CentralPart
    {
        Status,
        Control,
        Config
    }

    // A file that was read. ETag says which version it was; give it back to Write so that a change made meanwhile is noticed.
    public sealed class CentralFile
    {
        public string Name;
        public string Text;
        public string ETag;
        public DateTime ModifiedUtc;
    }

    // One file in a listing.
    public sealed class CentralEntry
    {
        public string Name;
        public long Size;
        public DateTime ModifiedUtc;
    }

    // Something the store could not do, with a plain sentence in Message.
    public class CentralException : Exception
    {
        public CentralException(string message) : base(message) { }
    }

    // The file was changed, made or removed by someone else since it was read. Nothing was written.
    public sealed class CentralConflictException : CentralException
    {
        public CentralConflictException(string message) : base(message) { }
    }

    // The store refused: the account does not have the right that is needed.
    public sealed class CentralDeniedException : CentralException
    {
        public CentralDeniedException(string message) : base(message) { }
    }

    // There is no store at the address: the folders or the containers are missing.
    public sealed class CentralNotSetUpException : CentralException
    {
        public CentralNotSetUpException(string message) : base(message) { }
    }

    public interface ICentralStore
    {
        // Where the store is, for a status line.
        string Describe();

        // The file, or null when there is none.
        CentralFile Read(CentralPart part, string name);

        // Writes the file. ifMatch is the ETag of the version that was read; null means the file must not exist yet.
        // Throws CentralConflictException when that is no longer so.
        void Write(CentralPart part, string name, string text, string ifMatch);

        // The files of a part. Files with a name the part does not allow are left out.
        List<CentralEntry> List(CentralPart part);

        // Removes the file. A file that is not there is not an error.
        void Delete(CentralPart part, string name);
    }

    // The file names, the size caps and the sentences that both stores use.
    public static class CentralNames
    {
        public const string Approvals = "PatchVice-approvals.json";
        public const string Holds = "PatchVice-holds.json";
        public const string Settings = "PatchVice-settings.json";
        public const string Description = "PatchVice-central.json";

        public const int MaxListed = 50000;

        // A computer name in upper case. \z and not $, which would allow a line break at the end.
        static readonly Regex RxStatus = new Regex(@"^[A-Z0-9_-]{1,63}\.json\z", RegexOptions.CultureInvariant);
        static readonly Regex RxOther = new Regex(@"^[A-Za-z0-9_-]{1,80}\.json\z", RegexOptions.CultureInvariant);
        // Windows opens a device instead of a file for these, whatever comes after the dot.
        static readonly Regex RxDevice = new Regex(@"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])\.", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // True for a file name (never a path) that the part may hold.
        public static bool IsValid(CentralPart part, string name)
        {
            if (string.IsNullOrEmpty(name) || RxDevice.IsMatch(name)) return false;
            return (part == CentralPart.Status ? RxStatus : RxOther).IsMatch(name);
        }

        public static void Check(CentralPart part, string name)
        {
            if (!IsValid(part, name)) throw new CentralException("That is not a file name the central store allows.");
        }

        // The largest file of a part that is read or written, in bytes.
        public static int MaxBytes(CentralPart part)
        {
            return part == CentralPart.Config ? CentralSettings.MaxBytes : 256 * 1024;   // 1.5 (I)
        }

        public static void CheckSize(CentralPart part, long bytes)
        {
            if (bytes > MaxBytes(part))
                throw new CentralException("The file is larger than " + (MaxBytes(part) / 1024).ToString(CultureInfo.InvariantCulture) + " KB, which the central store does not allow.");
        }

        // "status", "control" or "config".
        public static string Folder(CentralPart part)
        {
            switch (part)
            {
                case CentralPart.Status: return "status";
                case CentralPart.Control: return "control";
                case CentralPart.Config: return "config";
            }
            throw new ArgumentOutOfRangeException("part");
        }

        // The sentence for a refusal: which right is missing for what was tried.
        public static string Denied(CentralPart part, bool write)
        {
            if (!write) return "You are not allowed to read the central store. Reading needs the PatchVice Readers role, or a higher one.";
            if (part == CentralPart.Control) return "You are not allowed to change approvals and holds. That needs the PatchVice Operators role, or PatchVice Admins.";
            if (part == CentralPart.Config) return "You are not allowed to change the central settings. That needs the PatchVice Admins role.";
            return "You are not allowed to change or remove device reports. That needs the PatchVice Admins role.";
        }

        // 1.5 review: the version of a file that was saved but could not be read again. No store has this version, and
        // a draft that holds it reads the file again before it writes.
        public const string UnknownTag = "?";

        public static void CheckTag(bool exists, string tag)
        {
            if (exists && tag == UnknownTag) throw new CentralConflictException(Changed);
        }

        public const string Changed = "The file was changed by someone else since you read it. Nothing was saved. Read it again and repeat your change.";
    }

    public enum CentralLocationKind
    {
        // Nothing is set.
        None,
        // A UNC or local folder.
        Folder,
        // The https address of an Azure storage account.
        Azure,
        // Set, but neither of the two.
        Invalid
    }

    // Where the store is, as the policy or the setting says.
    public static class CentralLocation
    {
        public const string WhatIsAllowed = "Enter a folder such as \\\\server\\PatchViceCentral, or the address of a storage account such as https://contosopatchvice.blob.core.windows.net. Only the public Azure cloud (blob.core.windows.net) is supported for now.";

        public static CentralLocationKind KindOf(string location)
        {
            string s = (location ?? "").Trim();
            if (s.Length == 0) return CentralLocationKind.None;
            if (s.Length > 1000) return CentralLocationKind.Invalid;
            if (s.IndexOf("://", StringComparison.Ordinal) >= 0)
                return AzureAccountRules.Normalize(s) != null ? CentralLocationKind.Azure : CentralLocationKind.Invalid;
            return WinPath.IsValid(s) && WinPath.IsPathRooted(s) ? CentralLocationKind.Folder : CentralLocationKind.Invalid;
        }

        // The store at the address. token gives the access token for Azure and is not used for a folder; http is null
        // for the real network.
        public static ICentralStore Open(string location, Func<string> token, ICentralHttp http)
        {
            switch (KindOf(location))
            {
                case CentralLocationKind.Folder: return new FolderCentralStore(location.Trim());
                case CentralLocationKind.Azure: return new AzureCentralStore(location.Trim(), token, http);
                case CentralLocationKind.None: throw new CentralNotSetUpException("No central store is set.");
                default: throw new CentralException("The address of the central store cannot be used. " + WhatIsAllowed);
            }
        }
    }

    // A store in a folder, usually a file share. The sub-folders are status, control and config.
    public sealed class FolderCentralStore : ICentralStore
    {
        public readonly string Root;

        public FolderCentralStore(string root)
        {
            if (string.IsNullOrWhiteSpace(root) || !WinPath.IsValid(root) || !WinPath.IsPathRooted(root))
                throw new CentralException("The folder of the central store is not a full path.");
            Root = root.Trim();
        }

        public string Describe()
        {
            return "Folder " + Root;
        }

        public string FolderOf(CentralPart part)
        {
            return Path.Combine(Root, CentralNames.Folder(part));
        }

        public CentralFile Read(CentralPart part, string name)
        {
            CentralNames.Check(part, name);
            string path = Path.Combine(FolderOf(part), name);
            return Guard<CentralFile>(part, false, delegate
            {
                try
                {
                    FileInfo info = new FileInfo(path);
                    if (!info.Exists) { CheckFolder(part, false); return null; }
                    CentralNames.CheckSize(part, info.Length);
                    CentralFile f = new CentralFile();
                    f.Name = name;
                    f.ModifiedUtc = info.LastWriteTimeUtc;
                    // 1.5 review: the version is made from the bytes that were read, not from the time and size of the file. Those
                    // can be an old answer of the network client, and two saves in one moment can share them.
                    byte[] bytes = ReadBytes(part, path);
                    f.ETag = Tag(bytes);
                    f.Text = Text(bytes);
                    return f;
                }
                catch (FileNotFoundException) { return null; }
            });
        }

        public void Write(CentralPart part, string name, string text, string ifMatch)
        {
            CentralNames.Check(part, name);
            byte[] data = new UTF8Encoding(false).GetBytes(text ?? "");
            CentralNames.CheckSize(part, data.Length);
            string dir = FolderOf(part);
            string path = Path.Combine(dir, name);
            Guard<bool>(part, true, delegate
            {
                CheckFolder(part, true);
                // One writer at a time, so that nobody saves between the check of the version and the replace.
                using (Lock(path + ".lock"))
                {
                    // 1.5 review: what is in the file now is read through an open file, under the lock.
                    byte[] now = null;
                    try { now = ReadBytes(part, path); }
                    catch (FileNotFoundException) { }
                    bool same = ifMatch == null ? now == null : now != null && Tag(now) == ifMatch;
                    if (!same) throw new CentralConflictException(CentralNames.Changed);
                    string tmp = Path.Combine(dir, name + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp");
                    try
                    {
                        using (FileStream fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        {
                            fs.Write(data, 0, data.Length);
                            fs.Flush();
                        }
                        SafeIo.Commit(tmp, path);
                    }
                    finally
                    {
                        try { if (File.Exists(tmp)) File.Delete(tmp); }
                        catch (Exception) { }
                    }
                }
                return true;
            });
        }

        public List<CentralEntry> List(CentralPart part)
        {
            return Guard<List<CentralEntry>>(part, false, delegate
            {
                CheckFolder(part, false);
                List<CentralEntry> list = new List<CentralEntry>();
                foreach (FileInfo info in new DirectoryInfo(FolderOf(part)).EnumerateFiles("*.json"))
                {
                    if (list.Count >= CentralNames.MaxListed) break;
                    // A link could lead out of the folder.
                    if (!CentralNames.IsValid(part, info.Name) || (info.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    try
                    {
                        CentralEntry e = new CentralEntry();
                        e.Name = info.Name;
                        e.Size = info.Length;
                        e.ModifiedUtc = info.LastWriteTimeUtc;
                        list.Add(e);
                    }
                    // Replaced while the folder was read.
                    catch (FileNotFoundException) { }
                }
                return list;
            });
        }

        public void Delete(CentralPart part, string name)
        {
            CentralNames.Check(part, name);
            Guard<bool>(part, true, delegate
            {
                CheckFolder(part, true);
                File.Delete(Path.Combine(FolderOf(part), name));
                return true;
            });
        }

        // 1.5 review: the version of a file is the SHA-256 of its bytes.
        public static string Tag(byte[] content)
        {
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
            {
                StringBuilder b = new StringBuilder("h");
                foreach (byte x in sha.ComputeHash(content ?? new byte[0])) b.Append(x.ToString("x2", CultureInfo.InvariantCulture));
                return b.ToString();
            }
        }

        // 1.5 review: the lock that one writer of a file holds, for PatchVice.exe /approvals as well. Throws
        // CentralConflictException when someone else holds it.
        public static IDisposable TakeLock(string file)
        {
            return Lock(file + ".lock");
        }

        static string Text(byte[] b)
        {
            int skip = b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF ? 3 : 0;
            try { return new UTF8Encoding(false, true).GetString(b, skip, b.Length - skip); }
            catch (ArgumentException) { throw new CentralException("The file is not text."); }
        }

        // At most one byte more than allowed is read, so a file that grows after the size check is never read whole.
        static byte[] ReadBytes(CentralPart part, string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (MemoryStream ms = new MemoryStream())
            {
                byte[] buf = new byte[8192];
                int n;
                while (ms.Length <= CentralNames.MaxBytes(part) && (n = fs.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
                CentralNames.CheckSize(part, ms.Length);
                return ms.ToArray();
            }
        }

        static FileStream Lock(string path)
        {
            for (int attempt = 0; ; attempt++)
            {
                try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 16, FileOptions.DeleteOnClose); }
                catch (UnauthorizedAccessException)
                {
                    // Windows also says this for a lock file that is just being removed.
                    if (attempt > 0) throw;
                    Thread.Sleep(200);
                }
                catch (DirectoryNotFoundException) { throw; }
                catch (IOException) { throw new CentralConflictException("Someone else is saving this file. Try again in a moment."); }
            }
        }

        // Directory.Exists says false both for a missing folder and for one that may not be opened; this tells them apart.
        void CheckFolder(CentralPart part, bool write)
        {
            try
            {
                if ((File.GetAttributes(FolderOf(part)) & FileAttributes.Directory) != 0) return;
            }
            catch (UnauthorizedAccessException) { throw new CentralDeniedException(CentralNames.Denied(part, write)); }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            throw new CentralNotSetUpException("The central store is not set up at " + Root + ", or it cannot be reached: the folder " + CentralNames.Folder(part) + " was not found.");
        }

        T Guard<T>(CentralPart part, bool write, Func<T> work)
        {
            try { return work(); }
            catch (CentralException) { throw; }
            catch (UnauthorizedAccessException) { throw new CentralDeniedException(CentralNames.Denied(part, write)); }
            catch (SecurityException) { throw new CentralDeniedException(CentralNames.Denied(part, write)); }
            catch (DirectoryNotFoundException) { throw new CentralNotSetUpException("The central store is not set up at " + Root + ", or it cannot be reached."); }
            catch (IOException ex) { throw new CentralException("The central store could not be " + (write ? "written" : "read") + ": " + ex.Message); }
        }
    }
}
