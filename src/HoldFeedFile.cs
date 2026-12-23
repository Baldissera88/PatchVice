namespace PatchVice
{
    using System;
    using System.IO;
    using System.Text;

    // 1.6 (P): writes a hold feed to a file (/fleetholds and Fleet Holds). A pause that the file has is kept: saving holds never
    // ends or changes a pause.
    public static class HoldFeedFile
    {
        const long MaxExisting = 16 * HoldFeed.MaxBytes;

        public static void Write(string path, HoldFeed feed)
        {
            string folder = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            // The same lock as the store's, so a pause that is being saved is not lost between the read and the write here.
            using (FolderCentralStore.TakeLock(path))
            {
                feed.Pause = PauseOf(path);
                // 1.6 review: the room a pause takes never costs a hold.
                SafeIo.WriteAtomic(path, new UTF8Encoding(false).GetBytes(feed.Pause == null ? feed.ToJson() : feed.ToJsonWhole()));
            }
        }

        // The pause of the file, null when it has none or there is no file. A file that speaks of a pause that cannot be read is
        // not written over.
        static HoldPause PauseOf(string path)
        {
            if (!File.Exists(path)) return null;
            if (new FileInfo(path).Length > MaxExisting) throw new InvalidOperationException("The file there is too large to be a hold feed. It was not changed.");
            string text = new UTF8Encoding(false).GetString(SafeIo.ReadLimited(path, MaxExisting)).TrimStart('\uFEFF');
            string error;
            HoldFeed old = HoldFeed.Parse(text, out error);
            if (old != null) return old.Pause;
            bool mentioned;
            HoldPause p = HoldFeed.SalvagePause(text, out mentioned);
            if (mentioned && p == null) throw new InvalidOperationException("The file there has a pause that cannot be read, so it was not changed. Correct or remove it first.");
            return p;
        }
    }
}
