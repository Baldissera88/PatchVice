# Changelog

All versions of PatchVice, newest first.

### At a glance

| Version | Highlights | Upgrade |
|---|---|---|
| **1.6.3** (latest) | **Turn on** starts Smart updates in Report only, three presets, **Export settings...**, a Beta label on the parts that are not yet proven on enough real systems, and new documentation sorted by task. No new policy | |
| 1.6.2 | Smart updates wait while Windows is being set up (Autopilot, Enrollment Status Page, task sequence), and `/provision` is gentler on the network and on the setup | |
| 1.6.1 | The tray icon tells about a pause, the next window and what Report only found | |
| 1.6.0 | Pause all updates from the **Central** page, a **Rollout** view of how each update goes out, a report for a customer, alerts to Teams or e-mail, and a guide that sets up the central store. No new policy | |
| 1.5.1 | Clearer pages: why an update cannot be ticked, which settings a policy sets, what each date in **What waits and why** means, **Starting** and **Updating** instead of a warning, how long an update of PatchVice took, and two Intune scripts for other update tools | |
| 1.5.0 | A central store (file share or Azure storage) with roles that the store enforces, a Central page, approve first, central settings, a status report from every PC, Remote PC with Check now, ring settings as Intune policy, and 11 new policies | |
| 1.4.7 | **Starts at** takes a time you type (12:15), not only half hours from the list | |
| 1.4.6 | Updates PatchVice cannot check now say "Can't check" with "Install manually if you need it." first, instead of "Not sure" | |
| 1.4.5 | SSD firmware packages that do not name a drive: PatchVice now reads the package readme to tell "Not for this PC" from "Not sure" | |
| 1.4.4 | The columns of the lists (Drivers and the others) no longer start squeezed to a few pixels | |
| 1.4.3 | The restart banner no longer counts leftover file deletions (print spooler), the tray notifier shows as running when its file cannot be read, and the tray repairs the access of its own file | |
| 1.4.2 | Home shows the version as a small chip by the title and a slim bar only when an update is ready (What's new, Update), and the restart banner says what asks for the restart | |
| 1.4.1 | SSD firmware is checked against the drives of the PC for Dell and HP too, as for Lenovo: a package for another drive is "Not for this PC" and a matching one is compared by firmware | |
| 1.4.0 | Secure Boot 2023 certificates (state, next step, optional start with the restart), fleet auto-hold with a hold feed, Compare with Dell Command Update, HP Image Assistant and Lenovo Thin Installer and Switch to PatchVice, fewer "Not sure" results for Lenovo (detection programs, SSD firmware), and versioned policy templates for Group Policy and Intune | |
| 1.3.0 | Security advisories on updates (CVE, score, known exploited) and a skip-wait for serious fixes, BIOS settings read and applied at the restart, driver rollback (also automatic), provisioning mode for Autopilot and task sequences, PatchVice Service with a tray that stays on, Fleet Security tab and BIOS settings column, and fixes for ASUS and other unsupported makers | |
| 1.2.9 | A restart that is already waiting no longer stops drivers and software: they install and finish with that restart. BIOS and firmware still wait for the restart | |
| 1.2.8 | Lenovo hardware ids without the bus (as `VEN_8086&DEV_51CA&SUBSYS_231417AA`) are found inside the full id, as Lenovo System Update does: the Intel AX211 Bluetooth driver is offered again | |
| 1.2.7 | The Smart updates page shows your tray icon as running when PatchVice is opened without administrator rights | |
| 1.2.6 | Updates never wait for you to close PatchVice: the app window runs from a copy too (found on a PC with `DisableAutomaticApplicationShutdown`, where Windows Installer could not close an open window), a window that stays open after an update says so and offers **Restart PatchVice**, `/version`, and the versions of the agent and the notifier in `/smartstatus` | |
| 1.2.5 | Fixes from a test on a ThinkPad: the Smart updates agent no longer keeps `PatchVice.exe` locked during a long install, "another user is signed in" is no longer wrong for the one signed-in user, duplicate and absent-dock Lenovo entries are gone | |
| 1.2.4 | An install that needs a restart is now reported as one: exit code 3010 always means restart, and after each driver, firmware or dock install PatchVice checks what Windows uses. Installs that wait for a restart are remembered, so the next scan, Smart updates and `/install` do not install them again | |
| 1.2.3 | Fixes "Illegal characters in path" on every install and dry run on Windows | |
| 1.2.2 | Installs over a 1.2.1 test build ("Another version of this product is already installed" before). A rebuild of the same version now upgrades in place too | |
| 1.2.1 | PatchVice never installs an older or the same version: checked when it scans and again right before each install, for Dell, HP and Lenovo and every kind. Lenovo checks now follow Lenovo's own rules (driver date and version, Windows build, firmware revision), a package for hardware the PC doesn't have is not for this PC, duplicate packages are merged, and titles are shorter | |
| 1.2.0 | No unintended restarts. Smart updates get a Mode (Off, Report only, On) and a restart rule (Remind or Deadline). A forced restart happens only outside active hours, after proof that the user was told (2 notices, 24 hours), never while the user is typing, never during a call or a presentation (grace 72 hours), can be postponed once by 1 hour, and only when the status is fresh. With nobody signed in the restart takes 60 seconds, an unknown user or idle time holds it, and with another user signed in no one can choose Restart now. A countdown is stopped when the policy turns off. Vendor self-restarts are blocked: HP -r and its variants, Dell /r, Lenovo reboot type 1 and 4 only when nobody is signed in, msiexec /norestart REBOOT=ReallySuppress, Inno /NORESTART, script wrappers read before they run, and a restart watch. PatchVice also finds other update tools on the PC (Windows Update drivers, Dell Command Update, HP Support Assistant, HP Image Assistant, Lenovo Vantage, System Update, Thin Installer) and shows them on the PC, on Home, in the status, in the PV1 line (`conflicts=`) and in a Fleet column. The PV1 line also carries `mode=` | |
| 1.1.0 | Smart updates: drivers, firmware and BIOS installed in the background in rings, with one restart window instead of a restart every day, notices the user can answer, a health check after the restart, and a Fleet and Packages view for administrators | |
| 1.0.0 | First release. BIOS, driver, firmware, dock and vendor software updates for Dell, HP and Lenovo from the vendors' own catalogs, with verified downloads and a safe BIOS install. For administrators: a fleet view of BIOS versions, driver approvals for Windows Update for Business, a BIOS app for Intune, driver packs for Configuration Manager and remediation scripts | |

![PatchVice 1.1.0: Smart updates, with what waits and why, the restart window and the health check](docs/images/patchvice-smart.png)

## PatchVice 1.6.3

27 December 2026.

| | |
|---|---|
| Product code | `{EC6E034E-4E85-4EC7-81FC-6E5685A841A2}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `PatchViceSvc.exe`, `PatchVice-ADMX-1.6.3.zip`, `SHA256SUMS.txt` |

An easier and safer start with Smart updates. No policy changed: the templates of 1.5.0 and later still fit.

### Added

- **Presets.** The first row of the settings on the Smart updates page has **Careful**, **Balanced** and **Fast**. A preset sets the ring, the restart window, the deadline, and whether critical and BIOS updates install. It never changes the mode, the holds or the kinds. Balanced is what a new PC has. When your settings match none, the row says **Custom**.
- **Export settings.** **Export settings...** on the Smart updates page saves the settings of the PC as a registry file with the policy values, or as a central settings file. Also `/exportsettings <file.reg|file.json>`, with `/force` to overwrite. The file never holds addresses of lists or stores, keys, or names of PCs or people.
- **A Beta label.** Central, Remote PC, Fleet and Packages have a chip **Beta** after the title: complete and tested automatically, but not yet proven on enough real systems. Try them on lab PCs first. The README has the list of what is Stable and what is Beta.

### Changed

- **Turn on starts in Report only.** **Turn on** on the Smart updates page makes a plan first and installs nothing. Look at **What waits and why**, then press **Switch to On**. A PC where Smart updates already run keeps its mode. Policies, central settings, the registry values and the MSI property `SMARTUPDATES=1` mean the same as before.
- **The documentation is sorted by task.** The README is short. New pages are Get started, Deploy, Reference and Help. The guide of the pages, Smart updates and Central are rewritten.

## PatchVice 1.6.2

25 December 2026.

| | |
|---|---|
| Product code | `{67CC43C7-E7CE-49C4-A87A-F4EA29539DD8}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `PatchViceSvc.exe`, `PatchVice-ADMX-1.6.2.zip`, `SHA256SUMS.txt` |

No policy changed: the templates of 1.5.0 and later still fit. This version has not yet been run through a real Autopilot setup: see part 15 of [docs/TESTING.md](docs/TESTING.md).

### Fixed

- **Smart updates during Windows setup.** With the MSI and a policy **On** on a new PC, the agent could install updates next to the apps of the Enrollment Status Page, and restart the PC in the middle of the setup. It now waits until the first setup of Windows, both phases of the page, and a Configuration Manager task sequence are done, and 10 minutes more. An old "not done" in the registry holds it for 8 hours at most.
- **A BIOS or firmware update that never ran stopped the setup.** `/provision` ended with exit code 1 when a download failed or a file did not match, and the Enrollment Status Page could stop. Such an update is now skipped, and Smart updates try it later. An installer that ran and failed still gives 1.

### Changed

- **Network drivers in `/provision`** come after the other drivers and docks, and PatchVice waits up to 3 minutes for the network to come back before it goes on.

## PatchVice 1.6.1

25 December 2026.

| | |
|---|---|
| Product code | `{EB9D132E-67E9-411F-88EB-2A080D175EAC}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `PatchViceSvc.exe`, `PatchVice-ADMX-1.6.1.zip`, `SHA256SUMS.txt` |

No policy changed: the templates of 1.6.0 and 1.5.0 still fit. The central parts of 1.5 and 1.6 still wait for a round on real systems.

### Changed

- **The text on the tray icon.** Rest the mouse on the icon, or open its menu, to see:
  - how many updates wait and when the next window is, for example "3 updates wait, next window tomorrow 17:00"
  - how many updates **Report only** found
  - that the last run had a problem, instead of "Nothing to do"

### Fixed

- **A pause was not told.** A PC that an administrator had paused still said "Smart updates are on". The icon now says "Paused by your administrator", with the end when there is one.

## PatchVice 1.6.0

23 December 2026.

| | |
|---|---|
| Product code | `{FCC342AF-C9B4-47C1-8969-B4FA37B27381}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `PatchViceSvc.exe`, `PatchVice-ADMX-1.6.0.zip`, `SHA256SUMS.txt` |

Stop all updates at once, see how each update goes out, and be told when something is wrong. The guide is [docs/CENTRAL.md](docs/CENTRAL.md).

**Not yet checked on real systems.** Version 1.6.0 was built and tested against stand-ins. Everything listed for 1.5.0 still waits for a round on real systems, and so do alerts to a real Teams channel and mail server, the script of the alert task, and the pause on real PCs. Do a test round on lab PCs and a test tenant before you use these parts in production. The checklist is in [docs/TESTING.md](docs/TESTING.md).

**Update all administrator PCs to 1.6 before you use the pause.** An administrator with PatchVice 1.5 who saves the holds removes the pause.

No policy is new in this version: the templates of 1.5.0 still fit, and the Intune template can stay as it is. Only the help text of **Hold feed of the fleet** (`HoldFeed`) now also describes the pause.

### Added

- **Pause all updates.** A button on the **Central** page (admins and operators) pauses all rings or some, with a reason and an optional end. A PC that is paused installs nothing with Smart updates and is not restarted by PatchVice. It reaches only PCs with the policy `HoldFeed` and PatchVice 1.6 or later, and the page says how many confirmed it. A PC that works through a list stops after the installer that runs, once its last look at the list is two minutes old. Manual installs are not blocked. Also `/central /pause` and `/central /resume`. See [Pause](docs/CENTRAL.md#pause-all-updates).
- **Rollout.** A tab on **Central** with one row for each update: installed of the PCs that have or need it in each ring, failures, what waits and why, and a state such as Stuck or Done, with the PCs of the chosen update and a CSV export.
- **Customer report.** **Customer report...** on the Rollout tab, or `/central /report`, writes one HTML file for a period: what was installed, what failed, the advisories of the installed updates, what waits and how complete the data is.
- **Alerts.** A tab on **Central** sets up messages to a Teams channel or by e-mail: failed updates, new holds, a pause, silent PCs and approvals that wait. PatchVice has no server: a scheduled task on one administrator PC or server runs `/central /alerts`. PatchVice makes the script for the task and never runs it.
- **A guide for the set-up.** **Set up a central store...** takes you through it in six steps, checks the store and looks for the first report.

### Changed

- The status report now covers installs and failures of the last 45 days (14 before), says when it left entries out, lists the advisory numbers (CVE) of installs by Smart updates, and says whether the PC has the policy `HoldFeed` and is paused.
- Saving holds, on **Central** or in **Fleet**, and `/fleetholds` keep the pause of the file.
- The set-up scripts that PatchVice writes from the command line are saved as UTF-8 with a byte order mark.

## PatchVice 1.5.1

23 December 2026.

| | |
|---|---|
| Product code | `{4309C6FD-8000-435C-B73D-C502B1807BEE}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `PatchViceSvc.exe`, `PatchVice-ADMX-1.5.1.zip`, `SHA256SUMS.txt` |

Clearer pages, a note on how long an update took, and a script pair for other update tools. The central parts of 1.5.0 still wait for a round on real systems.

No policy changed in this version: the templates of 1.5.0 still fit, and the Intune template can stay as it is.

### Added

- **How long an update took.** After you update PatchVice from inside the app, **Activity** says how long it took and which steps were slowest ("The update took 62 seconds. Longest steps: ..."). `PatchVice.exe /updatetiming [<log file>]` shows the table for the newest update log. This measures the update; it does not make it faster.
- **Scripts for other update tools.** **Packages**, **Remediation scripts** has a card **Other update tools** with **Save these two scripts to a folder...**: `Detect-PatchViceOtherUpdateTools.ps1` and `Remediate-PatchViceOtherUpdateTools.ps1` for Intune remediations. The detection reports the tools that also update drivers or BIOS. The remediation only disables their scheduled update tasks, each tool behind a switch at the top of the script, and changes nothing as delivered. It uninstalls nothing, and sets nothing for drivers from Windows Update: it names the setting to use. **The two scripts have not yet been run on Windows.** Try them on lab PCs first.
- **Open the vendor's page** in the details of an update that PatchVice cannot check, when the vendor gives a page for it.

### Changed

- **A box you cannot tick says why.** On the Updates page an update that PatchVice cannot check has a grey box and a tooltip: "PatchVice cannot tell what is installed, so it does not install this for you."
- **SSD firmware for a drive from a shop.** When the PC maker's package names no drive and your drive is from another maker, the reason says: "This is the PC maker's package, and the drive in this PC is a <drive>. Use the drive maker's own tool for its firmware." A drive that reports a model code of the kind PC makers buy keeps the earlier reason.
- **Which settings a policy sets.** When the Smart updates settings are read only, the bar names the settings that a policy sets and where the policies are. **Copy the policy values** copies them, addresses without what follows the question mark.
- **Dates in What waits and why** say what they are ("next window Wed 30 Dec 17:00", "waits until Fri 25 Dec", "tries again Thu 24 Dec"), and each update says when it was released ("Released 2 Dec."). The status file keeps the release date for this.
- **Starting and Updating.** Under **PatchVice on this PC**, a tray notifier that is not seen yet says **Starting** in the first two minutes after PatchVice Service, the PC or your session starts. For ten minutes after an update, a part that still runs the earlier version says **Updating** and is not a warning.
- On **Central**, Devices, the column **From** of the chosen PC is now **When**.

### Fixed

- **List widths.** A list that was filled while it was hidden now fits its width when it is shown.

## PatchVice 1.5.0

23 December 2026.

| | |
|---|---|
| Product code | `{B6CE69AC-F701-41DC-8C30-FA7C1F8D805A}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `PatchViceSvc.exe`, `PatchVice-ADMX-1.5.0.zip`, `SHA256SUMS.txt` |

PatchVice can now be managed from one place. The guide for this is [docs/CENTRAL.md](docs/CENTRAL.md). Everything here is off until you set it up.

**Not yet checked on real systems.** Version 1.5.0 was built and tested against stand-ins, not against real services. It has not been run against a real Azure storage account and Entra sign-in, a real Intune tenant (publishing and assigning the ring profiles), a real file share or administrative share, **Check now** with a real PatchVice Service on another PC, or the set-up scripts. Do a test round on lab PCs and a test tenant before you use these parts in production. The checklist is in [docs/TESTING.md](docs/TESTING.md).

### Added

- **Central store.** A file share in your network, or an Azure storage account (public Azure cloud), holds the reports of the PCs, the approval list, the holds and the settings. PatchVice has no server of its own. PatchVice makes the set-up script for you (**Central**, **Setup**, or `/central /setup`) and never runs it.
- **Roles that the store enforces.** Three groups, **PatchVice Admins**, **PatchVice Operators** and **PatchVice Readers**: Entra groups for Azure storage, Active Directory groups for a file share. The page offers only what your role allows, and the store refuses the rest.
- **Central page** with the tabs Devices, Approvals, Holds, Settings and Setup, and `/central /status`.
- **Approve first.** With the policy `RequireApproval`, Smart updates installs an update on the Early and Broad rings only after a person approved it. Holds still win. When the list cannot be read and there is no copy young enough, nothing that needs approval is installed. Manual installs are not affected. `/approvals` reads and changes the list from the command line.
- **Central settings.** Set Smart updates for all PCs or for groups, without Group Policy or Intune. They apply only on a PC that has no Smart updates settings policy. Holds add up with the local holds. A PC that cannot read them and has no copy young enough only reports: nothing is installed and nothing restarts.
- **Status report.** With the policy `StatusDrop`, each PC writes a report at the end of every run: what waits and why, and what was installed or failed. It holds no user name, serial number or IP address, except where your computer names contain them. The PC also keeps one report a day for 30 days.
- **Remote PC page.** See what waits on another PC and why, its history and log, export them, and ask PatchVice Service there to **Check now**.
- **Ring settings as Intune policy.** **Packages**, **Smart updates rollout** can make one configuration profile per ring in Intune, after a preview, and assign it to a group.
- **Fleet, Smart updates** can take its data from the central store (**Source**).
- **Export CSV** on the Updates page. **Open the reports folder** and **Export the plan** on the Smart updates page.

### Changed

- The PV1 line has `apw=` (updates that wait for approval), left out when approval is not required. Upload the status script to Intune again to get it.
- With `SettingsFeed` set and no Smart updates settings policy, PatchVice Service runs the agent daily even when Smart updates is off, so that a central "On" can arrive.
- The holds of a saved copy of the hold feed stay until the feed can be read again. `HoldFeedMaxAgeDays` no longer drops them; it only changes what the log says.
- The saved copy of the hold feed no longer holds the address of the feed, only a hash of it, because the address can contain a key.

### Policies

Eleven new policies, 89 in all. **The templates of 1.4.0 do not cover this version.** Use `PatchVice-ADMX-1.5.0.zip`: for Group Policy replace the files in the Central Store, for Intune import `PatchVice-1.5.admx` next to the old one (see the README in the zip). No existing policy changed its name, key or value.

- Approve first: `RequireApproval`, `ApprovalFeed`, `ApprovalFeedMaxAgeDays`, `ApprovalRings`.
- Central store: `StatusDrop`, `SettingsFeed`, `SettingsFeedMaxAgeDays`, `CentralGroup`, `CentralStore`, `CentralClientId`, `CentralTenant`.

## PatchVice 1.4.7

22 December 2026.

| | |
|---|---|
| Product code | `{8142EE07-B5DC-49A6-A8E5-97AE156128C7}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `PatchViceSvc.exe`, `PatchVice-ADMX-1.4.7.zip`, `SHA256SUMS.txt` |

No policy changed in this version: the templates of 1.4.0 still fit, and the Intune template can stay as it is.

### Changed

- **Your own start time.** **Starts at** on the Smart updates page is no longer a fixed list of half hours. Pick one from the list or type any time, for example `12:15` (also `9.05`, `0905` or `9`). Enter or leaving the box saves it, and a time that is not a time goes back to the saved one. The policy value `RestartWindowStart` already took any `HH:mm`.

## PatchVice 1.4.6

22 December 2026.

| | |
|---|---|
| Product code | `{61A59163-F745-40D2-BC1C-B7FC2574CD21}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `PatchViceSvc.exe`, `PatchVice-ADMX-1.4.6.zip`, `SHA256SUMS.txt` |

No policy changed in this version: the templates of 1.4.0 still fit, and the Intune template can stay as it is.

### Changed

- **"Can't check" instead of "Not sure".** An update that PatchVice cannot compare with what is installed (Lenovo gives no install check, a version cannot be read) can never be ticked or installed by PatchVice. The chip now says **Can't check**, and the line under the name starts with what to do: "Install manually if you need it." Then comes the reason, as before. The same text is at the top of the details.

## PatchVice 1.4.5

18 December 2026.

| | |
|---|---|
| Product code | `{A82C5FBF-9279-46FC-9D15-63C58FC9E892}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `PatchViceSvc.exe`, `PatchVice-ADMX-1.4.5.zip`, `SHA256SUMS.txt` |

No policy changed in this version: the templates of 1.4.0 still fit, and the Intune template can stay as it is.

### Changed

- **SSD firmware that says nothing about the drive.** Some Lenovo packages ("NVMe Solid State Drive Firmware Update Utility") name no drive in their XML, so PatchVice showed "Not sure" for them even on a PC whose drive is clearly another maker. The code to read the readme of the package was there but was never connected. Now PatchVice reads the readme (the address Lenovo gives in the package, https on a vendor host, at most 128 KB, kept in the cache folder for 30 days), finds the drives it names, and shows "Not for this PC" when none of them is the drive of the PC. When the readme names no drive either, it stays "Not sure". One failed download (offline, blocked) stops the others for 10 minutes, so a scan never waits for several time-outs.

## PatchVice 1.4.4

18 December 2026.

| | |
|---|---|
| Product code | `{01A9509C-90F6-4F28-AE29-D666B5F60B09}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `PatchViceSvc.exe`, `PatchVice-ADMX-1.4.4.zip`, `SHA256SUMS.txt` |

No policy changed in this version: the templates of 1.4.0 still fit, and the Intune template can stay as it is.

### Fixed

- **Columns that start too narrow.** On the Drivers page (and the other lists) the columns could start squeezed to "..." and had to be pulled open by hand. A width change that the list reported after PatchVice had set it was taken as the user pulling a column, so the squeezed widths of a narrow window stayed as the shares for good. Only a real pull counts now. No column goes below 70 % of its own width; a window that is too narrow gets a horizontal scroll bar instead.

## PatchVice 1.4.3

18 December 2026.

| | |
|---|---|
| Product code | `{FE05334C-47D4-4D3E-BBF2-A388B1C28D08}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `PatchViceSvc.exe`, `PatchVice-ADMX-1.4.3.zip`, `SHA256SUMS.txt` |

No policy changed in this version: the templates of 1.4.0 still fit, and the Intune template can stay as it is.

### Fixed

- **Restart banner that never went away.** Windows keeps deletions of old files (for example print spooler driver folders) in `PendingFileRenameOperations` for ever, and they never need a restart. PatchVice counted them as a waiting restart. Now only a file that is to be replaced at the next start counts. Smart updates use the same check.
- **"Tray notifier: not seen running" while the tray runs.** The tray's file in `%ProgramData%\PatchVice\Smart\Users` could end up with an empty access list, so neither the page nor the agent could open it. The tray now makes sure SYSTEM, the Administrators and its own user can open the file each time it writes it, and the page also counts a running `PatchVice-notify-<version>` process.

## PatchVice 1.4.2

18 December 2026.

| | |
|---|---|
| Product code | `{16206806-205B-411F-A5EF-F24B9A0D7380}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `PatchViceSvc.exe`, `PatchVice-ADMX-1.4.2.zip`, `SHA256SUMS.txt` |

No policy changed in this version: the templates of 1.4.0 still fit, and the Intune template can stay as it is.

### Changed

- **Version on Home.** The big version card is gone. The version is a small chip by the page title (green when up to date, blue when an update or a restart is waiting, amber when the check failed). A slim bar under the title shows only when an update is ready: "PatchVice 1.5.0 is ready" with **What's new** and **Update**. When a newer version is already installed it says "Restart PatchVice" instead. The same check, the same policy `DisableUpdateCheck` and the same Settings option as before.
- **The restart banner says why.** "A restart is waiting on this PC (Windows servicing, Windows Update, files an installer left to replace at the next start, or an install by PatchVice)". If the banner stays after a restart, this shows which of the four places still asks for it.

## PatchVice 1.4.1

18 December 2026.

| | |
|---|---|
| Product code | `{48C232C9-ADB6-4F0B-8C9A-B7221B7D7A1A}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `PatchViceSvc.exe`, `PatchVice-ADMX-1.4.1.zip`, `SHA256SUMS.txt` |

No policy changed in this version: the templates of 1.4.0 still fit, and the Intune template can stay as it is.

### Changed

- **SSD firmware for Dell and HP.** The check that came with 1.4.0 for Lenovo now covers Dell and HP: PatchVice reads the model and firmware of your drives, and a firmware update for another drive (for example an SK hynix update on a PC with a Samsung SSD) is "Not for this PC". For the matching drive the firmware is compared and the details say "Your drive: model, firmware revision". Drive firmware is never preselected. When the drives cannot be read, or the update names no drive, the check goes on as before.

## PatchVice 1.4.0

18 December 2026.

| | |
|---|---|
| Product code | `{ABE8779D-BCB7-4D84-92AC-9DBC4054BA00}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `PatchViceSvc.exe`, `PatchVice-ADMX-1.4.0.zip`, `SHA256SUMS.txt` |

### Added

- **Secure Boot certificates.** Microsoft's 2011 Secure Boot certificates expire in 2026. PatchVice now says whether the 2023 certificates are in place on a PC (KEK, DB and boot manager), in plain words and with the next step: Home shows a card when they are not, the BIOS settings page has a section, and `PatchVice.exe /secureboot [/json]` prints it (exit code 1 when they are not done). A PC that needs a newer BIOS first says so, and names the BIOS PatchVice has for it. Reading only; nothing is changed by default.
- **Secure Boot certificates and Smart updates.** A BIOS that a PC needs for the certificates counts as a security fix under `SecurityFixesSkipWait` (reason "Secure Boot certificates", at most as long as the Early ring). The optional policy `SecureBootCertUpdate` (off by default) lets Smart updates start the Windows update of the certificates right before a restart it makes, with BitLocker suspended for that restart, and never on a PC that Intune or a group policy manages or that is opted out. Policy `SecureBootCertCheck` (on by default) switches the reading off.
- **Fleet auto-hold.** An update that fails on the Pilot and Early PCs is held for everyone. Every PC reports the updates that failed and the ones it installed in the last 14 days (PV1 `hf=` and `hi=`). The Fleet **Holds** tab counts them per update and holds an update that failed on at least 2 PCs and 10 percent of the PCs that tried it (`AutoHoldMinFailures`, `AutoHoldFailRatePercent`). Hold, Release and Pin are your own decisions.
- **Hold feed.** **Save hold feed...** writes `PatchVice-holds.json` to a folder or file share; the PCs read it from the policy `HoldFeed` (https address or share path, at most 64 KB and 1000 holds, cached, last good copy used for 14 days, `HoldFeedMaxAgeDays`). A feed can only add holds. The plan says "Held by fleet: failed on 3 of 12 Pilot PCs". If the feed could not be read, the Smart status says so.
- `PatchVice.exe /fleetholds /in <csv or folder> /out <file>` makes the feed from the exported Smart updates status (the CSV of the Fleet tab, or a folder of exported remediation output), so it can be scheduled.
- **Compare** page and `/compare`: PatchVice's updates next to what Dell Command Update, HP Image Assistant or Lenovo Thin Installer would install on this PC, with the reason for every difference, and a CSV and an HTML report for customers. The vendor tool is only asked to list, on request. As administrator it runs only from a folder that users cannot change and only when the maker signed it (a `C:\HPIA` folder that every user can change is refused).
- **Switch to PatchVice**: reads how the vendor tool is set and suggests matching Smart updates settings (`.reg` and policy text). **Turn off vendor updates** disables only the update scheduled tasks of Dell, HP and Lenovo tools after a confirmation, records what it changed, and **Undo** puts it back (`/switch /report`, `/switch /apply /confirm`, `/switch /undo`). Nothing is uninstalled.
- **Lenovo detection programs.** Lenovo packages that use their own detection program (the NVMe SSD firmware utility, dock tools and others) are no longer all "Not sure": while scanning, PatchVice runs the small detection program that the package lists, as Lenovo System Update does, but only when it is listed in the package with a size and checksum, comes from the package folder on download.lenovo.com, matches the checksum and is signed by Lenovo. It is held unchanged from the checksum to its end, runs as administrator only from a folder that no user can change, runs without a window, stops after 60 seconds, and never through a shell. Policy `RunVendorDetection` (0 turns it off).
- **SSD firmware.** PatchVice reads the model and firmware of your drives and compares them with the package. An update for a drive that this PC does not have is now "Not for this PC" (so the same utility no longer shows twice), and the details always say "Your drive: model, firmware revision". Drive firmware is never preselected.
- **Policy templates for Group Policy and Intune.** `PatchVice-ADMX-1.4.0.zip` has the templates twice: for Group Policy (`PatchVice.admx`, a name that never changes, so a new file replaces the old one) and for Intune (`PatchVice-1.4.admx`, with its own name for this version, imported next to the old one). Both set the same registry values. The zip has a README and is listed in `SHA256SUMS.txt`.
- **The PV1 line** has `sbc=` (upd, prog, bios, none, task, off, legacy, err, unk) before `sum=`, and `hf=` and `hi=` (failed and installed updates of the last 14 days, as `vendor:id`). Fleet, Smart updates: a Secure Boot certificates column, a count of PCs where they are not done, and CSV columns for the certificates and the two update lists. The status script is version 1.4: upload it again to Intune to get the new fields.

### Changed

- Lenovo patcher packages with no install check now explain what Lenovo System Update does with them and why PatchVice does not install them on its own; when the package gives a version marker (a file or registry version), PatchVice uses it.
- The ADMX no longer needs `Windows.admx` (it has its own "supported on" entries), so Intune can import it alone. The template revision is the major and minor version (1.4).
- The command line help lists `/secureboot`, `/fleetholds`, `/compare` and `/switch`.
- `release.ps1` and `package.sh` make the policy templates zip and list it in `SHA256SUMS.txt`.

### Fixed

- The SSD firmware utility for a drive that this PC does not have no longer shows as a second "Not sure" entry.

### Policies

New in 1.4, so **import the new template** (Group Policy: replace the files in the Central Store; Intune: import `PatchVice-1.4.admx` next to the old one, see the README in the zip): `SecureBootCertCheck`, `SecureBootCertUpdate`, `HoldFeed`, `HoldFeedMaxAgeDays`, `AutoHoldMinFailures`, `AutoHoldFailRatePercent`, `CompareHpiaPath`, `SwitchDisableServices`, `RunVendorDetection`. No existing policy changed its name, key or value.

## PatchVice 1.3.0

18 December 2026.

| | |
|---|---|
| Product code | `{A422B36E-1D40-4CE9-B700-BF05549AEF95}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `PatchViceSvc.exe`, `SHA256SUMS.txt` |

### Added

- **Security advisories.** Updates show which CVEs and vendor advisories their notes mention, and for Intel drivers which Intel advisory (INTEL-SA) the new version fixes, with the CVSS score and a "known exploited" mark from the CISA list. They show as a red or amber chip on the Updates page, with details and links, and in `/scan` text and JSON. Policies `Advisories` and `AdvisoryOnline` turn it off, or only the online lookups.
- **Security fixes can skip the ring wait.** With the policy `SecurityFixesSkipWait`, an update that fixes a known exploited problem, or one with a score of `SecuritySkipWaitCvss` (9 by default) or more, does not wait for its ring: drivers, firmware, docks and software install at once. A BIOS waits only as long as the Early ring. Holds, deadlines and every restart rule stay the same, and the plan and the status say why.
- **BIOS settings.** A new page shows Secure Boot, virtualization, USB and network boot, Wake on LAN and more against the policy (`HKLM\SOFTWARE\Policies\PatchVice\BiosSettings`), for Dell, HP and Lenovo. A setting that differs can be written after a confirmation; it takes effect after a restart and BitLocker is suspended for that one restart. With `BiosSettingsEnforce` PatchVice writes them right before a restart it makes anyway, and the plan says "BIOS settings: 2 changes at the next restart". They only ask for a restart of their own in the next restart window, never an extra one. A failed write never stops the restart. The TPM, the administrator password and the boot order are never changed, Secure Boot only towards on, and HP Sure Admin PCs are left alone. Command line: `/biossettings [/json]` and `/biossettings /apply /confirm [/biospassword-file <file>]`.
- **Driver rollback.** Before PatchVice installs a driver, dock or firmware package, it notes the driver the device has and keeps a copy in `%ProgramData%\PatchVice\DriverBackup` (administrators only, 2 GB in all by default). The History page has **Roll back**, and `PatchVice.exe /rollback /list` and `/rollback <id> /confirm` do the same. The earlier driver goes back on that one device, a hold keeps Smart updates from installing the update again on this PC, and the history line says Rolled back. History lines have an id now; older lines still read, but cannot be rolled back.
- **AutoRollback** (policy, off by default). When the health check finds a problem after an install, the driver is rolled back by itself, held, logged and shown in the status. Policies `DriverBackup` and `DriverBackupMaxMB` set the backup.
- **Provisioning mode.** `PatchVice.exe /provision` brings BIOS, firmware, drivers and docks up to date while Windows is being set up (Autopilot Enrollment Status Page, Configuration Manager task sequence), BIOS last, with no notices and no questions. It never restarts the PC: exit code 3010 asks for the restart. The result is in `HKLM\SOFTWARE\PatchVice\Provision` and the log (CMTrace) is `PatchVice-Provision.log`. A BIOS update waits for a restart that is already pending, and when `BiosSettingsEnforce` is on the BIOS settings are written before the restart. Policies `ProvisionTimeoutMinutes` and `ProvisionMaxItemMB`.
- **Packages, Provisioning app for Intune.** A new tab builds and publishes the Win32 app (install and detection scripts, return codes) and shows the Configuration Manager task sequence step.
- **PatchVice Service.** `PatchViceSvc.exe` is a Windows service (PatchVice Service, delayed automatic start, LocalSystem) that runs the Smart updates schedule in place of the scheduled tasks, starts the tray in every signed-in session and, when the tray is locked (`LockTray`), again within a minute if it ends (an unlocked tray that the user exits stays closed until the next sign-in or unlock), and restarts itself after a failure. The service and the tray talk over a named pipe that only signed-in users and administrators can open; the old status and choice files still work. `/register` makes no tasks on a PC with the service (it removes the old ones and exits with 2), and `/serviceconfig` sets the service options and starts it. The MSI installs and removes the service and starts it through `/serviceconfig`, so a service that is blocked from starting never fails a silent install; `PatchVice.exe` is never held by it.
- **Policies `LockTray` and `ServiceTray`.** On managed PCs the tray has no Exit and shows "Managed by your organization"; it is on by default when Smart updates are set by policy. `ServiceTray` = 0 stops the service from starting the tray.
- **Fleet, Security tab.** For each advisory, how many PCs are exposed, at most (the catalogs only carry the newest BIOS), known exploited first, with a CSV export.
- **Fleet, BIOS settings.** A column on Smart updates shows how many BIOS settings of a PC differ from the policy.
- **The PV1 line** has `cves=` (open high or critical advisories) and `bios=` (BIOS settings that differ, only when a policy exists) before `sum=`. A parser from before 1.3 ignores them. The remediation script, the Fleet CSV and the tests are updated.
- **ADMX and ADML.** All new policies are in the templates, in the categories Security advisories, BIOS settings, Driver rollback, Provisioning and PatchVice Service.
- **Catalog notes.** The notes the catalogs already download are kept for the advisory search: HP's CVA text (Enhancements and Fixes) and Dell's important information. Nothing new is downloaded.

### Changed

- **Smart updates page.** When PatchVice Service is installed, the page says that the service runs Smart updates and does not make scheduled tasks; **Run now** asks the service.
- **Help.** `/serviceconfig` is in the command line help.
- **Home.** The text for a waiting restart is "A restart is waiting on this PC. Drivers and software still install; BIOS and firmware wait for the restart."
- `release.ps1` lists and uploads `PatchViceSvc.exe`.

### Fixed

- A PC from an unsupported maker (for example ASUS) showed the unsupported message more than once on Home. It shows once now.
- Placeholder serial numbers ("To be filled by O.E.M.", "Default string", "0" and the like) are hidden in the device card, the report, the JSON and Fleet.
- For an unsupported maker whose model is a placeholder, PatchVice shows the motherboard (for example "ASUS PRIME B650-PLUS") instead of "ASUS PC".

## PatchVice 1.2.9

17 December 2026.

| | |
|---|---|
| Product code | `{6A1FD5E7-0F4E-4E28-A3E9-86091ACEC77A}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `SHA256SUMS.txt` |

### Changed

- A restart that is already waiting on the PC (from Windows Update, an installer or an earlier PatchVice install) now blocks only BIOS and firmware updates. Drivers, software and docks install and finish with that same restart; their result says so. Before, `/install` and the Updates page refused every update until the PC was restarted, while managed PCs often have a restart waiting for days. Smart updates already handled this.

## PatchVice 1.2.8

17 December 2026.

| | |
|---|---|
| Product code | `{42A86EF6-E999-494E-AFA4-0548BCC3CE97}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `SHA256SUMS.txt` |

### Fixed

- Lenovo writes many hardware ids without the bus, for example `VEN_8086&DEV_51CA&SUBSYS_231417AA` for the Wi-Fi card `PCI\VEN_8086&DEV_51CA&SUBSYS_231417AA&REV_00`, or `VEN_10EC&DEV_0257` for the audio codec `HDAUDIO\FUNC_01&VEN_10EC&DEV_0257&...`. PatchVice only matched ids from their start, so such packages were "not for this PC". Found on a ThinkPad P16s Gen 3, where Lenovo System Update offered the Intel AX211 Bluetooth driver 24.80.0.2 and PatchVice did not. These ids now match inside the full id at a `\` or `&` boundary, as Lenovo's own tools do. Ids with a bus match as before, and the never-older check still applies.

## PatchVice 1.2.7

17 December 2026.

| | |
|---|---|
| Product code | `{9910354B-B93B-4CE2-BF7E-20FCB8312FB7}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `SHA256SUMS.txt` |

### Fixed

- **PatchVice on this PC** on the Smart updates page said the tray notifier was "not seen running" when the window was opened without administrator rights. Users may create their own file in the folder the notifiers write to, but not list it, so the page found no files. It now also reads the user's own file by name.

## PatchVice 1.2.6

17 December 2026.

| | |
|---|---|
| Product code | `{9394E078-1A29-45B3-BE6E-63B0664A3D4F}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `SHA256SUMS.txt` |

### Updates while PatchVice runs, the app window too

- **The window runs from a copy.** On PCs where Restart Manager is off (the policy `DisableAutomaticApplicationShutdown`), Windows Installer cannot close an open PatchVice window during a silent Intune or MSI update: the installed file stayed locked and was replaced only at the next restart. The agent and the notifier already ran from copies; the window now does too. Started from the installed `PatchVice.exe` (under Program Files), the window copies it to `%LocalAppData%\PatchVice\Run\PatchVice-app-<version>.exe` (the user's own folder; the SHA-256 is checked against the installed file before and after the copy; a link is refused), starts the copy with the same arguments plus `/fromshadow "<installed path>"`, and ends at once. Any problem and PatchVice runs in place as before. The portable exe (not under Program Files), the command line modes and screenshot runs never make a copy. Copies of other versions that do not run are removed. The updater, the scheduled tasks, the shortcuts, **Open PatchVice**, the links to LogVice and the restart after Windows closed the program still point at the installed file.
- **Second start.** PatchVice never had a single window: a second start opens a second window, and that is how it stays.
- **A new version while the window is open.** The window looks at the installed file once a minute, as the notifier does (a new version counts when it has been the same for 30 seconds). It then says "PatchVice 1.2.7 is installed. Restart PatchVice to use it." in the strip at the bottom (and in the Activity panel) with a **Restart PatchVice** button, and Home says "Restart PatchVice to use 1.2.7". The button asks the usual questions about unsaved work and a task that still runs, closes the window and starts the installed file on the same page with the same file. The window never closes by itself. When the installed file is gone (PatchVice was uninstalled) it says "PatchVice was uninstalled. Close this window."
- **The updater of the app** keeps its flow (close, install, start again) and starts the new installed file afterwards, never the old copy; the helper installs over `AppInfo.Location`, which is the installed file when the window runs from a copy.
- **Uninstall.** The MSI's `/unregister` step also removes the copies of the agent in `%ProgramData%\PatchVice\Smart\Run` that do not run. A copy in a user's folder removes the other copies in its folder, and itself a moment after it ends, when it sees the installed file gone (the notifier and the window). A notifier also removes the copies of other versions in its folder when it starts.

### New

- **Home.** Under "Installed with the MSI", a small line says "Running from a copy so updates never wait for you to close PatchVice" (only when it does), and the version card shows "Restart PatchVice to use 1.2.7" with a button when a newer version was installed.
- **Versions in `/smartstatus` and on the Smart updates page.** The agent writes its version to `status.json` (`AgentVersion`), the notifier to its choice file (`notifierVersion`); both are optional and read strictly (a value that is not a version is ignored, an older agent or notifier writes none). `/smartstatus` and a new "PatchVice on this PC" card show the installed, agent and notifier versions, with a warning when one still differs from the installed version more than 10 minutes after the install.
- **`PatchVice.exe /version`** prints `PatchVice 1.2.6 (MSI, C:\Program Files\PatchVice)` (or `portable` and the folder) and exits with 0.

### For administrators

- The README and the test checklist (item 13 of Smart updates) describe the policy `DisableAutomaticApplicationShutdown` and how to test an update while the window, the tray and the agent run. Upgrading from 1.2.5 or older needs one close of the window for the first replacement.

### Fixed (review of the copies)

- A window run as administrator never runs from the user's folder. Its copy goes to `%ProgramData%\PatchVice\Smart\Run` (SYSTEM and Administrators only, owner Administrators, no link, checked before each start); when that folder cannot be made safe the window runs in place. Before, an elevated window ran `%LocalAppData%\PatchVice\Run\PatchVice-app-<version>.exe`, which a program at the user's level could swap or put a DLL next to.
- A copy of the user's folder that is started as administrator does not run: it starts the installed `PatchVice.exe` instead and ends. A notifier that runs elevated stays in place and makes no copy in the user's folder.
- Every copy (window, notifier, agent) is held open for reading only from its last hash check until its process has started, so it cannot be swapped in between.
- The updater helper of a window run as administrator is copied to the admin folder (`PatchVice-updater-<id>.exe`) and held until it has started, not to the user's update folder; an elevated helper no longer starts the notifier (the MSI starts it with each user's own token). `/unregister` removes the window and updater copies there too.
- `/fromshadow` is checked: the path must be under Program Files and, when the MSI wrote `InstallDir`, be the installed `PatchVice.exe`. Any other path is ignored and the registry is used, so a copy started with a made-up origin cannot point the updater, the tasks, **Run as administrator** or **Open PatchVice** at another file.
- Program Files and ProgramData are read from the known folders of Windows (HKLM), no longer from `%ProgramFiles%` and `%ProgramData%`, which a user can set in `HKCU\Environment` for the user's elevated processes too.
- The self-delete of a copy after an uninstall runs `cmd /d /v:off` (no AutoRun command from the registry), starts `ping` by its full path from `System32`, and quotes the whole command, so a user folder such as `C:\Users\Jens & Co` is removed and nothing else runs. A copy run as administrator removes itself from the admin folder.
- The in-app update writes the Windows Installer log only to `%ProgramData%\PatchVice\Logs`, a folder only administrators can change. Before, the elevated installer wrote it to the user's own update folder, where a planted link could redirect the write.

## PatchVice 1.2.5

17 December 2026.

| | |
|---|---|
| Product code | `{7373DF4A-54B7-42AF-931B-CF732DD62C48}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `SHA256SUMS.txt` |

### Fixed

- The agent kept the installed `PatchVice.exe` locked. The launcher (from `C:\Program Files\PatchVice`) started the copy in `%ProgramData%\PatchVice\Smart\Run` and waited for it, so the installed file stayed in use during a long install, the opposite of the goal. The launcher now starts the copy and ends at once with exit code 0 and the log line "Handed over to" the copy. The copy takes the mutex `Global\PatchVice.Smart`, does the cycle and records the result in `status.json` and the registry as before; two quick task triggers start two copies at most, and the second ends by itself while a cycle runs. The "last result" of the scheduled task now shows 0 for the launch: `/smartstatus` and the status are the source of truth. The notifier launcher already ended at once.
- "Another user is signed in" was reported for the only signed-in user when `/agent` was started by hand from an elevated console (not SYSTEM), because Windows gives no user token there. PatchVice now finds the user of the session by name and domain and translates it to the SID; only when that fails too the user stays unknown (a forced restart still waits).
- A Lenovo package listed twice with the same title and version (the ThinkPad Thunderbolt 4 Smart Dock Firmware Update Tool v1.0.14 for Windows 10/11 and for Windows 11) showed twice when Lenovo gives no install check. One stays, the one that names this Windows most specifically.
- Lenovo dock firmware for a dock that is not connected showed as unknown. It is now "Not applicable: This dock is not connected to this PC." when no device of the package (USB VID and PID or hardware id) is present, or, when the package lists none, no Lenovo dock is. With a Lenovo dock connected it stays unknown.

## PatchVice 1.2.4

17 December 2026.

| | |
|---|---|
| Product code | `{D0FBA917-FB36-426A-BCA9-AB509399BDE5}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `SHA256SUMS.txt` |

### New

- **The version on Home.** A PatchVice card on Home shows the installed version, how it was installed ("Installed with the MSI in C:\Program Files\PatchVice" or "Portable, running from" the folder), when PatchVice last checked for updates, and the result: Up to date, a newer version with a short plain-text version of its release notes and an **Update** button (the existing updater: checksum checked, PatchVice closes, installs and starts again), "Could not check for updates" with **Try again** (no connection, GitHub not reachable or no release yet, never an error box), or "Update check is turned off by your administrator".
- **A check when PatchVice opens, at most every 4 hours.** The check runs in the background a few seconds after the window is shown, never blocks the start and shows no dialog: only the card and the note in the status strip. The time of the last check is kept in the user's settings, and what it found is shown again at the next start without asking GitHub. The command line (`/scan`, `/install`, `/agent`, `/notify` and the rest) never checks. Nothing is installed until you press Update. The setting is now called **Check for updates when PatchVice opens** (on by default), and the policy `DisableUpdateCheck` overrides it with no network call at all.
- The logic of the card is in one file, `src/ViceVersion.cs`, with no window code, so that the other Vice apps get the same card.

### Fixed

- A driver that needs a restart was reported as installed and in use. On a Lenovo ThinkPad P16s (21KS) the Intel Serial IO driver ended with exit code 3010, but Lenovo lists 3010 as a success code, so it counted as plain success and no restart was asked for. Exit codes 3010 and 1641 now always mean "installed, restart needed", for Dell, HP and Lenovo, also when the catalog lists them as success.
- After a driver, firmware or dock install PatchVice now reads the installed version again (up to 15 seconds, every 3 seconds) and says what Windows uses. If Windows uses the new version, the message says so. If it still uses the old one, the result is "installed, restart needed" and the message says that Windows switches after a restart, also when the installer ended with exit code 0 (the Intel HID Event Filter driver on the 21KS). If the version cannot be read, the result stays and the message says "(not verified)". A BIOS is never checked this way, because it applies at the restart. For software, PatchVice reads the version from the uninstall keys and warns when Windows still lists the old one.
- A scan right after such an install showed the same drivers as new, and Smart updates or `/install` could install them again and again. PatchVice now notes each install that waits for a restart in `%ProgramData%\PatchVice\Pending.json` (readable by users, written by administrators; a file that is not valid is set aside). Until the PC has restarted, or the new version is reached, the scan shows the update as "Restart needed" (`[restart]` on the command line), it is not ticked, the installer skips it ("Installed already; waits for a restart."), and Smart updates plan it as waiting for the restart. Home says "2 updates finish after a restart". `/detect` does not report them, `/install` leaves them out, and the JSON report has `restartPending` in the summary and on each update.
- `/install` counts "installed and need a restart" from the checked result, and ends with exit code 3010 when any update needs a restart (2 when something failed).

## PatchVice 1.2.3

17 December 2026.

| | |
|---|---|
| Product code | `{DD9307E4-B238-4372-9F25-B284C48D3E3E}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `SHA256SUMS.txt` |

### Fixed

- `/install` and `/install /dryrun` stopped every update with "Unexpected error: Illegal characters in path" on Windows. A log file name with angle brackets was used as a path; Windows refuses those characters. The install paths are now checked by Windows rules in the tests too, so this kind of error shows before a release.

## PatchVice 1.2.2

17 December 2026.

| | |
|---|---|
| Product code | `{D8510C0E-0705-421F-954D-A0D7AC74516D}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `SHA256SUMS.txt` |

### Install

- The MSI installs over the 1.2.1 test build. Windows Installer said "Another version of this product is already installed", because that build and the final 1.2.1 had the same product code.
- A rebuild of the same version (with a new product code) now also upgrades in place, so this can't happen again.

## PatchVice 1.2.1

17 December 2026.

| | |
|---|---|
| Product code | `{DB694FFB-F3CF-4E25-A34A-5DC68144AF93}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `SHA256SUMS.txt` |

### Never older

- An update is new only when its version is higher than the installed one. The same or a newer version installed means up to date; versions that can't be compared mean "cannot tell", which is never installed. This holds even when the vendor's own check says "not installed".
- Right before each install, PatchVice reads the installed version again (driver from the device, BIOS, app from the uninstall list) and skips the update when it is not lower: "A newer or the same version is already installed". This covers the Updates page, `/install` and Smart updates.

### Lenovo

- A Lenovo driver date check means "this date or newer", as in Lenovo's own tools. Before, a newer driver could look like a missing one and an older package was offered.
- A package for a device the PC doesn't have is shown as not for this PC.
- New checks: Windows build (`_WindowsBuildVersion`) and firmware revision (`_Firmware`). An empty install check says "Lenovo gives no install check for this package".
- Duplicate packages for the same device are merged into the newest. Titles no longer carry the Windows version list.

### Updates while PatchVice runs

- **No more locked PatchVice.exe.** The Smart updates agent (`/agent`, SYSTEM) and the notices in the tray (`/notify`, all day) now run from a copy of PatchVice.exe, so an update (the MSI by hand, Intune, or the updater of the app) can replace the installed file at any time. The agent's copy is `%ProgramData%\PatchVice\Smart\Run\PatchVice-agent-<version>.exe` (SYSTEM and Administrators only; a link or a folder made by someone else is refused). The notifier's copy is `%LocalAppData%\PatchVice\Run\PatchVice-notify-<version>.exe`. The hash of a copy must equal the hash of the installed file before it starts. If a copy cannot be made, PatchVice runs in place as before, and a cycle never fails because of it. Copies of other versions are removed on the next run. The scheduled tasks still point at the installed file.
- **The notices follow the update.** The notifier looks at the installed PatchVice.exe once a minute. When the version changes and the file has been unchanged for 30 seconds, it starts the new version's notifier and leaves; when the file has been gone for 30 seconds (PatchVice was removed) it leaves.
- **After an install the notices start for signed-in users.** The MSI runs `PatchVice.exe /restartnotices` after an install or upgrade (not at removal). When the notices task is registered, it starts `/notify` in each active user session. It takes 10 seconds at most and can never fail the install.
- **The updater of the app** asks the user's own notifier to leave before Windows Installer runs, then starts it again.
- **Restart Manager.** The notifier and PatchVice answer Windows' request to close (`WM_QUERYENDSESSION`, `WM_ENDSESSION` with `ENDSESSION_CLOSEAPP`) at once, without a question. Both register for a restart after an update (`RegisterApplicationRestart`, not after a crash, a hang or a restart of Windows). The MSI forces no restart.
- **Upgrading from 1.2.0.** A 1.2.0 notifier runs from the installed file and still holds it. Windows Installer asks it to close (Restart Manager) and, if that does not work, the file is replaced at the next restart or after the user signs out. This is needed once: from 1.2.1 on the notifier no longer holds the file.

## PatchVice 1.2.0

17 December 2026.

| | |
|---|---|
| Product code | `{B2E87172-0ED7-4BDA-8376-08D186CD227A}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (unchanged) |
| Files | `PatchVice.msi`, `PatchVice.exe`, `SHA256SUMS.txt` |

PatchVice 1.2.0 is about one thing: **no unintended restarts**. Smart updates in 1.1.0 already collected restarts into one window. 1.2.0 makes sure that nothing restarts a PC that the person at it did not expect: not PatchVice, and not a vendor installer. It also finds other update tools on the PC that would fight with Smart updates. The full list of every case in which a restart can happen, and what stops it, is in [docs/SMART-UPDATES.md](docs/SMART-UPDATES.md#when-does-patchvice-restart-a-pc).

### No unintended restarts

- **Mode.** `SmartMode` is Off, Report only or On. Report only scans, plans and writes the status, but installs nothing and never restarts. A `SmartMode` value that cannot be read (a typo such as `Onn`) means Report only, not On. The old `SmartUpdates` switch still works: it maps to On and Off, and a "no" is never turned into a yes by `SmartMode`.
- **Remind or Deadline.** `RestartEnforcement` = Deadline (the default) restarts the PC after the deadline, with the safeguards below. Remind never forces a restart: the user gets an hourly notice and the status says Overdue.
- **A forced restart waits for the right moment.** After the deadline PatchVice restarts the PC only when all of these are true:
  - it is outside the user's active hours (Group Policy, MDM or the user's own hours, followed automatically), unless the deadline passed more than 72 hours ago (`ForceAnyTimeAfterHours`);
  - the user was told: at least 2 notices were seen (`MinNoticesBeforeForce`), the first at least 24 hours ago (`MinNoticeHoursBeforeForce`). A notice on an unlocked PC that nobody touched for 5 minutes is not counted as seen;
  - the user is not typing or using the mouse (`ActiveInputMinutes`, 2 minutes). When PatchVice cannot tell whether someone is working, the restart waits;
  - no call or presentation is going on. The grace is now **72 hours** (`DeadlineGraceHours`, was 8), so a call is never cut off unless an administrator lowers it;
  - the user did not postpone it. The countdown has **Postpone 1 hour**, once for each pending restart, in the card and the tray menu. A damaged `postpone.json` never gives a second postpone;
  - the status file is fresh (less than 10 minutes) and shows the countdown, so the notice program can show it. Otherwise the restart waits for the next run.
  The card and the status say why a restart waits (`ForceHeldBecause`).
- **Nobody signed in.** The restart takes 60 seconds, not 15 minutes. A user whose name Windows cannot give, a locked console, fast user switching and a disconnected remote session all count as signed in.
- **Shared PCs.** A user's Restart now or Restart tonight is honoured only when that user is the only one signed in. With two users, or one that PatchVice cannot name, the agent ignores the choice and the card and tray say: "Another user is signed in on this PC, so PatchVice can't restart it now. It restarts at the deadline, outside active hours." The notice program does not call shutdown.exe in that case. The agent writes the fact to `status.json` as `OtherUsersSignedIn`.
- **A countdown that is no longer allowed is stopped.** When the policy changes to Off, Report only or Remind while a PatchVice countdown runs, the next agent run stops it with `shutdown /a`, clears it from the status and logs it. A restart that the user asked for is left alone.
- **Restart tonight** is dropped, not done, when another user signs in before the time.
- **Active hours.** Read from Group Policy, then the MDM policy, then the user's own setting, then 8:00 to 17:00. Every value is checked.
- **Unexpected restarts after an install.** A driver that returns 3010 outside the window gets its deadline from the next window. BIOS and firmware keep install time plus 48 hours, because BitLocker is suspended only for a short time.

### Vendor restarts are blocked

`BlockVendorRestarts` (default on) keeps installers from restarting the PC by themselves:

- **Switches are taken out of the install command.** HP: `-r` and `/r`, also inside a flag group of HpFirmwareUpdRec and HPBIOSUPDREC (`-sr`, `-rb` and `-sbr` keep their other letters). Dell: `/r`, also glued as `/s/r`, and `/reboot`. All vendors: `-reboot`, `--reboot`, `/forcereboot`, `/forcerestart`. msiexec gets `/norestart` and `REBOOT=ReallySuppress`, Inno Setup gets `/NORESTART`.
- **Packages that restart by themselves.** Lenovo reboot type 1 and 4 install only when nobody is signed in, and are asked again right before they run, so a person who signs in during the run stops them. Turning `BlockVendorRestarts` off does not change this.
- **Script wrappers are read first.** A `.cmd` or `.bat` that an install command runs is read before it runs. When it has `shutdown` with `/r` or `/g`, or a restart switch on a HpFirmwareUpdRec or HPBIOSUPDREC line, the install is refused with "This package's script may restart the PC; install it in the restart window." It runs only in the restart window with nobody signed in, or after the only signed-in user chose Restart now.
- **Restart watch.** While an installer runs, and a few seconds after, a restart that Windows reports and that nobody asked for is stopped with `shutdown /a` and counted (History, and the status). A restart that PatchVice or the user asked for is not touched. The watch is an extra layer; removing the switches is the real protection.

### Other update tools

Two update sources fight: one installs a driver and the other replaces it, or both ask for a restart. PatchVice now looks, read only and once per run, for Windows Update drivers that are not excluded, Dell Command | Update, HP Support Assistant, HP Image Assistant, Lenovo Commercial Vantage, Lenovo System Update and Lenovo Thin Installer. What it finds, with what to change, is shown:

- on the **Smart updates** page (Other update tools on this PC) and as a line on **Home**;
- in the status (`status.json` and the registry values `Conflicts` and `ConflictCount`);
- in the PV1 line of the remediation (`conflicts=`), and as a column and a chip on the **Fleet** tab.

The PV1 line also has `mode=` (Off, ReportOnly or On), and the Fleet tab shows "(report only)" for a PC in Report only. Policy `WarnUpdateSourceConflicts` = 0 (only 0) turns the check off.

### New policies

Nine new settings in the **Smart updates** category, 32 in all, under `HKLM\SOFTWARE\Policies\PatchVice\Smart`: `SmartMode`, `RestartEnforcement`, `ForceOutsideActiveHoursOnly`, `ForceAnyTimeAfterHours`, `MinNoticesBeforeForce`, `MinNoticeHoursBeforeForce`, `ActiveInputMinutes`, `BlockVendorRestarts` and `WarnUpdateSourceConflicts`. The ring `.reg` files and the CSV carry them. `DeadlineGraceHours` has a new default of 72 hours, and its explain text says so.

### Also

- `PatchVice.exe /smartstatus` and the Smart updates page show the mode, why a restart waits, how many vendor restarts were stopped in the last 30 days and the other update tools.
- `postpone.json` is kept in the Smart folder, with the other files that only SYSTEM and administrators can write.
- **Unchanged.** `/scan`, `/detect` and `/install`, the upgrade code, and Smart updates being off until you turn them on. Manual installs on the Updates page still never restart the PC by themselves.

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
- **Anonymous usage data**, off until you turn it on, and never a name, a path or a log line. See [PRIVACY.md](PRIVACY.md).
- **License.** PatchVice is released under the Vice Tools License.

## Install and upgrade

PatchVice needs Windows 10, Windows 11 or Windows Server 2016 or later. It runs on the .NET Framework 4.5 or later that comes with Windows.

| Package | How to install |
|---|---|
| PatchVice.msi | Run the 1.6.3 MSI. It installs per machine and needs no restart. Later versions upgrade it in place |
| PatchVice.exe (portable) | Copy PatchVice.exe to a folder and run it. Installing updates needs administrator rights |

| MSI setting | Value |
|---|---|
| Install command | `msiexec /i PatchVice.msi /qn` |
| Uninstall command | `msiexec /x {EC6E034E-4E85-4EC7-81FC-6E5685A841A2} /qn` |
| Product code (1.6.3) | `{EC6E034E-4E85-4EC7-81FC-6E5685A841A2}` |
| Product code (1.6.2) | `{67CC43C7-E7CE-49C4-A87A-F4EA29539DD8}` |
| Product code (1.6.1) | `{EB9D132E-67E9-411F-88EB-2A080D175EAC}` |
| Product code (1.6.0) | `{FCC342AF-C9B4-47C1-8969-B4FA37B27381}` |
| Product code (1.5.1) | `{4309C6FD-8000-435C-B73D-C502B1807BEE}` |
| Product code (1.5.0) | `{B6CE69AC-F701-41DC-8C30-FA7C1F8D805A}` |
| Product code (1.4.7) | `{8142EE07-B5DC-49A6-A8E5-97AE156128C7}` |
| Product code (1.4.6) | `{61A59163-F745-40D2-BC1C-B7FC2574CD21}` |
| Product code (1.4.5) | `{A82C5FBF-9279-46FC-9D15-63C58FC9E892}` |
| Product code (1.4.4) | `{01A9509C-90F6-4F28-AE29-D666B5F60B09}` |
| Product code (1.4.3) | `{FE05334C-47D4-4D3E-BBF2-A388B1C28D08}` |
| Product code (1.4.2) | `{16206806-205B-411F-A5EF-F24B9A0D7380}` |
| Product code (1.4.1) | `{48C232C9-ADB6-4F0B-8C9A-B7221B7D7A1A}` |
| Product code (1.4.0) | `{ABE8779D-BCB7-4D84-92AC-9DBC4054BA00}` |
| Product code (1.3.0) | `{A422B36E-1D40-4CE9-B700-BF05549AEF95}` |
| Product code (1.2.9) | `{6A1FD5E7-0F4E-4E28-A3E9-86091ACEC77A}` |
| Product code (1.2.8) | `{42A86EF6-E999-494E-AFA4-0548BCC3CE97}` |
| Product code (1.2.7) | `{9910354B-B93B-4CE2-BF7E-20FCB8312FB7}` |
| Product code (1.2.6) | `{9394E078-1A29-45B3-BE6E-63B0664A3D4F}` |
| Product code (1.2.5) | `{7373DF4A-54B7-42AF-931B-CF732DD62C48}` |
| Product code (1.2.4) | `{D0FBA917-FB36-426A-BCA9-AB509399BDE5}` |
| Product code (1.2.3) | `{DD9307E4-B238-4372-9F25-B284C48D3E3E}` |
| Product code (1.2.2) | `{D8510C0E-0705-421F-954D-A0D7AC74516D}` |
| Product code (1.2.1) | `{DB694FFB-F3CF-4E25-A34A-5DC68144AF93}` |
| Product code (1.2.0) | `{B2E87172-0ED7-4BDA-8376-08D186CD227A}` |
| Product code (1.1.0) | `{A3767909-DD60-4E92-AD3F-D0E621EC4A68}` |
| Product code (1.0.0) | `{5AAC21CF-1753-42AD-8C70-A3ADFF6D1830}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (the same for every version) |

In Intune or Configuration Manager, add 1.6.3 as a new app that detects the product code. Later versions have a new product code: add them as a new app that supersedes the earlier one.
