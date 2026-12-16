namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;

    // Files PatchVice saves (names, profiles, history, the saved sign-in) are written whole or not at all, and a file that
    // cannot be read is kept aside, so one bad file never stops the app and is never overwritten by the next save.
    public static class SafeIo
    {
        // Largest file read back, so a huge or made-up file cannot use up memory.
        public const long MaxSmallFile = 8L * 1024 * 1024;
        public const long MaxSnapshotFile = 256L * 1024 * 1024;

        // Writes to a temporary file in the same folder, then replaces the target. A crash leaves the old file.
        public static void WriteAtomic(string path, byte[] data)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            Directory.CreateDirectory(dir);
            string tmp = Path.Combine(dir, Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp");
            try
            {
                using (FileStream fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.Write(data, 0, data.Length);
                    fs.Flush();
                }
                Commit(tmp, path);
            }
            catch (Exception)
            {
                try { File.Delete(tmp); } catch (Exception) { }
                throw;
            }
        }

        public static void WriteAtomic(string path, string text, Encoding enc)
        {
            WriteAtomic(path, enc.GetBytes(text));
        }

        // Moves a finished temporary file over its target.
        public static void Commit(string tmp, string path)
        {
            if (File.Exists(path))
            {
                try { File.Replace(tmp, path, null); return; }
                catch (IOException) { }
                catch (PlatformNotSupportedException) { }
                File.Delete(path);
            }
            File.Move(tmp, path);
        }

        // Reads a file up to max bytes. A larger file is not read.
        public static byte[] ReadLimited(string path, long max)
        {
            FileInfo fi = new FileInfo(path);
            if (fi.Length > max) throw new InvalidDataException("The file " + fi.Name + " is larger than " + (max / 1024 / 1024).ToString(CultureInfo.InvariantCulture) + " MB, so it was not read.");
            return File.ReadAllBytes(path);
        }

        // A stream that stops reading after max bytes with an exception, for files that are decompressed.
        public static Stream Limit(Stream inner, long max)
        {
            return new LimitedStream(inner, max);
        }

        // Renames a file that cannot be read to <name>.broken-<time>, keeps the newest three, and returns the new path (or null).
        public static string Quarantine(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                string stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                string target = path + ".broken-" + stamp;
                int n = 1;
                while (File.Exists(target)) target = path + ".broken-" + stamp + "-" + (n++).ToString(CultureInfo.InvariantCulture);
                File.Move(path, target);
                PruneBroken(path);
                return target;
            }
            catch (Exception) { return null; }
        }

        static void PruneBroken(string path)
        {
            try
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(path));
                List<string> old = new List<string>(Directory.GetFiles(dir, Path.GetFileName(path) + ".broken-*"));
                old.Sort(StringComparer.Ordinal);
                for (int i = 0; i < old.Count - 3; i++) File.Delete(old[i]);
            }
            catch (Exception) { }
        }

        // A CSV cell that cannot start a formula in Excel: a leading = + - @ tab or CR gets a quote in front.
        public static string CsvCell(string v, string sep)
        {
            if (v == null) return "";
            if (v.Length > 0 && "=+-@\t\r".IndexOf(v[0]) >= 0) v = "'" + v;
            if (v.IndexOfAny(new char[] { ',', ';', '"', '\n', '\r', sep.Length > 0 ? sep[0] : ',' }) < 0) return v;
            return "\"" + v.Replace("\"", "\"\"") + "\"";
        }

        sealed class LimitedStream : Stream
        {
            readonly Stream inner;
            readonly long max;
            long read;

            public LimitedStream(Stream inner, long max)
            {
                this.inner = inner;
                this.max = max;
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                int n = inner.Read(buffer, offset, count);
                read += n;
                if (read > max) throw new InvalidDataException("The data is larger than " + (max / 1024 / 1024).ToString(CultureInfo.InvariantCulture) + " MB, so it was not read.");
                return n;
            }

            public override bool CanRead { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return false; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long value) { throw new NotSupportedException(); }
            public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }

            protected override void Dispose(bool disposing)
            {
                if (disposing) inner.Dispose();
                base.Dispose(disposing);
            }
        }
    }
}
