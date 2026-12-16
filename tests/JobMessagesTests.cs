namespace PatchVice.Tests
{
    using System;
    using System.IO;
    using System.Net;

    public static class JobMessagesTests
    {
        static IOException Io(int code)
        {
            return new IOException("io", unchecked((int)0x80070000) | code);
        }

        public static void Run()
        {
            Explained e = JobMessages.Explain(new UnauthorizedAccessException("Access to the path 'C:\\x' is denied."));
            T.Check(e.Headline.StartsWith("Windows did not let PatchVice", StringComparison.Ordinal), "access denied: headline");
            T.Check(e.Todo.Contains("write"), "access denied: what to do");

            e = JobMessages.Explain(Io(32));
            T.Equal("Another program is using the file.", e.Headline, "sharing violation: headline");
            T.Check(e.Todo.Contains("Close the program"), "sharing violation: what to do");
            e = JobMessages.Explain(Io(33));
            T.Equal("Another program is using the file.", e.Headline, "lock violation: headline");
            e = JobMessages.Explain(Io(112));
            T.Check(e.Headline.Contains("free space"), "disk full: headline");
            e = JobMessages.Explain(Io(53));
            T.Check(e.Headline.Contains("share"), "network path: headline");
            e = JobMessages.Explain(new IOException("something else"));
            T.Equal("something else", e.Headline, "other io: keeps the text");
            T.Check(e.Todo.Length > 0, "other io: what to do");

            e = JobMessages.Explain(new PathTooLongException());
            T.Check(e.Headline.Contains("too long"), "long path: headline");
            T.Check(e.Todo.Contains("C:\\Packages"), "long path: what to do");

            e = JobMessages.Explain(new FileNotFoundException("Could not find file 'C:\\x\\a.msi'."));
            T.Check(e.Todo.Contains("share"), "system file not found: what to do");
            e = JobMessages.Explain(new FileNotFoundException("Choose an EXE or DLL."));
            T.Equal("Choose an EXE or DLL.", e.Headline, "page sentence: kept");
            T.Equal("", e.Todo, "page sentence: nothing added");
            e = JobMessages.Explain(new DirectoryNotFoundException("Could not find a part of the path 'Z:\\p'."));
            T.Check(e.Todo.Length > 0, "directory not found: what to do");

            e = JobMessages.Explain(new ArgumentException("Choose where to save the MSI."));
            T.Equal("Choose where to save the MSI.", e.Headline, "argument: kept");
            T.Equal("", e.Todo, "argument: nothing added");

            e = JobMessages.Explain(new TimeoutException());
            T.Check(e.Headline.Contains("too long"), "timeout: headline");

            e = JobMessages.Explain(new OperationCanceledException());
            T.Equal("It was cancelled.", e.Headline, "cancelled");

            e = JobMessages.Explain(new GraphException("Intune is busy.", 429, null));
            T.Equal("Intune is busy.", e.Headline, "graph: message kept");
            T.Check(e.Todo.Contains("Wait a minute"), "graph throttled: what to do");
            e = JobMessages.Explain(new GraphException("Not allowed.", 403, null));
            T.Equal("", e.Todo, "graph other: nothing added");

            e = JobMessages.Explain(new WebException("x", WebExceptionStatus.NameResolutionFailure));
            T.Check(e.Headline.Contains("name could not be found"), "web: dns");
            e = JobMessages.Explain(new WebException("x", WebExceptionStatus.Timeout));
            T.Check(e.Headline.Contains("too long"), "web: timeout");
            e = JobMessages.Explain(new WebException("x", WebExceptionStatus.ConnectFailure));
            T.Check(e.Headline.Contains("could not reach"), "web: connect");
            T.Check(e.Todo.Contains("proxy"), "web: what to do");

            e = JobMessages.Explain(new AggregateException(new FileNotFoundException("Could not find file 'q'.")));
            T.Check(e.Todo.Contains("share"), "aggregate: the inner exception is explained");

            e = JobMessages.Explain(new InvalidOperationException("Choose the installer first."));
            T.Equal("Choose the installer first.", e.Headline, "invalid operation: kept");

            e = JobMessages.Explain(new Exception("Unexpected."));
            T.Equal("Unexpected.", e.Headline, "unknown: text kept");
            T.Check(e.Todo.Contains("Activity"), "unknown: points to the Activity panel");
            e = JobMessages.Explain(null);
            T.Check(e.Headline.Length > 0 && e.Todo.Length > 0, "null: still words");
        }
    }
}
