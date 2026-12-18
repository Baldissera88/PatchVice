namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Threading;

    // Runs the detection program of a Lenovo package (<_ExternalDetection>), as Lenovo System Update does, but only when the program
    // is one the package XML itself lists with a size and a checksum, on download.lenovo.com in the folder of the package, and after
    // it is checked: checksum, Authenticode signature, signer is Lenovo. See docs/GUIDE.md.
    public interface IExternalDetector
    {
        // True: installed (exit code is one of returnCodes). False: not installed. Unsupported: could not be checked, with the reason.
        RuleResult Detect(string command, List<int> returnCodes);
    }

    public sealed class DetectSignature
    {
        public bool Valid;
        // Subject of the signing certificate.
        public string Subject;
        public string Message;
    }

    public interface IDetectionSignature
    {
        DetectSignature Check(string file);
    }

    // Optional on IDetectionFiles: holds the file open so that nobody can change, rename or delete it (FileShare.Read) from before its
    // checksum is read until the program has ended. Null or an exception: the file cannot be held, and it is not run.
    public interface IDetectionHold
    {
        IDisposable Hold(string file);
    }

    public interface IDetectionFiles
    {
        // Downloads the file next to nothing else, into an admin-only (elevated) or per-user folder. Returns its path. Throws on failure.
        string Download(CatalogUpdate package, PackageFile file, CancellationToken cancel);
        // Upper case hex SHA256 (md5 false) or MD5 of the file.
        string Hash(string file, bool md5);
    }

    // A command text split into the program and its plain arguments, or the reason it is refused.
    public sealed class DetectCommand
    {
        public string FileName;
        // Arguments in order; %PACKAGEPATH% is still in them (replaced when the command line is built).
        public List<string> Args = new List<string>();
        public string Refusal;
    }

    public static class LenovoDetectCommand
    {
        public const string PackagePath = "%PACKAGEPATH%";

        static readonly Regex PlainName = new Regex(@"^[A-Za-z0-9_][A-Za-z0-9_.\- ]*\.exe$", RegexOptions.IgnoreCase);
        static readonly string[] SystemTools =
        {
            "cmd.exe", "powershell.exe", "pwsh.exe", "wscript.exe", "cscript.exe", "mshta.exe", "rundll32.exe", "regsvr32.exe", "msiexec.exe",
            "reg.exe", "sc.exe", "net.exe", "schtasks.exe", "bitsadmin.exe", "certutil.exe", "wmic.exe", "taskkill.exe", "shutdown.exe"
        };
        static readonly Regex PlainArg = new Regex(@"^[A-Za-z0-9_./:=,+\- \\]*$");

        public static DetectCommand Parse(string command)
        {
            DetectCommand r = new DetectCommand();
            string c = (command ?? "").Trim();
            if (c.Length == 0) { r.Refusal = "the package gives no command"; return r; }
            if (c.Length > 1000) { r.Refusal = "the command is too long"; return r; }
            foreach (char ch in c)
            {
                if (ch < 32 || ch == '|' || ch == '&' || ch == '>' || ch == '<' || ch == '^' || ch == '`')
                { r.Refusal = "the command uses a character that is not allowed (" + (ch < 32 ? "control character" : ch.ToString()) + ")"; return r; }
            }
            List<string> tokens;
            if (!Split(c, out tokens)) { r.Refusal = "the command has a quote that is not closed"; return r; }
            if (tokens.Count == 0) { r.Refusal = "the package gives no command"; return r; }

            string exe = tokens[0];
            if (exe.StartsWith(PackagePath, StringComparison.OrdinalIgnoreCase))
            {
                exe = exe.Substring(PackagePath.Length);
                if (exe.Length == 0 || (exe[0] != '\\' && exe[0] != '/')) { r.Refusal = "the program is not a plain file name"; return r; }
                exe = exe.Substring(1);
            }
            if (exe.IndexOf('%') >= 0 || exe.IndexOf('\\') >= 0 || exe.IndexOf('/') >= 0 || exe.IndexOf(':') >= 0 || exe.Contains("..") || !PlainName.IsMatch(exe))
            { r.Refusal = "the program is not a plain .exe file name in the package folder"; return r; }
            foreach (string t in SystemTools)
                if (exe.Equals(t, StringComparison.OrdinalIgnoreCase)) { r.Refusal = "the program is a Windows tool, not a file of the package"; return r; }
            r.FileName = exe;

            for (int i = 1; i < tokens.Count; i++)
            {
                string a = tokens[i];
                string probe = Regex.Replace(a, Regex.Escape(PackagePath), "", RegexOptions.IgnoreCase);
                if (probe.IndexOf('%') >= 0) { r.Refusal = "an argument uses a variable that is not allowed"; return r; }
                if (!PlainArg.IsMatch(probe) || a.Contains("..")) { r.Refusal = "an argument is not plain (" + Shorten(a) + ")"; return r; }
                r.Args.Add(a);
            }
            return r;
        }

        static string Shorten(string s) { return s.Length > 30 ? s.Substring(0, 30) + "..." : s; }

        // The Windows rules for a command line: spaces separate, a double quote groups, a backslash is literal unless it comes
        // before a quote (2n backslashes and a quote: n backslashes, the quote groups; 2n+1: n backslashes and a quote character).
        public static bool Split(string s, out List<string> tokens)
        {
            tokens = new List<string>();
            StringBuilder cur = new StringBuilder();
            bool inTok = false, inQuote = false;
            int i = 0;
            while (i < s.Length)
            {
                char ch = s[i];
                if (ch == '\\')
                {
                    int n = 0;
                    while (i < s.Length && s[i] == '\\') { n++; i++; }
                    if (i < s.Length && s[i] == '"')
                    {
                        cur.Append('\\', n / 2);
                        if (n % 2 == 1) { cur.Append('"'); i++; }
                    }
                    else cur.Append('\\', n);
                    inTok = true;
                    continue;
                }
                if (ch == '"') { inQuote = !inQuote; inTok = true; i++; continue; }
                if ((ch == ' ' || ch == '\t') && !inQuote)
                {
                    if (inTok) { tokens.Add(cur.ToString()); cur.Length = 0; inTok = false; }
                    i++;
                    continue;
                }
                cur.Append(ch);
                inTok = true;
                i++;
            }
            if (inQuote) return false;
            if (inTok) tokens.Add(cur.ToString());
            return true;
        }

        // The argument text for the process: %PACKAGEPATH% replaced by the folder, tokens with spaces quoted.
        public static string BuildArguments(List<string> args, string folder)
        {
            StringBuilder sb = new StringBuilder();
            string f = (folder ?? "").TrimEnd('\\');
            foreach (string a0 in args)
            {
                string a = Regex.Replace(a0, Regex.Escape(PackagePath), f.Replace("$", "$$"), RegexOptions.IgnoreCase);
                if (sb.Length > 0) sb.Append(' ');
                if (a.Length > 0 && a.IndexOf(' ') < 0 && a.IndexOf('\t') < 0) { sb.Append(a); continue; }
                sb.Append('"');
                int back = 0;
                foreach (char ch in a)
                {
                    if (ch == '\\') { back++; sb.Append(ch); continue; }
                    back = 0;
                    sb.Append(ch);
                }
                sb.Append('\\', back);
                sb.Append('"');
            }
            return sb.ToString();
        }
    }

    // What the cache holds for one package in one scan.
    public sealed class DetectionOutcome
    {
        public RuleValue Value;
        public string Explanation;
    }

    // Results for one scan: package id + version + boot session + command.
    public sealed class LenovoDetectionCache
    {
        readonly Dictionary<string, DetectionOutcome> map = new Dictionary<string, DetectionOutcome>(StringComparer.OrdinalIgnoreCase);

        public DetectionOutcome Get(string key)
        {
            lock (map) { DetectionOutcome o; return map.TryGetValue(key, out o) ? o : null; }
        }

        public void Put(string key, DetectionOutcome o) { lock (map) map[key] = o; }
        public void Clear() { lock (map) map.Clear(); }
        public int Count { get { lock (map) return map.Count; } }
    }

    public sealed class LenovoExternalDetector : IExternalDetector
    {
        public const int TimeoutMs = 60000;

        readonly CatalogUpdate pkg;
        readonly string bootId;
        readonly IDetectionFiles files;
        readonly IDetectionSignature signature;
        readonly IProcessRunner runner;
        readonly LenovoDetectionCache cache;
        readonly CancellationToken cancel;
        // Null: allowed. Else the reason it is not (policy off, not in a scan).
        public string Blocked;

        public LenovoExternalDetector(CatalogUpdate pkg, string bootId, IDetectionFiles files, IDetectionSignature signature, IProcessRunner runner,
            LenovoDetectionCache cache, CancellationToken cancel)
        {
            this.pkg = pkg; this.bootId = bootId ?? ""; this.files = files; this.signature = signature; this.runner = runner;
            this.cache = cache ?? new LenovoDetectionCache(); this.cancel = cancel;
        }

        public static RuleResult Fail(string why)
        {
            return new RuleResult(RuleValue.Unsupported, "Lenovo's detection program could not be checked: " + why + ".");
        }

        public RuleResult Detect(string command, List<int> returnCodes)
        {
            if (Blocked != null) return new RuleResult(RuleValue.Unsupported, Blocked);
            string key = (pkg.Id ?? "") + "|" + (pkg.Version ?? "") + "|" + bootId + "|" + (command ?? "").Trim();
            DetectionOutcome hit = cache.Get(key);
            if (hit != null) return new RuleResult(hit.Value, hit.Explanation);
            RuleResult r;
            try { r = Run(command, returnCodes); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                if (ex is OutOfMemoryException) throw;
                r = Fail("it could not be run (" + ex.Message + ")");
            }
            DetectionOutcome o = new DetectionOutcome();
            o.Value = r.Value; o.Explanation = r.Explanation;
            cache.Put(key, o);
            return r;
        }

        RuleResult Run(string command, List<int> returnCodes)
        {
            DetectCommand cmd = LenovoDetectCommand.Parse(command);
            if (cmd.Refusal != null) return Fail(cmd.Refusal);

            PackageFile file = null;
            foreach (PackageFile f in pkg.Files)
                if (f != null && string.Equals(f.FileName, cmd.FileName, StringComparison.OrdinalIgnoreCase)) { file = f; break; }
            if (file == null) return Fail("the program is not one of the files the package lists");
            if (file.Size <= 0) return Fail("the package gives no size for the program");
            if (string.IsNullOrEmpty(file.Sha256) && string.IsNullOrEmpty(file.Md5)) return Fail("the package gives no checksum for the program");
            if (!SameLenovoFolder(file.Url, pkg.MetadataUrl)) return Fail("the program is not in the folder of the package on download.lenovo.com");

            string path;
            try { path = files.Download(pkg, file, cancel); }
            catch (OperationCanceledException) { throw; }
            catch (HashMismatchException) { return Fail("the download does not match Lenovo's checksum"); }
            catch (Exception ex)
            {
                if (ex is OutOfMemoryException) throw;
                return Fail("it could not be downloaded (" + ex.Message + ")");
            }
            if (string.IsNullOrEmpty(path)) return Fail("it could not be downloaded");

            IDisposable held = null;
            IDetectionHold holder = files as IDetectionHold;
            if (holder != null)
            {
                try { held = holder.Hold(path); }
                catch (Exception ex)
                {
                    if (ex is OutOfMemoryException) throw;
                    held = null;
                }
                if (held == null) return Fail("the file could not be held unchanged while it is checked and run");
            }
            using (held) return Checked(cmd, file, path, returnCodes);
        }

        // The checksum, the signature and the run, while the file is held (see IDetectionHold).
        RuleResult Checked(DetectCommand cmd, PackageFile file, string path, List<int> returnCodes)
        {
            bool md5 = string.IsNullOrEmpty(file.Sha256);
            string want = (md5 ? file.Md5 : file.Sha256).ToUpperInvariant();
            string have;
            try { have = files.Hash(path, md5); }
            catch (Exception ex)
            {
                if (ex is OutOfMemoryException) throw;
                return Fail("its checksum could not be read");
            }
            if (!string.Equals(want, (have ?? "").ToUpperInvariant(), StringComparison.Ordinal)) return Fail("the file does not match Lenovo's checksum");

            DetectSignature sig = signature.Check(path);
            if (sig == null || !sig.Valid) return Fail("not signed correctly" + (sig != null && !string.IsNullOrEmpty(sig.Message) ? " (" + sig.Message.TrimEnd('.') + ")" : ""));
            if (!SignedByLenovo(sig.Subject)) return Fail("not signed by Lenovo");

            string dir = WinPath.GetDirectoryName(path);
            string args = LenovoDetectCommand.BuildArguments(cmd.Args, dir);
            ProcessResult pr = runner.Run(path, args, dir, TimeoutMs, cancel, null);
            if (pr == null || !pr.Started) return Fail("it did not start");
            if (pr.TimedOut) return Fail("it did not finish in " + (TimeoutMs / 1000) + " seconds and was stopped");
            if (pr.Cancelled) throw new OperationCanceledException();

            List<int> codes = returnCodes == null || returnCodes.Count == 0 ? new List<int>(new int[] { 0 }) : returnCodes;
            if (codes.Contains(pr.ExitCode))
                return new RuleResult(RuleValue.True, "Lenovo's detection program says it is installed (it ended with " + pr.ExitCode + ").");
            return new RuleResult(RuleValue.False, "Lenovo's detection program says it is not installed (it ended with " + pr.ExitCode + ").");
        }

        public static bool SignedByLenovo(string subject)
        {
            // The name must start with the word Lenovo ("Lenovo", "Lenovo (Beijing) Limited"), as for Lenovo installers; a name that
            // only contains it ("Not Lenovo Ltd") is not Lenovo.
            return TrustRules.SubjectMatchesVendor(Vendor.Lenovo, subject, new string[0]);
        }

        // Same https folder on download.lenovo.com (default port): the file sits next to the package XML.
        public static bool SameLenovoFolder(string fileUrl, string packageUrl)
        {
            Uri a = CatalogSourceRules.ParseHttps(fileUrl), b = CatalogSourceRules.ParseHttps(packageUrl);
            if (a == null || b == null) return false;
            if (!a.Host.Equals("download.lenovo.com", StringComparison.OrdinalIgnoreCase) || !b.Host.Equals("download.lenovo.com", StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.IsNullOrEmpty(a.Query) || !string.IsNullOrEmpty(a.Fragment)) return false;
            return string.Equals(FolderOf(a), FolderOf(b), StringComparison.OrdinalIgnoreCase);
        }

        static string FolderOf(Uri u)
        {
            string p = Uri.UnescapeDataString(u.AbsolutePath);
            int cut = p.LastIndexOf('/');
            return cut < 0 ? "/" : p.Substring(0, cut + 1);
        }
    }

    // The scan scope, the cache and the real parts. LenovoCatalog.Evaluate is one scan: the detection program runs only inside it.
    public static class LenovoExternalDetection
    {
        // Tests (and anything special) set this; null: the real detector on Windows.
        public static Func<CatalogUpdate, DeviceInfo, IExternalDetector> Factory;
        public static readonly LenovoDetectionCache Cache = new LenovoDetectionCache();
        [ThreadStatic] static int depth;
        [ThreadStatic] static CancellationToken scanCancel;

        public static bool InScan { get { return depth > 0; } }

        sealed class Scope : IDisposable
        {
            bool done;
            public void Dispose() { if (done) return; done = true; if (depth > 0) depth--; }
        }

        // Starts a scan: a fresh cache for the outermost one.
        public static IDisposable BeginScan() { return BeginScan(CancellationToken.None); }

        public static IDisposable BeginScan(CancellationToken cancel)
        {
            if (depth == 0) { Cache.Clear(); scanCancel = cancel; }
            depth++;
            return new Scope();
        }

        public static IExternalDetector For(CatalogUpdate u, DeviceInfo device)
        {
            Func<CatalogUpdate, DeviceInfo, IExternalDetector> f = Factory;
            if (f != null) return f(u, device);
            if (Path.DirectorySeparatorChar != '\\') return null;
            LenovoExternalDetector d = new LenovoExternalDetector(u, BootId(device), LenovoDetectionReal.Files, LenovoDetectionReal.Signature, new PatchProcess(), Cache, scanCancel);
            if (!Policy.RunVendorDetection) d.Blocked = "Lenovo's detection program was not run: the RunVendorDetection policy turns this off.";
            else if (!InScan) d.Blocked = "Lenovo's detection program is only run while PatchVice scans.";
            return d;
        }

        public static string BootId(DeviceInfo device)
        {
            return device != null && device.LastBoot.HasValue ? device.LastBoot.Value.ToUniversalTime().Ticks.ToString() : "";
        }

        // The returns of a <_ExternalDetection> element: every <ReturnCode>, a list split on space, comma and semicolon. Null: not a number.
        public static List<int> ReturnCodes(System.Xml.XmlElement e)
        {
            List<int> l = new List<int>();
            string rc = e.GetAttribute("rc");
            foreach (string part in Regex.Split((rc ?? "").Trim(), @"[\s,;]+"))
            {
                if (part.Length == 0) continue;
                int n;
                if (!int.TryParse(part, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out n)) return null;
                if (!l.Contains(n)) l.Add(n);
            }
            foreach (System.Xml.XmlNode ch in e.ChildNodes)
            {
                System.Xml.XmlElement ce = ch as System.Xml.XmlElement;
                if (ce == null || !ce.LocalName.Equals("ReturnCode", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (string part in Regex.Split(ce.InnerText.Trim(), @"[\s,;]+"))
                {
                    if (part.Length == 0) continue;
                    int n;
                    if (!int.TryParse(part, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out n)) return null;
                    if (!l.Contains(n)) l.Add(n);
                }
            }
            return l;
        }
    }
}
