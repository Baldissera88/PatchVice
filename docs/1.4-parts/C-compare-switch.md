# 1.4 part C: compare with vendor tools, and switching

## What was built
- **Compare**: PatchVice's scan next to what the vendor tool on this PC would install, as rows Both, Only PatchVice, Only the vendor tool, Different version, each with a plain reason. Summary line: "PatchVice found 14, Dell Command Update found 12: 11 the same, 3 only PatchVice, 1 only Dell Command Update." Export CSV and a self-contained HTML report (inline style, no script, no link, no picture) for customer demos.
- **Readers**: Dell Command Update (`dcu-cli.exe /scan -report=<folder>`, parses `DCUApplicableUpdates.xml`), HP Image Assistant (`HPImageAssistant.exe /Operation:Analyze /Action:List /Category:All /Silent /ReportFolder:<folder>`, JSON or XML report), Lenovo Thin Installer (`ThinInstaller.exe /CM -search A -action LIST -includerebootpackages 1,3,4 -noicon -noreboot`, output and log parsing). Lenovo System Update and Commercial Vantage have no list mode: their logs are read as "installed earlier" information only, and the result says it cannot compare.
- **Switch**: reads the settings of the vendor tools (registry; Dell also `/configure -exportSettings` when asked), maps them to suggested Smart settings (schedule, kinds, BIOS, optional) as `.reg` and policy text, and "Turn off vendor updates" disables only the update scheduled tasks of the vendor tools (services only with the policy `SwitchDisableServices` = 1, and then only the Dell service when Dell Command | Update is the scheduler). Every change is recorded in `%ProgramData%\PatchVice\Switch\changes.json` (administrators only) and Undo restores exactly that. Nothing is ever uninstalled; the uninstall command is shown as text only.
- **Page "Compare"** (id `compare`, This PC group, after Smart updates; it is after Smart and not directly after Updates so the 1.1 test "Smart is right after Updates" stays true): tool status, Run comparison (worker thread, progress, Cancel), filter chips, result list, Export CSV / HTML, and the "Switch to PatchVice" section with the tool settings, the suggested settings, and Turn off vendor updates / Undo / Copy .reg / Save .reg / Copy policy text / Copy uninstall commands. Demo data for `--demo dell|hp|lenovo`. Picture: `docs/images/patchvice-compare.png`.
- **CLI**: `/compare [/run] [/json [<file>]] [/csv <file>] [/html <file>]`, `/switch /report [/dellexport]`, `/switch /apply /confirm`, `/switch /undo`. Without `/run`, `/compare` only shows the tools it found and runs nothing. Exit codes of `/compare`: 0 the lists are the same, 1 they differ, 2 failed, 4 no vendor tool (or not a Dell, HP or Lenovo). `/switch`: 0 done, 2 refused or failed.

## Safety
- The vendor tool is run only on request (`/run`, the Run button), only in list/scan mode, with a 10 minute limit; `VendorCommands.IsReadOnly` allows exactly four command forms (Dell scan, Dell export settings, HPIA list, Thin Installer list) and refuses anything with install, apply, uninstall, download in it. No install mode is ever started.
- Reports are untrusted data: size cap 8 MB, 2000 items, 300 characters a field, DTD refused, no entity expansion, nothing from a report is run or opened. The report folder is `%ProgramData%\PatchVice\Compare\<guid>` (SYSTEM and Administrators only), or `%LocalAppData%\PatchVice\Compare\<guid>` when not an administrator (then Dell says it needs administrator rights). The folder is deleted after the run.
- Apply needs administrator, `/confirm` (or the confirmation dialog) and is refused in ReadOnly mode. Each change is written to the record before the next one; a record that cannot be saved stops the run. A task already off is left alone and not recorded (Undo never turns on what was off before). Running Apply again changes nothing more. The record is read as data on Undo (task paths and service names are validated; start types must be auto, delayed-auto, demand, disabled). A task path from a report is checked again against the known vendor task names at apply time. Windows Update, PatchVice's own tasks and other tasks are never touched.

