# D: Provisioning mode (PatchVice 1.3)

`PatchVice.exe /provision` brings BIOS, firmware and drivers current while Windows is being set up (Autopilot Enrollment Status Page device phase, Configuration Manager task sequence).

## What was built

| File | Content |
| --- | --- |
| `src/ProvisionModel.cs` | `ProvisionArgs` (command line), `ProvisionRules` (kinds, order, size cap, pending-restart rule, time budget, result and exit code), `ProvisionRecord` (registry values) |
| `src/ProvisionContext.cs` | `IProvisionSystem`, `ITsEnvironment`, `ProvisionContext.Detect` (ESP hints, OSD, WinPE, log locations), `ProvisionLog` (CMTrace through the existing `InstallLog`) |
| `src/ProvisionRun.cs` | `ProvisionRun.Run`, `IProvisionInstaller`, `InstallerProvisionInstaller`, `ProvisionDeps` |
| `src/ProvisionWindows.cs` | `WindowsProvisionSystem` (64-bit HKLM, boot time, pending restart), `ComTsEnvironment` (late bound `Microsoft.SMS.TSEnvironment`), `ProvisionCli` (the door from `Cli.Run`) |
| `src/ProvisionPackage.cs` | `ProvisionPackageBuilder`: package folder, install and detection scripts, return codes, ConfigMgr step text, `ToApp` |
| `src/Policy13Provision.cs` | `Policy.ProvisionTimeoutMinutes`, `Policy.ProvisionMaxItemMb` |
| `src/Ui.PackagesProvision.cs` | The tab "Provisioning app for Intune" on the Packages page (build, publish with the assignment picker, scripts, task sequence text) |
| `tests/ProvisionTests.cs`, `tests/ProvisionPackageTests.cs` | 25 tests (216 checks) |

Shared files touched (small hooks): `src/Cli.cs` (`"provision"` in `Words`, one line in `Run` that calls `ProvisionCli.Run`), `src/PatchCli.cs` (one usage line), `src/Ui.PagePackages.cs` (fifth tab, `BuildProvision()`, command palette entry, `--select provision`).

## Command line

```
PatchVice.exe /provision [/kind bios,driver,firmware,dock,software] [/nobios] [/timeout <minutes, default 30>] [/maxsize <MB, default 1024 per item>] [/log <file>]
```

- Default kinds: BIOS, driver, firmware, dock. Software only when `/kind` names it. `/nobios` removes the BIOS. Policy `AllowedKinds` and `DisableBiosUpdates` still cut the list; read only mode installs nothing (exit 0, Partial).
- Order: the installer's order (drivers, firmware, software, docks, other), BIOS always last.
- No Smart updates rules, notices or prompts. Vendor installers may not restart the PC (`BlockVendorRestarts`, `NoReboot`).
- Pending restart (1.2.9 rule): BIOS and firmware wait for a restart that is already pending, except when the PC started less than 10 minutes ago. Drivers go on. Waiting items are skipped, not failed, and give exit 3010.
- BitLocker is suspended for BIOS and firmware by the installer (`SuspendBitLocker = true`).
- Time budget: before each item the run checks the clock; when the budget is used it stops after the current item, the rest is skipped with a log line.
- Size cap: an item over the cap is skipped with a log line. An unknown size (0) is not skipped.
- A BIOS or firmware update the installer refuses for lack of power (charger, battery, unreadable power state) counts as skipped, not failed: laptops on battery must not fail the ESP.

## Context

Only `/provision` decides to run; detection only chooses logs and what the log says.

- ESP hints: `HKLM\SOFTWARE\Microsoft\Windows\Autopilot\EnrollmentStatusTracking\Device\Setup` exists and `HasProvisioningCompleted` is not 1; first sync from `HKLM\SOFTWARE\Microsoft\Enrollments\<id>\FirstSync\IsSyncDone` = 0; presence of the IME `Logs` folder.
- OSD: `Microsoft.SMS.TSEnvironment` (late bound). `_SMSTSInWinPE` = true (or the `MiniNT` key) gives exit 4 and the log line "PatchVice cannot run in Windows PE". `_SMSTSLogPath` adds a copy of the log. When a restart is needed, `SMSTSRebootRequested` is set to `true`.
- Not admin: exit 1 with a log line.

