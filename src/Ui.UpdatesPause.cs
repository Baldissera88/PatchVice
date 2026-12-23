namespace PatchVice
{
    using System;
    using System.Threading;
    using System.Windows.Forms;

    // 1.6 (P): the warning on the Updates page while a pause covers this PC. Installing by hand is not blocked.
    public sealed partial class UpdatesPage
    {
        NoticeBar pausedBar;
        bool checkingPause;

        // Tests and screenshots replace it. It runs on a worker thread.
        public Func<string> ReadPause = PausedHere.ReadThisPc;

        NoticeBar BuildPauseBar()
        {
            pausedBar = new NoticeBar("", Chips.Warn, Glyph.Info, null, null);
            pausedBar.Visible = false;
            return pausedBar;
        }

        public string PauseWarning { get; private set; }

        public void ShowPause(string message)
        {
            PauseWarning = message;
            pausedBar.Message = message;
            pausedBar.Visible = message != null;
            col.Place();
        }

        void CheckPause()
        {
            if (checkingPause || DemoMode.Active || (Host != null && Host.IsShot)) return;
            checkingPause = true;
            Func<string> read = ReadPause;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string message = null;
                try { message = read(); }
                catch (Exception) { }
                try
                {
                    if (!IsDisposed && IsHandleCreated) BeginInvoke((MethodInvoker)delegate { checkingPause = false; if (!IsDisposed) ShowPause(message); });
                    else checkingPause = false;
                }
                catch (Exception) { checkingPause = false; }
            });
        }
    }
}
