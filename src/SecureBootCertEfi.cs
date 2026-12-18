namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Security.Cryptography.X509Certificates;
    using System.Text;

    // The firmware variables KEK and db are lists of EFI_SIGNATURE_LIST. Only the X509 entries are read, and only for the common name of
    // the certificate. Reading only: PatchVice never writes a firmware variable.
    public static class EfiSignatureList
    {
        // EFI_CERT_X509_GUID
        public static readonly Guid X509 = new Guid("a5c059a1-94e4-4aa7-87b5-ab155c2bf072");
        public const int MaxLists = 1000;
        public const int MaxNames = 200;
        const int HeaderSize = 28;

        // The DER certificates of every X509 entry. malformed: the data ended early or a size did not fit (what was read so far is kept).
        public static List<byte[]> Certificates(byte[] data, out bool malformed)
        {
            malformed = false;
            List<byte[]> certs = new List<byte[]>();
            if (data == null) return certs;
            long offset = 0;
            int lists = 0;
            while (offset < data.Length)
            {
                if (++lists > MaxLists) { malformed = true; break; }
                if (data.Length - offset < HeaderSize) { malformed = true; break; }
                int o = (int)offset;
                byte[] g = new byte[16];
                Array.Copy(data, o, g, 0, 16);
                Guid type = new Guid(g);
                uint listSize = BitConverter.ToUInt32(data, o + 16);
                uint headerSize = BitConverter.ToUInt32(data, o + 20);
                uint sigSize = BitConverter.ToUInt32(data, o + 24);
                if (listSize < HeaderSize || listSize > data.Length - offset) { malformed = true; break; }
                long sigArea = (long)listSize - HeaderSize - headerSize;
                if (headerSize > listSize || sigArea < 0) { malformed = true; break; }
                if (type == X509 && sigSize > 16 && sigSize <= listSize)
                {
                    long start = offset + HeaderSize + headerSize;
                    long count = sigArea / sigSize;
                    for (long i = 0; i < count && certs.Count < MaxNames; i++)
                    {
                        long at = start + i * sigSize + 16;
                        int len = (int)sigSize - 16;
                        byte[] der = new byte[len];
                        Array.Copy(data, (int)at, der, 0, len);
                        certs.Add(der);
                    }
                }
                offset += listSize;
            }
            return certs;
        }

        // The common names of the certificates in a variable. skipped: entries that are not a readable certificate.
        public static List<string> CommonNames(byte[] data, out int skipped, out bool malformed)
        {
            skipped = 0;
            List<string> names = new List<string>();
            foreach (byte[] der in Certificates(data, out malformed))
            {
                string cn = null;
                try
                {
                    X509Certificate2 c = new X509Certificate2(der);
                    cn = CommonName(c.Subject);
                    c.Reset();
                }
                catch (Exception) { cn = null; }
                if (string.IsNullOrEmpty(cn)) skipped++;
                else names.Add(cn);
            }
            return names;
        }

        // "CN=Microsoft Corporation KEK 2K CA 2023, O=Microsoft Corporation, C=US" -> "Microsoft Corporation KEK 2K CA 2023".
        public static string CommonName(string subject)
        {
            if (string.IsNullOrEmpty(subject)) return null;
            int i = 0;
            while (i < subject.Length)
            {
                while (i < subject.Length && (subject[i] == ' ' || subject[i] == ',' || subject[i] == ';')) i++;
                int eq = subject.IndexOf('=', i);
                if (eq < 0) return null;
                string key = subject.Substring(i, eq - i).Trim();
                int p = eq + 1;
                StringBuilder v = new StringBuilder();
                bool quoted = p < subject.Length && subject[p] == '"';
                if (quoted)
                {
                    p++;
                    while (p < subject.Length)
                    {
                        if (subject[p] == '"')
                        {
                            if (p + 1 < subject.Length && subject[p + 1] == '"') { v.Append('"'); p += 2; continue; }
                            p++;
                            break;
                        }
                        v.Append(subject[p++]);
                    }
                    while (p < subject.Length && subject[p] != ',' && subject[p] != ';') p++;
                }
                else
                {
                    while (p < subject.Length && subject[p] != ',' && subject[p] != ';')
                    {
                        if (subject[p] == '\\' && p + 1 < subject.Length) p++;
                        v.Append(subject[p++]);
                    }
                }
                if (string.Equals(key, "CN", StringComparison.OrdinalIgnoreCase)) return v.ToString().Trim();
                i = p;
            }
            return null;
        }
    }
}
