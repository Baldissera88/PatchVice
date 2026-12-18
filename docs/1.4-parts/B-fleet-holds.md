# Part B: fleet auto-hold

An update that fails on Pilot PCs is held for Early and Broad automatically. The PCs report what they installed and what failed, Fleet decides, and a small hold feed carries the decision back to every PC. A feed can only add holds.

## What was built

| File | What it is |
|---|---|
| `src/FleetHoldKeys.cs` | Update keys (`vendor:id`, lower case, one colon, at most 80 characters), `FleetHoldReport.Build` (hf and hi of one PC, from the history and the Smart state), `FleetHoldStatus.Fill` (the two Smart status values) |
| `src/FleetHoldRules.cs` | `FleetHoldRules.Decide` (pure), `FleetHoldOptions`, `FleetHoldDevice`, `FleetHoldDecision`, `FleetHoldOverrides` (the file `%LocalAppData%\PatchVice\fleet-holds-overrides.json`), `ToFeed`, `PolicyHoldText`, `FromSmart` |
| `src/HoldFeed.cs` | The feed model, the strict reader `HoldFeed.Parse` and the writer `ToJson` (schema 1, at most 64 KB, 1000 holds, key 200, reason 200, no control characters) |
| `src/HoldFeedClient.cs` | `HoldFeedClient.Read(source, maxAgeDays)`: https (the existing `PatchHttp` with a 64 KB cap, only the host of the policy address, https only, default port) or a UNC or local path (a .json file, or a folder with `PatchVice-holds.json`), cache in `%ProgramData%\PatchVice\Smart\holdfeed.json`, last good copy used for `HoldFeedMaxAgeDays`, ended `until` ignored, never throws |
| `src/FleetHoldMerge.cs` | Puts the feed holds on the settings of one run (`Apply`, `ApplyFeed`), `TextFor` for the plan text "Held by fleet: failed on 3 of 12 Pilot PCs. It is not installed.", `SummaryPart` ("2 are held (1 by the fleet)") |
| `src/FleetHoldCli.cs` | `PatchVice.exe /fleetholds /in <csv or folder> /out <file> [/minfailures n] [/failrate percent] [/overrides file]` |
| `src/Policy14Holds.cs` | `Policy.HoldFeed`, `HoldFeedMaxAgeDays`, `AutoHoldMinFailures`, `AutoHoldFailRatePercent` |
| `src/Ui.FleetHolds.cs`, `src/FleetHoldDemo.cs` | The Fleet "Holds" tab (the 5th tab), the pure text helper `FleetHoldsView`, demo data `DemoFleetHolds` |
| `docs/images/patchvice-fleet-holds.png` | Screenshot |
| `tests/FleetHoldRulesTests.cs`, `FleetHoldMergeTests.cs`, `FleetHoldCliTests.cs`, `HoldFeedParserTests.cs`, `HoldFeedClientTests.cs` | 271 checks (tests/run.sh FleetHold: 166, tests/run.sh HoldFeed: 105): rules, keys, report, overrides file, parser limits, client cache/age/fallback/path rules, merge (feed only adds), PV1 fit and script, CLI, view text |

### The rule

Per update, over the PCs of the rings Pilot and Early that reported in the last 14 days: `tried` = PCs that installed it or failed on it, `failed` = PCs where it failed. Hold when `failed >= AutoHoldMinFailures` (default 2) and `failed / tried >= AutoHoldFailRatePercent` (default 10 percent). Broad is shown but does not count. PCs without a ring, PCs of an older agent (no hf and hi in the line) and PCs that have not reported for 14 days count for nothing. An update whose newest event on a PC is a success is not reported as failed by that PC.

Hold, Release and Pin on the tab are the administrator's own decisions (`fleet-holds-overrides.json`, this PC only):
- Hold: held whatever the PCs say, no end.
- Release: never held by the evidence, even when the PCs report failures.
- Pin: keeps the decision and its text as they are now (a pinned hold stays when the failures age out). Pin on a pinned update removes the pin (the button says Unpin).
- Automatic: removes the decision.

Automatic holds get an `until` of 14 days after the feed was made, so a feed that is no longer refreshed lets the holds lapse. Holds and pins have no `until`.

## PV1 line and status values

New PV1 fields, after `bios=` and `sbc=` and before `sum=`:

```
...|bios=0|sbc=upd|hf=lenovo:n3xgt12w,dell:4gk7w|hi=hp:sp148211,dell:r7p2y|sum=text
```

