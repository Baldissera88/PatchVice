# Get started

This page takes you from the download to the first installed update on one PC, and then to updates that install by themselves. It takes one Dell, HP or Lenovo PC and an administrator account. Use a lab PC if you can.

1. [Install PatchVice](#1-install-patchvice)
2. [Scan the PC](#2-scan-the-pc)
3. [Install your first update](#3-install-your-first-update)
4. [Turn on Smart updates in Report only](#4-turn-on-smart-updates-in-report-only)
5. [Read the plan](#5-read-the-plan)
6. [Switch to On](#6-switch-to-on)

## 1. Install PatchVice

1. Download `PatchVice.msi` and `SHA256SUMS.txt` from the [latest release](https://github.com/Baldissera88/PatchVice/releases/latest).
2. Check the download. Open PowerShell in the folder with the files and run:

   ```powershell
   Get-FileHash .\PatchVice.msi -Algorithm SHA256
   Get-Content .\SHA256SUMS.txt
   ```

   The two long codes for `PatchVice.msi` must be the same. If they are not, delete the file and download it again.
3. Open `PatchVice.msi`. Windows SmartScreen can warn you, because the files are not code signed. Choose **More info** and then **Run anyway**.
4. In the Start menu, right-click **PatchVice** and choose **Run as administrator**.

You need Windows 10, Windows 11 or Windows Server 2016 or later, and an internet connection to the PC maker. Nothing else has to be installed.

**Only want to look?** Download `PatchVice.exe` and start it without installing. It can scan the PC and install updates. For Smart updates you need the MSI. To see PatchVice with a made-up PC, run `PatchVice.exe --demo dell`.

## 2. Scan the PC

1. On **Home**, press **Scan now**. PatchVice reads the PC and downloads the maker's list of updates for the model. This list is called the catalog. The scan changes nothing.
2. Read the headline. It says how many updates are new and how many are critical.

![Home after a scan: the headline, the PC and the quick actions](images/patchvice-home.png)

If Home says that the catalog cannot be reached, see [Help](HELP.md#the-catalog-cannot-be-reached).

## 3. Install your first update

Start with one driver, not the BIOS.

1. Open **Updates**. Select a row to read why PatchVice offers the update.
2. Press **Select none**, and then tick one driver that is **Recommended**. A network or display driver can cut the connection or blank the screen for a moment.
3. Press **Install selected**, read the list, and press **Install**.
4. Wait until the update says that it is done.
5. Open **History**. The new line says **Installed**, or **Installed, restart needed**. In the second case, save your work and restart the PC. PatchVice does not do it for you.

![The Updates page: groups, versions and a tick for each update](images/patchvice-updates.png)

A grey box with **Can't check** means that PatchVice cannot tell what is installed. It leaves that update to you.

To install the rest, press **Select recommended**. Before you install a BIOS, plug in the PC and read [Install a BIOS update](GUIDE.md#install-a-bios-update).

You can stop here and use PatchVice by hand. Go on if you want the PC to keep itself current.

## 4. Turn on Smart updates in Report only

Smart updates install updates in the background. Updates that need a restart are collected into one restart window. Smart updates are **Beta**: complete and tested automatically, but not yet proven on enough real systems. Try them on a lab PC first.

1. Open **Smart updates**.
2. Press **Turn on**. This starts the mode **Report only**. PatchVice makes a plan, but it installs nothing and never restarts the PC.
3. Under **Settings**, find the row **Preset** and choose how fast the PC gets updates:

   | Preset | What it does |
   |---|---|
   | **Careful** | One restart window a month, and no BIOS updates. It only reminds, and never restarts the PC while someone is signed in |
   | **Balanced** | One window a week, Wednesday from 17:00. It is what a new PC has. It restarts the PC 48 hours after the install if nobody did, but only when it is safe |
   | **Fast** | A window every day and no wait after the vendor's release. For test PCs |

4. Press **Run now** at the top, wait a few minutes, and open the page again.

![Smart updates in Report only, with the button Switch to On](images/patchvice-smart-report.png)

If the page is read only, a policy sets the values. See [Help](HELP.md#the-smart-updates-page-is-read-only).

## 5. Read the plan

Look at **What waits and why**. Each update has a reason and often a date. These are the most common:

| Reason | What it means |
|---|---|
| **Waiting period** | PatchVice waits some days after the vendor's release, so that others find a bad update first |
| **Restart window** | The update needs a restart and waits for the next window |
| **Waits for a quiet moment** | The update can blank the screen or drop a call, so it waits until the PC is locked or idle |
| **Needs a decision** | PatchVice cannot check it and does not install it |

The other reasons are in [An update waits](HELP.md#an-update-waits).

Then check three things:

1. **Next restart window** is a time that suits the person at the PC.
2. **Other update tools on this PC** is empty. If it names a tool, turn off the updates there first. Two tools replace each other's drivers. [What to change](SMART-UPDATES.md#other-update-tools) is listed for each tool.
3. No update is in the plan that you do not want.

![Smart updates: the plan, with a reason for each update](images/patchvice-smart.png)

Leave the PC in Report only for a few days if you want to see how the plan changes.

## 6. Switch to On

1. On **Smart updates**, press **Switch to On**.
2. Press **Run now**, or wait. PatchVice runs by itself every 2 hours.

This is what happens now:

- Updates that need no restart install when nobody is disturbed.
- Updates that need a restart install in the restart window. Then a notice asks for the restart, with **Restart now**, **Restart tonight** and **Remind me later**.
- When the deadline passes, PatchVice restarts the PC after a countdown of 15 minutes. It does this only outside active hours, after two notices, and not while someone works or is in a call. With the preset Careful it never does.
- When nobody is signed in during the restart window, the PC restarts after 60 seconds.
- After the restart PatchVice checks the devices. An update that broke one is put on hold.

![The notice that asks for a restart](images/patchvice-notice.png)

**To stop it,** choose **Report only** or **Off** in the row **Smart updates**.

## Where to go next

| You want to | Read |
|---|---|
| Know every case in which a PC is restarted | [When does PatchVice restart a PC?](SMART-UPDATES.md#when-does-patchvice-restart-a-pc) |
| Use these settings on another PC | [Export settings](SMART-UPDATES.md#where-the-settings-come-from) |
| Install PatchVice on many PCs | [Deploy](DEPLOY.md) |
| Know what a button does | [The pages of PatchVice](GUIDE.md) |
| Solve a problem | [Help](HELP.md) |
