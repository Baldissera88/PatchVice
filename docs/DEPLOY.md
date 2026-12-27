# Deploy

This page is for administrators who install PatchVice on many PCs, with Intune, Configuration Manager or Group Policy. To try it on one PC first, follow [Get started](START.md).

**On this page**

- [Choose how to install updates](#choose-how-to-install-updates)
- [Install the MSI](#install-the-msi)
- [Add the app in Intune](#add-the-app-in-intune)
- [Add the app in Configuration Manager](#add-the-app-in-configuration-manager)
- [Add the policy templates](#add-the-policy-templates)
- [Roll out Smart updates with Intune](#roll-out-smart-updates-with-intune)
- [Roll out Smart updates with Configuration Manager or Group Policy](#roll-out-smart-updates-with-configuration-manager-or-group-policy)
- [Update with remediation scripts](#update-with-remediation-scripts)
- [Roll out one BIOS with Intune](#roll-out-one-bios-with-intune)
- [Update a PC while Windows is set up](#update-a-pc-while-windows-is-set-up)
- [PCs behind a firewall](#pcs-behind-a-firewall)
- [Update PatchVice](#update-patchvice)
- [Uninstall PatchVice](#uninstall-patchvice)

## Choose how to install updates

First install the MSI on the PCs. Then choose **one** way for each PC to get its updates.

| You want | Use | Maturity |
|---|---|---|
| PCs that keep themselves current, in rings, with one restart window | [Smart updates with Intune](#roll-out-smart-updates-with-intune) or [with Configuration Manager or Group Policy](#roll-out-smart-updates-with-configuration-manager-or-group-policy) | Beta |
| Updates on a schedule that you control in Intune or Configuration Manager, with no restart by PatchVice | [Remediation scripts](#update-with-remediation-scripts) | Beta |
| One BIOS version on one model | [A BIOS app](#roll-out-one-bios-with-intune) | Beta |
| New PCs that are current before the user gets them | [Provisioning](#update-a-pc-while-windows-is-set-up) | Beta |
| A supporter who updates one PC by hand | The MSI alone, and [the Updates page](GUIDE.md#updates) | Stable on Lenovo, Beta on Dell and HP |

**Beta** means complete and covered by automatic tests, but not yet proven on enough real systems. Try it on lab PCs first.

Provisioning and BIOS apps can be used next to Smart updates. Do not use remediation scripts that install updates on a PC with Smart updates.

## Install the MSI

The MSI installs for the whole PC into `%ProgramFiles%\PatchVice`. It adds a Start menu shortcut and PatchVice Service, needs no restart, and upgrades an earlier version in place.

| Setting | Value |
|---|---|
| Install command | `msiexec /i PatchVice.msi /qn` |
| Uninstall command | `msiexec /x {EC6E034E-4E85-4EC7-81FC-6E5685A841A2} /qn` |
| Detection | MSI product code `{EC6E034E-4E85-4EC7-81FC-6E5685A841A2}` (version 1.6.3) |
| Upgrade code | `{9AD6C369-19E0-45D5-8EBB-1D5904BAD683}` (the same for every version) |
| Install as | System |

**You do not need the property `SMARTUPDATES=1`.** `msiexec /i PatchVice.msi SMARTUPDATES=1 /qn` asks for the scheduled tasks of Smart updates. The MSI also installs PatchVice Service, which does the same work and takes the tasks away again. Install commands that have the property keep working. The property does not turn Smart updates on: a policy, the central settings or the Smart updates page does that.

**The files are not code signed.** SmartScreen warns when a person starts a downloaded copy. AppLocker and App Control for Business (WDAC) need the files signed with your own certificate.

**The portable `PatchVice.exe`** needs no install and suits a USB stick, a share or a jump server. It has no service. Smart updates need `PatchVice.exe` to be under Program Files, so use the MSI for them.

## Add the app in Intune

1. Pack `PatchVice.msi` as a Win32 app (`.intunewin`) and add it in Intune.
2. Use the install and uninstall commands from [Install the MSI](#install-the-msi), and the install behaviour **System**.
3. For detection choose **MSI** and the product code of the version.
4. Assign the app to a pilot group of devices first.

You can assign it during Autopilot too. Smart updates [wait until Windows is set up](SMART-UPDATES.md#while-windows-is-being-set-up).

## Add the app in Configuration Manager

1. Create an application from `PatchVice.msi`.
2. Use the install and uninstall commands from [Install the MSI](#install-the-msi), and install for the system.
3. Detect the product code of the version.
4. Deploy it to a pilot collection first.

Each version has a new product code. Add it as a new application that supersedes the earlier one.

## Add the policy templates

`PatchVice-ADMX-<version>.zip` is in each [release](https://github.com/Baldissera88/PatchVice/releases/latest). It has the same policies twice, because Group Policy and Intune handle a new version in different ways. Every policy is explained in the [Reference](REFERENCE.md#policies).

| | Group Policy | Intune |
|---|---|---|
| Files | `GPO\PatchVice.admx` and `GPO\en-US\PatchVice.adml` | `Intune\PatchVice-1.6.admx` and `Intune\en-US\PatchVice-1.6.adml` |
| Where | The Central Store, and its `en-US` folder | **Devices > Configuration > Import ADMX** |
| Name of the template | `Baldissera88.Policies.PatchVice`, the same in every version | `Baldissera88.Policies.PatchVice.v1_6`, new for each major.minor version |
| A new version | Replace the old files. Your settings stay | Import the new files next to the old, move your profiles, then delete the old |
| You find the policies under | **Computer Configuration > Administrative Templates > PatchVice** | An **Imported Administrative templates** profile |

- Every version holds all the policies of the earlier ones. The [changelog](../CHANGELOG.md) has a **Policies** list for each version that adds some. When it lists none, you need no new import. The templates of 1.5 fit version 1.6.
- Intune takes at most 20 imported ADMX files and only the language en-US. The two files need the same name. The template needs no other ADMX file.
- If you use only a few settings, you can set the registry values with a custom profile instead.

## Roll out Smart updates with Intune

Read [Smart updates](SMART-UPDATES.md) first, above all [when a PC is restarted](SMART-UPDATES.md#when-does-patchvice-restart-a-pc).

1. **Install the MSI** on the PCs.
2. **Make three groups** of devices: Pilot, Early and Broad. Put each device in only one. Put IT staff and a few volunteers from every model in Pilot and Early, so a bad update shows up there first.
3. **Set the policies of each ring.** Choose one way:

   | Way | What you do |
   |---|---|
   | From PatchVice | **Packages > Smart updates rollout > Publish to Intune...**. PatchVice makes one profile for each ring, see [Ring settings as Intune policy](GUIDE.md#smart-updates-rollout) |
   | By hand | [Import the template](#add-the-policy-templates) and wait for **Available**. Make one Imported Administrative templates profile for each ring. In **PatchVice > Smart updates** set **Ring** to the ring, and set the mode as in step 4 |

4. **Start in Report only.** Set the policy **Mode** (`SmartMode`) to Report only in each profile, before you assign it. The profiles that PatchVice makes have the mode **On**, and publishing them again sets it back to On.
5. **Assign** each profile to its group.
6. **Collect the status.** Press **Save status remediation...** under **Packages > Smart updates rollout**. In Intune make a remediation with the exact name `PatchVice Smart updates status`, with `Report-PatchViceSmartStatus.ps1` as the detection script and no remediation script. Run it daily. Intune shows a PC with a restart pending or a health problem as **With issues**.
7. **Look at the result** in PatchVice, on **Fleet > Smart updates**. A [central store](CENTRAL.md) shows more.
8. **Switch to On**, first for Pilot, then Early, then Broad. Look at the status between the steps.

To move a PC to another ring, change its group. Its next run uses the new ring.

**Mode and Turn on Smart updates.** When **Mode** is set it wins over **Turn on Smart updates** (`SmartUpdates`), except that a `SmartUpdates` of 0 stays off. `SmartUpdates` alone means On.

**PCs that have `PatchVice.exe` but not the MSI** have no service and need the scheduled tasks. Run `Register-PatchViceSmartUpdates.ps1` as a platform script, not as the signed-in user and in 64-bit PowerShell. `Unregister-PatchViceSmartUpdates.ps1` removes them. `PatchVice.exe` must be under Program Files.

![Packages, Smart updates rollout: scripts, ring files, templates and the hardware inventory file](images/patchvice-smart-rollout.png)

## Roll out Smart updates with Configuration Manager or Group Policy

1. **Install the MSI** on the PCs.
2. **Set the policies of each ring.** Choose one way:

   | Way | What you do |
   |---|---|
   | Group Policy | [Add the template](#add-the-policy-templates) to the Central Store. Make one GPO for each ring, with **Ring** and **Mode** under **PatchVice > Smart updates** |
   | Registry file | **Packages > Smart updates rollout** saves one `.reg` file for each ring. Run it on the collection of the ring, for example `regedit /s PatchVice-Smart-Early.reg` |

3. **Start in Report only,** read the status, and then switch to On ring by ring, as in Intune. The `.reg` files set the mode On. Each has a line in its comments that you can use for Report only.
4. **Collect the status with hardware inventory.** Press **Save ConfigMgr MOF...** under **Packages > Smart updates rollout**. Add `PatchVice-Smart-configuration.mof` to the end of `configuration.mof` on the site server. Then import `PatchVice-Smart-import.mof` under **Administration > Client Settings > Default Client Settings > Hardware Inventory > Set Classes > Import**, and turn on the class **PatchVice Smart updates**.
5. **Make a baseline if you want one.** A configuration item can test that `HKLM\SOFTWARE\PatchVice\Smart\HealthProblems` is 0, and that `RestartPending` does not stay past `RestartDeadline`.

PCs that have `PatchVice.exe` under Program Files but not the MSI need the tasks: run `PatchVice.exe /register` as SYSTEM.

## Update with remediation scripts

Use this when you want updates on the schedule of Intune or Configuration Manager. PatchVice then never restarts the PC. Do not use it on PCs with Smart updates.

1. Install `PatchVice.msi` on the PCs.
2. In PatchVice open **Packages > Remediation scripts**. Choose the kinds and leave the BIOS off. Choose the least severe update to install; **Recommended and critical** is a good start. Press **Save the scripts to a folder**.
3. In Intune go to **Devices > Scripts and remediations > Create**. Use `Detect-PatchViceUpdates.ps1` as the detection script and `Remediate-PatchViceUpdates.ps1` as the remediation script.
4. Set **Run this script using the logged-on credentials** to **No** and **Run script in 64-bit PowerShell** to **Yes**. Leave **Enforce script signature check** off unless you sign the scripts.
5. Assign it to a pilot group with a daily schedule. Look at the output, which lists the updates found.
6. Assign it to more PCs after a week.

| Script | What it does |
|---|---|
| `Detect-PatchViceUpdates.ps1` | Runs `/detect`. Exits with 1 when updates are available, so Intune runs the second script |
| `Remediate-PatchViceUpdates.ps1` | Runs `/install`. Exits with 0 when it is done, also when a restart is needed, and with 1 when it failed |
| `Discover-PatchViceUpdates.ps1` | For a Configuration Manager configuration item with the data type Boolean. Writes `True` when nothing is available. Use the second script as its remediation |

- By default they handle drivers, firmware, software and docks, never the BIOS. For a BIOS use a BIOS app.
- They find `PatchVice.exe` from the registry (`InstallDir` in `HKLM\SOFTWARE\PatchVice`), else in `%ProgramFiles%\PatchVice`.
- A PC that needs a restart has 3010 in its log and restarts when the user does it.
- The policies `AllowedKinds` and `ReadOnly` limit the scripts too.

## Roll out one BIOS with Intune

A wrong BIOS can cost you a PC, so go in steps. How to build the app is in [BIOS app for Intune](GUIDE.md#bios-app-for-intune).

1. **Build the app for one model.** Read the scripts and the README it makes.
2. **IT and lab PCs first,** 5 to 10 of that model, as **Required**. Check that the BIOS version changes, that BitLocker is on again, and that no PC asks for the recovery key.
3. **A pilot of users next,** about 5 to 10 percent. Use the restart grace period of Intune and send a clear message.
4. **Then everyone else** with that model, in waves. Stop if one step shows a failure.
5. **Check the effect** on the Fleet page: how many devices are behind before and after.

- Make one app for each model, or for each group of system ids that share a package. The app has a requirement, so a PC of another model never runs it.
- PCs on battery do not install. Look for devices that stayed on battery in the install status of the app.
- For a newer BIOS, make a new app that supersedes the old one, or update the content, and start again with the lab PCs.

## Update a PC while Windows is set up

`PatchVice.exe /provision` brings a new PC current before the user gets it. It shows no notices and asks no questions. It never restarts the PC: it returns 3010, and Intune or the task sequence restarts.

Use both parts: `/provision` for the updates during the setup, and the MSI for everything after. Smart updates install nothing until Windows is set up. They later install what `/provision` left over.

### Autopilot

1. Open **Packages > Provisioning app for Intune**. Build the app and publish it.
2. Assign the app as **Required** to the device group that your Autopilot devices join, or to **All devices**. An app that is assigned to users is not installed in the device phase.
3. In the Intune admin center go to **Devices > Enrollment > Windows enrollment** and open the profile of the **Enrollment Status Page**. Turn on **Show app and profile configuration progress**. Under **Block device use until these required apps are installed** choose **Selected** and the app.
4. Set **Show an error when installation takes longer than the specified number of minutes** higher than the time the app needs. The page allows 60 minutes by default. The app takes up to 30 minutes by default, plus downloads.
5. Try it with a pilot group first, above all with BIOS updates.

The restart is done at the end of the device phase. The app runs as System in 64-bit, with the install command `powershell.exe -ExecutionPolicy Bypass -NoProfile -File Install-PatchViceProvision.ps1`. The code 0 is success, 3010 is a soft restart, and every other code is a failure.

### A Configuration Manager task sequence

1. Add a package with `PatchVice.exe`.
2. After the step that sets up Windows, add **Run Command Line** with `PatchVice.exe /provision` and the success codes `0 3010`. It must run in the full Windows. In Windows PE it exits with 4.
3. Add a **Restart Computer** step after it, with the condition that the task sequence variable `SMSTSRebootRequested` equals `True`.

### What `/provision` installs

- **Kinds.** BIOS, drivers, firmware and docks. Software only when `/kind` names it. `/nobios` leaves the BIOS out.
- **Order.** Drivers and docks first, then network drivers, then firmware, and the BIOS last. After the network drivers PatchVice waits up to 3 minutes for the network to come back.
- **Limits.** 30 minutes in all (`ProvisionTimeoutMinutes`) and 1024 MB for one item (`ProvisionMaxItemMB`). When the time is used, the rest is skipped.
- **Skipped, not failed.** A BIOS or firmware update that has no AC power, that could not be downloaded, or that waits for a pending restart. PatchVice ignores the pending restart when the PC started less than 10 minutes ago. A package that restarts the PC by itself is skipped too.
- **BIOS settings.** With the policy `BiosSettingsEnforce` they are written before the restart is asked for.

The exit codes, the log and the registry values are in the [Reference](REFERENCE.md#exit-codes).

## PCs behind a firewall

Choose one:

| Way | What you do |
|---|---|
| Allow the hosts | Open the [hosts](REFERENCE.md#hosts) of your PC makers |
| Use a proxy | PatchVice uses the proxy of Windows. Another one for PatchVice only is set in **Settings > Updates for this PC > Proxy address**, for example `http://proxy.example.com:8080` |
| Host a mirror | Copy the catalogs and update files to an internal https server, in the same folder layout as the vendor. Set the policies `DellCatalogUrl`, `HpCatalogUrl` and `LenovoCatalogUrl` |

- The host of a mirror is trusted for catalogs and downloads. Every download is still checked against the hash in the catalog. A mirror may hold an unsigned copy of a catalog, but the vendor hosts may not.
- A mirror address that is not https is ignored.
- A scan as SYSTEM uses the proxy settings of the PC, not of the user.
- `PatchVice.exe /scan /json <file>` writes which catalog was used.

## Update PatchVice

**With Intune or Configuration Manager,** add the new version as a new app that supersedes the earlier one, because each version has a new product code. To stop the check in the app, set the policy `DisableUpdateCheck`.

**On one PC,** Home shows a newer version with **What's new** and **Update**. PatchVice asks GitHub shortly after it opens, at most once in 4 hours, and every 6 hours while it stays open. It installs nothing until you press **Update**.

**You do not have to close PatchVice.** The Smart updates run, the tray icon and the window run from a copy of `PatchVice.exe`. So the MSI replaces the installed file at once, with no message about files in use and no restart. This also helps where the policy `DisableAutomaticApplicationShutdown` stops Windows Installer from closing programs.

- A window that stays open says that the new version is installed and shows **Restart PatchVice**. It never closes by itself.
- The tray icon changes to the new version by itself.
- PatchVice checks the copy against the installed file before it starts it. If no copy can be made, it runs from the installed file.
- The portable `PatchVice.exe` runs in place, without a copy.
- **From 1.2.5 or older,** close the window once, because those versions hold the file.
- `PatchVice.exe /version` prints the version and where it runs from. `/smartstatus` shows the versions of the other parts.

## Uninstall PatchVice

Run the uninstall command from [Install the MSI](#install-the-msi), with the product code of the version that is installed. The [changelog](../CHANGELOG.md) lists the product code of every version. Uninstalling removes the service and the scheduled tasks.

Logs, the history and settings stay on the PC. [Privacy](../PRIVACY.md#everything-on-a-pc) says how to delete them. Updates that PatchVice installed are not undone.