## Logs

CMTrace format (the existing `InstallLog`, also used by the installer; one file per run, the installer's per item lines go to the same file):

1. `/log <file>` when given, else
2. `%ProgramData%\Microsoft\IntuneManagementExtension\Logs\PatchVice-Provision.log` when that folder exists, else
3. `%ProgramData%\PatchVice\Logs\PatchVice-Provision.log`.

In a task sequence the finished file is also copied to `%_SMSTSLogPath%\PatchVice-Provision.log`.

## Result and exit codes

Registry `HKLM\SOFTWARE\PatchVice\Provision` (64-bit view): `LastRun` (string, `yyyy-MM-ddTHH:mm:ss`), `Version`, `Result` (`Done`, `RestartNeeded`, `Partial`, `Failed`), `Installed`, `Failed`, `Skipped` (DWORD), `Duration` (DWORD seconds), `Context` (`Standalone`, `Enrollment Status Page`, `Task sequence`), and `Note` (only when the run ended early: unsupported PC, catalog not available, read only mode).

| Exit | Result | When |
| --- | --- | --- |
| 0 | Done | Nothing left, or nothing to do |
| 0 | Partial | Some item failed (not BIOS or firmware), was skipped (size, time, power, requirement) or the scan could not run (catalog down, PC could not be read, read only mode) |
| 0 | Done + Note | Unsupported make (ASUS and others): a log line, so the ESP does not fail |
| 3010 | RestartNeeded | Any item needs a restart, a BIOS or firmware update is staged, a BIOS or firmware update waits for a restart, or an earlier install still waits for one |
| 1 | Failed | A BIOS or firmware update failed; not administrator; bad command line |
| 4 | none (no registry write) | Windows PE |

Priority: Failed, RestartNeeded, Partial, Done. 1641 is never returned.

## Policies for the ADMX (HKLM\SOFTWARE\Policies\PatchVice)

| Name | Type | Default | Range |
| --- | --- | --- | --- |
| `ProvisionTimeoutMinutes` | DWORD | 30 | 1 to 720 (outside: 30) |
| `ProvisionMaxItemMB` | DWORD | 1024 | 1 to 102400 (outside: 1024) |

Both are only defaults: `/timeout` and `/maxsize` win. Category suggestion: "Provisioning". Text: "Time budget of provisioning mode (minutes)" and "Size cap of one item in provisioning mode (MB)".

## PV1 / status

None needed. The provisioning result is not part of the Smart status line; the registry key is enough (Fleet can read it by remediation if wanted).

## Intune app (Packages page, tab "Provisioning app for Intune")

The package contains `PatchVice.exe` (the exe that is running), `Install-PatchViceProvision.ps1`, `Detect-PatchViceProvision.ps1` and `README.txt`.

- Install command: `powershell.exe -ExecutionPolicy Bypass -NoProfile -File Install-PatchViceProvision.ps1`. The script relaunches itself in 64-bit PowerShell through `sysnative`, runs `.\PatchVice.exe /provision ... /log <file>`, and maps 0 to 0, 3010 to 3010 (also 1641), everything else to 1.
- Uninstall command: `cmd.exe /c exit 0`. Install behavior System. 64-bit. Return codes: 0 success, 3010 soft reboot, 1 failed.
- Detection (script, 64-bit): true when `HKLM\SOFTWARE\PatchVice\Provision` has `LastRun` and `Result` is Done, RestartNeeded or Partial. After Failed the app is retried by the Intune agent. What is left over after a pass goes to Smart updates.
- Maximum run time: time budget plus 30 minutes.
- Publish: the existing `IntunePublisher` and `AssignmentForm`. Assign Required to a device group or All devices.

### Make it a blocking app in the ESP device phase

1. Assign the app Required to a device group (the group the Autopilot devices join) or to All devices. User assignments are not installed in the device phase.
2. Intune admin center, Devices, Enrollment, Windows enrollment, Enrollment Status Page profile: set "Show app and profile configuration progress" and choose the app under "Block device use until these required apps are installed" (Selected).
3. Set "Show an error when installation takes longer than the specified number of minutes" higher than the run time of the app (default 60; the app takes up to the time budget plus downloads, 30 minutes by default).
4. Return code 3010 is a soft reboot: the Intune agent batches the restart to the end of the device phase. Test a BIOS update with a pilot group first.

## ConfigMgr task sequence step

Shown on the tab and saved in the README: package with PatchVice.exe, step "Run Command Line" `PatchVice.exe /provision ...`, success codes `0 3010`, a "Restart Computer" step after it with the condition `SMSTSRebootRequested` equals `True`. The step must run in the full Windows part, not in Windows PE (exit 4).

## Integration hooks for the integrator

- None needed in SmartPlanner/SmartAgent. Optional: an ADMX category "Provisioning" with the two policies above.
- Optional later: Smart updates could skip a run when `Provision\LastRun` is less than 30 minutes old.

## CHANGELOG lines

- Provisioning mode: `PatchVice.exe /provision` installs BIOS, firmware, drivers and docks while Windows is being set up (Autopilot Enrollment Status Page, Configuration Manager task sequence), BIOS last, with no notices and no questions. Exit code 3010 asks for the restart; the result is written to `HKLM\SOFTWARE\PatchVice\Provision` and the log (CMTrace) to `PatchVice-Provision.log` in the Intune Management Extension log folder.
- Packages: new tab "Provisioning app for Intune" builds and publishes the Win32 app (with detection and return codes) and shows the Configuration Manager task sequence step.
- Policies `ProvisionTimeoutMinutes` and `ProvisionMaxItemMB` for the defaults of the time budget (30 minutes) and the size cap per item (1024 MB).

## README / GUIDE text

"Provisioning mode. Run `PatchVice.exe /provision` in Autopilot or a task sequence, and the PC gets its BIOS, firmware and drivers before the user sees it. Build the Intune app on the Packages page (Provisioning app for Intune); make it a blocking app in the Enrollment Status Page. PatchVice never restarts the PC itself: it returns 3010 and Intune or the task sequence restarts. Leftovers are installed later by Smart updates."

## Real PC checks

1. Autopilot (user-driven) with the app as a blocking device app on a Dell, an HP and a Lenovo: the ESP waits, `PatchVice-Provision.log` appears in `IntuneManagementExtension\Logs` (open it in LogVice), the ESP restarts once at the end, BIOS version is new after the restart.
2. A PC that is not Dell, HP or Lenovo: app installs, exit 0, `Result=Done`, `Note` says not supported.
3. Battery laptop without charger: BIOS skipped with a log line, ESP not failed.
4. Task sequence: step in the full OS, `SMSTSRebootRequested` set, restart step runs, `PatchVice-Provision.log` in `_SMSTSLogPath`. In a WinPE step: exit 4.
5. PC with a restart pending for more than 10 minutes: BIOS and firmware skipped, drivers installed, exit 3010. Same PC within 10 minutes of boot: BIOS proceeds.
6. Time budget `/timeout 1` with a large driver queue: stops after the current item, the rest is skipped, exit 0, `Result=Partial`.
7. BitLocker on (silent encryption already done): protection suspended before the BIOS flash, back on after the restart.
8. Run the app twice: the second run is not started (detection true).

## Not done / limits

- The ESP hints (`FirstSync`, `HasProvisioningCompleted`) are logged only; nothing else changes with them.
- The task sequence log copy is made at the end of the run (and after early exits), not line by line.
- A vendor package that restarts the PC itself is skipped (no restarts during setup); Smart updates installs it later.
