namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Net;
    using System.Text;
    using System.Threading;

    // Azure Blob Storage block upload with the SAS address Intune gives. The sign-in token never goes to this host:
    // the address carries its own signature, and only https addresses in *.blob.core.windows.net are used.
    public sealed class HttpBlobTransport : IBlobTransport
    {
        // A block of 6 MiB on a slow line needs time.
        const int TimeoutMs = 5 * 60 * 1000;

        // The address for one block: the SAS address with comp=block and the block id.
        public static string BlockUrl(string sasUri, string blockId)
        {
            return sasUri + (sasUri.IndexOf('?') < 0 ? "?" : "&") + "comp=block&blockid=" + Uri.EscapeDataString(blockId);
        }

        public static string BlockListUrl(string sasUri)
        {
            return sasUri + (sasUri.IndexOf('?') < 0 ? "?" : "&") + "comp=blocklist";
        }

        // The body of Put Block List: every block, in order, as Latest.
        public static string BlockListXml(IList<string> blockIds)
        {
            StringBuilder b = new StringBuilder("<?xml version=\"1.0\" encoding=\"utf-8\"?><BlockList>");
            foreach (string id in blockIds) b.Append("<Latest>").Append(id).Append("</Latest>");
            return b.Append("</BlockList>").ToString();
        }

        // Block id i: Base64 of the ASCII text of i with four digits ("0000" gives "MDAwMA==").
        public static string BlockId(int index)
        {
            return Convert.ToBase64String(Encoding.ASCII.GetBytes(index.ToString("D4", CultureInfo.InvariantCulture)));
        }

        public int PutBlock(string sasUri, string blockId, byte[] buffer, int count, CancellationToken cancel)
        {
            if (!NetSafety.IsBlobUrl(sasUri)) throw new GraphException("The upload address Intune gave is not an Azure storage address. PatchVice does not send the file there.");
            HttpWebRequest req = Prepare(BlockUrl(sasUri, blockId), "PUT");
            req.Headers["x-ms-blob-type"] = "BlockBlob";
            byte[] body = new byte[count];
            Buffer.BlockCopy(buffer, 0, body, 0, count);
            return Status(req, body, "application/octet-stream", cancel);
        }

        public int PutBlockList(string sasUri, IList<string> blockIds, CancellationToken cancel)
        {
            if (!NetSafety.IsBlobUrl(sasUri)) throw new GraphException("The upload address Intune gave is not an Azure storage address. PatchVice does not send the file there.");
            HttpWebRequest req = Prepare(BlockListUrl(sasUri), "PUT");
            return Status(req, Encoding.UTF8.GetBytes(BlockListXml(blockIds)), "application/xml", cancel);
        }

        static HttpWebRequest Prepare(string url, string method)
        {
            HttpWebRequest req = GraphHttp.Create(url, TimeoutMs);
            req.Method = method;
            return req;
        }

        // The status of the answer, or 0 when the host could not be reached or the call timed out.
        static int Status(HttpWebRequest req, byte[] body, string contentType, CancellationToken cancel)
        {
            RawReply r = GraphHttp.Execute(req, body, contentType, cancel);
            return r.Status;
        }
    }
}
