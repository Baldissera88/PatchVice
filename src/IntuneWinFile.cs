namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.IO.Compression;
    using System.Xml;

    // What Detection.xml of a .intunewin says: the file, its sizes, the encryption data that Intune needs to commit the
    // upload, and the MSI facts when the setup file is an MSI. The encryption values stay Base64, as they are in the file.
    public sealed class IntuneWinInfo
    {
        public string PackagePath;
        public string Name, SetupFile, FileName;
        public long UnencryptedContentSize;
        // The length of IntuneWinPackage/Contents/IntunePackage.intunewin inside the package.
        public long EncryptedSize;
        public string EncryptionKey, MacKey, InitializationVector, Mac, ProfileIdentifier, FileDigest, FileDigestAlgorithm;
        public string ToolVersion;

        public bool HasMsiInfo;
        public string MsiProductCode, MsiProductVersion, MsiPackageCode, MsiUpgradeCode, MsiPublisher;
        // System, User or Any
        public string MsiExecutionContext;
        public bool MsiRequiresReboot, MsiIsMachineInstall, MsiIsUserInstall;
    }

    // Reads a .intunewin without unpacking it.
    public static class IntuneWinFile
    {
        public const string MetadataEntry = "IntuneWinPackage/Metadata/Detection.xml";
        public const string ContentEntry = "IntuneWinPackage/Contents/IntunePackage.intunewin";
        // Detection.xml is small. A bigger one is not a .intunewin.
        const long MaxMetadata = 1024 * 1024;

        public static IntuneWinInfo Read(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) throw new FileNotFoundException("The .intunewin file was not found.", path);
            using (ZipArchive za = Open(path))
            {
                ZipArchiveEntry meta = Find(za, MetadataEntry);
                ZipArchiveEntry content = Find(za, ContentEntry);
                if (meta == null || content == null) throw new InvalidDataException("This is not an .intunewin package: Detection.xml or the encrypted content is missing.");
                if (meta.Length > MaxMetadata) throw new InvalidDataException("This is not an .intunewin package: Detection.xml is too large.");
                XmlDocument doc = new XmlDocument();
                XmlReaderSettings rs = new XmlReaderSettings();
                rs.DtdProcessing = DtdProcessing.Prohibit;
                rs.XmlResolver = null;
                try
                {
                    using (Stream s = meta.Open())
                    using (XmlReader xr = XmlReader.Create(s, rs))
                        doc.Load(xr);
                }
                catch (XmlException ex)
                {
                    throw new InvalidDataException("Detection.xml in the package cannot be read: " + ex.Message);
                }
                IntuneWinInfo info = new IntuneWinInfo();
                info.PackagePath = path;
                info.EncryptedSize = content.Length;
                XmlElement root = doc.DocumentElement;
                if (root == null || root.Name != "ApplicationInfo") throw new InvalidDataException("Detection.xml in the package is not an ApplicationInfo file.");
                info.ToolVersion = root.GetAttribute("ToolVersion");
                info.Name = Text(doc, "/ApplicationInfo/Name");
                info.FileName = Text(doc, "/ApplicationInfo/FileName");
                info.SetupFile = Required(doc, "/ApplicationInfo/SetupFile", "SetupFile");
                info.UnencryptedContentSize = Number(Required(doc, "/ApplicationInfo/UnencryptedContentSize", "UnencryptedContentSize"));
                info.EncryptionKey = Base64(doc, "EncryptionKey");
                info.MacKey = Base64(doc, "MacKey");
                info.InitializationVector = Base64(doc, "InitializationVector");
                info.Mac = Base64(doc, "Mac");
                info.FileDigest = Base64(doc, "FileDigest");
                info.ProfileIdentifier = Required(doc, "/ApplicationInfo/EncryptionInfo/ProfileIdentifier", "ProfileIdentifier");
                info.FileDigestAlgorithm = Required(doc, "/ApplicationInfo/EncryptionInfo/FileDigestAlgorithm", "FileDigestAlgorithm");
                if (string.IsNullOrEmpty(info.Name)) info.Name = info.SetupFile;
                if (string.IsNullOrEmpty(info.FileName)) info.FileName = "IntunePackage.intunewin";

                XmlNode msi = doc.SelectSingleNode("/ApplicationInfo/MsiInfo");
                if (msi != null)
                {
                    info.HasMsiInfo = true;
                    info.MsiProductCode = Text(doc, "/ApplicationInfo/MsiInfo/MsiProductCode");
                    info.MsiProductVersion = Text(doc, "/ApplicationInfo/MsiInfo/MsiProductVersion");
                    info.MsiPackageCode = Text(doc, "/ApplicationInfo/MsiInfo/MsiPackageCode");
                    info.MsiUpgradeCode = Text(doc, "/ApplicationInfo/MsiInfo/MsiUpgradeCode");
                    info.MsiPublisher = Text(doc, "/ApplicationInfo/MsiInfo/MsiPublisher");
                    info.MsiExecutionContext = Text(doc, "/ApplicationInfo/MsiInfo/MsiExecutionContext");
                    info.MsiRequiresReboot = Flag(doc, "MsiRequiresReboot");
                    info.MsiIsMachineInstall = Flag(doc, "MsiIsMachineInstall");
                    info.MsiIsUserInstall = Flag(doc, "MsiIsUserInstall");
                }
                return info;
            }
        }

        // A read stream on the encrypted content inside the package, without a temporary copy. Disposing the stream
        // closes the package. length is the size of the content.
        public static Stream OpenContent(string path, out long length)
        {
            ZipArchive za = Open(path);
            try
            {
                ZipArchiveEntry content = Find(za, ContentEntry);
                if (content == null) throw new InvalidDataException("This is not an .intunewin package: the encrypted content is missing.");
                length = content.Length;
                return new ContentStream(content.Open(), za);
            }
            catch (Exception)
            {
                za.Dispose();
                throw;
            }
        }

        static ZipArchive Open(string path)
        {
            try { return ZipFile.OpenRead(path); }
            catch (InvalidDataException) { throw new InvalidDataException("This file is not an .intunewin package (it is not a zip file)."); }
        }

        static ZipArchiveEntry Find(ZipArchive za, string name)
        {
            foreach (ZipArchiveEntry e in za.Entries)
                if (string.Equals(e.FullName.Replace('\\', '/'), name, StringComparison.OrdinalIgnoreCase)) return e;
            return null;
        }

        static string Text(XmlDocument doc, string xpath)
        {
            XmlNode n = doc.SelectSingleNode(xpath);
            if (n == null) return null;
            string t = n.InnerText.Trim();
            return t.Length == 0 ? null : t;
        }

        static string Required(XmlDocument doc, string xpath, string what)
        {
            string t = Text(doc, xpath);
            if (t == null) throw new InvalidDataException("Detection.xml has no " + what + ".");
            return t;
        }

        // The Base64 text as it is in the file, after a check that it is Base64.
        static string Base64(XmlDocument doc, string name)
        {
            string t = Required(doc, "/ApplicationInfo/EncryptionInfo/" + name, name);
            try { Convert.FromBase64String(t); }
            catch (FormatException) { throw new InvalidDataException("Detection.xml has a " + name + " that is not Base64."); }
            return t;
        }

        static long Number(string t)
        {
            long n;
            if (!long.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out n)) throw new InvalidDataException("Detection.xml has a size that is not a number.");
            return n;
        }

        static bool Flag(XmlDocument doc, string name)
        {
            return string.Equals(Text(doc, "/ApplicationInfo/MsiInfo/" + name), "true", StringComparison.OrdinalIgnoreCase);
        }

        // The stream of the entry, and the package it belongs to.
        sealed class ContentStream : Stream
        {
            readonly Stream inner;
            readonly ZipArchive owner;

            public ContentStream(Stream inner, ZipArchive owner)
            {
                this.inner = inner;
                this.owner = owner;
            }

            public override bool CanRead { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return false; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count) { return inner.Read(buffer, offset, count); }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long value) { throw new NotSupportedException(); }
            public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    inner.Dispose();
                    owner.Dispose();
                }
                base.Dispose(disposing);
            }
        }
    }
}