## Public API (all in `namespace PatchVice`)
- `src/VendorCompareModel.cs`: `VendorItem`, `VendorReport`, `VendorToolStatus`, `CompareStatus`, `CompareRow`, `CompareResult`, `CompareContext`.
- `src/VendorCompareParsers.cs`: `VendorReports.ParseDell/ParseHpia/ParseLenovo(text, out error)`, `KindOf`, `Clip`, `LoadXml`, `ParseDate`, `CleanVersion`.
- `src/VendorCompareEngine.cs`: `VendorCompareEngine.Compare(report, findings, ctx)`, `SummaryLine`, `Csv`, `Html(result, pcLabel, version)`, `Json(result, version, now)`, `NormId`, `SameVersion`.
- `src/VendorCompareReal.cs`: `IVendorFiles`, `VendorEnv`, `VendorCommands`, `VendorTools.Detect(vendor, env, files, reg, tasks, apps)` (uses `SmartConflicts.Detect` for scheduled/installed), `VendorCompareService.Run`, `WindowsVendorFiles`, `VendorFolderAcl`.
- `src/VendorSwitch.cs`: `VendorSwitch.Build(...)` -> `SwitchReport` (tools, settings, tasks, services, `SwitchSuggestion`, `RegText`, `PolicyText`), `ToolOfTask`, `ReportText`.
- `src/VendorSwitchApply.cs`: `ITaskControl`, `IServiceControl`, `ISwitchStore`, `VendorSwitchApply.Apply/Undo/HasRecord/Parse/Write`, `FileSwitchStore`, `SchtasksControl` (schtasks.exe), `ScServiceControl` (sc.exe).
- `src/VendorCompareCli.cs`: `CompareDeps` (`Real()`, `RunCompare`, `SwitchReport`, `TurnOff`, `Undo`, `DellExport`), `CompareCli.Handles/Run/Usage`.
- `src/VendorCompareDemo.cs`: `VendorCompareDemo.Demo(vendor)` (deps with fakes), `Result(vendor)`.
- `src/Policy14Switch.cs`: `Policy.CompareHpiaPath`, `Policy.SwitchDisableServices`.
- `src/Ui.PageCompare.cs`, `src/Ui.CompareKit.cs`: `ComparePage`, `CompareFilterBar`.

## Policies needed in the ADMX (HKLM\SOFTWARE\Policies\PatchVice, not the Smart sub key)
| Value name | Type | Default | Meaning |
|---|---|---|---|
| `CompareHpiaPath` | REG_SZ (text) | not set | Path of `HPImageAssistant.exe` or of its folder. Default places: `C:\HPIA`, `Program Files\HP\HPIA`. |
| `SwitchDisableServices` | DWORD 0/1 | 0 | 1: "Turn off vendor updates" also sets the Dell Client Management Service (only when Dell Command Update is the scheduler) to disabled. 0: scheduled tasks only. |

## PV1 / status values
None.

## Hooks done in shared files (small, marked)
- `src/Contracts.cs`: `PageIds.Compare = "compare"`, in `PageIds.All` after Smart.
- `src/Ui.Registry.cs`: the `PageInfo` for `ComparePage` (Glyph.Merge, no key, This PC group) before Drivers.
- `src/ShellModel.cs`: `SidebarFit.Pages` 10 -> 11. `tests/ShellTests.cs`: page order and the sidebar fit heights (560 for 32 px rows with labels, 510 for 28 px with labels, 500 no labels, 430 scrolls).
- `src/Cli.cs`: `"compare"`, `"switch"` in `Words`, and one line before `ProvisionCli.Handles` that calls `CompareCli.Run`. `src/PatchCli.cs`: usage text through `CompareCli.Usage()`.

## Integration hooks the integrator must call
None are required. Optional: add `/compare` and `/switch` to the command line part of the About dialog and to docs/GUIDE.md.

