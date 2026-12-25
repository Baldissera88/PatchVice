# Smart updates (PatchVice 1.6)

Smart updates keep Dell, HP and Lenovo PCs current on their own, without the restart-every-day problem of automatic driver approval. PatchVice installs what needs no restart whenever the user is not disturbed, and collects everything that needs a restart into one restart a week. It paces the rollout with rings, checks the PC after the restart, and holds an update that broke something.

Version 1.2 is about **no unintended restarts**: a PC is restarted only in the cases listed under [When does PatchVice restart a PC?](#when-does-patchvice-restart-a-pc), and every one of them has safeguards. Version 1.2 also finds other update tools on the PC, see [Avoid two update sources](#avoid-two-update-sources).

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
6. **Restart, kindly.** After restart updates are installed, the user gets a notice: Restart now, Restart tonight (22:00, `TonightTime`), or Remind me later (1 h, 4 h, tomorrow). The deadline is `RestartDeadlineHours` (default 48) after the install. Before the deadline the user gets a 15-minute countdown with a final "Restart now", then Windows restarts. Never during a call or presentation, unless the deadline has passed for more than `DeadlineGraceHours` (default 72, so a call is never cut off unless an administrator lowers it). The restart then also needs the safeguards of [When does PatchVice restart a PC?](#when-does-patchvice-restart-a-pc).

   - **An unexpected restart.** A driver that was expected to need no restart can return 3010 (restart needed) outside the window. Its deadline is then the start of the next allowed window plus `RestartDeadlineHours`, so no restart is forced before the window. BIOS and firmware keep install time plus 48 hours, because BitLocker is suspended only for a short time and must not wait for the next window.
   - **At least 12 hours apart.** PatchVice asks Windows for an automatic restart (deadline, or nobody signed in) at most once in 12 hours for the same pending restart, so a PC whose boot time cannot be read is not restarted in a loop.
   - **A missed "tonight".** If the PC was asleep or off at the time and PatchVice comes back more than 60 minutes late, the choice is dropped. The user is asked again, and the PC is not restarted the next morning.
   - **Shared PCs.** Each signed-in user has a tray icon. A **Restart now** or **Restart tonight** is honoured only when that user is the only one signed in (a user that Windows cannot name counts as another user). With two users the agent ignores the choice, the notifier does not call shutdown.exe, and the card and the tray say: "Another user is signed in on this PC, so PatchVice can't restart it now. It restarts at the deadline, outside active hours." A choice of Restart now is valid for 15 minutes, a Restart tonight for 24 hours, and a choice file that another user made in someone's name is removed. Remind me later works for any user and never goes past the deadline.
7. **Don't disturb.** Nothing installs while the user is in a call (microphone or camera in use), presenting, or running a full-screen app, and no notice pops up then. Nothing installs on battery under 50 %, BIOS and firmware never on battery, nothing big (> 200 MB) downloads on a metered connection.
8. **Health check.** Before restart updates are installed, PatchVice saves the list of devices with a problem (Device Manager code ≠ 0) and the driver versions. After the restart it compares them. A device that now has a problem and that an update touched is reported, and the update is held on this PC (and listed in the status so an administrator can hold it for everyone). The same check runs after no-restart driver installs.

   - **Codes that are ignored:** 14 (waits for a restart), 21 (Windows is removing it), 22 (disabled by the person), 45 (not connected now) and 47 (prepared for removal). They are not problems of an update.
   - **No list before, no compare.** When the devices could not be read before the install, nothing is compared afterwards, and the log says so. A device that already had a problem before the install is never blamed on the update.
   - **The status counts what is still held.** `HealthProblems` is the number of findings from the last 7 days whose update is still held on this PC, not the history of 20 findings. It goes back to 0 when the hold is released or the findings are older than 7 days.
9. **Releasing holds.** A hold from the health check stays until an administrator clears it: `PatchVice.exe /smartreset holds` (administrator, exit code 0) or **Release holds on this PC** under Health check on the Smart updates page, which names the held updates and asks first. Both clear `LocalHolds` and the health list in `state.json`, keep everything else, and bring `status.json` and the status values in the registry in line at once. A hold set by policy (`Hold`) is not touched.

10. **Security fixes can skip the wait (1.3).** With the policy `SecurityFixesSkipWait` = 1, an update that fixes a known exploited problem (CISA list), or whose score is `SecuritySkipWaitCvss` (9 by default) or more, does not wait for its ring. This is for drivers, firmware, docks and software. A BIOS waits only as long as the Early ring (14 days at most), because a BIOS is the riskiest update. Everything else is unchanged: holds still win, report only still installs nothing, and the deadlines and every restart rule apply as before. The plan and the status say why: "Security fix (CVE-2026-1234, known exploited)" or "(CVE-2026-1234, CVSS 9.8)". The advisories are looked up after each scan; when the lookup fails, the update waits as usual and nothing fails. The setting is read from the policy only.
11. **BIOS settings at the restart (1.3).** With a policy for the BIOS settings (`HKLM\SOFTWARE\Policies\PatchVice\BiosSettings`), the plan says how many differ. With `BiosSettingsEnforce` = 1 they are written right before every restart that PatchVice makes itself: the restart window and the end of provisioning, but not a restart that Windows needed anyway. BitLocker is suspended for that restart. The plan says "BIOS settings: 2 changes at the next restart". When only BIOS settings are waiting, they ask for the next restart window and for nothing else, so there is never an extra restart; with `BiosSettingsEnforce` = 0 they are only reported. A failed write is logged and never stops the restart.
12. **AutoRollback (1.3).** With the policy `AutoRollback` = 1, when the health check finds a new problem on a device after an install, PatchVice puts the earlier driver back on that device (the one that was noted before the install), holds the update on this PC, writes a history line "Rolled back" and puts it in the status. A restart that the rollback needs is asked for like any other. Without a note of the earlier driver, or when the rollback fails, the hold of the health check stays and nothing else happens. Off by default.

## When does PatchVice restart a PC?

This is the whole list. PatchVice restarts a PC in these cases and no others. (Windows Update, other software and the user can still restart the PC; PatchVice does not control them. Manual installs on the Updates page never restart the PC.) Every case is shown first as a notice or a countdown, and the PC is restarted with `shutdown.exe /r` and a comment on the screen, never silently.

### Every case

| # | Case | Who decides | Countdown | Needs |
|---|---|---|---|---|
| 1 | **The user chose Restart now** in the card or the tray menu, and confirmed | The user | 60 seconds, with Cancel the restart | The user is the **only** one signed in. With two users, or one that Windows cannot name, the choice is refused |
| 2 | **The user chose Restart tonight** (22:00, `TonightTime`) | The user | 5 minutes, at that time | The user is the only one signed in. It waits in 15 minute steps during a call or a presentation, and it is dropped when the PC was off for more than an hour at that time, or when another user signs in first |
| 3 | **Nobody is signed in and it is the restart window** | The schedule | 60 seconds | Updates wait for a restart. Not in Report only or Off. Not when PatchVice already asked less than 12 hours ago |
| 4 | **The deadline passed** (`RestartEnforcement` = Deadline) | The deadline, 48 hours after the install (`RestartDeadlineHours`) | 15 minutes with someone signed in, 60 seconds with nobody signed in | All the safeguards below. Not in Report only, Off or Remind |
| 5 | **A vendor package that restarts by itself** (Lenovo reboot type 1 or 4, or a `.cmd` or `.bat` wrapper that runs `shutdown /r` or HP `-r`) | The package | The package's own | Nobody is signed in and it is the restart window (checked again right before it runs), or, for a wrapper, the only signed-in user chose Restart now. Never with `BlockVendorRestarts` off and a user signed in: that option does not allow it |

Cases 3 and 4 are for a PC that waits for a restart after PatchVice installed something that needs one. A PC with nothing waiting is never restarted by PatchVice.

With `RestartEnforcement` = Remind, cases 1, 2 and 3 still work (a choice of the user, and a PC that nobody uses), and case 4 never happens: the user gets an hourly notice and the status says Overdue. With Mode = Report only or Off nothing is installed and nothing is restarted.

### Every safeguard

**Before the deadline**

- **Mode.** Off and Report only never restart. A `SmartMode` that is set but cannot be read counts as Report only, not as On, so a typo (`Onn`) never turns Smart updates on.
- **Only a waiting restart.** There is a restart to do only when PatchVice installed something that needs one.
- **At most one restart in 12 hours** for the same waiting restart, so a PC whose boot time cannot be read is not restarted in a loop. At most one restart window a week by default (`RestartEveryDays`).
- **A call or a presentation holds every restart** of PatchVice that is not the user's own choice of Restart now (cases 2 and 4), and nothing installs then. With nobody signed in there is no call.
- **Riding along.** When Windows already needs a restart, restart updates are installed at once and finish with that restart. PatchVice does not add a restart of its own.

**After the deadline, with someone signed in (case 4)**

A forced restart starts only when all of these are true. The Restart card and the status say which one holds it (`ForceHeldBecause`).

1. **Outside active hours.** The hours come from Group Policy, then the MDM policy, then the user's own Windows Update setting, else 8:00 to 17:00. Turn it off with `ForceOutsideActiveHoursOnly` = 0. When the deadline passed more than `ForceAnyTimeAfterHours` ago (72), active hours no longer hold it.
2. **The user was told.** At least `MinNoticesBeforeForce` (2) restart notices were seen, the first at least `MinNoticeHoursBeforeForce` (24) hours ago. A notice counts when it was on screen for 5 seconds with the session unlocked and the PC touched in the last 5 minutes. Notices count for each waiting restart, so a new one starts again at 0. Every signed-in user must have been told. Without a running notice program for a signed-in user, the restart waits.
3. **Not while the user is working.** No typing or mouse use in the last `ActiveInputMinutes` (2). A locked session does not count as working. When PatchVice cannot tell (the notice program does not answer), it counts as working: **unknown or idle time holds the restart**.
4. **No call or presentation** (microphone or camera in use, presenting, a full-screen app). The grace is `DeadlineGraceHours`, 72 hours by default, so a call is never cut off unless an administrator lowers it.
5. **Not postponed.** The countdown has **Postpone 1 hour**, once for each waiting restart. The postpone is kept in `postpone.json`. A file that cannot be read counts as used, so a damaged file never gives a second postpone.
6. **The status is fresh.** PatchVice writes the countdown to `status.json` and reads it back. When the file is older than 10 minutes or does not show the countdown, the notice program cannot show it, and the restart waits for the next run.

Then the user has the **15 minute countdown**, with Restart now, Postpone 1 hour and the tray menu. A countdown with less than 5 minutes left cannot be closed.

**With nobody signed in**, there is nobody to surprise, so a restart in the window or after the deadline takes 60 seconds. A locked console, fast user switching, a disconnected remote session and a user whose account Windows cannot resolve (for example an administrator with an Entra ID account) all count as **signed in**. An error while asking Windows counts as signed in too.

**Shared PCs.** With another user signed in, Restart now and Restart tonight are not honoured (see cases 1 and 2), the card and the tray say why, and the notice program does not call shutdown.exe either.

**When the policy changes.** When the mode changes to Off or Report only, or the rule to Remind, while a PatchVice countdown runs, the next agent run (within 2 hours) stops it with `shutdown /a`, clears it from the status and logs it. A restart that the user asked for is left alone.

### Vendor installers

- **The real protection is that the switches are taken out** (`BlockVendorRestarts`, default on): HP `-r` and `/r`, also inside a flag group of HpFirmwareUpdRec and HPBIOSUPDREC (`-sr`, `-rb`, `-sbr` lose only the `r`), Dell `/r` also glued as `/s/r`, `/reboot`, `-reboot`, `--reboot`, `/forcereboot`, `/forcerestart`, `msiexec` gets `/norestart` and `REBOOT=ReallySuppress`, Inno Setup gets `/NORESTART`.
- **Script wrappers are read before they run.** A `.cmd` or `.bat` with `shutdown` and `/r` or `/g`, or a restart switch on a HpFirmwareUpdRec or HPBIOSUPDREC line, is refused with "This package's script may restart the PC; install it in the restart window." It runs in the restart window with nobody signed in, or after the only signed-in user's Restart now.
- **Packages that restart by themselves** (Lenovo reboot type 1 and 4) run only when nobody is signed in, also right before they run. `BlockVendorRestarts` = 0 does not change this: it only stops the switch removal, the script check and the watch.
- **The restart watch is an extra layer.** While an installer runs, and for 10 seconds after, a restart that Windows reports, that was not there before and that nobody asked for is stopped with `shutdown /a`, written to History and counted in the status. A restart that PatchVice or the user asked for is left alone. Removing the switches is the real protection; the watch is for what slips through.

## Approve first (1.5)

With the policy `RequireApproval` = 1, an update installs on the rings in `ApprovalRings` (`Early,Broad` by default) only after it was approved in the list that `ApprovalFeed` names. Pilot is not gated unless you list it. Holds win, and an approval never makes anything install that would not install without approve first. If the list cannot be read, the last copy is used for `ApprovalFeedMaxAgeDays` (14); after that nothing that needs approval installs. Any `RequireApproval` value other than `0`, `false`, `no` or `off` means required, and an age outside 1 to 365 days is read as the nearest limit. An update that Smart updates never installs anyway (a kind left out, BIOS off, optional) keeps its own reason and asks for no approval. Manual installs are not gated. Report only shows what would wait. See [Approve first](CENTRAL.md#approve-first).

## While Windows is being set up (1.6.2)

Smart updates install nothing and restart nothing during the first setup of Windows, the Enrollment Status Page (device and account phase) and a Configuration Manager task sequence, and for 10 minutes after it. See [The MSI during Autopilot](GUIDE.md#the-msi-during-autopilot).

## Pause all updates (1.6)

An administrator can pause all rings or some from the Central page or with `/central /pause`. The pause is a field of the hold list, so it reaches only PCs with the policy `HoldFeed` and PatchVice 1.6 or later. It can have a reason and an end.

- The agent reads the list at the start of a run and again right before its first install. A run that works through a list looks again before each install, once its last look is two minutes old (ten minutes after a failed read). An installer that runs is not interrupted. Before PatchVice restarts the PC by itself, it looks again when its last look is old.
- While paused, nothing installs. PatchVice starts no restart and no countdown, and stops one it started. The PC still scans, plans and reports, and the person can still restart it.
- Waiting updates say "Paused by your administrator" with the reason. A pause wins over approvals and over "security fixes skip the wait".
- After the pause, or when it is over, a restart deadline that passed is set again with its full time (`RestartDeadlineHours`).
- While the list cannot be read, the last copy counts, also its pause. A pause with an end stops at that time.
- Manual installs are not blocked. A rollback of a driver that failed its health check still runs.

See [Pause all updates](CENTRAL.md#pause-all-updates).

## Central settings (1.5)

With the policy `SettingsFeed`, a PC can take its Smart updates settings from one file that the Central page writes, for all PCs or for groups. **They apply only when no Smart updates settings policy is set on the PC.** Any single such policy, even one set to Disabled, means that the file is ignored. Order: built-in values, local settings, central settings. Holds add up, so a central file never removes a local hold. A central ring uses that ring's own wait days, not the local ones. When the file cannot be read and there is no copy young enough (`SettingsFeedMaxAgeDays`, 30), also on a PC that has never read it, the PC only reports: nothing is installed and nothing restarts. See [Central settings](CENTRAL.md#central-settings) and [Which one should I use?](CENTRAL.md#which-one-should-i-use-policy-or-central-settings)

## Where the status of a PC can be read

| Where | What |
|---|---|
| The Smart updates page on the PC | What waits and why. **Open the reports folder** and **Export the plan** |
| `%ProgramData%\PatchVice\Smart\status.json` and `HKLM\SOFTWARE\PatchVice\Smart` | The status of the last run |
| `%ProgramData%\PatchVice\Smart\Reports\report-YYYY-MM-DD.json` (1.5) | The last report of each day, kept 30 days, readable by users of the PC |
| **Remote PC** page (1.5) | The same for another PC, over its administrative share, see [Remote PC](GUIDE.md#remote-pc) |
| **Central** page, Devices (1.5) | All PCs that have `StatusDrop`, see [The status report](CENTRAL.md#the-status-report) |
| **Fleet > Smart updates** | Through the Intune remediation, or from the central store |

The report holds no user name, serial number or IP address, except where your computer names contain them. See [The status report](CENTRAL.md#the-status-report).

## Parts

| Part | Runs as | What it does |
|---|---|---|
| `PatchVice.exe /agent` | SYSTEM, scheduled task `\PatchVice\Smart updates` (daily at a random time 10:00–15:00, at startup + 5 min, and every 2 hours) | One cycle: health check, scan, plan, install, ask for restart, write status |
| `PatchVice.exe /notify` | the signed-in user, scheduled task `\PatchVice\Smart updates notices` (at log on) | Tray icon, notices, countdown, user's choice; reports "busy" (call, presentation, full screen, idle time) |
| `PatchVice.exe /register` and `/unregister` | admin | Creates or removes both tasks; run by the MSI, an Intune platform script or the app |
| Smart updates page | the app | What waits and why, with dates; next restart window; health check; Run now |
| PatchVice Service (1.3) | LocalSystem, `PatchViceSvc.exe`, delayed automatic start | Takes the place of both scheduled tasks: runs `/agent` on the schedule (a random time 10:00 to 15:00, 5 minutes after start, every 2 hours, after a wake) and starts `/notify` in every signed-in session, again within a minute if it ends while `LockTray` is on |
| Fleet → Smart updates | the app, Graph | The status of every PC from an Intune remediation that only reports |

From 1.2.6 the app window runs from a copy too (`%LocalAppData%\PatchVice\Run\PatchVice-app-<version>.exe`). Both `/agent` and `/notify` run from a copy of PatchVice.exe (`%ProgramData%\PatchVice\Smart\Run\PatchVice-agent-<version>.exe`, `%LocalAppData%\PatchVice\Run\PatchVice-notify-<version>.exe`), so an update can replace the installed file while they run. The copy is checked against the installed file's SHA-256 before it starts; if it cannot be made, PatchVice runs in place. The notifier follows an update by itself, and the MSI starts it for signed-in users (`/restartnotices`). See Updates while PatchVice runs in the CHANGELOG (1.2.1).

Nothing runs unless policy `SmartUpdates` is on (or the local setting on the Smart updates page, when no Smart updates policy is set). The MSI makes the tasks when installed with `SMARTUPDATES=1`.

The tray menu (Windows+B, then the menu key or Shift+F10, so it works with the keyboard alone) has: Open PatchVice, a status line, Restart now (with a "Yes, restart now" step), Cancel the restart (during a countdown), Restart tonight, Remind me later and Exit for this session. A choice that does not apply is hidden.

## Settings

- **Policy:** `HKLM\SOFTWARE\Policies\PatchVice\Smart`, from the ADMX category Smart updates (32 settings, 9 of them new in 1.2; the new settings of 1.5 are in the categories Approve first and Central store). When any Smart updates setting is set there, the policy is used and the page is read only (the values that only point to a list or a store, and the approve first values, do not count).
- **Local, without Intune:** `HKLM\SOFTWARE\PatchVice\SmartSettings`, written by the Smart updates page (administrator). It holds the same value names as the policy. A policy always wins.
- Defaults: ring Broad, weekly on Wednesday from 17:00, `RestartEveryDays` 7, deadline 48 h, grace 72 h, tonight 22:00, battery 50 %, metered 200 MB, idle 15 minutes, health check on, BIOS allowed. Restart safety (1.2): mode On, Deadline, forced restart outside active hours only, after 2 notices over 24 hours, not within 2 minutes of typing, vendor restarts blocked, other update tools warned about.

## Files

- Daily reports (1.5): `%ProgramData%\PatchVice\Smart\Reports\report-YYYY-MM-DD.json`, 30 days.
- Saved copies of the lists (1.5): `%ProgramData%\PatchVice\Smart\approvals.cache.json` and `settings.cache.json`, like `holdfeed.json`. They hold a hash of the address without its query, not the address, so a renewed key keeps the copy. A failed read never replaces a good copy. A read of a list is given up after 60 seconds, the status drop after 20.
- `settings.view.json` (1.5), in the same folder, is the second copy of the central settings. Users can read it, and the page and the tray show it. Only `settings.cache.json`, which SYSTEM and administrators can open, decides.
- State: `%ProgramData%\PatchVice\Smart\state.json` (SYSTEM and Administrators only). Fields: `FirstSeen` (when an update was first seen), `LastRun`, `LastRestartRequested`, `RestartPendingSince`, `RestartDeadline`, `BootAtInstall`, `LastCountdownAt`, `BaselineMissing`, `AwaitingCheck` (installed, not yet checked), `ProblemsBefore`, `LocalHolds`, `Health` (the last 20 findings), `Failures` and `LastFailure` (retry after 1, 2, 4 days, at most 3 tries).
- The one postpone of each pending restart: `%ProgramData%\PatchVice\Smart\postpone.json` (`pendingSince`, `until`), written by the agent only. A file that cannot be read counts as "already postponed", so a damaged file never gives a second postpone.
- Status for users and reports: `%ProgramData%\PatchVice\Smart\status.json` (read for users; it also carries `Mode`, `ForceHeldBecause`, `RestartPendingSince`, `BlockedVendorRestarts` and `OtherUsersSignedIn`) and `HKLM\SOFTWARE\PatchVice\Smart` values (for ConfigMgr hardware inventory and Intune remediation output).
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
- **PatchVice finds them for you** (read only, once per run, never an error when one cannot be read):

  | Found | What PatchVice looks at |
  |---|---|
  | Windows Update drivers | drivers are not excluded (`ExcludeWUDriversInQualityUpdate` is not 1 in policy or MDM), Windows Update is not turned off, and the PC does not get its updates only from a WSUS server |
  | Dell Command \| Update | installed, with a schedule or automatic installs in its settings (not when set to manual updates) |
  | HP Support Assistant | installed on an HP PC |
  | HP Image Assistant | a scheduled task (HPIA) |
  | Lenovo Commercial Vantage | automatic updates on in its policy, or installed on a Lenovo PC with no policy that turns them off |
  | Lenovo System Update | its scheduled tasks |
  | Lenovo Thin Installer | a scheduled task |

  Each finding says in plain words what it is and what to change. They show on the Smart updates page (Other update tools on this PC), as a line on Home, in the status (registry values `Conflicts` and `ConflictCount`, and `Conflicts` in `status.json`), in the PV1 line (`conflicts=`) and as a column and a chip on the Fleet tab. Policy `WarnUpdateSourceConflicts` = 0 turns all of this off. Only 0 does: no value, 1, or text keeps the check on.
- **PatchVice itself.** Do not run the remediation scripts of 1.0.0 (`/install`) on the same PCs, and do not approve drivers for the same devices in Driver approvals.

### Scripts for other update tools

**Packages > Remediation scripts > Other update tools** (1.5.1) saves two scripts for an Intune remediation. Run them as the system account, with the 64-bit PowerShell. They have not yet been run on Windows: try them on a lab PC of each make first.

`Detect-PatchViceOtherUpdateTools.ps1` changes nothing. It makes the same checks as the table above and writes one line. It exits 1 when it finds a tool, or when Windows Update installs drivers, and 0 when it finds neither or cannot check. A tool whose update tasks are all disabled does not count.

`Remediate-PatchViceOtherUpdateTools.ps1` only disables scheduled update tasks. It has one switch for each tool at the top, all `$false` as delivered, so it changes nothing until you set one to `$true`:

| Switch | Tool |
|---|---|
| `$TurnOffDellCommandUpdate` | Dell Command \| Update |
| `$TurnOffHpSupportAssistant` | HP Support Assistant |
| `$TurnOffHpImageAssistant` | HP Image Assistant |
| `$TurnOffLenovoVantage` | Lenovo Vantage |
| `$TurnOffLenovoSystemUpdate` | Lenovo System Update |
| `$TurnOffLenovoThinInstaller` | Lenovo Thin Installer |

It uninstalls nothing and sets no policy. It exits 1 when a task could not be disabled, else 0. To undo, enable the tasks that its output names (`Enable-ScheduledTask`). When it finds no update task for a tool you switched on, it says so: turn off automatic updates in the tool. Dell Command \| Update is judged by its own setting, so the detection can still report it after its tasks are disabled. Set it to manual updates.

For drivers from Windows Update neither script sets anything. Turn on **Do not include drivers with Windows Updates** in Intune (Settings catalog, Windows Update for Business) or Group Policy. Until then the detection reports the PC.

## Settings set by a policy

When a policy sets the Smart updates settings, the bar at the top of the page names the settings that are set and where the policies are (`HKLM\SOFTWARE\Policies\PatchVice\Smart`, or the `HKCU` path for a value set only for the user). **Copy the policy values** copies them, addresses without what follows the question mark.

## The PV1 line

The status remediation writes one line, `PV1|ring=...|sched=...|on=...|mode=...|...`. From 1.2 it has `mode=` (Off, ReportOnly or On) after `on=`, and `conflicts=` (the names of the other update tools found, comma separated) before `sum=`. A PC in Report only shows "(report only)" next to its ring in Fleet. A line from 1.1 has neither and still reads as before.

From 1.5 it has `apw=<n>` (updates that wait for approval), after `sbc=`, left out when approval is not required. Upload the status script again to get it.

From 1.3 it also has `cves=<n>` (the open advisories with a score of 7 or more, or known exploited, on the updates that are available) and `bios=<n>` (the BIOS settings that differ from the policy, only when the PC has a BIOS settings policy), both before `sum=`. A PC that does not know a value leaves the key out. A reader that does not know them ignores them, and the line stays under 2048 characters. Fleet shows `cves` on the Security tab and `bios` in the column BIOS settings.

From 1.4 it also has `sbc=` (the 2023 Secure Boot certificates: `upd`, `prog`, `bios`, `none`, `task`, `off`, `legacy`, `err` or `unk`) after `bios=`, and `hf=` and `hi=` (the updates that failed and the updates that were installed in the last 14 days, as `vendor:id` keys, newest first, at most 8 each), all before `sum=`. A PC of 1.4 always writes `hf=` and `hi=` (empty when none), an older PC writes neither, so Fleet tells them apart. Fleet shows `sbc` as a column and a count, and uses `hf` and `hi` for the Holds tab. The status script is version 1.4: upload it to the remediation again to get the new fields.

## Fleet holds (1.4)

An update that fails on the Pilot and Early PCs is held for everyone. Fleet counts per update the PCs that installed it and the PCs where it failed (`hf` and `hi` of the PV1 line) and holds it when it failed on at least `AutoHoldMinFailures` (2) PCs and `AutoHoldFailRatePercent` (10) percent of the PCs that tried it. Broad PCs are shown but do not count; PCs without a ring, PCs of an older version and PCs that have not reported for 14 days count for nothing. Hold, Release and Pin on the Holds tab are the administrator's own decisions.

The decision reaches the PCs as a hold feed: `PatchVice-holds.json` (schema 1, at most 64 KB and 1000 holds), made by **Save hold feed...** or by `PatchVice.exe /fleetholds /in <csv or folder> /out <file>`, on a share or an https address that the policy `HoldFeed` names. The agent reads it once per run, after the "Smart updates are off" check, and adds the holds to the holds of the policy for that run. The plan says "Held by fleet: failed on 3 of 12 Pilot PCs. It is not installed." A feed can only add holds and, from 1.6, a pause; it never makes anything install sooner. If it cannot be read, the last good copy (`%ProgramData%\PatchVice\Smart\holdfeed.json`, administrators only) is used, the status summary says so, and the run goes on. From 1.5 the holds of that copy stay until the feed can be read again, however old it is; `HoldFeedMaxAgeDays` (14) only changes what the log says. Automatic holds in a feed end 14 days after the feed was made, so a feed that is no longer refreshed lets them lapse.

## Secure Boot certificates (1.4)

Smart updates read the state of the 2023 Secure Boot certificates on every run (policy `SecureBootCertCheck`, on by default) and report it as `sbc=`. A BIOS that a PC needs for the certificates gets the reason "Security fix (Secure Boot certificates)" and, with `SecurityFixesSkipWait`, waits at most as long as the Early ring. With the policy `SecureBootCertUpdate` (off by default) the agent starts the Windows update of the certificates (`AvailableUpdates` 0x5944 and the task `Secure-Boot-Update`) right before the restart it makes, with BitLocker suspended for that restart. It does this only on a PC with status Not started, never when `AvailableUpdatesPolicy` is set (Intune or a group policy) or `HighConfidenceOptOut` is set, never in Report only mode, and never outside a restart.

## PatchVice Service (1.3)

The MSI installs `PatchViceSvc.exe` as the Windows service PatchVice Service. When Smart updates are on, the service decides when the agent runs and keeps the tray icon alive; there are no scheduled tasks on that PC, and `/register` removes any that are left. The service never holds `PatchVice.exe`, so updates replace it at any time. The agent that it starts is the same `PatchVice.exe /agent`, so every rule on this page is the same with or without the service. The policy `LockTray` takes Exit out of the tray menu, and `ServiceTray` = 0 stops the service from starting the tray. The portable exe has no service: use `/register`. See [Service and tray](GUIDE.md#service-and-tray).

## Contract

`src/SmartModel.cs`: settings, state, signals, the plan and the interfaces between the planner, the agent, the notifier and the pages.
