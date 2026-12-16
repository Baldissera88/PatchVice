namespace PatchVice
{
    using System;

    // Which updates can blank the screen or drop a connection, and which need a restart.
    public static class SmartDisruptive
    {
        static readonly string[] Classes = { "display", "net", "bluetooth", "media", "audioendpoint", "usb", "camera", "image" };
        static readonly string[] Words =
        {
            "graphics", "display", "wi-fi", "wifi", "wireless", "wlan", "ethernet", "lan", "network", "bluetooth", "audio", "sound",
            "camera", "thunderbolt", "usb", "dock"
        };

        // A dock; a driver or firmware for a device class that drops (display, network, Bluetooth, audio, USB, camera); or such a word
        // in the title or the vendor category. Software is never disruptive. HID (keyboard, mouse) is fine.
        public static bool IsDisruptive(UpdateFinding f)
        {
            if (f == null || f.Update == null) return false;
            UpdateKind k = f.Update.Kind;
            if (k == UpdateKind.Dock) return true;
            if (k != UpdateKind.Driver && k != UpdateKind.Firmware) return false;
            if (f.MatchedDriver != null && !string.IsNullOrEmpty(f.MatchedDriver.DeviceClass))
            {
                string c = f.MatchedDriver.DeviceClass.Trim().ToLowerInvariant();
                if (Array.IndexOf(Classes, c) >= 0) return true;
            }
            return HasWord(f.Update.Title) || HasWord(f.Update.Category);
        }

        // BIOS, firmware, or anything the vendor says needs a restart.
        public static bool NeedsRestart(CatalogUpdate u)
        {
            if (u == null) return false;
            return u.Kind == UpdateKind.Bios || u.Kind == UpdateKind.Firmware || u.RebootRequired || u.Reboot != RebootBehavior.None;
        }

        public static bool HasWord(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (string w in Words)
                if (ContainsWord(text, w)) return true;
            return false;
        }

        // Case-insensitive, whole word: "lan" is in "Intel LAN driver" but not in "Planner".
        public static bool ContainsWord(string text, string word)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(word)) return false;
            int i = 0;
            while (i <= text.Length - word.Length)
            {
                int at = text.IndexOf(word, i, StringComparison.OrdinalIgnoreCase);
                if (at < 0) return false;
                bool before = at == 0 || !char.IsLetterOrDigit(text[at - 1]);
                int e = at + word.Length;
                bool after = e >= text.Length || !char.IsLetterOrDigit(text[e]);
                if (before && after) return true;
                i = at + 1;
            }
            return false;
        }
    }
}
