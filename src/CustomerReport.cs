namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Threading;

    // 1.6 (R): the report for a customer: one HTML file with no script and no outside address, made to be printed on A4.
    // Every text that comes from a report, a hold, an approval or the typed name is encoded. A figure the data cannot support is
    // left out or said to be a lower number; nothing is guessed.
    public sealed class CustomerReportOptions
    {
        public const int MaxCustomerLength = 100;
        public const int DefaultDays = 30;

        public string Customer;
        // Local dates, both included.
        public DateTime From, To;
        // The appendix with the names of the PCs.
        public bool IncludePcs = true;
        // Local time the report is made.
        public DateTime Now = DateTime.Now;
        public CultureInfo Culture = CultureInfo.CurrentCulture;
        // Files of the store that could not be read, and whether there are more reports than were read.
        public int Skipped;
        public bool Capped;

        public static CustomerReportOptions Last(DateTime now)
        {
            CustomerReportOptions o = new CustomerReportOptions();
            o.Now = now;
            o.To = now.Date;
            o.From = now.Date.AddDays(1 - DefaultDays);
            return o;
        }
    }

    public static class CustomerReport
    {
        // Marks a cell of numbers. Encode turns control characters into blanks, so no text from the data can carry it.
        const string Num = "\u0001";
        const int MaxAdvisories = 500;
        const int SilentDays = 14;
        const int MaxFailures = 500; // 1.6 review

        // One update on one PC.
        sealed class Event
        {
            public FleetReport Pc;
            public FleetReportRecent Entry;
        }

        sealed class Failure
        {
            public string Title, Version;
            public readonly Dictionary<string, bool> Pcs = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, bool> Later = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        }

        public static string Encode(string s)
        {
            if (s == null) return "";
            StringBuilder b = new StringBuilder(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { b.Append(c).Append(s[++i]); continue; }
                if (char.IsSurrogate(c) || c == '\uFFFE' || c == '\uFFFF') { b.Append('\uFFFD'); continue; }
                if (c < ' ' || (c >= '\u007F' && c <= '\u009F') || HoldFeed.IsHiddenMark(c)) { b.Append(' '); continue; }
                switch (c)
                {
                    case '&': b.Append("&amp;"); break;
                    case '<': b.Append("&lt;"); break;
                    case '>': b.Append("&gt;"); break;
                    case '"': b.Append("&quot;"); break;
                    case '\'': b.Append("&#39;"); break;
                    default: b.Append(c); break;
                }
            }
            return b.ToString();
        }

        // holds, approvals: null when the list could not be read.
        public static string Build(IEnumerable<FleetReport> reports, HoldFeed holds, ApprovalFeed approvals, CustomerReportOptions o)
        {
            CultureInfo culture = o.Culture ?? CultureInfo.CurrentCulture;
            Func<DateTime, string> date = delegate (DateTime d) { return Encode(d.ToString("D", culture)); };
            Func<int, string> num = delegate (int n) { return Encode(n.ToString("N0", culture)); };
            DateTime from = o.From.Date, to = o.To.Date < from ? from : o.To.Date;
            DateTime nowUtc = o.Now.ToUniversalTime();
            List<FleetReport> pcs = CentralRollout.OnePerPc(reports);

            string customer = HoldFeed.CleanReason(o.Customer);
            if (customer.Length > CustomerReportOptions.MaxCustomerLength) customer = customer.Substring(0, CustomerReportOptions.MaxCustomerLength);
            string heading = customer.Length == 0 ? "Update report" : "Update report for " + customer;

            StringBuilder h = new StringBuilder();
            h.Append("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n");
            h.Append("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'\">\n");
            h.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
            h.Append("<title>").Append(Encode(heading)).Append("</title>\n<style>\n").Append(Style).Append("</style>\n</head>\n<body>\n<main>\n");
            h.Append("<h1>").Append(Encode(heading)).Append("</h1>\n");
            h.Append("<p class=\"lead\">").Append(date(from)).Append(" to ").Append(date(to)).Append(". Made on ").Append(date(o.Now)).Append(".</p>\n");
            h.Append("<p>This report is about the updates of the PCs: programs that run the hardware (drivers), the built-in software of the PC and its parts (BIOS and firmware) and vendor software.</p>\n");

            if (pcs.Count == 0)
            {
                h.Append("<p class=\"note\">No PC has reported, so there are no figures for this period.</p>\n");
                if (o.Skipped > 0) h.Append("<p class=\"note\">").Append(num(o.Skipped)).Append(" report files could not be read.</p>\n");
                return h.Append("</main>\n</body>\n</html>\n").ToString();
            }

            // ---------- what the data covers ----------

            DateTime earliest = DateTime.MaxValue, complete = DateTime.MinValue, oldestReport = DateTime.MaxValue, newestReport = DateTime.MinValue;
            int old = 0, cut = 0, itemsCut = 0, shortData = 0, endedEarly = 0, inPeriod = 0;
            // The end of the data: a PC that reported in the last two days is up to date, also when the period ends today.
            DateTime lastDay = o.Now.Date.AddDays(-2) < to ? o.Now.Date.AddDays(-2) : to;
            foreach (FleetReport r in pcs)
            {
                DateTime written = r.Written.ToLocalTime();
                DateTime start = CoverageStart(r);
                if (start < earliest) earliest = start;
                if (start > complete) complete = start;
                if (start > from) shortData++;
                if (written < oldestReport) oldestReport = written;
                if (written > newestReport) newestReport = written;
                if (written.Date < lastDay) endedEarly++;
                if (written.Date >= from) inPeriod++;
                if (!r.RecentCut.HasValue) old++;
                if (r.RecentCut == true) cut++;
                if (r.ItemsCut) itemsCut++;
            }

            // ---------- what happened in the period ----------

            Dictionary<string, string> titles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), kinds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (FleetReport r in pcs)
            {
                foreach (FleetReportItem i in r.Items) Learn(titles, kinds, i.Key, i.Title, i.Kind);
                foreach (FleetReportRecent e in r.Recent) Learn(titles, kinds, e.Key, e.Title, e.Kind);
            }
            Dictionary<string, Event> installed = new Dictionary<string, Event>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, Failure> failures = new Dictionary<string, Failure>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, Dictionary<string, bool>> cves = new Dictionary<string, Dictionary<string, bool>>(StringComparer.Ordinal);
            Dictionary<string, bool> updatedPcs = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (FleetReport r in pcs)
                foreach (FleetReportRecent e in r.Recent)
                {
                    if (!In(e.When, from, to)) continue;
                    string version = (e.Version ?? "").Trim();
                    if (e.Result == FleetReportRecent.Installed)
                    {
                        Event had;
                        string id = r.Device + "|" + e.Key + "|" + version;
                        if (!installed.TryGetValue(id, out had)) installed[id] = had = new Event { Pc = r, Entry = e };
                        updatedPcs[r.Device] = true;
                        // 1.6 review: an install that was undone afterwards closes nothing.
                        if (r.Recent.Exists(delegate (FleetReportRecent x)
                        {
                            return x.Result == FleetReportRecent.RolledBack && x.When >= e.When && CentralApprovals.Same(x.Key, e.Key) &&
                                (string.IsNullOrWhiteSpace(x.Version) || CentralApprovals.Same(x.Version.Trim(), version));
                        })) continue;
                        foreach (string c in e.Cves)
                        {
                            Dictionary<string, bool> on;
                            if (!cves.TryGetValue(c, out on)) cves[c] = on = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                            on[r.Device] = true;
                        }
                    }
                    else
                    {
                        Failure f;
                        string id = e.Key + "|" + version;
                        if (!failures.TryGetValue(id, out f)) failures[id] = f = new Failure { Title = TitleOf(titles, e.Key), Version = version };
                        f.Pcs[r.Device] = true;
                        if (r.Recent.Exists(delegate (FleetReportRecent x)
                        {
                            return x.Result == FleetReportRecent.Installed && x.When > e.When && CentralApprovals.Same(x.Key, e.Key) && (version.Length == 0 || CentralApprovals.Same((x.Version ?? "").Trim(), version));
                        })) f.Later[r.Device] = true;
                    }
                }
            int failedInstalls = 0;
            foreach (Failure f in failures.Values) failedInstalls += f.Pcs.Count;

            // ---------- as the PCs are now ----------

            int waitingPcs = 0, waiting = 0, restarts = 0, overdue = 0, health = 0, errors = 0, stillFailing = 0, tools = 0, silent = 0;
            foreach (FleetReport r in pcs)
            {
                if (r.Waiting > 0) { waitingPcs++; waiting += r.Waiting; }
                if (r.RestartPending) { restarts++; if (r.Deadline.HasValue && r.Deadline.Value < nowUtc) overdue++; }
                if (r.Health > 0) health++;
                if (!string.IsNullOrEmpty(r.Error)) errors++;
                List<string> failed = r.ToSmartDevice().Status.FailedKeys;
                if (failed != null && failed.Count > 0) stillFailing++;
                if (r.Conflicts.Count > 0) tools++;
                if ((nowUtc - r.Written.ToUniversalTime()).TotalDays > SilentDays) silent++;
            }

            // ---------- the page ----------

            bool least = shortData > 0 || cut > 0 || endedEarly > 0 || o.Capped || o.Skipped > 0;
            h.Append("<h2>Summary</h2>\n<div class=\"tiles\">\n");
            Tile(h, num(pcs.Count), pcs.Count == 1 ? "PC reports" : "PCs report");
            Tile(h, num(installed.Count), installed.Count == 1 ? "update installed" : "updates installed");
            Tile(h, num(updatedPcs.Count), updatedPcs.Count == 1 ? "PC updated" : "PCs updated");
            Tile(h, num(failedInstalls), failedInstalls == 1 ? "install failed or undone" : "installs failed or undone");
            Tile(h, num(restarts), restarts == 1 ? "restart waiting" : "restarts waiting");
            h.Append("</div>\n");
            h.Append("<p class=\"small\">One update on one PC counts as one install.");
            if (least) h.Append(" Some data is missing (see \"How complete this report is\"), so read the figures of the period as the least that happened.");
            h.Append("</p>\n");

            h.Append("<h2>Updates installed, by kind</h2>\n");
            if (installed.Count == 0) h.Append("<p>The reports show no install in this period.</p>\n");
            else
            {
                Dictionary<string, int> byKind = new Dictionary<string, int>(StringComparer.Ordinal);
                Dictionary<string, Dictionary<string, bool>> kindPcs = new Dictionary<string, Dictionary<string, bool>>(StringComparer.Ordinal);
                foreach (Event ev in installed.Values)
                {
                    string k = ev.Entry.Kind;
                    if (k == null) kinds.TryGetValue(ev.Entry.Key, out k);
                    string label = CentralRollout.KindLabel(k);
                    if (label.Length == 0) label = "Kind not known";
                    int n;
                    byKind[label] = byKind.TryGetValue(label, out n) ? n + 1 : 1;
                    if (!kindPcs.ContainsKey(label)) kindPcs[label] = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                    kindPcs[label][ev.Pc.Device] = true;
                }
                List<string> labels = new List<string>(byKind.Keys);
                labels.Sort(delegate (string a, string b) { int c = byKind[b].CompareTo(byKind[a]); return c != 0 ? c : string.CompareOrdinal(a, b); });
                Head(h, "Kind", "#Installs", "#PCs");
                foreach (string l in labels) Row(h, Encode(l), Num + num(byKind[l]), Num + num(kindPcs[l].Count));
                h.Append("</tbody></table>\n");
            }

            h.Append("<h2>Installs that failed</h2>\n");
            if (failures.Count == 0) h.Append("<p>The reports show no failed install in this period.</p>\n");
            else
            {
                List<Failure> l = new List<Failure>(failures.Values);
                l.Sort(delegate (Failure a, Failure b) { int c = b.Pcs.Count.CompareTo(a.Pcs.Count); return c != 0 ? c : string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase); });
                h.Append("<p>Failed or undone installs. \"Installed later\" counts the PCs where a later try worked.</p>\n");
                Head(h, "Update", "Version", "#PCs", "#Installed later");
                for (int i = 0; i < l.Count && i < MaxFailures; i++) Row(h, Encode(l[i].Title), Encode(l[i].Version), Num + num(l[i].Pcs.Count), Num + num(l[i].Later.Count));
                h.Append("</tbody></table>\n");
                if (l.Count > MaxFailures) h.Append("<p>").Append(num(l.Count - MaxFailures)).Append(" more are not listed.</p>\n"); // 1.6 review
            }

            h.Append("<h2>Security advisories of the installed updates</h2>\n");
            if (old == pcs.Count) h.Append("<p>Not known: none of the PCs records advisory numbers yet.</p>\n");
            else if (cves.Count == 0) h.Append("<p>No advisory number is recorded for the installs of this period. That does not mean that the updates fixed no security problem.</p>\n");
            else
            {
                List<string> ids = new List<string>(cves.Keys);
                ids.Sort(StringComparer.Ordinal);
                h.Append("<p>").Append(num(ids.Count)).Append(ids.Count == 1 ? " advisory number (CVE) is" : " advisory numbers (CVE) are")
                    .Append(" named for updates installed in this period. The numbers come from the vendors and public advisories; the PCs were not tested for each problem.</p>\n");
                Head(h, "Advisory", "#PCs");
                for (int i = 0; i < ids.Count && i < MaxAdvisories; i++) Row(h, Encode(ids[i]), Num + num(cves[ids[i]].Count));
                h.Append("</tbody></table>\n");
                if (ids.Count > MaxAdvisories) h.Append("<p>").Append(num(ids.Count - MaxAdvisories)).Append(" more are not listed.</p>\n");
            }
            if (old > 0 && old < pcs.Count) h.Append("<p class=\"small\">PCs with an older version of the update program do not record advisory numbers.</p>\n");

            h.Append("<h2>The PCs today</h2>\n<p>These figures are from the latest report of each PC, not from the period.</p>\n");
            Head(h, "What", "#PCs");
            Row(h, "Updates still waiting" + (waiting > 0 ? " (" + num(waiting) + " in all)" : ""), Num + num(waitingPcs));
            Row(h, "A restart is waiting" + (overdue > 0 ? " (" + num(overdue) + " past the deadline)" : ""), Num + num(restarts));
            Row(h, "An update failed in the last " + FleetReport.ShortRecentDays + " days and has not worked since", Num + num(stillFailing));
            Row(h, "A device has a problem after an update", Num + num(health));
            Row(h, "The last update run reported a problem", Num + num(errors));
            Row(h, "Another update program is also active", Num + num(tools));
            Row(h, "No report for more than " + SilentDays + " days", Num + num(silent));
            h.Append("</tbody></table>\n");

            Holds(h, holds, titles, from, to, nowUtc, date);
            Approvals(h, approvals, titles, from, to, date, num);

            h.Append("<h2>How complete this report is</h2>\n<ul>\n");
            Item(h, num(pcs.Count) + (pcs.Count == 1 ? " PC has" : " PCs have") + " reported; " + num(inPeriod) + " of them in or after the period. PCs that do not report are not in any figure.");
            Item(h, "The oldest report used is from " + date(oldestReport) + ", the newest from " + date(newestReport) + ".");
            if (from < earliest.Date) Item(h, "<strong>The period is longer than the data.</strong> No report reaches back before " + date(earliest) + ".");
            if (shortData > 0) Item(h, "<strong>Installs and failures are missing at the start of the period</strong> for " + num(shortData) + (shortData == 1 ? " PC. Its" : " PCs. Their") +
                " lists do not reach back to " + date(from) + "." + (complete <= to ? " All PCs are covered from " + date(complete) + "." : ""));
            if (endedEarly > 0) Item(h, num(endedEarly) + (endedEarly == 1 ? " PC has" : " PCs have") + " not reported since " + date(lastDay) + ", so what happened there after the last report is missing.");
            if (old > 0) Item(h, num(old) + (old == 1 ? " PC has" : " PCs have") + " an older version that reports " + FleetReport.ShortRecentDays + " days only.");
            if (cut > 0) Item(h, num(cut) + (cut == 1 ? " PC had" : " PCs had") + " a list of installs that was cut because it was too long.");
            if (itemsCut > 0) Item(h, num(itemsCut) + (itemsCut == 1 ? " PC had" : " PCs had") + " a list of waiting updates that was cut.");
            if (o.Skipped > 0) Item(h, num(o.Skipped) + (o.Skipped == 1 ? " report file" : " report files") + " could not be read and " + (o.Skipped == 1 ? "is" : "are") + " not counted.");
            if (o.Capped) Item(h, "There are more reports than were read.");
            Item(h, "Installs made before the update program was set up on a PC are not known.");
            h.Append("</ul>\n");

            if (o.IncludePcs) Appendix(h, pcs, installed, failures, culture, num);
            return h.Append("</main>\n</body>\n</html>\n").ToString();
        }

        // The first day from which the lists of a report are complete (local time).
        static DateTime CoverageStart(FleetReport r)
        {
            int days = r.RecentCut.HasValue ? FleetReport.RecentDays : FleetReport.ShortRecentDays;
            DateTime start = r.Written.ToLocalTime().AddDays(-days);
            // A cut list only reaches back to its oldest entry. PatchVice 1.5 cut at the same length without saying so.
            if (r.RecentCut == true || (!r.RecentCut.HasValue && r.Recent.Count >= FleetReport.MaxRecent))
            {
                DateTime oldest = r.Written.ToLocalTime();
                foreach (FleetReportRecent e in r.Recent) if (e.When.ToLocalTime() < oldest) oldest = e.When.ToLocalTime();
                // The day of the oldest entry itself may be incomplete.
                if (oldest.Date.AddDays(1) > start) start = oldest.Date.AddDays(1);
            }
            return start.Date;
        }

        static bool In(DateTime utc, DateTime from, DateTime to)
        {
            DateTime d = utc.ToLocalTime().Date;
            return d >= from && d <= to;
        }

        static void Learn(Dictionary<string, string> titles, Dictionary<string, string> kinds, string key, string title, string kind)
        {
            if (string.IsNullOrEmpty(key)) return;
            if (!string.IsNullOrWhiteSpace(title) && !titles.ContainsKey(key)) titles[key] = title.Trim();
            if (!string.IsNullOrEmpty(kind) && !kinds.ContainsKey(key)) kinds[key] = kind;
        }

        static string TitleOf(Dictionary<string, string> titles, string key)
        {
            string t;
            return key != null && titles.TryGetValue(key, out t) ? t : key ?? "";
        }

        static void Holds(StringBuilder h, HoldFeed holds, Dictionary<string, string> titles, DateTime from, DateTime to, DateTime nowUtc, Func<DateTime, string> date)
        {
            h.Append("<h2>Updates that are held back</h2>\n");
            if (holds == null) { h.Append("<p>Not known: the list of held updates could not be read.</p>\n"); return; }
            // The list says when a hold ends, not when it began.
            List<HoldFeedEntry> l = new List<HoldFeedEntry>();
            foreach (HoldFeedEntry e in holds.Holds)
                if (!e.Until.HasValue || e.Until.Value > nowUtc || In(e.Until.Value, from, to)) l.Add(e);
            if (l.Count == 0) { h.Append("<p>No update is held back, and no hold on the list ended in this period.</p>\n"); return; }
            h.Append("<p>A held update is not installed on any PC until the hold ends. This is the list as it was when the report was made.</p>\n");
            Head(h, "Update", "Why", "Until");
            foreach (HoldFeedEntry e in l)
            {
                string title = TitleOf(titles, e.Key);
                if (title == e.Key)
                    foreach (KeyValuePair<string, string> t in titles)
                        if (FleetHoldKeys.Clean(t.Key) == e.Key) { title = t.Value; break; }
                string until = !e.Until.HasValue ? "Until released" : (e.Until.Value > nowUtc ? "" : "Ended ") + date(e.Until.Value.ToLocalTime());
                Row(h, Encode(title), Encode(e.Reason), until);
            }
            h.Append("</tbody></table>\n");
        }

        static void Approvals(StringBuilder h, ApprovalFeed approvals, Dictionary<string, string> titles, DateTime from, DateTime to, Func<DateTime, string> date, Func<int, string> num)
        {
            h.Append("<h2>Updates approved in this period</h2>\n");
            if (approvals == null) { h.Append("<p>Not known: the list of approvals could not be read.</p>\n"); return; }
            List<ApprovalEntry> l = new List<ApprovalEntry>();
            int undated = 0;
            foreach (ApprovalEntry e in approvals.Approved)
                if (!e.At.HasValue) undated++;
                else if (In(e.At.Value, from, to)) l.Add(e);
            l.Sort(delegate (ApprovalEntry a, ApprovalEntry b) { return a.At.Value.CompareTo(b.At.Value); });
            if (l.Count == 0) h.Append("<p>No approval on the list is from this period.</p>\n");
            else
            {
                Head(h, "Update", "Version", "Approved on", "Note");
                foreach (ApprovalEntry e in l)
                    Row(h, Encode(TitleOf(titles, e.Key)), Encode(e.Version ?? "All versions"), date(e.At.Value.ToLocalTime()), Encode(e.Note));
                h.Append("</tbody></table>\n");
            }
            h.Append("<p class=\"small\">Approvals that were withdrawn again are not kept.");
            if (undated > 0) h.Append(' ').Append(num(undated)).Append(undated == 1 ? " approval on the list has" : " approvals on the list have").Append(" no date.");
            h.Append("</p>\n");
        }

        static void Appendix(StringBuilder h, List<FleetReport> pcs, Dictionary<string, Event> installed, Dictionary<string, Failure> failures,
            CultureInfo culture, Func<int, string> num)
        {
            Dictionary<string, int> done = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase), bad = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (Event e in installed.Values) { int n; done[e.Pc.Device] = done.TryGetValue(e.Pc.Device, out n) ? n + 1 : 1; }
            foreach (Failure f in failures.Values)
                foreach (string pc in f.Pcs.Keys) { int n; bad[pc] = bad.TryGetValue(pc, out n) ? n + 1 : 1; }
            h.Append("<h2 class=\"appendix\">Appendix: the PCs</h2>\n<div class=\"pcs\">\n");
            Head(h, "PC", "Model", "Last report", "#Installed", "#Failed", "Notes");
            foreach (FleetReport r in pcs)
            {
                List<string> notes = new List<string>();
                if (r.RestartPending) notes.Add("Restart waiting");
                if (r.Health > 0) notes.Add("Device problem");
                if (!string.IsNullOrEmpty(r.Error)) notes.Add("Run problem");
                if (r.Conflicts.Count > 0) notes.Add("Other update program");
                if (!r.RecentCut.HasValue) notes.Add("Older version");
                if (r.RecentCut == true || r.ItemsCut) notes.Add("List cut");
                int i, f;
                done.TryGetValue(r.Device, out i);
                bad.TryGetValue(r.Device, out f);
                Row(h, Encode(r.Device), Encode(r.Model), Encode(r.Written.ToLocalTime().ToString("d", culture)), Num + num(i), Num + num(f), Encode(string.Join(", ", notes.ToArray())));
            }
            h.Append("</tbody></table>\n</div>\n");
        }

        // ---------- HTML ----------

        static void Tile(StringBuilder h, string figure, string words)
        {
            h.Append("<div class=\"tile\"><b>").Append(figure).Append("</b><span>").Append(words).Append("</span></div>\n");
        }

        // "#" marks a column of numbers. The words are the report's own.
        static void Head(StringBuilder h, params string[] cells)
        {
            h.Append("<table><thead><tr>");
            foreach (string c in cells) h.Append(c.StartsWith("#", StringComparison.Ordinal) ? "<th class=\"n\">" + c.Substring(1) : "<th>" + c).Append("</th>");
            h.Append("</tr></thead><tbody>\n");
        }

        // The cells are encoded already. A cell of numbers starts with Num.
        static void Row(StringBuilder h, params string[] cells)
        {
            h.Append("<tr>");
            for (int i = 0; i < cells.Length; i++)
            {
                string c = cells[i];
                // The first column is always words.
                if (i > 0 && c.StartsWith(Num, StringComparison.Ordinal)) h.Append("<td class=\"n\">").Append(c.Substring(1));
                else h.Append("<td>").Append(c);
                h.Append("</td>");
            }
            h.Append("</tr>\n");
        }

        static void Item(StringBuilder h, string html)
        {
            h.Append("<li>").Append(html).Append("</li>\n");
        }

        const string Style =
            "@page { size: A4; margin: 16mm 14mm; }\n" +
            "* { box-sizing: border-box; }\n" +
            "html { background: #ffffff; color-scheme: light; }\n" +
            "body { margin: 0; background: #ffffff; color: #1d2126; font: 10.5pt/1.45 \"Segoe UI\", Arial, sans-serif; }\n" +
            "main { max-width: 182mm; margin: 0 auto; padding: 10mm 4mm; overflow-wrap: anywhere; word-wrap: break-word; }\n" +
            "h1 { font-size: 20pt; margin: 0 0 2mm; }\n" +
            "h2 { font-size: 13pt; margin: 8mm 0 2mm; padding-bottom: 1mm; border-bottom: 1.5pt solid #3b5bdb; break-after: avoid; page-break-after: avoid; }\n" +
            "h2.appendix { break-before: page; page-break-before: always; }\n" +
            "p { margin: 2mm 0; }\n" +
            ".lead { color: #4a525c; font-size: 11.5pt; }\n" +
            ".small { color: #4a525c; font-size: 9pt; }\n" +
            ".note { border-left: 3pt solid #b7791f; padding: 1mm 3mm; }\n" +
            ".tiles { display: flex; flex-wrap: wrap; gap: 3mm; margin: 3mm 0; }\n" +
            ".tile { flex: 1 1 30mm; border: 0.75pt solid #c9d0d8; border-radius: 2mm; padding: 2.5mm 3mm; break-inside: avoid; page-break-inside: avoid; }\n" +
            ".tile b { display: block; font-size: 17pt; }\n" +
            ".tile span { color: #4a525c; font-size: 9pt; }\n" +
            "table { width: 100%; border-collapse: collapse; margin: 2mm 0; font-size: 9.5pt; }\n" +
            "th, td { text-align: left; vertical-align: top; padding: 1.2mm 2mm; border-bottom: 0.5pt solid #d5dae0; }\n" +
            "th { background: #eef1f5; }\n" +
            "th.n, td.n { text-align: right; white-space: nowrap; }\n" +
            "thead { display: table-header-group; }\n" +
            ".pcs td:first-child { white-space: nowrap; }\n" +
            "tr { break-inside: avoid; page-break-inside: avoid; }\n" +
            "@media print { main { max-width: none; padding: 0; } th { -webkit-print-color-adjust: exact; print-color-adjust: exact; } }\n";

        // Atomic: the file is complete or it is not there.
        public static void Save(string path, string html)
        {
            SafeIo.WriteAtomic(path, new UTF8Encoding(false).GetBytes(html));
        }

        public static bool GoodFileName(string path)
        {
            return !string.IsNullOrWhiteSpace(path) && (path.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".htm", StringComparison.OrdinalIgnoreCase));
        }
    }

    // PatchVice.exe /central /report /out <file> [/from <date>] [/to <date>] [/customer <name>] [/nopcs]
    public static class CustomerReportCli
    {
        public const string Usage = "  PatchVice.exe /central /report /out <file.html> [/from <yyyy-MM-dd>] [/to <yyyy-MM-dd>] [/customer <name>] [/nopcs]\r\n" +
                                    "                                             writes the report for a customer from the reports of the store";

        public static int Run(string[] args, CentralCli.Deps deps, Action<string> say)
        {
            return Run(args, deps, DateTime.Now, say);
        }

        public static int Run(string[] args, CentralCli.Deps deps, DateTime now, Action<string> say)
        {
            string outFile = null, customer = null;
            DateTime? from = null, to = null;
            bool noPcs = false;
            for (int i = 2; i < args.Length; i++)
            {
                string name = (args[i] ?? "").Trim().TrimStart('-', '/').ToLowerInvariant();
                if (name == "nopcs") { noPcs = true; continue; }
                if (name != "out" && name != "from" && name != "to" && name != "customer") return Fail(say, "PatchVice does not know \"" + args[i] + "\" after /report.");
                if (i + 1 >= args.Length) return Fail(say, "/" + name + " needs a value.");
                string value = args[++i];
                if (name == "out") outFile = value;
                else if (name == "customer") customer = value;
                else
                {
                    DateTime d;
                    if (!DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) || d.Year < 2000 || d.Year > 2100)
                        return Fail(say, "/" + name + " needs a date written as yyyy-MM-dd.");
                    if (name == "from") from = d; else to = d;
                }
            }
            if (outFile == null) return Fail(say, "/report needs /out <file>.");
            if (!CustomerReport.GoodFileName(outFile)) return Fail(say, "Give the file a name that ends in .html.");
            CustomerReportOptions o = CustomerReportOptions.Last(now);
            if (to.HasValue) { o.To = to.Value; o.From = to.Value.AddDays(1 - CustomerReportOptions.DefaultDays); }
            if (from.HasValue) o.From = from.Value;
            if (o.From > o.To) return Fail(say, "/from is after /to.");
            o.Customer = customer;
            o.IncludePcs = !noPcs;

            string location = deps.Store();
            if (string.IsNullOrEmpty(location)) { say("No central store is set. Set the policy CentralStore, or set it in PatchVice."); return PatchCli.ExitFailed; }
            if (CentralLocation.KindOf(location) == CentralLocationKind.Invalid)
            {
                say("The address of the central store cannot be used. " + CentralLocation.WhatIsAllowed);
                return PatchCli.ExitFailed;
            }
            try
            {
                ICentralStore store = deps.Open(location);
                if (store == null) { say("Not signed in to the storage account. Sign in to the central store in PatchVice first."); return PatchCli.ExitFailed; }
                CentralReportSet set = CentralReports.Load(store, null, CentralReports.MaxReports, null, CancellationToken.None);
                o.Skipped = set.Skipped;
                o.Capped = set.Capped;
                HoldFeed holds = null;
                try { HoldDraft d = new HoldDraft(); d.Load(store); if (d.Problem == null) holds = d.Base ?? new HoldFeed(); }
                catch (CentralException ex) { say(ex.Message); }
                ApprovalFeed approvals = null;
                try { ApprovalDraft d = new ApprovalDraft(); d.Load(store); if (d.Problem == null) approvals = d.Base; }
                catch (CentralException ex) { say(ex.Message); }
                string html = CustomerReport.Build(set.Reports, holds, approvals, o);
                try { CustomerReport.Save(outFile, html); }
                catch (Exception ex) { say("PatchVice: the report could not be written: " + ex.Message); return PatchCli.ExitFailed; }
                say("The report was written to " + outFile + ". " + set.Summary());
                return PatchCli.ExitOk;
            }
            catch (CentralException ex) { say(ex.Message); }
            return PatchCli.ExitFailed;
        }

        static int Fail(Action<string> say, string why)
        {
            say("PatchVice: " + why);
            say(Usage);
            return PatchCli.ExitFailed;
        }
    }
}
