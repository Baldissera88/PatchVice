namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;

    public enum NoteKind
    {
        Heading, Subheading, Paragraph, Bullet, Row, Code
    }

    public sealed class NoteRun
    {
        public string Text;
        public bool Bold;
        public bool Code;
        public string Url;
    }

    public sealed class NoteBlock
    {
        public NoteKind Kind;
        public int Depth;
        public List<NoteRun> Runs = new List<NoteRun>();
        public List<List<NoteRun>> Cells;
        public List<string> Lines;
    }

    public static class ReleaseNotes
    {
        public const string ChangelogUrl = "https://github.com/" + Updates.Repo + "/blob/main/CHANGELOG.md";
        static readonly Regex RxVersion = new Regex(@"^##\s+(?:PatchVice\s+)?(\d+(?:\.\d+){1,3})\s*$");
        static string changelog;

        public static string Changelog
        {
            get
            {
                if (changelog != null) return changelog;
                try
                {
                    using (Stream s = typeof(ReleaseNotes).Assembly.GetManifestResourceStream("CHANGELOG.md"))
                    using (StreamReader r = new StreamReader(s, Encoding.UTF8))
                        changelog = r.ReadToEnd();
                }
                catch (Exception) { changelog = ""; }
                return changelog;
            }
        }

        public static string Sections(string markdown, string after, string upTo)
        {
            return Pick(markdown, delegate (string v)
            {
                return (after == null || Updates.IsNewer(v, after)) && (upTo == null || !Updates.IsNewer(v, upTo));
            });
        }

        public static string Section(string markdown, string version)
        {
            return Pick(markdown, delegate (string v) { return !Updates.IsNewer(v, version) && !Updates.IsNewer(version, v); });
        }

        static string Pick(string markdown, Predicate<string> wanted)
        {
            StringBuilder sb = new StringBuilder();
            bool take = false;
            foreach (string raw in (markdown ?? "").Replace("\r\n", "\n").Split('\n'))
            {
                if (raw.StartsWith("## ", StringComparison.Ordinal))
                {
                    Match m = RxVersion.Match(raw);
                    take = m.Success && wanted(m.Groups[1].Value);
                }
                if (take) sb.Append(raw).Append('\n');
            }
            return sb.ToString().Trim();
        }

        public static string FromRelease(string body)
        {
            if (string.IsNullOrEmpty(body)) return null;
            StringBuilder sb = new StringBuilder();
            bool seen = false, skip = false;
            foreach (string raw in body.Replace("\r\n", "\n").Split('\n'))
            {
                string line = raw.TrimEnd();
                if (!seen && line.Length > 0)
                {
                    seen = true;
                    skip = line == "### Verify this download";
                    if (skip) continue;
                }
                if (skip)
                {
                    if (line == "### What's new") skip = false;
                    continue;
                }
                if (line == "### Deployment" || line == "### SHA256") break;
                sb.Append(raw).Append('\n');
            }
            string s = sb.ToString().Trim();
            return s.Length == 0 ? null : s;
        }

        // One version of the changelog, ready to show: its title, its date and the notes without the parts the title says again.
        public sealed class NoteVersion
        {
            public string Version, Title, Date, Body;
            public bool Current;
        }

        static readonly Regex RxDate = new Regex(@"^\d{1,2}\s+[A-Za-z]+\s+\d{4}\.?$");
        static readonly Regex RxTitle = new Regex(@"^##\s+(?:PatchVice\s+)?(\d+(?:\.\d+){1,3})\s*$");

        // Splits a changelog into its versions, in the order given. Text before the first version is left out.
        public static List<NoteVersion> Versions(string markdown, string current)
        {
            List<NoteVersion> list = new List<NoteVersion>();
            NoteVersion cur = null;
            StringBuilder body = new StringBuilder();
            foreach (string raw in (markdown ?? "").Replace("\r\n", "\n").Split('\n'))
            {
                Match m = RxTitle.Match(raw.TrimEnd());
                if (m.Success)
                {
                    Finish(cur, body);
                    cur = new NoteVersion();
                    cur.Version = m.Groups[1].Value;
                    cur.Title = raw.Substring(3).Trim();
                    cur.Current = current != null && !Updates.IsNewer(current, cur.Version) && !Updates.IsNewer(cur.Version, current);
                    list.Add(cur);
                    body.Length = 0;
                    continue;
                }
                if (cur != null) body.Append(raw).Append('\n');
            }
            Finish(cur, body);
            return list;
        }

        static void Finish(NoteVersion v, StringBuilder body)
        {
            if (v == null) return;
            string date;
            v.Body = Tidy(body.ToString(), out date);
            v.Date = date;
        }

        // The notes of one release for reading: the date line is taken out and returned, a leading version title and the table
        // of product code and files (which a person installing does not need) are dropped.
        public static string Tidy(string markdown, out string date)
        {
            date = null;
            List<string> lines = new List<string>((markdown ?? "").Replace("\r\n", "\n").Split('\n'));
            int i = 0;
            while (i < lines.Count && lines[i].Trim().Length == 0) i++;
            if (i < lines.Count && RxTitle.IsMatch(lines[i].TrimEnd())) { lines.RemoveAt(i); while (i < lines.Count && lines[i].Trim().Length == 0) lines.RemoveAt(i); }
            if (i < lines.Count && RxDate.IsMatch(lines[i].Trim())) { date = lines[i].Trim().TrimEnd('.'); lines.RemoveAt(i); }
            StringBuilder sb = new StringBuilder();
            int n = 0;
            while (n < lines.Count)
            {
                if (!lines[n].TrimStart().StartsWith("|", StringComparison.Ordinal)) { sb.Append(lines[n].TrimEnd()).Append('\n'); n++; continue; }
                int end = n;
                bool deploy = false;
                while (end < lines.Count && lines[end].TrimStart().StartsWith("|", StringComparison.Ordinal))
                {
                    string first = lines[end].Trim().Trim('|').Split('|')[0].Trim();
                    if (first == "Product code" || first == "Upgrade code") deploy = true;
                    end++;
                }
                if (!deploy) for (int k = n; k < end; k++) sb.Append(lines[k].TrimEnd()).Append('\n');
                n = end;
            }
            string text = Regex.Replace(sb.ToString(), "\n{3,}", "\n\n").Trim();
            return text;
        }

        public static List<NoteBlock> Parse(string markdown)
        {
            List<NoteBlock> blocks = new List<NoteBlock>();
            StringBuilder para = new StringBuilder();
            NoteBlock code = null;
            foreach (string raw in (markdown ?? "").Replace("\r\n", "\n").Split('\n'))
            {
                string line = raw.TrimEnd();
                string trimmed = line.TrimStart();
                if (trimmed.StartsWith("```", StringComparison.Ordinal))
                {
                    FlushPara(blocks, para);
                    if (code == null)
                    {
                        code = new NoteBlock();
                        code.Kind = NoteKind.Code;
                        code.Lines = new List<string>();
                        blocks.Add(code);
                    }
                    else code = null;
                    continue;
                }
                if (code != null) { code.Lines.Add(line); continue; }
                if (trimmed.Length == 0) { FlushPara(blocks, para); continue; }
                if (trimmed.StartsWith("![", StringComparison.Ordinal)) continue;

                int hashes = 0;
                while (hashes < trimmed.Length && trimmed[hashes] == '#') hashes++;
                if (hashes > 0 && hashes <= 6 && hashes < trimmed.Length && trimmed[hashes] == ' ')
                {
                    FlushPara(blocks, para);
                    NoteBlock h = new NoteBlock();
                    h.Kind = hashes <= 2 ? NoteKind.Heading : NoteKind.Subheading;
                    Inline(trimmed.Substring(hashes + 1).Trim(), false, null, h.Runs);
                    blocks.Add(h);
                    continue;
                }
                if (trimmed.StartsWith("- ", StringComparison.Ordinal) || trimmed.StartsWith("* ", StringComparison.Ordinal))
                {
                    FlushPara(blocks, para);
                    NoteBlock b = new NoteBlock();
                    b.Kind = NoteKind.Bullet;
                    b.Depth = Math.Min(3, (line.Length - trimmed.Length + 3) / 4);
                    Inline(trimmed.Substring(2).Trim(), false, null, b.Runs);
                    blocks.Add(b);
                    continue;
                }
                if (trimmed.StartsWith("|", StringComparison.Ordinal))
                {
                    FlushPara(blocks, para);
                    string[] cells = trimmed.Trim('|').Split('|');
                    bool empty = true, rule = true;
                    foreach (string c in cells)
                    {
                        string v = c.Trim();
                        if (v.Length > 0) empty = false;
                        if (v.Length == 0 || v.Trim(':', '-').Length > 0) rule = false;
                    }
                    if (empty || rule) continue;
                    NoteBlock row = new NoteBlock();
                    row.Kind = NoteKind.Row;
                    row.Cells = new List<List<NoteRun>>();
                    foreach (string c in cells)
                    {
                        List<NoteRun> runs = new List<NoteRun>();
                        Inline(c.Trim(), false, null, runs);
                        row.Cells.Add(runs);
                    }
                    blocks.Add(row);
                    continue;
                }
                if (para.Length > 0) para.Append(' ');
                para.Append(trimmed);
            }
            FlushPara(blocks, para);
            return blocks;
        }

        static void FlushPara(List<NoteBlock> blocks, StringBuilder para)
        {
            if (para.Length == 0) return;
            NoteBlock p = new NoteBlock();
            p.Kind = NoteKind.Paragraph;
            Inline(para.ToString(), false, null, p.Runs);
            blocks.Add(p);
            para.Length = 0;
        }

        static void Inline(string s, bool bold, string url, List<NoteRun> runs)
        {
            StringBuilder plain = new StringBuilder();
            int i = 0;
            while (i < s.Length)
            {
                char c = s[i];
                if (c == '`')
                {
                    int j = s.IndexOf('`', i + 1);
                    if (j > i)
                    {
                        Add(runs, plain, bold, url);
                        NoteRun r = new NoteRun();
                        r.Text = s.Substring(i + 1, j - i - 1);
                        r.Code = true;
                        r.Url = url;
                        runs.Add(r);
                        i = j + 1;
                        continue;
                    }
                }
                else if (c == '*' && i + 1 < s.Length && s[i + 1] == '*')
                {
                    int j = s.IndexOf("**", i + 2, StringComparison.Ordinal);
                    if (j > i)
                    {
                        Add(runs, plain, bold, url);
                        Inline(s.Substring(i + 2, j - i - 2), true, url, runs);
                        i = j + 2;
                        continue;
                    }
                }
                else if (c == '[' && url == null)
                {
                    int mid = s.IndexOf("](", i + 1, StringComparison.Ordinal);
                    int end = mid > i ? s.IndexOf(')', mid + 2) : -1;
                    if (mid > i && end > mid)
                    {
                        Add(runs, plain, bold, url);
                        string target = s.Substring(mid + 2, end - mid - 2).Trim();
                        Inline(s.Substring(i + 1, mid - i - 1), bold, target.Length > 0 ? target : null, runs);
                        i = end + 1;
                        continue;
                    }
                }
                plain.Append(c);
                i++;
            }
            Add(runs, plain, bold, url);
        }

        static void Add(List<NoteRun> runs, StringBuilder plain, bool bold, string url)
        {
            if (plain.Length == 0) return;
            NoteRun r = new NoteRun();
            r.Text = plain.ToString();
            r.Bold = bold;
            r.Url = url;
            runs.Add(r);
            plain.Length = 0;
        }
    }

}
