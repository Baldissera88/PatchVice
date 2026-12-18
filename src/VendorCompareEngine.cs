namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Net;
    using System.Text;
    using System.Text.RegularExpressions;

    // Puts what PatchVice found next to what a vendor tool found. Pure: no registry, no files, no processes.
    public static class VendorCompareEngine
    {
        static readonly string[] Stop = { "dell", "hp", "lenovo", "thinkpad", "thinkcentre", "driver", "drivers", "update", "updates", "package", "version", "for", "windows", "win10", "win11",
            "10", "11", "x64", "64", "bit", "the", "and", "application", "firmware", "utility", "software", "of", "rev", "revision" };

        public static string ToolLabel(CompareContext ctx, VendorReport r)
        {
            if (ctx != null && !string.IsNullOrEmpty(ctx.ToolName)) return ctx.ToolName;
            if (r != null && !string.IsNullOrEmpty(r.ToolName)) return r.ToolName;
            return "the vendor tool";
        }

        public static string NormId(string id, Vendor v)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            string s = id.Trim().ToLowerInvariant();
            if (v == Vendor.HP)
            {
                if (s.StartsWith("sp", StringComparison.Ordinal)) s = s.Substring(2);
                s = s.TrimStart('0');
                return Regex.IsMatch(s, @"^\d+$") ? s : null;
            }
            if (s.EndsWith(".xml", StringComparison.Ordinal) || s.EndsWith(".exe", StringComparison.Ordinal)) s = s.Substring(0, s.Length - 4);
            return s.Length == 0 ? null : s;
        }

        public static List<string> Tokens(string title, string version)
        {
            string s = (title ?? "").ToLowerInvariant();
            if (!string.IsNullOrEmpty(version)) s = s.Replace(version.ToLowerInvariant(), " ");
            s = Regex.Replace(s, @"[^a-z0-9]+", " ");
            List<string> l = new List<string>();
            foreach (string w in s.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (Array.IndexOf(Stop, w) >= 0) continue;
                // A bare version part ("1", "12", "0") says nothing; a model number such as 7440 stays.
                if (Regex.IsMatch(w, @"^\d{1,2}$")) continue;
                if (!l.Contains(w)) l.Add(w);
            }
            return l;
        }

        static bool TitleMatch(List<string> a, List<string> b)
        {
            if (a.Count == 0 || b.Count == 0) return false;
            if (a.Count == b.Count && Subset(a, b)) return true;
            List<string> small = a.Count <= b.Count ? a : b, big = a.Count <= b.Count ? b : a;
            return small.Count >= 3 && Subset(small, big);
        }

        static bool Subset(List<string> small, List<string> big)
        {
            foreach (string w in small) if (!big.Contains(w)) return false;
            return true;
        }

        sealed class Side
        {
            public string Id, Title, Version, Installed, KindName;
            public UpdateKind Kind;
            public List<string> Tokens;
            public UpdateFinding Finding;
            public VendorItem Item;
            public bool Used;
        }

        static Side FromFinding(UpdateFinding f, Vendor v)
        {
            Side s = new Side();
            s.Finding = f;
            s.Id = f.Update.Id;
            s.Title = f.Update.Title;
            s.Version = f.Update.Version;
            s.Installed = f.InstalledVersion;
            s.Kind = f.Update.Kind;
            s.KindName = Vendors.KindName(f.Update.Kind);
            s.Tokens = Tokens(f.Update.Title, f.Update.Version);
            return s;
        }

        static Side FromItem(VendorItem it)
        {
            Side s = new Side();
            s.Item = it;
            s.Id = it.Id;
            s.Title = it.Title ?? it.Id;
            s.Version = it.Version;
            s.Installed = it.Installed;
            s.Kind = it.Kind;
            s.KindName = Vendors.KindName(it.Kind);
            s.Tokens = Tokens(it.Title, it.Version);
            return s;
        }

        static Side Find(List<Side> list, Side x, Vendor v, bool onlyUnused)
        {
            string id = NormId(x.Id, v);
            if (id != null)
                foreach (Side s in list)
                {
                    if (onlyUnused && s.Used) continue;
                    if (id == NormId(s.Id, v)) return s;
                }
            foreach (Side s in list)
            {
                if (onlyUnused && s.Used) continue;
                if (TitleMatch(x.Tokens, s.Tokens)) return s;
            }
            return null;
        }

        // Same version, ignoring how it is written: 1.12.0 and 1.12 are the same; null for "cannot tell".
        public static bool? SameVersion(string a, string b)
        {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return true;
            // "1.12.0,A03" is 1.12.0 and "01.15.00 Rev.A" is 01.15.00: the part after is the build of the same release.
            a = Regex.Replace(VendorReports.CleanVersion(a) ?? a, @"\s+rev\.?\s*[A-Za-z0-9]+$", "", RegexOptions.IgnoreCase);
            b = Regex.Replace(VendorReports.CleanVersion(b) ?? b, @"\s+rev\.?\s*[A-Za-z0-9]+$", "", RegexOptions.IgnoreCase);
            if (string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase)) return true;
            int? c = Versions.TryCompare(a, b);
            if (c == null) return null;
            return c.Value == 0;
        }

        static bool Held(List<string> holds, Side s)
        {
            if (holds == null) return false;
            foreach (string h in holds)
            {
                if (string.IsNullOrWhiteSpace(h)) continue;
                string x = h.Trim();
                if (s.Id != null && string.Equals(x, s.Id, StringComparison.OrdinalIgnoreCase)) return true;
                if (s.Title != null && x.Length >= 3 && s.Title.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        static bool Allowed(CompareContext ctx, UpdateKind k)
        {
            if (ctx == null || ctx.AllowsKind == null) return true;
            try { return ctx.AllowsKind(k); }
            catch (Exception) { return true; }
        }

        public static CompareResult Compare(VendorReport report, List<UpdateFinding> findings, CompareContext ctx)
        {
            if (ctx == null) ctx = new CompareContext();
            CompareResult res = new CompareResult();
            res.Vendor = report != null ? report.Vendor : ctx.Vendor;
            Vendor v = res.Vendor;
            string tool = ToolLabel(ctx, report);
            res.ToolName = tool;
            res.At = ctx.Now;
            List<Side> all = new List<Side>(), avail = new List<Side>();
            if (findings != null)
                foreach (UpdateFinding f in findings)
                {
                    if (f == null || f.Update == null) continue;
                    Side s = FromFinding(f, v);
                    all.Add(s);
                    if (f.State == UpdateState.Available && !f.RestartPending) avail.Add(s);
                }
            res.PatchViceCount = avail.Count;
            if (report != null) foreach (string n in report.Notes) res.Notes.Add(n);

            if (report != null && report.HistoryOnly)
            {
                res.HistoryOnly = true;
                res.VendorCount = 0;
                foreach (Side p in avail)
                    res.Rows.Add(Row(CompareStatus.OnlyPatchVice, p, null, "Not compared: " + tool + " cannot list what it would install on this PC."));
                res.OnlyPatchVice = avail.Count;
                int h = report.Items.Count;
                res.Summary = "PatchVice found " + avail.Count + ". " + tool + " cannot list what it would install, so there is nothing to put next to it"
                    + (h > 0 ? "; it installed " + h + (h == 1 ? " package" : " packages") + " earlier (see the notes)." : ".");
                return res;
            }

            List<Side> vend = new List<Side>();
            if (report != null)
            {
                foreach (VendorItem it in report.Items)
                {
                    if (it == null) continue;
                    Side s = FromItem(it);
                    // The same update twice in a report (two lines for one id and version) counts once.
                    bool dup = false;
                    foreach (Side o in vend)
                        if (NormId(o.Id, v) != null && NormId(o.Id, v) == NormId(s.Id, v) && string.Equals(o.Version ?? "", s.Version ?? "", StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                    if (!dup) vend.Add(s);
                }
            }
            res.VendorCount = vend.Count;

            foreach (Side x in vend)
            {
                Side p = Find(avail, x, v, true);
                if (p != null)
                {
                    p.Used = true;
                    x.Used = true;
                    bool? same = SameVersion(p.Version, x.Version);
                    if (same == true) res.Rows.Add(Row(CompareStatus.Both, p, x, ""));
                    else res.Rows.Add(Row(CompareStatus.DifferentVersion, p, x, DifferentReason(p, x, same, tool)));
                    continue;
                }
                res.Rows.Add(Row(CompareStatus.OnlyVendor, null, x, OnlyVendorReason(x, all, ctx, v, tool)));
            }
            foreach (Side p in avail)
                if (!p.Used) res.Rows.Add(Row(CompareStatus.OnlyPatchVice, p, null, OnlyPatchViceReason(p, ctx, tool)));

            foreach (CompareRow r in res.Rows)
            {
                switch (r.Status)
                {
                    case CompareStatus.Both: res.Both++; break;
                    case CompareStatus.OnlyPatchVice: res.OnlyPatchVice++; break;
                    case CompareStatus.OnlyVendor: res.OnlyVendor++; break;
                    default: res.Different++; break;
                }
            }
            res.Rows.Sort(delegate (CompareRow a, CompareRow b)
            {
                int c = Rank(a.Status).CompareTo(Rank(b.Status));
                return c != 0 ? c : string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase);
            });
            res.Summary = SummaryLine(res);
            return res;
        }

        // What differs comes first; the rows that are the same come last.
        static int Rank(CompareStatus s)
        {
            switch (s)
            {
                case CompareStatus.DifferentVersion: return 0;
                case CompareStatus.OnlyVendor: return 1;
                case CompareStatus.OnlyPatchVice: return 2;
                default: return 3;
            }
        }

        static CompareRow Row(CompareStatus st, Side p, Side x, string reason)
        {
            CompareRow r = new CompareRow();
            r.Status = st;
            Side main = p ?? x;
            r.Title = main.Title;
            r.Kind = main.KindName;
            if (p != null) { r.PatchViceId = p.Id; r.PatchViceVersion = p.Version; r.Installed = p.Installed; }
            if (x != null) { r.VendorId = x.Id; r.VendorVersion = x.Version; if (r.Installed == null) r.Installed = x.Installed; }
            r.Reason = reason;
            return r;
        }

        static string DifferentReason(Side p, Side x, bool? same, string tool)
        {
            if (same == null) return "The two versions are written differently (" + p.Version + " and " + x.Version + ") and PatchVice cannot tell which is newer.";
            int? c = Versions.TryCompare(p.Version, x.Version);
            if (c.HasValue && c.Value > 0) return "PatchVice's catalog has a newer version (" + p.Version + ") than " + tool + " (" + x.Version + ").";
            return tool + " lists a newer version (" + x.Version + ") than the catalog PatchVice reads (" + p.Version + "). PatchVice installs what its catalog has and never goes back to an older one.";
        }

        static string OnlyVendorReason(Side x, List<Side> all, CompareContext ctx, Vendor v, string tool)
        {
            Side p = Find(all, x, v, false);
            if (p != null && p.Finding != null)
            {
                UpdateFinding f = p.Finding;
                if (f.State == UpdateState.UpToDate)
                {
                    string inst = f.InstalledVersion ?? p.Installed;
                    int? c = Versions.TryCompare(x.Version, inst);
                    if (c.HasValue && c.Value < 0) return "PatchVice sees version " + inst + " installed, which is newer than " + x.Version + ". It never installs an older version.";
                    if (c.HasValue && c.Value > 0 && p.Version != null) return "PatchVice sees version " + inst + " installed and its catalog has " + p.Version + ", so it has nothing newer. " + tool + " lists " + x.Version + ".";
                    return "PatchVice's detection rule says it is already installed" + (inst != null ? " (version " + inst + ")" : "") + ".";
                }
                if (f.State == UpdateState.NotApplicable)
                    return "PatchVice's rules say this is not for this PC's hardware or Windows" + (string.IsNullOrEmpty(f.Reason) ? "." : ": " + f.Reason);
                if (f.State == UpdateState.Unknown)
                    return "PatchVice cannot tell which version is installed, so it shows the update but does not select it.";
                if (f.RestartPending)
                    return "PatchVice installed it already. It finishes after the next restart.";
            }
            if (!Allowed(ctx, x.Kind))
                return x.Kind == UpdateKind.Bios ? "BIOS updates are turned off for PatchVice by policy." : Vendors.KindName(x.Kind) + " updates are turned off for PatchVice by policy (AllowedKinds).";
            if (Held(ctx.Holds, x)) return "It is on a Smart updates hold, so PatchVice does not offer it.";
            return "It is not in the " + Vendors.Name(v) + " catalog that PatchVice reads for this model.";
        }

        static string OnlyPatchViceReason(Side p, CompareContext ctx, string tool)
        {
            if (!Allowed(ctx, p.Kind))
                return "PatchVice shows it but will not install it: " + Vendors.KindName(p.Kind) + " updates are turned off by policy.";
            if (Held(ctx.Holds, p)) return "It is on a Smart updates hold. PatchVice shows it and waits.";
            return tool + " did not list it. Its catalog may not have it yet, or its settings (update type or severity) filter it out.";
        }

        // "PatchVice found 14, Dell Command Update found 12: 11 the same, 3 only PatchVice, 1 only Dell Command Update."
        public static string SummaryLine(CompareResult r)
        {
            List<string> parts = new List<string>();
            parts.Add(r.Both + " the same");
            if (r.Different > 0) parts.Add(r.Different + " with a different version");
            parts.Add(r.OnlyPatchVice + " only PatchVice");
            parts.Add(r.OnlyVendor + " only " + r.ToolName);
            return "PatchVice found " + r.PatchViceCount + ", " + r.ToolName + " found " + r.VendorCount + ": " + string.Join(", ", parts.ToArray()) + ".";
        }

        public static string StatusWord(CompareStatus s, string tool)
        {
            switch (s)
            {
                case CompareStatus.Both: return "Both";
                case CompareStatus.OnlyPatchVice: return "Only PatchVice";
                case CompareStatus.OnlyVendor: return "Only " + (tool ?? "the vendor tool");
                default: return "Different version";
            }
        }

        // ---------- exports ----------

        public static string Csv(CompareResult r)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("Result,Update,Kind,PatchVice id,PatchVice version,").Append(SafeIo.CsvCell(r.ToolName + " id", ",")).Append(',').Append(SafeIo.CsvCell(r.ToolName + " version", ","))
                .Append(",Installed version,Why\r\n");
            foreach (CompareRow w in r.Rows)
                sb.Append(SafeIo.CsvCell(StatusWord(w.Status, r.ToolName), ",")).Append(',').Append(SafeIo.CsvCell(w.Title, ",")).Append(',').Append(SafeIo.CsvCell(w.Kind, ",")).Append(',')
                    .Append(SafeIo.CsvCell(w.PatchViceId, ",")).Append(',').Append(SafeIo.CsvCell(w.PatchViceVersion, ",")).Append(',')
                    .Append(SafeIo.CsvCell(w.VendorId, ",")).Append(',').Append(SafeIo.CsvCell(w.VendorVersion, ",")).Append(',')
                    .Append(SafeIo.CsvCell(w.Installed, ",")).Append(',').Append(SafeIo.CsvCell(w.Reason, ",")).Append("\r\n");
            return sb.ToString();
        }

        static string H(string s) { return WebUtility.HtmlEncode(s ?? ""); }

        // One file with its own style, no scripts, no links and no pictures: it can be mailed or opened from a share as it is.
        public static string Html(CompareResult r, string pcLabel, string version)
        {
            StringBuilder b = new StringBuilder();
            b.Append("<!DOCTYPE html>\n<html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
            b.Append("<title>PatchVice compared with ").Append(H(r.ToolName)).Append("</title><style>");
            b.Append("body{font:14px/1.45 Segoe UI,Arial,sans-serif;margin:32px auto;max-width:1100px;padding:0 20px;color:#1c1f26;background:#fff}");
            b.Append("h1{font-size:22px;margin:0 0 4px}h2{font-size:16px;margin:28px 0 8px}p{margin:6px 0}.muted{color:#5b6270}");
            b.Append(".sum{font-size:16px;margin:14px 0;padding:12px 14px;border:1px solid #d5d9e0;border-radius:8px;background:#f6f8fb}");
            b.Append(".chips span{display:inline-block;margin:0 8px 6px 0;padding:3px 10px;border-radius:12px;font-size:12px;font-weight:600}");
            b.Append("table{border-collapse:collapse;width:100%;margin-top:8px}th,td{text-align:left;padding:6px 8px;border-bottom:1px solid #e3e6eb;vertical-align:top}");
            b.Append("th{font-size:12px;text-transform:uppercase;letter-spacing:.04em;color:#5b6270;background:#f6f8fb}");
            b.Append(".s0{background:#e4f5ea;color:#17692f}.s1{background:#e5eefb;color:#1b4e9b}.s2{background:#fdeede;color:#98500b}.s3{background:#fbf3d0;color:#7a5d00}");
            b.Append("tr.r td:first-child{white-space:nowrap}footer{margin-top:30px;font-size:12px;color:#5b6270}");
            b.Append("@media print{body{margin:10px}}</style></head><body>");
            b.Append("<h1>PatchVice compared with ").Append(H(r.ToolName)).Append("</h1>");
            b.Append("<p class=\"muted\">").Append(H(string.IsNullOrEmpty(pcLabel) ? "This PC" : pcLabel)).Append(" &middot; ").Append(H(r.At.ToString("d MMMM yyyy HH:mm", CultureInfo.InvariantCulture))).Append("</p>");
            b.Append("<div class=\"sum\">").Append(H(r.Summary)).Append("</div>");
            b.Append("<div class=\"chips\"><span class=\"s0\">Both: ").Append(r.Both).Append("</span><span class=\"s1\">Only PatchVice: ").Append(r.OnlyPatchVice)
                .Append("</span><span class=\"s2\">Only ").Append(H(r.ToolName)).Append(": ").Append(r.OnlyVendor).Append("</span><span class=\"s3\">Different version: ").Append(r.Different).Append("</span></div>");
            if (r.Rows.Count > 0)
            {
                b.Append("<table><thead><tr><th>Result</th><th>Update</th><th>Kind</th><th>PatchVice</th><th>").Append(H(r.ToolName)).Append("</th><th>Why</th></tr></thead><tbody>");
                foreach (CompareRow w in r.Rows)
                {
                    b.Append("<tr class=\"r\"><td><span class=\"chips\"><span class=\"s").Append((int)w.Status).Append("\">").Append(H(StatusWord(w.Status, r.ToolName))).Append("</span></span></td>");
                    b.Append("<td>").Append(H(w.Title)).Append("</td><td>").Append(H(w.Kind)).Append("</td>");
                    b.Append("<td>").Append(H(Join(w.PatchViceId, w.PatchViceVersion))).Append("</td><td>").Append(H(Join(w.VendorId, w.VendorVersion))).Append("</td>");
                    b.Append("<td>").Append(H(w.Reason)).Append("</td></tr>");
                }
                b.Append("</tbody></table>");
            }
            else b.Append("<p>There is nothing to list.</p>");
            if (r.Notes.Count > 0)
            {
                b.Append("<h2>Notes</h2>");
                foreach (string n in r.Notes) b.Append("<p>").Append(H(n)).Append("</p>");
            }
            b.Append("<footer>Made by PatchVice").Append(string.IsNullOrEmpty(version) ? "" : " " + H(version)).Append(". PatchVice only reads the report of the other tool; it did not install anything.</footer>");
            b.Append("</body></html>\n");
            return b.ToString();
        }

        static string Join(string id, string version)
        {
            if (string.IsNullOrEmpty(id) && string.IsNullOrEmpty(version)) return "";
            if (string.IsNullOrEmpty(id)) return version;
            if (string.IsNullOrEmpty(version)) return id;
            return version + " (" + id + ")";
        }

        // ---------- JSON for /compare /json ----------

        public static string Json(CompareResult r, string version, DateTime now)
        {
            JsonWriter w = new JsonWriter();
            w.Begin(null);
            w.Num("schema", 1);
            w.Str("tool", "PatchVice");
            w.Str("version", version);
            w.Str("time", now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));
            w.Str("vendor", Vendors.Name(r.Vendor));
            w.Str("vendorTool", r.ToolName);
            w.Bool("historyOnly", r.HistoryOnly);
            w.Str("summary", r.Summary);
            w.Begin("counts");
            w.Num("patchVice", r.PatchViceCount);
            w.Num("vendorTool", r.VendorCount);
            w.Num("both", r.Both);
            w.Num("onlyPatchVice", r.OnlyPatchVice);
            w.Num("onlyVendorTool", r.OnlyVendor);
            w.Num("differentVersion", r.Different);
            w.End();
            w.BeginArray("rows");
            foreach (CompareRow c in r.Rows)
            {
                w.Begin(null);
                w.Str("result", c.Status.ToString());
                w.Str("title", c.Title);
                w.Str("kind", c.Kind);
                w.Str("patchViceId", c.PatchViceId);
                w.Str("patchViceVersion", c.PatchViceVersion);
                w.Str("vendorToolId", c.VendorId);
                w.Str("vendorToolVersion", c.VendorVersion);
                w.Str("installed", c.Installed);
                w.Str("why", c.Reason);
                w.End();
            }
            w.End();
            w.BeginArray("notes");
            foreach (string n in r.Notes) w.Raw(null, JsonWriter.Quote(n));
            w.End();
            w.End();
            return w.ToString();
        }
    }
}