- `hf=` updates that failed to install or failed the health check in the last 14 days (newest first, at most 8, keys as `vendor:id` lower case). `hi=` updates installed in the last 14 days. A PC of 1.4 always writes both (empty when none), an older agent writes neither, so Fleet tells the two apart.
- The writer keeps whole entries that fit: it leaves 60 characters (plus the field names) free for other fields and the summary; the oldest entries are dropped first. In practice all 16 keys fit, because the other fields never use more than about 350 characters.
- `Pv1Status.FailedKeys` and `Pv1Status.InstalledKeys` (null: not in the line). `Pv1.Line` writes them, `Pv1.ParseLine` reads them (bad keys are dropped).
- Two new values under `HKLM\SOFTWARE\PatchVice\Smart` (REG_SZ, comma lists): `FailedKeys` and `InstalledKeys`. `SmartStatusWriter.Values` fills them through `FleetHoldStatus.Fill`; the real agent sets `FleetHoldStatus.History` so the History file is used too. The status remediation script reads them (function `Get-KeyList`), with the same key check and the same limits as `FleetHoldKeys.Clean`.
- The Smart updates CSV export (Fleet tab) has two new columns, "Failed updates (14 days)" and "Installed updates (14 days)", before Error and Summary (keys separated by a space). `/fleetholds` reads them.

## Policies for the ADMX

All under `HKLM\SOFTWARE\Policies\PatchVice`; the first two in the Smart sub key because the agent reads them, the last two in the main key because Fleet and `/fleetholds` read them on the administrator's PC.

| Registry name | Key | Type | Default | Range | Text |
|---|---|---|---|---|---|
| `HoldFeed` | `...\PatchVice\Smart` | REG_SZ | not set | https address or UNC/local path (file ending .json, or a folder with PatchVice-holds.json), at most 1000 characters | Hold feed: where the PCs read the holds of the fleet (made by Fleet, "Save hold feed") |
| `HoldFeedMaxAgeDays` | `...\PatchVice\Smart` | DWORD | 14 | 1 to 365 | How long the last good copy of the feed is used when the feed cannot be read |
| `AutoHoldMinFailures` | `...\PatchVice` | DWORD | 2 | 1 to 100 | Fleet and /fleetholds: hold an update that failed on at least this many Pilot and Early PCs |
| `AutoHoldFailRatePercent` | `...\PatchVice` | DWORD | 10 | 1 to 100 | ... and on at least this percent of the PCs that tried it |

Machine policies. Explain text for `HoldFeed`: an https address (default port, no user name) or a share path. A feed can only add holds; it never makes an update install sooner. If the feed cannot be read the last good copy is used for HoldFeedMaxAgeDays; a failure never stops a Smart updates run. The file must be at most 64 KB and must be the JSON of PatchVice-holds.json. Allow only the people who make the feed to write to the share.

## Integration hooks (already made, marked "1.4 (B"; the integrator checks them)

- `SmartPlanner.HeldBy`: after the policy holds, `FleetHoldMerge.TextFor(s, u, key)`; `SmartPlanner.Summary`: `FleetHoldMerge.SummaryPart(plan)`.
- `SmartAgentDeps.HoldFeed` (`Func<HoldFeedResult>`), called once per run right after the "Smart updates are off" check: `FleetHoldMerge.ApplyFeed(settings, d.HoldFeed, now, log)`. `SmartAgentReal.Deps` sets it to `HoldFeedClient.ForThisPc(log).Read(Policy.HoldFeed, Policy.HoldFeedMaxAgeDays)` and sets `FleetHoldStatus.History`.
- `SmartStatusWriter.Values`: `FleetHoldStatus.Fill(d, st, now)`.
- `Pv1Status`, `Pv1.Line`, `Pv1.ParseLine`, `SmartFleet.Csv`, `SmartRollout.StatusScript` (hf and hi before sum).
- Fleet page: `BuildHolds`, `holdsView`, tab index 4 in `Ui.PageFleet.cs`, `ShotHolds` in `Ui.FleetDemo.cs`, `FillHolds` after `FillSmartAll` in `Ui.FleetSmart.cs`.
- CLI: `FleetHoldCli.Handles/Run` in `Cli.cs` (before `/provision`), a usage line in `PatchCli.Usage`.
- Not done on purpose: the ADMX/ADML, the `Hold` policy text, the ring wait of the Smart settings. The integrator adds the four policies above. The Smart status page text and `/smartstatus` need no change: the plan items already carry "Held by fleet: ...".
- Optional for the integrator: write the feed note of the last run (`HoldFeedResult.Source` is "fresh", "cache" or "none", `Note` says why) into the status; it is only logged now.

