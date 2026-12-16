namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.IO.Compression;
    using System.Text;

    // Reading Detection.xml and the encrypted content of a .intunewin. The package is made by IntuneWin.Create.
    public static class IntuneWinFileTests
    {
        public static void Run()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pv-iwf-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                Made(dir);
                Handmade(dir);
                Broken(dir);
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        static void Made(string dir)
        {
            string src = Path.Combine(dir, "src");
            Directory.CreateDirectory(src);
            byte[] setup = new byte[300000];
            new Random(7).NextBytes(setup);
            File.WriteAllBytes(Path.Combine(src, "ExampleNotesSetup.exe"), setup);
            File.WriteAllText(Path.Combine(src, "readme.txt"), "Example Notes");
            string pkg = IntuneWin.Create(src, "ExampleNotesSetup.exe", Path.Combine(dir, "out"), delegate (string s) { });

            IntuneWinInfo info = IntuneWinFile.Read(pkg);
            T.Equal(pkg, info.PackagePath, "package path");
            T.Equal("ExampleNotesSetup.exe", info.SetupFile, "setup file");
            T.Equal("ExampleNotesSetup.exe", info.Name, "name");
            T.Equal("IntunePackage.intunewin", info.FileName, "file name");
            T.Equal("ProfileVersion1", info.ProfileIdentifier, "profile");
            T.Equal("SHA256", info.FileDigestAlgorithm, "digest algorithm");
            T.Equal(IntuneWin.ToolVersion, info.ToolVersion, "tool version");
            T.Check(!info.HasMsiInfo, "an EXE package has no MSI info");
            T.Check(Convert.FromBase64String(info.EncryptionKey).Length == 32 && Convert.FromBase64String(info.MacKey).Length == 32 &&
                Convert.FromBase64String(info.InitializationVector).Length == 16 && Convert.FromBase64String(info.Mac).Length == 32 &&
                Convert.FromBase64String(info.FileDigest).Length == 32, "key, MAC key, IV, MAC and digest have the lengths Intune wants");
            T.Check(info.UnencryptedContentSize > 250000, "the unencrypted size is the size of the zipped folder: " + info.UnencryptedContentSize);

            // 32 bytes MAC, 16 bytes IV, then AES-CBC with PKCS7 padding.
            long expected = 48 + (info.UnencryptedContentSize / 16 + 1) * 16;
            T.Equal(expected, info.EncryptedSize, "the encrypted size is 48 + padded size");

            long length;
            byte[] all;
            using (Stream s = IntuneWinFile.OpenContent(pkg, out length))
            using (MemoryStream ms = new MemoryStream())
            {
                s.CopyTo(ms);
                all = ms.ToArray();
            }
            T.Equal(info.EncryptedSize, length, "OpenContent reports the length");
            T.Equal(info.EncryptedSize, (long)all.Length, "the stream gives exactly that many bytes");
            byte[] mac = new byte[32];
            Array.Copy(all, 0, mac, 0, 32);
            T.Equal(info.Mac, Convert.ToBase64String(mac), "the first 32 bytes of the content are the MAC of Detection.xml");
            byte[] iv = new byte[16];
            Array.Copy(all, 32, iv, 0, 16);
            T.Equal(info.InitializationVector, Convert.ToBase64String(iv), "then comes the IV of Detection.xml");

            // The values in Detection.xml are the ones that decrypt the content: Extract checks the MAC and the digest with them.
            string outDir = Path.Combine(dir, "extracted");
            IntuneWin.Extract(pkg, outDir, delegate (string s) { });
            T.Check(File.Exists(Path.Combine(outDir, "ExampleNotesSetup.exe")) && File.Exists(Path.Combine(outDir, "readme.txt")), "the package can be extracted with what Detection.xml says");

            // The file can be deleted after the stream is closed (the package is not kept open).
            File.Copy(pkg, pkg + ".copy");
            using (Stream s2 = IntuneWinFile.OpenContent(pkg + ".copy", out length)) { s2.ReadByte(); }
            File.Delete(pkg + ".copy");
            T.Check(!File.Exists(pkg + ".copy"), "closing the stream closes the package");
        }

        static string MakeXml(string msi)
        {
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<ApplicationInfo xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" ToolVersion=\"1.8.4.0\">" +
                "<Name>Example Notes</Name><UnencryptedContentSize>48213504</UnencryptedContentSize><FileName>IntunePackage.intunewin</FileName><SetupFile>ExampleNotes.msi</SetupFile>" +
                "<EncryptionInfo><EncryptionKey>" + B64(32, 1) + "</EncryptionKey><MacKey>" + B64(32, 2) + "</MacKey><InitializationVector>" + B64(16, 3) + "</InitializationVector>" +
                "<Mac>" + B64(32, 4) + "</Mac><ProfileIdentifier>ProfileVersion1</ProfileIdentifier><FileDigest>" + B64(32, 5) + "</FileDigest><FileDigestAlgorithm>SHA256</FileDigestAlgorithm></EncryptionInfo>" +
                msi + "</ApplicationInfo>";
        }

        static string B64(int n, byte fill)
        {
            byte[] b = new byte[n];
            for (int i = 0; i < n; i++) b[i] = (byte)(fill + i);
            return Convert.ToBase64String(b);
        }

        static string MakePackage(string path, string xml, int contentBytes, string xmlEntry, string contentEntry)
        {
            using (FileStream fs = new FileStream(path, FileMode.Create))
            using (ZipArchive za = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                if (contentEntry != null)
                {
                    ZipArchiveEntry c = za.CreateEntry(contentEntry, CompressionLevel.NoCompression);
                    using (Stream s = c.Open()) s.Write(new byte[contentBytes], 0, contentBytes);
                }
                if (xmlEntry != null)
                {
                    ZipArchiveEntry m = za.CreateEntry(xmlEntry);
                    using (Stream s = m.Open())
                    {
                        byte[] b = new UTF8Encoding(false).GetBytes(xml);
                        s.Write(b, 0, b.Length);
                    }
                }
            }
            return path;
        }

        static void Handmade(string dir)
        {
            string msi = "<MsiInfo><MsiProductCode>{6F1C2C3E-2D2B-4C7A-9C55-0A1B2C3D4E5F}</MsiProductCode><MsiProductVersion>4.2.0</MsiProductVersion>" +
                "<MsiPackageCode>{11111111-2222-4333-8444-555555555555}</MsiPackageCode><MsiUpgradeCode>{0B7E2B4A-7C1D-4F0E-8A63-1D2E3F4A5B6C}</MsiUpgradeCode>" +
                "<MsiExecutionContext>System</MsiExecutionContext><MsiRequiresLogon>false</MsiRequiresLogon><MsiRequiresReboot>true</MsiRequiresReboot>" +
                "<MsiIsMachineInstall>true</MsiIsMachineInstall><MsiIsUserInstall>false</MsiIsUserInstall><MsiPublisher>Example Software</MsiPublisher></MsiInfo>";
            string p = MakePackage(Path.Combine(dir, "msi.intunewin"), MakeXml(msi), 1000, "IntuneWinPackage/Metadata/Detection.xml", "IntuneWinPackage/Contents/IntunePackage.intunewin");
            IntuneWinInfo i = IntuneWinFile.Read(p);
            T.Check(i.HasMsiInfo && i.MsiProductCode == "{6F1C2C3E-2D2B-4C7A-9C55-0A1B2C3D4E5F}" && i.MsiProductVersion == "4.2.0" && i.MsiUpgradeCode == "{0B7E2B4A-7C1D-4F0E-8A63-1D2E3F4A5B6C}", "MSI codes and version");
            T.Check(i.MsiExecutionContext == "System" && i.MsiRequiresReboot && i.MsiIsMachineInstall && !i.MsiIsUserInstall && i.MsiPublisher == "Example Software", "MSI context, reboot and publisher");
            T.Equal(1000L, i.EncryptedSize, "encrypted size is the entry length");
            T.Equal(48213504L, i.UnencryptedContentSize, "unencrypted size");
            T.Equal("ExampleNotes.msi", i.SetupFile, "setup file");
            T.Equal(B64(32, 1), i.EncryptionKey, "the key stays Base64, as it is");

            // Paths with backslashes and other case are found.
            string p2 = MakePackage(Path.Combine(dir, "case.intunewin"), MakeXml(""), 10, "intunewinpackage/metadata/detection.xml", "IntuneWinPackage/Contents/IntunePackage.intunewin");
            T.Equal(10L, IntuneWinFile.Read(p2).EncryptedSize, "entry names are matched without regard to case");
        }

        static void ExpectInvalid(string path, string what)
        {
            try
            {
                IntuneWinFile.Read(path);
                T.Check(false, what + ": must be refused");
            }
            catch (InvalidDataException) { T.Check(true, what); }
            catch (Exception ex) { T.Check(false, what + ": wrong exception " + ex.GetType().Name); }
        }

        static void Broken(string dir)
        {
            string notZip = Path.Combine(dir, "plain.intunewin");
            File.WriteAllText(notZip, "this is not a zip file");
            ExpectInvalid(notZip, "not a zip file");
            ExpectInvalid(MakePackage(Path.Combine(dir, "nometa.intunewin"), null, 10, null, "IntuneWinPackage/Contents/IntunePackage.intunewin"), "no Detection.xml");
            ExpectInvalid(MakePackage(Path.Combine(dir, "nocontent.intunewin"), MakeXml(""), 0, "IntuneWinPackage/Metadata/Detection.xml", null), "no content");
            ExpectInvalid(MakePackage(Path.Combine(dir, "badxml.intunewin"), "<ApplicationInfo><Name>", 10, "IntuneWinPackage/Metadata/Detection.xml", "IntuneWinPackage/Contents/IntunePackage.intunewin"), "XML that is cut off");
            ExpectInvalid(MakePackage(Path.Combine(dir, "other.intunewin"), "<Other/>", 10, "IntuneWinPackage/Metadata/Detection.xml", "IntuneWinPackage/Contents/IntunePackage.intunewin"), "another root element");
            ExpectInvalid(MakePackage(Path.Combine(dir, "dtd.intunewin"), "<!DOCTYPE x [<!ENTITY e SYSTEM \"file:///etc/passwd\">]><ApplicationInfo><Name>&e;</Name></ApplicationInfo>", 10, "IntuneWinPackage/Metadata/Detection.xml", "IntuneWinPackage/Contents/IntunePackage.intunewin"), "a DTD is not processed");
            ExpectInvalid(MakePackage(Path.Combine(dir, "b64.intunewin"), MakeXml("").Replace(B64(32, 1), "not base64 !!"), 10, "IntuneWinPackage/Metadata/Detection.xml", "IntuneWinPackage/Contents/IntunePackage.intunewin"), "a key that is not Base64");
            ExpectInvalid(MakePackage(Path.Combine(dir, "size.intunewin"), MakeXml("").Replace("48213504", "many"), 10, "IntuneWinPackage/Metadata/Detection.xml", "IntuneWinPackage/Contents/IntunePackage.intunewin"), "a size that is not a number");
            ExpectInvalid(MakePackage(Path.Combine(dir, "setup.intunewin"), MakeXml("").Replace("<SetupFile>ExampleNotes.msi</SetupFile>", ""), 10, "IntuneWinPackage/Metadata/Detection.xml", "IntuneWinPackage/Contents/IntunePackage.intunewin"), "no setup file");
            bool threw = false;
            try { IntuneWinFile.Read(Path.Combine(dir, "missing.intunewin")); } catch (FileNotFoundException) { threw = true; }
            T.Check(threw, "a missing file");
            threw = false;
            try { long l; IntuneWinFile.OpenContent(Path.Combine(dir, "nocontent.intunewin"), out l); } catch (InvalidDataException) { threw = true; }
            T.Check(threw, "OpenContent of a package without content");
        }
    }
}
