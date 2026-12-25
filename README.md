<p align="center">
  <img src="docs/images/logo.png" alt="PatchVice logo" width="112">
</p>

<h1 align="center">PatchVice</h1>

<p align="center">
  BIOS, driver and firmware updates for Dell, HP and Lenovo PCs, from the vendors' own catalogs, in one app.
</p>

<p align="center">
  <img alt="Version 1.6.2" src="https://img.shields.io/badge/version-1.6.2-005fb8">
  <a href="../../actions/workflows/build.yml"><img alt="Build" src="../../actions/workflows/build.yml/badge.svg"></a>
  <img alt="Windows 10, 11 and Server 2016 or later" src="https://img.shields.io/badge/Windows-10%20%7C%2011%20%7C%20Server%202016%2B-0078d4">
  <img alt=".NET Framework 4.5 or later, included in Windows" src="https://img.shields.io/badge/.NET%20Framework-4.5%2B%20(in%20Windows)-512bd4">
  <img alt="No dependencies" src="https://img.shields.io/badge/dependencies-none-0f7b0f">
  <a href="LICENSE"><img alt="Vice Tools License" src="https://img.shields.io/badge/license-Vice%20Tools%20License-6b4fbb"></a>
</p>

![PatchVice Home: 8 updates for a Dell Latitude 7440, 1 of them a critical BIOS update](docs/images/patchvice-home.png)

A PC needs a new BIOS, a newer graphics or network driver, or a firmware update for its dock, and the three big makers each have their own tool for it. PatchVice reads the catalog that Dell, HP or Lenovo publishes for the model, compares it with what is installed, and says **in plain words** which updates are new, which are not, and why. It installs the ones you choose, with downloads that are checked first, the BIOS last, and a restart that is never forced.

Supporters get a list they can read and act on at one PC. Administrators get a view of BIOS versions across the fleet, driver approvals for Windows Update for Business, a BIOS app for Intune, driver packs for Configuration Manager task sequences and remediation scripts, all from the same app. It needs no Dell Command Update, HP Image Assistant or Lenovo System Update.

**New in 1.6: stop, see and be told.** **Pause all updates** on the **Central** page stops Smart updates and the restarts of PatchVice on the PCs that read the hold list, with a reason and an optional end. The **Rollout** tab shows how each update goes out, ring by ring, and **Customer report...** makes one HTML file of it for a customer. **Alerts** go to a Teams channel or by e-mail when an update fails, a hold is set or a PC goes quiet, and a guide sets up the central store in six steps. No policy is new. **Update all administrator PCs to 1.6 before you use the pause.** See [docs/CENTRAL.md](docs/CENTRAL.md). The pause on real PCs and the alerts have not yet been run on real systems.

