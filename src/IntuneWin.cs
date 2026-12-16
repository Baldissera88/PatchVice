using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace PatchVice
{
    // Creates and opens .intunewin packages in the format of the Microsoft Win32 Content Prep Tool.
    public static class IntuneWin
    {
        public const string ToolVersion = "1.8.6.0";

        public static string Create(string sourceFolder, string setupFile, string outputFolder, Action<string> log)
        {
            string src = Path.GetFullPath(sourceFolder).TrimEnd('\\', '/');
            string setupPath = Path.Combine(src, setupFile);
            if (!File.Exists(setupPath)) throw new FileNotFoundException("The setup file must be inside the source folder.", setupPath);
            Directory.CreateDirectory(outputFolder);
            string outFile = Path.Combine(outputFolder, Path.GetFileNameWithoutExtension(setupFile) + ".intunewin");
            if (Path.GetFullPath(outFile).StartsWith(src + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Choose an output folder outside the source folder.");

            string work = Path.Combine(Path.GetTempPath(), "PatchVice", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                string zip = Path.Combine(work, "content.zip");
                log("Compressing " + src);
                using (FileStream zfs = new FileStream(zip, FileMode.CreateNew))
                using (ZipArchive za = new ZipArchive(zfs, ZipArchiveMode.Create))
                {
                    // Forward slashes in entry names, also on .NET Framework 4.5
                    foreach (string f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
                        za.CreateEntryFromFile(f, f.Substring(src.Length + 1).Replace('\\', '/'), CompressionLevel.Optimal);
                }
                long plainSize = new FileInfo(zip).Length;
                string digest;
                using (FileStream fs = File.OpenRead(zip))
                using (SHA256 sha = SHA256.Create())
                    digest = Convert.ToBase64String(sha.ComputeHash(fs));

                byte[] key = Random(32), macKey = Random(32), iv = Random(16);
                string enc = Path.Combine(work, "IntunePackage.intunewin");
                log("Encrypting");
                byte[] mac = Encrypt(zip, enc, key, macKey, iv);

                string xml = DetectionXml(Path.GetFileName(setupFile), plainSize, key, macKey, iv, mac, digest);

                if (File.Exists(outFile)) File.Delete(outFile);
                using (FileStream fs = new FileStream(outFile, FileMode.CreateNew))
                using (ZipArchive za = new ZipArchive(fs, ZipArchiveMode.Create))
                {
                    za.CreateEntryFromFile(enc, "IntuneWinPackage/Contents/IntunePackage.intunewin", CompressionLevel.NoCompression);
                    ZipArchiveEntry e = za.CreateEntry("IntuneWinPackage/Metadata/Detection.xml", CompressionLevel.Optimal);
                    using (Stream s = e.Open())
                    {
                        byte[] b = new UTF8Encoding(false).GetBytes(xml);
                        s.Write(b, 0, b.Length);
                    }
                }
                log("Created " + outFile);
                return outFile;
            }
            finally
            {
                try { Directory.Delete(work, true); } catch { }
            }
        }

        static byte[] Random(int n)
        {
            byte[] b = new byte[n];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            return b;
        }

        // Layout: HMAC-SHA256 (32 bytes), IV (16 bytes), AES-256-CBC ciphertext. The HMAC covers IV and ciphertext.
        static byte[] Encrypt(string plainFile, string outFile, byte[] key, byte[] macKey, byte[] iv)
        {
            using (FileStream output = new FileStream(outFile, FileMode.Create, FileAccess.ReadWrite))
            {
                output.Write(new byte[32], 0, 32);
                output.Write(iv, 0, iv.Length);
                using (Aes aes = Aes.Create())
                {
                    aes.Key = key;
                    aes.IV = iv;
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    using (FileStream input = File.OpenRead(plainFile))
                    using (ICryptoTransform t = aes.CreateEncryptor())
                    {
                        CryptoStream cs = new CryptoStream(new NonClosingStream(output), t, CryptoStreamMode.Write);
                        input.CopyTo(cs);
                        cs.FlushFinalBlock();
                        cs.Dispose();
                    }
                }
                output.Position = 32;
                byte[] mac;
                using (HMACSHA256 h = new HMACSHA256(macKey)) mac = h.ComputeHash(output);
                output.Position = 0;
                output.Write(mac, 0, mac.Length);
                return mac;
            }
        }

        static string DetectionXml(string setupFile, long size, byte[] key, byte[] macKey, byte[] iv, byte[] mac, string digest)
        {
            XmlWriterSettings ws = new XmlWriterSettings();
            ws.Indent = true;
            ws.Encoding = new UTF8Encoding(false);
            StringBuilder sb = new StringBuilder();
            using (XmlWriter x = XmlWriter.Create(sb, ws))
            {
                x.WriteStartElement("ApplicationInfo");
                x.WriteAttributeString("xmlns", "xsd", null, "http://www.w3.org/2001/XMLSchema");
                x.WriteAttributeString("xmlns", "xsi", null, "http://www.w3.org/2001/XMLSchema-instance");
                x.WriteAttributeString("ToolVersion", ToolVersion);
                x.WriteElementString("Name", setupFile);
                x.WriteElementString("UnencryptedContentSize", size.ToString());
                x.WriteElementString("FileName", "IntunePackage.intunewin");
                x.WriteElementString("SetupFile", setupFile);
                x.WriteStartElement("EncryptionInfo");
                x.WriteElementString("EncryptionKey", Convert.ToBase64String(key));
                x.WriteElementString("MacKey", Convert.ToBase64String(macKey));
                x.WriteElementString("InitializationVector", Convert.ToBase64String(iv));
                x.WriteElementString("Mac", Convert.ToBase64String(mac));
                x.WriteElementString("ProfileIdentifier", "ProfileVersion1");
                x.WriteElementString("FileDigest", digest);
                x.WriteElementString("FileDigestAlgorithm", "SHA256");
                x.WriteEndElement();
                x.WriteEndElement();
            }
            return sb.ToString().Replace("encoding=\"utf-16\"", "encoding=\"utf-8\"");
        }

        // Opens a .intunewin, checks the HMAC and the digest, and extracts the original files.
        public static void Extract(string intunewin, string outputFolder, Action<string> log)
        {
            using (ZipArchive za = ZipFile.OpenRead(intunewin))
            {
                ZipArchiveEntry meta = za.GetEntry("IntuneWinPackage/Metadata/Detection.xml");
                ZipArchiveEntry content = za.GetEntry("IntuneWinPackage/Contents/IntunePackage.intunewin");
                if (meta == null || content == null) throw new InvalidDataException("This is not an .intunewin package.");
                XmlDocument doc = new XmlDocument();
                doc.XmlResolver = null;
                XmlReaderSettings rs = new XmlReaderSettings();
                rs.DtdProcessing = DtdProcessing.Prohibit;
                rs.XmlResolver = null;
                using (Stream s = meta.Open())
                using (XmlReader xr = XmlReader.Create(s, rs))
                    doc.Load(xr);
                Func<string, byte[]> B = delegate (string n)
                {
                    XmlNode node = doc.SelectSingleNode("//EncryptionInfo/" + n);
                    if (node == null) throw new InvalidDataException("Detection.xml has no " + n + ".");
                    return Convert.FromBase64String(node.InnerText);
                };
                byte[] key = B("EncryptionKey"), macKey = B("MacKey"), iv = B("InitializationVector"), mac = B("Mac"), digest = B("FileDigest");

                string work = Path.Combine(Path.GetTempPath(), "PatchVice", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(work);
                try
                {
                    string enc = Path.Combine(work, "enc.bin");
                    content.ExtractToFile(enc);
                    string zip = Path.Combine(work, "content.zip");
                    using (FileStream fs = File.OpenRead(enc))
                    {
                        byte[] storedMac = new byte[32];
                        fs.Read(storedMac, 0, 32);
                        byte[] calc;
                        using (HMACSHA256 h = new HMACSHA256(macKey)) calc = h.ComputeHash(fs);
                        if (!Same(calc, storedMac) || !Same(calc, mac)) throw new InvalidDataException("The package is damaged: the HMAC does not match.");
                        fs.Position = 48;
                        using (Aes aes = Aes.Create())
                        {
                            aes.Key = key;
                            aes.IV = iv;
                            using (ICryptoTransform t = aes.CreateDecryptor())
                            using (CryptoStream cs = new CryptoStream(fs, t, CryptoStreamMode.Read))
                            using (FileStream o = File.Create(zip))
                                cs.CopyTo(o);
                        }
                    }
                    using (FileStream fs = File.OpenRead(zip))
                    using (SHA256 sha = SHA256.Create())
                        if (!Same(sha.ComputeHash(fs), digest)) throw new InvalidDataException("The package is damaged: the file digest does not match.");
                    Directory.CreateDirectory(outputFolder);
                    using (ZipArchive inner = ZipFile.OpenRead(zip))
                    {
                        string root = Path.GetFullPath(outputFolder);
                        if (!root.EndsWith(Path.DirectorySeparatorChar.ToString())) root += Path.DirectorySeparatorChar;
                        foreach (ZipArchiveEntry e in inner.Entries)
                        {
                            string dest = Path.GetFullPath(Path.Combine(root, e.FullName));
                            if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                            if (e.FullName.EndsWith("/") || e.FullName.EndsWith("\\")) { Directory.CreateDirectory(dest); continue; }
                            Directory.CreateDirectory(Path.GetDirectoryName(dest));
                            e.ExtractToFile(dest, true);
                        }
                        log("Extracted " + inner.Entries.Count + " file(s) to " + outputFolder);
                    }
                }
                finally
                {
                    try { Directory.Delete(work, true); } catch { }
                }
            }
        }

        static bool Same(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            int d = 0;
            for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i];
            return d == 0;
        }

        sealed class NonClosingStream : Stream
        {
            readonly Stream inner;
            public NonClosingStream(Stream s) { inner = s; }
            public override bool CanRead { get { return false; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return true; } }
            public override long Length { get { return inner.Length; } }
            public override long Position { get { return inner.Position; } set { inner.Position = value; } }
            public override void Flush() { inner.Flush(); }
            public override int Read(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long value) { throw new NotSupportedException(); }
            public override void Write(byte[] buffer, int offset, int count) { inner.Write(buffer, offset, count); }
            protected override void Dispose(bool disposing) { Flush(); }
        }
    }
}
