namespace PatchVice
{
    using System;

    // One side of the pipe talk, as the tray and the app use it. The transport is given, so the rules are tested with a fake.
    public interface IPipeTransport
    {
        // Connects to \\.\pipe\PatchVice. False when there is no pipe (no service) or it stays busy.
        bool Open(int timeoutMs);
        // GetNamedPipeServerProcessId of the connection; 0 when not known.
        int ServerProcessId();
        bool WriteLine(string line);
        // One line, at most maxBytes, or null on a timeout, an error or a longer line.
        string ReadLine(int maxBytes, int timeoutMs);
        void Close();
    }

    public interface IServicePid
    {
        // The process id of the running service PatchViceSvc (QueryServiceStatusEx); 0 when it does not run.
        int Pid();
    }

    public static class PipeClient
    {
        // The answer to one request, or null when there is no service, the process at the other end is not the service, or the
        // answer is not an answer. The caller then uses the files, as before 1.3. Nothing is sent to a process that is not the service.
        public static PipeReply Call(string request, IPipeTransport transport, IServicePid service)
        {
            if (transport == null || service == null || string.IsNullOrEmpty(request)) return null;
            try
            {
                if (!transport.Open(1000)) return null;
                if (!PipeServerCheck.IsService(transport.ServerProcessId(), service.Pid())) return null;
                if (!transport.WriteLine(request)) return null;
                return PipeHandler.ParseReply(transport.ReadLine(PipeProtocol.MaxBytes, PipeProtocol.TimeoutMs));
            }
            catch (Exception) { return null; }
            finally { try { transport.Close(); } catch (Exception) { } }
        }

        static PipeReply Real(string request)
        {
            return Call(request, new PipeNativeTransport(), new SvcServicePid());
        }

        // Null when the service does not answer.
        public static SvcStatus Status()
        {
            PipeReply r = Real(PipeProtocol.Request(PipeProtocol.OpStatus));
            return r != null && r.Ok ? r.Status : null;
        }

        // True when the service took the choice. False: write the file as before.
        public static bool Choose(string restart, DateTime? until)
        {
            PipeReply r = Real(PipeProtocol.ChoiceRequest(restart, until));
            return r != null && r.Ok;
        }

        public static PipeReply RunNow()
        {
            return Real(PipeProtocol.Request(PipeProtocol.OpRunNow));
        }
    }
}