## CHANGELOG lines (1.4.0)
- **Compare** page and `/compare`: PatchVice's updates next to what Dell Command Update, HP Image Assistant or Lenovo Thin Installer would install on this PC, with the reason for every difference, and a CSV and an HTML report for customers. The vendor tool is only asked to list, on request.
- **Switch to PatchVice**: reads how the vendor tool is set and suggests matching Smart updates settings (`.reg` and policy text). **Turn off vendor updates** disables only the update scheduled tasks of Dell, HP and Lenovo tools after a confirmation, records what it changed, and **Undo** puts it back (`/switch /report`, `/switch /apply /confirm`, `/switch /undo`). Nothing is uninstalled.
- New policies: `CompareHpiaPath`, `SwitchDisableServices`.

## README / GUIDE text
Compare with your vendor tool. Open **Compare** (or run `PatchVice.exe /compare /run`) to see what Dell Command Update, HP Image Assistant or Lenovo Thin Installer would install on this PC next to PatchVice's list. Each difference has a plain reason (PatchVice never installs an older version, its detection rule says it is installed, the update is turned off by your policy, the tool's catalog has not got it yet). Save a CSV or a one-file HTML report to show a customer. The vendor tool is only asked to list; nothing is installed. Dell Command Update needs administrator rights to scan.

Switch to PatchVice. Under "Switch to PatchVice" PatchVice shows how the vendor tool is set and which Smart updates settings match (schedule, kinds, BIOS). **Turn off vendor updates** disables only the scheduled update tasks of the vendor tools, after a confirmation, and writes down what it changed; **Undo** puts it back exactly. PatchVice never uninstalls the tool; it shows the uninstall command for you to use.

## Real-PC checks (nothing here could run on Windows)
1. Dell: with Dell Command Update installed, `PatchVice.exe /compare` (no list run), then `/compare /run` as administrator: check `dcu-cli.exe /scan -report=<folder>` writes `DCUApplicableUpdates.xml` and that the element names match `tests/fixtures/compare/dell-DCUApplicableUpdates.xml` (guessed: update, name, version, date, category, type, release, urgency). Check the exit codes (0, 500 for no updates). Check `/configure -exportSettings` writes an XML file and which names it uses; fix `VendorSwitch` names accordingly.
2. HP: with HPIA at `C:\HPIA`, `/compare /run`: where the JSON report is written (the reader searches the folder and 3 levels below) and its keys (`Recommendations`, `SoftPaq.Id/Name/Version`, `TargetComponent`, `TargetVersion`, `ReferenceVersion`); the exit codes (0, 256, 3010 are accepted).
3. Lenovo: with Thin Installer, check where `-action LIST` puts the list (stdout and `...\ThinInstaller\Logs` or `%ProgramData%\Lenovo\ThinInstaller\logs` are read) and the line format; the System Update / Vantage log folders under `%ProgramData%\Lenovo` (guessed).
4. Scheduled task names: list the tasks of the vendor tools (`schtasks /Query /FO CSV /NH`) and check `VendorSwitch.ToolOfTask` finds the real update tasks (`\TVT\TVSUUpdateTask`, Vantage update tasks, Dell Command Update tasks, HPIA) and none other.
5. `/switch /apply /confirm` as administrator on a test PC, then `schtasks /Query` shows the tasks disabled, `changes.json` exists under `%ProgramData%\PatchVice\Switch` and only SYSTEM and Administrators can open it; `/switch /undo` enables them again; run both twice.
6. With `SwitchDisableServices` = 1 on a Dell with Dell Command Update on a schedule: the Dell Client Management Service becomes disabled and Undo restores its start type (check "delayed-auto").
7. Not an administrator: the report folder is under `%LocalAppData%\PatchVice\Compare`, Dell says it needs administrator rights, and Apply is refused.

## Unfinished / uncertain
- The exact element and key names of the reports and of the vendor settings are from memory (marked in comments and, in the report, "name may differ by version"). Parsers take several spellings and skip what they do not know.
- Lenovo System Update and Commercial Vantage history is read from guessed log folders; if none is found the page says nothing was found.
- Compare uses PatchVice's own scan (all kinds, not-applicable included); it does not apply Smart wait days.
