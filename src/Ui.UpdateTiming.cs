namespace PatchVice
{
    using System;
    using System.IO;
    using System.Threading;

    public sealed partial class MainForm
    {
        // 1.5.1: after an update from inside PatchVice, says in Activity how long it took and which steps took longest. The line goes
        // along with a problem report, as the other Activity lines do.
        void NoteUpdateTiming()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                string other = Path.GetDirectoryName(Updates.UpdatesRoot);
                string text = UpdateTiming.AfterUpdate(ProgramDataAcl.Logs, other, DateTime.UtcNow);
                if (text != null) SafeInvoke(delegate { Log(text); });
            });
        }
    }
}
