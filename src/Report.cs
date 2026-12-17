namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Net;
    using System.Text;

    // The reports of the This PC pages: one HTML file (self-contained), CSV tables, and the text for a ticket.
    public static class PcReport
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // The list separator of the user's language for a CSV file that Excel opens by double click.
        public static string ListSeparator()
        {
            try
            {
                string s = CultureInfo.CurrentCulture.TextInfo.ListSeparator;
                if (!string.IsNullOrEmpty(s) && (s == ";" || s == ",")) return s;
            }
            catch (Exception) { }
            return ",";
        }

        public static string Esc(string s)
        {
            return WebUtility.HtmlEncode(s ?? "");
        }

        // ---------- CSV ----------

        static void Row(StringBuilder b, string sep, params string[] cells)
        {
            for (int i = 0; i < cells.Length; i++)
            {
                if (i > 0) b.Append(sep);
                b.Append(SafeIo.CsvCell(cells[i], sep));
            }
            b.Append("\r\n");
        }

        public static string UpdatesCsv(IEnumerable<UpdateFinding> findings, string sep)
        {
            StringBuilder b = new StringBuilder();
            Row(b, sep, "Kind", "Title", "State", "Severity", "Installed version", "New version", "Release date", "Size (bytes)", "Restart", "Id", "Category", "Reason", "Download");
            if (findings != null)
                foreach (UpdateFinding f in findings)
                {
                    CatalogUpdate u = f.Update;
                    Row(b, sep, Vendors.KindName(u.Kind), u.Title, PcText.StateText(f.State), PcText.SeverityText(u.Severity), f.InstalledVersion, u.Version,
                        u.ReleaseDate.HasValue ? u.ReleaseDate.Value.ToString("yyyy-MM-dd", Inv) : "", u.Size > 0 ? u.Size.ToString(Inv) : "",
                        u.Reboot == RebootBehavior.None && !u.RebootRequired ? "No" : "Yes", u.Id, u.Category, f.Reason, u.DownloadUrl);
                }
            return b.ToString();
        }

        public static string DriversCsv(IEnumerable<InstalledDriver> drivers, string sep)
        {
            StringBuilder b = new StringBuilder();
            Row(b, sep, "Device", "Class", "Provider", "Version", "Date", "INF", "Hardware id");
            if (drivers != null)
                foreach (InstalledDriver d in drivers)
                    Row(b, sep, d.DeviceName, d.DeviceClass, d.Provider, d.DriverVersion, d.DriverDate.HasValue ? d.DriverDate.Value.ToString("yyyy-MM-dd", Inv) : "", d.InfName,
                        d.HardwareIds != null && d.HardwareIds.Count > 0 ? d.HardwareIds[0] : "");
            return b.ToString();
        }

        public static string AppsCsv(IEnumerable<InstalledApp> apps, string sep)
        {
            StringBuilder b = new StringBuilder();
            Row(b, sep, "Name", "Version", "Publisher");
            if (apps != null) foreach (InstalledApp a in apps) Row(b, sep, a.Name, a.Version, a.Publisher);
            return b.ToString();
        }

        public static string HistoryCsv(IEnumerable<HistoryEntry> entries, string sep)
        {
            StringBuilder b = new StringBuilder();
            Row(b, sep, "Time", "Computer", "Vendor", "Kind", "Title", "Id", "From", "To", "Result", "Exit code", "Message", "Log");
            if (entries != null)
                foreach (HistoryEntry e in entries)
                    Row(b, sep, e.Time.ToString("yyyy-MM-dd HH:mm:ss", Inv), e.Computer, e.Vendor, e.Kind, e.Title, e.Id, e.FromVersion, e.ToVersion,
                        PcText.ResultText(e.Result), e.ExitCode.ToString(Inv), e.Message, e.LogFile);
            return b.ToString();
        }

        // ---------- the text for a ticket ----------

        public static string Ticket(DeviceInfo d, ScanResult scan, IList<HistoryEntry> history)
        {
            StringBuilder b = new StringBuilder();
            string nl = "\r\n";
            if (d == null && scan != null) d = scan.Device;
            if (d == null) return "PatchVice: this PC has not been scanned yet." + nl;
            b.Append("PatchVice report for ").Append(d.ComputerName ?? "this PC").Append(nl);
            b.Append(PcText.ModelText(d));
            if (PcText.SerialText(d) != null) b.Append(", serial ").Append(PcText.SerialText(d));
            if (!string.IsNullOrEmpty(d.SystemId)) b.Append(", model id ").Append(d.SystemId);
            b.Append(nl);
            b.Append("BIOS ").Append(PcText.BiosText(d)).Append(nl);
            b.Append(PcText.WindowsText(d)).Append(", BitLocker: ").Append(d.BitLockerProtectionOn.HasValue ? (d.BitLockerProtectionOn.Value ? "on" : "off") : "not known")
                .Append(", ").Append(PcText.PowerText(d)).Append(nl);
            if (d.RebootPending == true) b.Append("A restart is pending.").Append(nl);
            if (scan == null)
            {
                b.Append("Not scanned yet.").Append(nl);
                return b.ToString();
            }
            b.Append("Scanned ").Append(PcText.FormatDateTime(d.ScannedAt));
            if (scan.Catalog != null) b.Append(" against the ").Append(Vendors.Name(scan.Catalog.Vendor == Vendor.Unknown ? d.Vendor : scan.Catalog.Vendor)).Append(" catalog").Append(scan.Catalog.FromCache ? " (cached)" : "");
            b.Append(".").Append(nl).Append(nl);
            StatusLine st = PcText.Status(scan, d);
            b.Append(st.Headline).Append(".").Append(nl);
            if (scan.Supported && scan.Error == null)
                foreach (UpdateFinding f in scan.Findings)
                {
                    if (f.State != UpdateState.Available) continue;
                    CatalogUpdate u = f.Update;
                    b.Append("- ").Append(Vendors.KindName(u.Kind)).Append(": ").Append(u.Title).Append(' ').Append(PcText.VersionChangeAscii(f))
                        .Append(" (").Append(PcText.SeverityText(u.Severity).ToLowerInvariant()).Append(")").Append(nl);
                }
            else if (!string.IsNullOrEmpty(st.Detail)) b.Append(st.Detail).Append(nl);
            if (history != null && history.Count > 0)
            {
                b.Append(nl).Append("Recent installs:").Append(nl);
                int n = 0;
                foreach (HistoryEntry e in history)
                {
                    if (++n > 8) break;
                    b.Append("- ").Append(e.Time.ToString("yyyy-MM-dd HH:mm", Inv)).Append(' ').Append(e.Title).Append(": ").Append(PcText.ResultText(e.Result)).Append(nl);
                }
            }
            if (scan.Warnings.Count > 0)
            {
                b.Append(nl).Append("Notes:").Append(nl);
                foreach (string w in scan.Warnings) b.Append("- ").Append(w).Append(nl);
            }
            return b.ToString();
        }

        // The history alone as ticket text.
        public static string HistoryTicket(string computer, IList<HistoryEntry> history)
        {
            StringBuilder b = new StringBuilder();
            string nl = "\r\n";
            b.Append("PatchVice install history for ").Append(computer ?? "this PC").Append(nl);
            if (history == null || history.Count == 0) { b.Append("Nothing has been installed yet.").Append(nl); return b.ToString(); }
            foreach (HistoryEntry e in history)
            {
                b.Append("- ").Append(e.Time.ToString("yyyy-MM-dd HH:mm", Inv)).Append(' ').Append(e.Title);
                if (!string.IsNullOrEmpty(e.FromVersion) || !string.IsNullOrEmpty(e.ToVersion)) b.Append(" (").Append(e.FromVersion ?? "?").Append(" -> ").Append(e.ToVersion ?? "?").Append(")");
                b.Append(": ").Append(PcText.ResultText(e.Result));
                if (e.ExitCode != 0) b.Append(", exit code ").Append(e.ExitCode);
                b.Append(nl);
            }
            return b.ToString();
        }

        // ---------- the HTML report ----------

        const string Css =
            ":root{--bg:#f4f5f7;--card:#fff;--text:#1b1d21;--text2:#5a606b;--line:#dfe2e8;--accent:#0b6cd6;--soft:#e3effc;--ok:#127a3a;--warn:#9a5b00;--bad:#b3261e}" +
            "@media (prefers-color-scheme:dark){:root{--bg:#16181c;--card:#20232a;--text:#eceef2;--text2:#a2a8b3;--line:#363a44;--accent:#6cb0ff;--soft:#26364d;--ok:#5ad083;--warn:#f0b24d;--bad:#ff8c84}}" +
            "*{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--text);font:14px/1.5 'Segoe UI',system-ui,sans-serif}" +
            "main{max-width:1000px;margin:0 auto;padding:28px 20px 48px}h1{font-size:24px;margin:0 0 2px}h2{font-size:16px;margin:28px 0 10px}" +
            ".sub{color:var(--text2);margin:0 0 18px}.card{background:var(--card);border:1px solid var(--line);border-radius:8px;padding:14px 18px}" +
            ".grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(230px,1fr));gap:10px 24px}.k{color:var(--text2);font-size:12px}.v{font-weight:600;word-break:break-word}" +
            ".status{border-left:5px solid var(--accent);font-size:17px;font-weight:600}.status.good{border-color:var(--ok)}.status.warn{border-color:var(--warn)}.status.bad{border-color:var(--bad)}" +
            ".status small{display:block;font-weight:400;color:var(--text2);font-size:13px;margin-top:2px}" +
            "table{width:100%;border-collapse:collapse;background:var(--card);border:1px solid var(--line);border-radius:8px;overflow:hidden}" +
            "th,td{text-align:left;padding:7px 10px;border-bottom:1px solid var(--line);vertical-align:top;font-size:13px}th{background:var(--soft);color:var(--text2);font-weight:600}tr:last-child td{border-bottom:0}" +
            ".chip{display:inline-block;padding:1px 9px;border-radius:10px;font-size:12px;font-weight:600;background:var(--soft);color:var(--accent);white-space:nowrap}" +
            ".chip.critical,.chip.bad{background:transparent;border:1px solid var(--bad);color:var(--bad)}.chip.good{border:1px solid var(--ok);background:transparent;color:var(--ok)}.chip.warn{border:1px solid var(--warn);background:transparent;color:var(--warn)}" +
            ".muted{color:var(--text2)}footer{margin-top:32px;color:var(--text2);font-size:12px}a{color:var(--accent)}" +
            "@media print{body{background:#fff}.card,table{border-color:#bbb}}";

        static string Chip(string text, string cls)
        {
            return "<span class=\"chip " + Esc(cls) + "\">" + Esc(text) + "</span>";
        }

        static void Field(StringBuilder b, string label, string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            b.Append("<div><div class=\"k\">").Append(Esc(label)).Append("</div><div class=\"v\">").Append(Esc(value)).Append("</div></div>");
        }

        static string SeverityClass(Severity s)
        {
            return s == Severity.Critical ? "critical" : s == Severity.Optional ? "" : "good";
        }

        static string SafeHref(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u) || u.Scheme != Uri.UriSchemeHttps) return null;
            return u.AbsoluteUri;
        }

        public static string Html(DeviceInfo d, ScanResult scan, IList<HistoryEntry> history, DateTime now)
        {
            if (d == null && scan != null) d = scan.Device;
            StringBuilder b = new StringBuilder();
            string title = "PatchVice report" + (d != null && !string.IsNullOrEmpty(d.ComputerName) ? " for " + d.ComputerName : "");
            b.Append("<!DOCTYPE html>\n<html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">");
            b.Append("<title>").Append(Esc(title)).Append("</title><style>").Append(Css).Append("</style></head><body><main>\n");
            b.Append("<h1>").Append(Esc(title)).Append("</h1>\n");
            b.Append("<p class=\"sub\">Made ").Append(Esc(PcText.FormatDateTime(now))).Append(" with PatchVice ").Append(Esc(AppInfo.Version)).Append("</p>\n");
            if (d == null)
            {
                b.Append("<div class=\"card\">This PC has not been scanned yet.</div>");
            }
            else
            {
                StatusLine st = PcText.Status(scan, d);
                string tone = st.Tone == StatusTone.Good ? "good" : st.Tone == StatusTone.Warn ? "warn" : st.Tone == StatusTone.Bad ? "bad" : "";
                b.Append("<div class=\"card status ").Append(tone).Append("\">").Append(Esc(st.Headline));
                if (!string.IsNullOrEmpty(st.Detail)) b.Append("<small>").Append(Esc(st.Detail)).Append("</small>");
                b.Append("</div>\n<h2>This PC</h2>\n<div class=\"card grid\">");
                Field(b, "Computer", d.ComputerName);
                Field(b, "Model", PcText.ModelText(d));
                Field(b, "Serial number", PcText.SerialText(d));
                Field(b, "Model id", d.SystemId);
                Field(b, "BIOS", PcText.BiosText(d));
                Field(b, "Windows", PcText.WindowsText(d));
                Field(b, "BitLocker", d.BitLockerProtectionOn.HasValue ? (d.BitLockerProtectionOn.Value ? "On" : "Off") : "Not known");
                Field(b, "Power", PcText.PowerText(d));
                Field(b, "Restart pending", d.RebootPending == true ? "Yes" : d.RebootPending == false ? "No" : "Not known");
                Field(b, "Scanned", PcText.FormatDateTime(d.ScannedAt));
                b.Append("</div>\n");
                if (scan != null && scan.Supported && scan.Error == null)
                {
                    b.Append("<h2>Updates</h2>\n");
                    foreach (UpdateKind k in PcText.ListOrder)
                    {
                        List<UpdateFinding> items = new List<UpdateFinding>();
                        foreach (UpdateFinding f in scan.Findings) if (f.Update.Kind == k && f.State != UpdateState.NotApplicable) items.Add(f);
                        if (items.Count == 0) continue;
                        b.Append("<h3 class=\"muted\" style=\"font-size:13px;margin:16px 0 6px\">").Append(Esc(PcText.GroupTitle(k))).Append("</h3>\n");
                        b.Append("<table><tr><th>Update</th><th>Installed</th><th>Available</th><th>Released</th><th>Size</th><th>Severity</th><th>State</th></tr>\n");
                        foreach (UpdateFinding f in items)
                        {
                            CatalogUpdate u = f.Update;
                            string href = SafeHref(u.ReleaseNotesUrl);
                            b.Append("<tr><td>");
                            if (href != null) b.Append("<a href=\"").Append(Esc(href)).Append("\">").Append(Esc(u.Title)).Append("</a>"); else b.Append(Esc(u.Title));
                            if (!string.IsNullOrEmpty(f.Reason)) b.Append("<div class=\"muted\">").Append(Esc(f.Reason)).Append("</div>");
                            b.Append("</td><td>").Append(Esc(f.InstalledVersion)).Append("</td><td>").Append(Esc(u.Version)).Append("</td><td>").Append(Esc(PcText.FormatDate(u.ReleaseDate)))
                                .Append("</td><td>").Append(Esc(PcText.FormatSize(u.Size))).Append("</td><td>").Append(Chip(PcText.SeverityText(u.Severity), SeverityClass(u.Severity)))
                                .Append("</td><td>").Append(Chip(PcText.StateText(f.State), f.State == UpdateState.Available ? "warn" : f.State == UpdateState.UpToDate ? "good" : "")).Append("</td></tr>\n");
                        }
                        b.Append("</table>\n");
                    }
                }
                if (scan != null && scan.Warnings.Count > 0)
                {
                    b.Append("<h2>Notes</h2>\n<div class=\"card\"><ul style=\"margin:0;padding-left:20px\">");
                    foreach (string w in scan.Warnings) b.Append("<li>").Append(Esc(w)).Append("</li>");
                    b.Append("</ul></div>\n");
                }
            }
            if (history != null && history.Count > 0)
            {
                b.Append("<h2>Install history</h2>\n<table><tr><th>Time</th><th>Update</th><th>From</th><th>To</th><th>Result</th><th>Exit code</th></tr>\n");
                int n = 0;
                foreach (HistoryEntry e in history)
                {
                    if (++n > 200) break;
                    int tone = PcText.ResultTone(e.Result);
                    b.Append("<tr><td>").Append(Esc(e.Time.ToString("yyyy-MM-dd HH:mm", Inv))).Append("</td><td>").Append(Esc(e.Title));
                    if (!string.IsNullOrEmpty(e.Message)) b.Append("<div class=\"muted\">").Append(Esc(e.Message)).Append("</div>");
                    b.Append("</td><td>").Append(Esc(e.FromVersion)).Append("</td><td>").Append(Esc(e.ToVersion)).Append("</td><td>")
                        .Append(Chip(PcText.ResultText(e.Result), tone == 0 ? "good" : tone == 1 ? "warn" : tone == 2 ? "bad" : "")).Append("</td><td>").Append(e.ExitCode).Append("</td></tr>\n");
                }
                b.Append("</table>\n");
            }
            b.Append("<footer>PatchVice finds BIOS, driver, firmware and software updates for Dell, HP and Lenovo PCs from the vendors' own catalogs.</footer>\n</main></body></html>\n");
            return b.ToString();
        }
    }
}
