namespace PatchVice
{
    // The policies of the central settings (PatchVice 1.5), under HKLM\SOFTWARE\Policies\PatchVice\Smart:
    //   SettingsFeed (REG_SZ: https address or share path), SettingsFeedMaxAgeDays (DWORD 1-365, default 30), CentralGroup (REG_SZ)
    // They say where settings are, they are not settings: they are not in SmartSettingsReader.SmartNames and so never count as
    // "a Smart policy is set".
    public static partial class Policy
    {
        public const string SettingsFeedName = "SettingsFeed";
        public const string SettingsFeedMaxAgeDaysName = "SettingsFeedMaxAgeDays";
        public const string CentralGroupName = "CentralGroup";
        public const int DefaultSettingsFeedMaxAgeDays = 30;

        // Where the central settings are: an https address, or a UNC or local path of the file (or of its folder). Null: none.
        public static string SettingsFeed
        {
            get
            {
                string s = SmartValue(SettingsFeedName) as string;
                if (s == null) return null;
                s = s.Trim();
                return s.Length == 0 || s.Length > 1000 ? null : s;
            }
        }

        // How long the last good copy is used when the file cannot be read. 1 to 365 days, default 30.
        public static int SettingsFeedMaxAgeDays { get { return Nearest(SmartValue(SettingsFeedMaxAgeDaysName), 1, 365, DefaultSettingsFeedMaxAgeDays); } } // 1.5 review: out of range goes to the nearest limit

        // The group of this PC in the central settings; wins over the devices list of the file. Null: not set or not a group name.
        public static string CentralGroup
        {
            get
            {
                string s = SmartValue(CentralGroupName) as string;
                if (s == null) return null;
                s = s.Trim();
                return CentralSettings.IsGroupName(s) ? s : null;
            }
        }
    }
}
