<p align="center">
  <img src="docs/images/logo.png" alt="PatchVice logo" width="112">
</p>

<h1 align="center">PatchVice</h1>

<p align="center">
  <img alt="Version 1.6.3" src="https://img.shields.io/badge/version-1.6.3-005fb8">
  <a href="../../actions/workflows/build.yml"><img alt="Build" src="../../actions/workflows/build.yml/badge.svg"></a>
  <img alt="Windows 10, 11 and Server 2016 or later" src="https://img.shields.io/badge/Windows-10%20%7C%2011%20%7C%20Server%202016%2B-0078d4">
  <img alt=".NET Framework 4.5 or later, included in Windows" src="https://img.shields.io/badge/.NET%20Framework-4.5%2B%20(in%20Windows)-512bd4">
  <img alt="No dependencies" src="https://img.shields.io/badge/dependencies-none-0f7b0f">
  <a href="LICENSE"><img alt="Vice Tools License" src="https://img.shields.io/badge/license-Vice%20Tools%20License-6b4fbb"></a>
</p>

PatchVice finds and installs BIOS, driver and firmware updates on Dell, HP and Lenovo PCs, from the makers' own catalogs, in one Windows app. It is for supporters who fix one PC and for administrators who keep many PCs current.

**[Download](https://github.com/Baldissera88/PatchVice/releases/latest)** · **[Get started](docs/START.md)** · **[Help](docs/HELP.md)**

![PatchVice Home: 8 updates for a Dell Latitude 7440, 1 of them a critical BIOS update](docs/images/patchvice-home.png)

## What it does

- **Find updates.** One scan compares the PC with the maker's catalog for the model. Each update has a reason in plain words: why it is offered, or why not.
- **Install them safely.** Downloads are checked before they run. The BIOS comes last, needs AC power, and BitLocker is suspended for it.
- **Keep PCs current by themselves.** Smart updates install in rings and collect restarts into one restart window. A list tells you [every case in which a PC is restarted](docs/SMART-UPDATES.md#when-does-patchvice-restart-a-pc).
- **See all PCs.** Fleet shows BIOS versions and update status from Intune. Central shows the PCs that report to a store of your own, and can pause, approve and hold updates.
- **Build what you deploy.** Make a BIOS app for Intune, driver packs for Configuration Manager, remediation scripts, and an app that updates new PCs during Autopilot.
- **Manage it with policy.** 89 policies for Group Policy and Intune, and a command line with exit codes.
- **Get back and find out.** Each install has a log and a line in the history. A driver can be rolled back.

It does not need Dell Command Update, HP Image Assistant or Lenovo System Update.

## How mature is it

| Label | Meaning |
|---|---|
| **Stable** | Used on real PCs |
| **Beta** | Complete and covered by automatic tests, but not yet proven on enough real systems. Try it on lab PCs first |

| Part | Label |
|---|---|
| Scan, install, Drivers, History and reports on **Lenovo** PCs | **Stable** |
| The MSI, and updates of PatchVice itself | **Stable** |
| Scan, install, Drivers, History and reports on **Dell and HP** PCs | Beta |
| Smart updates | Beta |
| Fleet, driver approvals, packages and publishing to Intune | Beta |
| BIOS settings | Beta |
| Provisioning, for Autopilot and task sequences | Beta |
| Remote PC | Beta |
| Central: pause, rollout, approvals, holds, settings, customer report and alerts | Beta |
| The scripts for other update tools | Beta |

The app shows a chip **Beta** on the pages Central, Remote PC, Fleet and Packages. Smart updates start in Report only instead: they show a plan and install nothing until you choose **On**.

## Download

Get the files from the [latest release](https://github.com/Baldissera88/PatchVice/releases/latest).

| File | Use it when |
|---|---|
| `PatchVice.msi` | You install PatchVice on a PC or deploy it to many. Smart updates need it |
| `PatchVice.exe` | You want to scan and install by hand without installing PatchVice, for example from a USB stick |
| `PatchVice-ADMX-<version>.zip` | You set policies with Group Policy or Intune |
| `SHA256SUMS.txt` | You check a download, with `Get-FileHash .\PatchVice.msi -Algorithm SHA256` |

- **The files are not code signed.** SmartScreen warns on the first start. Compare the hash, then choose **More info** and **Run anyway**. AppLocker and App Control for Business (WDAC) need them signed with your own certificate.
- **You need** Windows 10, Windows 11 or Windows Server 2016 or later, and a Dell, HP or Lenovo PC. .NET Framework 4.5 or later is part of Windows.
- **To install updates** you need administrator rights. A scan needs none.
- **To try it without such a PC,** run `PatchVice.exe --demo dell`, `--demo hp` or `--demo lenovo`. It opens a made-up PC and installs nothing.

## Start here

| You want to | Read |
|---|---|
| Install your first update, and then turn on Smart updates | [Get started](docs/START.md) |
| Know what a page or a button does | [The pages of PatchVice](docs/GUIDE.md) |
| Install PatchVice on many PCs, with Intune, Configuration Manager or Group Policy | [Deploy](docs/DEPLOY.md) |
| Know how Smart updates decide, and when a PC restarts | [Smart updates](docs/SMART-UPDATES.md) |
| See, pause and approve updates for all PCs from one place | [Central](docs/CENTRAL.md) |
| Look up a policy, a command, an exit code or a host for the firewall | [Reference](docs/REFERENCE.md) |
| Solve a problem, or know the limits | [Help](docs/HELP.md) |
| Answer questions about data and security | [Privacy](PRIVACY.md) and [Security](SECURITY.md) |
| Test PatchVice before you use it | [Testing](docs/TESTING.md) |
| See what changed, or what comes next | [Changelog](CHANGELOG.md) and [Roadmap](ROADMAP.md) |

## More pictures

**Updates:** what is new for this PC, with a tick for each.

![The Updates page with the updates grouped as BIOS, Drivers, Firmware and Software](docs/images/patchvice-updates.png)

**Smart updates:** what waits and why, and the next restart window.

![Smart updates: what waits and why, the next restart window and the health check](docs/images/patchvice-smart.png)

**Fleet:** BIOS versions by model, from Intune.

![Fleet: Intune devices by vendor and model, with how many are behind on BIOS](docs/images/patchvice-fleet.png)

**Central:** every PC that reports to your store.

![Central, Devices: the PCs that report to the store, with counts and the chosen PC](docs/images/patchvice-central-devices.png)

## Privacy

PatchVice asks the PC maker only for the catalog of the model and the update files, and never sends your name, a serial number or a computer name. It has no server: reports and alerts go only to places that you set up yourself. Anonymous usage data is off until you turn it on. See [Privacy](PRIVACY.md).

## Companions

PatchVice belongs to a family of tools with the same look:

- [LogVice](https://github.com/Baldissera88/LogVice) reads logs of Configuration Manager, Intune and Windows. The install logs of PatchVice open in it
- [PolicyVice](https://github.com/Baldissera88/PolicyVice) shows the Intune and MDM policies of a PC
- [TrackVice](https://github.com/Baldissera88/TrackVice) follows installations in Configuration Manager and Autopilot
- [PxeVice](https://github.com/Baldissera88/PxeVice) gets a PC to start from the network again in Configuration Manager
- [PackVice](https://github.com/Baldissera88/PackVice) packages MSI and EXE installers
- [NotifyVice](https://github.com/Baldissera88/NotifyVice) sends messages to Intune devices

## Contributing

Bugs and ideas are welcome. **Help > Report a problem** and **Suggest a feature** fill in a GitHub issue for you. Pull requests are not taken, so describe the change in an issue. To build PatchVice from source, see [Build and release](docs/dev/RELEASE.md#build-from-source).

## Licence

PatchVice is free to use under the [Vice Tools License](LICENSE) 1.0: for yourself, in your organization and for your customers. You may deploy the official releases to the devices you manage. Without written permission you may not copy, change, share, sell or host PatchVice or its source code for others, or remove the copyright notices. The licence text decides.

For other uses, write to [dbal.itx@gmail.com](mailto:dbal.itx@gmail.com).

## Author

Daniel L. Baldissera
