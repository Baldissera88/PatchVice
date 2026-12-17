namespace PatchVice
{
    using System;
    using System.IO;
    using System.Windows.Forms;

    // The window runs from a copy (see AppShadow.cs). Once a minute it looks at the installed PatchVice.exe: a new version that is
    // installed while the window is open shows a note and a button on the Home card; the installed file gone shows that the window can
    // only be closed. The window never closes by itself.
    public sealed partial class MainForm
    {
        AppVersionWatch appWatch;
        System.Windows.Forms.Timer appWatchTimer;
        UpdateNote restartNote;
        bool restartAfterClose;
        string restartPage;
        string[] restartPaths = new string[0];

        // Starts the watch when this window runs from a copy of the installed file.
        void StartAppWatch()
        {
            if (IsShot) return;
            string running = AppInfo.RunningLocation;
            VersionGlue.FromCopy = ShadowRules.IsRunningCopy(running) && !string.IsNullOrEmpty(AppInfo.OriginOverride);
            VersionGlue.RestartNow = delegate { SafeInvoke(RestartForNewVersion); };
            VersionGlue.RaiseChanged();
            if (!VersionGlue.FromCopy) return;
            appWatch = new AppVersionWatch(NotifyProbe.VersionOf(running));
            appWatchTimer = new System.Windows.Forms.Timer();
            appWatchTimer.Interval = AppVersionWatch.EverySeconds * 1000;
            appWatchTimer.Tick += Safe.Wrap(delegate { WatchInstalledFile(); });
            appWatchTimer.Start();
        }

        void WatchInstalledFile()
        {
            if (appWatch == null || IsDisposed || closing) return;
            if (!appWatch.Check(DateTime.Now, NotifyProbe.Read(AppInfo.Location))) return;
            ShowInstallState();
        }

        void ShowInstallState()
        {
            VersionGlue.RestartTo = appWatch.State == AppInstallState.NewVersion ? appWatch.NewVersion : "";
            VersionGlue.Uninstalled = appWatch.State == AppInstallState.Uninstalled;
            VersionGlue.RaiseChanged();
            if (appWatch.State == AppInstallState.Current)
            {
                activity.PriorityOn = false;
                activity.PlaceNotice();
                return;
            }
            if (restartNote == null)
            {
                restartNote = new UpdateNote();
                restartNote.ActionClicked += Safe.Wrap(delegate { RestartForNewVersion(); });
                activity.SetPriorityNotice(restartNote);
                restartNote.ApplyTheme(theme);
            }
            bool uninstalled = appWatch.State == AppInstallState.Uninstalled;
            string text = uninstalled ? AppRestartRules.UninstalledText : AppRestartRules.NewVersionText(appWatch.NewVersion);
            restartNote.Say(text, uninstalled ? null : AppRestartRules.ButtonText);
            activity.PriorityOn = true;
            activity.PlaceNotice();
            // The strip note is hidden while the Activity panel is open: the line is in the panel too.
            Note(text);
        }

        // Closes (with the usual questions about unsaved work and a task that still runs), then starts the installed PatchVice.exe on the
        // page that was open. Nothing starts when the person answers Keep working.
        void RestartForNewVersion()
        {
            if (appWatch == null || appWatch.State != AppInstallState.NewVersion || installingUpdate) return;
            restartPage = active != null ? active.Id : null;
            restartPaths = string.IsNullOrEmpty(lastFilePath) ? new string[0] : new string[] { lastFilePath };
            restartAfterClose = true;
            Close();
            restartAfterClose = false;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (appWatchTimer != null) { appWatchTimer.Stop(); appWatchTimer.Dispose(); appWatchTimer = null; }
            if (appWatch == null || IsShot) return;
            try
            {
                if (restartAfterClose) AppRestartRules.Start(File.Exists, AppShadow.StartProcess, AppInfo.Location, restartPage, restartPaths);
                else if (appWatch.State == AppInstallState.Uninstalled) ShadowCleanup.AfterUninstallHere();
            }
            catch (Exception) { }
        }
    }
}
