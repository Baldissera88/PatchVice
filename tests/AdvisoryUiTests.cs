namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;

    public static class AdvisoryUiTests
    {
        public static void TestListPaintsChipAndDetails()
        {
            if (Type.GetType("Mono.Runtime") != null && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
            {
                T.Skip("AdvisoryUiTests: no display");
                return;
            }
            if (Fonts.Ui == null) Fonts.Init();
            UpdateFinding f = AdvisoryFx.Finding(Vendor.Dell, "D1", "Latitude BIOS", UpdateKind.Bios, "1.15.0", "1.12.0", "Notes.");
            Advisory a = new Advisory();
            a.Id = "CVE-2026-1234";
            a.Cves.Add(a.Id);
            a.Cvss = 8.1;
            a.KnownExploited = true;
            a.Url = "https://www.cve.org/CVERecord?id=CVE-2026-1234";
            Advisory b = new Advisory();
            b.Id = "INTEL-SA-01038";
            b.Cvss = 5.0;
            b.Confidence = AdvisoryConfidence.Fixes;
            using (UpdateList list = new UpdateList())
            {
                list.AdvisoryFor = delegate (CatalogUpdate u) { return new List<Advisory> { a, b }; };
                list.Size = new Size(900, 400);
                list.SetData(new List<UpdateFinding> { f });
                list.Expand(f);
                using (Bitmap bmp = new Bitmap(900, Math.Max(100, list.Height)))
                {
                    list.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                    T.Check(bmp.Width == 900, "list with advisories paints without an error");
                }
                T.Check(UpdateList.DetailsText(f) != null, "copy details works");
            }
            List<string> lines = AdvisoryState.DetailLines(f.Update);
            T.Check(lines != null, "state: detail lines");
            T.Equal("https://www.cve.org/CVERecord?id=CVE-2026-1234", AdvisoryState.OpenUrlOf(a), "open url is the https address");
            a.Url = "http://insecure.example/x";
            T.Check(AdvisoryState.OpenUrlOf(a) == "https://www.cve.org/CVERecord?id=CVE-2026-1234" || AdvisoryState.OpenUrlOf(a) == null, "http url is never opened");
        }
    }
}
