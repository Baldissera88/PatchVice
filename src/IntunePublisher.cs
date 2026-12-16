namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Diagnostics;
    using System.IO;
    using System.Text;
    using System.Threading;

    // What one run of an outside program gave.
    public sealed class RunResult
    {
        public bool Started;
        public bool TimedOut;
        public int ExitCode;
        public string Output = "";
        public string Error = "";
        public string StartError;
    }

    // Runs a program and reads what it writes without ever waiting for it for ever: output and errors are read on their own
    // threads, the wait has a limit, and on a timeout the program and everything it started are stopped.
    public static class ProcessRunner
    {
        // More than this of one stream is read and thrown away.
        public const int MaxChars = 1024 * 1024;

        // The Windows PowerShell of this PC by its full path, so no program of the same name in the application folder or the
        // current folder runs instead. A 32-bit process on 64-bit Windows reaches the 64-bit one through Sysnative.
        public static string WindowsPowerShell(bool is64BitOs, bool is64BitProcess, string systemDirectory, string windowsDirectory)
        {
            string tail = @"WindowsPowerShell\v1.0\powershell.exe";
            if (is64BitOs && !is64BitProcess && !string.IsNullOrEmpty(windowsDirectory))
                return Path.Combine(Path.Combine(windowsDirectory, "Sysnative"), tail);
            return Path.Combine(systemDirectory ?? "", tail);
        }

        public static string WindowsPowerShell()
        {
            string win = Environment.GetEnvironmentVariable("SystemRoot");
            if (string.IsNullOrEmpty(win)) win = Environment.GetEnvironmentVariable("windir");
            return WindowsPowerShell(Environment.Is64BitOperatingSystem, Environment.Is64BitProcess, Environment.SystemDirectory, win);
        }

        public static RunResult Run(string exe, string arguments, int timeoutMs)
        {
            RunResult result = new RunResult();
            ProcessStartInfo psi = new ProcessStartInfo(exe, arguments);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.RedirectStandardInput = false;
            Process pr;
            try { pr = Process.Start(psi); }
            catch (Exception ex) { result.StartError = ex.Message; return result; }
            if (pr == null) { result.StartError = "The program did not start."; return result; }
            using (pr)
            {
                result.Started = true;
                StringBuilder o = new StringBuilder();
                StringBuilder e = new StringBuilder();
                Thread to = Reader(pr.StandardOutput, o);
                Thread te = Reader(pr.StandardError, e);
                if (!pr.WaitForExit(timeoutMs))
                {
                    result.TimedOut = true;
                    KillTree(pr);
                    try { pr.WaitForExit(5000); } catch (Exception) { }
                }
                else
                {
                    try { result.ExitCode = pr.ExitCode; } catch (Exception) { }
                }
                // The readers end when the program has closed its streams. A program that started others which keep them open
                // cannot hold this up for more than a few seconds.
                to.Join(3000);
                te.Join(3000);
                lock (o) result.Output = o.ToString();
                lock (e) result.Error = e.ToString();
            }
            return result;
        }

        static Thread Reader(StreamReader r, StringBuilder into)
        {
            Thread t = new Thread(delegate ()
            {
                try
                {
                    char[] buf = new char[4096];
                    int n;
                    while ((n = r.Read(buf, 0, buf.Length)) > 0)
                        lock (into) if (into.Length < MaxChars) into.Append(buf, 0, Math.Min(n, MaxChars - into.Length));
                }
                catch (Exception) { }
            });
            t.IsBackground = true;
            t.Start();
            return t;
        }

        // Stops the program and the programs it started.
        public static void KillTree(Process pr)
        {
            int id;
            try { id = pr.Id; } catch (Exception) { return; }
            try
            {
                if (Path.DirectorySeparatorChar == '\\')
                {
                    ProcessStartInfo k = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskkill.exe"), "/PID " + id.ToString(CultureInfo.InvariantCulture) + " /T /F");
                    k.UseShellExecute = false;
                    k.CreateNoWindow = true;
                    using (Process kp = Process.Start(k)) { if (kp != null) kp.WaitForExit(10000); }
                }
                else
                {
                    ProcessStartInfo k = new ProcessStartInfo("pkill", "-KILL -P " + id.ToString(CultureInfo.InvariantCulture));
                    k.UseShellExecute = false;
                    k.CreateNoWindow = true;
                    using (Process kp = Process.Start(k)) { if (kp != null) kp.WaitForExit(10000); }
                }
            }
            catch (Exception) { }
            try { if (!pr.HasExited) pr.Kill(); } catch (Exception) { }
        }
    }

    public enum PublishStep
    {
        CreateApp, CreateContentVersion, CreateFile, WaitUploadUri, Upload, Commit, WaitCommit, SetContentVersion, UpdateApp, Assign, Supersede, Done
    }

    public enum PublishStepState { Pending, Running, Done, Skipped, Failed }

    // What to publish and how.
    public sealed class PublishRequest
    {
        public AppPackage Package;
        public IntuneWinInfo Info;
        // HandoffActions.PublishNew, PublishUpdate or PublishSupersede
        public string Mode = HandoffActions.PublishNew;
        // The app to update or to supersede
        public string TargetAppId;
        // update or replace
        public string SupersedenceType = "update";
        // Send Package.Assignments after the upload
        public bool Assign;
    }

    // A publish that stopped. Message is a plain sentence for the person.
    public sealed class PublishException : Exception
    {
        public readonly PublishStep Step;
        // The id of the app in Intune when there is one.
        public readonly string AppId;
        // The app was made by this publish (new or supersede), so the page can offer to delete it.
        public readonly bool CanDelete;
        public readonly bool Cancelled;

        public PublishException(PublishStep step, string message, string appId, bool canDelete, bool cancelled) : base(message)
        {
            Step = step;
            AppId = appId;
            CanDelete = canDelete;
            Cancelled = cancelled;
        }
    }

    // The publish flow of Publish to Intune: create the app, put the file in Azure storage in blocks, commit it and point the
    // app at the content. Graph, the blob transport, the clock and the sleep are given in, so tests run without a network.
    public sealed class IntunePublisher
    {
        public const int BlockSize = 6 * 1024 * 1024;
        // The SAS address of the upload is renewed when it is this old.
        public static readonly TimeSpan SasLifetime = TimeSpan.FromMinutes(7);
        public const int UploadUriPollMs = 2000;
        public static readonly TimeSpan UploadUriMax = TimeSpan.FromMinutes(5);
        public const int CommitPollMs = 5000;
        public static readonly TimeSpan CommitMax = TimeSpan.FromMinutes(15);
        public static readonly TimeSpan PublishedMax = TimeSpan.FromMinutes(2);
        // Waits before the three more tries of a block that failed.
        public static readonly int[] BlockRetryWaitsMs = { 2000, 4000, 8000 };

        readonly IGraphClient graph;
        readonly IBlobTransport blob;
        readonly Func<DateTime> clock;
        readonly Action<int> sleep;

        PublishStep step = PublishStep.CreateApp;
        string mode;
        string createdAppId;
        string targetAppId;
        IJob job;
        CancellationToken cancel;

        // Tells the progress view which step changed to which state.
        public Action<PublishStep, PublishStepState> StepChanged;
        // Opens the encrypted content. Tests replace it; the default reads the .intunewin.
        public Func<IntuneWinInfo, Stream> ContentOpener;

        public IntunePublisher(IGraphClient graph, IBlobTransport blob, Func<DateTime> clock, Action<int> sleep)
        {
            if (graph == null) throw new ArgumentNullException("graph");
            if (blob == null) throw new ArgumentNullException("blob");
            this.graph = graph;
            this.blob = blob;
            this.clock = clock ?? new Func<DateTime>(delegate () { return DateTime.UtcNow; });
            this.sleep = sleep ?? new Action<int>(delegate (int ms) { Thread.Sleep(ms); });
            ContentOpener = delegate (IntuneWinInfo i)
            {
                long len;
                return IntuneWinFile.OpenContent(i.PackagePath, out len);
            };
        }

        // The id of the app this publish made (new and supersede), as soon as Intune answered, or null.
        public string CreatedAppId { get { return createdAppId; } }

        // The steps the progress view lists for a mode.
        public static List<PublishStep> StepsFor(string mode, bool assign)
        {
            List<PublishStep> l = new List<PublishStep>();
            l.Add(PublishStep.CreateApp);
            l.Add(PublishStep.CreateContentVersion);
            l.Add(PublishStep.CreateFile);
            l.Add(PublishStep.WaitUploadUri);
            l.Add(PublishStep.Upload);
            l.Add(PublishStep.Commit);
            l.Add(PublishStep.WaitCommit);
            if (mode == HandoffActions.PublishUpdate) l.Add(PublishStep.UpdateApp);
            else l.Add(PublishStep.SetContentVersion);
            if (mode == HandoffActions.PublishSupersede) l.Add(PublishStep.Supersede);
            if (assign) l.Add(PublishStep.Assign);
            l.Add(PublishStep.Done);
            return l;
        }

        public static string StepTitle(PublishStep s, string mode)
        {
            switch (s)
            {
                case PublishStep.CreateApp: return mode == HandoffActions.PublishUpdate ? "Read the app" : "Create the app";
                case PublishStep.CreateContentVersion: return "Start a content version";
                case PublishStep.CreateFile: return "Add the file";
                case PublishStep.WaitUploadUri: return "Get the upload address";
                case PublishStep.Upload: return "Upload the file";
                case PublishStep.Commit: return "Commit the file";
                case PublishStep.WaitCommit: return "Wait for Intune to process the file";
                case PublishStep.SetContentVersion: return "Point the app at the file";
                case PublishStep.UpdateApp: return "Update the app";
                case PublishStep.Assign: return "Assign the app";
                case PublishStep.Supersede: return "Set the app it supersedes";
            }
            return "Done";
        }

        public PublishResult Publish(PublishRequest r, IJob job)
        {
            if (r == null || r.Package == null) throw new ArgumentException("There is nothing to publish.");
            bool isNew = r.Mode == HandoffActions.PublishNew;
            bool isUpdate = r.Mode == HandoffActions.PublishUpdate;
            bool isSupersede = r.Mode == HandoffActions.PublishSupersede;
            if (!isNew && !isUpdate && !isSupersede) throw new ArgumentException("The publish mode is not known.");
            if ((isUpdate || isSupersede) && !Guids.IsGuid(r.TargetAppId)) throw new ArgumentException("Choose the app in Intune first.");
            List<string> problems = IntuneAppJson.Problems(r.Package, r.Info);
            if (problems.Count > 0) throw new ArgumentException(problems[0]);

            this.job = job ?? new NoJob();
            this.cancel = this.job.Cancel;
            this.mode = r.Mode;
            this.createdAppId = null;
            this.targetAppId = isUpdate ? r.TargetAppId : null;
            this.step = PublishStep.CreateApp;
            try
            {
                return Run(r);
            }
            catch (PublishException)
            {
                MarkFailed();
                Usage.Count(UsageCounters.PublishFailed);
                throw;
            }
            catch (OperationCanceledException)
            {
                MarkFailed();
                Usage.Count(UsageCounters.PublishFailed);
                throw Stopped("Publishing was cancelled.", true);
            }
            catch (GraphException ex)
            {
                MarkFailed();
                Usage.Count(UsageCounters.PublishFailed);
                throw Stopped(ex.Message, false);
            }
            catch (Exception ex)
            {
                MarkFailed();
                Usage.Count(UsageCounters.PublishFailed);
                throw Stopped(StepTitle(step, mode) + " failed: " + GraphErrors.Sentence(ex), false);
            }
        }

        // Deletes the app that a failed or cancelled publish made.
        public void DeleteApp(string appId)
        {
            new IntuneApps(graph).DeleteApp(appId, CancellationToken.None);
        }

        // ---------- the flow ----------

        PublishResult Run(PublishRequest r)
        {
            AppPackage p = r.Package;
            IntuneWinInfo info = r.Info;
            bool isUpdate = r.Mode == HandoffActions.PublishUpdate;
            bool isSupersede = r.Mode == HandoffActions.PublishSupersede;
            bool assign = r.Assign && p.Assignments != null && p.Assignments.Count > 0;
            string appId;
            string cv;

            // 1. The app
            Begin(PublishStep.CreateApp, 0, isUpdate ? "Reading the app in Intune" : "Creating the app in Intune");
            if (isUpdate)
            {
                appId = r.TargetAppId;
                GraphResponse g = Call("GET", IntuneAppJson.AppUrl(appId), null, "read the app", true);
                string type = g.Json == null ? null : Json.Text(Json.Get(g.Json, "@odata.type"));
                if (!string.Equals(type, IntuneAppJson.AppType, StringComparison.OrdinalIgnoreCase))
                    throw Stopped("That app is not a Win32 app, so PatchVice cannot update it. Choose another app.", false);
            }
            else
            {
                if (isSupersede) Call("GET", IntuneAppJson.AppUrl(r.TargetAppId) + "?$select=id", null, "find the app to supersede", true);
                GraphResponse g = Call("POST", IntuneAppJson.AppsUrl, IntuneAppJson.ForCreate(p, info), "create the app", false);
                appId = g.Json == null ? null : Json.Text(Json.Get(g.Json, "id"));
                if (string.IsNullOrEmpty(appId)) throw Stopped("Intune did not return an id for the new app.", false);
                createdAppId = appId;
                job.Log("The app was created in Intune.");
            }
            End(PublishStep.CreateApp);

            // 2. The content version
            Begin(PublishStep.CreateContentVersion, 4, "Starting a content version");
            GraphResponse cvr = Call("POST", IntuneAppJson.ContentVersionsUrl(appId), "{}", "start a content version", isUpdate);
            cv = cvr.Json == null ? null : Json.Text(Json.Get(cvr.Json, "id"));
            if (string.IsNullOrEmpty(cv)) throw Stopped("Intune did not return a content version.", false);
            End(PublishStep.CreateContentVersion);

            // 3. The file entry
            Begin(PublishStep.CreateFile, 6, "Adding the file entry");
            GraphResponse fr = Call("POST", IntuneAppJson.FilesUrl(appId, cv), IntuneAppJson.ContentFile(info), "add the file", isUpdate);
            string fileId = fr.Json == null ? null : Json.Text(Json.Get(fr.Json, "id"));
            if (string.IsNullOrEmpty(fileId)) throw Stopped("Intune did not return an id for the file.", false);
            string fileUrl = IntuneAppJson.FileUrl(appId, cv, fileId);
            End(PublishStep.CreateFile);

            // 4. The upload address
            Begin(PublishStep.WaitUploadUri, 8, "Waiting for the upload address");
            Dictionary<string, object> file = WaitState(fileUrl, "azureStorageUriRequestSuccess", new string[] { "azureStorageUriRequestFailed", "azureStorageUriRequestTimedOut" },
                UploadUriPollMs, UploadUriMax, "the upload address", isUpdate);
            string sas = SasFrom(file);
            DateTime issued = clock();
            End(PublishStep.WaitUploadUri);

            // 5. The upload
            Begin(PublishStep.Upload, 10, "Uploading the file");
            Upload(info, fileUrl, ref sas, ref issued, isUpdate);
            End(PublishStep.Upload);

            // 6. Commit
            Begin(PublishStep.Commit, 92, "Committing the file");
            Call("POST", fileUrl + "/commit", IntuneAppJson.Commit(info), "commit the file", isUpdate);
            End(PublishStep.Commit);
            Begin(PublishStep.WaitCommit, 93, "Waiting for Intune to process the file");
            WaitState(fileUrl, "commitFileSuccess", new string[] { "commitFileFailed", "commitFileTimedOut" }, CommitPollMs, CommitMax, "the file", isUpdate);
            End(PublishStep.WaitCommit);

            // 7. Point the app at the content
            if (isUpdate)
            {
                Begin(PublishStep.UpdateApp, 96, "Updating the app");
                Call("PATCH", IntuneAppJson.AppUrl(appId), IntuneAppJson.ForUpdate(p, info, cv), "update the app", true);
                End(PublishStep.UpdateApp);
            }
            else
            {
                Begin(PublishStep.SetContentVersion, 96, "Pointing the app at the file");
                Call("PATCH", IntuneAppJson.AppUrl(appId), IntuneAppJson.CommittedContentVersion(cv), "point the app at the file", false);
                End(PublishStep.SetContentVersion);
            }

            // 8. Supersede
            if (isSupersede)
            {
                Begin(PublishStep.Supersede, 97, "Setting the app it supersedes");
                Call("POST", IntuneAppJson.AppUrl(appId) + "/updateRelationships", IntuneAppJson.Supersede(r.TargetAppId, r.SupersedenceType), "set the app it supersedes", false);
                End(PublishStep.Supersede);
            }

            // 9. Assignments
            if (assign)
            {
                Begin(PublishStep.Assign, 98, "Assigning the app");
                WaitPublished(appId);
                List<Dictionary<string, object>> existing = null;
                if (isUpdate)
                {
                    existing = new List<Dictionary<string, object>>();
                    string url = IntuneAppJson.AppUrl(appId) + "/assignments";
                    GraphResponse ar = Call("GET", url, null, "read the assignments", true);
                    List<object> value = ar.Json == null ? null : Json.Get(ar.Json, "value") as List<object>;
                    if (value != null)
                        foreach (object o in value)
                        {
                            Dictionary<string, object> d = o as Dictionary<string, object>;
                            if (d != null) existing.Add(d);
                        }
                }
                Call("POST", IntuneAppJson.AppUrl(appId) + "/assign", IntuneAppJson.Assign(p.Assignments, existing), "assign the app", isUpdate);
                End(PublishStep.Assign);
            }
            else if (r.Assign) Report(PublishStep.Assign, PublishStepState.Skipped);

            Begin(PublishStep.Done, 100, "Done");
            End(PublishStep.Done);

            PublishResult res = new PublishResult();
            res.Package = p.Clone();
            res.Package.IntuneAppId = appId;
            res.Package.TenantId = graph.TenantId;
            res.TenantId = graph.TenantId;
            res.AppId = appId;
            res.ContentVersion = cv;
            res.SupersededAppId = isSupersede ? r.TargetAppId : null;
            res.Mode = r.Mode;
            res.Utc = clock();

            Usage.Count(isUpdate ? UsageCounters.PublishUpdate : isSupersede ? UsageCounters.PublishSupersede : UsageCounters.PublishNew);
            if (assign) Usage.Count(UsageCounters.PublishAssign);
            AppEvents.RaisePublished(res);
            return res;
        }

        // ---------- upload ----------

        void Upload(IntuneWinInfo info, string fileUrl, ref string sas, ref DateTime issued, bool existingApp)
        {
            long total = info.EncryptedSize;
            long sent = 0;
            List<string> ids = new List<string>();
            byte[] buffer = new byte[BlockSize];
            using (Stream content = ContentOpener(info))
            {
                while (true)
                {
                    int n = Fill(content, buffer);
                    if (n == 0) break;
                    string id = HttpBlobTransport.BlockId(ids.Count);
                    PutBlock(fileUrl, ref sas, ref issued, id, buffer, n, ids.Count, existingApp);
                    ids.Add(id);
                    sent += n;
                    int pct = total > 0 ? (int)Math.Min(80L, sent * 80L / total) : 0;
                    job.Progress(10 + pct, "Uploading " + Megabytes(sent) + " of " + Megabytes(total));
                }
            }
            if (ids.Count == 0 || sent != total)
                throw Stopped("The package file is not the size that Detection.xml says (" + sent.ToString(CultureInfo.InvariantCulture) + " of " + total.ToString(CultureInfo.InvariantCulture) + " bytes). Make the .intunewin again.", false);
            PutBlockList(fileUrl, ref sas, ref issued, ids, existingApp);
        }

        static int Fill(Stream s, byte[] buffer)
        {
            int got = 0;
            while (got < buffer.Length)
            {
                int n = s.Read(buffer, got, buffer.Length - got);
                if (n <= 0) break;
                got += n;
            }
            return got;
        }

        void PutBlock(string fileUrl, ref string sas, ref DateTime issued, string id, byte[] buffer, int count, int index, bool existingApp)
        {
            int attempt = 0;
            bool renewedFor403 = false;
            while (true)
            {
                CheckCancel();
                RenewIfOld(fileUrl, ref sas, ref issued, existingApp);
                int status = 0;
                try { status = blob.PutBlock(sas, id, buffer, count, cancel); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { job.Log("Block " + (index + 1).ToString(CultureInfo.InvariantCulture) + ": " + GraphErrors.Sentence(ex)); }
                if (status == 201 || status == 200) return;
                if (status == 403 && !renewedFor403)
                {
                    renewedFor403 = true;
                    job.Log("The storage refused the upload address. Asking Intune for a new one.");
                    Renew(fileUrl, ref sas, ref issued, existingApp);
                    continue;
                }
                bool transient = status == 0 || status >= 500 || status == 408 || status == 429;
                if (!transient || attempt >= BlockRetryWaitsMs.Length)
                    throw Stopped("The upload of block " + (index + 1).ToString(CultureInfo.InvariantCulture) + " failed (" + (status == 0 ? "no answer from the storage host" : "HTTP " + status.ToString(CultureInfo.InvariantCulture)) + "). " +
                        (status == 0 ? NetSafety.Unreachable("the Azure storage host") : "Try again."), false);
                job.Log("Block " + (index + 1).ToString(CultureInfo.InvariantCulture) + " failed (" + (status == 0 ? "no answer" : "HTTP " + status.ToString(CultureInfo.InvariantCulture)) + "). Trying again in " + (BlockRetryWaitsMs[attempt] / 1000).ToString(CultureInfo.InvariantCulture) + " s.");
                Wait(BlockRetryWaitsMs[attempt]);
                attempt++;
            }
        }

        void PutBlockList(string fileUrl, ref string sas, ref DateTime issued, List<string> ids, bool existingApp)
        {
            int attempt = 0;
            bool renewedFor403 = false;
            while (true)
            {
                CheckCancel();
                RenewIfOld(fileUrl, ref sas, ref issued, existingApp);
                int status = 0;
                try { status = blob.PutBlockList(sas, ids, cancel); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { job.Log("Block list: " + GraphErrors.Sentence(ex)); }
                if (status == 201 || status == 200) return;
                if (status == 403 && !renewedFor403)
                {
                    renewedFor403 = true;
                    Renew(fileUrl, ref sas, ref issued, existingApp);
                    continue;
                }
                bool transient = status == 0 || status >= 500 || status == 408 || status == 429;
                if (!transient || attempt >= BlockRetryWaitsMs.Length)
                    throw Stopped("The storage did not accept the list of blocks (" + (status == 0 ? "no answer" : "HTTP " + status.ToString(CultureInfo.InvariantCulture)) + "). Try again.", false);
                Wait(BlockRetryWaitsMs[attempt]);
                attempt++;
            }
        }

        void RenewIfOld(string fileUrl, ref string sas, ref DateTime issued, bool existingApp)
        {
            if (clock() - issued >= SasLifetime) Renew(fileUrl, ref sas, ref issued, existingApp);
        }

        void Renew(string fileUrl, ref string sas, ref DateTime issued, bool existingApp)
        {
            job.Log("Asking Intune for a new upload address.");
            Call("POST", fileUrl + "/renewUpload", "{}", "renew the upload address", existingApp);
            Dictionary<string, object> file = WaitState(fileUrl, "azureStorageUriRenewalSuccess", new string[] { "azureStorageUriRenewalFailed", "azureStorageUriRenewalTimedOut" },
                UploadUriPollMs, UploadUriMax, "the new upload address", existingApp);
            sas = SasFrom(file);
            issued = clock();
        }

        string SasFrom(Dictionary<string, object> file)
        {
            string sas = Json.Text(Json.Get(file, "azureStorageUri"));
            if (string.IsNullOrEmpty(sas)) throw Stopped("Intune gave no upload address for the file.", false);
            if (!NetSafety.IsBlobUrl(sas)) throw Stopped("The upload address Intune gave is not an Azure storage address (https and *.blob.core.windows.net). PatchVice does not send the file there.", false);
            return sas;
        }

        // ---------- waiting ----------

        // Asks for the file entry until its uploadState is the wanted one. A failed state stops with an error, a timeout too.
        Dictionary<string, object> WaitState(string fileUrl, string wanted, string[] failed, int pollMs, TimeSpan max, string what, bool existingApp)
        {
            DateTime start = clock();
            string last = null;
            while (true)
            {
                CheckCancel();
                GraphResponse g = Call("GET", fileUrl, null, "read the file state", existingApp);
                string state = g.Json == null ? null : Json.Text(Json.Get(g.Json, "uploadState"));
                if (string.Equals(state, wanted, StringComparison.OrdinalIgnoreCase)) return g.Json;
                if (state != null)
                {
                    foreach (string f in failed)
                        if (string.Equals(state, f, StringComparison.OrdinalIgnoreCase))
                            throw Stopped(FailedText(state, what), false);
                    if (string.Equals(state, "error", StringComparison.OrdinalIgnoreCase))
                        throw Stopped("Intune reported an error for the file while waiting for " + what + " (error).", false);
                    if (state != last) { job.Log("File state: " + state); last = state; }
                }
                if (clock() - start >= max)
                    throw Stopped("Intune did not finish " + what + " in " + ((int)max.TotalMinutes).ToString(CultureInfo.InvariantCulture) + " minutes (state " + (state ?? "unknown") + "). Try again later.", false);
                Wait(pollMs);
            }
        }

        static string FailedText(string state, string what)
        {
            if (state.StartsWith("commitFile", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(state, "commitFileFailed", StringComparison.OrdinalIgnoreCase))
                    return "Intune could not accept the uploaded file: its content does not match the encryption data of the package (commitFileFailed). Make the .intunewin again and publish again.";
                return "Intune did not finish processing the uploaded file in time (" + state + "). Try again.";
            }
            if (state.IndexOf("TimedOut", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Intune took too long to give " + what + " (" + state + "). Try again.";
            return "Intune could not give " + what + " (" + state + "). Try again.";
        }

        // The app cannot be assigned before it is published. Waits a little for it, and tries the assignment anyway after that.
        void WaitPublished(string appId)
        {
            DateTime start = clock();
            while (true)
            {
                CheckCancel();
                GraphResponse g = SendRaw("GET", IntuneAppJson.AppUrl(appId) + "?$select=publishingState", null);
                string state = g.Ok && g.Json != null ? Json.Text(Json.Get(g.Json, "publishingState")) : null;
                if (state == null || string.Equals(state, "published", StringComparison.OrdinalIgnoreCase)) return;
                if (clock() - start >= PublishedMax) return;
                Wait(UploadUriPollMs);
            }
        }

        void Wait(int ms)
        {
            sleep(ms);
            CheckCancel();
        }

        // ---------- Graph calls ----------

        GraphResponse SendRaw(string method, string url, string body)
        {
            return graph.Send(method, url, body, null, cancel);
        }

        // One call. Any 2xx is success. Anything else stops the publish with a plain sentence.
        GraphResponse Call(string method, string url, string body, string what, bool existingApp)
        {
            CheckCancel();
            GraphResponse g = SendRaw(method, url, body);
            if (g.Ok) return g;
            string service = GraphErrors.ServiceMessage(g);
            if (g.Status == 404 && existingApp)
                throw Stopped("The app is no longer in Intune. Choose another app or publish a new one.", false);
            if (g.Status == 400 && body != null) job.Log("Request body: " + IntuneAppJson.Redact(body));
            if (g.RequestId != null) job.Log("Intune request id: " + g.RequestId);
            throw Stopped(GraphErrors.Explain(g.Status, service, what, SignInConfig.AppsPermission), false);
        }

        // ---------- steps and errors ----------

        void Begin(PublishStep s, int percent, string text)
        {
            step = s;
            if (s != PublishStep.Done) CheckCancel();
            Report(s, PublishStepState.Running);
            job.Progress(percent, text);
        }

        void End(PublishStep s)
        {
            Report(s, PublishStepState.Done);
        }

        void Report(PublishStep s, PublishStepState state)
        {
            Action<PublishStep, PublishStepState> h = StepChanged;
            if (h == null) return;
            try { h(s, state); }
            catch (Exception) { }
        }

        void MarkFailed()
        {
            Report(step, PublishStepState.Failed);
        }

        void CheckCancel()
        {
            if (cancel.IsCancellationRequested) throw new OperationCanceledException(cancel);
        }

        // The app can be deleted when this publish made it: new and supersede.
        PublishException Stopped(string message, bool cancelled)
        {
            bool made = createdAppId != null && mode != HandoffActions.PublishUpdate;
            return new PublishException(step, message, createdAppId ?? targetAppId, made, cancelled);
        }

        static string Megabytes(long bytes)
        {
            return (bytes / (1024.0 * 1024.0)).ToString("0.#", CultureInfo.InvariantCulture) + " MB";
        }

        sealed class NoJob : IJob
        {
            public CancellationToken Cancel { get { return CancellationToken.None; } }
            public void Log(string text) { }
            public void Progress(int percent, string text) { }
        }
    }
}
