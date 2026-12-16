namespace PatchVice
{
    using System;
    using System.IO;
    using System.Net;

    // What a failed job says in plain words, and what to do next. Used by the result banner of every page.
    public sealed class Explained
    {
        public string Headline;
        // What to do, or empty when the headline says it all.
        public string Todo = "";
    }

    public static class JobMessages
    {
        public static Explained Explain(Exception ex)
        {
            Explained e = new Explained();
            if (ex == null) { e.Headline = "Something went wrong."; e.Todo = "Try again."; return e; }
            AggregateException agg = ex as AggregateException;
            if (agg != null && agg.InnerExceptions.Count == 1) return Explain(agg.InnerExceptions[0]);
            string msg = (ex.Message ?? "").Trim();
            if (ex is OperationCanceledException) { e.Headline = "It was cancelled."; return e; }
            if (ex is GraphException)
            {
                e.Headline = msg;
                if (((GraphException)ex).Throttled) e.Todo = "Intune is busy. Wait a minute and try again.";
                return e;
            }
            if (ex is ArgumentException || ex is PublishException)
            {
                e.Headline = msg;
                return e;
            }
            if (ex is UnauthorizedAccessException)
            {
                e.Headline = "Windows did not let PatchVice use that file or folder.";
                e.Todo = "Check that you may write there, or choose another folder. A read-only file or a protected folder (such as C:\\Program Files) can cause it.";
                return e;
            }
            if (ex is PathTooLongException)
            {
                e.Headline = "The path is too long for Windows.";
                e.Todo = "Use a shorter folder or file name, or a folder close to the drive root such as C:\\Packages.";
                return e;
            }
            if (ex is DirectoryNotFoundException || ex is FileNotFoundException)
            {
                e.Headline = msg.Length > 0 ? msg : "A file or folder was not found.";
                // A sentence of the page ("Choose the source folder.") says what to do. The text of Windows does not.
                if (msg.StartsWith("Could not find", StringComparison.OrdinalIgnoreCase) || msg.StartsWith("Unable to find", StringComparison.OrdinalIgnoreCase))
                    e.Todo = "Check that it is still there, and that the drive or share is connected.";
                return e;
            }
            IOException io = ex as IOException;
            if (io != null)
            {
                int code = io.HResult & 0xFFFF;
                if (code == 32 || code == 33)
                {
                    e.Headline = "Another program is using the file.";
                    e.Todo = "Close the program that has it open (an installer, a viewer or a virus scan can), then try again.";
                    return e;
                }
                if (code == 112 || code == 39)
                {
                    e.Headline = "There is not enough free space on the disk.";
                    e.Todo = "Free some space or choose another drive, then try again.";
                    return e;
                }
                if (code == 53 || code == 67 || code == 64)
                {
                    e.Headline = "The network share could not be reached.";
                    e.Todo = "Check that you are on the network or VPN and that the share is connected, then try again.";
                    return e;
                }
                e.Headline = msg.Length > 0 ? msg : "A file could not be read or written.";
                e.Todo = "Check the path and that nothing else is using it, then try again.";
                return e;
            }
            TimeoutException te = ex as TimeoutException;
            if (te != null)
            {
                e.Headline = "It took too long and PatchVice stopped waiting.";
                e.Todo = "Check your network or VPN and try again.";
                return e;
            }
            WebException we = ex as WebException;
            if (we != null) return ExplainWeb(we);
            System.ComponentModel.Win32Exception w32 = ex as System.ComponentModel.Win32Exception;
            if (w32 != null)
            {
                e.Headline = msg.Length > 0 ? msg : "Windows reported an error.";
                e.Todo = "Run PatchVice as an administrator if it needs to change the system, or check that the program it starts is installed.";
                return e;
            }
            if (ex is System.Management.ManagementException || ex is System.Runtime.InteropServices.COMException)
            {
                e.Headline = "The other PC did not answer.";
                e.Todo = "Check that it is on, on the network, and that you have admin rights on it. The firewall must allow remote management.";
                return e;
            }
            if (ex is InvalidOperationException || ex is NotSupportedException || ex is FormatException)
            {
                e.Headline = msg.Length > 0 ? msg : "That did not work.";
                return e;
            }
            e.Headline = msg.Length > 0 ? msg : "Something went wrong.";
            e.Todo = "Try again. If it keeps happening, copy the lines from the Activity panel and send them with Feedback.";
            return e;
        }

        static Explained ExplainWeb(WebException we)
        {
            Explained e = new Explained();
            HttpWebResponse r = we.Response as HttpWebResponse;
            if (r != null)
            {
                int s = (int)r.StatusCode;
                if (s == 401 || s == 403)
                {
                    e.Headline = "The server did not accept the sign-in or the permission (HTTP " + s + ").";
                    e.Todo = "Sign in again, and check that your account may do this.";
                }
                else if (s == 404)
                {
                    e.Headline = "The server does not have that file or page (HTTP 404).";
                    e.Todo = "The address may have changed. Check it, or try again later.";
                }
                else if (s == 429 || s == 503)
                {
                    e.Headline = "The server is busy (HTTP " + s + ").";
                    e.Todo = "Wait a minute and try again.";
                }
                else
                {
                    e.Headline = "The server answered with an error (HTTP " + s + ").";
                    e.Todo = "Try again later.";
                }
                return e;
            }
            switch (we.Status)
            {
                case WebExceptionStatus.Timeout:
                    e.Headline = "The server took too long to answer.";
                    e.Todo = "Check your network or VPN and try again.";
                    break;
                case WebExceptionStatus.NameResolutionFailure:
                    e.Headline = "The server name could not be found.";
                    e.Todo = "Check your network connection and DNS, then try again.";
                    break;
                case WebExceptionStatus.TrustFailure:
                case WebExceptionStatus.SecureChannelFailure:
                    e.Headline = "PatchVice could not make a secure connection.";
                    e.Todo = "A proxy or firewall that inspects traffic can cause it. Check the date of the PC, then try again.";
                    break;
                default:
                    e.Headline = "PatchVice could not reach the server.";
                    e.Todo = "Check your network, proxy or VPN and try again.";
                    break;
            }
            return e;
        }
    }
}
