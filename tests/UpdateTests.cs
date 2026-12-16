namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;

    // Updating PatchVice: the notes as they are shown, the way to GitHub, the check of a download, the steps of the update
    // window, and the scroll bar maths.
    public static class UpdateTests
    {
        sealed class RecordedUpdate : IUpdateProgress
        {
            public readonly List<string> Log = new List<string>();
            public readonly Queue<UpdateChoice> Choices = new Queue<UpdateChoice>();
            public string LastMessage, LastLog;
            public void Step(UpdateStep step, string text) { Log.Add(step.ToString()); }
            public UpdateChoice Failed(string message, string logPath)
            {
                Log.Add("Failed");
                LastMessage = message;
                LastLog = logPath;
                return Choices.Count > 0 ? Choices.Dequeue() : UpdateChoice.Close;
            }
            public void Finish() { Log.Add("Finish"); }
            public string Steps() { return string.Join(",", Log.ToArray()); }
        }

        static UpdateJob Job(bool msi, string file)
        {
            return new UpdateJob(new string[] { "--apply-update", msi ? "msi:" + new string('a', 64) : "exe", file, @"C:\Program Files\PatchVice\PatchVice.exe", "4242", @"C:\Logs\AppEnforce.log" });
        }

        public static void Run()
        {
            ScrollBarMaths();
            NotesAsShown();
            UpdateAnswerFromGitHub();
            UpdateDownloadHosts();
            UpdateStepsAndJob();
            UpdateCheckOfDownload();
        }

        static void ScrollBarMaths()
        {
            int start, length;
            T.Check(!ScrollMath.Thumb(400, 300, 300, 0, 28, out start, out length) && !ScrollMath.Thumb(0, 100, 300, 0, 28, out start, out length), "no thumb when everything is visible");
            T.Check(ScrollMath.Thumb(400, 300, 600, 0, 28, out start, out length) && start == 0 && length == 200, "the thumb is as long as the visible part of the track");
            T.Check(ScrollMath.Thumb(400, 300, 600, 300, 28, out start, out length) && start + length == 400, "the thumb ends at the end of the track when scrolled to the end");
            T.Check(ScrollMath.Thumb(400, 10, 10000, 0, 28, out start, out length) && length == 28, "the thumb is never shorter than the minimum");
            T.Check(ScrollMath.Position(400, 300, 600, 0, 200) == 0 && ScrollMath.Position(400, 300, 600, 200, 200) == 300 && ScrollMath.Position(400, 300, 600, 100, 200) == 150, "a thumb at the middle of its room is half way down the content");
            T.Check(ScrollMath.Position(400, 300, 600, 999, 200) == 300 && ScrollMath.Position(400, 300, 600, -5, 200) == 0, "a thumb dragged past the ends stops there");
        }

        const string SampleLog = "# Changelog\n\n### At a glance\n\n| Version | Highlights |\n|---|---|\n| **3.1.0** (latest) | Next |\n\n"
            + "## PatchVice 3.1.0\n\n20 December 2026.\n\n| | |\n|---|---|\n| Product code | `{AAAAAAAA-0000-0000-0000-000000000001}` |\n| Files | `PatchVice.msi` |\n\n"
            + "### New in 3.1.0\n\n- **Library**: a [guide](https://example.org/g) for `.pvapp` files.\n- Second item.\n\n"
            + "## PatchVice 3.0.1\n\n18 December 2026.\n\n### Fixed\n\n- A fix.\n\n"
            + "## PatchVice 3.0.0\n\n16 December 2026.\n\n| | |\n|---|---|\n| Product code | `{AAAAAAAA-0000-0000-0000-000000000000}` |\n\nFirst.\n";

        static void NotesAsShown()
        {
            string span = ReleaseNotes.Sections(SampleLog, "3.0.0", "3.1.0");
            List<ReleaseNotes.NoteVersion> list = ReleaseNotes.Versions(span, "3.0.1");
            string order = "";
            foreach (ReleaseNotes.NoteVersion v in list) order += v.Version + " ";
            T.Check(order == "3.1.0 3.0.1 ", "the notes after 3.0.0 split into one section for each version, newest first: " + order);
            T.Check(list.Count == 2 && list[0].Date == "20 December 2026" && list[1].Current && !list[0].Current, "each version has its date, and the one in use is marked");
            bool clean = true;
            foreach (ReleaseNotes.NoteVersion v in list)
                if (v.Body.Contains("Product code") || v.Body.StartsWith("## ", StringComparison.Ordinal) || v.Body.Contains("AAAAAAAA")) clean = false;
            T.Check(clean, "a version shows without its title, its date and the product code table");
            T.Check(list[0].Body.Contains("### New in 3.1.0") && list[0].Body.Contains("- **Library**"), "the notes keep their headings and bullets");

            List<NoteBlock> blocks = ReleaseNotes.Parse(list[0].Body);
            int heads = 0, bullets = 0, boldRuns = 0, codeRuns = 0, links = 0;
            foreach (NoteBlock b in blocks)
            {
                if (b.Kind == NoteKind.Subheading || b.Kind == NoteKind.Heading) heads++;
                if (b.Kind == NoteKind.Bullet) bullets++;
                foreach (NoteRun r in b.Runs) { if (r.Bold) boldRuns++; if (r.Code) codeRuns++; if (r.Url != null) links++; }
            }
            T.Check(heads == 1 && bullets == 2 && boldRuns == 1 && codeRuns == 1 && links == 1, "the notes read as headings, bullets, bold, code and links, without raw marks");
            bool raw = false;
            foreach (NoteBlock b in blocks)
                foreach (NoteRun r in b.Runs)
                    if ((r.Text ?? "").Contains("**") || (r.Text ?? "").Contains("](") || (r.Text ?? "").Contains("`")) raw = true;
            T.Check(!raw, "no markdown marks are left in the text that is drawn");

            string date;
            string body = ReleaseNotes.Tidy("## PatchVice 3.1.0\n\n20 December 2026.\n\n| | |\n|---|---|\n| Product code | `{X}` |\n| Files | `a` |\n\nIntro.\n\n| Key | Meaning |\n|---|---|\n| F6 | Findings |\n\n- one", out date);
            T.Check(date == "20 December 2026" && body.StartsWith("Intro.", StringComparison.Ordinal) && body.Contains("| F6 | Findings |") && !body.Contains("Product code"), "Tidy drops the title, the date and the deployment table, and keeps other tables");
            T.Check(ReleaseNotes.Tidy(null, out date) == "" && date == null, "no notes tidy to nothing");

            // The notes that are built into the program: the newest version in them is the one in use, with a date and items.
            string real = ReleaseNotes.Changelog;
            T.Check(real.Length > 0, "the changelog is built into the program");
            string cur = ReleaseNotes.Section(real, AppInfo.Version);
            T.Check(cur != null && cur.Contains("### ") && cur.Contains("- "), "What's new has a section for this version");
        }

        static void UpdateAnswerFromGitHub()
        {
            string repo = "https://github.com/Baldissera88/PatchVice/releases/download/v99.0.0/";
            string json = "{\"tag_name\":\"v99.0.0\",\"prerelease\":false,\"assets\":[{\"browser_download_url\":\"" + repo + "PatchVice.msi\"},{\"browser_download_url\":\"" + repo + "PatchVice.exe\"},{\"browser_download_url\":\"" + repo + "SHA256SUMS.txt\"}],\"body\":\"Fixed.\"}";
            UpdateInfo r = new UpdateInfo();
            Updates.Parse(json, r);
            T.Check(r.Newer && r.MsiUrl == repo + "PatchVice.msi" && r.ExeUrl == repo + "PatchVice.exe" && r.SumsUrl == repo + "SHA256SUMS.txt" && r.CanInstallWith(true) && r.CanInstallWith(false), "a release with its files can be installed from an MSI install and from a copy");
            UpdateInfo noMsi = new UpdateInfo();
            Updates.Parse(json.Replace("PatchVice.msi", "Other.msi"), noMsi);
            T.Check(!noMsi.CanInstallWith(true) && noMsi.CanInstallWith(false), "an MSI install needs the MSI, a copy needs the exe");
            UpdateInfo pre = new UpdateInfo();
            Updates.Parse("{\"tag_name\":\"v99.0.0-beta\",\"prerelease\":true}", pre);
            T.Check(pre.Prerelease && !pre.Newer, "a pre-release is not offered");
            UpdateInfo dash = new UpdateInfo();
            Updates.Parse("{\"tag_name\":\"v99.0.0-rc1\"}", dash);
            T.Check(!dash.Newer, "a tag with a suffix is not offered");
            UpdateInfo tricky = new UpdateInfo();
            Updates.Parse(json.Replace("v99.0.0/PatchVice.msi", "../x/PatchVice.msi").Replace("v99.0.0/PatchVice.exe", "v%2e/PatchVice.exe"), tricky);
            T.Check(tricky.MsiUrl == null && tricky.ExeUrl == null, "an address with a path in the tag is not taken");
            UpdateInfo other = new UpdateInfo();
            Updates.Parse(json.Replace("Baldissera88/PatchVice", "Someone/PatchVice"), other);
            T.Check(other.MsiUrl == null && other.SumsUrl == null, "files of another repository are not taken");

            Func<string> gate = Updates.Gate;
            Func<string, string> fetch = Updates.Fetch;
            bool ro = Settings.ReadOnly;
            Settings.ReadOnly = true;
            try
            {
                Updates.Gate = delegate { return null; };
                Updates.Fetch = delegate (string url) { return url == Updates.ApiUrl ? json : null; };
                UpdateInfo c = Updates.Check();
                T.Check(c.Error == null && c.Newer && c.Latest == "99.0.0", "the check asks the release address and reads the answer");
                Updates.Fetch = delegate { throw new System.Net.WebException("offline"); };
                T.Check(Updates.Check().Error == "GitHub could not be reached.", "no answer from GitHub is said in one line");
                Updates.Gate = delegate { return "No update check in Windows PE."; };
                T.Check(Updates.Check().Error == "No update check in Windows PE.", "a blocked check does not ask GitHub");
            }
            finally
            {
                Updates.Gate = gate;
                Updates.Fetch = fetch;
                Settings.ReadOnly = ro;
            }

            T.Check(Updates.NotInstalled(null, "2.2.0") == null && Updates.NotInstalled("", "2.2.0") == null, "nothing is said when no install was started");
            T.Check(Updates.NotInstalled("2.3.0", "2.3.0") == null && Updates.NotInstalled("2.3.0", "2.4.0") == null, "nothing is said when the version is the one installed or newer");
            string still = Updates.NotInstalled("2.3.0", "2.2.0");
            T.Check(still != null && still.Contains("2.3.0") && still.Contains("still PatchVice 2.2.0") && still.Contains("older version"), "an install that did not change the version says so with the likely cause");

            UpdateContext ctx = new UpdateContext();
            T.Check(UpdateGate.InstallReason(ctx) == UpdateGate.NoWindow, "nothing is installed until the window says so");
            ctx.Window = true;
            T.Check(UpdateGate.InstallReason(ctx) == null, "a normal window may install");
            ctx.Screenshot = true;
            T.Check(UpdateGate.InstallReason(ctx) == null, "a screenshot run does not matter for an install that is asked for");
            ctx.TaskSequence = true;
            T.Check(UpdateGate.InstallReason(ctx) != null && UpdateGate.InstallReason(ctx).StartsWith("It is not installed", StringComparison.Ordinal), "no install while a task sequence runs, in the words of an install");
        }

        static void UpdateDownloadHosts()
        {
            T.Check(Updates.AllowedUrl("https://api.github.com/repos/Baldissera88/PatchVice/releases/latest") && Updates.AllowedUrl("https://github.com/Baldissera88/PatchVice/releases/download/v1.0.0/PatchVice.msi") && Updates.AllowedUrl("https://objects.githubusercontent.com/x"), "GitHub's own hosts are allowed");
            T.Check(!Updates.AllowedUrl("http://github.com/x") && !Updates.AllowedUrl("https://github.com.evil.example/x") && !Updates.AllowedUrl("https://evilgithub.com/x") && !Updates.AllowedUrl("https://user@github.com/x") && !Updates.AllowedUrl("https://github.com:8443/x") && !Updates.AllowedUrl("https://127.0.0.1/x") && !Updates.AllowedUrl("") && !Updates.AllowedUrl(null) && !Updates.AllowedUrl("file:///c:/x"), "other hosts, http, ports, user names and addresses are not");
            T.Check(Updates.NextUrl("https://github.com/a/b", "https://objects.githubusercontent.com/f") == "https://objects.githubusercontent.com/f" && Updates.NextUrl("https://github.com/a/b", "/c/d") == "https://github.com/c/d", "a redirect to GitHub's storage or a path on the same host is followed");
            bool refused = false;
            try { Updates.NextUrl("https://github.com/a/b", "https://downloads.example.com/f"); } catch (System.Net.WebException) { refused = true; }
            T.Check(refused, "a redirect to another host stops the download");
            refused = false;
            try { Updates.NextUrl("https://github.com/a/b", null); } catch (System.Net.WebException) { refused = true; }
            T.Check(refused, "a redirect without an address stops the download");
            T.Check(Updates.ReadText(new MemoryStream(Encoding.UTF8.GetBytes("abc")), 10) == "abc", "a small reply is read");
            refused = false;
            try { Updates.ReadText(new MemoryStream(new byte[20]), 10); } catch (IOException) { refused = true; }
            T.Check(refused, "a reply larger than the limit is refused");
        }

        static void UpdateStepsAndJob()
        {
            T.Check(UpdateSteps.Count == 5 && UpdateSteps.Number(UpdateStep.Downloading) == 1 && UpdateSteps.Number(UpdateStep.Starting) == 5 && UpdateSteps.Counter(UpdateStep.Installing) == "Step 4 of 5", "the update has five steps, counted from 1");
            string all = "";
            foreach (UpdateStep s in Enum.GetValues(typeof(UpdateStep))) all += UpdateSteps.Text(s, "2.3.0", true) + "|";
            T.Check(all.Contains("Downloading PatchVice 2.3.0") && all.Contains("Checking the download") && all.Contains("Closing PatchVice") && all.Contains("Installing PatchVice 2.3.0. Windows asks for administrator rights.") && all.Contains("Starting PatchVice again"), "each step says what PatchVice is doing now");
            T.Check(UpdateSteps.Text(UpdateStep.Installing, "2.3.0", false) == "Replacing PatchVice.exe\u2026", "a copy says it replaces the exe");

            string dir = Path.Combine(Path.GetTempPath(), "PatchVice-update-" + "9.9.9");
            string file = Path.Combine(dir, "PatchVice.msi");
            UpdateJob j = Job(true, file);
            T.Check(j.Msi && j.Hash == new string('a', 64) && j.Pid == 4242 && j.Reopen.Length == 1 && j.Reopen[0] == @"C:\Logs\AppEnforce.log" && j.Version == "9.9.9", "the helper reads its arguments: kind, hash, file, program, process and logs to open");
            UpdateJob old = new UpdateJob(new string[] { "--apply-update", "exe", file, "C:\\x\\PatchVice.exe", "1" });
            T.Check(!old.Msi && old.Hash == null && old.Reopen.Length == 0, "the arguments without a hash still read");

            RecordedUpdate ui = new RecordedUpdate();
            string ran = "";
            j.Close = delegate { ran += "close;"; return null; };
            j.Install = delegate { ran += "install;"; return null; };
            j.StartAgain = delegate { ran += "start;"; return null; };
            j.Run(ui);
            T.Check(ui.Steps() == "Closing,Installing,Starting,Finish" && ran == "close;install;start;" && j.Result == 0, "an update closes PatchVice, installs and starts it again, one step after the other");

            j = Job(true, file);
            ui = new RecordedUpdate();
            ui.Choices.Enqueue(UpdateChoice.Retry);
            int tries = 0;
            j.Close = delegate { return null; };
            j.Install = delegate { return ++tries == 1 ? "Windows Installer stopped with code 1603." : null; };
            j.StartAgain = delegate { return null; };
            j.Run(ui);
            T.Check(ui.Steps() == "Closing,Installing,Failed,Installing,Starting,Finish" && tries == 2 && j.Result == 0 && ui.LastMessage.Contains("1603"), "Retry installs again, and PatchVice starts when it worked");

            j = Job(true, file);
            ui = new RecordedUpdate();
            ui.Choices.Enqueue(UpdateChoice.ReleasePage);
            bool page = false;
            j.Close = delegate { return null; };
            j.Install = delegate { return "The installer could not start."; };
            j.StartAgain = delegate { return null; };
            j.OpenReleasePage = delegate { page = true; };
            j.Run(ui);
            T.Check(page && ui.Steps() == "Closing,Installing,Failed,Starting,Finish" && j.Result == 1, "the release page opens, and PatchVice still starts again with the old version");

            j = Job(false, Path.Combine(dir, "PatchVice.exe"));
            ui = new RecordedUpdate();
            j.Close = delegate { return null; };
            j.Install = delegate { throw new IOException("in use"); };
            j.StartAgain = delegate { return null; };
            j.Run(ui);
            T.Check(ui.Steps() == "Closing,Installing,Failed,Starting,Finish" && ui.LastMessage.Contains("in use") && j.Result == 1, "an install that throws is shown as a failure, not as a crash");

            T.Check(UpdateJob.ExitProblem(0, null) == null && UpdateJob.ExitProblem(3010, null) == null && UpdateJob.ExitProblem(1641, null) == null, "exit codes 0, 3010 and 1641 are a success");
            string p = UpdateJob.ExitProblem(1603, @"C:\x\install.log");
            T.Check(p.Contains("1603") && p.Contains(@"C:\x\install.log"), "a failure names its code and the log of Windows Installer");
            T.Check(UpdateJob.ExitProblem(1618, null).StartsWith("Another installation is running.", StringComparison.Ordinal), "another installation running is said in words");

            string args = Updates.HelperArgs(@"C:\Users\alex\AppData\Local\PatchVice\Updates\PatchVice-update-2.3.0\PatchVice.msi", new string('B', 64), @"C:\Program Files\PatchVice\PatchVice.exe", 77, new string[] { @"C:\Logs\", @"D:\" });
            T.Check(args == "--apply-update msi:" + new string('b', 64) + " \"C:\\Users\\alex\\AppData\\Local\\PatchVice\\Updates\\PatchVice-update-2.3.0\\PatchVice.msi\" \"C:\\Program Files\\PatchVice\\PatchVice.exe\" 77 \"C:\\Logs\" \"D:\\\\\"", "the helper arguments keep their form: kind and hash, file, program, process, logs");
            string[] re = Updates.ReopenArgs(new string[] { @"C:\Packages\a.msi", "", @"\\PC-DEMO-01\C$\Packages\x.msi", "-odd.msi" });
            T.Check(re.Length == 3 && re[0] == @"C:\Packages\a.msi" && re[1].StartsWith("\\\\PC-DEMO-01") && Path.IsPathRooted(re[2]) && !re[2].StartsWith("-", StringComparison.Ordinal), "the file to open again keeps its path, and one that would read as a switch gets its folder");
            T.Check(Updates.FolderVersion(file) == "9.9.9" && Updates.FolderVersion(@"C:\x\other\PatchVice.msi") == null, "the version of an update is read from its folder");
        }

        static void UpdateCheckOfDownload()
        {
            Func<string> gate = Updates.Gate;
            Action<string, string, Action<long, long>, Func<bool>> downloader = Updates.Downloader;
            string work = null;
            try
            {
                byte[] pkg = Encoding.ASCII.GetBytes("pretend this is the new Vice app");
                string good;
                using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
                {
                    StringBuilder sb = new StringBuilder();
                    foreach (byte b in sha.ComputeHash(pkg)) sb.Append(b.ToString("x2"));
                    good = sb.ToString();
                }
                string sums = good + "  PatchVice.exe\n" + good + "  PatchVice.msi\n";
                bool tamper = false;
                bool dropSums = false;
                Updates.Gate = delegate { return null; };
                Updates.Downloader = delegate (string url, string path, Action<long, long> progress, Func<bool> cancelled)
                {
                    byte[] data = url.EndsWith("SHA256SUMS.txt") ? Encoding.ASCII.GetBytes(dropSums ? "nothing\n" : sums) : (tamper ? Encoding.ASCII.GetBytes("changed") : pkg);
                    File.WriteAllBytes(path, data);
                    if (progress != null) { progress(data.Length / 2, data.Length); progress(data.Length, data.Length); }
                };
                UpdateInfo r = new UpdateInfo();
                r.Newer = true;
                r.Latest = "99.1.0";
                r.MsiUrl = "https://github.com/Baldissera88/PatchVice/releases/download/v99.1.0/PatchVice.msi";
                r.ExeUrl = "https://github.com/Baldissera88/PatchVice/releases/download/v99.1.0/PatchVice.exe";
                r.SumsUrl = "https://github.com/Baldissera88/PatchVice/releases/download/v99.1.0/SHA256SUMS.txt";
                List<string> seen = new List<string>();
                string hash;
                string file = Updates.Prepare(r, delegate (UpdateStep s, int pct) { string t = s + (pct >= 0 ? ":" + pct : ""); if (seen.Count == 0 || seen[seen.Count - 1] != t) seen.Add(t); }, null, out hash);
                work = Path.GetDirectoryName(file);
                T.Check(File.Exists(file) && hash == good && Path.GetFileName(file) == (Updates.IsInstalled ? "PatchVice.msi" : "PatchVice.exe") && work.StartsWith(Updates.UpdatesRoot, StringComparison.OrdinalIgnoreCase), "a checked download is kept in the user's update folder and its hash is given");
                T.Check(string.Join(",", seen.ToArray()) == "Downloading:0,Downloading:50,Downloading:100,Checking", "the download reports its percent, then the check: " + string.Join(",", seen.ToArray()));

                using (FileStream held = Updates.OpenChecked(file, hash))
                {
                    bool locked = false;
                    try { File.WriteAllText(file, "x"); } catch (IOException) { locked = true; }
                    T.Check(locked, "the checked file cannot be changed while it is held for the installer");
                }
                File.WriteAllBytes(file, Encoding.ASCII.GetBytes("swapped"));
                bool swapped = false;
                try { Updates.OpenChecked(file, hash).Dispose(); } catch (InvalidOperationException ex) { swapped = ex.Message.Contains("changed after it was checked"); }
                T.Check(swapped, "a file that was swapped after the check is not installed");
                bool nohash = false;
                try { Updates.OpenChecked(file, null).Dispose(); } catch (InvalidOperationException) { nohash = true; }
                T.Check(nohash, "without a checksum nothing is installed");

                tamper = true;
                string why = null;
                try { Updates.Prepare(r, null, null, out hash); } catch (InvalidOperationException ex) { why = ex.Message; }
                T.Check(why != null && why.Contains("does not match its checksum"), "a download that does not match the checksums is refused");
                tamper = false;
                dropSums = true;
                why = null;
                try { Updates.Prepare(r, null, null, out hash); } catch (InvalidOperationException ex) { why = ex.Message; }
                T.Check(why != null && why.Contains("does not list"), "a checksum list without the file is refused");
                dropSums = false;
                Updates.Gate = delegate { return "No update check in Windows PE."; };
                why = null;
                try { Updates.Prepare(r, null, null, out hash); } catch (InvalidOperationException ex) { why = ex.Message; }
                T.Check(why == "No update check in Windows PE.", "nothing is downloaded when the device does not allow it");
            }
            finally
            {
                Updates.Gate = gate;
                Updates.Downloader = downloader;
                try { if (work != null) Directory.Delete(work, true); } catch (Exception) { }
            }
        }
    }
}
