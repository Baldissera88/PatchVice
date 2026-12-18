namespace PatchVice
{
    using System;

    // 1.4 policies of Compare and Switch. Under HKLM\SOFTWARE\Policies\PatchVice (and the same under HKCU; the machine wins).
    public static class PolicyNames14Switch
    {
        // string: the path of HPImageAssistant.exe, or of the folder it is in (default: C:\HPIA, Program Files\HP\HPIA).
        public const string CompareHpiaPath = "CompareHpiaPath";
        // DWORD 1/0. Default 0: "Turn off vendor updates" only disables scheduled tasks. 1 also lets it set the update service of the
        // vendor tool to disabled (Dell Client Management Service, only when Dell Command | Update is the one that schedules).
        public const string SwitchDisableServices = "SwitchDisableServices";
    }

    public static partial class Policy
    {
        // The path as set, with variables expanded, or null (not set, too long, or with a control character).
        public static string CompareHpiaPath
        {
            get
            {
                string s = Text(PolicyNames14Switch.CompareHpiaPath);
                if (s == null) return null;
                s = s.Trim().Trim('"');
                foreach (char c in s) if (c < ' ') return null;
                try { s = Environment.ExpandEnvironmentVariables(s); }
                catch (Exception) { return null; }
                return s.Length == 0 || s.Length > 260 ? null : s;
            }
        }

        public static bool SwitchDisableServices { get { return IsOn(PolicyNames14Switch.SwitchDisableServices); } }
    }
}
