namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Threading;

    public sealed class AdvisoryOptions
    {
        // Policy Advisories: off gives an empty map.
        public bool Enabled = true;
        // Policy AdvisoryOnline: fetch Intel CSAF, CVE scores and the known exploited list. Off: only the vendor's own text.
        public bool Online = true;
        public int MaxCves = 50;
        public int MaxCsafDocuments = 300;
        public TimeSpan CsafTtl = TimeSpan.FromHours(24);
        public TimeSpan KevTtl = TimeSpan.FromHours(24);
        public TimeSpan CveTtl = TimeSpan.FromDays(7);

        public static AdvisoryOptions FromPolicy()
        {
            AdvisoryOptions o = new AdvisoryOptions();
            o.Enabled = Policy.Advisories;
            o.Online = Policy.AdvisoryOnline;
            return o;
        }
    }

    // Builds the AdvisoryMap of a scan: what each update's text mentions, what Intel's advisories say it fixes, the scores and the
    // known exploited flag. Never throws: a failing source is a warning, and offline only the mentions remain.
    public static class AdvisoryService
    {
        // The real fetcher, with its own cache folder under the catalog cache.
        public static IAdvisoryFetcher NewFetcher()
        {
            return new AdvisoryHttpFetcher(AdvisoryHttpFetcher.FolderUnder(Wiring.CacheFolder), PcSettings.ProxyUrl);
        }

        public static AdvisoryMap Build(ScanResult scan, IAdvisoryFetcher fetcher, AdvisoryOptions options, CancellationToken cancel)
        {
            AdvisoryMap map = new AdvisoryMap();
            AdvisoryOptions o = options ?? new AdvisoryOptions();
            try
            {
                if (!o.Enabled || scan == null || scan.Findings == null) return map;
                BuildInner(scan, fetcher, o, cancel, map);
            }
            catch (OperationCanceledException)
            {
                map.Warnings.Add("The security advisory lookup was stopped.");
            }
            catch (Exception ex)
            {
                map.Warnings.Add("The security advisories could not be built: " + ex.Message);
            }
            return map;
        }

        sealed class Entry
        {
            public UpdateFinding Finding;
            public List<Advisory> List = new List<Advisory>();
        }

        static void BuildInner(ScanResult scan, IAdvisoryFetcher fetcher, AdvisoryOptions o, CancellationToken cancel, AdvisoryMap map)
        {
            List<Entry> entries = new List<Entry>();
            foreach (UpdateFinding f in scan.Findings)
            {
                if (f == null || f.Update == null || f.State == UpdateState.NotApplicable) continue;
                Entry e = new Entry();
                e.Finding = f;
                AddMentions(e);
                entries.Add(e);
            }

            bool online = o.Online && fetcher != null;
            if (online) AddIntel(entries, fetcher, o, cancel, map);

            // Scores and the known exploited list.
            List<string> cves = new List<string>();
            foreach (Entry e in entries)
                foreach (Advisory a in e.List)
                    foreach (string c in a.Cves) if (!cves.Contains(c)) cves.Add(c);
            Dictionary<string, double> scores = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> kev = null;
            if (online && cves.Count > 0)
            {
                kev = LoadKev(fetcher, o, cancel, map);
                LoadScores(entries, cves, scores, fetcher, o, cancel, map);
            }

            foreach (Entry e in entries)
            {
                Dedupe(e);
                foreach (Advisory a in e.List)
                {
                    bool hadScore = a.Cvss > 0;
                    foreach (string c in a.Cves)
                    {
                        double s;
                        if (!hadScore && scores.TryGetValue(c, out s) && s > a.Cvss) a.Cvss = s;
                        if (kev != null && kev.Contains(c)) a.KnownExploited = true;
                    }
                    a.Severity = AdvisoryRules.SeverityOf(a.Cvss, a.KnownExploited, e.Finding.Update.Severity);
                }
                AdvisoryRules.Sort(e.List);
                if (e.List.Count > 0) map.ByUpdate[SmartKeys.Of(e.Finding.Update)] = e.List;
            }
        }

        // The vendor text: a vendor id (with the CVEs of its sentence) or a bare CVE. Confidence Mentions.
        static void AddMentions(Entry e)
        {
            CatalogUpdate u = e.Finding.Update;
            ExtractedAdvisories x = AdvisoryExtractor.Extract(u);
            List<string> covered = new List<string>();
            foreach (FoundAdvisoryId v in x.VendorIds)
            {
                Advisory a = New(u, v.Id, AdvisoryConfidence.Mentions);
                a.Cves.AddRange(v.Cves);
                covered.AddRange(v.Cves);
                e.List.Add(a);
            }
            foreach (string c in x.Cves)
            {
                if (covered.Contains(c)) continue;
                Advisory a = New(u, c, AdvisoryConfidence.Mentions);
                a.Cves.Add(c);
                e.List.Add(a);
            }
        }

        static Advisory New(CatalogUpdate u, string id, AdvisoryConfidence conf)
        {
            Advisory a = new Advisory();
            a.Id = id;
            a.Vendor = u.Vendor;
            a.Confidence = conf;
            a.Published = u.ReleaseDate;
            a.Title = u.Title;
            a.Url = AdvisorySources.PageUrl(a);
            return a;
        }

        // Intel CSAF: only when an Intel component is among the findings.
        static void AddIntel(List<Entry> entries, IAdvisoryFetcher fetcher, AdvisoryOptions o, CancellationToken cancel, AdvisoryMap map)
        {
            bool any = false;
            foreach (Entry e in entries)
                if (e.Finding.State == UpdateState.Available && AdvisoryIntel.IsIntel(e.Finding)) { any = true; break; }
            if (!any) return;
            List<string> urls;
            try
            {
                urls = AdvisoryJson.ParseTree(fetcher.GetText(AdvisorySources.IntelTreeUrl, o.CsafTtl, cancel), o.MaxCsafDocuments);
                if (urls == null) throw new InvalidOperationException("the list of Intel advisories could not be read");
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                map.Warnings.Add("The Intel security advisories could not be loaded (" + ex.Message + "). Only what the update text says is shown.");
                return;
            }
            int failed = 0;
            foreach (string url in urls)
            {
                cancel.ThrowIfCancellationRequested();
                AdvisoryJson.CsafDoc d;
                try { d = AdvisoryJson.ParseCsaf(fetcher.GetText(url, o.CsafTtl, cancel)); }
                catch (OperationCanceledException) { throw; }
                catch (Exception) { failed++; if (failed >= 5) break; continue; }
                if (d == null) continue;
                foreach (Entry e in entries)
                {
                    if (e.Finding.State != UpdateState.Available) continue;
                    foreach (AdvisoryJson.CsafFix fix in d.Fixes)
                        if (AdvisoryIntel.Fixes(fix, e.Finding))
                        {
                            Advisory a = New(e.Finding.Update, d.Id, AdvisoryConfidence.Fixes);
                            a.Vendor = e.Finding.Update.Vendor;
                            a.Title = d.Title ?? a.Title;
                            a.Published = d.Published;
                            a.Cves.AddRange(d.Cves);
                            a.Cvss = d.Cvss;
                            e.List.Add(a);
                            break;
                        }
                }
            }
            if (failed > 0) map.Warnings.Add("Some Intel security advisories could not be loaded.");
        }

        static HashSet<string> LoadKev(IAdvisoryFetcher fetcher, AdvisoryOptions o, CancellationToken cancel, AdvisoryMap map)
        {
            try
            {
                HashSet<string> k = AdvisoryJson.ParseKev(fetcher.GetText(AdvisorySources.KevUrl, o.KevTtl, cancel));
                if (k == null) throw new InvalidOperationException("the list could not be read");
                return k;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                map.Warnings.Add("The CISA list of known exploited vulnerabilities could not be loaded (" + ex.Message + ").");
                return null;
            }
        }

        // CVE records for the CVEs of advisories that have no score yet, at most MaxCves a scan.
        static void LoadScores(List<Entry> entries, List<string> cves, Dictionary<string, double> scores, IAdvisoryFetcher fetcher, AdvisoryOptions o, CancellationToken cancel, AdvisoryMap map)
        {
            List<string> need = new List<string>();
            foreach (Entry e in entries)
                foreach (Advisory a in e.List)
                    if (a.Cvss <= 0)
                        foreach (string c in a.Cves) if (!need.Contains(c)) need.Add(c);
            int failed = 0;
            for (int i = 0; i < need.Count && i < o.MaxCves; i++)
            {
                cancel.ThrowIfCancellationRequested();
                string url = AdvisoryJson.CveRawUrl(need[i]);
                if (url == null) continue;
                try
                {
                    AdvisoryJson.CveScore s = AdvisoryJson.ParseCve(fetcher.GetText(url, o.CveTtl, cancel));
                    if (s != null) scores[need[i]] = s.Score;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception) { failed++; if (failed >= 5) break; }
            }
            if (need.Count > o.MaxCves) map.Warnings.Add("Scores were looked up for " + o.MaxCves + " of " + need.Count + " CVEs.");
            if (failed > 0) map.Warnings.Add("Some CVE scores could not be loaded.");
        }

        // A Fixes advisory replaces the mentions of the same id and of its CVEs; the same id is kept once.
        static void Dedupe(Entry e)
        {
            List<string> fixedIds = new List<string>();
            foreach (Advisory a in e.List)
                if (a.Confidence == AdvisoryConfidence.Fixes)
                {
                    fixedIds.Add(a.Id);
                    fixedIds.AddRange(a.Cves);
                }
            List<Advisory> keep = new List<Advisory>();
            foreach (Advisory a in e.List)
            {
                if (a.Confidence == AdvisoryConfidence.Mentions)
                {
                    bool covered = fixedIds.Contains(a.Id);
                    if (!covered && a.Cves.Count > 0)
                    {
                        covered = true;
                        foreach (string c in a.Cves) if (!fixedIds.Contains(c)) covered = false;
                    }
                    if (covered) continue;
                }
                bool dup = false;
                foreach (Advisory k in keep) if (k.Id == a.Id && k.Confidence == a.Confidence) dup = true;
                if (!dup) keep.Add(a);
            }
            e.List = keep;
        }
    }
}
