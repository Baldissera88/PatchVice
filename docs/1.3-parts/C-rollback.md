# C: driver rollback (PatchVice 1.3)

## What it is
When PatchVice installs a driver, dock or device firmware package, it first notes the driver the device has now (and, when allowed, copies it with `pnputil /export-driver`). The note goes into the history entry. Later a person (History page, `/rollback`) or the AutoRollback policy can put that earlier driver back on that one device. This is the one documented exception to "never older": only by an explicit confirm or the AutoRollback policy, and logged as a `RolledBack` history line.

## Files
- src/DriverStore.cs: `IDriverStore`, `DriverStoreRules` (pure: store folder checks, INF `DriverVer` parsing, version packing, record validation), `DriverBackupStore` (backup folders, pruning, 2 GB total cap).
- src/DriverStoreNative.cs, src/DriverStoreWindows.cs: SetupAPI (`SetupDiGetDeviceProperty`, `SetupGetInfDriverStoreLocation`) and `pnputil /export-driver` (Sysnative-safe via `IInstallEnvironment.SystemTool`).
- src/RollbackDriver.cs, src/RollbackDriverWindows.cs: `IRollbackDriver`; real one uses `SetupDiGetClassDevs` + `SPDIT_COMPATDRIVER` + `DI_ENUMSINGLEINF` + `DI_FLAGSEX_ALLOWEXCLUDEDDRVS`, picks the node with the recorded version/date, `DiInstallDevice` for that device instance; fallback `DiRollbackDriver`.
- src/RollbackService.cs: `Plan`, `Execute`, `ExecuteAuto`, `AutoRollbackFor`, `FindInstallFor`, `HasUsableRecord`, `Find`.
- src/RollbackCapture.cs: `IRollbackCapture`, `RollbackCapture` (record + backup + prune).
- src/RollbackHolds.cs: `IRollbackHolds`, `SmartStateHolds`, static `RollbackHolds.Write(statePath, vendorName, updateId)`.
- src/RollbackCli.cs: `/rollback` logic and `NewService()` (real parts).
- src/Policy13Rollback.cs: policies.
- tests/RollbackTests.cs (26 tests, 181 checks), tests/fixtures/rollback/.

## Edits in shared files (all small, marked "1.3 rollback")
- Installer.cs: `public IRollbackCapture Capture;`, `Run_.Records`, capture right before the install command runs (Driver/Dock/Firmware, not in a dry run), record put into the history entry of a finished install.
- Wiring.cs `NewInstaller()`: `i.Capture = new RollbackCapture(new DriverStoreWindows(...))`.
- History.cs / HistoryJson.cs: `entryId` and flat `rb*` keys, read strictly (a bad GUID or a record without device and version is dropped); old lines read as before. `History.FromOutcome` and `History.Append` set `EntryId` (new GUID) when missing.
- ReportText.cs: `RolledBack` shows as "Rolled back" (tone: needs attention).
- Ui.PageHistory.cs: "Roll back" button (enabled when the selected line has a usable record), asks first, runs on a worker.
- PatchCli.cs: `CliMode.Rollback`, `CliArgs.RollbackId/RollbackList/Confirm`, `CliDeps.Rollback`, usage text. Cli.cs: "rollback" word and `deps.Rollback`.

## Public API (for the integrator)
```
RollbackService(IDriverStore, IRollbackDriver, History, IRollbackHolds)
RollbackPlan    Plan(HistoryEntry)
RollbackOutcome Execute(HistoryEntry, bool confirm)
RollbackOutcome ExecuteAuto(HistoryEntry)                       // needs Policy.AutoRollback
RollbackOutcome AutoRollbackFor(HealthFinding, History)         // also (HealthFinding, List<HistoryEntry>)
HistoryEntry    FindInstallFor(HealthFinding, List<HistoryEntry>)
static bool HasUsableRecord(HistoryEntry), HistoryEntry Find(list, id)
RollbackCli.NewService()                                        // real wiring
RollbackHolds.Write(statePath, vendorName, updateId)            // same key as SmartKeys.Of; null = written
```
`AutoRollbackFor` returns null when nothing was done (policy off, no recorded install for that update/device). Otherwise the outcome (Success, RestartNeeded, Message, Warnings, Entry).

