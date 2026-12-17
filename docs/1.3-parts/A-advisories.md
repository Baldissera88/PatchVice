# Part A: security advisories

## What was built

- `AdvisoryExtractor` (pure): CVE ids and vendor ids (DSA, HPSBHF, HPSBPI, LEN, INTEL-SA) from an update's Title, Description, Category and all `Extra` values. Sentence level: drops "previous/earlier/older/prior version", "does not fix", "not fixed", "not affected", "unaffected". Version headings ("Version 1.14.0", "[Important updates in earlier versions]") drop the ids of older sections. Vendor ids keep the CVEs of their sentence. Deduped, upper case. Confidence Mentions.
- `AdvisoryJson`: readers for CSAF 2.0 (Intel: tracking id, title, initial_release_date, CVEs, best CVSS v3/v4 score, fixed version per product from `vendor_fix` remediations or "before version X"), the repository tree (newest N INTEL-SA documents), CVE JSON 5 (CNA `cvssV3_1`/`3_0`/`4_0`, then ADP) and the CISA KEV list.
- `AdvisoryIntel`: conservative mapping of an Intel fix to a finding: Intel part, same component family (Bluetooth, Wi-Fi, graphics, ME, Ethernet, Thunderbolt, RST, DPTF, audio, chipset), same model number when the advisory names one (AX211, I225), update version at or above the fixed one, installed version known and below it, state Available. Result is confidence Fixes.
- `AdvisorySources` / `AdvisoryHttpFetcher`: own allow-list (`www.cisa.gov`, `raw.githubusercontent.com`, `api.github.com`), own cache folder `<cache>\advisories`, https/default port only. The vendor catalog allow-list (`CatalogSourceRules.Default`) is not widened. Cache lifetimes: tree and CSAF 24 h, KEV 24 h, CVE records 7 days. Stale cache is used when the network fails (CatalogSource behaviour).
- `AdvisoryService.Build(ScanResult, IAdvisoryFetcher, AdvisoryOptions, CancellationToken)` returns the contract `AdvisoryMap`. Never throws (warnings). Offline or no fetcher: mentions only. Fetches the Intel list only when an Available Intel finding exists; at most 300 CSAF documents and 50 CVE records per scan. Severity: Critical for KEV or CVSS >= 9, Recommended for 4 to 8.9, Optional below; without a score the vendor's rating of the update stays. The band "High" (>= 7) is `AdvisoryRules.BandOf`.
- `AdvisoryRules` (pure): bands, sorting, chip text, detail line, CLI text, `MeetsSkipWait`, `CountOpenHigh`.
- `AdvisorySeenStore` + `AdvisoryExposureCalc` (pure): earliest BIOS version seen per advisory and model, "at most" exposure from `FleetModel` lists.
- UI: red/amber chip on the Updates list (`CVE-2026-1234 · 8.1 · known exploited`, "Security" when narrow), a Security block in the details with "Open page" links (https only), lines in Copy details. `AdvisoryState` builds the map after each scan (mentions at once, online part in the background, then the page rebuilds).
- CLI: text suffix `- Mentions CVE-2026-1234 (8.1)` / `- Fixes INTEL-SA-01234 (CVE-2026-1, 8.1)` on Available lines; JSON `advisories` array per update (id, cves, cvss, severity, kev, confidence, url).

## Files

src/AdvisoryExtractor.cs, AdvisoryJson.cs, AdvisoryIntel.cs, AdvisorySources.cs, AdvisoryService.cs, AdvisoryRules.cs, AdvisoryExposure.cs, AdvisoryCli.cs, Policy13Advisories.cs, Ui.AdvisoryState.cs. Small edits: Ui.DeviceUpdateList.cs (chip, details, copy), Ui.PageUpdates.cs (AdvisoryFor, link, Ensure), PatchCli.cs (Prepare call, text suffix, JSON, `CliDeps.AdvisoryFetcher`, writer `Raw`). Tests: tests/Advisory*Tests.cs, fixtures in tests/fixtures/advisories/.

## Policies (ADMX)

Under `HKLM\SOFTWARE\Policies\PatchVice` (category: general / Security advisories):

| Name | Type | Default | Meaning |
|---|---|---|---|
| `Advisories` | DWORD 0/1 | 1 (on) | Show which updates mention or fix security problems. 0: no advisories at all. |
| `AdvisoryOnline` | DWORD 0/1 | 1 (on) | Fetch Intel advisories, CVE scores and the CISA known exploited list. 0: only the vendor text. |

Under `HKLM\SOFTWARE\Policies\PatchVice\Smart` (read with `Policy.SmartValue`):

| Name | Type | Default | Meaning |
|---|---|---|---|
| `SecurityFixesSkipWait` | DWORD 0/1 | 0 (off) | A known exploited or high-scored security fix may skip the ring wait for drivers/firmware. BIOS never skips further than the Early ring. Restart rules never change. |
| `SecuritySkipWaitCvss` | DWORD 1-10 | 9 | The score from which a fix skips the wait. |