**New in 1.5.1: clearer pages.** An update that PatchVice cannot check says why its box cannot be ticked, a read only Smart updates page names the settings a policy sets, **What waits and why** says what each date is, and **Packages** has two Intune scripts for [other update tools](docs/SMART-UPDATES.md#scripts-for-other-update-tools). The scripts have not yet been run on Windows. After an update from inside the app, **Activity** says how long it took. No policy changed.

**New in 1.5: manage all PCs from one place.** A central store on a file share or in an Azure storage account holds what every PC reports, and the **Central** page shows it. Three roles, **PatchVice Admins**, **Operators** and **Readers**, decide who may change what, and the store enforces them. With **approve first**, an update installs on the Early and Broad PCs only after a person approved it. **Central settings** set Smart updates for all PCs or for groups without Group Policy or Intune, **Remote PC** shows what waits on another PC and why, and **Packages** can publish the ring settings as Intune policy. There are 11 new policies, so use the templates of 1.5.0 or later. The guide is [docs/CENTRAL.md](docs/CENTRAL.md). These parts have not yet been run against a real tenant, storage account or file share: try them on lab PCs first.

**New in 1.4: certificates, fleet holds and compare.** PatchVice says whether the 2023 Secure Boot certificates are in place, holds an update for the whole fleet when it fails on the Pilot and Early PCs, shows what Dell Command Update, HP Image Assistant or Lenovo Thin Installer would install next to its own list (and helps you switch to PatchVice), and gives Lenovo packages fewer "Not sure" results. The policy templates come in a zip for Group Policy and for Intune.

**New in 1.2: no unintended restarts.** Smart updates now never restart a PC that the person at it does not expect. A forced restart happens only outside active hours, after proof that the user was told (two notices, 24 hours), never while someone is typing and never during a call or a presentation (the grace is 72 hours). The user can postpone it once by one hour, and with another user signed in nobody can choose Restart now. A countdown stops when the policy turns off. Vendor installers are kept from restarting the PC by themselves: HP, Dell, msiexec and Inno switches are taken out, script wrappers are read first, and a restart that slips through is stopped. PatchVice also finds **other update tools** on the PC (Windows Update drivers, Dell Command Update, HP Support Assistant, HP Image Assistant, Lenovo Vantage, System Update and Thin Installer) that would fight with it, and shows them on the PC, on Home and in Fleet. The page [When does PatchVice restart a PC?](docs/SMART-UPDATES.md#when-does-patchvice-restart-a-pc) lists every case and every safeguard, so you can show it to your boss.

**Smart updates (1.1).** Turn it on and PatchVice keeps the PC current by itself, in rings, without a restart every day. Updates that need no restart go in when the user is not busy, and everything that needs a restart is collected into one restart window (daily, weekly or monthly), with a notice the user can answer, a deadline with a countdown, and a health check after the restart that holds an update that broke a device. Administrators roll it out with policies, see every PC in Fleet, and need no Intune to try it on one PC.

It is one portable exe with an MSI for deployment, and a companion to [LogVice](https://github.com/Baldissera88/LogVice), [PolicyVice](https://github.com/Baldissera88/PolicyVice), [TrackVice](https://github.com/Baldissera88/TrackVice), [PxeVice](https://github.com/Baldissera88/PxeVice), [PackVice](https://github.com/Baldissera88/PackVice) and [NotifyVice](https://github.com/Baldissera88/NotifyVice): the same sidebar, themes, command palette, Help and Settings, and the install logs open in LogVice with one click. Free to use.

**[Download the latest release](https://github.com/Baldissera88/PatchVice/releases/latest)**: `PatchVice.msi` or the portable `PatchVice.exe`. It needs .NET Framework 4.5 or later, which Windows 10 and 11 have. The files are not code signed, so SmartScreen warns on the first start. Each release has `SHA256SUMS.txt` with the hash of every file.

**On this page:** [Features](#features) · [Smart updates](#smart-updates) · [Where updates come from](#where-updates-come-from) · [Screenshots](#screenshots) · [Download](#download) · [Deploy](#deploy-with-intune-or-configmgr) · [Policies](#policies) · [Command line](#command-line) · [How PatchVice decides](#how-patchvice-decides) · [Sources](#sources) · [Graph permissions](#microsoft-graph-permissions) · [Privacy](#privacy-and-safety) · [Companions](#companions) · [License](#license)

## Features

**Smart updates** (new in 1.1, off until you turn it on)

- **Rings.** Pilot, Early and Broad wait a number of days after the vendor's release, separately for drivers, firmware, BIOS and software.
- **One restart window.** Updates that need no restart install when the user is not disturbed. Those that need a restart wait for the window: daily, weekly or monthly, for example every Wednesday from 17:00 or the second Wednesday of the month. A restart that Windows needs anyway is used, so the PC is not restarted twice.
- **Kind to the user.** A notice with **Restart now**, **Restart tonight** or **Remind me later**, a deadline with a 15-minute countdown, and never a restart in a call or a presentation. With another user signed in, Restart now is refused, so one person cannot restart the PC under another. No installs during a call, a presentation or a full-screen app, on a low battery or a big download on a metered connection.
- **No unintended restarts (1.2).** Mode Off, Report only or On. Remind or Deadline. A forced restart only outside active hours, after two notices over 24 hours, not while typing, with a 72 hour grace for calls and one postpone of 1 hour. Vendor installers cannot restart the PC by themselves.
- **Other update tools (1.2).** Windows Update drivers, Dell Command Update, HP Support Assistant, HP Image Assistant, Lenovo Vantage, System Update and Thin Installer are found and reported, with what to change.
- **Health check.** After the restart PatchVice compares the devices with a problem with the list from before. An update that broke a device is held on that PC.
- **No Intune needed.** Turn it on from the page, or by policy, with the MSI property `SMARTUPDATES=1`, or with `PatchVice.exe /register`. For many PCs: rings with policies, a status remediation, **Fleet > Smart updates** and **Packages > Smart updates** with the scripts, `.reg` files, ADMX and ConfigMgr MOF.

See [docs/SMART-UPDATES.md](docs/SMART-UPDATES.md) for the rules and the rollout.

**This PC**

- **Scan.** One click reads the model, BIOS, Windows, drivers, installed software, power and BitLocker state, and compares them with the vendor catalog for the model. **Home** shows the result at a glance.
- **Updates with a reason.** Every update says in plain words why it is offered or not: newer than the installed version, already up to date, or not for this PC. They are grouped as BIOS, Drivers, Firmware, Software and Docks, with the version change, date, size, severity and whether a restart is needed. **Select recommended** ticks what is safe to take; optional updates are never ticked for you.
- **A safe install.**
  - **Verified downloads.** Each file is checked against the SHA-256 in the catalog (or the MD5 of a signed catalog) before it runs, and checked again just before it starts. A file that does not match is deleted and not run.
  - **BIOS last.** Updates install one after the other, drivers first and the BIOS at the end. You can stop after the current one.
  - **AC power and battery.** A BIOS update waits for AC power and at least 30 percent battery. Other installs can be limited to AC power with a policy.
  - **BitLocker.** Before a BIOS update PatchVice suspends BitLocker for the restart, so the PC does not ask for the recovery key, and BitLocker turns on again by itself.
  - **BIOS password.** Typed in or read from a file for that one update. It is never saved or logged, and it is masked in the log of the command.
  - **Exit codes.** The exit codes of the Dell, HP and Lenovo installers are turned into words: installed, restart needed, not needed, not for this PC, password needed, failed.
  - **No automatic restart.** A restart that is already waiting stops the run, and a manual install never restarts the PC by itself. Only Smart updates, when you turn them on, ask for a restart, kindly and at a deadline.
- **Drivers.** Every driver on the PC, with class, provider, version, date, INF and hardware id, and the ones the vendor has a newer version of.
- **Software.** The vendor's own software and utilities for the PC with their versions, and the apps installed.
- **History.** What PatchVice installed, when, and how it ended, with a log for each install.
- **Reports.** **Copy for ticket**, an HTML report and CSV files. Logs and the history open in [LogVice](https://github.com/Baldissera88/LogVice).

- **Security advisories (1.3).** Updates show the CVEs and advisories their notes mention, and for Intel drivers the Intel advisory the new version fixes, with the score and a mark when CISA lists it as known exploited. With a policy, a serious fix skips the ring wait.
- **BIOS settings (1.3).** Secure Boot, virtualization, USB and network boot, Wake on LAN and more, against the values of your policy. A setting that differs is written after a confirmation, or right before a restart PatchVice makes anyway. The TPM, the BIOS password and the boot order are never changed.
- **Driver rollback (1.3).** PatchVice notes and copies the driver it replaces. **Roll back** on the History page, or `/rollback`, puts it back on that one device, and the AutoRollback policy does it after a failed health check.
- **Provisioning mode (1.3).** `PatchVice.exe /provision` brings BIOS, firmware and drivers current during Autopilot or a task sequence, with no questions and no restart of its own. Smart updates themselves wait until Windows is set up (1.6.2).
- **PatchVice Service (1.3).** Runs Smart updates and keeps the tray icon on, see [Service and tray](#service-and-tray).
- **Secure Boot certificates (1.4).** Shows whether the 2023 certificates are in place, and what to do when a BIOS is needed first. Optionally Smart updates start the Windows update of them right before a restart they make anyway.
- **Compare and switch (1.4).** Shows what Dell Command Update, HP Image Assistant or Lenovo Thin Installer would install next to PatchVice's list, with the reason for each difference, and a CSV and HTML report for a customer. **Switch to PatchVice** suggests matching Smart updates settings and turns off only the update tasks of the vendor tools, with Undo.
- **Fewer "Not sure" for Lenovo (1.4).** Lenovo's own signed detection programs run while scanning (policy `RunVendorDetection`), and the SSD firmware packages are checked against the model and firmware of your drives (Dell and HP too, from 1.4.1).

**Administrators** (PatchVice reads and publishes only what you ask for; Fleet and Packages sign in to Intune)

- **Central (1.5).** One page for all PCs that report to your central store: **Devices**, **Rollout**, **Approvals**, **Holds**, **Settings**, **Alerts** and **Setup**. The store is a file share or an Azure storage account that you own, and its groups decide who may read, approve or change settings. PatchVice makes the set-up script and never runs it. See [docs/CENTRAL.md](docs/CENTRAL.md).
- **Pause all updates (1.6).** All rings or some, with a reason and an optional end. Paused PCs install nothing with Smart updates and are not restarted by PatchVice. It needs the policy `HoldFeed` and PatchVice 1.6 on the PCs. Manual installs are not blocked.
- **Rollout and customer report (1.6).** Per update and ring: installed of the PCs that have or need it, failures, what waits and why, and a state such as Stuck or Done. The customer report is one HTML file that says what was installed and how complete the data is. Both count only what the reports hold.
- **Alerts (1.6).** Teams or e-mail, sent by a scheduled task on one administrator PC or server, because PatchVice has no server.
- **A guide for the set-up (1.6).** Six steps from no store to the first report. PatchVice never runs the script.
- **Approve first (1.5).** An update installs on the rings you list (Early and Broad by default) only after an approval. Holds win, and a list that cannot be read installs nothing new once the saved copy is too old. Manual installs are not affected.
- **Central settings (1.5).** Smart updates settings for all PCs or for groups, on PCs that have no Smart updates settings policy. Holds add up with the local ones. A PC that cannot read the settings and has no copy young enough only reports.
- **Status report (1.5).** Each PC can write a report of what waits and why to the store, with no user name, serial number or IP address, except where your computer names contain them.
- **Remote PC (1.5).** What waits on another PC and why, its history and log, over its administrative share, and **Check now**.
- **Ring settings as Intune policy (1.5).** One configuration profile for each ring, shown to you before anything is sent, then assigned to a group.
- **Fleet.** Windows devices of Intune by vendor and model, with the BIOS version each reports against the newest BIOS in the vendor catalog: how many are behind, up to date, or not checked. It only reads, and it exports models and devices to CSV.
- **Fleet auto-hold (1.4).** An update that fails on the Pilot and Early PCs is held for everyone. The PCs report what they installed and what failed, Fleet decides (Holds tab) and writes a small hold feed to a share or a web address; the PCs read it with the policy `HoldFeed`. A feed can only add holds.
- **Security and BIOS settings in Fleet (1.3).** The Security tab shows how many PCs are exposed to each advisory, at most, known exploited first. The Smart updates tab has a column for the BIOS settings that differ.
- **Provisioning app (1.3).** The Packages page builds and publishes the Intune app for `/provision`, and shows the Configuration Manager task sequence step.
- **Driver approvals.** The Windows Update for Business driver and firmware profiles of your tenant: see which drivers Microsoft offers, and approve, decline or pause them, from a start date you choose.
- **BIOS app for Intune.** Pick a model and a BIOS. PatchVice downloads the file, checks it against the vendor checksum, builds the package with install, uninstall, detection and model requirement scripts, makes the `.intunewin` file, and can **publish it to Intune**.
- **Driver packs for OS deployment.** Download and extract a vendor driver pack for a model and Windows version, and get an import script for Configuration Manager and an install script for Intune or a task sequence step.
- **Remediation scripts.** Detection and remediation scripts for Intune proactive remediations, and a discovery script for a Configuration Manager configuration item, built around `PatchVice.exe /detect` and `/install`. A second pair (1.5.1), `Detect-PatchViceOtherUpdateTools.ps1` and `Remediate-PatchViceOtherUpdateTools.ps1`, reports other update tools and can disable their update tasks.

**Everywhere**

- **Command line** for Intune and Configuration Manager: `/scan`, `/detect` and `/install`, with a JSON report and exit codes, and the Smart updates switches.
- **Policies** in an ADMX template, one for Group Policy and one for Intune: the Smart updates settings, security advisories, BIOS settings, rollback, provisioning, the service and tray, read only mode, no BIOS updates, which kinds are allowed, AC power, catalog mirrors, the Intune sign-in and the update and usage checks.
- **Mirrors.** Read each vendor catalog from your own https mirror, for PCs behind a firewall.
- **Read only mode.** One policy hides every install and publish button.
- **Version and update check.** Home shows the installed version, how it was installed (MSI or portable), when PatchVice last checked GitHub, and a newer version with its release notes and an **Update** button. The check runs in the background when PatchVice opens, at most every 4 hours, and installs nothing until you press Update. The policy `DisableUpdateCheck` turns it off.
- **Your look.** The seven themes of the Vice family, a sidebar that folds to icons, Back and Forward like a browser, and a command palette (Ctrl+K) that finds a page or an action by typing.
- **Try it without a PC of that make.** `PatchVice.exe --demo dell`, `hp` or `lenovo` opens a made-up PC with typical updates.

## Screenshots

<table>
  <tr>
    <td><img src="docs/images/patchvice-updates.png" alt="The Updates page with the updates grouped as BIOS, Drivers, Firmware and Software"></td>
    <td><img src="docs/images/patchvice-install.png" alt="An install in progress, with each update waiting, installing or done"></td>
  </tr>
  <tr>
    <td align="center">Updates, grouped, with the reason and the size</td>
    <td align="center">An install, one update after the other</td>
  </tr>
  <tr>
    <td><img src="docs/images/patchvice-drivers.png" alt="The Drivers page with the drivers that have an update in a different colour"></td>
    <td><img src="docs/images/patchvice-history.png" alt="The History page with installed, failed and restart-needed results"></td>
  </tr>
  <tr>
    <td align="center">Drivers on this PC, and which have an update</td>
    <td align="center">History of what was installed</td>
  </tr>
  <tr>
    <td><img src="docs/images/patchvice-fleet.png" alt="Fleet: Intune devices by vendor and model, with how many are behind on BIOS"></td>
    <td><img src="docs/images/patchvice-approvals.png" alt="Driver approvals: Windows Update for Business driver profiles"></td>
  </tr>
  <tr>
    <td align="center">Fleet: BIOS versions by model</td>
    <td align="center">Driver approvals for Windows Update for Business</td>
  </tr>
  <tr>
    <td><img src="docs/images/patchvice-central-devices.png" alt="Central, Devices: the PCs that report to the store, with counts and the chosen PC"></td>
    <td><img src="docs/images/patchvice-central-approvals.png" alt="Central, Approvals: updates with how many PCs installed, failed and wait, and their approval"></td>
  </tr>
  <tr>
    <td align="center">Central: every PC that reports</td>
    <td align="center">Central: approve first</td>
  </tr>
  <tr>
    <td><img src="docs/images/patchvice-central-rollout.png" alt="Central, Rollout: one row per update with installed of needed in each ring and a state"></td>
    <td><img src="docs/images/patchvice-central-paused.png" alt="Central with all updates paused: a bar with who paused, why and how many PCs confirmed"></td>
  </tr>
  <tr>
    <td align="center">Central: how each update goes out</td>
    <td align="center">Central: all updates paused</td>
  </tr>
  <tr>
    <td><img src="docs/images/patchvice-central-alerts.png" alt="Central, Alerts: what is sent, the Teams channel and the mail server"></td>
    <td><img src="docs/images/patchvice-central-guide.png" alt="The guide that sets up a central store, at step 1 of 6"></td>
  </tr>
  <tr>
    <td align="center">Central: alerts to Teams or e-mail</td>
    <td align="center">The guide for the set-up</td>
  </tr>
  <tr>
    <td><img src="docs/images/patchvice-central-holds.png" alt="Central, Holds: updates that failed, with Hold, Release and Pin"></td>
    <td><img src="docs/images/patchvice-central-settings.png" alt="Central, Settings: Smart updates settings for all PCs or a group"></td>
  </tr>
  <tr>
    <td align="center">Central: holds from failures</td>
    <td align="center">Central: settings for groups of PCs</td>
  </tr>
  <tr>
    <td><img src="docs/images/patchvice-central-setup.png" alt="Central, Setup: the roles, the set-up script and the policy values"></td>
    <td><img src="docs/images/patchvice-remote.png" alt="Remote PC: what waits on another PC and why, with Check now"></td>
  </tr>
  <tr>
    <td align="center">Central: roles and set-up</td>
    <td align="center">Remote PC</td>
  </tr>
</table>

![Packages: a BIOS app for Intune, built as an .intunewin file](docs/images/patchvice-packages.png)

### Smart updates

![Smart updates: what waits and why, the next restart window and the health check](docs/images/patchvice-smart.png)

<table>
  <tr>
    <td><img src="docs/images/patchvice-notice.png" alt="The notice that asks the user to restart, with Restart now, Restart tonight and Remind me later"></td>
    <td><img src="docs/images/patchvice-fleet-smart.png" alt="Fleet, Smart updates: the status of every PC"></td>
  </tr>
  <tr>
    <td align="center">The notice the user sees</td>
    <td align="center">Fleet: the status of every PC</td>
  </tr>
</table>

<table>
  <tr>
    <td><img src="docs/images/patchvice-compare.png" alt="Compare: PatchVice next to what the vendor tool would install, with a reason for each difference"></td>
    <td><img src="docs/images/patchvice-fleet-holds.png" alt="Fleet, Holds: updates that failed on Pilot and Early PCs, with Hold, Release and Pin"></td>
  </tr>
  <tr>
    <td align="center">Compare with the vendor tool</td>
    <td align="center">Fleet: holds from failures on Pilot and Early PCs</td>
  </tr>
</table>

![Packages, Smart updates: platform scripts, status remediation, ring files, ADMX and the ConfigMgr MOF](docs/images/patchvice-smart-rollout.png)

## Smart updates

Smart updates is off until you turn it on. On one PC, open **Smart updates** and press **Turn on** (administrator): PatchVice makes its two scheduled tasks and keeps the settings in `HKLM\SOFTWARE\PatchVice\SmartSettings`. For many PCs, use the policies below, and install the MSI with `SMARTUPDATES=1`.

| Part | What it does |
|---|---|
| `PatchVice.exe /agent`, as SYSTEM, task `\PatchVice\Smart updates` | One cycle: health check, scan, plan, install, ask for a restart, write the status. It runs daily at a random time between 10:00 and 15:00, at startup and every 2 hours |
| `PatchVice.exe /notify`, in the user's session, task `\PatchVice\Smart updates notices` | The tray icon, the notices and the countdown. Reports a call, a presentation or a full-screen app, so nothing installs then |

The rings wait this many days after the vendor's release date:

| Ring | Drivers | Firmware | BIOS | Software |
|---|---|---|---|---|
| Pilot | 0 | 0 | 0 | 0 |
| Early | 3 | 7 | 14 | 3 |
| Broad | 7 | 14 | 30 | 7 |

The status is in `HKLM\SOFTWARE\PatchVice\Smart` and in `status.json`, and **Fleet > Smart updates** reads it for every PC through an Intune remediation or, from 1.5, from the [central store](docs/CENTRAL.md). All the rules, the rollout with Intune and Configuration Manager, and how to avoid two update sources are in [docs/SMART-UPDATES.md](docs/SMART-UPDATES.md).

## Service and tray

The MSI installs **PatchVice Service** (`PatchViceSvc.exe`, delayed automatic start, runs as the local system). It runs Smart updates on their schedule (a random time between 10:00 and 15:00, 5 minutes after the PC starts, every 2 hours, and 2 minutes after the PC wakes) and keeps the PatchVice notice icon running for everyone who is signed in: it starts it at sign-in and unlock, and, when the icon is locked (`LockTray`), again within a minute if it ends. It starts again by itself after a failure. Its log is `C:\ProgramData\PatchVice\Logs\Service.log`.

On a PC with the service there are no scheduled tasks: `PatchVice.exe /register` says so and removes any old ones. The portable `PatchVice.exe` still uses `/register` and the tasks. The policy `LockTray` takes Exit out of the icon menu on managed PCs, and `ServiceTray` = 0 stops the service from starting the icon. The service never holds `PatchVice.exe`, so an update replaces it while it runs.

## Where updates come from

PatchVice reads the same vendor catalogs as Lenovo Vantage and System Update, Dell Command Update and HP Image Assistant. It does not use Windows Update, which has a different driver set: Windows Update can offer a driver that the vendor does not list, and the other way round. Pick one source for each kind of update, and turn off the other (drivers in Windows Update, and the automatic updates of the vendor tool), or two tools install over each other and ask for restarts at different times. See [Avoid two update sources](docs/SMART-UPDATES.md#avoid-two-update-sources).

## Download

Get the latest version from [Releases](https://github.com/Baldissera88/PatchVice/releases/latest). Pick the package that suits you:

| Package | Use it when |
|---|---|
| `PatchVice.msi` | You deploy to many PCs with Intune or Configuration Manager. Installs per machine and adds a Start menu shortcut |
| `PatchVice.exe` | You want a portable tool on a USB stick, a share or a jump server. No install needed |
| `PatchVice-ADMX-<version>.zip` | The policy templates for Group Policy and Intune, see [Group Policy and Intune templates](#group-policy-and-intune-templates) |
| `SHA256SUMS.txt` | Checksums of the files above, to check a download |

Check a file you downloaded against `SHA256SUMS.txt`:

```powershell
Get-FileHash .\PatchVice.msi -Algorithm SHA256     # compare with SHA256SUMS.txt
```

The files are not code signed, so SmartScreen warns on the first start. Installing updates needs administrator rights: start PatchVice as administrator, or let Intune or Configuration Manager run it as SYSTEM.

## Requirements

- Windows 10, Windows 11 or Windows Server 2016 or later, with .NET Framework 4.5 or later. Every supported Windows has it, and nothing extra is installed.
- A Dell, HP or Lenovo PC. On another make PatchVice says there is no vendor catalog for it.
- Access to the vendor hosts in [Sources](#sources), directly, through the proxy of Windows, or through an address in Settings, or a mirror set with a policy.
- For the pages for administrators: an Intune role and the Graph permissions in [Microsoft Graph permissions](#microsoft-graph-permissions).

## Deploy with Intune or ConfigMgr

The MSI installs per machine into `%ProgramFiles%\PatchVice`, adds a Start menu shortcut, needs no restart and upgrades an earlier version in place.

| Setting | Value |
|---|---|
| Install command | `msiexec /i PatchVice.msi /qn` |
| Uninstall command | `msiexec /x {67CC43C7-E7CE-49C4-A87A-F4EA29539DD8} /qn` |
| Detection | MSI product code `{67CC43C7-E7CE-49C4-A87A-F4EA29539DD8}` (version 1.6.2) |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (the same for every version) |
| Install context | System |
| Smart updates tasks (optional) | add `SMARTUPDATES=1` to the install command: `msiexec /i PatchVice.msi SMARTUPDATES=1 /qn`. An upgrade keeps the tasks and an uninstall removes them |

**Updates while PatchVice runs.** The agent, the tray notifier and (from 1.2.6) the app window run from a copy of `PatchVice.exe` (`%ProgramData%\PatchVice\Smart\Run\` for the agent, `%LocalAppData%\PatchVice\Run\` for the notifier and the window). The installed file is never held open, so an update by Intune, `msiexec /qn` or the in-app updater replaces it at once, with no "files in use" and no restart. This matters where Restart Manager is off by the policy `DisableAutomaticApplicationShutdown` (Windows Installer then cannot close an open window, and a file in use is replaced only at the next restart). The copy is checked against the SHA-256 of the installed file before it starts; if it cannot be made, PatchVice runs in place as before. The portable exe (not under Program Files) runs in place. A window that stays open after an update shows "PatchVice 1.2.7 is installed. Restart PatchVice to use it." with a **Restart PatchVice** button and never closes by itself; the tray notifier switches to the new version by itself. `PatchVice.exe /version` prints the version and where PatchVice runs from, and `/smartstatus` shows the versions the agent and the notifier run. A window of 1.2.5 or older still holds the installed file, so close it once for the upgrade to 1.2.6.

Each new version has a new product code, in the release notes. Add it as a new app that supersedes the earlier one.

**To keep a fleet up to date with drivers, firmware and software,** deploy the MSI, then use **Packages > Remediation scripts** to make an Intune proactive remediation (or a Configuration Manager configuration item) that runs `PatchVice.exe /detect` and `/install`. See [Command line](#command-line) and [docs/GUIDE.md](docs/GUIDE.md). **For a BIOS,** make a BIOS app for each model with **Packages > BIOS app for Intune** and roll it out in rings.

## Policies

Use the administrative template to set the rules for everyone: `PatchVice-ADMX-<version>.zip` from the release has one copy for Group Policy and one for Intune, see [Group Policy and Intune templates](#group-policy-and-intune-templates). The source files are in [`policy/`](policy). The policies set these values under `HKLM\SOFTWARE\Policies\PatchVice`, and the Smart updates ones under `HKLM\SOFTWARE\Policies\PatchVice\Smart`. A policy set for the user under `HKCU\SOFTWARE\Policies\PatchVice` is read too, and the machine value wins.

| Value | Type and data | Effect |
|---|---|---|
| `ReadOnly` | DWORD `1` | PatchVice finds and shows updates but installs nothing and publishes nothing. Every install and publish button is hidden. `/install` does nothing and exits with 4. `/scan` and `/detect` still work |
| `DisableBiosUpdates` | DWORD `1` | BIOS updates are not offered and not installed |
| `AllowedKinds` | text, such as `driver,firmware,dock` | Only these kinds of update are offered and installed. The kinds are `bios`, `driver`, `firmware`, `software` and `dock`. Other kinds are left out too |
| `RequireAcPower` | DWORD `1` | Every install needs AC power, not only a BIOS update. It also locks **Allow on battery** in Settings |
| `DellCatalogUrl` | text, an https address | Read the Dell catalog from this mirror instead of downloads.dell.com, for example `https://updates.example.com/dell/CatalogIndexPC.cab` |
| `HpCatalogUrl` | text, an https address | Read the HP catalog from this mirror (the folder with `ref/platformList.cab` and the platform cabs) instead of hpia.hpcloud.hp.com |
| `LenovoCatalogUrl` | text, an https address | Read the Lenovo catalog and the package files from this mirror instead of download.lenovo.com |
| `DisableGraphSignIn` | DWORD `1` | No sign-in to Microsoft Entra ID. The Fleet and Packages pages that need it are off |
| `GraphClientId` | text, a GUID | Sign in with the app registration of your own organization instead of the Microsoft Graph Command Line Tools app |
| `GraphTenant` | text, a tenant ID or domain | The tenant PatchVice signs in to, for example `example.onmicrosoft.com` |
| `DisableUpdateCheck` | DWORD `1` | No check for a new version of PatchVice, and no install of one |
| `DisableUsageData` | DWORD `1` | No usage data is counted or sent, and PatchVice does not ask |

**Smart updates** (category PatchVice > Smart updates). These are under `HKLM\SOFTWARE\Policies\PatchVice\Smart`. When a PC has no Smart updates policy, the local settings under `HKLM\SOFTWARE\PatchVice\SmartSettings` are used; a policy always wins.

| Value | Type and data | Effect |
|---|---|---|
| `SmartUpdates` | DWORD `1` | Turn on Smart updates on the PC. `0` turns them off |
| `Ring` | text: `Pilot`, `Early` or `Broad` | How long to wait after the vendor's release date (Broad is the default) |
| `WaitDriverDays` | DWORD 0 to 365 | Days to wait for drivers (and docks). Replaces the ring value |
| `WaitFirmwareDays` | DWORD 0 to 365 | Days to wait for firmware. Replaces the ring value |
| `WaitBiosDays` | DWORD 0 to 365 | Days to wait for a BIOS. Replaces the ring value |
| `WaitSoftwareDays` | DWORD 0 to 365 | Days to wait for vendor software. Replaces the ring value |
| `CriticalSkipsWait` | DWORD `1` | Critical updates do not wait. Off by default |
| `Hold` | list of text | Vendor ids or words in titles that never install, one per line |
| `Kinds` | text, such as `driver,firmware,dock` | The kinds that Smart updates handle. All five by default |
| `IncludeOptional` | DWORD `1` | Also install optional updates. Off by default |
| `RestartSchedule` | text: `Daily`, `Weekly` or `Monthly` | How often the restart window comes. Weekly is the default |
| `MonthlyWeek` | DWORD 1 to 5 | For Monthly: which restart day of the month (1 to 4, 5 is the last). 2 is the second Wednesday |
| `RestartDay` | text, a weekday | The day of the window (Wednesday by default). Not used for Daily |
| `RestartWindowStart` | text, such as `17:00` | When the window opens, local time |
| `RestartEveryDays` | DWORD 1 to 30 | The fewest days between two restarts by PatchVice (1 daily, 7 weekly, 28 monthly by default) |
| `RestartDeadlineHours` | DWORD 4 to 336 | Hours from the install until Windows restarts after a countdown (48 by default) |
| `DeadlineGraceHours` | DWORD 0 to 72 | How long past the deadline a restart waits for a call or a presentation to end (72 by default, so a call is never cut off) |
| `TonightTime` | text, such as `22:00` | The time that Restart tonight means |
| `MinBatteryPercent` | DWORD 0 to 100 | The lowest battery level for installs (50 by default). BIOS and firmware never install on battery |
| `MeteredMaxMB` | DWORD 0 to 100000 | The largest download on a metered connection (200 by default, 0 for none) |
| `IdleMinutes` | DWORD 1 to 240 | Idle minutes before disruptive drivers (display, network, Bluetooth, audio, USB, docks) install (15 by default) |
| `HealthCheck` | DWORD `1` | Check the PC after the restart and hold an update that broke a device. On by default |
| `AllowBios` | DWORD `1` | Let Smart updates install a BIOS, in the restart window and not on battery. `0` never installs one |
| `SmartMode` | text: `Off`, `ReportOnly` or `On` | `ReportOnly` scans, plans and writes the status but installs nothing and never restarts. A value that cannot be read counts as `ReportOnly`. When set it wins over `SmartUpdates`, except that `SmartUpdates` = `0` stays off |
| `RestartEnforcement` | text: `Deadline` or `Remind` | `Deadline` (default) restarts the PC after the deadline, with the safeguards. `Remind` never forces a restart; the user gets an hourly notice |
| `ForceOutsideActiveHoursOnly` | DWORD `1` | A forced restart only outside the user's active hours (Group Policy, MDM or the user's own, else 8:00 to 17:00). On by default |
| `ForceAnyTimeAfterHours` | DWORD 0 to 336 | When the deadline passed more than this many hours ago, active hours no longer hold the restart (72 by default, 0 never) |
| `MinNoticesBeforeForce` | DWORD 0 to 10 | Notices that the user must have seen before a forced restart (2 by default) |
| `MinNoticeHoursBeforeForce` | DWORD 0 to 168 | Hours between the first notice and a forced restart (24 by default) |
| `ActiveInputMinutes` | DWORD 0 to 60 | No forced restart within this many minutes of typing or mouse use (2 by default, 0 turns it off) |
| `BlockVendorRestarts` | DWORD `1` | Take restart switches out of vendor install commands, read script wrappers first and stop a restart that an installer starts anyway. On by default |
| `WarnUpdateSourceConflicts` | DWORD `1` | Look for other update tools on the PC and warn. Only `0` turns it off |

**Security advisories, BIOS settings, rollback, provisioning and service** (new in 1.3). The first group is under `HKLM\SOFTWARE\Policies\PatchVice`, `SecurityFixesSkipWait`, `SecuritySkipWaitCvss` and `AutoRollback` under `\Smart`, and the BIOS settings under `\BiosSettings`.

| Value | Type and data | Effect |
|---|---|---|
| `Advisories` | DWORD `1` | Show which updates mention or fix security problems. `0` shows none. On by default |
| `AdvisoryOnline` | DWORD `1` | Look up Intel advisories, CVE scores and the CISA known exploited list. `0` uses only the vendor text. On by default |
| `SecurityFixesSkipWait` | DWORD `1` | A fix for a known exploited problem, or with a score of `SecuritySkipWaitCvss` or more, skips the ring wait. A BIOS waits only as long as the Early ring. Restart rules never change. Off by default |
| `SecuritySkipWaitCvss` | DWORD 1 to 10 | The score from which a fix skips the wait (9 by default) |
| `BiosSettingsEnforce` | DWORD `1` | Write the BIOS settings of the policy right before a restart that PatchVice makes anyway. `0` only reports (default) |
| `BiosPasswordFile` | text, a path | A text file with the BIOS password on its first line. Used only when only SYSTEM and administrators can read it. Never logged |
| `SecureBoot`, `Virtualization`, `VtD`, `KernelDmaProtection`, `BootFromUsb`, `BootFromNetwork`, `WakeOnLan`, `ThunderboltSecurity` | text, `On`, `Off` or a vendor value | The wanted value of each BIOS setting. Empty means not set |
| `Tpm`, `TpmActivation`, `AdminPasswordSet`, `BootOrder` | text | Only compared and reported. PatchVice never changes them |
| `AutoRollback` | DWORD `1` | When the health check finds a problem after an install, put the earlier driver back. Off by default |
| `DriverBackup` | DWORD `1` | Keep a copy of the driver that is replaced. `0` turns it off. On by default |
| `DriverBackupMaxMB` | DWORD 64 to 20480 | The most disk space all driver backups may use (2048 by default) |
| `ProvisionTimeoutMinutes` | DWORD 1 to 720 | The time budget of `/provision` (30 by default) |
| `ProvisionMaxItemMB` | DWORD 1 to 102400 | The size cap of one item in `/provision` (1024 by default) |
| `LockTray` | DWORD `1` | The tray icon has no Exit and shows "Managed by your organization". On by default when Smart updates are set by policy |
| `ServiceTray` | DWORD `1` | `0` stops PatchVice Service from starting and watching the tray icon. On by default |

**Approve first and central store** (new in 1.5; import the new template). The first eight are under `HKLM\SOFTWARE\Policies\PatchVice\Smart`, the last three (`CentralStore`, `CentralClientId`, `CentralTenant`) under `HKLM\SOFTWARE\Policies\PatchVice`.

| Value | Type and data | Effect |
|---|---|---|
| `RequireApproval` | DWORD `1` | Smart updates installs an update on the rings of `ApprovalRings` only after it was approved. Off by default. Any other value than `0`, `false`, `no` or `off` also turns it on |
| `ApprovalFeed` | text, an https address or a share path | Where the PCs read the approval list (`PatchVice-approvals.json`, or a folder with it) |
| `ApprovalFeedMaxAgeDays` | DWORD 1 to 365 | How long the last good copy of the list is used when it cannot be read (14 by default). A value outside the range is read as the nearest limit |
| `ApprovalRings` | text, such as `Early,Broad` | The rings that need approval (`Early,Broad` by default) |
| `StatusDrop` | text, a folder or an https address | Where each PC writes its status report |
| `SettingsFeed` | text, an https address or a share path | Where the PCs read the central settings (`PatchVice-settings.json`) |
| `SettingsFeedMaxAgeDays` | DWORD 1 to 365 | How long the last good copy of the central settings is used when the file cannot be read (30 by default). A value outside the range is read as the nearest limit. After that, or with no copy, the PC only reports |
| `CentralGroup` | text | The group of this PC in the central settings |
| `CentralStore` | text, a folder or a storage account address | The central store that the **Central** page of an administrator opens |
| `CentralClientId` | text, a GUID | The client ID for the sign-in to an Azure store |
| `CentralTenant` | text, a tenant ID or domain | The tenant for the sign-in to an Azure store |

**Secure Boot certificates, fleet holds, compare and Lenovo detection** (new in 1.4; import the new template). Under `HKLM\SOFTWARE\Policies\PatchVice`, and `SecureBootCertUpdate`, `HoldFeed` and `HoldFeedMaxAgeDays` under `\Smart`.

| Value | Type and data | Effect |
|---|---|---|
| `SecureBootCertCheck` | DWORD `1` | Read and show whether the 2023 Secure Boot certificates are in place. `0` turns the reading off. On by default |
| `SecureBootCertUpdate` | DWORD `1` | Let Smart updates start the Windows update of the certificates right before a restart PatchVice makes, with BitLocker suspended for it. Never on a PC where Intune or a group policy sets `AvailableUpdates`, or with `HighConfidenceOptOut`. Off by default |
| `HoldFeed` | text, an https address or a share path | Where the PCs read the hold feed of the fleet (`PatchVice-holds.json`, or a folder with it). It can only add holds and, from 1.6, pause all updates. Not set: no feed, and the PC cannot be paused |
| `HoldFeedMaxAgeDays` | DWORD 1 to 365 | After how many days the log says that the saved copy of the feed is old (14 by default). From 1.5 the holds of the copy stay until the feed can be read again |
| `AutoHoldMinFailures` | DWORD 1 to 100 | Fleet and `/fleetholds`: hold an update that failed on at least this many Pilot and Early PCs (2 by default) |
| `AutoHoldFailRatePercent` | DWORD 1 to 100 | ... and on at least this percent of the PCs that tried it (10 by default) |
| `CompareHpiaPath` | text, a path | The place of `HPImageAssistant.exe` (or its folder) for Compare. Default: `C:\HPIA`, `Program Files\HP\HPIA` |
| `SwitchDisableServices` | DWORD `1` | **Turn off vendor updates** also disables the Dell Client Management Service when Dell Command Update is the scheduler. `0`: scheduled tasks only (default) |
| `RunVendorDetection` | DWORD `1` | Run the signed detection programs of Lenovo packages while scanning. `0` never runs one, and those packages show Not sure. On by default |

The host of a mirror is trusted for catalogs and downloads, and downloads are still checked against the hash in the catalog. A mirror address that is not https is ignored. A setting that a policy fixes cannot be changed in Settings.

## Group Policy and Intune templates

`PatchVice-ADMX-<version>.zip` (in the release, listed in `SHA256SUMS.txt`) holds the same policies twice:

| Folder | For | Name of the template |
|---|---|---|
| `GPO\PatchVice.admx` and `GPO\en-US\PatchVice.adml` | Group Policy, the Central Store | `Baldissera88.Policies.PatchVice`, the same in every version: the new file replaces the old one and your settings stay |
| `Intune\PatchVice-1.6.admx` and `Intune\en-US\PatchVice-1.6.adml` | Intune, **Devices > Configuration > Import ADMX** | `Baldissera88.Policies.PatchVice.v1_6`, new for each major.minor version |

Every version holds all the policies of the earlier ones. Version 1.6 adds none, so the templates of 1.5 still fit. For Intune, import the new file next to the old one, move your profiles to it, and delete the old one when no profile uses it (Intune allows 20 imported ADMX files at most, and only en-US). The CHANGELOG has a **Policies** list for each version that adds some, so you know when a new import is needed. A zip with a README is made by `./admx-pack.sh` (or `admx-pack.ps1`).

## Command line

PatchVice has three modes for scripts, Intune remediations and Configuration Manager, and the Smart updates switches below. `/install` needs administrator rights. `/` and `-` and `--` are all read, names are not case sensitive, and a value can follow with a space, `=` or `:`.

```text
PatchVice.exe /scan    [/json <file>] [/kind <list>] [/severity critical|recommended|all] [/refresh]
PatchVice.exe /detect  [/kind <list>] [/severity ...] [/json <file>]    exit 1 when updates are available
PatchVice.exe /install [/kind <list>] [/severity ...] [/noreboot] [/dryrun]
                       [/biospassword-file <file>] [/log <file>] [/json <file>] [/refresh]
PatchVice.exe /help
```

The Smart updates switches (1.1):

```text
PatchVice.exe /agent               one cycle of Smart updates: check, plan, install, ask for a restart (SYSTEM)
PatchVice.exe /register            make the scheduled tasks (PatchVice under Program Files, administrator)
PatchVice.exe /unregister          remove them
PatchVice.exe /smartstatus         show the last status and whether the tasks exist
PatchVice.exe /notify              the tray icon and notices, in a user's session (started by its task)
PatchVice.exe /version             print the version, how it is installed and where it runs from, then exit 0
PatchVice.exe /restartnotices      start the notices for the signed-in users (the MSI runs this after an install; administrator)
PatchVice.exe /smartreset holds    clear the holds of the health check on this PC (administrator)
```

The switches of 1.3:

```text
PatchVice.exe /provision [/kind <list>] [/nobios] [/timeout <minutes>] [/maxsize <MB>] [/log <file>]   bring the PC current while Windows is set up (administrator)
PatchVice.exe /rollback /list                 list the driver installs that can be rolled back
PatchVice.exe /rollback <id> /confirm         put the earlier driver back on that device (administrator)
PatchVice.exe /biossettings [/json [<file>]]  show the BIOS settings against the policy
PatchVice.exe /biossettings /apply /confirm [/biospassword-file <file>]   write them for the next restart (administrator)
PatchVice.exe /serviceconfig                  set the options of PatchVice Service and remove old tasks (administrator)
```

The switches of 1.4:

```text
PatchVice.exe /secureboot [/json [<file>]]    the state of the 2023 Secure Boot certificates; exit code 1 when they are not done
PatchVice.exe /compare [/run] [/json [<file>]] [/csv <file>] [/html <file>]   PatchVice against the vendor tool; /run asks the tool for its list (exit 0 the same, 1 different, 2 failed, 4 no vendor tool)
PatchVice.exe /switch /report [/dellexport]   how the vendor tools are set, and the Smart updates settings that match
PatchVice.exe /switch /apply /confirm         turn off the update tasks of the vendor tools (administrator); nothing is uninstalled
PatchVice.exe /switch /undo                   put back what /switch /apply turned off (administrator)
PatchVice.exe /fleetholds /in <csv or folder> /out <file> [/minfailures <n>] [/failrate <percent>] [/overrides <file>]
                                              make the hold feed from the exported Smart updates status (exit 0 written, 2 failed)
```

The switches of 1.5:

```text
PatchVice.exe /approvals /feed <file or folder> [/list]     read the approval list
PatchVice.exe /approvals /feed <file or folder> /add <key> [/version <v>] [/note <text>] [/by <name>]   approve an update
PatchVice.exe /approvals /feed <file or folder> /remove <key> [/version <v>]   withdraw an approval
PatchVice.exe /central [/status]                             the central store and your role
PatchVice.exe /central /setup azure|share /out <file.ps1>    write the set-up script; PatchVice does not run it
```

The switch of 1.5.1:

```text
PatchVice.exe /updatetiming [<log file>]      how long each step of the last update of PatchVice took (exit 0 shown, 2 failed)
```

The switches of 1.6, each exits with 0 when done and 2 when it failed (see [docs/CENTRAL.md](docs/CENTRAL.md)):

```text
PatchVice.exe /central /pause [/reason <text>] [/until <yyyy-MM-ddTHH:mm>] [/ring Pilot|Early|Broad]...   pause Smart updates on the PCs that read the hold list
PatchVice.exe /central /resume                 end the pause
PatchVice.exe /central /report /out <file.html> [/from <yyyy-MM-dd>] [/to <yyyy-MM-dd>] [/customer <name>] [/nopcs]   the report for a customer
PatchVice.exe /central /alerts                 send the alerts that are new, for a scheduled task
```

| Switch | Meaning |
|---|---|
| `/kind <list>` | A comma separated list of `bios`, `driver`, `firmware`, `software`, `dock` and `other`. Without `/kind`, `/scan` shows every kind, while `/detect` and `/install` leave the BIOS out: a BIOS update on the command line must be asked for with `/kind bios`. Policies can cut the list further |
| `/severity <level>` | `critical` is Critical only. `recommended` is Critical and Recommended, and updates the vendor did not rate. `all` is every one. The default is `all` for `/scan` and `recommended` for `/detect` and `/install` |
| `/json <file>` | Write a JSON report (schema 1) with the PC, the catalog used, a summary, the updates, and for `/install` the result of each |
| `/refresh` | Download the vendor catalog again instead of using the saved copy |
| `/noreboot` | Do not run a package that restarts the PC by itself |
| `/dryrun` | Show what would be downloaded and run, and change nothing |
| `/biospassword-file <file>` | A text file whose first line is the BIOS password, or the `.bin` file made by HP's password tool |
| `/log <file>` | Where to write the log of the run. The default is the log folder in `%ProgramData%\PatchVice\Logs` |

**Exit codes**

| Code | Meaning |
|---|---|
| `0` | Done, or nothing to do |
| `1` | Updates were found (`/detect` only) |
| `2` | Failed, or a wrong command line. When some updates failed and a restart is also needed, it is 2 and the text says that a restart is needed |
| `3010` | Done, and a restart is needed |
| `4` | This PC is not supported (no vendor catalog for it), or `/install` is switched off by `ReadOnly` |

`/agent` exits with `0` when it is done, `3010` when a restart is pending and `2` when it failed. `/register`, `/unregister`, `/smartstatus` and `/smartreset holds` exit with `0`, or `2` when they failed or are not run as an administrator.

In PowerShell, `Start-Process -Wait -PassThru` gives the exit code. The policies apply to the command line too.

```powershell
# What is new for this PC, without installing anything
.\PatchVice.exe /scan /json "$env:TEMP\patchvice.json"

# Install drivers, firmware, software and docks that are critical or recommended
.\PatchVice.exe /install /kind driver,firmware,software,dock /severity recommended /noreboot /log C:\Windows\Temp\PatchVice.log

# A BIOS update, with a BIOS password in a file
.\PatchVice.exe /install /kind bios /biospassword-file C:\Temp\bios.txt
```

**Intune remediation.** **Packages > Remediation scripts** writes the scripts for you. The detection script runs `PatchVice.exe /detect` and exits 1 when updates are available, so Intune runs the remediation script, which runs `/install` and exits 0 when it is done, also when a restart is needed (3010), and 1 when it failed. It never restarts the PC. The scripts find `PatchVice.exe` from `HKLM\SOFTWARE\PatchVice` (`InstallDir`), else `%ProgramFiles%\PatchVice`, and by default handle drivers, firmware, software and docks, never the BIOS. For a Configuration Manager configuration item there is a discovery script that writes `True` when nothing is available.

## How PatchVice decides

For every update in the vendor catalog for the model, PatchVice gives one of four answers, and a plain-words reason:

| State | Meaning |
|---|---|
| **Available** | A newer version than the one installed, for hardware or software this PC has |
| **Up to date** | The installed version is the same or newer |
| **Not for this PC** | Other hardware, another Windows version or architecture, or the update's own rules say no |
| **Unknown** | It is for this model, but PatchVice cannot tell the installed version. It is shown, and never ticked |

**Why Unknown is safe.** PatchVice would rather say it does not know than offer an update it cannot justify. When a version is empty, or the installed and the offered version are written in different forms, they are not compared, and the answer is Unknown, never Available. An inbox Microsoft driver is never taken for an old vendor driver: versions are compared only when the provider matches or the vendor names the device. Nothing Unknown is installed unless you tick it yourself.

**How drivers match.** A driver is matched to the hardware by hardware id, from the most to the least exact (the exact id with revision, then subsystem, then vendor and device, then a compatible id). The driver version in the catalog for that device is compared with the installed driver, never the version of the whole package. Where the vendor gives no version, the date is the tie-break.

**The rest.** The BIOS is compared by its version in the vendor's own form. Lenovo rules for what is installed (BIOS levels, embedded controller, drivers, files, registry values, Windows and CPU width) are evaluated on this PC. A package for another architecture is Not for this PC, and ARM64 is read from the PC.

## Sources

PatchVice reads only the catalogs and downloads of your PC's maker, over https. Allow these hosts in a firewall or proxy:

| Vendor | Hosts | What | Checked by |
|---|---|---|---|
| Dell | `downloads.dell.com`, `dl.dell.com` | `catalog/CatalogIndexPC.cab`, the model's catalog, `DriverPackCatalog.cab`, and the files | Authenticode signature of the catalog cab, SHA-256 or MD5 of each file |
| HP | `hpia.hpcloud.hp.com`, `ftp.hp.com`, `ftp.ext.hp.com` | `ref/platformList.cab`, the platform's catalog cab for the Windows version, `HPClientDriverPackCatalog.cab`, and the files | Authenticode signature of the catalog cab, SHA-256 of each file |
| Lenovo | `download.lenovo.com` | `catalog/<machine type>_Win11.xml` (or `_Win10`), the package XML of each update, `cdrt/td/catalogv2.xml` for driver packs, and the files | SHA-256 in each package XML |

PatchVice also talks to these hosts, for features you use:

| Host | Used for |
|---|---|
| `api.github.com`, `github.com`, `objects.githubusercontent.com`, `release-assets.githubusercontent.com` | The check for a new version of PatchVice and its download |
| `login.microsoftonline.com`, `graph.microsoft.com` | The sign-in and the calls of Fleet, Driver approvals, Packages and an Azure central store. Only when you sign in |
| Your central store (`<account>.blob.core.windows.net` or your file share) | Only when you set one: the reports of the PCs, the approval list, holds, the pause and settings |
| Your Teams webhook and mail server | Only when you set up [alerts](docs/CENTRAL.md#alerts), from the administrator PC or server that sends them |
| `*.blob.core.windows.net` | The upload address Intune gives when you publish a BIOS app. No token goes there |
| Azure Application Insights (`dc.services.visualstudio.com` unless the build says otherwise) | Anonymous usage data, only if you turn it on |

With the policies `DellCatalogUrl`, `HpCatalogUrl` and `LenovoCatalogUrl` the host of your mirror is used for that vendor instead of the vendor hosts. The catalogs are kept in `%ProgramData%\PatchVice\Cache` for 24 hours (you can set 1 to 168). A proxy for PatchVice only can be set under **Settings > Updates for this PC**; otherwise the proxy of Windows is used.

## Microsoft Graph permissions

Only the pages for administrators sign in. The scan and the installs never do, and the command line never asks you to sign in. PatchVice signs in to Microsoft Entra ID in your browser, with the Microsoft Graph Command Line Tools app by default (or your own app registration, with `GraphClientId` and `GraphTenant`), and asks for delegated permissions, so it can do only what the signed-in account may do:

| Permission | Used for |
|---|---|
| `openid`, `profile`, `offline_access` | To know who signed in and to stay signed in. The refresh token is kept encrypted for your Windows user |
| `DeviceManagementManagedDevices.Read.All` | **Fleet**: read the Windows devices of Intune and the BIOS version each reports. Read only |
| `DeviceManagementConfiguration.ReadWrite.All` | **Driver approvals**: read the driver update profiles and change approvals (approve, decline, pause) and sync an inventory. **Ring settings as Intune policy**: create, update and assign the three ring profiles |
| `DeviceManagementApps.ReadWrite.All` | **BIOS app for Intune**: create and update the Win32 app and its content, and assign it |
| `GroupMember.Read.All` | Optional, off by default (**Look up groups** in Settings): find groups by name when you assign a published app |

**The central store in Azure** has its own sign-in, with the app registration that the set-up script makes (**PatchVice Central**): Azure Storage `user_impersonation`, to read and write the store as you. To show your role, PatchVice also asks Microsoft Graph which of the three groups you are in, with the Intune sign-in, when you have one. A file share needs no sign-in: your Windows account is used.

The Fleet and Driver approvals permissions are asked for at sign-in unless you turn that off in Settings. The Entra ID account also needs an Intune role that allows what you do (read devices; manage driver update profiles; create apps). An administrator can switch the sign-in off for everyone with `DisableGraphSignIn`.

## Privacy and safety

Scanning, drivers, software, history and reports read this PC and the vendor catalog and change nothing. PatchVice talks to the vendor hosts for your PC's maker, to GitHub to ask for the latest release (shortly after it opens, at most once in 4 hours, and then every 6 hours while it stays open; turn it off in Settings or with a policy), to Microsoft only when you sign in, and, only if you turn it on, to Azure Application Insights with [anonymous usage data](PRIVACY.md). From 1.5, if you set a central store or a status place, a PC and the administrator's app also talk to that share or storage account, which is yours. From 1.6, if you set up alerts, they go to your Teams webhook and mail server. It talks to nothing else.

- **What goes to a vendor.** Only requests for catalogs and update files. The model id of your PC is in the address of the catalog (such as `0BDA` for Dell, the platform id for HP and the machine type for Lenovo), because that is how the vendor publishes them. No name, serial number, user or tenant is sent. See [PRIVACY.md](PRIVACY.md).
- **Downloads are checked.** https only, to an allow-list of vendor hosts (and your mirror hosts). A catalog cab whose signature fails is refused. A file whose hash does not match is deleted and never run.
- **BIOS updates are careful.** Never on battery unless you allow it, never without a clear confirmation, BitLocker suspended, and the BIOS password kept in memory only and never logged.
- **Status reports go to your own store.** Only when a PC has the policy `StatusDrop`. Nothing is sent to the author of PatchVice. See [PRIVACY.md](PRIVACY.md).
- **Usage data is off until you turn it on.** PatchVice asks once. It sends once a day the version, the Windows build, the theme, which features you used and how often, and the type of a crash, and never a name, a path, a serial number or a log line. **Settings > Privacy > What is sent** shows the next message exactly as it is sent. The policy `DisableUsageData` turns it off for everyone.
- **What PatchVice keeps on a PC.** Logs, the history, the catalog cache and downloads in `%ProgramData%\PatchVice` (readable by SYSTEM and Administrators only), settings in `HKCU\Software\PatchVice`, and the Intune sign-in encrypted for your Windows user.

How PatchVice protects the PC, what a download is checked against and how to report a vulnerability are in [SECURITY.md](SECURITY.md).

## Limitations

- PatchVice updates what the vendor catalogs offer. A driver the vendor does not list for the model is not found, and a vendor catalog is only as current as the vendor makes it.
- Software updates are for the vendor's own software. Browsers and other apps through winget are planned, see [ROADMAP.md](ROADMAP.md).
- HP does not always publish a catalog for the newest Windows version of a model. PatchVice then uses the catalog of the Windows version it does have and says so in the scan notes.
- The central store in Azure works in the public Azure cloud only. The central parts of 1.5.0 and 1.6.0 have not yet been run on real systems.
- Fleet compares BIOS versions only. The BIOS version Intune reports is as good as the last sync of the device, and for Dell the system id has to be given once per model, because Intune does not tell it.
- Driver approvals use the Windows Update for Business driver profiles of Microsoft Graph, which are in the beta endpoint and may change.
- The exe and MSI are unsigned. SmartScreen warns on downloaded copies, and AppLocker or WDAC need them signed with your own certificate.

## Try it without a PC of that make

```text
PatchVice.exe --demo dell
PatchVice.exe --demo hp
PatchVice.exe --demo lenovo
```

Opens a made-up PC with typical updates for that make. Nothing is read from the PC, the network or the registry, nothing is installed, and the Fleet and Packages pages show made-up devices. See [docs/TESTING.md](docs/TESTING.md).

## Build from source

On Windows, with the C# compiler that ships with .NET Framework:

```powershell
.\build.ps1          # PatchVice.exe
.\build.ps1 -Msi     # and PatchVice.msi, with WiX Toolset 3
.\bump.ps1 1.1.0     # set a new version
```

On Linux, with Mono and msitools: `./build.sh` builds the exe, `./package.sh` the exe and the MSI, `./tests/run.sh` runs the tests, `./admx-pack.sh` makes the policy templates zip, `./release-check.sh` checks a release before it is built, and `./bump.sh 1.1.0` sets a new version. The [GitHub workflow](.github/workflows/build.yml) builds and tests on every push. [docs/RELEASE.md](docs/RELEASE.md) describes how a release is made, and [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) how PatchVice is built.

## More documentation

| Page | Holds |
|---|---|
| [docs/GUIDE.md](docs/GUIDE.md) | A guide for supporters and administrators: each page, the common tasks, troubleshooting and exit codes |
| [PRIVACY.md](PRIVACY.md) | What PatchVice reads, keeps and sends, where, and how to delete or turn it off |
| [SECURITY.md](SECURITY.md) | What PatchVice runs, how downloads are verified, and how to report a vulnerability |
| [docs/CENTRAL.md](docs/CENTRAL.md) | The central store: set-up, roles, pause, rollout, customer report, alerts, approve first, central settings and troubleshooting |
| [docs/SMART-UPDATES.md](docs/SMART-UPDATES.md) | Smart updates: the rules, rolling out with Intune or Configuration Manager, and avoiding two update sources |
| [docs/TESTING.md](docs/TESTING.md) | How to try PatchVice with the demo and on lab machines |
| [docs/RELEASE.md](docs/RELEASE.md) | How a release is made |
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) | The design: sources, layers, flow and safety rules |
| [CHANGELOG.md](CHANGELOG.md) | Every version |
| [ROADMAP.md](ROADMAP.md) | What is planned |

## Companions

PatchVice belongs to a family of tools for endpoint management, with the same look and the same Help and Settings:

| App | For |
|---|---|
| [LogVice](https://github.com/Baldissera88/LogVice) | A log viewer for ConfigMgr, Intune and Windows logs. The install logs of PatchVice open in it |
| [PolicyVice](https://github.com/Baldissera88/PolicyVice) | An inspector for Intune and MDM policies |
| [TrackVice](https://github.com/Baldissera88/TrackVice) | Follows installations in SCCM and Intune Autopilot as they happen |
| [PxeVice](https://github.com/Baldissera88/PxeVice) | Gets a machine PXE booting again in Configuration Manager |
| [PackVice](https://github.com/Baldissera88/PackVice) | Packages MSI and EXE installers for deployment |
| [NotifyVice](https://github.com/Baldissera88/NotifyVice) | Sends a message to all or selected Intune devices |

## Roadmap

What is planned next is in [ROADMAP.md](ROADMAP.md).

## Contributing

Bugs and ideas are welcome: **Help > Report a problem** and **Suggest a feature** fill in a GitHub issue for you, and show exactly what goes along. Code changes are not taken as pull requests; describe the change in an issue instead.

## License

PatchVice is under the [Vice Tools License](LICENSE) 1.0. You may download, install and use it free of charge, for yourself, inside your organization and when you work for your customers, and deploy the official releases to the devices you manage with Intune, Configuration Manager or Group Policy. Without written permission you may not copy, change, translate or build on the source code, share, publish, sell or host PatchVice or its source code for others, or remove the copyright notices. The source code is public so you can see what PatchVice does, and that does not give you more rights than the license. The names PatchVice, LogVice, TrackVice and the others may only be used to refer to the software.

For other uses or questions, write to [dbal.itx@gmail.com](mailto:dbal.itx@gmail.com).

## Author

Daniel L. Baldissera
