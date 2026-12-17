namespace PatchVice
{
    using System;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Security.AccessControl;
    using System.Security.Principal;
    using System.Text;
    using System.Threading;
    using Microsoft.Win32.SafeHandles;

    // The Windows part of the pipe: CreateNamedPipe for the server, CreateFile for the client. Thin on purpose; the rules are in
    // PipeProtocol.cs and PipeClient.cs.
    static class PipeApi
    {
        public const uint PIPE_ACCESS_DUPLEX = 3;
        public const uint FILE_FLAG_FIRST_PIPE_INSTANCE = 0x00080000;
        public const uint PIPE_TYPE_BYTE = 0, PIPE_READMODE_BYTE = 0, PIPE_WAIT = 0, PIPE_REJECT_REMOTE_CLIENTS = 8;
        public const int ERROR_PIPE_CONNECTED = 535;
        public const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000, OPEN_EXISTING = 3;
        // The client asks for read and FILE_WRITE_DATA only: GENERIC_WRITE holds FILE_APPEND_DATA (= FILE_CREATE_PIPE_INSTANCE),
        // which the pipe's descriptor does not give users (PipeProtocol.Sddl), so a user's GENERIC_WRITE open would be refused.
        public const uint FILE_WRITE_DATA = 0x2;
        public const uint SECURITY_SQOS_PRESENT = 0x00100000, SECURITY_IDENTIFICATION = 0x00010000;
        public static readonly IntPtr Invalid = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential)]
        public struct SecurityAttributes { public int nLength; public IntPtr lpSecurityDescriptor; public bool bInheritHandle; }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr CreateNamedPipe(string name, uint openMode, uint pipeMode, uint maxInstances, uint outBuffer, uint inBuffer, uint timeout, ref SecurityAttributes sa);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ConnectNamedPipe(IntPtr pipe, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool DisconnectNamedPipe(IntPtr pipe);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ReadFile(IntPtr file, byte[] buffer, int count, out int read, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool WriteFile(IntPtr file, byte[] buffer, int count, out int written, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool FlushFileBuffers(IntPtr file);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CancelIoEx(IntPtr file, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr sa, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool WaitNamedPipe(string name, uint timeout);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetNamedPipeClientSessionId(IntPtr pipe, out uint session);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetNamedPipeClientProcessId(IntPtr pipe, out uint pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetNamedPipeServerProcessId(IntPtr pipe, out uint pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ProcessIdToSessionId(uint pid, out uint session);

        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool ImpersonateNamedPipeClient(IntPtr pipe);

        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool RevertToSelf();

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string sddl, uint revision, out IntPtr sd, out uint size);

        [DllImport("kernel32.dll")]
        public static extern IntPtr LocalFree(IntPtr p);

        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool GetTokenInformation(IntPtr token, int infoClass, out int info, int length, out int returned);

        // Reads one line (up to \n) of at most max bytes. Null for a longer line, an error or the end of the data.
        public static string ReadLine(IntPtr h, int max)
        {
            byte[] one = new byte[1];
            byte[] all = new byte[max];
            int n = 0;
            while (true)
            {
                int got;
                if (!ReadFile(h, one, 1, out got, IntPtr.Zero) || got != 1) return n > 0 ? Encoding.UTF8.GetString(all, 0, n) : null;
                if (one[0] == (byte)'\n') return Encoding.UTF8.GetString(all, 0, n);
                if (n >= max) return null;
                all[n++] = one[0];
            }
        }

        public static bool WriteLine(IntPtr h, string line)
        {
            byte[] b = Encoding.UTF8.GetBytes(line + "\n");
            int w;
            return WriteFile(h, b, b.Length, out w, IntPtr.Zero) && w == b.Length;
        }

        // A read or a connect that has not finished in time is cancelled from another thread.
        public static IDisposable Guard(IntPtr h, int ms)
        {
            return new Timer(delegate { try { CancelIoEx(h, IntPtr.Zero); } catch (Exception) { } }, null, ms, Timeout.Infinite);
        }
    }

    // The caller of one connection. Impersonation is done once, with the handle of the pipe, and undone at once.
    sealed class PipeCallerWin : IPipeCaller
    {
        readonly int session, pid, processSession;
        string sid;
        bool elevatedAdmin;

        public PipeCallerWin(IntPtr pipe)
        {
            uint s = 0, p = 0, ps = 0;
            PipeApi.GetNamedPipeClientSessionId(pipe, out s);
            PipeApi.GetNamedPipeClientProcessId(pipe, out p);
            if (p != 0) PipeApi.ProcessIdToSessionId(p, out ps);
            session = (int)s;
            pid = (int)p;
            processSession = p != 0 ? (int)ps : -1;
            Identify(pipe);
        }

        void Identify(IntPtr pipe)
        {
            if (!PipeApi.ImpersonateNamedPipeClient(pipe)) return;
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent(true))
                {
                    if (id == null) return;
                    sid = id.User == null ? null : id.User.Value;
                    bool admin = new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
                    int elevated, got;
                    // TokenElevation = 20: the administrator group is active, not only present (a filtered token has it as deny only).
                    bool ok = PipeApi.GetTokenInformation(id.Token, 20, out elevated, 4, out got);
                    elevatedAdmin = admin && ok && elevated != 0;
                }
            }
            catch (Exception) { sid = null; elevatedAdmin = false; }
            finally { PipeApi.RevertToSelf(); }
        }

        public int SessionId { get { return session; } }
        public int ProcessId { get { return pid; } }
        public int ProcessSessionId { get { return processSession; } }
        public string Sid { get { return sid; } }
        public bool IsElevatedAdmin { get { return elevatedAdmin; } }
    }

    // The server in the service: the first instance is made with FILE_FLAG_FIRST_PIPE_INSTANCE (nobody else owns the name),
    // remote clients are refused, and the descriptor denies the network.
    public sealed class PipeNativeServer
    {
        readonly IPipeActions actions;
        readonly Action<string> log;
        readonly Func<DateTime> now;
        Thread thread;
        volatile bool stopping;
        IntPtr listening = IntPtr.Zero;
        readonly object gate = new object();

        public PipeNativeServer(IPipeActions actions, Action<string> log, Func<DateTime> now)
        {
            this.actions = actions;
            this.log = log ?? delegate (string s) { };
            this.now = now ?? delegate { return DateTime.Now; };
        }

        public void Start()
        {
            thread = new Thread(Loop);
            thread.IsBackground = true;
            thread.Name = "PatchVice pipe";
            thread.Start();
        }

        // Returns at once; the listener ends by itself.
        public void Stop()
        {
            stopping = true;
            lock (gate)
            {
                if (listening != IntPtr.Zero) { try { PipeApi.CancelIoEx(listening, IntPtr.Zero); } catch (Exception) { } }
            }
        }

        IntPtr Create(bool first)
        {
            IntPtr sd;
            uint size;
            if (!PipeApi.ConvertStringSecurityDescriptorToSecurityDescriptor(PipeProtocol.Sddl, 1, out sd, out size)) return PipeApi.Invalid;
            try
            {
                PipeApi.SecurityAttributes sa = new PipeApi.SecurityAttributes();
                sa.nLength = Marshal.SizeOf(typeof(PipeApi.SecurityAttributes));
                sa.lpSecurityDescriptor = sd;
                sa.bInheritHandle = false;
                uint open = PipeApi.PIPE_ACCESS_DUPLEX | (first ? PipeApi.FILE_FLAG_FIRST_PIPE_INSTANCE : 0);
                uint mode = PipeApi.PIPE_TYPE_BYTE | PipeApi.PIPE_READMODE_BYTE | PipeApi.PIPE_WAIT | PipeApi.PIPE_REJECT_REMOTE_CLIENTS;
                return PipeApi.CreateNamedPipe(PipeProtocol.PipeName, open, mode, 10, 4096, 4096, 0, ref sa);
            }
            finally { PipeApi.LocalFree(sd); }
        }

        void Loop()
        {
            bool first = true;
            while (!stopping)
            {
                IntPtr h = Create(first);
                if (h == PipeApi.Invalid || h == IntPtr.Zero)
                {
                    log("The pipe could not be made (error " + Marshal.GetLastWin32Error() + ")" + (first ? ": the name may be in use." : "."));
                    for (int i = 0; i < 30 && !stopping; i++) Thread.Sleep(1000);
                    continue;
                }
                first = false;
                lock (gate) listening = h;
                bool connected = PipeApi.ConnectNamedPipe(h, IntPtr.Zero) || Marshal.GetLastWin32Error() == PipeApi.ERROR_PIPE_CONNECTED;
                lock (gate) listening = IntPtr.Zero;
                if (!connected || stopping) { PipeApi.CloseHandle(h); continue; }
                IntPtr served = h;
                Thread t = new Thread(delegate () { Serve(served); });
                t.IsBackground = true;
                t.Start();
            }
        }

        void Serve(IntPtr h)
        {
            try
            {
                string line;
                using (PipeApi.Guard(h, PipeProtocol.TimeoutMs)) line = PipeApi.ReadLine(h, PipeProtocol.MaxBytes);
                string answer = line == null ? PipeProtocol.Error("No request.") : PipeHandler.Handle(line, new PipeCallerWin(h), actions, now());
                PipeApi.WriteLine(h, answer);
                PipeApi.FlushFileBuffers(h);
            }
            catch (Exception ex) { log("A pipe request failed: " + ex.Message); }
            finally
            {
                try { PipeApi.DisconnectNamedPipe(h); } catch (Exception) { }
                PipeApi.CloseHandle(h);
            }
        }
    }

    // The client side: CreateFile with identification only, so the server can read who asks but cannot act as the caller.
    public sealed class PipeNativeTransport : IPipeTransport
    {
        IntPtr h = PipeApi.Invalid;

        public bool Open(int timeoutMs)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (true)
            {
                h = PipeApi.CreateFile(PipeProtocol.PipeName, PipeApi.GENERIC_READ | PipeApi.FILE_WRITE_DATA, 0, IntPtr.Zero, PipeApi.OPEN_EXISTING,
                    PipeApi.SECURITY_SQOS_PRESENT | PipeApi.SECURITY_IDENTIFICATION, IntPtr.Zero);
                if (h != PipeApi.Invalid) return true;
                int err = Marshal.GetLastWin32Error();
                // 231: all instances are busy. Anything else (2: no pipe) means there is no service to talk to.
                if (err != 231 || DateTime.UtcNow >= end) return false;
                PipeApi.WaitNamedPipe(PipeProtocol.PipeName, 200);
            }
        }

        public int ServerProcessId()
        {
            uint p;
            return h != PipeApi.Invalid && PipeApi.GetNamedPipeServerProcessId(h, out p) ? (int)p : 0;
        }

        public bool WriteLine(string line) { return PipeApi.WriteLine(h, line); }

        public string ReadLine(int maxBytes, int timeoutMs)
        {
            using (PipeApi.Guard(h, timeoutMs)) return PipeApi.ReadLine(h, maxBytes);
        }

        public void Close()
        {
            if (h != PipeApi.Invalid) { PipeApi.CloseHandle(h); h = PipeApi.Invalid; }
        }
    }

    // QueryServiceStatusEx for PatchViceSvc: the process id the pipe server must have.
    public sealed class SvcServicePid : IServicePid
    {
        [StructLayout(LayoutKind.Sequential)]
        struct ServiceStatusProcess
        {
            public int dwServiceType, dwCurrentState, dwControlsAccepted, dwWin32ExitCode, dwServiceSpecificExitCode, dwCheckPoint, dwWaitHint, dwProcessId, dwServiceFlags;
        }

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr OpenSCManager(string machine, string database, uint access);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr OpenService(IntPtr manager, string name, uint access);

        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool QueryServiceStatusEx(IntPtr service, int level, out ServiceStatusProcess status, int size, out int needed);

        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool CloseServiceHandle(IntPtr handle);

        public int Pid()
        {
            IntPtr scm = IntPtr.Zero, svc = IntPtr.Zero;
            try
            {
                scm = OpenSCManager(null, null, 0x1);
                if (scm == IntPtr.Zero) return 0;
                // SERVICE_QUERY_STATUS = 4.
                svc = OpenService(scm, SvcConfig.ServiceName, 0x4);
                if (svc == IntPtr.Zero) return 0;
                ServiceStatusProcess s;
                int needed;
                // SC_STATUS_PROCESS_INFO = 0; SERVICE_RUNNING = 4.
                return QueryServiceStatusEx(svc, 0, out s, Marshal.SizeOf(typeof(ServiceStatusProcess)), out needed) && s.dwCurrentState == 4 ? s.dwProcessId : 0;
            }
            catch (Exception) { return 0; }
            finally
            {
                if (svc != IntPtr.Zero) CloseServiceHandle(svc);
                if (scm != IntPtr.Zero) CloseServiceHandle(scm);
            }
        }
    }
}
