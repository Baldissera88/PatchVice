namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Globalization;
    using System.Text;
    using System.Windows.Forms;

    // Pure text for the Security tab of the Fleet page: which advisories may still reach PCs of the fleet. The numbers are "at most":
    // the catalogs only carry the newest BIOS, so the first fixed version is not known, only the earliest one seen.
    public static class FleetSecurity
    {
        public const string Note = "At most: the vendor catalogs only carry the newest BIOS, so PatchVice does not know which BIOS first fixed a problem. It uses the earliest BIOS it has seen mention the advisory when someone scanned a PC of that model with PatchVice on this PC. A PC with that BIOS or a newer one is counted as not exposed; PCs that do not report a BIOS version are counted as unknown. Drivers and firmware are not in these numbers.";

        // KEV first (Compute sorts that way), then the others. Rows as the list shows them.
        public static string[] Row(AdvisoryExposure x)
        {
            return new string[]
            {
                x.Id,
                AdvisoryRules.Score(x.Cvss) ?? "",
                x.KnownExploited ? "Known exploited" : "",
                x.Text,
                string.Join(", ", x.Models.ToArray()),
                string.Join(", ", x.Cves.ToArray())
            };
        }

        public static string Summary(List<AdvisoryExposure> l, bool haveFleet)
        {
            if (!haveFleet) return "Read the fleet on the first tab, then this tab shows the advisories that may still reach its PCs.";
            if (l == null || l.Count == 0) return "No advisory is known for the models of this fleet. Scan a PC of each model with PatchVice (Updates page) to collect them.";
            int kev = 0, exposed = 0;
            foreach (AdvisoryExposure x in l)
            {
                if (x.KnownExploited && x.AtMostExposed > 0) kev++;
                if (x.AtMostExposed > 0) exposed++;
            }
            return exposed + (exposed == 1 ? " advisory" : " advisories") + " may still reach PCs of this fleet, " + kev + " of them known exploited. All numbers are at most.";
        }

        public static string Csv(List<AdvisoryExposure> l, char sep)
        {
            StringBuilder b = new StringBuilder();
            AddRow(b, sep, "Advisory", "Score", "Known exploited", "PCs of these models", "At most exposed", "Unknown", "Models", "CVEs");
            foreach (AdvisoryExposure x in l)
                AddRow(b, sep, x.Id, AdvisoryRules.Score(x.Cvss) ?? "", x.KnownExploited ? "Yes" : "No", x.Total.ToString(CultureInfo.InvariantCulture),
                    x.AtMostExposed.ToString(CultureInfo.InvariantCulture), x.Unknown.ToString(CultureInfo.InvariantCulture), string.Join("; ", x.Models.ToArray()), string.Join("; ", x.Cves.ToArray()));
            return b.ToString();
        }

        static void AddRow(StringBuilder b, char sep, params string[] cells)
        {
            for (int i = 0; i < cells.Length; i++)
            {
                if (i > 0) b.Append(sep);
                b.Append(FleetCsv.Cell(cells[i], sep));
            }
            b.Append("\r\n");
        }
    }

    // Made-up advisories for the demo: the earliest BIOS seen per model.
    public static class DemoFleetSecurity
    {
        public static AdvisorySeenStore Store()
        {
            AdvisorySeenStore s = new AdvisorySeenStore(null);
            DateTime d = new DateTime(2026, 12, 1);
            Add(s, "CVE-2026-21001", 9.8, true, "Dell|Latitude 7440", "1.15.0", d, "CVE-2026-21001");
            Add(s, "CVE-2026-21001", 9.8, true, "Dell|Latitude 5540", "1.18.1", d, "CVE-2026-21001");
            Add(s, "HPSBHF03950", 8.2, false, "HP|HP EliteBook 840 G10 Notebook PC", "01.15.00", d, "CVE-2026-20311", "CVE-2026-20312");
            Add(s, "HPSBHF03950", 8.2, false, "HP|HP ProBook 450 G9 Notebook PC", "02.19.00", d, "CVE-2026-20311");
            Add(s, "LEN-155482", 7.5, false, "Lenovo|21HD", "1.43", d, "CVE-2026-30112");
            Add(s, "CVE-2026-1842", 5.3, false, "Lenovo|21K3", "1.22", d, "CVE-2026-1842");
            return s;
        }

        static void Add(AdvisorySeenStore s, string id, double cvss, bool kev, string model, string version, DateTime on, params string[] cves)
        {
            AdvisorySeen a = new AdvisorySeen();
            a.Id = id; a.Cvss = cvss; a.KnownExploited = kev; a.ModelKey = model; a.Version = version; a.SeenOn = on;
            a.Cves.AddRange(cves);
            s.Items.Add(a);
        }
    }

    // The Security tab of the Fleet page. It reads nothing new: it works on the fleet that the first tab read and on what this PC has seen.
    public sealed partial class FleetPage
    {
        readonly PageStack securityView = new PageStack();
        Label lblSecuritySummary, lblSecurityCount;
        ListView lvSecurity;
        Button btnSecurityExport;
        List<AdvisoryExposure> securityShown = new List<AdvisoryExposure>();

        void BuildSecurity()
        {
            lblSecuritySummary = AdminUi.Line("", null, wraps);
            lblSecuritySummary.Font = Fonts.UiSemibold;
            Control note = AdminUi.Note(FleetSecurity.Note, wraps);
            btnSecurityExport = AdminUi.Button("Export...", "Export the advisories to a CSV file", delegate { ExportSecurity(); });
            lblSecurityCount = AdminUi.Note("", wraps);
            lvSecurity = AdminUi.List("Security advisories and the PCs they may still reach", 380, 4, false,
                "Advisory|140", "Score|60|r", "Known exploited|120", "PCs (at most)|230", "Models|260", "CVEs|240");
            securityView.Add(Parts.CardOf("Security", lblSecuritySummary, note, Parts.Wrap(btnSecurityExport, lblSecurityCount), lvSecurity));
        }

        void FillSecurity()
        {
            if (lvSecurity == null) return;
            AdvisorySeenStore store;
            if (demo) store = DemoFleetSecurity.Store();
            else
            {
                store = new AdvisorySeenStore(AdvisorySeenStore.DefaultPath);
                try { store.Load(); } catch (Exception) { }
            }
            securityShown = fleet == null ? new List<AdvisoryExposure>() : AdvisoryExposureCalc.Compute(fleet.Models, store);
            lblSecuritySummary.Text = FleetSecurity.Summary(securityShown, fleet != null);
            lvSecurity.BeginUpdate();
            lvSecurity.Items.Clear();
            foreach (AdvisoryExposure x in securityShown)
            {
                ListViewItem i = AdminUi.Row(x, FleetSecurity.Row(x));
                if (x.KnownExploited && x.AtMostExposed > 0) i.ForeColor = Theme.ErrFg;
                else if (x.AtMostExposed > 0 && AdvisoryRules.BandOf(x.Cvss, x.KnownExploited) >= AdvisoryBand.High) i.ForeColor = Theme.WarnFg;
                lvSecurity.Items.Add(i);
            }
            lvSecurity.EndUpdate();
            lblSecurityCount.Text = securityShown.Count == 0 ? "" : securityShown.Count + (securityShown.Count == 1 ? " advisory" : " advisories");
            btnSecurityExport.Enabled = securityShown.Count > 0;
        }

        void ExportSecurity()
        {
            if (securityShown.Count == 0) return;
            string path = AdminUi.SaveCsvPath(FindForm(), "fleet-security-advisories.csv");
            if (path == null) return;
            WriteCsv(path, FleetSecurity.Csv(securityShown, AdminUi.ListSeparator()), securityShown.Count + " advisories");
        }

        void ShotSecurity()
        {
            tabs.Selected = 3;
            FillSecurity();
        }
    }
}