## Policies (for the ADMX; read through Policy, partial file Policy13Rollback.cs)
| Name | Key | Type | Default |
|---|---|---|---|
| AutoRollback | HKLM\SOFTWARE\Policies\PatchVice\Smart | DWORD 1 = on | off |
| DriverBackup | HKLM\SOFTWARE\Policies\PatchVice | DWORD 0 = off | on |
| DriverBackupMaxMB | HKLM\SOFTWARE\Policies\PatchVice | DWORD, 64 to 20480 | 2048 |

DriverBackupMaxMB is the total for all backups; the oldest folders are deleted first, the newest is kept. A single driver bigger than the cap is not copied (the record is still written).

## PV1/status values
None needed. (The integrator may add "rolled back: <title>" to the Smart status text; `RollbackOutcome.Message` is plain words.)

## Integration hooks (exact calls)
1. Smart agent, after the health check wrote holds (SmartAgent.cs near `HoldKeysFor`): when `Policy.AutoRollback` is on, for each new `HealthFinding h` in `found`: `RollbackOutcome o = RollbackCli.NewService().AutoRollbackFor(h, Wiring.NewHistory());` then log `o.Message` and, if `o.RestartNeeded`, treat it as a pending restart (the service already calls `MarkRebootPending("Driver rollback")`). The service already writes the hold with `RollbackHolds.Write(SmartPaths.StateFile, ...)`; because the agent saves its own `state` object afterwards, the integrator must either add the key to the in-memory `state.LocalHolds` too (`SmartKeys.Of(h.Update)` is the same key) or call `AutoRollbackFor` with an `IRollbackHolds` that adds to `state.LocalHolds`. Use the second: `new RollbackService(store, driver, history, myHoldsThatAddToState)`. Otherwise the agent's save overwrites the file hold.
2. Smart agent setting `AutoRollback` into `SmartSettings` is optional; the policy is read at the call (`Policy.AutoRollback`).
3. ADMX/ADML: the three policies above. Explain text: AutoRollback "When the health check finds a new problem after PatchVice installed a driver, put the earlier driver back on that device. Off by default."; DriverBackup "Keep a copy of the driver that is replaced, so it can be put back. On by default."; DriverBackupMaxMB "The most disk space all driver backups may use. Default 2048 MB."

## CHANGELOG lines (existing style)
- Driver rollback: PatchVice notes the driver a device has before it installs a new one and can put it back for that one device (History page "Roll back", `PatchVice.exe /rollback <id> /confirm`, `/rollback /list`). A rollback is a normal history line (Rolled back) and holds the update on this PC.
- Backup of the replaced driver in `%ProgramData%\PatchVice\DriverBackup` (administrators only, 2 GB in all by default). Policies: DriverBackup, DriverBackupMaxMB.
- Policy AutoRollback (off by default): when the health check finds a problem after an install, the driver is rolled back by itself.
- History lines have an id (`entryId`); older lines still read.

## README/GUIDE text
"Roll back a driver: on the History page pick a driver install and choose Roll back, or run `PatchVice.exe /rollback /list` and then `PatchVice.exe /rollback <id> /confirm` as an administrator. PatchVice puts the earlier driver back on that device only, adds a hold so Smart updates does not install the update again on this PC (release it with `/smartreset holds`), and tells you when a restart is needed. A device added later may still take the newer driver. Rolling back needs a driver that PatchVice noted before the install, so installs from before 1.3 cannot be rolled back."

## Real-PC checks
1. Install a newer graphics/network driver with PatchVice on a test PC (admin); History line has "Roll back"; `%ProgramData%\PatchVice\DriverBackup\<guid>` exists, owner Administrators, no Users access.
2. `/rollback /list` shows the id and "can roll back to <old version>". `/rollback <id>` without `/confirm` changes nothing. With `/confirm` as admin: device shows the old version in Device Manager; exit code 0 or 3010; a RolledBack history line; `state.json` LocalHolds has `Vendor:Id`.
3. Not elevated: refused with "needs administrator rights".
4. Remove the old package (`pnputil /delete-driver oemNN.inf /uninstall /force`) then roll back: the backup INF is used; remove the backup folder as well: Device Manager's one-step rollback is tried; with nothing left the plan says "The earlier driver is no longer on this PC."
5. Check the struct layouts on x64 and x86 builds (`SP_DRVINFO_DATA` uses Pack 8, size read with Marshal.SizeOf); `DiRollbackDriver` flags are 0. If `SetupDiBuildDriverInfoList` finds no node for an INF with several models, try the same with a `SPDIT_CLASSDRIVER` list.
6. A driver whose oemNN number was reused (delete and install another package) must not count as present.
7. Two identical devices (same hardware id): only the recorded device instance changes.
