namespace PatchVice
{
    using System;
    using System.Runtime.InteropServices;
    using System.Text;

    // SetupAPI and newdev calls for the driver store and the rollback. Windows only; every call is made inside a try.
    internal static class DriverStoreNative
    {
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

        // SP_DRVINFO_DATA_V2_W. Pack 4 gives the native size on both: 1568 bytes for x64 (setupapi.h packs 8) and 1564 for x86
        // (setupapi.h packs 1 there); with Pack 8 a 32-bit process got 1568 and SetupDiEnumDriverInfo refused the cbSize.
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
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
        public static extern IntPtr SetupDiCreateDeviceInfoList(IntPtr classGuid, IntPtr hwnd);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetupDiOpenDeviceInfoW")]
        public static extern bool SetupDiOpenDeviceInfo(IntPtr set, string instanceId, IntPtr hwnd, uint flags, ref SP_DEVINFO_DATA data);

        [DllImport("cfgmgr32.dll")]
        public static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint devInst, uint flags);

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
        // SetupDiOpenDeviceInfo is the documented way to open one instance id (SetupDiGetClassDevs takes an instance id as the
        // enumerator only together with DIGCF_DEVICEINTERFACE); CM_Get_DevNode_Status tells a present device from a phantom one.
        public static bool OpenDevice(string instanceId, out IntPtr set, out SP_DEVINFO_DATA data)
        {
            data = new SP_DEVINFO_DATA();
            data.cbSize = (uint)Marshal.SizeOf(typeof(SP_DEVINFO_DATA));
            set = IntPtr.Zero;
            if (string.IsNullOrEmpty(instanceId)) return false;
            IntPtr list = SetupDiCreateDeviceInfoList(IntPtr.Zero, IntPtr.Zero);
            if (list == InvalidHandle || list == IntPtr.Zero) return false;
            SP_DEVINFO_DATA d = new SP_DEVINFO_DATA();
            d.cbSize = data.cbSize;
            uint status, problem;
            if (SetupDiOpenDeviceInfo(list, instanceId, IntPtr.Zero, 0, ref d) && CM_Get_DevNode_Status(out status, out problem, d.DevInst, 0) == 0)
            {
                set = list;
                data = d;
                return true;
            }
            SetupDiDestroyDeviceInfoList(list);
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
