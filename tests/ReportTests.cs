namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Threading;

    // The words, the filter and the reports of the This PC pages.
    public static class ReportTests
    {
        static UpdateFinding F(string id, UpdateKind k, UpdateState s, Severity sev, string title, string installed, string version)
        {
            UpdateFinding f = new UpdateFinding();
            f.Update = new CatalogUpdate();
            f.Update.Id = id; f.Update.Kind = k; f.Update.Severity = sev; f.Update.Title = title; f.Update.Version = version; f.Update.Vendor = Vendor.Dell;
            f.State = s;
            f.InstalledVersion = installed;
            return f;
        }

        static ScanResult Scan(params UpdateFinding[] findings)
        {
            ScanResult r = new ScanResult();
            r.Device = TestKit.Device();
            r.Findings.AddRange(findings);
            PcService.Recount(r);
            return r;
        }

        public static void TestStatusBeforeScan()
        {
            StatusLine s = PcText.Status(null, TestKit.Device());
            T.Check(s.Headline.Contains("not been checked"), "report: status before a scan");
            T.Check(s.Detail.Contains("Dell"), "report: the vendor is named: " + s.Detail);
        }

        public static void TestStatusWithUpdates()
        {
            ScanResult r = Scan(F("a", UpdateKind.Bios, UpdateState.Available, Severity.Critical, "BIOS", "1.15.0", "1.17.1"),
                F("b", UpdateKind.Driver, UpdateState.Available, Severity.Recommended, "Wi-Fi", "1", "2"),
                F("c", UpdateKind.Driver, UpdateState.Available, Severity.Recommended, "GPU", "1", "2"),
                F("d", UpdateKind.Driver, UpdateState.Available, Severity.Recommended, "Audio", "1", "2"),
                F("e", UpdateKind.Firmware, UpdateState.Available, Severity.Recommended, "TB", "1", "2"),
                F("f", UpdateKind.Driver, UpdateState.UpToDate, Severity.Recommended, "BT", "1", "1"));
            StatusLine s = PcText.Status(r, r.Device);
            T.Equal("5 updates for this PC: 1 BIOS, 3 drivers, 1 firmware", s.Headline, "report: headline");
            T.Check(s.Tone == StatusTone.Warn, "report: a critical update is a warning");
            T.Check(s.Detail.Contains("critical") && s.Detail.Contains("BIOS"), "report: detail names critical and BIOS: " + s.Detail);
            T.Equal("1 BIOS, 3 drivers, 1 firmware", PcText.CountsText(r), "report: counts");
            ScanResult one = Scan(F("a", UpdateKind.Driver, UpdateState.Available, Severity.Optional, "Wi-Fi", "1", "2"));
            T.Equal("1 update for this PC: 1 driver", PcText.Status(one, one.Device).Headline, "report: one update");
        }

        public static void TestStatusUpToDateAndUnsupported()
        {
            ScanResult r = Scan(F("f", UpdateKind.Driver, UpdateState.UpToDate, Severity.Recommended, "BT", "1", "1"));
            StatusLine s = PcText.Status(r, r.Device);
            T.Equal("This PC is up to date", s.Headline, "report: up to date");
            T.Check(s.Tone == StatusTone.Good, "report: up to date is good");

            ScanResult other = new ScanResult();
            other.Supported = false;
            other.UnsupportedReason = "x";
            other.Device = new DeviceInfo();
            other.Device.Manufacturer = "ASUSTeK COMPUTER INC.";
            s = PcText.Status(other, other.Device);
            T.Equal("PatchVice supports Dell, HP and Lenovo PCs; this is ASUSTeK COMPUTER INC.", s.Headline, "report: other make");

            other.Device.IsVirtual = true;
            s = PcText.Status(other, other.Device);
            T.Check(s.Headline.Contains("virtual machine"), "report: virtual machine");

            ScanResult bad = Scan();
            bad.Error = "The Dell catalog could not be loaded: no network";
            s = PcText.Status(bad, bad.Device);
            T.Check(s.Tone == StatusTone.Bad && s.Detail.Contains("no network"), "report: an error is shown");
        }

        public static void TestFormats()
        {
            T.Equal("", PcText.FormatSize(0), "report: no size");
            T.Equal("512 B", PcText.FormatSize(512), "report: bytes");
            T.Equal("14.6 MB", PcText.FormatSize((long)(14.6 * 1024 * 1024)), "report: MB");
            T.Equal("612 MB", PcText.FormatSize(612L * 1024 * 1024), "report: big MB");
            T.Equal("1.5 GB", PcText.FormatSize((long)(1.5 * 1024 * 1024 * 1024)), "report: GB");
            DateTime now = new DateTime(2026, 12, 16, 12, 0, 0);
            T.Equal("just now", PcText.Ago(now.AddSeconds(-10), now), "report: just now");
            T.Equal("12 minutes ago", PcText.Ago(now.AddMinutes(-12), now), "report: minutes");
            T.Equal("3 hours ago", PcText.Ago(now.AddHours(-3), now), "report: hours");
            T.Equal("yesterday", PcText.Ago(now.AddHours(-30), now), "report: yesterday");
            T.Equal("1 Mar 2026", PcText.Ago(new DateTime(2026, 3, 1), now), "report: old date");
        }

        public static void TestFilter()
        {
            List<UpdateFinding> all = new List<UpdateFinding>();
            all.Add(F("a", UpdateKind.Bios, UpdateState.Available, Severity.Critical, "Latitude BIOS", "1.15.0", "1.17.1"));
            all.Add(F("b", UpdateKind.Driver, UpdateState.Available, Severity.Recommended, "Intel Wi-Fi Driver", "1", "2"));
            all.Add(F("c", UpdateKind.Driver, UpdateState.UpToDate, Severity.Recommended, "Bluetooth Driver", "1", "1"));
            all.Add(F("d", UpdateKind.Driver, UpdateState.NotApplicable, Severity.Recommended, "Other Driver", null, "1"));
            all.Add(F("e", UpdateKind.Dock, UpdateState.Unknown, Severity.Recommended, "Dock Firmware", null, "1"));
            T.Equal(3, PcText.Visible(all, "", false).Count, "report: available and not sure are shown");
            T.Equal(5, PcText.Visible(all, "", true).Count, "report: show all");
            T.Equal(1, PcText.Visible(all, "wi-fi", false).Count, "report: search by title");
            T.Equal(3, PcText.Visible(all, "driver", true).Count, "report: search finds all drivers");
            T.Equal(1, PcText.Visible(all, "bios 1.17", true).Count, "report: every word has to match");
            T.Equal(0, PcText.Visible(all, "nothing", true).Count, "report: no match");
            T.Equal(1, PcText.Ticked(Mark(all, "a")).Count, "report: ticked");
        }

        static List<UpdateFinding> Mark(List<UpdateFinding> l, string id)
        {
            foreach (UpdateFinding f in l) f.Selected = f.Update.Id == id || f.Update.Id == "c";
            return l;
        }

        public static void TestCsvGuardsFormulas()
        {
            UpdateFinding f = F("=cmd|' /C calc'!A0", UpdateKind.Driver, UpdateState.Available, Severity.Recommended, "@SUM(1+1), \"quoted\"", "1", "2");
            string csv = PcReport.UpdatesCsv(new UpdateFinding[] { f }, ",");
            T.Check(csv.Contains("'=cmd"), "report: a cell that starts with = gets a quote in front");
            T.Check(csv.Contains("\"'@SUM(1+1), \"\"quoted\"\"\""), "report: @ is guarded and the quotes doubled: " + csv);
            T.Check(csv.StartsWith("Kind,Title,State"), "report: header");
            InstalledDriver d = new InstalledDriver();
            d.DeviceName = "+evil"; d.DriverVersion = "1.0";
            T.Check(PcReport.DriversCsv(new InstalledDriver[] { d }, ";").Contains("'+evil"), "report: drivers csv guard");
            HistoryEntry h = new HistoryEntry();
            h.Title = "-1+1"; h.Time = new DateTime(2026, 12, 1, 10, 0, 0); h.Result = "Success";
            string hc = PcReport.HistoryCsv(new HistoryEntry[] { h }, ",");
            T.Check(hc.Contains("'-1+1") && hc.Contains("Installed"), "report: history csv guard and plain result: " + hc);
        }

        public static void TestHtmlIsEscapedAndSelfContained()
        {
            DeviceInfo d = TestKit.Device();
            d.ComputerName = "<script>alert(1)</script>";
            d.SerialNumber = "\"><img src=x onerror=1>";
            UpdateFinding f = F("a", UpdateKind.Driver, UpdateState.Available, Severity.Recommended, "<b>Driver</b> & more", "1", "2");
            f.Reason = "Installed <1>";
            f.Update.ReleaseNotesUrl = "javascript:alert(1)";
            ScanResult r = Scan(f);
            r.Device = d;
            r.Warnings.Add("<warn>");
            HistoryEntry h = new HistoryEntry();
            h.Title = "<i>x</i>"; h.Message = "m\"'"; h.Time = DateTime.Now; h.Result = "Failed";
            string html = PcReport.Html(d, r, new HistoryEntry[] { h }, new DateTime(2026, 12, 16, 9, 30, 0));
            T.Check(!html.Contains("<script>alert") && html.Contains("&lt;script&gt;alert(1)&lt;/script&gt;"), "report: computer name is escaped");
            T.Check(!html.Contains("<b>Driver</b>") && html.Contains("&lt;b&gt;Driver&lt;/b&gt; &amp; more"), "report: update title is escaped");
            T.Check(!html.Contains("<img src=x") && !html.Contains("<warn>") && !html.Contains("<i>x</i>"), "report: nothing else is raw");
            T.Check(!html.Contains("javascript:"), "report: only https links are made");
            T.Check(!html.Contains("src=\"http") && !html.Contains("<link ") && !html.Contains("<script"), "report: self-contained, no script and no outside files");
            T.Check(html.StartsWith("<!DOCTYPE html>") && html.Contains("<style>"), "report: one html file with its style");
            f.Update.ReleaseNotesUrl = "https://support.example.com/a?b=1&c=2";
            html = PcReport.Html(d, Scan(f), null, DateTime.Now);
            T.Check(html.Contains("href=\"https://support.example.com/a?b=1&amp;c=2\""), "report: https link is kept and escaped");
        }

        public static void TestTicketText()
        {
            DeviceInfo d = TestKit.Device();
            d.SerialNumber = "7K4M9X3";
            d.BiosDate = new DateTime(2025, 11, 4);
            d.OsDisplayVersion = "24H2"; d.OsBuild = 26100; d.IsWindows11 = true;
            d.BitLockerProtectionOn = true;
            d.ScannedAt = new DateTime(2026, 12, 16, 10, 41, 0);
            d.RebootPending = true;
            ScanResult r = Scan(F("a", UpdateKind.Bios, UpdateState.Available, Severity.Critical, "Dell Latitude 7440 System BIOS", "1.15.0", "1.17.1"),
                F("f", UpdateKind.Driver, UpdateState.UpToDate, Severity.Recommended, "BT", "1", "1"));
            r.Device = d;
            r.Warnings.Add("BitLocker could not be read.");
            HistoryEntry h = new HistoryEntry();
            h.Title = "Intel Wi-Fi Driver"; h.Time = new DateTime(2026, 12, 3, 9, 15, 0); h.Result = "Success";
            string t = PcReport.Ticket(d, r, new HistoryEntry[] { h });
            T.Check(t.StartsWith("PatchVice report for PC001\r\n"), "report: ticket first line");
            T.Check(t.Contains("Dell Latitude 7440, serial 7K4M9X3, model id 0BDA"), "report: model line: " + t);
            T.Check(t.Contains("BIOS 1.15.0 from 4 Nov 2025"), "report: BIOS line");
            T.Check(t.Contains("Windows 11 24H2, build 26100") && t.Contains("BitLocker: on"), "report: Windows line");
            T.Check(t.Contains("A restart is pending."), "report: restart pending");
            T.Check(t.Contains("1 update for this PC: 1 BIOS"), "report: headline");
            T.Check(t.Contains("- BIOS: Dell Latitude 7440 System BIOS 1.15.0 -> 1.17.1 (critical)"), "report: update line with an ascii arrow");
            T.Check(t.Contains("- 2026-12-03 09:15 Intel Wi-Fi Driver: Installed"), "report: history line");
            T.Check(t.Contains("Notes:\r\n- BitLocker could not be read."), "report: notes");
            T.Check(PcReport.Ticket(null, null, null).Contains("not been scanned"), "report: ticket without a scan");
            string ht = PcReport.HistoryTicket("PC001", new HistoryEntry[] { h });
            T.Check(ht.Contains("install history for PC001") && ht.Contains("Intel Wi-Fi Driver: Installed"), "report: history ticket");
        }

        public static void TestResultWords()
        {
            T.Equal("Installed, restart needed", PcText.ResultText("SuccessReboot"), "report: result words from a history line");
            T.Equal("Failed", PcText.ResultText(InstallResult.Failed), "report: failed");
            T.Equal(2, PcText.ResultTone("HashMismatch"), "report: hash mismatch is bad");
            T.Equal(0, PcText.ResultTone("Success"), "report: success is good");
            T.Equal("Verifying", PcText.StepText("Checking"), "report: step words");
            T.Equal("Extracting", PcText.StepText("Unpacking"), "report: step words 2");
        }
    }
}
