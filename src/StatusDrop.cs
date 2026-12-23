namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Net;
    using System.Text;
    using System.Threading;

    // Where the report of one PC goes: a file (share or local folder) or one https PUT. Error says why the policy value is refused.
    public sealed class StatusDropTarget
    {
        public bool IsHttps;
        // The full file path, or the address of the blob with the SAS (a secret).
        public string Address;
        public string Error;
    }

    public static class StatusDropRules
    {
        public const int MaxDeviceName = 63;

        // Upper case, only A-Z 0-9 - _, at most 63 characters.
        public static bool IsDeviceName(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > MaxDeviceName) return false;
            foreach (char c in s)
                if (!((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_')) return false;
            return true;
        }

        // The name of the report file of a computer: other characters become "_". Null for an empty name.
        public static string DeviceName(string computer)
        {
            if (computer == null) return null;
            StringBuilder b = new StringBuilder();
            foreach (char c in computer.Trim().ToUpperInvariant())
            {
                if (b.Length >= MaxDeviceName) break;
                b.Append((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_' ? c : '_');
            }
            return b.Length == 0 ? null : b.ToString();
        }

        // Builds and checks the target of the policy value for this device. Never null.
        public static StatusDropTarget Target(string policyValue, string device)
        {
            StatusDropTarget t = new StatusDropTarget();
            string v = (policyValue ?? "").Trim();
            if (!IsDeviceName(device)) { t.Error = "The computer name cannot be used as a file name."; return t; }
            if (v.Length == 0 || v.Length > Policy.MaxStatusDropLength) { t.Error = "The address is empty or too long."; return t; }
            if (v.IndexOf("://", StringComparison.Ordinal) >= 0)
            {
                t.IsHttps = true;
                Uri u = CatalogSourceRules.ParseHttps(v);
                if (u == null || !v.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) { t.Error = "Only https addresses on the normal port, with a host name, are used."; return t; }
                foreach (char c in v) if (c <= ' ' || c == '\\' || c == '"' || c == '<' || c == '>') { t.Error = "The address has characters that are not allowed."; return t; }
                int q = v.IndexOf('?');
                if (v.IndexOf('#') >= 0 || q < 0 || ("&" + v.Substring(q + 1)).IndexOf("&sig=", StringComparison.Ordinal) < 0) { t.Error = "The address is not the address of a container with a SAS."; return t; }
                if (u.AbsolutePath.Trim('/').Length == 0) { t.Error = "The address names no container."; return t; }
                // Built from the text as given, so the signature keeps its encoding.
                t.Address = v.Substring(0, q).TrimEnd('/') + "/" + device + ".json" + v.Substring(q);
                return t;
            }
            bool unc = v.StartsWith("\\\\", StringComparison.Ordinal) && !v.StartsWith("\\\\?", StringComparison.Ordinal) && !v.StartsWith("\\\\.", StringComparison.Ordinal);
            bool drive = v.Length >= 3 && char.IsLetter(v[0]) && v[1] == ':' && v[2] == '\\';
            bool unix = Path.DirectorySeparatorChar == '/' && v.StartsWith("/", StringComparison.Ordinal);
            if (!WinPath.IsValid(v) || v.IndexOf('?') >= 0 || !(unc || drive || unix)) { t.Error = "The folder is not a full path or an https address."; return t; }
            try { t.Address = WinPath.Combine(v, device + ".json"); }
            catch (Exception) { t.Error = "The folder is not a full path."; }
            return t;
        }

        // An address as it may be written to a log: no query, no fragment, no user name.
        public static string ForLog(string url)
        {
            if (string.IsNullOrEmpty(url)) return "";
            if (url.IndexOf("://", StringComparison.Ordinal) < 0) return ReportScrub.Line(url, 300);
            int cut = url.IndexOfAny(new char[] { '?', '#' });
            return ReportScrub.Line(ReportScrub.Addresses(cut < 0 ? url : url.Substring(0, cut)), 300);
        }
    }

    // Keeps the report of the day on this PC and sends it to the place of the policy. Best effort: nothing here throws, a failure
    // is one line in the log.
    public sealed class StatusDropWriter
    {
        public const int HttpTimeoutMs = 20000;
        public const int ShareTimeoutMs = 30000;

        readonly Func<string> policy;
        readonly Func<string, byte[], int> put;
        readonly string historyFolder;
        readonly Action<string> log;
        public int ShareWaitMs = ShareTimeoutMs;

        // policy: the value of StatusDrop. put: (address, body) gives the status of one PUT, 0 when not reached.
        // historyFolder: null keeps no history.
        public StatusDropWriter(Func<string> policy, Func<string, byte[], int> put, string historyFolder, Action<string> log)
        {
            this.policy = policy;
            this.put = put;
            this.historyFolder = historyFolder;
            this.log = log;
        }

        public static StatusDropWriter ForThisPc(Action<string> log)
        {
            return new StatusDropWriter(delegate { return Policy.StatusDrop; }, Put, ReportHistory.Folder, log);
        }

        public void Run(FleetReport report)
        {
            if (report == null) return;
            if (historyFolder != null)
            {
                try
                {
                    ReportHistory.FillIdentity(report, historyFolder);
                    ReportHistory.Save(historyFolder, report.ToJson(), DateTime.Now);
                }
                catch (Exception ex) { Say("The report could not be kept on this PC: " + Plain(ex.Message)); }
            }
            string value = null;
            try
            {
                value = policy == null ? null : policy();
                if (string.IsNullOrEmpty(value)) return;
                StatusDropTarget t = StatusDropRules.Target(value, report.Device);
                if (t.Error != null) { Say("The status report is not sent: " + t.Error); return; }
                byte[] body = new UTF8Encoding(false).GetBytes(report.ToJson());
                if (t.IsHttps)
                {
                    int status = put(t.Address, body);
                    if (status < 200 || status >= 300)
                        Say("The status report could not be sent to " + StatusDropRules.ForLog(t.Address) + ": " +
                            (status == 0 ? "the server was not reached." : "the server answered " + status + "."));
                }
                else WriteShare(t.Address, body);
            }
            catch (Exception ex) { Say("The status report could not be sent to " + StatusDropRules.ForLog(value) + ": " + Plain(ex.Message)); }
        }

        // A share that does not answer can block for minutes, so the write is given up after a while and the run goes on.
        void WriteShare(string file, byte[] body)
        {
            Exception failed = null;
            Thread t = new Thread(delegate ()
            {
                try { WriteFile(file, body); }
                catch (Exception ex) { failed = ex; }
            });
            t.IsBackground = true;
            t.Start();
            if (!t.Join(ShareWaitMs)) Say("The status report could not be written to " + StatusDropRules.ForLog(file) + ": it took too long.");
            else if (failed != null) Say("The status report could not be written to " + StatusDropRules.ForLog(file) + ": " + Plain(failed.Message));
        }

        // <name>.json.tmp first, then over the report. A PC that may create and write but not replace on the share writes the
        // report in place: a reader skips a half written file and finds it whole at the next read.
        static void WriteFile(string file, byte[] body)
        {
            string tmp = file + ".tmp";
            // A file (or a planted link) of that name is removed, never written through.
            try { File.Delete(tmp); } catch (Exception) { }
            using (FileStream fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                fs.Write(body, 0, body.Length);
            try { SafeIo.Commit(tmp, file); return; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            try
            {
                if (File.Exists(file) && (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) throw new IOException("The report file is a link.");
                using (FileStream fs = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None))
                    fs.Write(body, 0, body.Length);
            }
            finally { try { File.Delete(tmp); } catch (Exception) { } }
        }

        // One PUT of a block blob. No redirect is followed, so the SAS goes to the host of the policy only.
        static int Put(string url, byte[] body)
        {
            IWebProxy p = null;
            string proxy = PcSettings.ProxyUrl;
            if (!string.IsNullOrEmpty(proxy))
            {
                WebProxy w = new WebProxy(proxy);
                w.Credentials = CredentialCache.DefaultCredentials;
                p = w;
            }
            return PutOnce(url, body, HttpTimeoutMs, p, false);
        }

        // 1.5 review: the whole PUT (connect, send, the status line) is given up after totalMs, and the body of the answer is never
        // read: only the status counts. 0: not reached or too slow. proxy null: the system's. direct: no proxy at all (tests).
        public static int PutOnce(string url, byte[] body, int totalMs, IWebProxy proxy, bool direct)
        {
            HttpWebRequest req = GraphHttp.Create(url, totalMs);
            req.Method = "PUT";
            req.Headers["x-ms-blob-type"] = "BlockBlob";
            req.ContentType = "application/json";
            req.ContentLength = body.Length;
            req.KeepAlive = false;
            if (direct) req.Proxy = null;
            else if (proxy != null) req.Proxy = proxy;
            HttpWebResponse resp = null;
            using (Timer stopper = new Timer(delegate { try { req.Abort(); } catch (Exception) { } }, null, totalMs, Timeout.Infinite))
            {
                try
                {
                    using (Stream s = req.GetRequestStream()) s.Write(body, 0, body.Length);
                    try { resp = (HttpWebResponse)req.GetResponse(); }
                    catch (WebException ex)
                    {
                        resp = ex.Response as HttpWebResponse;
                        if (resp == null) return 0;
                    }
                    return (int)resp.StatusCode;
                }
                catch (WebException) { return 0; }
                catch (IOException) { return 0; }
                catch (ObjectDisposedException) { return 0; }
                finally
                {
                    // Abort first: closing a response whose body was not read would otherwise wait for the rest of it.
                    try { req.Abort(); } catch (Exception) { }
                    try { if (resp != null) resp.Close(); } catch (Exception) { }
                }
            }
        }

        static string Plain(string message)
        {
            return ReportScrub.Line(ReportScrub.Addresses(message), 200);
        }

        void Say(string t)
        {
            if (log == null) return;
            try { log(t); } catch (Exception) { }
        }
    }
}
