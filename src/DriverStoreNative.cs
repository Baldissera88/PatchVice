namespace PatchVice
{
    using System;
    using System.Runtime.InteropServices;
    using System.Text;

    // SetupAPI and newdev calls for the driver store and the rollback. Windows only; every call is made inside a try.
    internal static class DriverStoreNative
    {
        public const uint DIGCF_PRESENT = 0x2, DIGCF_ALLCLASSES = 0x4;
        public const uint DI_ENUMSINGLEINF = 0x00010000;
        public const uint DI_FLAGSEX_ALLOWEXCLUDEDDRVS = 0x00000800;
        public const uint SPDIT_COMPATDRIVER = 2;
        public static readonly IntPtr InvalidHandle = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential)]
        public struct SP_DEVINFO_DATA
        {
            public uint cbSize;
            public Guid ClassGuid;
            public uint DevInst;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 8)]
        public struct SP_DEVINSTALL_PARAMS
        {
            public uint cbSize;
            public uint Flags;
            public uint FlagsEx;
            public IntPtr hwndParent;
            public IntPtr InstallMsgHandler;
            public IntPtr InstallMsgHandlerContext;
            public IntPtr FileQueue;
            public UIntPtr ClassInstallReserved;
            public uint Reserved;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string DriverPath;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 8)]
        public struct SP_DRVINFO_DATA
        {
            public uint cbSize;
            public uint DriverType;
            public UIntPtr Reserved;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string Description;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string MfgName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string ProviderName;
            public long DriverDate;
            public ulong DriverVersion;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct DEVPROPKEY
        {
            public Guid fmtid;
            public uint pid;
        }

        static readonly Guid DeviceDriverKeys = new Guid("a8b865dd-2e3d-4094-ad97-e593a70c75d5");
        public static DEVPROPKEY DriverDate { get { return Key(2); } }
        public static DEVPROPKEY DriverVersion { get { return Key(3); } }
        public static DEVPROPKEY DriverInfPath { get { return Key(5); } }
        public static DEVPROPKEY MatchingDeviceId { get { return Key(8); } }
        public static DEVPROPKEY DriverProvider { get { return Key(9); } }

        static DEVPROPKEY Key(uint pid)
        {
            DEVPROPKEY k = new DEVPROPKEY();
            k.fmtid = DeviceDriverKeys;
            k.pid = pid;
            return k;
        }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiGetClassDevsW")]
        public static extern IntPtr SetupDiGetClassDevs(IntPtr classGuid, string enumerator, IntPtr hwnd, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref SP_DEVINFO_DATA data);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiGetDeviceInstanceIdW")]
        public static extern bool SetupDiGetDeviceInstanceId(IntPtr set, ref SP_DEVINFO_DATA data, StringBuilder id, uint size, out uint required);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiGetDevicePropertyW")]
        public static extern bool SetupDiGetDeviceProperty(IntPtr set, ref SP_DEVINFO_DATA data, ref DEVPROPKEY key, out uint type, byte[] buffer, uint size, out uint required, uint flags);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiGetDeviceInstallParamsW")]
        public static extern bool SetupDiGetDeviceInstallParams(IntPtr set, ref SP_DEVINFO_DATA data, ref SP_DEVINSTALL_PARAMS p);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiSetDeviceInstallParamsW")]
        public static extern bool SetupDiSetDeviceInstallParams(IntPtr set, ref SP_DEVINFO_DATA data, ref SP_DEVINSTALL_PARAMS p);

        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern bool SetupDiBuildDriverInfoList(IntPtr set, ref SP_DEVINFO_DATA data, uint driverType);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiEnumDriverInfoW")]
        public static extern bool SetupDiEnumDriverInfo(IntPtr set, ref SP_DEVINFO_DATA data, uint driverType, uint index, ref SP_DRVINFO_DATA drv);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiSetSelectedDriverW")]
        public static extern bool SetupDiSetSelectedDriver(IntPtr set, ref SP_DEVINFO_DATA data, ref SP_DRVINFO_DATA drv);

        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern bool SetupDiDestroyDriverInfoList(IntPtr set, ref SP_DEVINFO_DATA data, uint driverType);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupGetInfDriverStoreLocationW")]
        public static extern bool SetupGetInfDriverStoreLocation(string fileName, IntPtr alternatePlatformInfo, string localeName, StringBuilder returnBuffer, uint size, out uint required);

        [DllImport("newdev.dll", SetLastError = true)]
        public static extern bool DiInstallDevice(IntPtr hwnd, IntPtr set, ref SP_DEVINFO_DATA data, ref SP_DRVINFO_DATA drv, uint flags, [MarshalAs(UnmanagedType.Bool)] out bool needReboot);

        [DllImport("newdev.dll", SetLastError = true)]
        public static extern bool DiRollbackDriver(IntPtr set, ref SP_DEVINFO_DATA data, IntPtr hwnd, uint flags, [MarshalAs(UnmanagedType.Bool)] out bool needReboot);

        // Opens the device with this instance id in a new device list. The caller destroys the list. False when it is not present.
        public static bool OpenDevice(string instanceId, out IntPtr set, out SP_DEVINFO_DATA data)
        {
            data = new SP_DEVINFO_DATA();
            data.cbSize = (uint)Marshal.SizeOf(typeof(SP_DEVINFO_DATA));
            set = SetupDiGetClassDevs(IntPtr.Zero, instanceId, IntPtr.Zero, DIGCF_ALLCLASSES | DIGCF_PRESENT);
            if (set == InvalidHandle || set == IntPtr.Zero) { set = IntPtr.Zero; return false; }
            for (uint i = 0; ; i++)
            {
                SP_DEVINFO_DATA d = new SP_DEVINFO_DATA();
                d.cbSize = data.cbSize;
                if (!SetupDiEnumDeviceInfo(set, i, ref d)) break;
                StringBuilder sb = new StringBuilder(512);
                uint req;
                if (SetupDiGetDeviceInstanceId(set, ref d, sb, (uint)sb.Capacity, out req) && string.Equals(sb.ToString(), instanceId, StringComparison.OrdinalIgnoreCase))
                {
                    data = d;
                    return true;
                }
            }
            SetupDiDestroyDeviceInfoList(set);
            set = IntPtr.Zero;
            return false;
        }

        public static string GetString(IntPtr set, ref SP_DEVINFO_DATA data, DEVPROPKEY key)
        {
            byte[] buf = new byte[2048];
            uint type, req;
            if (!SetupDiGetDeviceProperty(set, ref data, ref key, out type, buf, (uint)buf.Length, out req, 0)) return null;
            if (type != 0x12) return null;
            string s = Encoding.Unicode.GetString(buf, 0, (int)Math.Min(req, (uint)buf.Length));
            int z = s.IndexOf('\0');
            if (z >= 0) s = s.Substring(0, z);
            return s;
        }

        public static long? GetFileTime(IntPtr set, ref SP_DEVINFO_DATA data, DEVPROPKEY key)
        {
            byte[] buf = new byte[8];
            uint type, req;
            if (!SetupDiGetDeviceProperty(set, ref data, ref key, out type, buf, 8, out req, 0)) return null;
            if (type != 0x10 || req < 8) return null;
            return BitConverter.ToInt64(buf, 0);
        }
    }
}
