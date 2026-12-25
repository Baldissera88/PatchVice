# PatchVice guide

A practical guide to PatchVice 1.6.0 for supporters at a PC and for administrators of a fleet. For what PatchVice is and how to deploy it, see the [README](../README.md).

**In this guide:** [The window](#the-window) · [Home](#home) · [Updates](#updates) · [Drivers](#drivers) · [Software](#software) · [History](#history) · [Fleet](#fleet) · [Central](#central) · [Remote PC](#remote-pc) · [Packages](#packages) · [Secure Boot certificates](#secure-boot-certificates) · [Fleet holds](#fleet-holds) · [Compare and switch](#compare-and-switch) · [Lenovo: fewer Not sure](#lenovo-detection-programs-and-ssd-firmware) · [ADMX for Group Policy and Intune](#admx-for-group-policy-and-intune) · [Command palette and keyboard](#command-palette-and-keyboard-shortcuts) · [Settings and policies](#settings-and-policies) · [Command line](#command-line) · [Common tasks](#common-tasks) · [Troubleshooting](#troubleshooting)

## The window

PatchVice has a sidebar with the pages, a top bar with Back and Forward, **Open** and one search box, and an **Activity** strip at the bottom that says what PatchVice is doing and what it just did.

| Group | Pages |
|---|---|
| Start | **Home** |
| This PC | **Updates**, **Smart updates**, **Compare**, **Drivers**, **BIOS settings**, **Software**, **History** |
| Administrators | **Fleet**, **Central**, **Remote PC**, **Packages** |
| Bottom | **Settings**, **Help**, and the fold button |

The pages under This PC are for the PC where PatchVice runs. **Fleet** and **Packages** sign in to Intune and are about your tenant. **Central** is about your own central store, and **Remote PC** about one other PC on your network. If your administrator turned the sign-in off with a policy, **Fleet** is hidden.

**Run as administrator to install.** A scan needs no special rights. Installing a BIOS, driver or firmware update does: start PatchVice as administrator, or run it through Intune or Configuration Manager. When it does not have the rights, the install button says so.

## Home

![Home: the answer for this PC, the PC at a glance, quick actions and recent installs](images/patchvice-home.png)

Home answers one question: **is there anything new for this PC?**

- **The headline** counts the updates by kind, says how many are critical, and reminds you that a BIOS update restarts the PC to finish, so it is installed last. Under it you see when the PC was scanned and which catalog was used: from the saved copy or freshly downloaded, and whether its signature was checked.
- **Scan now** reads the PC and compares it with the catalog. **Refresh catalog** downloads the vendor's catalog again first.
- **The PC card** shows the model, serial number, model id, BIOS version and date, Windows build, BitLocker state, power, manufacturer, last scan and catalog.
- **Notes from the last scan** lists anything PatchVice wants you to know, such as that a catalog for the newest Windows was not available, or that a restart is waiting.
- **Quick actions:** **Install recommended** (opens Updates with the recommended ones ticked), **View updates**, **Copy for ticket**, **Save report**, **Open log folder** and **Open log in LogVice**.
- **Recent installs** shows the last ones, with a link to the whole History.

When a restart is already waiting, Home says so with a **Restart now** button. Restart before you install more.

## Updates

![Updates: BIOS, drivers, firmware and software with severity, size and a tick for each](images/patchvice-updates.png)

The list of what is new for this PC, grouped as **BIOS**, **Drivers**, **Firmware**, **Software** and **Docks**. Each row shows the title, the installed version and the new one, the release date, the size, whether a restart is needed, and a severity: **Critical**, **Recommended** or **Optional**.

1. Open **Updates**. If the PC has not been scanned, PatchVice scans it.
2. Read the rows. Select a row to see **why** PatchVice offers it, in plain words.
3. Tick what you want. **Select recommended** ticks critical and recommended updates, **Select none** clears the ticks. Optional updates and updates in the state Unknown are never ticked for you. The line next to the buttons says how many are ticked and how much will be downloaded.
4. Press **Install selected**. PatchVice shows the list, the size and, for a BIOS, extra steps (see below), and asks you to confirm.
5. Watch the progress. Each update goes through Waiting, Downloading, Checking, Installing and Done. **Cancel** stops after the current update.

![An install in progress: each update waiting, installing or done](images/patchvice-install.png)

**The order.** Drivers first, then firmware, software and docks, and the BIOS last. An update that needs another one waits for it.

**An update that PatchVice cannot check** shows **Can't check** and has a grey box. The tooltip says why: "PatchVice cannot tell what is installed, so it does not install this for you." When the vendor gives a page for the update, its details have **Open the vendor's page**. Read it and install by hand if you need the update.

![An update that PatchVice cannot check: the grey box, the reason and the link to the vendor's page](images/patchvice-cantcheck.png)

For SSD firmware you can also see: "This is the PC maker's package, and the drive in this PC is a <drive>. Use the drive maker's own tool for its firmware." The package names no drive, and your drive is from another maker than the PC, so use that maker's tool.

**Show up to date and not for this PC** adds the rows that are not offered, each with its reason, so you can see why something is missing. The search box filters by name.

**Export CSV** saves the list of updates to a CSV file, for a ticket or a spreadsheet.

**A pause.** When your administrator has [paused all updates](CENTRAL.md#pause-all-updates), a bar says so and gives the reason. You can still install by hand. Check with your administrator before you do.

**Pending restart.** If a restart is waiting on the PC, PatchVice stops the run and asks you to restart first, because installing on top of a pending restart can fail. PatchVice never restarts the PC by itself.

### A BIOS update

A BIOS update restarts the PC to finish, and a failed one can leave a PC that does not start. PatchVice takes these steps:

1. **AC power.** The PC must be on AC power with at least 30 percent battery. Plug it in. (Settings > Updates for this PC has **Allow on battery**, off by default, and the policy `RequireAcPower` forbids it.)
2. **Confirm.** Tick **I understand the PC restarts to finish the BIOS update; keep it plugged in**.
3. **BIOS password.** If the BIOS has a password, type it. For HP, choose the `.bin` file that HP's password tool made. The password is used for this update only and is never saved or logged. Leave it empty if there is none.
4. **BitLocker** is suspended for two restarts, so the PC does not ask for the recovery key afterwards, and turns on again by itself. If BitLocker cannot be suspended, the BIOS update does not start. (Settings > Updates for this PC has **Suspend BitLocker**, on by default.)
5. **Restart.** When the update is done, restart the PC when it suits you. Some BIOS updates finish during the restart, and the screen shows the progress.

## Drivers

![Drivers: every driver on this PC, with the ones that have a newer version marked](images/patchvice-drivers.png)

Every driver installed on this PC, with its class, provider, version, date, INF and hardware id. The ones the vendor has a newer version of are marked and show the new version. **Only with an update** filters to those. **Show the update** jumps to the row on the Updates page. **Copy rows** and **Export CSV** take the list out, for a ticket or a spreadsheet.

If a driver you expected is not marked, see [Unknown states](#unknown-states) below: PatchVice compares versions only when it can be sure what it compares.

## Software

The vendor's own software and utilities for this PC (for example the maker's update tool, a dock manager or a power utility) with the installed version, the new version, size, status and the reason, and below it the apps installed on the PC with version and publisher. **Export apps to CSV** saves the list. Updates for other software through winget are planned.

## History

![History: what was installed, when, and how it ended](images/patchvice-history.png)

What PatchVice installed on this PC, newest first, with the versions, the result and a note: **Installed**, **Installed, restart needed**, **Failed**, **Cancelled** or **Skipped**. **Only problems and restarts** filters the list. **Open the log** opens the log of the selected install, **Open in LogVice** opens it in [LogVice](https://github.com/Baldissera88/LogVice), **Copy for ticket** and **Export CSV** take the lines out. The history is a file in `%ProgramData%\PatchVice`, shared by every user of the PC.

## Fleet

![Fleet: Intune devices by vendor and model, with BIOS versions in use and the newest BIOS](images/patchvice-fleet.png)

For administrators. **Fleet** reads Intune and shows your Windows devices by vendor and model. It only reads. The first use asks you to sign in to Microsoft Entra ID in your browser, see [Microsoft Graph permissions](../README.md#microsoft-graph-permissions).

### Devices by model

1. Open **Fleet** and sign in. PatchVice reads the Windows devices of Intune and the BIOS version each reports. The BIOS versions are kept on this PC for a day, so the next read is fast. **Read again** reads Intune again.
2. The counts show devices, models, how many are **Behind**, **Up to date**, and **Unknown or not checked**.
3. Select a model, choose the **Windows** version, and press **Find the newest BIOS**. The newest BIOS comes from the vendor catalog: Lenovo by machine type, HP by platform name, and Dell by a system id that you type once (Intune does not tell it). **System id...** asks for it, and the id is found on the PC with `(Get-CimInstance Win32_ComputerSystem).SystemSKUNumber`.
4. **Find for all models** does it for every model in the list.
5. Select a model to see its devices below: name, serial number, user, BIOS, last sync and status.
6. **Make a BIOS app** and **Driver pack** jump to Packages with the model filled in. **Export models...** and **Export all devices...** save CSV files.

### Driver approvals

![Driver approvals: Windows Update for Business driver update profiles](images/patchvice-approvals.png)

Windows Update for Business can offer drivers and firmware to your devices. A **driver update profile** with **manual approval** waits until you approve each driver; a profile with **automatic approval** approves them after a wait.

1. Open the tab **Driver approvals**. PatchVice lists the profiles, how many new drivers each has, how many devices, and when the inventory was synced. **Sync inventory** asks Intune to refresh it.
2. Select a profile. The drivers it offers are listed below with version, maker, class, release date, number of devices, kind (Recommended or Other) and status (Needs review, Approved, Declined, Paused).
3. Filter, or press **Select the ones to review**. Choose a **Start on** date, and press **Approve**, **Decline** or **Pause**.

Approving drivers changes what your devices get, so try a pilot profile first. This needs the permission `DeviceManagementConfiguration.ReadWrite.All`.

### Security

![Fleet, Security: the advisories and how many PCs may be exposed, at most](images/patchvice-fleet-security.png)

The tab **Security** shows each advisory with how many PCs may be exposed, at most, known exploited first. See [Security advisories](#security-advisories). **Smart updates** has a column **BIOS settings** with the number of settings that differ from the policy.

### Smart updates in Fleet

![Fleet, Smart updates: the status of every PC](images/patchvice-fleet-smart.png)

The tab **Smart updates** shows the status of every PC. **Source** says where it comes from: **Intune remediation** (sign in to Intune) or, when a central store is set, **Central store** (no Intune sign-in needed). The tab **Holds** is described in [Fleet holds](#fleet-holds).

## Central

For administrators who have set up a [central store](CENTRAL.md): **Central** in the group Administrators. The card **Central store** shows the store and your role (admin, operator or reader), with **Sign in** or **Switch account** (Azure), **Read again** and **Change the store...**. The tabs:

| Tab | What you do there |
|---|---|
| **Devices** | See every PC that reports, filter and search, **Export...**, look at one PC, **Open in Remote PC**, **Remove the report** |
| **Rollout** | See how each update goes out, ring by ring, and make a **Customer report...** |
| **Approvals** | Approve or withdraw updates when you use approve first |
| **Holds** | Hold, release or pin updates that failed, and **Save to the store** |
| **Settings** | Smart updates settings for all PCs or for groups of PCs |
| **Alerts** | Messages to Teams or by e-mail about failures, holds, pauses, silent PCs and approvals |
| **Setup** | The roles, the set-up script and the policy values |

**Pause all updates...** in the card **Central store** stops Smart updates and the restarts of PatchVice on the PCs that read the hold list, until you choose **Resume...** or the end time passes. Without a store, **Set up a central store...** is a guide in six steps.

The whole story, with set-up, is in [CENTRAL.md](CENTRAL.md).

![Central, Devices](images/patchvice-central-devices.png)

## Remote PC

**Remote PC** in the group Administrators shows the Smart updates of another PC on your network. It only reads, over the administrative share of that PC (`\\PC-0123\C$`). You need to be an administrator on it.

![Remote PC: what waits on another PC and why](images/patchvice-remote.png)

1. Type the name in **Computer name** and press **Connect**. If access is refused, **Use another account** opens the Windows sign-in box. PatchVice never saves that password.
2. The page shows **Restart pending**, **What waits and why**, **Installed recently**, **Health check**, **Other update tools on that PC**, **History** and **Log of PatchVice Service**.
3. **Export the plan (CSV)** and **Export the status (JSON)** save them.
4. **Check now** asks PatchVice Service on that PC to start one run. You confirm it first. The mode of that PC decides whether anything installs. A request within 5 minutes of the last one, or while a run is going, is not started.

**Check now** is not available when the other PC has a PatchVice older than 1.5, has no PatchVice Service log (for example a PC with scheduled tasks only), cannot be read, or your own PC has the policy `ReadOnly`.

At the bottom, **System drive of remote PCs** is `C:` unless your PCs use another letter. A status older than 7 days is marked. Smart updates off on the other PC still shows the history and the log.

## Packages

![Packages: a BIOS app for Intune, built as an .intunewin file](images/patchvice-packages.png)

For administrators. The tabs make something you deploy. A tab **Provisioning app for Intune** builds the app for `/provision`, see [Provisioning](#provisioning).

### BIOS app for Intune

Makes a Win32 app that installs one BIOS on one model.

1. **Choose the BIOS.** Pick the vendor, the model (or type the system id; several models can share a package, so separate ids with commas), and the Windows version, and press **Load the BIOS list**. Select the version you want. PatchVice shows version, date, size and severity.
2. **BIOS password.** Choose whether the PCs have a BIOS password and give the password file: for Dell a plain text file that is put inside the package, for HP the `.bin` file that HP's tool makes.
3. **Build package.** PatchVice downloads the vendor file, checks it against the vendor's checksum and builds the package folder with `Install-PatchViceBios.ps1`, `Uninstall-PatchViceBios.ps1`, `Detect-PatchViceBios.ps1`, `Requirement-PatchViceModel.ps1` and a `README.txt`, then packs it as an `.intunewin` file. The package installs only on the model that matches the system id, only on AC power, suspends BitLocker when needed and asks Intune for the restart. Detection is the BIOS version, and the return codes are 0 and 1707 success, 3010 soft restart, 1641 hard restart and 1618 retry.
4. **Publish to Intune** (optional). Check the app name and description, and **Publish to Intune**. The app is created with its content, detection and requirement. **Assign the app** is optional: without an assignment the app is in Intune but nobody receives it. A Required assignment flashes the BIOS on every matching PC, so start with a small pilot group. Read only mode, `DisableBiosUpdates` and `DisableGraphSignIn` stop publishing. You can still build the package and hand the `.intunewin` to someone who may publish it.

### Driver pack for OS deployment

For Configuration Manager OSD or an Intune task: the vendor's driver pack for a model, unpacked.

1. Pick the vendor, type the model or system id (for example `Latitude 7440`, `EliteBook 840 G10`, `ThinkPad T14 Gen 4` or `0BDA`, `8B41`, `21HD`), choose Windows, and press **Find driver packs**.
2. Select a pack, choose the **Export to** folder, and press **Download and unpack**. PatchVice checks the download against the vendor's checksum, then unpacks it to `<folder>\DriverPacks\<vendor>\<model>\<Windows>\<version>`.
3. Use the scripts it writes: `Import-PatchViceDriverPack.ps1` imports the drivers into Configuration Manager as a driver package (or a standard package for a DISM step), `Install-Drivers.ps1` installs them with `pnputil` from Intune or a task sequence step, and the README gives the DISM command for a task sequence.

### Remediation scripts

Choose which kinds to handle (Drivers, Firmware, Vendor software, Docks, and BIOS, which is off) and the least severe update to install (Critical only, Recommended and critical, or All). The page shows four scripts that follow your choice, and **Save the scripts to a folder** writes them:

| Script | For |
|---|---|
| `Detect-PatchViceUpdates.ps1` | Intune detection. Exits 1 when updates are available |
| `Remediate-PatchViceUpdates.ps1` | Intune remediation. Installs them, never restarts, exits 0 when done and 1 when it failed |
| `Discover-PatchViceUpdates.ps1` | A Configuration Manager configuration item, data type Boolean. Writes True when nothing is available |
| The same remediation script | The remediation of the noncompliant setting of the configuration item |

PatchVice has to be installed on the PCs, for example with the MSI as a Win32 app. Run both scripts as the system account, with the 64-bit PowerShell.

**Other update tools.** The card **Other update tools** on the same tab has a ready pair of Intune remediation scripts. **Save these two scripts to a folder...** writes them:

| Script | For |
|---|---|
| `Detect-PatchViceOtherUpdateTools.ps1` | Intune detection. Reports the tools that also update drivers or BIOS, and exits 1 when it finds one. Changes nothing |
| `Remediate-PatchViceOtherUpdateTools.ps1` | Intune remediation. Disables the update tasks of the tools you switch on at the top of the script. As delivered it changes nothing |

The pair does not follow the choices of kinds and severity, and PatchVice does not have to be installed. The switches and the limits are in [Scripts for other update tools](SMART-UPDATES.md#scripts-for-other-update-tools).

### Smart updates rollout

The tab **Smart updates rollout** saves the scripts, ring `.reg` files, ADMX and ConfigMgr MOF, see [Roll out with Intune](SMART-UPDATES.md#roll-out-with-intune).

**Ring settings as Intune policy** (the card on the same tab) makes one configuration profile for each ring in Intune, so you do not import the files by hand:

1. Press **Publish to Intune...**. A preview lists what will be created or changed. Nothing is sent until you press **Continue...** and then **Publish**.
2. Press **Assign to a group...**, choose the profile, find the group (or paste its object id), and press **Assign**. Nothing is assigned before you do this. PatchVice assigns a ring profile only when it has no assignments. Add further groups in Intune.

The profiles are called **PatchVice Smart updates - Pilot**, **- Early** and **- Broad**, and carry a mark in their description. PatchVice changes only profiles with its mark and never deletes one. A profile with the same name but without the mark is left alone, and that ring is not published. Settings that you added by hand to a marked profile are removed at the next publish; the preview says so. When a profile changed after the preview, publishing stops with "changed since the preview"; look at the new preview and publish again. It needs the permission `DeviceManagementConfiguration.ReadWrite.All`, and the group search needs **Look up groups** in Settings. Read only mode and the demo publish nothing.

These profiles set Smart updates settings, so PCs that get them ignore [central settings](CENTRAL.md#central-settings).

## Smart updates

![Smart updates: what waits and why, the next restart window and the health check](images/patchvice-smart.png)

Smart updates let PatchVice keep this PC current by itself, without a restart every day. Updates that need no restart install when you are not disturbed. Updates that need a restart (a BIOS, firmware, some drivers) are collected and installed in one **restart window**, and you choose when to restart. After the restart PatchVice checks that no device stopped working, and holds an update that broke one. The rules are in [SMART-UPDATES.md](SMART-UPDATES.md).

### Turn it on

- **On this PC, without a policy.** Start PatchVice as administrator, open **Smart updates** and press **Turn on**. PatchVice makes its scheduled tasks and keeps your settings in `HKLM\SOFTWARE\PatchVice\SmartSettings`. **Run now** starts a run at once.
- **By policy.** Import `PatchVice.admx` and set **Turn on Smart updates** in PatchVice > Smart updates. The page then shows the values read only. A policy always wins over the local settings.
- **With the MSI.** `msiexec /i PatchVice.msi SMARTUPDATES=1 /qn` makes the tasks. `PatchVice.exe /register` does the same.

### Settings set by a policy

When a policy sets the values, the page is read only. The bar at the top names the settings that are set ("Set by policy: ...") and says where the policies are: `HKLM\SOFTWARE\Policies\PatchVice\Smart`, set by Group Policy or Intune. A value that is set only for the user is shown with its `HKCU` path. If you expect no policy, look there for values that were left behind. **Copy the policy values** copies the names and values for a ticket. Addresses are copied without what follows the question mark.

![Smart updates set by a policy: the bar names the settings and where the policies are](images/patchvice-smart-policy.png)

### What waits and why

Each row says what its date is: "next window Wed 30 Dec 17:00" for an update that waits for the restart window, "waits until Fri 25 Dec" for the ring wait, and "tries again Thu 24 Dec" after a failed install. The line under the name also says when the update was released ("Released 2 Dec.").

### PatchVice on this PC

This card shows the versions of the installed PatchVice, the agent and the tray notifier. In the first two minutes after PatchVice Service, the PC or your session starts, a tray notifier that is not seen yet says **Starting**. For ten minutes after an update, a part that still runs the earlier version says **Updating**. Neither needs anything from you.

### Rings

A ring says how long to wait after the vendor's release date. Put a few PCs in Pilot and Early, so a bad update shows up there before it reaches everyone.

| Ring | Drivers | Firmware | BIOS | Software |
|---|---|---|---|---|
| Pilot | 0 | 0 | 0 | 0 |
| Early | 3 | 7 | 14 | 3 |
| Broad | 7 | 14 | 30 | 7 |

The numbers are days. Each can be set by policy (`WaitDriverDays` and the others). `CriticalSkipsWait` lets critical updates go at once. `Hold` stops an update everywhere.

### The restart window

| Wish | Settings |
|---|---|
| Every Wednesday at 17:00 (the default) | Weekly, Wednesday, 17:00 |
| Every day at 18:00 | Daily, 18:00 |
| The second Wednesday of the month, the day after Patch Tuesday | Monthly, Wednesday, second, 17:00 (`RestartSchedule` Monthly, `MonthlyWeek` 2, `RestartDay` Wednesday, `RestartEveryDays` 28) |
| The last Friday of the month at 06:30 | Monthly, Friday, last, 06:30 |

PatchVice restarts the PC for updates at most once in `RestartEveryDays` days. When Windows needs a restart anyway, the updates that need one are installed at once and share that restart.

### What users see

![The notice that asks for a restart](images/patchvice-notice.png)

- A tray icon. Rest the mouse on it to see one line: what waits and the next window, a pause with its end, what Report only found, or when the PC must restart. The line is renewed once a minute.
- A small card when a restart is needed: **Restart now**, **Restart tonight** (22:00 unless changed) or **Remind me later**. The tray menu has the same choices and works with the keyboard (Windows+B, then the menu key).
- A countdown of 15 minutes with a last **Restart now** when the deadline (48 hours after the install, by default) is near.
- Nothing appears and nothing installs during a call, a presentation or a full-screen app. A restart never comes in a call or a presentation, unless the deadline passed more than 72 hours ago (`DeadlineGraceHours`).
- After the deadline the countdown has **Postpone 1 hour**, once for each waiting restart.
- On a PC that several people are signed in to, **Restart now** and **Restart tonight** are refused, and the card says: "Another user is signed in on this PC, so PatchVice can't restart it now. It restarts at the deadline, outside active hours." **Remind me later** works for everyone.
- The full list of when PatchVice restarts a PC, and what stops it, is in [When does PatchVice restart a PC?](SMART-UPDATES.md#when-does-patchvice-restart-a-pc).

### Troubleshooting

**Why does an update wait?** The Smart updates page lists each update with the reason. The reasons:

| Reason on the page | Meaning |
|---|---|
| On hold | An administrator's `Hold`, or a hold on this PC after the health check found a problem |
| Paused by your administrator | A [pause of all updates](CENTRAL.md#pause-all-updates). PatchVice does not restart the PC either |
| Not part of Smart updates | The kind is not in the `Kinds` policy, or it is a BIOS and BIOS updates are off |
| Optional | Optional updates are left out unless `IncludeOptional` is on |
| Waiting period | The ring's wait after the release date is not over. The page shows the date |
| Restart window | It needs a restart and waits for the next window |
| Waits for a quiet moment | A driver that can blank the screen or drop a call waits until nobody is signed in, the session is locked or idle, or the window |
| You are busy | A call, a presentation or a full-screen app |
| Needs AC power | A BIOS or firmware update, or a battery under the limit |
| Metered connection | The download is bigger than `MeteredMaxMB` |
| Restart pending | A restart is already needed. It goes in the next window |
| Needs a decision | PatchVice is not sure it fits this PC. Decide on the Updates page |
| Failed, tries again | The install failed. It tries again after 1, 2 and 4 days, three times at most |
| Waits for approval | [Approve first](CENTRAL.md#approve-first) is on and nobody has approved it yet, or the approval list cannot be read |

**Reports and export.** **Open the reports folder** opens the daily reports this PC has kept (30 days), and **Export the plan** saves what waits and why as a CSV file.

**Set centrally.** A value marked "Set centrally (group Office)" comes from your administrator's [central settings](CENTRAL.md#central-settings) and cannot be changed here. When the page says that the central settings could not be read and this PC only reports, nothing is installed and nothing restarts until they can be read again.

**The restart did not happen.** Open the page: it shows the restart deadline, and after the deadline why the restart waits (see **Why didn't my PC restart?** below). PatchVice does not restart in a call or a presentation, and it asks for an automatic restart at most once in 12 hours. A restart tonight that was missed by more than 60 minutes (the PC was asleep) is dropped, and you are asked again. Check that the task `\PatchVice\Smart updates notices` exists (`PatchVice.exe /smartstatus`) and that the icon is in the tray.

**Why didn't my PC restart?** After the deadline the Smart updates page, the card, `PatchVice.exe /smartstatus` and the status value `ForceHeld` (`ForceHeldBecause` in `status.json`) say what holds a forced restart. The texts and what to do:

| Text | Meaning | What to do |
|---|---|---|
| The deadline has passed. PatchVice restarts the PC outside your active hours (8:00-17:00). | Active hours are followed. The hours come from Group Policy, MDM or the user's own Windows Update setting | Nothing. It restarts after the active hours, or at the latest 72 hours after the deadline. To restart in active hours, set `ForceOutsideActiveHoursOnly` to 0 |
| PatchVice could not tell the signed-in user about the restart (the notice program is not running for them). It waits. | `\PatchVice\Smart updates notices` does not run in that session, so there is no proof the user was told | Check the task with `PatchVice.exe /smartstatus`. Register it again with `/register` |
| The signed-in user has not been told enough yet (1 of 2 notices seen). PatchVice waits. | A notice counts when it was on screen 5 seconds with the PC unlocked and used in the last 5 minutes | Nothing. Lower `MinNoticesBeforeForce` if you want fewer |
| The first notice was shown less than 24 hours ago. PatchVice waits. | `MinNoticeHoursBeforeForce` | Nothing, or lower it |
| You are working. PatchVice restarts the PC at the next quiet moment. | Typing or mouse use in the last 2 minutes (`ActiveInputMinutes`) | Nothing |
| PatchVice cannot tell whether you are working. It restarts the PC at the next quiet moment. | The notice program does not answer, so idle time is not known | Check that the notice program runs for the user |
| You postponed the restart until 14:05. | The user pressed Postpone 1 hour. It is once for each waiting restart | Nothing |
| The status that the notice program reads could not be updated, so the user cannot see the countdown. PatchVice tries again next run. | `status.json` could not be written or read back | Check the permissions of `%ProgramData%\PatchVice\Smart`, then press **Run now** |
| The restart waits: a call or presentation is going on. | The microphone or camera is in use, someone presents or an app is full screen | Nothing. It waits up to 72 hours past the deadline |
| Windows was already asked to restart at 09:12. PatchVice does not ask again so soon. | At most one automatic restart in 12 hours | Nothing |

Other reasons for no restart: Smart updates are in **Report only** (the status says so, and nothing is installed or restarted), `RestartEnforcement` is **Remind** (the user gets an hourly notice and the status says Overdue), another user is signed in (Restart now and Restart tonight are refused), or the user stopped the countdown from the tray menu. A `SmartMode` that PatchVice cannot read (a typo such as `Onn`) counts as Report only.

**Other update tools.** The Smart updates page (Other update tools on this PC), Home, `PatchVice.exe /smartstatus`, the status values `Conflicts` and `ConflictCount`, the PV1 line (`conflicts=`) and the Fleet column name the tools that also install drivers or firmware on the PC. Two sources fight: one replaces what the other installed, and both can ask for a restart. For each one, turn it off:

| Tool | What to change |
|---|---|
| Windows Update drivers | Turn on **Do not include drivers with Windows quality updates** (Intune: Settings catalog > Windows Update for Business; Group Policy: Windows Update > Manage updates offered from Windows Update) |
| Dell Command \| Update | Set it to manual updates: `dcu-cli /configure -scheduleManual` |
| HP Support Assistant | Turn off automatic updates in its Settings > Updates, or remove it |
| HP Image Assistant | Remove the scheduled task, and the script or package that makes it |
| Lenovo Commercial Vantage | Turn off automatic updates in its policy (`HKLM\SOFTWARE\Policies\Lenovo\Commercial Vantage`) or its settings |
| Lenovo System Update | Remove its scheduled task, or uninstall it |
| Lenovo Thin Installer | Remove the scheduled task that runs ThinInstaller |

For many PCs, **Packages > Remediation scripts** has a [script pair](SMART-UPDATES.md#scripts-for-other-update-tools) that reports these tools and can disable their update tasks.

The finding goes away at the next run. Policy `WarnUpdateSourceConflicts` = 0 turns the check off (only 0 does).

**An update is held.** The health check found a device with a problem after the update and holds the update on this PC. Fix or remove the cause, then press **Release holds on this PC** under Health check (it names the held updates), or run `PatchVice.exe /smartreset holds` as administrator. The update is installed again when its turn comes.

**Status values** (`HKLM\SOFTWARE\PatchVice\Smart`, also `status.json`):

| Value | Meaning |
|---|---|
| `Enabled` | 1 when Smart updates are on |
| `Ring`, `Schedule` | The ring and the restart schedule |
| `Waiting`, `Installed`, `Held` | Updates that wait, were installed in the last run, and are held |
| `RestartPending`, `RestartDeadline` | 1 when a restart is waiting, and by when |
| `Mode` | `On`, `ReportOnly` or `Off` |
| `ForceHeld` | Why a forced restart waits, in words. Empty when nothing holds it |
| `BlockedVendorRestarts` | Restarts by vendor installers that PatchVice stopped in the last 30 days |
| `Conflicts`, `ConflictCount` | The other update tools found on this PC, and how many |
| `HealthProblems`, `LastHealthText` | Findings of the last 7 days whose update is still held on this PC, and the last one in words |
| `LastRun`, `LastError`, `Summary` | When it ran, what went wrong, and a sentence of what it did |

For many PCs, see [Roll out with Intune](SMART-UPDATES.md#roll-out-with-intune) and [Roll out with ConfigMgr](SMART-UPDATES.md#roll-out-with-configmgr). **Fleet > Smart updates** shows the status of every PC, and **Packages > Smart updates** makes the scripts and files.

![Packages, Smart updates](images/patchvice-smart-rollout.png)

## Security advisories

PatchVice reads the update notes of Dell, HP and Lenovo and the advisories Intel publishes. An update that mentions a CVE shows a red or amber chip on the Updates page with the id, the score and a red mark when CISA lists it as known exploited. The details have a **Security** block with links (https only) that open in your browser, and **Copy details** includes the same lines.

- **Mentions** means the vendor's notes name it. **Fixes** means Intel's advisory says this version fixes it: same part, same family, and a version above the one that is installed.
- The lookups use https to `www.cisa.gov`, `raw.githubusercontent.com` and `api.github.com`, and are kept for 24 hours (CVE scores 7 days). When they fail, the scan still finishes and shows only the mentions. Behind a proxy, allow the three hosts.
- On the command line, `/scan` adds `- Mentions CVE-...` or `- Fixes INTEL-SA-...` to an available update, and the JSON has an `advisories` list for each update.
- Turn it all off with the policy `Advisories`, or only the lookups with `AdvisoryOnline`.
- **Smart updates.** With the policy `SecurityFixesSkipWait`, a fix for a known exploited problem, or with a score of `SecuritySkipWaitCvss` (9 by default) or more, does not wait for its ring. A BIOS still waits as long as the Early ring. Holds, deadlines and the restart rules stay as they are, and the plan on the Smart updates page says "Security fix (CVE-..., known exploited)".
- **Fleet.** The **Security** tab shows each advisory with how many PCs are exposed, **at most**, known exploited first. The catalogs only carry the newest BIOS, so the first fixed version is not known; "at most" means a PC may be safe already, never the other way round. It uses the BIOS versions that this PC has seen, and **Export** saves a CSV.

## BIOS settings

![BIOS settings: the BIOS of this PC against the values of the policy](images/patchvice-bios-settings.png)

**BIOS settings** shows the BIOS of this PC (Dell, HP and Lenovo) against the values your administrator set by policy under `HKLM\SOFTWARE\Policies\PatchVice\BiosSettings`: Secure Boot, virtualization, VT-d, Kernel DMA protection, USB and network boot, Wake on LAN and Thunderbolt security. Each line says OK, Differs, or why it cannot be read or changed.

1. Open **BIOS settings** as administrator. When the BIOS asks for a password, type it in the masked field, or set `BiosPasswordFile` to a text file that only SYSTEM and administrators can read.
2. Press **Apply at next restart** and confirm. PatchVice suspends BitLocker for one restart and writes the settings. They take effect after a restart; PatchVice does not restart the PC.
3. With the policy `BiosSettingsEnforce` = 1, PatchVice writes them by itself right before a restart that it makes anyway (the restart window, or the end of provisioning), and the plan on the Smart updates page says "BIOS settings: 2 changes at the next restart". They never cause an extra restart: when only BIOS settings are waiting, they ride the next restart window. A failed write is logged and never stops the restart.

PatchVice never changes the TPM, the BIOS password or the boot order, turns Secure Boot on only when the PC starts in UEFI mode, never writes a value the BIOS does not list, and leaves an HP PC with Sure Admin alone. After a wrong password it stops, because a BIOS can lock. On the command line:

```powershell
PatchVice.exe /biossettings [/json]                       # exit 0 as wanted, 1 some differ, 2 failed, 4 no interface
PatchVice.exe /biossettings /apply /confirm [/biospassword-file <file>]   # administrator; exit 3010 when written
```

With a policy, the Smart updates line of a PC has `bios=<n>` (the settings that differ) and Fleet shows it in the column **BIOS settings**.

## Secure Boot certificates

The certificates in your PC's firmware that start Windows expire in 2026 (June and October). Windows replaces them in steps: the KEK and DB certificates, then the boot manager. PatchVice shows where this PC stands: a card on **Home** when it is not done, a section on **BIOS settings**, and `PatchVice.exe /secureboot [/json]`.

| Status | What it means | What to do |
|---|---|---|
| Updated | The 2023 certificates are in place | Nothing |
| In progress | Windows is adding them | Restart the PC |
| Needs BIOS | The firmware cannot take the new KEK before a BIOS update | Install the BIOS update (PatchVice names it), then the steps can finish |
| Not started | Nothing has been requested yet | Windows adds them with its updates, or use the policy below |
| Task missing | The Windows task `Secure-Boot-Update` is missing or off | Turn it on again, or install the latest Windows update |
| Error | Windows reported an error | Install the latest Windows and BIOS updates |
| Secure Boot off, Legacy BIOS | Not applicable | Nothing |

The policy `SecureBootCertUpdate` (off by default) lets Smart updates start the Windows update of the certificates on a PC where nothing has been set, right before a restart that PatchVice makes anyway, with BitLocker suspended for that restart. It never touches a PC where Intune or a group policy sets `AvailableUpdates`, or that has `HighConfidenceOptOut`. A BIOS that a PC needs for the certificates counts as a security fix for `SecurityFixesSkipWait` (reason "Secure Boot certificates"). With Smart updates the status line has `sbc=` and Fleet has a column and a count. Policy `SecureBootCertCheck` = 0 turns the reading off.

## Provisioning

`PatchVice.exe /provision` brings a new PC current while Windows is being set up, so the user gets it with the newest BIOS, firmware and drivers. It runs without notices and questions, installs the drivers first and the BIOS last, and never restarts the PC: it returns 3010 and Intune or the task sequence restarts.

```powershell
PatchVice.exe /provision [/kind bios,driver,firmware,dock,software] [/nobios] [/timeout <minutes>] [/maxsize <MB>] [/log <file>]
```

- The kinds are BIOS, driver, firmware and dock; software only when `/kind` names it. A BIOS or firmware update waits for a restart that is already pending (unless the PC started less than 10 minutes ago), and one that cannot run for lack of power is skipped, not failed. A package that restarts the PC itself is skipped and left to Smart updates.
- Network drivers come after the other drivers and docks, and before firmware and BIOS. PatchVice then waits up to 3 minutes for the network to come back.
- The time budget (30 minutes, `ProvisionTimeoutMinutes`) and the size of one item (1024 MB, `ProvisionMaxItemMB`) can be changed on the command line or by policy. When the time is used, the rest is skipped.
- Exit codes: `0` done or partly done, or an unsupported make (a log line, so the setup does not fail); `3010` a restart is needed; `1` the installer of a BIOS or firmware update ran and failed, or no administrator rights (one that never ran, for example because the download failed, is skipped and does not stop the setup); `4` Windows PE.
- The result is in `HKLM\SOFTWARE\PatchVice\Provision` (`Result`, `Installed`, `Failed`, `Skipped`, `Duration`, `Context`), and the log (CMTrace) is `PatchVice-Provision.log` in `%ProgramData%\Microsoft\IntuneManagementExtension\Logs`, else in `%ProgramData%\PatchVice\Logs`. Open it in LogVice. When `BiosSettingsEnforce` is 1, the BIOS settings are written before the restart is asked for.

### Autopilot: a blocking app in the Enrollment Status Page

1. Open **Packages > Provisioning app for Intune**, build the app and publish it. It uses the install command `powershell.exe -ExecutionPolicy Bypass -NoProfile -File Install-PatchViceProvision.ps1`, runs as System in 64 bit, maps `0` to success, `3010` to a soft restart and everything else to failed, and has a detection script on the registry key above.
2. Assign the app **Required** to a device group (the group your Autopilot devices join) or to All devices. User assignments are not installed in the device phase.
3. In the Intune admin center, Devices, Enrollment, Windows enrollment, open the Enrollment Status Page profile. Turn on **Show app and profile configuration progress** and under **Block device use until these required apps are installed** choose **Selected** and the app.
4. Set **Show an error when installation takes longer than the specified number of minutes** higher than the run time of the app (60 by default; the app takes the time budget plus downloads, 30 minutes by default).
5. The restart (3010) is done at the end of the device phase. Try a BIOS update with a pilot group first.

### The MSI during Autopilot

You can install `PatchVice.msi` during the Enrollment Status Page too, and assign the Smart updates policy at the same time. Smart updates wait until Windows is set up, and 10 minutes more. Until then the agent installs nothing and does not restart the PC, and **Check now** waits as well. This covers:

- the first setup of Windows (OOBE), also on a PC that lies in stock after pre-provisioning
- the device phase and the account phase of the Enrollment Status Page
- a Configuration Manager task sequence

Windows can keep "not done" in the registry after a page that failed or timed out. Such a trace holds Smart updates for 8 hours at most. `Service.log` says why they wait and when they start.

So use both: the provisioning app for the updates before the user gets the PC, and the MSI for everything after.

### Configuration Manager task sequence

Add a package with `PatchVice.exe`, and after the Windows setup step add **Run Command Line** with `PatchVice.exe /provision` and the success codes `0 3010`. Add a **Restart Computer** step after it with the condition: task sequence variable `SMSTSRebootRequested` equals `True`. The step must run in the full Windows part: in Windows PE it exits with 4. The Packages tab shows the same text.

What `/provision` leaves over is installed later by Smart updates.

## Roll back a driver

When PatchVice installs a driver, dock or firmware package, it first notes the driver the device has, and copies it to `%ProgramData%\PatchVice\DriverBackup` (administrators only, 2048 MB in all, the oldest are deleted first; policies `DriverBackup` and `DriverBackupMaxMB`).

1. On the **History** page, select the install and press **Roll back**. PatchVice asks first.
2. Or, as administrator: `PatchVice.exe /rollback /list` shows the installs that can be rolled back, and `PatchVice.exe /rollback <id> /confirm` does it. Without `/confirm` nothing changes.
3. The earlier driver goes back on **that device only**, the history gets a **Rolled back** line, the update is **held** on this PC so Smart updates does not install it again (release it with `/smartreset holds`), and PatchVice says when a restart is needed.

An install from before 1.3 has no note and cannot be rolled back. A device added later may still take the newer driver. With the policy **AutoRollback** (off by default), the Smart updates agent does this by itself when the health check finds a device with a new problem after an install; it is logged and shown in the status. Rolling back is the one case in which PatchVice installs an older version, and only by a confirmation or this policy.

## Service and tray

The MSI installs **PatchVice Service** (`PatchViceSvc.exe`, "PatchVice Service" in Services, delayed automatic start). It takes the place of the two scheduled tasks of Smart updates: it runs the agent on the schedule (a random time between 10:00 and 15:00, 5 minutes after the PC starts, every 2 hours and after the PC wakes) and starts the PatchVice tray icon for every signed-in user, at sign-in and unlock, and, when the icon is locked (LockTray), again within a minute if it ends (at most 3 times an hour). On Windows Server and multi-session PCs it starts the icon only at sign-in.

- The log is `C:\ProgramData\PatchVice\Logs\Service.log`. If the service stops, Windows starts it again after a minute.
- On a PC with the service, **Smart updates** says that the service runs Smart updates and makes no tasks, and **Run now** asks the service. `/register` does nothing and removes old tasks; `/serviceconfig` (administrator, run by the MSI) sets the service options.
- The tray and the service talk over a named pipe that only signed-in users and administrators can open. A user's choice (Restart now, tonight, later) goes the same way, and the status and choice files still work when the pipe does not.
- **LockTray.** On managed PCs the icon menu has no Exit and shows a disabled line "Managed by your organization". It is on by default when Smart updates are set by policy; set `LockTray` to 0 or 1 to decide. The service starts a locked icon again within a minute if it ends; an unlocked icon that the user exits stays closed until the next sign-in or unlock. **ServiceTray** = 0 stops the service from starting the icon.
- The portable `PatchVice.exe` has no service: it uses `/register` and the tasks.

## Fleet holds

An update that fails on the Pilot and Early PCs is held for everyone, so the Broad ring never gets it.

1. Make the status remediation current (the script of 1.4 reports `hf=` and `hi=`) and roll Smart updates out in rings.
2. Open **Fleet**, the **Smart updates** tab, read the status, then open the **Holds** tab.
3. Each row is an update with the PCs that tried it and the PCs where it failed, by ring. Held rows are red: an update is held when it failed on at least `AutoHoldMinFailures` PCs (2) and `AutoHoldFailRatePercent` percent (10) of the Pilot and Early PCs that tried it. Choose a row and **Hold**, **Release** or **Pin**. These are your own decisions and are kept on your PC.
4. **Save hold feed...** writes `PatchVice-holds.json`. Put it on a share the PCs can read (read access for Domain Computers, write access only for you) or on an https site, and set the policy `HoldFeed` to the address.
5. The PCs read it at every Smart updates run. The plan says "Held by fleet: failed on 3 of 12 Pilot PCs" and the update is not installed. To release an update, **Release** it and save the feed again; a feed that is not refreshed lets its automatic holds end after 14 days. **Copy as policy holds** gives the held updates as text for the `Hold` policy, one a line.

A feed can only add holds and, from 1.6, a [pause of all updates](CENTRAL.md#pause-all-updates); it never makes an update install sooner. Saving the feed keeps the pause that is in the file. If a PC cannot read the feed it uses the last good copy, the Smart status says the feed could not be read, and the run goes on. The holds of that copy stay until the feed can be read again; the age of the copy alone never drops one (`HoldFeedMaxAgeDays`, 14, only changes what the log says).

Scheduled, for example every night from a task on a server:

```powershell
PatchVice.exe /fleetholds /in C:\PatchVice\export /out \\server\share\PatchVice-holds.json
```

`/in` is the exported Smart updates CSV of Fleet, or a folder of exported remediation output. The command uses your decisions from `%LocalAppData%\PatchVice\fleet-holds-overrides.json`; for a task under another account give `/overrides <file>`. Exit 0 is written, 2 is failed (the old feed is left as it was).

## Compare and switch

Use this to show a customer, or to check yourself, what PatchVice finds next to the vendor's own tool.

1. Open **Compare**. It shows which vendor tool is on this PC: Dell Command Update, HP Image Assistant or Lenovo Thin Installer.
2. **Run comparison** (or `PatchVice.exe /compare /run`). The tool is only asked to list, with a 10 minute limit, and never installs. Dell Command Update needs administrator rights to scan; set the policy `CompareHpiaPath` when HP Image Assistant is not in `C:\HPIA`. As administrator, PatchVice runs the vendor tool only from a folder that users cannot change and only when the maker signed it: `C:\HPIA` made in the root of the drive can be changed by every user by default, so put HP Image Assistant under Program Files (or a folder with the same access) and point `CompareHpiaPath` there.
3. Read the rows: **Both**, **Only PatchVice**, **Only the vendor tool** and **Different version**, each with the reason (PatchVice never installs an older version, a detection rule says it is installed, your policy turns it off, the tool's catalog has not got it yet). The summary says, for example, "PatchVice found 14, Dell Command Update found 12: 11 the same, 3 only PatchVice, 1 only Dell Command Update."
4. **Export CSV** and **Export HTML** make a report for the customer; the HTML is one file with no script and no link. On the command line: `/compare /run /csv <file> /html <file>`.

For a demo without the real tool: `PatchVice.exe --demo dell`, `hp` or `lenovo`.

**Switch to PatchVice.** Under "Switch to PatchVice" PatchVice shows how the vendor tool is set and which Smart updates settings match (schedule, kinds, BIOS): copy or save them as a `.reg` file or as policy text. **Turn off vendor updates** disables only the scheduled update tasks of the vendor tools, after a confirmation, and writes down what it changed in `%ProgramData%\PatchVice\Switch\changes.json`; **Undo** puts it back exactly. With the policy `SwitchDisableServices` = 1 it also disables the Dell Client Management Service when Dell Command Update is the scheduler. PatchVice never uninstalls the tool; it shows the uninstall command for you to use. Command line: `/switch /report`, `/switch /apply /confirm` and `/switch /undo`.

## Lenovo detection programs and SSD firmware

Some Lenovo packages have no rule that PatchVice can read; they come with a small program of their own. PatchVice runs that program while scanning, the same way Lenovo System Update does, but only after it checks that the package lists it with a size and a checksum, that it comes from the package folder on `download.lenovo.com`, that it matches the checksum and that Lenovo signed it. It runs without a window, stops after 60 seconds and never runs through a shell. Set the policy `RunVendorDetection` to 0 to stop this; those packages then show Not sure. A reason such as "not signed by Lenovo" or "could not be downloaded" says why a program was not run.

For SSD firmware PatchVice does not need the program: it reads the model and firmware of your drives and shows "Your drive: model, firmware revision". A package for a drive this PC does not have is "Not for this PC", so the same utility no longer shows twice. Drive firmware is never installed without you selecting it. The same drive check is used for Dell and HP (from 1.4.1).

## ADMX for Group Policy and Intune

`PatchVice-ADMX-<version>.zip` has two copies of the same policies. They set the same registry values.

- **Group Policy.** Copy `GPO\PatchVice.admx` and `GPO\en-US\PatchVice.adml` into the Central Store (and its `en-US` folder) and replace the old files. The name of the template never changes and each version holds all earlier policies, so your settings stay. The policies are under **Computer Configuration > Administrative Templates > PatchVice**.
- **Intune.** Import `Intune\PatchVice-1.6.admx` and `Intune\en-US\PatchVice-1.6.adml` under **Devices > Configuration > Import ADMX**. Intune keeps an imported template by its name, so each version has its own (`...PatchVice.v1_6`). Import the new one next to the old one, move your profiles, then delete the old. Intune allows 20 imported ADMX files and only en-US.

The CHANGELOG lists the new policies of each version, so you know when a new import is needed. Version 1.6 adds none, so the templates of 1.5 still fit. The template needs no other ADMX file.

## Command palette and keyboard shortcuts

**Ctrl+K** opens the command palette. Type to find a page, an action (scan, copy for ticket, save the report), a setting or a Help page, and press Enter. The search box in the top bar opens it too.

| Key | Does |
|---|---|
| Ctrl+K | The command palette |
| Alt+1 to Alt+7 | Home, Updates, Drivers, Software, History, Fleet, Packages |
| Alt+Left, Alt+Right | Back and Forward, also with the mouse's side buttons |
| Ctrl+B | Fold or unfold the sidebar |
| Ctrl+F | Filter the list on the page |
| Ctrl+O | Open an `.intunewin` file on the Packages page |
| Ctrl+J | Open or close the Activity panel |
| Ctrl+, | Settings |
| F1 | The Help menu |
| Esc | Close the palette or a window |

Help > Keyboard shortcuts shows them all.

## Settings and policies

Settings has a search box and these parts:

| Part | Holds |
|---|---|
| Appearance | The theme (System, Light, Dark, Vice, Terminal, Amber, Synthwave), fold the sidebar, and the start page |
| Files | The default output folder for reports, exports and `.intunewin` files, and the recent files |
| Updates | Check for a new version of PatchVice, install it from PatchVice, What's new, and the release page |
| Updates for this PC | Which kinds to look for (BIOS, Drivers, Firmware, Software, Docks), optional updates, how many hours to keep the catalog (1 to 168), scan when PatchVice opens, **Suspend BitLocker**, **Allow on battery** and a **Proxy address** for the catalogs and downloads |
| Sign in to Intune | The Intune sign-in: method, stay signed in, look up groups, and the permissions asked for |
| Privacy | Anonymous usage data, What is sent, where settings are stored and Report a problem |

A setting that an administrator fixes with a policy cannot be changed. The policies are in the [README](../README.md#policies).

## Command line

See [Command line](../README.md#command-line) in the README for the switches and exit codes. A short version:

```powershell
PatchVice.exe /scan /json C:\Temp\scan.json            # read only
PatchVice.exe /detect /kind driver,firmware            # exit 1 when something is new
PatchVice.exe /install /kind driver,firmware /noreboot  # as administrator
```

## Common tasks

### Update one PC

1. Start PatchVice as administrator on the PC. Open **Updates**.
2. Press **Select recommended**, read the list and the reasons, and press **Install selected**.
3. When it is done, restart the PC if History says **restart needed**. Press **Scan now** on Home: the updates are now up to date.
4. For the ticket, press **Copy for ticket** or **Save report** on Home. Open the log in LogVice if something failed.

### A BIOS update on one PC, with a BIOS password

1. Plug in the PC and close other programs. Have the BitLocker recovery key at hand anyway.
2. On **Updates**, tick only the BIOS and press **Install selected**.
3. Tick that you understand the PC restarts, type the BIOS password (or choose the HP `.bin` file), and press **Install**.
4. When PatchVice says the update is done, save your work and restart. Leave the PC plugged in while it flashes. Do not switch it off.
5. After the restart, scan again. The BIOS version on Home shows the new version.

A wrong password gives the Dell exit code 7 ("A BIOS password is needed, or the one given is wrong"). Run it again with the right one.

### Keep PCs up to date with an Intune remediation

1. Deploy `PatchVice.msi` to the PCs as a Win32 app (install `msiexec /i PatchVice.msi /qn`, detection by the MSI product code).
2. In PatchVice open **Packages > Remediation scripts**. Choose the kinds (leave the BIOS off), a minimum severity (Recommended is a good start), and **Save the scripts to a folder**.
3. In Intune go to **Devices > Scripts and remediations > Create**. Add `Detect-PatchViceUpdates.ps1` as the detection script and `Remediate-PatchViceUpdates.ps1` as the remediation script. Run them with the logged-on credentials **No** (as SYSTEM), **Enforce script signature check** off unless you sign them, and **Run script in 64-bit PowerShell** **Yes**.
4. Assign to a **pilot group** first, with a daily schedule. Look at the detection output, which lists the updates found, and at the status of the devices.
5. Use `AllowedKinds` and `ReadOnly` policies to set what is allowed on the PCs.
6. After a week, widen the assignment. Do not add the BIOS here: use a BIOS app.

The remediation never restarts a PC. A device that needs a restart shows 3010 in its log and restarts when the user does.

### A BIOS app: rollout rings

A wrong BIOS on a PC can be a lost PC, so roll out in rings:

1. **Build it for one model** on **Packages > BIOS app for Intune** and look at the generated scripts and the README.
2. **Ring 0, IT and lab PCs** of that model (5 to 10). Assign as **Required**. Check that the BIOS version changes, that BitLocker is on again afterwards, and that no PC asks for the recovery key.
3. **Ring 1, a pilot of users** (about 5 to 10 percent) on different days of the week. Give them a restart that fits, with the Intune restart grace period and a clear message.
4. **Ring 2, everyone else** of that model, in waves. Stop if a failure shows in one ring.
5. Use the model requirement that PatchVice builds in, so a PC of another model never runs it, and make one app for each model (or each group of system ids the vendor says share a package).
6. Use the **Fleet** page to see the effect: how many devices are behind before and after.
7. When a newer BIOS comes, build a new app that supersedes the old one, or update the content of the existing one, and start again from ring 0.

PCs on battery do not install: the script waits for AC power. Check the app's install status for devices that stayed on battery.

### Make a driver pack for OS deployment

1. Open **Packages > Driver pack for OS deployment**. Pick the vendor, type the model, choose Windows, and **Find driver packs**.
2. Select the pack, choose the folder (a share the site server can read is practical), and **Download and unpack**.
3. For Configuration Manager, run `Import-PatchViceDriverPack.ps1` on a machine with the console: `.\Import-PatchViceDriverPack.ps1 -SiteCode ABC -SourcePath \\server\share\Drivers\Pack -PackagePath \\server\share\DriverPackages\Pack`. Add `-Standard` to make a standard package for a DISM step. Then use **Apply Driver Package** in the task sequence with a model condition, or the DISM command from the README: `DISM /Image:%OSDTargetSystemDrive%\ /Add-Driver /Driver:.\ /Recurse`.
4. For Intune or another task, use `Install-Drivers.ps1` (`powershell.exe -ExecutionPolicy Bypass -NoProfile -File Install-Drivers.ps1`).

### PCs behind a firewall: mirrors and proxy

1. **Allow the hosts** in the [README](../README.md#sources), or send PatchVice through your proxy. Set it in **Settings > Updates for this PC > Proxy address** (such as `http://proxy.example.com:8080`) or leave it empty to use the proxy of Windows.
2. **Or host a mirror.** Copy the catalogs and the update files to an internal https server, in the same folder layout as the vendor, and set the policies `DellCatalogUrl`, `HpCatalogUrl` and `LenovoCatalogUrl`. The mirror host is trusted for catalogs and downloads, and every download is still checked against the hash in the catalog. A mirror may hold an unsigned copy of a catalog; the vendor hosts may not.
3. Use `PatchVice.exe /scan` on a PC to see which catalog it used: the JSON report says the source.

## Troubleshooting

### The catalog cannot be reached

Home says the catalog could not be read, or a scan gives an error about the network.

- **Test the address.** From the PC, open `https://downloads.dell.com`, `https://hpia.hpcloud.hp.com` or `https://download.lenovo.com` in a browser. If it does not open, a firewall or proxy blocks it. Allow the hosts in the [README](../README.md#sources).
- **A proxy that needs a sign-in.** PatchVice uses the proxy of Windows unless you set one. A proxy that asks the user to sign in first, or that opens a page, can block it. Allow the vendor hosts without sign-in, or give the proxy address in Settings.
- **TLS inspection.** If your proxy replaces certificates, the PC has to trust the proxy's certificate. Catalog signatures are checked on the file itself, so inspection does not hide a bad file, but an untrusted certificate stops the connection.
- **No internet.** PatchVice uses the saved copy of the catalog while it is newer than the hours you set, and says so on Home. **Refresh catalog** needs the connection.
- **SYSTEM and the proxy.** A scan as SYSTEM through Intune uses the proxy settings of the machine, not of the user.

### The signature check of the catalog failed

PatchVice says "The catalog was refused". Dell and HP catalogs are signed, and PatchVice refuses one whose signature is not the maker's. The usual causes are a proxy or security product that changed the file, a mirror that serves a modified cab, a PC clock that is far off (a signature has a validity time), or a PC that cannot reach the certificate revocation lists. Press **Refresh catalog** to download it again. Do not turn the check off: it is not a setting. If it keeps failing without a proxy in the way, report it with the address shown in the message.

### HP: no catalog for the newest Windows

HP publishes the catalog for each platform and Windows version, and does not always have one for the newest Windows on a model yet. PatchVice then uses the catalog of the Windows version that exists and shows a note on Home: "HP has no catalog for Windows 11 24H2 on this model yet, so the one for Windows 11 23H2 was used." The result is a good guide, but a driver that exists only for the newer Windows is not listed. Check again after HP has published it.

### Unknown states

**Unknown** means the update is for this model but PatchVice cannot tell what is installed. It is shown, never ticked, and never installed unless you tick it. It happens when:

- the catalog gives no version for the driver, or the installed driver has none;
- the two versions are in different forms, so they cannot be compared safely;
- the installed driver is a Microsoft inbox driver and the vendor does not name the device;
- the PC does not report the hardware (a dock that is not attached, a device that is turned off).

Look at the reason in the row. If you know the update is needed, tick it and install it. It is safe: PatchVice would rather ask you than guess.

### A pending restart

"Restart this PC first. A restart is already waiting." This stops only BIOS and firmware updates, because a flash on top of a pending restart can fail. Restart (Home has a **Restart now** button) and run PatchVice again. Drivers, software and docks install anyway and finish with that same restart. A restart may be pending because of Windows Update, a driver or an earlier PatchVice update.

### An update failed or was skipped

Open **History** and read the note, then **Open the log**. Each install has a log in `%ProgramData%\PatchVice\Logs`, with the exact command and the exit code. Open it in LogVice to read it easily. Common causes: the installer needs another package first (the update says it was not run because it needs one that did not install), the package is not for this PC, the PC was on battery, or an installer took longer than its time limit and was stopped.

### Exit codes by vendor

PatchVice turns the installer's exit code into a result and a sentence in History. For a vendor that gives no list, 0 is success and 3010 means a restart is needed.

| Vendor | Code | Meaning in PatchVice |
|---|---|---|
| Dell | 0 | Installed |
| Dell | 1 | Failed |
| Dell | 2 | Installed, a restart is needed |
| Dell | 3 | Not needed: already installed, or a related part is missing |
| Dell | 4 | Not possible: something the update needs is missing |
| Dell | 5 | Not for this PC: it did not qualify |
| Dell | 6 | The update restarts the PC now. The queue stops, run PatchVice again after the restart |
| Dell | 7 | A BIOS password is needed, or the one given is wrong |
| HP | 0 | Installed |
| HP | 3010 | Installed, a restart is needed |
| HP | 1641 | Installed, the installer started a restart |
| HP | 273 | A BIOS update is staged. Restart to finish it |
| HP | 282 | A BIOS update: this PC already has this BIOS or a newer one. Nothing to do |
| HP | 1602 | Cancelled |
| HP | 1603 | The installer failed |
| Lenovo | 0 | Installed |
| Lenovo | 3010, 1641 | Installed, a restart is needed, or the PC restarts |
| Lenovo | other | As the package lists it in its own return codes, and the reboot type of the package: 1 the package restarts the PC (run last), 3 a restart is required, 4 a shutdown, 5 a delayed restart |

### Exit codes of PatchVice.exe

| Code | Meaning |
|---|---|
| 0 | Done, or nothing to do |
| 1 | Updates found (`/detect`) |
| 2 | Failed, or a wrong command line. Some failed and a restart is needed too: the text says so |
| 3010 | Done, a restart is needed |
| 4 | This PC is not supported (not a Dell, HP or Lenovo), or `/install` is switched off by `ReadOnly` |

For the Smart updates switches: `/agent` gives 0 when done, 3010 when a restart is pending and 2 on an error. `/register`, `/unregister`, `/smartstatus` and `/smartreset holds` give 0, or 2 when they fail or are not started as administrator.

### The Intune sign-in fails

- **403 or "not allowed".** The account needs an Intune role that can read devices (Fleet), manage driver update profiles (Driver approvals) or create apps (Packages), and the delegated permission has to be granted. An administrator may have to grant consent for the Microsoft Graph Command Line Tools app, or your own app registration set with `GraphClientId`.
- **A Conditional Access policy blocked the sign-in** from this device. Use a device that meets the policy.
- **The browser does not open.** Choose the device code method in Settings > Sign in.
- **The Fleet page is missing.** The policy `DisableGraphSignIn` is on.

### Getting help

**Help > Report a problem** opens a GitHub issue filled in with the version, Windows and the last errors, with names replaced. You read it before it is sent. Attach the log of the install, without names you do not want to share.
