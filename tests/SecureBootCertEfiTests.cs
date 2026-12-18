namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Text;

    // The signature lists of the firmware (KEK, db) and the reader that puts them in the snapshot. The certificates are made here:
    // a minimal X.509 structure whose subject has the common name that Microsoft's certificate has. They are not signed by anyone.
    public static class SecureBootCertEfiTests
    {
        // ---------- a small DER writer ----------

        static byte[] Cat(params byte[][] parts)
        {
            List<byte> l = new List<byte>();
            foreach (byte[] p in parts) l.AddRange(p);
            return l.ToArray();
        }

        static byte[] Tlv(byte tag, byte[] body)
        {
            List<byte> l = new List<byte>();
            l.Add(tag);
            if (body.Length < 128) l.Add((byte)body.Length);
            else if (body.Length < 256) { l.Add(0x81); l.Add((byte)body.Length); }
            else { l.Add(0x82); l.Add((byte)(body.Length >> 8)); l.Add((byte)(body.Length & 255)); }
            l.AddRange(body);
            return l.ToArray();
        }

        static byte[] Seq(params byte[][] parts) { return Tlv(0x30, Cat(parts)); }
        static byte[] Set(params byte[][] parts) { return Tlv(0x31, Cat(parts)); }

        static byte[] Int(byte[] v)
        {
            if ((v[0] & 0x80) != 0) v = Cat(new byte[] { 0 }, v);
            return Tlv(0x02, v);
        }

        static byte[] Oid(params int[] arcs)
        {
            List<byte> l = new List<byte>();
            l.Add((byte)(arcs[0] * 40 + arcs[1]));
            for (int i = 2; i < arcs.Length; i++)
            {
                int a = arcs[i];
                List<byte> t = new List<byte>();
                t.Add((byte)(a & 0x7F));
                a >>= 7;
                while (a > 0) { t.Add((byte)(0x80 | (a & 0x7F))); a >>= 7; }
                t.Reverse();
                l.AddRange(t);
            }
            return Tlv(0x06, l.ToArray());
        }

        static byte[] Utf8(string s) { return Tlv(0x0C, Encoding.UTF8.GetBytes(s)); }

        static byte[] Rdn(int[] oid, byte[] value) { return Set(Seq(Oid(oid), value)); }

        static byte[] Name(string cn)
        {
            return Seq(
                Rdn(new int[] { 2, 5, 4, 6 }, Tlv(0x13, Encoding.ASCII.GetBytes("US"))),
                Rdn(new int[] { 2, 5, 4, 10 }, Utf8("Microsoft Corporation")),
                Rdn(new int[] { 2, 5, 4, 3 }, Utf8(cn)));
        }

        // A certificate with this common name. The key and the signature are filler bytes of the right shape.
        public static byte[] Cert(string cn, int serial)
        {
            byte[] sigAlg = Seq(Oid(1, 2, 840, 113549, 1, 1, 11), new byte[] { 0x05, 0x00 });
            byte[] n = new byte[128];
            for (int i = 0; i < n.Length; i++) n[i] = (byte)(0x80 | ((i * 37 + serial) & 0x7F));
            byte[] rsaKey = Seq(Int(n), Int(new byte[] { 1, 0, 1 }));
            byte[] spki = Seq(Seq(Oid(1, 2, 840, 113549, 1, 1, 1), new byte[] { 0x05, 0x00 }), Tlv(0x03, Cat(new byte[] { 0 }, rsaKey)));
            byte[] validity = Seq(Tlv(0x17, Encoding.ASCII.GetBytes("230101000000Z")), Tlv(0x17, Encoding.ASCII.GetBytes("430101000000Z")));
            byte[] tbs = Seq(
                Tlv(0xA0, Int(new byte[] { 2 })),
                Int(new byte[] { (byte)serial, 0x42, 0x17 }),
                sigAlg,
                Name("Microsoft Root"),
                validity,
                Name(cn),
                spki);
            byte[] sig = new byte[128];
            for (int i = 0; i < sig.Length; i++) sig[i] = (byte)(i * 7 + serial);
            return Seq(tbs, sigAlg, Tlv(0x03, Cat(new byte[] { 0 }, sig)));
        }

        static byte[] U32(uint v) { return BitConverter.GetBytes(v); }

        // EFI_SIGNATURE_LIST with one signature (owner guid + data).
        static byte[] SigList(Guid type, byte[] data, uint headerSize)
        {
            uint sigSize = (uint)(16 + data.Length);
            byte[] header = new byte[headerSize];
            uint listSize = 28 + headerSize + sigSize;
            return Cat(type.ToByteArray(), U32(listSize), U32(headerSize), U32(sigSize), header, Guid.NewGuid().ToByteArray(), data);
        }

        public static byte[] X509List(string cn, int serial) { return SigList(EfiSignatureList.X509, Cert(cn, serial), 0); }

        static readonly Guid Sha256 = new Guid("c1c41626-504c-4092-aca9-41f936934328");

        public static byte[] Kek2011And2023()
        {
            return Cat(X509List("Microsoft Corporation KEK CA 2011", 1), X509List(SecureBootCertRules.KekName2023, 2));
        }

        public static byte[] Kek2011()
        {
            return X509List("Microsoft Corporation KEK CA 2011", 1);
        }

        public static byte[] Db2011()
        {
            return Cat(X509List("Microsoft Windows Production PCA 2011", 3), X509List("Microsoft Corporation UEFI CA 2011", 4));
        }

        public static byte[] Db2011And2023()
        {
            return Cat(Db2011(), X509List(SecureBootCertRules.WindowsCaName2023, 5), X509List(SecureBootCertRules.UefiCaName2023, 6), X509List(SecureBootCertRules.OptionRomCaName2023, 7));
        }

        // ---------- tests ----------

        public static void TestTheMadeCertificateParsesWithTheName()
        {
            int skipped; bool bad;
            List<string> names = EfiSignatureList.CommonNames(X509List("Windows UEFI CA 2023", 9), out skipped, out bad);
            T.Equal(1, names.Count, "one certificate");
            T.Equal("Windows UEFI CA 2023", names[0], "the common name, not the organisation");
            T.Check(skipped == 0 && !bad, "nothing skipped");
        }

        public static void TestKekWithBothGenerations()
        {
            int skipped; bool bad;
            List<string> names = EfiSignatureList.CommonNames(Kek2011And2023(), out skipped, out bad);
            T.Equal(2, names.Count, "two certificates");
            T.Equal("Microsoft Corporation KEK CA 2011", names[0], "first");
            T.Equal(SecureBootCertRules.KekName2023, names[1], "second");
        }

        public static void TestDbWithFiveCertificatesAndAHashList()
        {
            byte[] hashes = Cat(SigList(Sha256, new byte[32], 0), SigList(Sha256, new byte[32], 0));
            byte[] db = Cat(Db2011And2023(), hashes);
            int skipped; bool bad;
            List<string> names = EfiSignatureList.CommonNames(db, out skipped, out bad);
            T.Equal(5, names.Count, "hash entries are not certificates");
            T.Check(names.Contains("Windows UEFI CA 2023") && names.Contains("Microsoft UEFI CA 2023") && names.Contains("Microsoft Option ROM UEFI CA 2023"), "the 2023 names");
            T.Check(names.Contains("Microsoft Windows Production PCA 2011"), "the 2011 names");
            T.Check(!bad && skipped == 0, "well formed");
        }

        public static void TestSeveralSignaturesInOneList()
        {
            // One list holds signatures of one size, so the two names have one length.
            byte[] c1 = Cert("Contoso Key One", 11), c2 = Cert("Contoso Key Two", 12);
            T.Equal(c1.Length, c2.Length, "same size");
            uint sigSize = (uint)(16 + c1.Length);
            byte[] list = Cat(EfiSignatureList.X509.ToByteArray(), U32(28 + 2 * sigSize), U32(0), U32(sigSize),
                Guid.NewGuid().ToByteArray(), c1, Guid.NewGuid().ToByteArray(), c2);
            int skipped; bool bad;
            List<string> names = EfiSignatureList.CommonNames(list, out skipped, out bad);
            T.Equal(2, names.Count, "two signatures in one list");
        }

        public static void TestListHeaderIsSkipped()
        {
            int skipped; bool bad;
            List<string> names = EfiSignatureList.CommonNames(SigList(EfiSignatureList.X509, Cert("Windows UEFI CA 2023", 8), 12), out skipped, out bad);
            T.Equal(1, names.Count, "a signature header of 12 bytes");
            T.Equal("Windows UEFI CA 2023", names[0], "name");
        }

        public static void TestTruncatedAndBrokenData()
        {
            byte[] good = X509List("Windows UEFI CA 2023", 8);
            byte[] cut = new byte[good.Length - 20];
            Array.Copy(good, cut, cut.Length);
            int skipped; bool bad;
            List<string> names = EfiSignatureList.CommonNames(Cat(Kek2011(), cut), out skipped, out bad);
            T.Check(bad, "truncated is reported");
            T.Equal(1, names.Count, "what was read before is kept");
            names = EfiSignatureList.CommonNames(new byte[10], out skipped, out bad);
            T.Check(bad && names.Count == 0, "less than a header");
            names = EfiSignatureList.CommonNames(null, out skipped, out bad);
            T.Check(!bad && names.Count == 0, "null is empty");
            names = EfiSignatureList.CommonNames(new byte[0], out skipped, out bad);
            T.Check(!bad && names.Count == 0, "empty is empty");
            // A list size smaller than the header.
            byte[] small = Cat(EfiSignatureList.X509.ToByteArray(), U32(10), U32(0), U32(100));
            names = EfiSignatureList.CommonNames(small, out skipped, out bad);
            T.Check(bad && names.Count == 0, "list size too small");
            // A list size larger than the data.
            byte[] big = Cat(EfiSignatureList.X509.ToByteArray(), U32(100000), U32(0), U32(100), new byte[100]);
            names = EfiSignatureList.CommonNames(big, out skipped, out bad);
            T.Check(bad && names.Count == 0, "list size beyond the data");
            // Header size beyond the list.
            byte[] hdr = Cat(EfiSignatureList.X509.ToByteArray(), U32(60), U32(5000), U32(32), new byte[32]);
            names = EfiSignatureList.CommonNames(hdr, out skipped, out bad);
            T.Check(bad && names.Count == 0, "header size beyond the list");
        }

        public static void TestACertificateThatIsNotOneIsSkipped()
        {
            byte[] junk = SigList(EfiSignatureList.X509, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 }, 0);
            int skipped; bool bad;
            List<string> names = EfiSignatureList.CommonNames(Cat(junk, X509List("Windows UEFI CA 2023", 8)), out skipped, out bad);
            T.Equal(1, names.Count, "the good one is read");
            T.Equal(1, skipped, "the junk one is counted");
            T.Check(!bad, "the list itself is fine");
        }

        public static void TestCommonNameParsing()
        {
            T.Equal("Windows UEFI CA 2023", EfiSignatureList.CommonName("CN=Windows UEFI CA 2023, O=Microsoft Corporation, C=US"), "plain");
            T.Equal("Windows UEFI CA 2023", EfiSignatureList.CommonName("C=US, O=Microsoft Corporation, CN=Windows UEFI CA 2023"), "last");
            T.Equal("Contoso, Ltd", EfiSignatureList.CommonName("O=x, CN=\"Contoso, Ltd\", C=US"), "quoted comma");
            T.Equal("Contoso, Ltd", EfiSignatureList.CommonName("CN=Contoso\\, Ltd, C=US"), "escaped comma");
            T.Equal("A \"B\"", EfiSignatureList.CommonName("CN=\"A \"\"B\"\"\""), "quote inside quotes");
            T.Check(EfiSignatureList.CommonName("O=Microsoft Corporation, C=US") == null, "no CN");
            T.Check(EfiSignatureList.CommonName("") == null && EfiSignatureList.CommonName(null) == null, "empty");
            T.Check(EfiSignatureList.CommonName("garbage") == null, "no equals sign");
        }

        // ---------- the reader with variables ----------

        static SecureBootCertResult WithVars(string fixture, byte[] kek, byte[] db, bool admin)
        {
            SbcFakeSource src = SbcFakeSource.FromFixture(fixture);
            src.Kek = kek; src.Db = db; src.Admin = admin;
            return SecureBootCertService.Check(src, true, null);
        }

        public static void TestVariablesFillTheSnapshot()
        {
            SecureBootCertResult r = WithVars("stuck-4004.txt", Kek2011(), Db2011And2023(), true);
            T.Check(r.Snapshot.VariablesRead, "read");
            T.Equal(1, r.Snapshot.KekNames.Count, "one KEK");
            T.Equal(5, r.Snapshot.DbNames.Count, "five in db");
            T.Equal(SecureBootCertStatus.NeedsBios, r.State.Status, "the KEK lacks 2023: still needs the BIOS");
            T.Equal(SecureBootStepState.Done, r.State.Steps.Db, "DB done");
            T.Equal(SecureBootStepState.Failed, r.State.Steps.Kek, "KEK failed");
        }

        public static void TestAKekWith2023MeansNotStuck()
        {
            SecureBootCertResult r = WithVars("stuck-4004.txt", Kek2011And2023(), Db2011And2023(), true);
            T.Check(r.State.Status != SecureBootCertStatus.NeedsBios, "the KEK has the 2023 certificate, so the BIOS is not what waits: " + r.State.Status);
            T.Equal(SecureBootStepState.Done, r.State.Steps.Kek, "KEK done");
        }

        public static void TestNotStartedWithVariables()
        {
            SecureBootCertResult r = WithVars("not-started.txt", Kek2011(), Db2011(), true);
            T.Equal(SecureBootCertStatus.NotStarted, r.State.Status, "not started");
            T.Equal(SecureBootStepState.Pending, r.State.Steps.Kek, "KEK pending");
            T.Equal(SecureBootStepState.Pending, r.State.Steps.Db, "DB pending");
            r = WithVars("old-windows.txt", Kek2011(), Db2011(), true);
            T.Equal(SecureBootCertStatus.NotStarted, r.State.Status, "a Windows without keys, but the firmware shows 2011 only: not started");
            r = WithVars("not-started.txt", Kek2011(), Db2011And2023(), true);
            T.Equal(SecureBootStepState.Done, r.State.Steps.Db, "DB has the Windows UEFI CA 2023 in the firmware");
        }

        public static void TestNoAdministratorNoVariables()
        {
            SecureBootCertResult r = WithVars("stuck-4004.txt", Kek2011(), Db2011(), false);
            T.Check(!r.Snapshot.VariablesRead, "not read");
            T.Check(r.Snapshot.Warnings.Count == 1 && r.Snapshot.Warnings[0].Contains("administrator"), "said why: " + string.Join("|", r.Snapshot.Warnings.ToArray()));
            T.Equal(SecureBootCertStatus.NeedsBios, r.State.Status, "the status does not need them");
        }

        public static void TestVariablesAreNotReadWhenThereIsNoSecureBoot()
        {
            SbcFakeSource src = SbcFakeSource.FromFixture("secureboot-off.txt");
            src.Kek = Kek2011(); src.Db = Db2011();
            T.Check(!SecureBootCertService.Check(src, true, null).Snapshot.VariablesRead, "Secure Boot off");
            src = SbcFakeSource.FromFixture("legacy-bios.txt");
            src.Kek = Kek2011(); src.Db = Db2011();
            T.Check(!SecureBootCertService.Check(src, true, null).Snapshot.VariablesRead, "legacy");
            src = SbcFakeSource.FromFixture("not-started.txt");
            src.Kek = Kek2011(); src.Db = Db2011();
            T.Check(!SecureBootCertService.Check(src, false, null).Snapshot.VariablesRead, "not asked for");
        }

        public static void TestBrokenVariableDataIsAWarningNotACrash()
        {
            SecureBootCertResult r = WithVars("stuck-4004.txt", new byte[] { 1, 2, 3 }, Db2011(), true);
            T.Check(r.Snapshot.VariablesRead, "read");
            T.Check(r.Snapshot.Warnings.Count > 0, "a warning");
            T.Equal(SecureBootCertStatus.NeedsBios, r.State.Status, "still a status");
        }

        public static void TestVariableOnlyOneUnreadable()
        {
            SbcFakeSource src = SbcFakeSource.FromFixture("stuck-4004.txt");
            src.Kek = Kek2011(); src.Db = null;
            SecureBootCertResult r = SecureBootCertService.Check(src, true, null);
            T.Check(!r.Snapshot.VariablesRead && r.Snapshot.Warnings.Count == 1, "one missing: none used");
        }

        public static void TestNothingIsEverWritten()
        {
            // The source has no way to write; the writer is a separate interface that Start only calls for NotStarted PCs.
            T.Check(typeof(ISecureBootCertSource).GetMethod("SetAvailableUpdates") == null && typeof(ISecureBootCertSource).GetMethod("WriteVariable") == null, "the reader interface has no write");
            T.Check(typeof(ISecureBootCertSource).GetMethod("FirmwareVariable") != null, "it reads variables");
            // No member of the Windows source writes a firmware variable.
            foreach (System.Reflection.MethodInfo m in typeof(WindowsSecureBootSource).GetMethods())
                T.Check(m.Name.IndexOf("Set", StringComparison.Ordinal) != 0, "no setter on the source: " + m.Name);
        }
    }
}
