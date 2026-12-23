namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;

    // The files of another PC, as the Remote PC page reads them. Everything goes through this, so the tests use a made-up PC.
    public enum RemoteFilesError { Other, Denied, NotReachable, TimedOut, TooBig }

    public sealed class RemoteFilesException : Exception
    {
        public readonly RemoteFilesError Error;
        // The Windows error number, or 0 when it is not known.
        public readonly int Code;

        public RemoteFilesException(RemoteFilesError error, int code, string message)
            : base(message ?? error.ToString())
        {
            Error = error;
            Code = code;
        }
    }

    public interface IRemoteFiles
    {
        // A file or a folder. False only when it is not there; every other problem is a RemoteFilesException.
        bool Exists(string path);
        // The whole file, or null when it is not there. A file over max bytes is not read (TooBig).
        byte[] Read(string path, long max);
        // The last max bytes of a file, or null when it is not there. cut: the start of the file was left out.
        byte[] ReadTail(string path, long max, out bool cut);
        // The version of a program file, or null.
        string FileVersion(string path);
        // The names (not the paths) of the files in a folder that match the pattern. Empty when the folder is not there.
        string[] Files(string folder, string pattern);
        // Makes an empty file. A file that is already there is left as it is. The folder is never made.
        void CreateEmpty(string path);
    }

    // The real one: UNC paths over the administrative share.
    public sealed class UncRemoteFiles : IRemoteFiles
    {
        // The Windows error numbers that mean "you may not" and "the PC is not there".
        public static RemoteFilesError Classify(int code)
        {
            switch (code)
            {
                case 5:      // access denied
                case 86:     // wrong password
                case 1219:   // already connected with another account
                case 1326:
                case 1327:
                case 1330:
                case 1385:
                case 1907:
                case 1909:
                    return RemoteFilesError.Denied;
                case 51:
                case 52:
                case 53:     // network path not found
                case 59:
                case 64:
                case 67:     // network name not found
                case 121:
                case 1225:
                case 1231:
                case 1232:
                    return RemoteFilesError.NotReachable;
                default:
                    return RemoteFilesError.Other;
            }
        }

        static RemoteFilesException Wrap(Exception ex)
        {
            if (ex is RemoteFilesException) return (RemoteFilesException)ex;
            if (ex is UnauthorizedAccessException) return new RemoteFilesException(RemoteFilesError.Denied, 5, ex.Message);
            int hr = ex.HResult;
            int code = (hr & unchecked((int)0xFFFF0000)) == unchecked((int)0x80070000) ? hr & 0xFFFF : 0;
            return new RemoteFilesException(Classify(code), code, ex.Message);
        }

        public bool Exists(string path)
        {
            // Not File.Exists: it answers false also when access is denied or the PC does not answer.
            try { File.GetAttributes(path); return true; }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
            catch (Exception ex) { throw Wrap(ex); }
        }

        static FileStream Open(string path)
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        }

        // Up to count bytes from where the stream is. A file that shrinks meanwhile gives fewer.
        static byte[] Take(Stream s, int count)
        {
            byte[] b = new byte[count];
            int got = 0;
            while (got < count) { int n = s.Read(b, got, count - got); if (n <= 0) break; got += n; }
            if (got < count) Array.Resize(ref b, got);
            return b;
        }

        public byte[] Read(string path, long max)
        {
            try
            {
                using (FileStream s = Open(path))
                {
                    if (s.Length > max) throw new RemoteFilesException(RemoteFilesError.TooBig, 0, "The file is too large.");
                    return Take(s, (int)s.Length);
                }
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
            catch (Exception ex) { throw Wrap(ex); }
        }

        public byte[] ReadTail(string path, long max, out bool cut)
        {
            cut = false;
            try
            {
                using (FileStream s = Open(path))
                {
                    long start = Math.Max(0, s.Length - max);
                    cut = start > 0;
                    s.Seek(start, SeekOrigin.Begin);
                    return Take(s, (int)(s.Length - start));
                }
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
            catch (Exception ex) { throw Wrap(ex); }
        }

        public string FileVersion(string path)
        {
            try { return FileVersionInfo.GetVersionInfo(path).FileVersion; }
            catch (FileNotFoundException) { return null; }
            catch (Exception ex) { throw Wrap(ex); }
        }

        public string[] Files(string folder, string pattern)
        {
            try
            {
                List<string> l = new List<string>();
                foreach (string f in Directory.EnumerateFiles(folder, pattern))
                {
                    l.Add(Path.GetFileName(f));
                    if (l.Count >= 1000) break;
                }
                return l.ToArray();
            }
            catch (DirectoryNotFoundException) { return new string[0]; }
            catch (Exception ex) { throw Wrap(ex); }
        }

        public void CreateEmpty(string path)
        {
            try
            {
                using (new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
            }
            catch (Exception ex)
            {
                // Asked already and not yet picked up: that is as good.
                try { if (File.Exists(path)) return; }
                catch (Exception) { }
                throw Wrap(ex);
            }
        }
    }

    // A made-up PC in memory, for the demo and the tests. Paths are compared without case, as Windows does.
    public sealed class MemoryRemoteFiles : IRemoteFiles
    {
        public readonly Dictionary<string, byte[]> Content = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, string> Versions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> Folders = new List<string>();
        public readonly List<string> Created = new List<string>();
        // Every path that was asked for, so a test can see that nothing else was read.
        public readonly List<string> Asked = new List<string>();
        // A test makes a path fail or hang here.
        public Action<string> Before;

        void Ask(string path)
        {
            lock (Asked) Asked.Add(path);
            if (Before != null) Before(path);
        }

        public void Put(string path, string text)
        {
            Content[path] = new System.Text.UTF8Encoding(false).GetBytes(text ?? "");
        }

        public bool Exists(string path)
        {
            Ask(path);
            if (Content.ContainsKey(path) || Versions.ContainsKey(path)) return true;
            string dir = path.TrimEnd('\\') + "\\";
            foreach (string f in Folders) if ((f.TrimEnd('\\') + "\\").StartsWith(dir, StringComparison.OrdinalIgnoreCase)) return true;
            foreach (string f in Content.Keys) if (f.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) return true;
            foreach (string f in Versions.Keys) if (f.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public byte[] Read(string path, long max)
        {
            Ask(path);
            byte[] b;
            if (!Content.TryGetValue(path, out b)) return null;
            if (b.Length > max) throw new RemoteFilesException(RemoteFilesError.TooBig, 0, "The file is too large.");
            return (byte[])b.Clone();
        }

        public byte[] ReadTail(string path, long max, out bool cut)
        {
            Ask(path);
            cut = false;
            byte[] b;
            if (!Content.TryGetValue(path, out b)) return null;
            if (b.Length <= max) return (byte[])b.Clone();
            cut = true;
            byte[] t = new byte[max];
            Array.Copy(b, b.Length - max, t, 0, max);
            return t;
        }

        public string FileVersion(string path)
        {
            Ask(path);
            string v;
            return Versions.TryGetValue(path, out v) ? v : null;
        }

        public string[] Files(string folder, string pattern)
        {
            Ask(folder);
            string dir = folder.TrimEnd('\\') + "\\";
            int star = pattern.IndexOf('*');
            string head = star < 0 ? pattern : pattern.Substring(0, star), tail = star < 0 ? "" : pattern.Substring(star + 1);
            List<string> l = new List<string>();
            foreach (string f in Content.Keys)
            {
                if (!f.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) continue;
                string name = f.Substring(dir.Length);
                if (name.IndexOf('\\') >= 0 || !name.StartsWith(head, StringComparison.OrdinalIgnoreCase) || !name.EndsWith(tail, StringComparison.OrdinalIgnoreCase)) continue;
                l.Add(name);
            }
            return l.ToArray();
        }

        public void CreateEmpty(string path)
        {
            Ask(path);
            Created.Add(path);
            if (!Content.ContainsKey(path)) Content[path] = new byte[0];
        }
    }
}