Getters: `Policy.Advisories`, `Policy.AdvisoryOnline`, `Policy.SecurityFixesSkipWait`, `Policy.SecuritySkipWaitCvss`. The Smart local-settings reader (`SmartSettingsReader`) has no local form of the last two; the integrator adds `SmartSecurityFixesSkipWait` / `SmartSecuritySkipWaitCvss` there if wanted, or reads the policy only.

## PV1 / status

- `cves=<n>`: `AdvisoryRules.CountOpenHigh(scan, map)`, the number of distinct high or critical advisories (score >= 7 or known exploited) on Available findings. Goes before `sum=`.

## Hooks for the integrator

- Smart agent after its scan: `AdvisoryMap map = AdvisoryService.Build(scan, AdvisoryService.NewFetcher(), AdvisoryOptions.FromPolicy(), cancel);` (use `null` fetcher for offline). Skip-wait: `Policy.SecurityFixesSkipWait && AdvisoryRules.MeetsSkipWait(map.For(update), Policy.SecuritySkipWaitCvss)`.
- Remember BIOS versions for the Fleet tab: `AdvisorySeenStore s = new AdvisorySeenStore(AdvisorySeenStore.DefaultPath); s.Load(); if (s.RecordScan(scan, map, DateTime.UtcNow.Date)) s.Save();` (admin only; the Updates page does this itself after its online build).
- Fleet "Security" tab: `List<AdvisoryExposure> x = AdvisoryExposureCalc.Compute(fleetResult.Models, store);` each item has Id, Cves, Cvss, KnownExploited, Total, AtMostExposed, Unknown, Models, and `Text` ("At most 7 of 25 PCs, 3 unknown"). Label it "at most". `AdvisoryExposureCalc.CountHigh(x)` for a badge. Model keys come from `AdvisorySeenStore.ModelKey(DeviceInfo)` (Lenovo: machine type; Dell/HP: model name) and match `FleetModel.Model`, `SystemIdGuess` or `ModelNames`.
- Catalog text: the extractor reads every `CatalogUpdate.Extra` value. HP: put the CVA `[US.Enhancements]` and `[US.Fixes]` text, and Lenovo the package readme, into `Extra` (any key, for example `NotesText`); Dell: `ImportantInfo` text in `Extra["ImportantInfo"]`. Today only Title, Description and Category carry text, so mentions are limited to those until the catalogs store the notes.
- Status/other places that need the CLI map: `AdvisoryCli.Prepare` is called by `PatchCli` after the scan; `/provision` and `/agent` can ignore it.

## CHANGELOG lines

- Security advisories: updates show which CVEs and vendor advisories their notes mention, and for Intel drivers which Intel advisory (INTEL-SA) the new version fixes, with the CVSS score and a "known exploited" flag from the CISA list. Shown as a red or amber chip on the Updates page and in `/scan` text and JSON.
- New policies `Advisories`, `AdvisoryOnline`, `SecurityFixesSkipWait` and `SecuritySkipWaitCvss`.

## README / GUIDE text

"Security. PatchVice reads the update notes of Dell, HP and Lenovo and the advisories Intel publishes. An update that mentions a CVE shows a chip with the id, the score and a red mark when CISA lists it as known exploited. 'Mentions' means the vendor's notes name it; 'Fixes' means Intel's advisory says this version fixes it. Lookups use https to www.cisa.gov, raw.githubusercontent.com and api.github.com and are cached (24 hours; CVE scores 7 days). Turn it off with the policy `Advisories`, or only the lookups with `AdvisoryOnline`. In the fleet, exposure is shown as 'at most', because the catalogs only carry the newest BIOS and the first fixed version is not known."

## Real-PC checks

1. Scan a PC with an Intel Wi-Fi or Bluetooth driver older than the catalog's: the chip shows only when an INTEL-SA matches the same component and version; compare with the Intel advisory page.
2. Block `api.github.com`: the scan still finishes, the CLI prints the Mentions only, the Updates page shows no error (warnings only).
3. A BIOS whose notes mention a CVE: chip shows after the first online build (mentions appear at once, score and the red mark a few seconds later).
4. Details: "Open page" opens https in the default browser; a non-https URL is never opened.
5. Check the cache folder `<ProgramData>\PatchVice\Cache\advisories` and, as admin, `advisories-seen.json` in `<ProgramData>\PatchVice\Cache`.
6. Behind the corporate proxy: the three hosts must be reachable (add them to the allow-list), otherwise only mentions are shown.

## Not done / notes

- Real Intel CSAF documents may name products differently than the fixtures; the family keyword table in `AdvisoryIntel` is the place to extend. A product the table does not know is never matched.
- Dell, HP and Lenovo advisories are not scraped (HTML only); they are mentions from the catalog text.
- The Fleet "Security" tab itself, the PV1 field and the Smart skip-wait are left to the integrator.
