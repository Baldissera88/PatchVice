namespace PatchVice
{
    using System;
    using System.IO;
    using System.Text;

    // Loads and saves the Smart updates files. Paths come from the caller. Writes are atomic (temporary file, then replace).
    // Loading never throws: a missing or broken file gives a new object (and a warning).
    public static class SmartStateStore
    {
        // The state. A file that cannot be read is moved aside and a new state is returned with the reason in warning.
        public static SmartState Load(string path, out string warning)
        {
            warning = null;
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return new SmartState();
                string text = Encoding.UTF8.GetString(SafeIo.ReadLimited(path, SafeIo.MaxSmallFile));
                SmartState st = SmartJson.ReadState(text.TrimStart('﻿'));
                if (st != null) return st;
                SafeIo.Quarantine(path);
                warning = "The Smart updates state file could not be read. It was set aside and a new one is started.";
            }
            catch (Exception ex)
            {
                warning = "The Smart updates state file could not be read (" + ex.Message + "). A new one is started.";
                try { SafeIo.Quarantine(path); } catch (Exception) { }
            }
            return new SmartState();
        }

        // Returns null when saved, or the reason.
        public static string Save(string path, SmartState st)
        {
            try { SafeIo.WriteAtomic(path, SmartJson.WriteState(st), new UTF8Encoding(false)); return null; }
            catch (Exception ex) { return ex.Message; }
        }

        public static SmartStatus LoadStatus(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                return SmartJson.ReadStatus(Encoding.UTF8.GetString(SafeIo.ReadLimited(path, SafeIo.MaxSmallFile)).TrimStart('﻿'));
            }
            catch (Exception) { return null; }
        }

        public static string SaveStatus(string path, SmartStatus s)
        {
            try { SafeIo.WriteAtomic(path, SmartJson.WriteStatus(s), new UTF8Encoding(false)); return null; }
            catch (Exception ex) { return ex.Message; }
        }

        public const string NotOwnError = "The file was not made by its user.";

        // The choice file of one user, parsed strictly (see SmartJson.ReadChoice). Null when missing or not valid; error says why.
        public static UserChoice LoadChoice(string path, DateTime now, string expectedSid, out string error)
        {
            error = null;
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                FileInfo fi = new FileInfo(path);
                if (fi.Length > SmartJson.MaxChoiceBytes) { error = "The file is larger than 4 KB."; return null; }
                if (Path.DirectorySeparatorChar == '\\')
                {
                    if ((fi.Attributes & FileAttributes.ReparsePoint) != 0) { error = "The file is a link."; return null; }
                    if (expectedSid != null && !SmartPaths.ChoiceOwnerOk(SmartPaths.OwnerOf(path), expectedSid)) { error = NotOwnError; return null; }
                }
                string text = Encoding.UTF8.GetString(SafeIo.ReadLimited(path, SmartJson.MaxChoiceBytes)).TrimStart('﻿');
                return SmartJson.ReadChoice(text, now, expectedSid, out error);
            }
            catch (Exception ex) { error = ex.Message; return null; }
        }

        public static string SaveChoice(string path, UserChoice c)
        {
            try { SafeIo.WriteAtomic(path, SmartJson.WriteChoice(c), new UTF8Encoding(false)); return null; }
            catch (Exception ex) { return ex.Message; }
        }
    }
}
