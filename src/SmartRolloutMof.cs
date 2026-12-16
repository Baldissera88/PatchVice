namespace PatchVice
{
    using System.Text;

    // The hardware inventory extension of Configuration Manager for HKLM\SOFTWARE\PatchVice\Smart: the class PatchVice_Smart.
    // configuration.mof gets the class and the registry mapping, the import file adds the class to the inventory classes.
    public static class SmartMof
    {
        public const string ClassName = "PatchVice_Smart";
        public const string ConfigurationName = "PatchVice-Smart-configuration.mof";
        public const string ImportName = "PatchVice-Smart-import.mof";

        static string Type(SmartValue v) { return v.Number ? "uint32" : "string"; }

        // Add this to the end of configuration.mof on the site server (inboxes\clifiles.src\hinv).
        public static string Configuration()
        {
            StringBuilder b = new StringBuilder();
            b.Append("// PatchVice Smart updates: hardware inventory of HKLM\\SOFTWARE\\PatchVice\\Smart.\r\n");
            b.Append("// Add this to the end of configuration.mof on the site server, then import " + ImportName + ".\r\n");
            b.Append("#pragma namespace (\"\\\\\\\\.\\\\root\\\\cimv2\")\r\n");
            b.Append("#pragma deleteclass(\"" + ClassName + "\", NOFAIL)\r\n");
            b.Append("[DYNPROPS]\r\nclass " + ClassName + "\r\n{\r\n");
            b.Append("    [key] string KeyName;\r\n");
            foreach (SmartValue v in SmartRollout.Values) b.Append("    " + Type(v) + " " + v.Name + ";\r\n");
            b.Append("};\r\n\r\n");
            b.Append("[DYNPROPS]\r\ninstance of " + ClassName + "\r\n{\r\n");
            b.Append("    KeyName = \"PatchViceSmart\";\r\n");
            foreach (SmartValue v in SmartRollout.Values)
                b.Append("    [PropertyContext(\"Local|HKEY_LOCAL_MACHINE\\\\SOFTWARE\\\\PatchVice\\\\Smart|" + v.Name + "\"), Dynamic, Provider(\"RegPropProv\")] " + v.Name + ";\r\n");
            b.Append("};\r\n");
            return b.ToString();
        }

        // Import this in the console (Hardware Inventory, Set Classes, Import) to report the class.
        public static string Import()
        {
            StringBuilder b = new StringBuilder();
            b.Append("// PatchVice Smart updates: the class for the hardware inventory of Configuration Manager.\r\n");
            b.Append("#pragma namespace (\"\\\\\\\\.\\\\root\\\\cimv2\\\\sms\")\r\n");
            b.Append("#pragma deleteclass(\"" + ClassName + "\", NOFAIL)\r\n");
            b.Append("[SMS_Report(TRUE), SMS_Group_Name(\"PatchVice Smart updates\"), SMS_Class_ID(\"CUSTOM|" + ClassName + "|1.0\"),\r\n");
            b.Append(" SMS_Context_1(\"__ProviderArchitecture=64|uint32\"), SMS_Context_2(\"__RequiredArchitecture=true|boolean\")]\r\n");
            b.Append("class " + ClassName + " : SMS_Class_Template\r\n{\r\n");
            b.Append("    [SMS_Report(TRUE), key] string KeyName;\r\n");
            foreach (SmartValue v in SmartRollout.Values) b.Append("    [SMS_Report(TRUE)] " + Type(v) + " " + v.Name + ";\r\n");
            b.Append("};\r\n");
            return b.ToString();
        }
    }
}
