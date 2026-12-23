namespace PatchVice
{
    // The settings rows of Smart updates: the Smart updates page shows them for this PC, the Central page for all PCs and for groups.
    internal sealed class SmartSettingText
    {
        public string Name, Title, Text;
        public Glyph Glyph;

        public static readonly SmartSettingText[] All =
        {
            new SmartSettingText { Name = "SmartMode", Glyph = Glyph.Live, Title = "Smart updates",
                Text = "On installs drivers, firmware and BIOS in the background. Report only checks and plans but installs nothing and never restarts the PC." },
            new SmartSettingText { Name = "Ring", Glyph = Glyph.Pin, Title = "Ring",
                Text = "How long to wait after the vendor's release. Pilot: no wait. Early: days to weeks. Broad: the longest." },
            new SmartSettingText { Name = "RestartSchedule", Glyph = Glyph.Watch, Title = "Restart window",
                Text = "How often updates that need a restart are installed." },
            new SmartSettingText { Name = "RestartDay", Glyph = Glyph.Events, Title = "Restart day",
                Text = "The day of the restart window." },
            new SmartSettingText { Name = "MonthlyWeek", Glyph = Glyph.Events, Title = "Which one in the month",
                Text = "The 2nd Wednesday is the day after Patch Tuesday." },
            new SmartSettingText { Name = "RestartWindowStart", Glyph = Glyph.Watch, Title = "Starts at",
                Text = "The window opens at this time and stays open for the rest of the day." },
            new SmartSettingText { Name = "RestartDeadlineHours", Glyph = Glyph.Warning, Title = "Restart deadline",
                Text = "Hours after the install until Windows restarts by itself, after a countdown." },
            new SmartSettingText { Name = "IncludeOptional", Glyph = Glyph.Plus, Title = "Include optional updates",
                Text = "Optional updates are left out by default." },
            new SmartSettingText { Name = "AllowBios", Glyph = Glyph.Server, Title = "BIOS updates",
                Text = "Install BIOS updates in the restart window, on AC power only." },
            new SmartSettingText { Name = "RestartEnforcement", Glyph = Glyph.Warning, Title = "At the deadline",
                Text = "Restart after a countdown, or only keep reminding and never restart the PC by itself." },
            new SmartSettingText { Name = "ForceOutsideActiveHoursOnly", Glyph = Glyph.Watch, Title = "Only outside active hours",
                Text = "A restart at the deadline waits for a time outside your Windows Update active hours." },
            new SmartSettingText { Name = "BlockVendorRestarts", Glyph = Glyph.Shield, Title = "Stop installers from restarting the PC",
                Text = "A vendor installer that starts a restart by itself is stopped. The PC restarts in the window or at the deadline." },
        };

        public static SmartSettingText Of(string name)
        {
            foreach (SmartSettingText t in All) if (t.Name == name) return t;
            return null;
        }
    }
}
