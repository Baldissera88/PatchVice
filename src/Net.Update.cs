namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Net;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Threading;
    using Microsoft.Win32;

    public sealed class UpdateInfo
    {
        public string Latest;
        public string Url;
        public bool Newer;
        public string Error;
        public string MsiUrl;
        public string ExeUrl;
        public string SumsUrl;
        public string Notes;
        public bool Prerelease;
        public DateTime CheckedUtc;
        // Made from what an earlier check remembered: it has no download addresses, so Update asks GitHub again.
        public bool FromMemory;

        // An MSI install takes the MSI, a copy run from a folder the exe. Both need SHA256SUMS.txt.
        public bool CanInstallWith(bool installed)
        {
            return Newer && SumsUrl != null && (installed ? MsiUrl != null : ExeUrl != null);
        }

        public bool CanInstall
        {
            get { return CanInstallWith(Updates.IsInstalled); }
        }
    }

    // Where the gate reads the device from: the registry in the app, a fake in the tests. A path starts with HKLM or HKCU.
    public interface IRegSource
    {
        string[] SubKeys(string path);
        // The value as text, or null when the key or value is missing.
        string Value(string path, string name);
    }

    public sealed class LiveRegistry : IRegSource
    {
        static RegistryKey Open(string path)
        {
            int i = path.IndexOf('\\');
            string hive = i < 0 ? path : path.Substring(0, i);
            string sub = i < 0 ? "" : path.Substring(i + 1);
            RegistryKey root = hive.ToUpperInvariant() == "HKCU" ? Registry.CurrentUser : Registry.LocalMachine;
            if (sub.Length == 0) return root;
            return root.OpenSubKey(sub, false);
        }

        public string[] SubKeys(string path)
        {
            try
            {
                using (RegistryKey k = Open(path)) return k == null ? new string[0] : k.GetSubKeyNames();
            }
            catch (Exception) { return new string[0]; }
        }

        public string Value(string path, string name)
        {
            try
            {
                using (RegistryKey k = Open(path))
                {
                    object v = k == null ? null : k.GetValue(name);
                    return v == null ? null : Convert.ToString(v, CultureInfo.InvariantCulture);
                }
            }
            catch (Exception) { return null; }
        }
    }

    // What decides whether PatchVice may ask GitHub for updates or install one. Each one, when true, stops both.
    public sealed class UpdateContext
    {
        // False until the window sets it: a check needs the PatchVice window.
        public bool Window;
        // A screenshot run (--shot).
        public bool Screenshot;
        public bool WinPE;
        public bool System;
        // Windows setup or the Enrollment Status Page runs on this device, or the user is defaultuser0.
        public bool Oobe;
        public bool TaskSequence;
        public bool Policy;
    }

    public static class UpdateGate
    {
        public const string PolicyKey = @"HKLM\SOFTWARE\Policies\PatchVice";
        public const string PolicyValue = "DisableUpdateCheck";
        public const string NoWindow = "PatchVice checks for updates only when it runs with its window.";

        // Null when PatchVice may check, otherwise why not.
        public static string Reason(UpdateContext c)
        {
            if (c == null || !c.Window) return NoWindow;
            if (c.Screenshot) return "No update check while PatchVice takes a screenshot.";
            if (c.WinPE) return "No update check in Windows PE.";
            if (c.System) return "No update check while PatchVice runs as SYSTEM.";
            if (c.TaskSequence) return "No update check while a task sequence runs on this device.";
            if (c.Oobe) return "No update check while Windows setup or the Enrollment Status Page runs on this device.";
            if (c.Policy) return "Your organization has turned this off with the policy value " + PolicyValue + ".";
            return null;
        }

        // Null when PatchVice may install an update now, otherwise why not.
        public static string InstallReason(UpdateContext c)
        {
            if (c == null || !c.Window) return NoWindow;
            if (c.WinPE) return "It is not installed in Windows PE.";
            if (c.System) return "It is not installed while PatchVice runs as SYSTEM.";
            if (c.TaskSequence) return "It is not installed while a task sequence runs on this device.";
            if (c.Oobe) return "It is not installed while Windows setup or the Enrollment Status Page runs on this device.";
            if (c.Policy) return "Your organization has turned updates off with the policy value " + PolicyValue + ".";
            return null;
        }

        // Reads the parts of the context that come from the device itself.
        public static void ReadDevice(UpdateContext c, IRegSource reg, string user, bool system, bool tsRunning)
        {
            c.System = system;
            c.TaskSequence = tsRunning;
            c.WinPE = Has(reg.SubKeys(@"HKLM\SYSTEM\CurrentControlSet\Control"), "MiniNT");
            c.Oobe = On(reg, @"HKLM\SYSTEM\Setup", "OOBEInProgress") || On(reg, @"HKLM\SYSTEM\Setup", "SystemSetupInProgress")
                || (user ?? "").StartsWith("defaultuser", StringComparison.OrdinalIgnoreCase);
            c.Policy = On(reg, PolicyKey, PolicyValue);
        }

        // Reads this device and says why nothing may be sent now, or null. The update policy only counts when ignorePolicy is false,
        // so usage data can use the same gate without following the policy of the update check.
        public static string ForThisDevice(bool screenshot, bool ignorePolicy)
        {
            return ForThisDevice(screenshot, ignorePolicy, false);
        }

        // The same for an install (install: true), which has its own words and is not stopped by a screenshot run.
        public static string ForThisDevice(bool screenshot, bool ignorePolicy, bool install)
        {
            UpdateContext c = new UpdateContext();
            c.Window = true;
            c.Screenshot = screenshot;
            bool system = false, ts = false;
            try
            {
                using (System.Security.Principal.WindowsIdentity id = System.Security.Principal.WindowsIdentity.GetCurrent()) system = id.IsSystem;
            }
            catch (Exception) { }
            try
            {
                foreach (string n in new string[] { "TSManager", "TsProgressUI" })
                {
                    System.Diagnostics.Process[] ps = System.Diagnostics.Process.GetProcessesByName(n);
                    if (ps.Length > 0) ts = true;
                    foreach (System.Diagnostics.Process p in ps) p.Dispose();
                }
            }
            catch (Exception) { }
            ReadDevice(c, new LiveRegistry(), Environment.UserName, system, ts);
            if (ignorePolicy) c.Policy = false;
            return install ? InstallReason(c) : Reason(c);
        }

        public static bool BlockedByPolicy(IRegSource reg)
        {
            return On(reg, PolicyKey, PolicyValue);
        }

        static bool On(IRegSource reg, string path, string name)
        {
            long n;
            string v = reg.Value(path, name);
            return v != null && long.TryParse(v.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && n != 0;
        }

        static bool Has(string[] names, string name)
        {
            foreach (string n in names) if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }


    // The steps of an update, in the order the window shows them.
    public enum UpdateStep
    {
        Downloading, Checking, Closing, Installing, Starting
    }

    // What the person picks when an update did not work.
    public enum UpdateChoice
    {
        Retry, ReleasePage, Close
    }

    // The words of the update window, one line for each step.
    public static class UpdateSteps
    {
        public const int Count = 5;

        public static int Number(UpdateStep s)
        {
            return (int)s + 1;
        }

        public static string Text(UpdateStep s, string version, bool msi)
        {
            string v = string.IsNullOrEmpty(version) ? "" : " " + version;
            switch (s)
            {
                case UpdateStep.Downloading: return "Downloading PatchVice" + v + "\u2026";
                case UpdateStep.Checking: return "Checking the download against the release's checksums\u2026";
                case UpdateStep.Closing: return "Closing PatchVice\u2026";
                case UpdateStep.Installing: return msi ? "Installing PatchVice" + v + ". Windows asks for administrator rights." : "Replacing PatchVice.exe\u2026";
                default: return "Starting PatchVice again\u2026";
            }
        }

        public static string Counter(UpdateStep s)
        {
            return "Step " + Number(s) + " of " + Count;
        }
    }

    // What the update window shows while an update runs. The window is PatchVice's own: Windows Installer shows none.
    public interface IUpdateProgress
    {
        void Step(UpdateStep step, string text);
        // Shows what went wrong and waits for the choice. Called on the worker thread.
        UpdateChoice Failed(string message, string logPath);
        void Finish();
    }

    public static class Updates
    {
        public const string Repo = "Baldissera88/PatchVice";
        public const string ReleasesUrl = "https://github.com/" + Repo + "/releases";
        public const string ApiUrl = "https://api.github.com/repos/" + Repo + "/releases/latest";
        public const string MsiName = "PatchVice.msi";
        public const string ExeName = "PatchVice.exe";
        public const string SumsName = "SHA256SUMS.txt";

        // Says why no check or download may happen now, or null. Unless the window sets it, nothing may happen.
        public static Func<string> Gate = delegate { return UpdateGate.NoWindow; };

        // Reads a URL as text. Replaced in the tests.
        public static Func<string, string> Fetch = FetchText;

        // Writes a URL to a new file: url, path, progress (bytes so far, whole size or 0), cancelled. Replaced in the tests.
        public static Action<string, string, Action<long, long>, Func<bool>> Downloader = DownloadFile;

        public static string Blocked
        {
            get
            {
                try
                {
                    Func<string> g = Gate;
                    return g == null ? UpdateGate.NoWindow : g();
                }
                catch (Exception) { return UpdateGate.NoWindow; }
            }
        }

        public static bool BlockedByPolicy
        {
            get { return UpdateGate.BlockedByPolicy(new LiveRegistry()) || Policy.DisableUpdateCheck; }
        }

        public static bool Enabled
        {
            get { return !BlockedByPolicy && Settings.GetBool(PrefKeys.UpdateCheck, true); }
        }

        // The first check comes this long after the window is shown, then one every CheckEvery while PatchVice stays open.
        public static readonly TimeSpan FirstCheckAfter = TimeSpan.FromSeconds(8);
        public static readonly TimeSpan CheckEvery = TimeSpan.FromHours(6);

        public static DateTime? LastChecked
        {
            get
            {
                long ticks;
                string s = Settings.Get("UpdateChecked");
                if (string.IsNullOrEmpty(s) || !long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks)) return null;
                try { return new DateTime(ticks, DateTimeKind.Utc); }
                catch (ArgumentException) { return null; }
            }
        }

        public static void CheckAsync(Action<UpdateInfo> done)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                UpdateInfo r = Check();
                if (done != null) done(r);
            });
        }

        public static UpdateInfo Check()
        {
            UpdateInfo r = new UpdateInfo();
            string blocked = Blocked;
            if (blocked != null) { r.Error = blocked; return r; }
            // The policy stops the check before any call to the network.
            if (BlockedByPolicy) { r.Error = "Your organization has turned this off with the policy value " + UpdateGate.PolicyValue + "."; return r; }
            VersionGlue.Begin();
            try
            {
                try
                {
                    string json = Fetch(ApiUrl);
                    Parse(json, r);
                    r.CheckedUtc = DateTime.UtcNow;
                    if (StillPublishing(r)) return r;
                    Settings.Set("UpdateChecked", r.CheckedUtc.Ticks.ToString(CultureInfo.InvariantCulture));
                }
                catch (WebException ex)
                {
                    HttpWebResponse hr = ex.Response as HttpWebResponse;
                    r.Error = hr != null && hr.StatusCode == HttpStatusCode.NotFound ? "No release has been published yet." : "GitHub could not be reached.";
                }
                catch (Exception) { r.Error = "GitHub could not be reached."; }
            }
            finally { VersionGlue.Record(r); }
            return r;
        }

        // A new release whose files are not attached yet: GitHub Actions adds them a few minutes after it is published.
        // It is not offered as a download then, and the check is not counted, so the next check asks again.
        public static bool StillPublishing(UpdateInfo r)
        {
            if (r == null || !r.Newer || r.SumsUrl != null) return false;
            r.Newer = false;
            r.Error = "PatchVice " + r.Latest + " is being published. Its files are added a few minutes after the release; check again then.";
            return true;
        }

        static readonly Regex RxTag = new Regex("\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
        static readonly Regex RxUrl = new Regex("\"html_url\"\\s*:\\s*\"(https://github\\.com/" + Regex.Escape(Repo) + "/releases/tag/[^\"]+)\"", RegexOptions.IgnoreCase);
        static readonly Regex RxPre = new Regex("\"prerelease\"\\s*:\\s*true");
        static readonly Regex RxDraft = new Regex("\"draft\"\\s*:\\s*true");
        static readonly Regex RxBody = new Regex("\"body\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
        static readonly Regex RxAsset = new Regex("\"browser_download_url\"\\s*:\\s*\"(https://github\\.com/" + Regex.Escape(Repo) + "/releases/download/([^\"/]+)/(PatchVice\\.msi|PatchVice\\.exe|SHA256SUMS\\.txt))\"", RegexOptions.IgnoreCase);
        static readonly Regex RxTagPart = new Regex("\\A[A-Za-z0-9][A-Za-z0-9._+-]{0,63}\\z", RegexOptions.CultureInvariant);

        // The most of the release notes that is kept.
        public const int MaxNotes = 60000;

        public static void Parse(string json, UpdateInfo r)
        {
            json = json ?? "";
            Match tag = RxTag.Match(json);
            if (!tag.Success) { r.Error = "GitHub returned no version."; return; }
            r.Latest = tag.Groups[1].Value.Trim().TrimStart('v', 'V');
            Match url = RxUrl.Match(json);
            r.Url = url.Success ? url.Groups[1].Value : ReleasesUrl;
            // releases/latest skips pre-releases and drafts; a tag like 3.1.0-beta is not offered either.
            r.Prerelease = RxPre.IsMatch(json) || RxDraft.IsMatch(json) || r.Latest.IndexOf('-') >= 0;
            r.Newer = !r.Prerelease && IsNewer(r.Latest, AppInfo.Version);
            foreach (Match m in RxAsset.Matches(json))
            {
                // A plain tag in the address (no "..", "%" or spaces), so a changed answer cannot point an update elsewhere.
                string tagPart = m.Groups[2].Value;
                if (!RxTagPart.IsMatch(tagPart) || tagPart.IndexOf("..", StringComparison.Ordinal) >= 0) continue;
                string name = m.Groups[3].Value;
                if (string.Equals(name, MsiName, StringComparison.OrdinalIgnoreCase)) { if (r.MsiUrl == null) r.MsiUrl = m.Groups[1].Value; }
                else if (string.Equals(name, ExeName, StringComparison.OrdinalIgnoreCase)) { if (r.ExeUrl == null) r.ExeUrl = m.Groups[1].Value; }
                else if (r.SumsUrl == null) r.SumsUrl = m.Groups[1].Value;
            }
            Match body = RxBody.Match(json);
            if (body.Success)
            {
                string notes = ReleaseNotes.FromRelease(JsonString(body.Groups[1].Value));
                if (notes != null && notes.Length > MaxNotes) notes = notes.Substring(0, MaxNotes);
                r.Notes = notes;
            }
        }

        public static string JsonString(string s)
        {
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c != '\\' || i + 1 >= s.Length) { sb.Append(c); continue; }
                char n = s[++i];
                int code;
                switch (n)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        if (i + 4 < s.Length && int.TryParse(s.Substring(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                        {
                            sb.Append((char)code);
                            i += 4;
                        }
                        else sb.Append(n);
                        break;
                    default: sb.Append(n); break;
                }
            }
            return sb.ToString();
        }

        // The version an install was started for, kept until PatchVice opens again.
        public const string ExpectedPref = "UpdateExpected";

        // After an install, at the next start: what to say when PatchVice is still older than the version that was installed.
        // Null when it is that version or newer, or when no install was started. The usual cause is a release that holds the
        // files of an older version: the checksums match, so nothing else notices.
        public static string NotInstalled(string expected, string running)
        {
            if (string.IsNullOrEmpty(expected) || string.IsNullOrEmpty(running)) return null;
            if (!IsNewer(expected, running)) return null;
            return "PatchVice " + expected + " was installed, but this is still PatchVice " + running + ".\r\n\r\n"
                + "Most likely the release " + expected + " on GitHub holds the files of an older version: PatchVice.msi, PatchVice.exe and SHA256SUMS.txt belong together, so the check of the download finds nothing wrong. "
                + "It can also be that the installer was stopped, or that this PatchVice is not the installed one.";
        }

        // InstallDir of the MSI under HKLM\SOFTWARE\PatchVice, or null.
        public static string RegisteredInstallDir
        {
            get
            {
                try
                {
                    using (RegistryKey b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    using (RegistryKey k = b.OpenSubKey(@"SOFTWARE\PatchVice"))
                        return k != null ? k.GetValue("InstallDir") as string : null;
                }
                catch (Exception) { return null; }
            }
        }

        public static bool IsInstalled
        {
            get
            {
                try { return SameFolder(RegisteredInstallDir, Path.GetDirectoryName(AppInfo.Location)); }
                catch (Exception) { return false; }
            }
        }

        public static bool SameFolder(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            try { return string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase); }
            catch (Exception) { return false; }
        }

        // ---------- the way to GitHub ----------

        public const long MaxDownload = 256L * 1024 * 1024;
        public const long MaxText = 16L * 1024 * 1024;
        public const int MaxRedirects = 5;

        // Only https to GitHub's own hosts, on the default port and without a user name: the API, the release pages and the
        // storage the release files are redirected to.
        public static bool AllowedUrl(string url)
        {
            Uri u;
            // Some runtimes throw from TryCreate on odd text instead of saying no.
            try { if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out u)) return false; }
            catch (Exception) { return false; }
            if (u.Scheme != Uri.UriSchemeHttps || !u.IsDefaultPort || !string.IsNullOrEmpty(u.UserInfo) || u.HostNameType != UriHostNameType.Dns) return false;
            string h = u.Host.ToLowerInvariant();
            return h == "github.com" || h == "api.github.com" || h.EndsWith(".githubusercontent.com", StringComparison.Ordinal);
        }

        // Where a redirect from url leads, checked like the first address. Throws when it leads anywhere else.
        public static string NextUrl(string url, string location)
        {
            if (string.IsNullOrEmpty(location)) throw new WebException("GitHub sent a redirect without an address.");
            Uri next;
            if (!Uri.TryCreate(new Uri(url), location.Trim(), out next)) throw new WebException("GitHub sent a redirect PatchVice cannot read.");
            string s = next.AbsoluteUri;
            if (!AllowedUrl(s)) throw new WebException("A download from GitHub was sent to " + next.Scheme + "://" + next.Host + ", which PatchVice does not trust, so it stopped.");
            return s;
        }

        static HttpWebRequest Request(string url, int timeout)
        {
            if (!AllowedUrl(url)) throw new WebException("PatchVice downloads only over https from GitHub.");
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "PatchVice/" + AppInfo.Version;
            req.Timeout = timeout;
            req.ReadWriteTimeout = timeout;
            // Redirects are followed by Open, so that each address is checked before it is asked.
            req.AllowAutoRedirect = false;
            IWebProxy proxy = WebRequest.GetSystemWebProxy();
            if (proxy != null) proxy.Credentials = CredentialCache.DefaultNetworkCredentials;
            req.Proxy = proxy;
            return req;
        }

        // Asks url and follows at most MaxRedirects redirects, each to an allowed address only.
        static WebResponse Open(string url, int timeout, string accept)
        {
            for (int hop = 0; hop <= MaxRedirects; hop++)
            {
                HttpWebRequest req = Request(url, timeout);
                if (accept != null) req.Accept = accept;
                HttpWebResponse resp = (HttpWebResponse)req.GetResponse();
                int code = (int)resp.StatusCode;
                if (code < 300 || code > 399) return resp;
                string location = resp.Headers["Location"];
                resp.Close();
                url = NextUrl(url, location);
            }
            throw new WebException("GitHub sent too many redirects.");
        }

        static string FetchText(string url)
        {
            using (WebResponse resp = Open(url, 10000, "application/vnd.github+json"))
            using (Stream s = resp.GetResponseStream())
                return ReadText(s, MaxText);
        }

        // Reads UTF-8 text up to max bytes; a longer reply is refused rather than held in memory.
        public static string ReadText(Stream s, long max)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                byte[] buf = new byte[81920];
                int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    if (ms.Length + n > max) throw new IOException("The reply from GitHub is larger than expected.");
                    ms.Write(buf, 0, n);
                }
                return new UTF8Encoding(false).GetString(ms.GetBuffer(), 0, (int)ms.Length);
            }
        }

        // Writes the file to a new path. A part file is removed when the download fails or is cancelled.
        static void DownloadFile(string url, string path, Action<long, long> progress, Func<bool> cancelled)
        {
            bool ok = false, created = false;
            try
            {
                using (WebResponse resp = Open(url, 60000, null))
                using (Stream src = resp.GetResponseStream())
                {
                    if (resp.ContentLength > MaxDownload) throw new IOException("The download is larger than expected.");
                    using (FileStream dst = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        created = true;
                        long length = resp.ContentLength > 0 ? resp.ContentLength : 0;
                        byte[] buf = new byte[81920];
                        int n;
                        long total = 0;
                        while ((n = src.Read(buf, 0, buf.Length)) > 0)
                        {
                            if (cancelled != null && cancelled()) throw new OperationCanceledException("The download was cancelled.");
                            dst.Write(buf, 0, n);
                            total += n;
                            if (total > MaxDownload) throw new IOException("The download is larger than expected.");
                            if (progress != null) progress(total, length);
                        }
                    }
                }
                ok = true;
            }
            finally
            {
                // Only a file this download made is removed, never one that was there before.
                if (!ok && created) try { File.Delete(path); } catch (Exception) { }
            }
        }

        static void Download(string url, string path, Action<int> progress, Func<bool> cancelled)
        {
            int last = -1;
            Downloader(url, path, delegate (long done, long length)
            {
                if (progress == null || length <= 0) return;
                int pct = (int)Math.Min(100, done * 100 / length);
                if (pct != last) { last = pct; progress(pct); }
            }, cancelled);
        }

        // ---------- checking the download ----------

        // The hash SHA256SUMS.txt gives for file, in lower case, or null. Lines are "<hash>  <file>" as sha256sum writes them.
        public static string ExpectedHash(string sums, string file)
        {
            foreach (string raw in (sums ?? "").Split('\n'))
            {
                string line = raw.Trim();
                int sp = line.IndexOf(' ');
                if (sp != 64 || !IsHex(line.Substring(0, 64))) continue;
                string name = line.Substring(sp).Trim().TrimStart('*');
                if (string.Equals(name, file, StringComparison.OrdinalIgnoreCase)) return line.Substring(0, 64).ToLowerInvariant();
            }
            return null;
        }

        // SHA256SUMS.txt lists a few files in a few hundred bytes. A larger one is not read.
        public const long MaxSums = 64 * 1024;

        static bool IsHex(string s)
        {
            foreach (char c in s)
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))) return false;
            return true;
        }

        public static string FileHash(string path)
        {
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                byte[] h = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder(64);
                foreach (byte x in h) sb.Append(x.ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        // Opens the file so that it cannot be changed while it is used, after checking it still has the hash it was checked
        // against when it was downloaded. The folder is the user's, so anything running as the user could otherwise swap it
        // before Windows asks for administrator rights to install it.
        public static FileStream OpenChecked(string file, string hash)
        {
            if (hash == null || hash.Length != 64 || !IsHex(hash)) throw new InvalidOperationException("The update has no checksum to check it against, so it was not installed.");
            FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            try
            {
                StringBuilder sb = new StringBuilder(64);
                using (System.Security.Cryptography.SHA256 h = System.Security.Cryptography.SHA256.Create())
                    foreach (byte x in h.ComputeHash(fs)) sb.Append(x.ToString("x2", CultureInfo.InvariantCulture));
                if (!string.Equals(sb.ToString(), hash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The downloaded " + Path.GetFileName(file) + " was changed after it was checked, so it was not installed.");
                fs.Position = 0;
                return fs;
            }
            catch
            {
                fs.Dispose();
                throw;
            }
        }

        // ---------- the work folder ----------

        // A folder only this user can write: under %LOCALAPPDATA%, made new for each download.
        public static string UpdatesRoot
        {
            get
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(local)) local = Path.GetTempPath();
                return Path.Combine(Path.Combine(local, "PatchVice"), "Updates");
            }
        }

        public const string FolderPrefix = "PatchVice-update-";

        public static string NewWorkFolder(string root, string version)
        {
            string safe = Regex.Replace(version ?? "", "[^0-9A-Za-z.\\-]", "");
            string dir = Path.Combine(root, FolderPrefix + safe);
            if (Directory.Exists(dir))
            {
                try { Directory.Delete(dir, true); }
                catch (Exception) { dir = Path.Combine(root, FolderPrefix + safe + "-" + DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture)); }
            }
            Directory.CreateDirectory(dir);
            return dir;
        }

        // The version in a work folder's name, or null.
        public static string FolderVersion(string file)
        {
            string folder = Path.GetFileName(Path.GetDirectoryName(file ?? "") ?? "") ?? "";
            if (!folder.StartsWith(FolderPrefix, StringComparison.OrdinalIgnoreCase)) return null;
            string v = folder.Substring(FolderPrefix.Length);
            int dash = v.IndexOf('-');
            return dash > 0 && v.Length - dash > 12 ? v.Substring(0, dash) : v;
        }

        public static bool HandedOff;

        public static string Prepare(UpdateInfo r)
        {
            string hash;
            return Prepare(r, null, null, out hash);
        }

        // Downloads SHA256SUMS.txt and the MSI or exe to a new folder and checks the hash. Returns the checked file and gives
        // the hash it was checked against, for the helper to check it again before it installs. report gets the step and the
        // percent of the download (-1 when there is none). cancelled is asked while the file comes in.
        public static string Prepare(UpdateInfo r, Action<UpdateStep, int> report, Func<bool> cancelled, out string hash)
        {
            hash = null;
            string blocked = Blocked;
            if (blocked != null) throw new InvalidOperationException(blocked);
            bool msi = IsInstalled;
            string url = msi ? r.MsiUrl : r.ExeUrl;
            string name = msi ? MsiName : ExeName;
            if (url == null || r.SumsUrl == null) throw new InvalidOperationException("This release has no " + (url == null ? name : SumsName) + " to install automatically. Download it from the release page.");
            string dir = NewWorkFolder(UpdatesRoot, r.Latest);
            string sumsPath = Path.Combine(dir, SumsName);
            string file = Path.Combine(dir, name);
            if (report != null) report(UpdateStep.Downloading, 0);
            Download(r.SumsUrl, sumsPath, null, cancelled);
            string sums;
            using (FileStream fs = new FileStream(sumsPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (fs.Length > MaxSums) throw new InvalidOperationException(SumsName + " in the release is larger than expected, so nothing was installed.");
                using (StreamReader sr = new StreamReader(fs, new UTF8Encoding(false), true)) sums = sr.ReadToEnd();
            }
            string want = ExpectedHash(sums, name);
            if (want == null) throw new InvalidOperationException(SumsName + " in the release does not list " + name + ".");
            Download(url, file, delegate (int pct) { if (report != null) report(UpdateStep.Downloading, pct); }, cancelled);
            if (report != null) report(UpdateStep.Checking, -1);
            if (FileHash(file) != want)
            {
                try { File.Delete(file); } catch (Exception) { }
                throw new InvalidOperationException("The downloaded " + name + " does not match its checksum, so it was not installed. Try again later, or download it from the release page.");
            }
            hash = want;
            return file;
        }

        // What the new PatchVice opens: the file that was open. A path is made full, since the new PatchVice starts in another
        // folder, and one that would read as a switch gets its folder in front.
        public static string[] ReopenArgs(string[] paths)
        {
            List<string> l = new List<string>();
            if (paths != null)
                foreach (string p in paths)
                {
                    if (string.IsNullOrEmpty(p)) continue;
                    string full = p;
                    bool drive = p.Length >= 3 && p[1] == ':' && (p[2] == '\\' || p[2] == '/');
                    if (!drive && !p.StartsWith("\\\\", StringComparison.Ordinal))
                    {
                        try { full = Path.GetFullPath(p); }
                        catch (Exception) { continue; }
                    }
                    l.Add(full);
                }
            return l.ToArray();
        }

        // The arguments for the helper: --apply-update msi|exe[:<sha256>] "<file>" "<target>" <pid> ["<path to open>"].
        // The helper is a copy of this same exe, so both ends always agree on this form.
        public static string HelperArgs(string file, string hash, string target, int pid, string[] reopen)
        {
            bool msi = file.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
            StringBuilder a = new StringBuilder();
            a.Append("--apply-update ").Append(msi ? "msi" : "exe");
            if (hash != null && hash.Length == 64 && IsHex(hash)) a.Append(':').Append(hash.ToLowerInvariant());
            a.Append(' ').Append(Quote(file));
            a.Append(' ').Append(Quote(target));
            a.Append(' ').Append(pid.ToString(CultureInfo.InvariantCulture));
            if (reopen != null)
                foreach (string p in reopen)
                    if (!string.IsNullOrEmpty(p)) a.Append(' ').Append(Quote(TrimFolder(p)));
            return a.ToString();
        }

        // A quoted argument. Backslashes at the end are doubled, so that "D:\\" reads as D:\ and not as an escaped quote.
        public static string Quote(string s)
        {
            string v = (s ?? "").Replace("\"", "");
            int tail = 0;
            while (tail < v.Length && v[v.Length - 1 - tail] == '\\') tail++;
            return "\"" + v + new string('\\', tail) + "\"";
        }

        // A folder without its last backslash, but a drive root stays "C:\", which "C:" would not mean.
        static string TrimFolder(string p)
        {
            string t = p.TrimEnd('\\');
            return t.Length == 0 || t.EndsWith(":", StringComparison.Ordinal) ? p : t;
        }

        public const string AdminHelperPrefix = "PatchVice-updater-";

        // The helper in the admin folder: PatchVice-updater-<32 hex>.exe.
        public static bool IsAdminHelperName(string name)
        {
            return name != null && Regex.IsMatch(name, "^" + AdminHelperPrefix + "[0-9a-f]{32}\\.exe$", RegexOptions.IgnoreCase);
        }

        // Where the helper is copied to. Not elevated: the work folder in the user's profile, as before. Elevated (it inherits the rights
        // of the window): the admin folder only, so nothing at the user's level can swap it or put a DLL next to it; null when that folder
        // could not be made safe (then Windows Installer is started directly).
        public static string HelperFolder(bool elevated, string workFolder, string adminFolder, bool adminFolderSafe)
        {
            if (!elevated) return workFolder;
            return adminFolderSafe && !string.IsNullOrEmpty(adminFolder) ? adminFolder : null;
        }

        static System.Diagnostics.Process StartHelper(string file, string hash, string[] reopen)
        {
            string dir = Path.GetDirectoryName(file);
            bool elevated = ShadowSafety.IsElevated();
            string folder = HelperFolder(elevated, dir, ShadowSafety.AdminFolder, elevated && ShadowSafety.PrepareAdminFolder());
            if (folder == null) throw new InvalidOperationException("No safe folder for the updater.");
            string helper;
            if (elevated)
            {
                // Earlier helpers that have ended go; one that runs cannot be deleted and stays.
                try
                {
                    foreach (string f in Directory.GetFiles(folder))
                        if (IsAdminHelperName(Path.GetFileName(f))) try { File.Delete(f); } catch (Exception) { }
                }
                catch (Exception) { }
                helper = WinPath.Combine(folder, AdminHelperPrefix + Guid.NewGuid().ToString("N") + ".exe");
            }
            else helper = WinPath.Combine(folder, "PatchVice-updater.exe");
            // The helper is a copy of the file that runs now (a copy of the window when it runs from one). It installs over the installed
            // file, AppInfo.Location, and starts that one again, never the copy.
            File.Copy(AppInfo.RunningLocation, helper, true);
            System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(helper, HelperArgs(file, hash, AppInfo.Location, System.Diagnostics.Process.GetCurrentProcess().Id, reopen));
            psi.UseShellExecute = false;
            psi.WorkingDirectory = elevated ? folder : dir;
            // Held for reading only from the check until the helper has started: it cannot be swapped in between.
            using (FileStream held = new FileStream(helper, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                string want = ShadowRules.HashFile(AppInfo.RunningLocation);
                if (want == null || ShadowSafety.HashStream(held) != want) throw new InvalidOperationException("The updater copy was changed.");
                return System.Diagnostics.Process.Start(psi);
            }
        }

        // Starts a copy of this exe as the helper. It closes PatchVice, installs and starts it again.
        // Returns the helper, so that the caller can wait until its window is up.
        public static System.Diagnostics.Process Launch(string file, string hash, string[] reopen)
        {
            bool msi = file.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
            try
            {
                return StartHelper(file, hash, reopen);
            }
            catch (Exception)
            {
                if (!msi) throw;
                // Without the helper nothing holds the file while msiexec runs, so it is at least checked again first. Without the
                // helper there is no update window either, so Windows Installer shows its own progress (/passive), not nothing.
                using (FileStream held = OpenChecked(file, hash)) { }
                System.Diagnostics.ProcessStartInfo inst = new System.Diagnostics.ProcessStartInfo(
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "msiexec.exe"),
                    "/i " + Quote(file) + " /passive /norestart");
                inst.UseShellExecute = true;
                inst.Verb = "runas";
                return System.Diagnostics.Process.Start(inst);
            }
        }

        // Removes work folders of earlier updates, but not the one this copy runs from, nor one just made.
        public static void CleanUp()
        {
            Clean(UpdatesRoot);
            // Before 3.0 the folders were in Temp.
            Clean(Path.GetTempPath());
        }

        static void Clean(string root)
        {
            try
            {
                if (!Directory.Exists(root)) return;
                string mine = Path.GetDirectoryName(AppInfo.Location) ?? "";
                foreach (string d in Directory.GetDirectories(root, FolderPrefix + "*"))
                {
                    if (mine.StartsWith(d, StringComparison.OrdinalIgnoreCase)) continue;
                    if (DateTime.UtcNow - Directory.GetLastWriteTimeUtc(d) < TimeSpan.FromMinutes(10)) continue;
                    try { Directory.Delete(d, true); } catch (Exception) { }
                }
            }
            catch (Exception) { }
        }

        public static bool IsNewer(string latest, string current)
        {
            Version a, b;
            if (!TryVersion(latest, out a) || !TryVersion(current, out b)) return false;
            return a > b;
        }

        static bool TryVersion(string s, out Version v)
        {
            v = null;
            if (string.IsNullOrEmpty(s)) return false;
            Match m = Regex.Match(s, @"^\s*v?(\d+)(\.\d+){1,3}");
            return m.Success && Version.TryParse(m.Value.Trim().TrimStart('v', 'V'), out v);
        }
    }

    // The helper started with --apply-update: closes PatchVice, installs the MSI or replaces the exe, and starts PatchVice again.
    // What it does is shown in the update window, one step after the other.
    public sealed class UpdateJob
    {
        public readonly bool Msi;
        public readonly string File, Target, Hash, Version;
        public readonly int Pid;
        public readonly string[] Reopen;
        public int Result = 1;

        // Each of these can be replaced in the tests. They return what went wrong, or null.
        public Func<string> Close, Install;
        public Func<string> StartAgain;
        // Asks the user's own notifier (the tray program of Smart updates) to leave, so that it does not hold PatchVice.exe or Windows
        // Installer. It comes back by itself: the MSI starts it again for the signed-in users, and so does StartAgain.
        public Action AskNotifier;
        public Action OpenReleasePage;
        // Forgets the version the install was started for, so that the next start does not say it was installed.
        public Action ForgetExpected;

        public UpdateJob(string[] args)
        {
            // "msi" or "exe", then ":" and the hash the file was checked against.
            string kind = args[1] ?? "";
            int colon = kind.IndexOf(':');
            if (colon >= 0) { Hash = kind.Substring(colon + 1); kind = kind.Substring(0, colon); }
            Msi = kind == "msi";
            File = args[2];
            Target = args[3];
            int pid;
            int.TryParse(args[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out pid);
            Pid = pid;
            Reopen = new string[Math.Max(0, args.Length - 5)];
            Array.Copy(args, 5, Reopen, 0, Reopen.Length);
            Version = Updates.FolderVersion(File);
            Close = ClosePatchVice;
            Install = delegate { return Msi ? InstallMsi() : ReplaceExe(); };
            StartAgain = StartPatchVice;
            AskNotifier = delegate { NotifierExit.AskThisSession(); };
            OpenReleasePage = delegate { try { System.Diagnostics.Process.Start(Updates.ReleasesUrl); } catch (Exception) { } };
            ForgetExpected = delegate { Settings.Remove(Updates.ExpectedPref); };
        }

        // Where Windows Installer writes its log. msiexec runs elevated, so the log goes only to a folder that just administrators
        // can change (%ProgramData%\PatchVice\Logs); a folder the user can write could hold a link that turns the log into an
        // elevated write anywhere. Without such a folder there is no log file. Fixed per run, so the message names the same file.
        string logPath;
        bool logChosen;
        public string LogPath
        {
            get
            {
                if (!Msi) return null;
                if (!logChosen)
                {
                    logChosen = true;
                    logPath = UpdateLogRules.Choose(ProgramDataAcl.Logs, ShadowSafety.IsAdminOnly(ProgramDataAcl.Logs), DateTime.Now);
                }
                return logPath;
            }
        }

        public void Run(IUpdateProgress ui)
        {
            ui.Step(UpdateStep.Closing, UpdateSteps.Text(UpdateStep.Closing, Version, Msi));
            try { Close(); } catch (Exception) { }
            try { if (AskNotifier != null) AskNotifier(); } catch (Exception) { }
            string problem;
            while (true)
            {
                ui.Step(UpdateStep.Installing, UpdateSteps.Text(UpdateStep.Installing, Version, Msi));
                try { problem = Install(); }
                catch (Exception ex) { problem = "The update stopped: " + ex.Message; }
                if (problem == null) break;
                UpdateChoice c = ui.Failed(problem, LogPath != null && System.IO.File.Exists(LogPath) ? LogPath : null);
                if (c == UpdateChoice.Retry) continue;
                if (c == UpdateChoice.ReleasePage) OpenReleasePage();
                break;
            }
            // The person was told already: the old version that starts now must not say again that the update did not work.
            if (problem != null) try { ForgetExpected(); } catch (Exception) { }
            ui.Step(UpdateStep.Starting, UpdateSteps.Text(UpdateStep.Starting, Version, Msi));
            string again = null;
            try { again = StartAgain(); }
            catch (Exception ex) { again = "PatchVice could not start again: " + ex.Message; }
            Result = problem == null && again == null ? 0 : 1;
            if (again != null) ui.Failed(again, null);
            ui.Finish();
        }

        string ClosePatchVice()
        {
            System.Diagnostics.Process parent = null;
            try { parent = System.Diagnostics.Process.GetProcessById(Pid); } catch (Exception) { }
            if (parent != null)
                using (parent)
                {
                    bool gone = false;
                    try { gone = parent.WaitForExit(15000); } catch (Exception) { gone = true; }
                    if (!gone) CloseOrKill(parent);
                }
            CloseOthers();
            return null;
        }

        string StartPatchVice()
        {
            StringBuilder a = new StringBuilder();
            foreach (string p in Reopen) if (!string.IsNullOrEmpty(p)) a.Append(' ').Append(Updates.Quote(p));
            System.Diagnostics.ProcessStartInfo start = new System.Diagnostics.ProcessStartInfo(Target, a.ToString().Trim());
            start.UseShellExecute = false;
            start.WorkingDirectory = Path.GetDirectoryName(Target);
            System.Diagnostics.Process.Start(start);
            // The notices of Smart updates are back at once (this does nothing when they run or are not wanted).
            try { StartNotices(); } catch (Exception) { }
            return null;
        }

        // The notifier that was asked to leave: started again from the installed file. It does nothing when one runs already.
        // The notifier runs at the user's level. A helper that runs elevated (from a window run as administrator) leaves it to the MSI,
        // which starts it with the token of each signed-in user (/restartnotices).
        public static bool StartsNotices(bool msi, bool targetExists, bool elevated)
        {
            return msi && targetExists && !elevated;
        }

        void StartNotices()
        {
            if (!StartsNotices(Msi, System.IO.File.Exists(Target), ShadowSafety.IsElevated())) return;
            if (!SmartTasks.ForThisPc().Status().Notices) return;
            System.Diagnostics.ProcessStartInfo n = new System.Diagnostics.ProcessStartInfo(Target, "/notify");
            n.UseShellExecute = false;
            n.WorkingDirectory = Path.GetDirectoryName(Target);
            System.Diagnostics.Process p = System.Diagnostics.Process.Start(n);
            if (p != null) p.Dispose();
        }

        // Other windows of the same PatchVice.exe, which would keep the file in use.
        void CloseOthers()
        {
            string name = Path.GetFileNameWithoutExtension(Target);
            string full = Path.GetFullPath(Target);
            System.Diagnostics.Process[] all;
            try { all = System.Diagnostics.Process.GetProcessesByName(name); }
            catch (Exception) { return; }
            int self = System.Diagnostics.Process.GetCurrentProcess().Id;
            foreach (System.Diagnostics.Process p in all)
                using (p)
                {
                    if (p.Id == self) continue;
                    string path = null;
                    try { path = p.MainModule.FileName; } catch (Exception) { }
                    if (path == null || !string.Equals(Path.GetFullPath(path), full, StringComparison.OrdinalIgnoreCase)) continue;
                    CloseOrKill(p);
                }
        }

        static void CloseOrKill(System.Diagnostics.Process p)
        {
            try { if (p.HasExited) return; } catch (Exception) { return; }
            try { p.CloseMainWindow(); } catch (Exception) { }
            try { if (p.WaitForExit(8000)) return; } catch (Exception) { return; }
            try
            {
                p.Kill();
                p.WaitForExit(5000);
            }
            catch (Exception) { }
        }

        // What an exit code of msiexec means for the person, with the log to read. Null when it is a success.
        public static string ExitProblem(int code, string log)
        {
            if (code == 0 || code == 3010 || code == 1641) return null;
            string where = log == null ? "" : " The installer log is " + log + ".";
            if (code == 1618) return "Another installation is running. Wait until it has finished, then try again." + where;
            if (code == 1602 || code == 1223) return "The update was not installed, because the installation was cancelled." + where;
            if (code == 1638) return "A newer version of PatchVice is already installed." + where;
            return "Windows Installer stopped with code " + code + "." + where;
        }

        // /qn: Windows Installer shows no window of its own, so the only window is the update window. /l*v: its log, which is
        // named in the message when something goes wrong. Windows asks for administrator rights once.
        string InstallMsi()
        {
            string log = LogPath;
            try
            {
                System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "msiexec.exe"),
                    "/i " + Updates.Quote(File) + " /qn /norestart" + (log != null ? " /l*v " + Updates.Quote(log) : ""));
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                psi.WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden;
                // Held open for reading only until msiexec has finished, so the checked MSI is the one installed.
                using (FileStream held = Updates.OpenChecked(File, Hash))
                using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(psi))
                {
                    p.WaitForExit();
                    return ExitProblem(p.ExitCode, System.IO.File.Exists(log) ? log : null);
                }
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                return ex.NativeErrorCode == 1223 ? "The update was not installed, because administrator rights were not given." : "The installer could not start: " + ex.Message;
            }
        }

        string ReplaceExe()
        {
            Exception last = null;
            using (FileStream held = Updates.OpenChecked(File, Hash))
                for (int i = 0; i < 20; i++)
                {
                    try
                    {
                        System.IO.File.Copy(File, Target, true);
                        return null;
                    }
                    catch (Exception ex)
                    {
                        last = ex;
                        Thread.Sleep(500);
                    }
                }
            return "PatchVice could not replace " + Target + ": " + last.Message + "\r\n\r\nThe new version is in " + File + ". Copy it there yourself.";
        }
    }
}

namespace PatchVice
{
    using System;
    using System.Globalization;

    // Where the elevated msiexec of an update may write its log: only in an admin-only folder, else nowhere.
    public static class UpdateLogRules
    {
        public static string Choose(string adminLogs, bool adminLogsSafe, DateTime now)
        {
            if (!adminLogsSafe || string.IsNullOrEmpty(adminLogs)) return null;
            return WinPath.Combine(adminLogs, "PatchVice-update-" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".log");
        }
    }
}
