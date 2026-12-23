namespace PatchVice
{
    // The policy of the fleet report (PatchVice 1.5).
    //   HKLM\SOFTWARE\Policies\PatchVice\Smart    StatusDrop (REG_SZ): where each PC writes its report <DEVICE>.json. A UNC or local
    //   folder, or the https address of an Azure container with a SAS that may create and write.
    // The address holds a secret: it is only ever logged through StatusDropRules.ForLog.
    public static partial class Policy
    {
        public const string StatusDropName = "StatusDrop";
        public const int MaxStatusDropLength = 2000;

        // Null: no report is sent.
        public static string StatusDrop
        {
            get
            {
                string s = SmartValue(StatusDropName) as string;
                if (s == null) return null;
                s = s.Trim();
                return s.Length == 0 || s.Length > MaxStatusDropLength ? null : s;
            }
        }
    }
}