## CHANGELOG lines (in the style of the file)

- **Fleet auto-hold.** An update that fails on the Pilot and Early PCs is held for everyone. Every PC reports the updates that failed and the ones it installed in the last 14 days (PV1 `hf=` and `hi=`). The Fleet **Holds** tab counts them per update and holds an update that failed on at least 2 PCs and 10 percent of the PCs that tried it (`AutoHoldMinFailures`, `AutoHoldFailRatePercent`). Hold, Release and Pin are your own decisions.
- **Hold feed.** **Save hold feed...** writes `PatchVice-holds.json` to a folder or file share; the PCs read it from the policy `HoldFeed` (https address or share path, at most 64 KB and 1000 holds, cached, last good copy used for 14 days, `HoldFeedMaxAgeDays`). A feed can only add holds. The plan says "Held by fleet: failed on 3 of 12 Pilot PCs".
- `PatchVice.exe /fleetholds /in <csv or folder> /out <file>` makes the feed from the exported Smart updates status (the CSV of the Fleet tab, or a folder of exported remediation output), so it can be scheduled.

## README text

Under Smart updates: "**Fleet auto-hold.** When an update fails on the Pilot and Early PCs, PatchVice holds it for everyone. The PCs report what they installed and what failed, Fleet decides (Holds tab) and writes a small hold feed to a share or a web address; the PCs read it with the policy `HoldFeed`. A feed can only add holds."
Policies table: `HoldFeed`, `HoldFeedMaxAgeDays` (Smart), `AutoHoldMinFailures`, `AutoHoldFailRatePercent`. Command line: `PatchVice.exe /fleetholds /in <csv or folder> /out <file> [/minfailures <n>] [/failrate <percent>] [/overrides <file>]`; exit 0 written, 2 failed (nothing found or the file could not be written; the old feed is left as it was). Screenshot: `docs/images/patchvice-fleet-holds.png`.

## GUIDE text

**Fleet auto-hold (Holds tab).** 1. Make the status remediation current (the script of 1.4 reports hf and hi) and roll Smart updates out in rings. 2. Open Fleet, Smart updates tab, read the status; open the Holds tab. 3. Each row is an update with the PCs that tried it and the PCs where it failed, by ring. Held rows are red. Choose a row and Hold, Release or Pin. 4. **Save hold feed...** writes `PatchVice-holds.json`. Put it on a share the PCs can read (read access for Domain Computers) or on an https site, and set the policy `HoldFeed` to the address. 5. The PCs read it at every Smart updates run; the plan says "Held by fleet: ..." and the update is not installed. To release, **Release** the update (or remove it) and save the feed again; a feed that is not refreshed lets its automatic holds end after 14 days. **Copy as policy holds** gives the held updates as text for the `Hold` policy, one a line. Scheduled: `PatchVice.exe /fleetholds /in <exported csv or folder> /out \\server\share\PatchVice-holds.json` (it uses your decisions from `%LocalAppData%\PatchVice\fleet-holds-overrides.json`; for a scheduled task under another account give `/overrides <file>`). If a PC cannot read the feed it uses the last good copy for 14 days and never stops the run.

## Real-PC checks

1. Run Smart updates on a Pilot PC with a failing install (or add a Failed line to `History.jsonl`), then `Get-ItemProperty HKLM:\SOFTWARE\PatchVice\Smart` shows `FailedKeys` and `InstalledKeys`; the status remediation output has `hf=` and `hi=` before `sum=` and is under 2048 characters.
2. Intune: the remediation output in the device status still parses (Fleet Smart updates tab shows the PC); the CSV export has the two new columns.
3. Holds tab with two Pilot PCs failing the same update: the row is held, "failed on 2 of N Pilot PCs".
4. Save the feed to a share and to an https site (IIS or blob with a public read); set `HoldFeed`; run `PatchVice.exe /smartagent` (or wait for the task): the log has "Hold feed: 1 update is held by the fleet." and `/smartstatus` shows "Held by fleet: ...".
5. Take the share offline: the next run logs "The hold feed could not be read ... The copy from ... is used." and the update stays held; after `HoldFeedMaxAgeDays` it is no longer held.
6. A feed with a bad key or a file of 100 KB, or a copy of `calc.exe` named `.json`, is refused and logged; the run goes on.
7. `PatchVice.exe /fleetholds /in <export.csv> /out <share>\PatchVice-holds.json` gives the same holds as the tab.
8. Hold an update on the tab, Save, and the PCs hold it with no evidence; Release it, Save, and the next feed no longer holds it.
