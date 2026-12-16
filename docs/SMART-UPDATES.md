# Smart updates (PatchVice 1.1)

Smart updates keep Dell, HP and Lenovo PCs current on their own, without the restart-every-day problem of automatic driver approval. PatchVice installs what needs no restart whenever the user is not disturbed, and collects everything that needs a restart into one restart a week. It paces the rollout with rings, checks the PC after the restart, and holds an update that broke something.

## The rules

1. **Rings.** Policy `Ring` = Pilot, Early or Broad. Each ring waits a number of days after the vendor's release date before it installs, per kind:

   | Ring | Drivers | Firmware | BIOS | Software |
   |---|---|---|---|---|
   | Pilot | 0 | 0 | 0 | 0 |
   | Early | 3 | 7 | 14 | 3 |
   | Broad | 7 | 14 | 30 | 7 |

   Each value can be overridden by policy. An update with no release date counts from the day PatchVice first saw it. Critical updates can skip the wait (`CriticalSkipsWait`, off by default).
2. **Holds.** Policy `Hold` lists vendor ids or words in titles (one per line) that never install anywhere. The health check adds local holds on its own.
3. **No-restart updates** (a driver or software that the vendor says needs no restart) install at the daily run, when the user is not disturbed. **Disruptive drivers** (display, network, Bluetooth, audio, USB controllers, docks) can blank the screen or drop a call, so they install only when no one is signed in, the session is locked or idle for 15 minutes, or in the restart window.
4. **Restart updates** (BIOS, firmware, and anything the vendor marks as needing a restart) are downloaded in advance and installed together in the **restart window**: `RestartDay` (default Wednesday) from `RestartWindowStart` (default 17:00). `RestartSchedule` sets how often: `Daily` (every day at the start time), `Weekly` (every `RestartDay`, the default) or `Monthly` (the `MonthlyWeek`'th `RestartDay` of the month, 1-4 or 5 for the last, e.g. the 2nd Wednesday, the day after Patch Tuesday). `RestartEveryDays` (default 1 daily, 7 weekly, 28 monthly) is the minimum gap between two PatchVice restarts.
5. **Riding along.** When Windows already needs a restart (Windows Update, an installer), restart updates are installed at once and finish with that restart, so no extra restart is needed. This does not count against the weekly limit.
6. **Restart, kindly.** After restart updates are installed, the user gets a notice: Restart now, Restart tonight (22:00, `TonightTime`), or Remind me later (1 h, 4 h, tomorrow). The deadline is `RestartDeadlineHours` (default 48) after the install. Before the deadline the user gets a 15-minute countdown with a final "Restart now", then Windows restarts. Never during a call or presentation, unless the deadline has passed for more than `DeadlineGraceHours` (default 8).

   - **An unexpected restart.** A driver that was expected to need no restart can return 3010 (restart needed) outside the window. Its deadline is then the start of the next allowed window plus `RestartDeadlineHours`, so no restart is forced before the window. BIOS and firmware keep install time plus 48 hours, because BitLocker is suspended only for a short time and must not wait for the next window.
   - **At least 12 hours apart.** PatchVice asks Windows for an automatic restart (deadline, or nobody signed in) at most once in 12 hours for the same pending restart, so a PC whose boot time cannot be read is not restarted in a loop.
   - **A missed "tonight".** If the PC was asleep or off at the time and PatchVice comes back more than 60 minutes late, the choice is dropped. The user is asked again, and the PC is not restarted the next morning.
   - **Shared PCs.** When several people are signed in, anyone's choice applies to the PC, and each one has a tray icon. A choice of Restart now is valid for 15 minutes, a Restart tonight for 24 hours, and a choice file that another user made in someone's name is removed.
7. **Don't disturb.** Nothing installs while the user is in a call (microphone or camera in use), presenting, or running a full-screen app, and no notice pops up then. Nothing installs on battery under 50 %, BIOS and firmware never on battery, nothing big (> 200 MB) downloads on a metered connection.
8. **Health check.** Before restart updates are installed, PatchVice saves the list of devices with a problem (Device Manager code ≠ 0) and the driver versions. After the restart it compares them. A device that now has a problem and that an update touched is reported, and the update is held on this PC (and listed in the status so an administrator can hold it for everyone). The same check runs after no-restart driver installs.

   - **Codes that are ignored:** 14 (waits for a restart), 21 (Windows is removing it), 22 (disabled by the person), 45 (not connected now) and 47 (prepared for removal). They are not problems of an update.
   - **No list before, no compare.** When the devices could not be read before the install, nothing is compared afterwards, and the log says so. A device that already had a problem before the install is never blamed on the update.
   - **The status counts what is still held.** `HealthProblems` is the number of findings from the last 7 days whose update is still held on this PC, not the history of 20 findings. It goes back to 0 when the hold is released or the findings are older than 7 days.
9. **Releasing holds.** A hold from the health check stays until an administrator clears it: `PatchVice.exe /smartreset holds` (administrator, exit code 0) or **Release holds on this PC** under Health check on the Smart updates page, which names the held updates and asks first. Both clear `LocalHolds` and the health list in `state.json`, keep everything else, and bring `status.json` and the status values in the registry in line at once. A hold set by policy (`Hold`) is not touched.

## Parts

| Part | Runs as | What it does |
|---|---|---|
| `PatchVice.exe /agent` | SYSTEM, scheduled task `\PatchVice\Smart updates` (daily at a random time 10:00–15:00, at startup + 5 min, and every 2 hours) | One cycle: health check, scan, plan, install, ask for restart, write status |
| `PatchVice.exe /notify` | the signed-in user, scheduled task `\PatchVice\Smart updates notices` (at log on) | Tray icon, notices, countdown, user's choice; reports "busy" (call, presentation, full screen, idle time) |
| `PatchVice.exe /register` and `/unregister` | admin | Creates or removes both tasks; run by the MSI, an Intune platform script or the app |
| Smart updates page | the app | What waits and why, with dates; next restart window; health check; Run now |
| Fleet → Smart updates | the app, Graph | The status of every PC from an Intune remediation that only reports |

Nothing runs unless policy `SmartUpdates` is on (or the local setting on the Smart updates page, when no Smart updates policy is set). The MSI makes the tasks when installed with `SMARTUPDATES=1`.

The tray menu (Windows+B, then the menu key or Shift+F10, so it works with the keyboard alone) has: Open PatchVice, a status line, Restart now (with a "Yes, restart now" step), Cancel the restart (during a countdown), Restart tonight, Remind me later and Exit for this session. A choice that does not apply is hidden.

## Settings

- **Policy:** `HKLM\SOFTWARE\Policies\PatchVice\Smart`, from the ADMX category Smart updates (23 settings). When any value is set there, the policy is used and the page is read only.
- **Local, without Intune:** `HKLM\SOFTWARE\PatchVice\SmartSettings`, written by the Smart updates page (administrator). It holds the same value names as the policy. A policy always wins.
- Defaults: ring Broad, weekly on Wednesday from 17:00, `RestartEveryDays` 7, deadline 48 h, grace 8 h, tonight 22:00, battery 50 %, metered 200 MB, idle 15 minutes, health check on, BIOS allowed.

## Files

- State: `%ProgramData%\PatchVice\Smart\state.json` (SYSTEM and Administrators only). Fields: `FirstSeen` (when an update was first seen), `LastRun`, `LastRestartRequested`, `RestartPendingSince`, `RestartDeadline`, `BootAtInstall`, `LastCountdownAt`, `BaselineMissing`, `AwaitingCheck` (installed, not yet checked), `ProblemsBefore`, `LocalHolds`, `Health` (the last 20 findings), `Failures` and `LastFailure` (retry after 1, 2, 4 days, at most 3 tries).
- Status for users and reports: `%ProgramData%\PatchVice\Smart\status.json` (read for users) and `HKLM\SOFTWARE\PatchVice\Smart` values (for ConfigMgr hardware inventory and Intune remediation output).
- User choices and presence: `%ProgramData%\PatchVice\Smart\Users\<SID>.json`, written by `/notify`, read by the agent with strict parsing. A user can only delay their own notices; the deadline still applies. The agent removes a folder link or a file that a user planted in the Smart folder, and a choice file that another user made.

## Roll out with Intune

1. **Import the ADMX.** Packages > Smart updates saves a folder with `PatchVice.admx` and `en-US\PatchVice.adml`. In Intune, Devices > Configuration > Import ADMX, upload both and wait for Available.
2. **Make ring groups.** Pilot, Early and Broad, one group per ring and a device in only one. Put IT staff and a few volunteers from every model in Pilot and Early, so a bad update shows up there first.
3. **One policy per ring.** Create an Imported Administrative templates profile for each ring (Computer configuration > PatchVice > Smart updates). Set Turn on Smart updates to Enabled and Ring to the ring. The `.reg` file and the CSV of the ring list the values. Assign it to the group.
4. **Make the tasks on the PCs.** Either deploy the MSI with `msiexec /i PatchVice.msi SMARTUPDATES=1 /qn`, or upload `Register-PatchViceSmartUpdates.ps1` as a platform script (not as the logged on user, 64 bit PowerShell). `Unregister-PatchViceSmartUpdates.ps1` removes them.
5. **Report the status.** Make a remediation named exactly `PatchVice Smart updates status` with `Report-PatchViceSmartStatus.ps1` as the detection script and no remediation script, daily. The script reads `HKLM\SOFTWARE\PatchVice\Smart` and writes one line (`PV1|ring=…|health=…`). Intune shows a PC with a restart pending or a health problem as With issues.
6. **Look at it.** In PatchVice, Fleet > Smart updates reads that output with Graph: PCs reporting, restart pending or overdue, health problems, errors and PCs that have not reported for 3 days.
7. **Move a PC to another ring** by changing its group. The next run uses the new ring.

## Roll out with ConfigMgr

1. **Settings.** Use Group Policy (copy the ADMX and ADML to the central store: Computer Configuration > Administrative Templates > PatchVice > Smart updates), or run the `.reg` file of the ring from a package or a script on the collection of that ring (`regedit /s PatchVice-Smart-Early.reg`).
2. **Tasks.** Install the MSI with `SMARTUPDATES=1`, or run `PatchVice.exe /register` as SYSTEM.
3. **Hardware inventory.** Add `PatchVice-Smart-configuration.mof` to the end of `configuration.mof` on the site server, import `PatchVice-Smart-import.mof` (Administration > Client Settings > Default Client Settings > Hardware Inventory > Set Classes > Import) and turn on the class PatchVice Smart updates.
4. **Baseline.** A configuration item that tests `HKLM\SOFTWARE\PatchVice\Smart\HealthProblems` equal to 0 and `RestartPending` for an overdue `RestartDeadline` gives a compliance view of the same facts as the Fleet tab.
5. Do not use a deployment of `/install` (or the 1.0.0 remediation scripts) on the same PCs, see the next section.

## Avoid two update sources

Smart updates take drivers, firmware, BIOS and vendor software from the vendors' catalogs, the same ones that Lenovo Vantage and System Update, Dell Command Update and HP Image Assistant use. Windows Update has a different driver set. Two sources of the same kind fight: one installs a driver and the other replaces it, or both ask for a restart. Pick one source for each kind.

- **Drivers from Windows Update.** Turn them off for the PCs that have Smart updates: in Intune, a Windows quality update policy with Do not include drivers with Windows quality updates (or the Settings catalog item), and no Windows Driver Updates profile for them. In Group Policy: Do not include drivers with Windows Updates.
- **Vendor tools.** Turn off automatic updates in Lenovo Commercial Vantage, Dell Command Update and HP Support Assistant or HP Image Assistant, when they are deployed. They can stay for support use.
- **PatchVice itself.** Do not run the remediation scripts of 1.0.0 (`/install`) on the same PCs, and do not approve drivers for the same devices in Driver approvals.

## Contract

`src/SmartModel.cs`: settings, state, signals, the plan and the interfaces between the planner, the agent, the notifier and the pages.
