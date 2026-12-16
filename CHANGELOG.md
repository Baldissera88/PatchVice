# Changelog

All versions of PatchVice, newest first.

### At a glance

| Version | Highlights | Upgrade |
|---|---|---|
| **1.0.0** (latest) | First release. BIOS, driver, firmware, dock and vendor software updates for Dell, HP and Lenovo from the vendors' own catalogs, with verified downloads and a safe BIOS install. For administrators: a fleet view of BIOS versions, driver approvals for Windows Update for Business, a BIOS app for Intune, driver packs for Configuration Manager and remediation scripts | First release. Run the MSI, or use the portable exe |

![PatchVice 1.0.0: Home in the Vice theme](docs/images/patchvice-home.png)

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
| PatchVice.msi | Run the 1.0.0 MSI. It installs per machine and needs no restart. Later versions upgrade it in place |
| PatchVice.exe (portable) | Copy PatchVice.exe to a folder and run it. Installing updates needs administrator rights |

| MSI setting | Value |
|---|---|
| Install command | `msiexec /i PatchVice.msi /qn` |
| Uninstall command | `msiexec /x {5AAC21CF-1753-42AD-8C70-A3ADFF6D1830} /qn` |
| Product code (1.0.0) | `{5AAC21CF-1753-42AD-8C70-A3ADFF6D1830}` |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (the same for every version) |

In Intune or Configuration Manager, add 1.0.0 as a new app that detects the product code. Later versions have a new product code: add them as a new app that supersedes the earlier one.
