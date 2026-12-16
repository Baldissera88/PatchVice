# Changelog

All versions of PatchVice, newest first.

### At a glance

| Version | Highlights | Upgrade |
|---|---|---|
| **1.1.0** (latest) | Smart updates: drivers, firmware and BIOS installed in the background in rings, with one restart window instead of a restart every day, notices the user can answer, a health check after the restart, and a Fleet and Packages view for administrators | Run the MSI over 1.0.0 (same upgrade code). Smart updates stay off until you turn them on |
| 1.0.0 | First release. BIOS, driver, firmware, dock and vendor software updates for Dell, HP and Lenovo from the vendors' own catalogs, with verified downloads and a safe BIOS install. For administrators: a fleet view of BIOS versions, driver approvals for Windows Update for Business, a BIOS app for Intune, driver packs for Configuration Manager and remediation scripts | |

![PatchVice 1.1.0: Smart updates, with what waits and why, the restart window and the health check](docs/images/patchvice-smart.png)

## PatchVice 1.1.0

16 December 2026.

| | |
|---|---|
| Product code | `{A3767909-DD60-4E92-AD3F-D0E621EC4A68}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `SHA256SUMS.txt` |

PatchVice 1.1.0 adds **Smart updates**: the PC keeps its drivers, firmware, BIOS and vendor software current by itself, and does not restart every day. What needs no restart is installed when the user is not disturbed. What needs a restart is collected and installed in one restart window (daily, weekly or monthly, by default every Wednesday from 17:00), and the user is asked to restart at a time that suits them. It is off until you turn it on, and it needs no Intune.

![The notice that asks for a restart, with Restart now, Restart tonight and Remind me later](docs/images/patchvice-notice.png)

### Smart updates on the PC

- **Rings.** Pilot, Early and Broad. Each ring waits a number of days after the vendor's release date before it installs, separately for drivers, firmware, BIOS and software (Pilot 0, Early 3, 7, 14 and 3, Broad 7, 14, 30 and 7). Every wait can be set by policy. Critical updates can skip the wait.
- **Holds.** An administrator lists vendor ids or words in titles that never install. The health check adds a hold on the PC by itself.
- **Restart window.** Updates that need a restart are downloaded in advance and installed together, daily, weekly or monthly, for example every Wednesday at 17:00 or the second Wednesday of the month. At most one restart by PatchVice in a window.
- **Riding along.** When Windows already needs a restart, the updates that need one are installed at once and finish with that restart, so the PC is not restarted twice.
- **Deadlines with a countdown.** The user has 48 hours (set by policy) after the install. Before the deadline there is a 15-minute countdown with a last Restart now. A restart is never made during a call or a presentation.
- **Notices.** A small card in the user's session asks to restart: **Restart now**, **Restart tonight** or **Remind me later**. The same choices are in the tray menu, which works with the keyboard. When several people are signed in, any one's choice applies to the PC.
- **Don't disturb.** Nothing installs and no notice appears during a call (microphone or camera in use), a presentation or a full-screen app. Nothing installs on a battery below 50 percent, a BIOS or firmware never on battery, and nothing big downloads on a metered connection. Drivers that can blank the screen or drop a call (display, network, Bluetooth, audio, USB, docks) wait for a quiet moment: nobody signed in, a locked or idle session, or the restart window.
- **Health check after the restart.** PatchVice saves the devices that have a problem before the install and compares after the restart. A device that now has a problem and that an update touched is reported, and that update is held on the PC. An existing problem is not blamed on an unrelated install.
- **Its own scheduled tasks.** `PatchVice.exe /register` (or the MSI property `SMARTUPDATES=1`, or the button on the page) makes the SYSTEM task for the agent and the task that starts the notices at log on. `/unregister` and uninstalling remove them.
- **Local settings without Intune.** The **Smart updates** page turns it on and sets the ring, schedule and deadline, and stores them under `HKLM\SOFTWARE\PatchVice\SmartSettings`. A policy always wins over them.
- **What waits, and why.** The page lists every update that is not installed, with the reason in plain words and the date it can go, the next restart window, what was installed in the last 7 days and what the health check found.
- **Release holds.** A hold from the health check can be released on the PC with `PatchVice.exe /smartreset holds`, or with **Release holds on this PC** on the Smart updates page, which names the held updates first.
- **Status.** Written to `HKLM\SOFTWARE\PatchVice\Smart` (for Intune remediation output and ConfigMgr hardware inventory) and to `status.json`. The health count in the status covers only findings of the last 7 days whose update is still held, so the status recovers when the hold is released or ages out.

### Smart updates for administrators

- **Fleet > Smart updates.** The status of every PC, read from an Intune remediation that only reports: ring, schedule, waiting, installed, held, restart pending and deadline, health problems and the last run. Counts of PCs reporting, with a restart pending or overdue, with health problems, with errors and not reporting for 3 days.
- **Packages > Smart updates.** Everything for a rollout in one folder: platform scripts that register and unregister the tasks, the status remediation scripts, a `.reg` file for each ring and a CSV with all values, the ADMX and ADML files, and the ConfigMgr hardware inventory MOF files, with a short README of the steps.
- **Policies.** A new category, **Smart updates**, in `PatchVice.admx` with 23 settings: `SmartUpdates`, `Ring`, `WaitDriverDays`, `WaitFirmwareDays`, `WaitBiosDays`, `WaitSoftwareDays`, `CriticalSkipsWait`, `Hold`, `Kinds`, `IncludeOptional`, `RestartSchedule`, `MonthlyWeek`, `RestartDay`, `RestartWindowStart`, `RestartEveryDays`, `RestartDeadlineHours`, `DeadlineGraceHours`, `TonightTime`, `MinBatteryPercent`, `MeteredMaxMB`, `IdleMinutes`, `HealthCheck` and `AllowBios`. They are under `HKLM\SOFTWARE\Policies\PatchVice\Smart`.
- **Guide.** [docs/SMART-UPDATES.md](docs/SMART-UPDATES.md) is the reference: the rules, rolling out with Intune or Configuration Manager, and how to avoid two update sources.

### Command line and installer

- **New switches.** `/agent` runs one cycle (exit 0 done, 3010 a restart is pending, 2 failed), `/register` and `/unregister` make and remove the scheduled tasks, `/smartstatus` shows the last status, `/notify` starts the tray and notices in a user's session, and `/smartreset holds` clears the holds on the PC (administrator).
- **MSI.** The property `SMARTUPDATES=1` makes the scheduled tasks when PatchVice is installed. An upgrade keeps them, and uninstalling removes them. Without the property the MSI does what it did in 1.0.0.
- **Unchanged.** `/scan`, `/detect` and `/install`, the twelve policies of 1.0.0 and the upgrade code. Manual installs on the Updates page still never restart the PC by themselves.

## PatchVice 1.0.0

16 December 2026.

| | |
|---|---|
| Product code | `{5AAC21CF-1753-42AD-8C70-A3ADFF6D1830}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` |
| Files | `PatchVice.msi`, `PatchVice.exe`, `SHA256SUMS.txt` |

PatchVice 1.0.0 is the first release. It finds and installs BIOS, driver, firmware, dock and vendor software updates for Dell, HP and Lenovo PCs, from the catalogs the vendors publish, in one app and with the same answer on every make. It needs no Dell Command Update, HP Image Assistant or Lenovo System Update. For administrators it adds a view of BIOS versions across the fleet, driver approvals, and packages for Intune and Configuration Manager.

### This PC

- **Scan.** PatchVice reads the model, BIOS, Windows, drivers, installed software, power and BitLocker state of this PC, and compares them with the vendor's catalog for the model. **Home** shows the result at a glance, with what is critical and what needs a restart.
- **Updates with a reason.** Every update says in plain words why it is offered or not: newer than what is installed, already up to date, or not for this PC. One that PatchVice cannot judge is shown as **Unknown** and is never ticked. Updates are grouped as BIOS, Drivers, Firmware, Software and Docks, with the version change, date, size, severity and whether a restart is needed.
- **Safe install.** Every download is checked against the SHA-256 in the catalog (or the MD5 of a signed catalog) before it runs, and checked again right before it starts. A file that does not match is deleted and not run. Updates install one after the other, the BIOS last. A restart that is already waiting stops the run. PatchVice never restarts the PC by itself.
- **BIOS updates.** A BIOS update needs AC power and at least 30 percent battery, and a clear confirmation. BitLocker is suspended for the restart and turns on again by itself. A BIOS password is typed or read from a file for that one update and is never saved or logged.
- **Exit codes are understood.** The installer exit codes of Dell, HP and Lenovo are turned into plain words: installed, restart needed, not needed, not for this PC, password needed, failed.
- **Drivers.** The drivers installed on this PC, with class, provider, version, date, INF and hardware id, and which ones the vendor has a newer version of. Hardware ids are matched on the vendor's own rules, so an inbox Microsoft driver is never taken for an old vendor driver.
- **Software.** The vendor's software and utilities for this PC with their versions, and the apps installed on it.
- **History.** What PatchVice installed on this PC, when and how it ended, with the log of each install.
- **Reports.** **Copy for ticket**, an HTML report and CSV files for updates, drivers, software and history. Logs open in LogVice.

### For administrators

- **Fleet.** Windows devices of Intune by vendor and model, with the BIOS version each reports against the newest BIOS in the vendor's catalog: how many are behind, up to date, or not checked. Export models and devices to CSV. It only reads.
- **Driver approvals.** Windows Update for Business driver and firmware profiles: see the drivers Microsoft offers, approve, decline or pause them, and start an approval on a day you choose.
- **BIOS app for Intune.** Choose a model and a BIOS, and PatchVice downloads the file, checks it against the vendor's checksum, builds the package with its install, uninstall, detection and model requirement scripts, makes the `.intunewin` file and can publish it to Intune.
- **Driver pack for OS deployment.** Download a vendor driver pack for a model and Windows version, extract it and get an import script for Configuration Manager and an install script for Intune or a task sequence.
- **Remediation scripts.** Detection and remediation scripts for Intune proactive remediations, and a discovery script for a Configuration Manager configuration item, built around `PatchVice.exe /detect` and `/install`.

### Command line and policies

- **Command line.** `/scan`, `/detect` and `/install` with `/kind`, `/severity`, `/noreboot`, `/dryrun`, `/refresh`, `/biospassword-file`, `/log` and `/json`, and exit codes for Intune and Configuration Manager. A BIOS update on the command line must be asked for with `/kind bios`.
- **Twelve policies** in an administrative template (`policy/PatchVice.admx`): `ReadOnly`, `DisableBiosUpdates`, `AllowedKinds`, `RequireAcPower`, the three catalog mirrors `DellCatalogUrl`, `HpCatalogUrl` and `LenovoCatalogUrl`, `DisableGraphSignIn`, `GraphClientId`, `GraphTenant`, `DisableUpdateCheck` and `DisableUsageData`.
- **Mirrors.** Each vendor catalog can be read from an internal https mirror, for PCs behind a firewall.
- **Read only mode.** One policy hides every install and publish button and makes `/install` do nothing.

### The app

- **A Vice-family app.** One portable exe and an MSI, the same sidebar, command palette (Ctrl+K), themes, Help and Settings as LogVice, TrackVice and PxeVice.
- **No dependencies.** .NET Framework 4.5 or later, which Windows 10 and 11 have.
- **Try it without a PC of that make.** `PatchVice.exe --demo dell`, `hp` or `lenovo` opens a made-up PC with typical updates. Nothing is read from the PC or installed.
- **Updates you can verify.** PatchVice asks GitHub for the latest release. **Install** checks the download against the release checksums.
- **Anonymous usage data**, off until you turn it on, and never a name, a path or a log line. See [docs/PRIVACY.md](docs/PRIVACY.md).
- **License.** PatchVice is released under the Vice Tools License.

## Install and upgrade

PatchVice needs Windows 10, Windows 11 or Windows Server 2016 or later. It runs on the .NET Framework 4.5 or later that comes with Windows.

| Package | How to install |
|---|---|
| PatchVice.msi | Run the 1.1.0 MSI. It installs per machine and needs no restart. Later versions upgrade it in place |
| PatchVice.exe (portable) | Copy PatchVice.exe to a folder and run it. Installing updates needs administrator rights |

| MSI setting | Value |
|---|---|
| Install command | `msiexec /i PatchVice.msi /qn` |
| Uninstall command | `msiexec /x {A3767909-DD60-4E92-AD3F-D0E621EC4A68} /qn` |
| Product code (1.1.0) | `{A3767909-DD60-4E92-AD3F-D0E621EC4A68}` |
| Product code (1.0.0) | `{5AAC21CF-1753-42AD-8C70-A3ADFF6D1830}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (the same for every version) |

In Intune or Configuration Manager, add 1.1.0 as a new app that detects the product code. Later versions have a new product code: add them as a new app that supersedes the earlier one.
