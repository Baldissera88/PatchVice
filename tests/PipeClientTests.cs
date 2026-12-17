namespace PatchVice.Tests
{
    using System;

    // The client rules: no answer is trusted from a process that is not the service, and a missing pipe gives null (the files take over).
    public static class PipeClientTests
    {
        sealed class Transport : IPipeTransport
        {
            public bool CanOpen = true;
            public int ServerPid = 700;
            public string Answer = "{\"ok\":true}";
            public bool Closed;
            public string Sent;
            public int Opens;
            public bool Open(int t) { Opens++; return CanOpen; }
            public int ServerProcessId() { return ServerPid; }
            public bool WriteLine(string l) { Sent = l; return true; }
            public string ReadLine(int max, int t) { return Answer; }
            public void Close() { Closed = true; }
        }

        sealed class Svc : IServicePid
        {
            public int P = 700;
            public int Pid() { return P; }
        }

        public static void TestServerIdentity()
        {
            T.Check(PipeServerCheck.IsService(700, 700), "client: the service's own pid");
            T.Check(!PipeServerCheck.IsService(701, 700), "client: another process is not the service");
            T.Check(!PipeServerCheck.IsService(0, 0), "client: pid 0 is nothing");
            T.Check(!PipeServerCheck.IsService(700, 0), "client: the service does not run");
            T.Check(!PipeServerCheck.IsService(-1, -1), "client: negative is nothing");
        }

        public static void TestAnswerFromTheService()
        {
            Transport t = new Transport();
            PipeReply r = PipeClient.Call("{\"op\":\"status\"}", t, new Svc());
            T.Check(r != null && r.Ok, "client: the answer is taken");
            T.Equal("{\"op\":\"status\"}", t.Sent, "client: the request was sent");
            T.Check(t.Closed, "client: the pipe is closed");
        }

        public static void TestNothingIsSentToAnImposter()
        {
            Transport t = new Transport();
            t.ServerPid = 9999;
            PipeReply r = PipeClient.Call("{\"op\":\"choice\",\"restart\":\"now\"}", t, new Svc());
            T.Check(r == null, "client: an answer from another process is not used");
            T.Check(t.Sent == null, "client: nothing is sent to it");
            T.Check(t.Closed, "client: the connection is closed");
        }

        public static void TestNoServiceNoPipeFallsBack()
        {
            Transport t = new Transport();
            t.CanOpen = false;
            T.Check(PipeClient.Call("{\"op\":\"status\"}", t, new Svc()) == null, "client: no pipe gives null (the files take over)");
            t = new Transport();
            Svc s = new Svc();
            s.P = 0;
            T.Check(PipeClient.Call("{\"op\":\"status\"}", t, s) == null && t.Sent == null, "client: the service is not running: nothing sent");
        }

        public static void TestBadAnswerIsNull()
        {
            Transport t = new Transport();
            t.Answer = "garbage";
            T.Check(PipeClient.Call("{\"op\":\"status\"}", t, new Svc()) == null, "client: an answer that is not an answer gives null");
            t = new Transport();
            t.Answer = null;
            T.Check(PipeClient.Call("{\"op\":\"status\"}", t, new Svc()) == null, "client: a timeout gives null");
            T.Check(PipeClient.Call(null, new Transport(), new Svc()) == null, "client: no request");
            T.Check(PipeClient.Call("x", null, new Svc()) == null, "client: no transport");
        }

        public static void TestRefusedAnswerIsKept()
        {
            Transport t = new Transport();
            t.Answer = "{\"ok\":false,\"error\":\"Only an administrator can start a run now.\"}";
            PipeReply r = PipeClient.Call("{\"op\":\"runnow\"}", t, new Svc());
            T.Check(r != null && !r.Ok && r.Error != null, "client: a refusal is returned as a refusal");
        }

        public static void TestRealClientWithoutAServiceIsQuiet()
        {
            // On this PC there is no PatchViceSvc: the real transport and service lookup must give null, not throw.
            T.Check(PipeClient.Status() == null, "client: no service, no status");
            T.Check(!PipeClient.Choose("now", null), "client: no service, no choice taken");
        }
    }
}
