# The pages of PatchVice

This guide goes through the app page by page: what you see and what each button does. It is for supporters at a PC and for administrators. If you are new, start with [Get started](START.md). If something goes wrong, see [Help](HELP.md).

**On this page**

- [The window](#the-window) and [the keyboard](#keyboard-shortcuts)
- For this PC: [Home](#home), [Updates](#updates), [Smart updates](#smart-updates), [Compare](#compare), [Drivers](#drivers), [BIOS settings](#bios-settings), [Software](#software), [History](#history)
- For administrators: [Fleet](#fleet), [Central](#central), [Remote PC](#remote-pc), [Packages](#packages)
- [Settings](#settings) and [Help](#help)

## The window

PatchVice has a sidebar with the pages, a top bar with **Back**, **Forward**, **Open** and a search box, and an **Activity** strip at the bottom that says what PatchVice does.

| Group in the sidebar | Pages | About |
|---|---|---|
| **Start** | Home | This PC |
| **This PC** | Updates, Smart updates, Compare, Drivers, BIOS settings, Software, History | This PC |
| **Administrators** | Fleet, Central, Remote PC, Packages | Your tenant, your central store, another PC, and what you deploy |

- **Fleet** and **Packages** sign in to Intune. Fleet is hidden when your administrator turned the sign-in off.
- The chip **Beta** after a page title means: complete and tested automatically, but not yet proven on enough real systems. Try it on lab PCs first.
- A scan needs no special rights. To install, start PatchVice as administrator.

### Keyboard shortcuts

**Ctrl+K** opens the command palette. Type to find a page, an action, a setting or a Help page, and press Enter.

| Key | What it does |
|---|---|
| Ctrl+K | Opens the command palette |
| Alt+1 to Alt+7 | Home, Updates, Drivers, Software, History, Fleet, Packages |
| Alt+Left, Alt+Right | Back and Forward. The side buttons of the mouse do the same |
| Ctrl+B | Folds or unfolds the sidebar |
| Ctrl+F | Filters the list on the page |
| Ctrl+O | Opens an `.intunewin` file on the Packages page |
| Ctrl+J | Opens or closes the Activity panel |
| Ctrl+, | Opens Settings |
| F1 | Opens the Help menu |
| Esc | Closes the palette or a window |

## Home

![Home: the answer for this PC, the PC at a glance, quick actions and recent installs](images/patchvice-home.png)

Home answers one question: is there anything new for this PC?

- **The headline** counts the updates by kind and says how many are critical. Under it you see when the PC was scanned, which catalog was used, and whether its signature was checked. The catalog is the PC maker's own list of updates for the model.
- **Scan now** reads the PC and compares it with the catalog. **Refresh catalog** downloads the catalog again first.
- **The PC card** shows the model, serial number, model id, BIOS, Windows build, BitLocker, power, last scan and catalog.
- **Notes from the last scan** lists what you should know, such as a restart that waits.
- **Quick actions** has **Install recommended**, **View updates**, **Copy for ticket**, **Save report** (an HTML file), **Open log folder** and **Open log in LogVice**.
- **Recent installs** shows the last ones.

The chip by the title is the version of PatchVice. It says how PatchVice was installed and when it last looked for a new version. When one is ready, a bar shows **What's new** and **Update**.

When a restart waits, a bar says so and why, with **Restart now**. Drivers and software still install. A BIOS and firmware wait for the restart.

## Updates

![Updates: BIOS, drivers, firmware and software with severity, size and a tick for each](images/patchvice-updates.png)

The list of what is new for this PC, in the groups **BIOS**, **Drivers**, **Firmware**, **Software** and **Docks**. Each row shows the installed and the new version, the release date, the size, whether a restart is needed, and how important the vendor says it is: **Critical**, **Recommended** or **Optional**.

### Install updates

1. Select a row to read **why** PatchVice offers the update.
2. Tick what you want. **Select recommended** ticks critical and recommended updates. **Select none** clears the ticks. Optional updates are never ticked for you.
3. Press **Install selected**, read the list, and press **Install**.
4. Watch the progress: Waiting, Downloading, Checking, Installing, Done. **Cancel** stops after the current update.

![An install in progress: each update waiting, installing or done](images/patchvice-install.png)

- **Order.** Drivers first, then firmware, software and docks, and the BIOS last. An update that needs another one waits for it.
- **Checks.** Each file is checked against the hash in the catalog after the download and again before it runs. A file that does not match is deleted and never run.
- **Restarts.** PatchVice does not restart the PC after an install. The installers of some vendors do. The window names them before you press **Install**, and they run last.
- **Older versions.** PatchVice never installs an older version or the same one. A [rollback](#roll-back-a-driver) is the only exception.

Other parts of the page:

- **Show up to date and not for this PC** adds the rows that are not offered, each with its reason.
- **Export CSV** saves the list for a spreadsheet or a ticket. The search box filters it.
- A bar tells you when your administrator has [paused all updates](CENTRAL.md#pause-all-updates). You can still install by hand, but ask your administrator first.

### Install a BIOS update

A failed BIOS update can leave a PC that does not start, so PatchVice asks for more.

1. Plug in the PC. A BIOS update needs AC power and at least 30 percent battery. Have the BitLocker recovery key at hand.
2. Tick the BIOS and press **Install selected**.
3. Tick **I understand the PC restarts to finish the BIOS update; keep it plugged in**.
4. If the BIOS has a password, type it. On HP, choose the `.bin` file that HP's password tool made. Leave it empty if there is none. PatchVice uses it for this update only and never saves or logs it.
5. Press **Install**.
6. When it is done, save your work and restart the PC. Leave it plugged in and do not switch it off.
7. Scan again. Home shows the new BIOS version.

**BitLocker** is suspended for two restarts, so the PC does not ask for the recovery key. It turns on again by itself. If it cannot be suspended, the BIOS update does not start. **Allow on battery** and **Suspend BitLocker** are in [Settings](#settings). The policy `RequireAcPower` forbids installs on battery.

### How PatchVice decides what is new

| Chip | Meaning |
|---|---|
| **New** | A newer version than the installed one, for something this PC has |
| **Up to date** | The installed version is the same or newer |
| **Not for this PC** | Other hardware, another Windows version or processor type, or the update's own rules say no |
| **Can't check** | It is for this model, but PatchVice cannot tell what is installed |

![An update that PatchVice cannot check: the grey box, the reason and the link to the vendor's page](images/patchvice-cantcheck.png)

**Can't check has a grey box.** PatchVice does not install such an update for you, because it would have to guess. Read the reason in the row. **Open the vendor's page** is there when the vendor gives one. If you need the update, install it by hand from there. In the JSON report this state is called `unknown`.

You see it when the catalog or the installed driver has no version, when the two versions are written in different forms, when Windows uses a driver from Microsoft and the vendor does not name the device, or when a device is not connected.

**Drivers** are matched by hardware id, from the most exact one to the least exact. PatchVice compares the version of that driver, not the version of the package. When the vendor gives no version, the date decides. A driver from Microsoft is never taken for an old driver of the vendor.

**Lenovo packages** have rules that PatchVice checks on the PC. Some bring a small detection program instead. PatchVice runs it while it scans, as Lenovo System Update does, but only when all of this is true:

- the package lists it with a size and a checksum
- it comes from the package folder on `download.lenovo.com`
- it matches the checksum, and Lenovo signed it

It runs without a window and stops after 60 seconds. The policy `RunVendorDetection` = 0 stops this. Those packages then show **Can't check**.

**Firmware for SSD drives** is checked against the model and firmware of your drives, for all three makers. The details say "Your drive: model, firmware revision". A package for another drive is **Not for this PC**. When the package of the PC maker names no drive and yours is from another maker, use the tool of the drive maker. Drive firmware is never ticked for you.

### Security advisories

An advisory is a notice about a security problem. An update that mentions one shows a red or amber chip with its CVE number and score, from 0 to 10. A red mark means that the American agency CISA lists the problem as known exploited. The details have a **Security** block with links.

- **Mentions** means that the vendor's notes name it.
- **Fixes** means that Intel's own advisory says this version fixes it: the same part, the same family, and a version above the installed one.
- When the lookup fails, the scan still finishes and shows only the mentions.
- The policy `Advisories` = 0 turns this off, and `AdvisoryOnline` = 0 turns off only the lookups.

Smart updates can let such a fix [skip the wait](SMART-UPDATES.md#rings-how-long-to-wait).

## Smart updates

![Smart updates: what waits and why, the next restart window and the health check](images/patchvice-smart.png)

On this page you turn Smart updates on for this PC and see what they do. What they are and how they decide is in [Smart updates](SMART-UPDATES.md). Changing something needs administrator rights.

**Turn on** sets the mode to Report only. The bar then says: "Smart updates only report for now: nothing is installed and nothing restarts. Look at What waits and why, then choose On." Press **Switch to On** when the plan looks right. A PC where Smart updates already run keeps its mode.

| Part of the page | What it shows |
|---|---|
| The bar at the top | Whether Smart updates are on, the ring and the last run. **Run now** starts a run |
| **Restart pending** | The deadline, what holds a restart after the deadline, and **Restart now** |
| **Next restart window** | When it is |
| **What waits and why** | Each update with the reason and its date, see [the reasons](HELP.md#an-update-waits) |
| **Installed recently** | The last 7 days |
| **Health check** | Devices with a problem after an update, and **Release holds on this PC** |
| **Other update tools on this PC** | Tools that also update drivers or the BIOS, with [what to change](SMART-UPDATES.md#other-update-tools) |
| **PatchVice on this PC** | The versions of PatchVice, of the Smart updates run and of the tray icon |
| **Settings** | See below |
| **Actions** | **Open log folder**, **Copy status for ticket**, **Open the reports folder** (one report a day, 30 days), **Export the plan** (CSV) and **Export settings...** |

**The dates** say what they are: "next window Wed 30 Dec 17:00", "waits until Fri 25 Dec" for the wait of the ring, and "tries again Thu 24 Dec" after a failed install. "Released 2 Dec." is the day the vendor released the update.

**Starting and Updating** under **PatchVice on this PC** need nothing from you. **Starting** shows in the first two minutes after the service, the PC or your session starts. **Updating** shows for ten minutes after an update of PatchVice.

### The settings

| Row | What it sets |
|---|---|
| **Preset** | **Careful**, **Balanced** or **Fast**: the main choices at once, see [Presets](SMART-UPDATES.md#presets) |
| **Smart updates** | The mode: **Off**, **Report only** or **On** |
| **Ring** | How long to wait after the vendor's release, see [Rings](SMART-UPDATES.md#rings-how-long-to-wait) |
| **Restart window**, **Restart day**, **Which one in the month**, **Starts at** | When updates that need a restart install, see [The restart window](SMART-UPDATES.md#the-restart-window). For **Starts at** pick a time or type one, such as `12:15` |
| **Restart deadline** | Hours from the install until Windows restarts |
| **Include optional updates** | Also installs optional updates. Off by default |
| **BIOS updates** | Installs a BIOS in the restart window, on AC power only. On by default |
| **At the deadline** | **Restart at the deadline** or **Only remind** |
| **Only outside active hours** | A forced restart waits until your active hours are over |
| **Stop installers from restarting the PC** | See [Vendor installers](SMART-UPDATES.md#vendor-installers-that-restart-the-pc) |

**Export settings...** saves these settings as a registry file or a central settings file. PatchVice asks before it overwrites a file. What is in the file is in [Where the settings come from](SMART-UPDATES.md#where-the-settings-come-from).

**When a policy sets the values,** the page is read only. The bar names the settings ("Set by policy: ...") and where they are. **Copy the policy values** copies them for a ticket. An address is copied without the part after the question mark, because that part can be a key. If you expect no policy, look there for values that were left behind.

![Smart updates set by a policy: the bar names the settings and where the policies are](images/patchvice-smart-policy.png)

**Set centrally (group Office)** next to a value means that it comes from [central settings](CENTRAL.md#central-settings). You cannot change it here.

## Compare

![Compare: what PatchVice and the vendor tool found, with the reason for each difference](images/patchvice-compare.png)

Compare shows what PatchVice finds next to Dell Command Update, HP Image Assistant or Lenovo Thin Installer on this PC.

1. Press **Run comparison**. The vendor tool only lists. It installs nothing and gets 10 minutes at most. Dell Command Update needs administrator rights to scan.
2. Read the rows: **Both**, **Only PatchVice**, **Only the vendor tool** and **Different version**, each with the reason.
3. **Export CSV** or **Export HTML report** makes a report for a customer. The HTML is one file with no script and no link.

**HP Image Assistant.** PatchVice looks in `C:\HPIA` and `Program Files\HP\HPIA`. Another place is set with the policy `CompareHpiaPath`. As administrator, PatchVice runs a vendor tool only from a folder that users cannot change, and only when the maker signed it. By default every user can change `C:\HPIA`, so put HP Image Assistant under Program Files.

### Switch to PatchVice

This part shows how the vendor tool is set, and which Smart updates settings match: schedule, kinds and BIOS. You can copy them or save them as a `.reg` file or policy text.

**Turn off vendor updates** disables only the scheduled update tasks of the vendor tool, after you confirm. **Undo** puts them back. With the policy `SwitchDisableServices` it also disables the Dell Client Management Service, when Dell Command Update is the scheduler. PatchVice never uninstalls the tool. It shows you the command.

## Drivers

![Drivers: every driver on this PC, with the ones that have a newer version marked](images/patchvice-drivers.png)

Every driver on this PC, with its class, provider, version, date, INF and hardware id. The ones with an update are marked and show the new version.

- **Only with an update** filters the list.
- **Show the update** goes to the row on the Updates page.
- **Copy rows** and **Export CSV** take the list out.

If a driver that you expected is not marked, see [How PatchVice decides what is new](#how-patchvice-decides-what-is-new).

## BIOS settings

> **Beta.** Try it on lab PCs first.

![BIOS settings: the BIOS of this PC against the values of the policy](images/patchvice-bios-settings.png)

This page shows the BIOS settings of the PC next to the values that your administrator set by [policy](REFERENCE.md#bios-settings). They are Secure Boot, virtualization, VT-d, Kernel DMA Protection, start from USB, start from the network, Wake on LAN and Thunderbolt security. Each line says **OK**, **Differs**, or why it cannot be read or changed.

1. Open the page as administrator.
2. If the BIOS has a password, type it. Or set the policy `BiosPasswordFile`.
3. Press **Apply at next restart** and confirm. PatchVice suspends BitLocker for one restart and writes the settings. They take effect after a restart. PatchVice does not restart the PC.

With the policy `BiosSettingsEnforce` Smart updates [write them by themselves](SMART-UPDATES.md#what-can-ride-along-with-a-restart).

**What PatchVice does not do:**

- It never changes the TPM, the BIOS password or the boot order.
- It turns Secure Boot on only when the PC starts in UEFI mode.
- It never writes a value that the BIOS does not list.
- It leaves an HP PC with Sure Admin alone.
- It stops after a wrong password, because a BIOS can lock.

### Secure Boot certificates

The certificates in the PC's firmware that start Windows expire in June and October 2026. Windows replaces them with certificates from 2023. This part of the page shows how far the PC is, and Home shows a card when it is not done.

| Status | What it means | What to do |
|---|---|---|
| **Updated** | The 2023 certificates are in place | Nothing |
| **In progress** | Windows is adding them | Restart the PC |
| **Needs BIOS** | The firmware cannot take them before a BIOS update | Install the BIOS update that PatchVice names |
| **Not started** | Nothing was asked for yet | Windows adds them with its updates, or use the policy `SecureBootCertUpdate` |
| **Task missing** | The Windows task `Secure-Boot-Update` is missing or off | Turn it on, or install the latest Windows update |
| **Error** | Windows reported an error | Install the latest Windows and BIOS updates |
| **Secure Boot off**, **Legacy BIOS** | It does not apply | Nothing |

`PatchVice.exe /secureboot` shows the same. The policy `SecureBootCertCheck` = 0 turns it off.

## Software

The PC maker's own programs for this PC, such as a dock manager or a power tool, with the installed version, the new version and the reason. Below it are the other apps on the PC, with version and publisher. **Export apps to CSV** saves the list. PatchVice does not update browsers and other apps.

## History

![History: what was installed, when, and how it ended](images/patchvice-history.png)

What PatchVice installed on this PC, newest first: **Installed**, **Installed, restart needed**, **Failed**, **Cancelled** or **Skipped**, with a note. Every user of the PC sees the same history.

- **Only problems and restarts** filters the list.
- **Open the log** opens the log of the selected install. **Open in LogVice** opens it in [LogVice](https://github.com/Baldissera88/LogVice).
- **Copy for ticket** and **Export CSV** take the lines out.

### Roll back a driver

Before PatchVice installs a driver, dock or firmware package, it notes the driver that the device has and keeps a copy.

1. Select the install and press **Roll back**. PatchVice asks first.
2. The earlier driver goes back on **that device only**.
3. The history gets a line **Rolled back**, and PatchVice says when a restart is needed.

The update is then on hold on this PC, so Smart updates do not install it again. Release it with **Release holds on this PC** on the Smart updates page. A device that you connect later can still take the newer driver. An install from before PatchVice 1.3 has no note and cannot be rolled back.

The copies are in a folder for administrators only. They take at most 2048 MB in all, and the oldest are deleted first (`DriverBackup`, `DriverBackupMaxMB`). From the command line, use [`/rollback`](REFERENCE.md#other-switches-for-one-pc).

## Fleet

> **Beta.** Try it in a test tenant first.

![Fleet: Intune devices by vendor and model, with BIOS versions in use and the newest BIOS](images/patchvice-fleet.png)

Fleet shows the Windows devices of your Intune tenant. The first time, you sign in to Microsoft Entra ID in your browser. What PatchVice asks for is in [Microsoft Graph permissions](REFERENCE.md#microsoft-graph-permissions). It has five tabs.

### Devices by model

This tab only reads. The counts show devices, models, and how many are **Behind**, **Up to date**, and **Unknown or not checked**.

1. Select a model, choose the **Windows** version, and press **Find the newest BIOS**. **Find for all models** does it for every model.
2. For Dell, PatchVice asks once for the system id of the model, because Intune does not tell it. **System id...** opens the box. On the PC, `(Get-CimInstance Win32_ComputerSystem).SystemSKUNumber` shows it.
3. Look at the devices of the model below: name, serial number, user, BIOS, last sync and status.

**Make a BIOS app** and **Driver pack** go to Packages with the model filled in. **Export models...** and **Export all devices...** save CSV files. The list is kept on your PC for a day. **Read again** reads Intune again. A BIOS version is only as fresh as the last sync of the device.

### Driver approvals

![Driver approvals: Windows Update for Business driver update profiles](images/patchvice-approvals.png)

Here you approve drivers that Microsoft offers through Windows Update for Business. This is another source than the vendor catalogs. Use it for PCs that do not have Smart updates.

1. Select a profile. A profile with **manual approval** waits for you. One with **automatic approval** approves by itself after a wait. **Sync inventory** asks Intune for a fresh list.
2. Filter the drivers, or press **Select the ones to review**.
3. Choose a **Start on** date and press **Approve**, **Decline** or **Pause**.

This changes what your devices get, so try a pilot profile first. PatchVice uses the beta part of Microsoft Graph for this, which Microsoft can change.

### Smart updates in Fleet

![Fleet, Smart updates: the status of every PC](images/patchvice-fleet-smart.png)

The tab **Smart updates** shows the status of every PC: restarts pending or overdue, health problems, errors, other update tools, the Secure Boot certificates, and PCs that have not reported for 3 days. The column **BIOS settings** counts the settings that differ from the policy. "(report only)" stands next to the ring of a PC in that mode.

**Source** says where the status comes from:

- **Intune remediation**: the [status script](DEPLOY.md#roll-out-smart-updates-with-intune) that you added in Intune.
- **Central store**: the reports in your [central store](CENTRAL.md). This needs no sign-in to Intune.

### Security

![Fleet, Security: the advisories and how many PCs may be exposed, at most](images/patchvice-fleet-security.png)

The tab **Security** lists the advisories with how many PCs **may** be exposed, known exploited ones first. The number is the most it can be. The catalogs carry only the newest BIOS, so PatchVice does not know the first fixed version, and a PC can be safe already. It uses the BIOS versions that this PC has seen. **Export** saves a CSV file.

### Holds

![Fleet, Holds: updates that failed on Pilot and Early PCs, with Hold, Release and Pin](images/patchvice-fleet-holds.png)

The tab **Holds** shows the updates that failed on Pilot and Early PCs. Held rows are red. When an update is held is in [Holds](SMART-UPDATES.md#holds).

1. Read the status on the tab **Smart updates** first.
2. Select a row and choose **Hold**, **Release** or **Pin**. These are your own decisions, kept on your PC.
3. Press **Save hold feed...**. It writes `PatchVice-holds.json`. A pause that is in the file stays.
4. Put the file on a share that the PCs can read, or on an https site. Give Domain Computers read access and only yourself write access.
5. Set the policy `HoldFeed` to the address. The PCs read it at every run.

To let an update go again, choose **Release** and save the file again. **Copy as policy holds** gives the held updates as text for the policy `Hold`. To make the file on a schedule, use [`/fleetholds`](REFERENCE.md#fleet-and-central-switches). With a [central store](CENTRAL.md#holds) you do this on the Central page instead.

## Central

> **Beta.** Try it on lab PCs and in a test tenant first.

Central shows all PCs that write a report to your own [central store](CENTRAL.md), a file share or an Azure storage account. Without a store, **Set up a central store...** guides you through the set-up in six steps.

![Central, Devices: the PCs that report to the store](images/patchvice-central-devices.png)

The card **Central store** shows the store and your role, with **Sign in**, **Read again**, **Change the store...** and **Pause all updates...**.

| Tab | What you do there |
|---|---|
| [**Devices**](CENTRAL.md#devices) | See every PC that reports, and look at one |
| [**Rollout**](CENTRAL.md#rollout) | See how each update goes out, ring by ring, and make a **Customer report...** |
| [**Approvals**](CENTRAL.md#approve-first) | Approve or withdraw updates |
| [**Holds**](CENTRAL.md#holds) | Hold, release or pin updates that failed |
| [**Settings**](CENTRAL.md#central-settings) | Set Smart updates for all PCs or for groups |
| [**Alerts**](CENTRAL.md#alerts) | Get messages in Teams or by e-mail |
| [**Setup**](CENTRAL.md#setup) | The roles, the set-up script and the policy values |

## Remote PC

> **Beta.** Try it on lab PCs first.

![Remote PC: what waits on another PC and why](images/patchvice-remote.png)

Remote PC shows the Smart updates of another PC on your network. It reads over the administrative share of that PC (`\\PC-0123\C$`), so you must be an administrator on it.

1. Type the name in **Computer name** and press **Connect**. If access is refused, **Use another account** opens the sign-in box of Windows. PatchVice never saves that password.
2. Read what waits and why, the restart, recent installs, the health check, other update tools, the history and the log of PatchVice Service.
3. **Export the plan (CSV)** and **Export the status (JSON)** save them.
4. **Check now** asks PatchVice Service on that PC to start one run, after you confirm. The mode of that PC decides whether anything installs.

**Check now** does not start a run within 5 minutes of the last request or while a run is going. It is not available when the other PC has a PatchVice older than 1.5, has only scheduled tasks and no service log, or cannot be read, or when your own PC has the policy `ReadOnly`.

**System drive of remote PCs** is `C:` unless your PCs use another letter. A status older than 7 days is marked. When Smart updates are off on the other PC, you still see the history and the log.

## Packages

> **Beta.** Try what you build on lab PCs first.

![Packages: a BIOS app for Intune, built as an .intunewin file](images/patchvice-packages.png)

Each tab makes something that you deploy.

### BIOS app for Intune

Makes an Intune app that installs one BIOS on one model. How to roll it out is in [Roll out one BIOS with Intune](DEPLOY.md#roll-out-one-bios-with-intune).

1. Choose the vendor, the model or the system id, and the Windows version, and press **Load the BIOS list**. Separate several system ids with commas. Select the BIOS.
2. Say whether the PCs have a BIOS password, and choose the password file. For Dell it is a plain text file that goes inside the package. For HP it is the `.bin` file of HP's tool.
3. Press **Build package**. PatchVice downloads the vendor file and checks it. It writes the scripts `Install-PatchViceBios.ps1`, `Uninstall-PatchViceBios.ps1`, `Detect-PatchViceBios.ps1` and `Requirement-PatchViceModel.ps1`, a `README.txt` and the `.intunewin` file.
4. **Publish to Intune** if you want. **Assign the app** is optional. Without an assignment nobody receives the app. With **Required** it installs the BIOS on every matching PC, so start with a small group.

The app installs only on the model that matches, and only on AC power. It suspends BitLocker when needed and asks Intune for the restart. Detection is the BIOS version. The return codes are 0 and 1707 for success, 3010 for a soft restart, 1641 for a hard restart and 1618 for retry.

The policies `ReadOnly`, `DisableBiosUpdates` and `DisableGraphSignIn` stop publishing. You can still build the package and give the `.intunewin` file to someone who may publish.

### Driver pack for OS deployment

Downloads the vendor's driver pack for a model and unpacks it, for Configuration Manager or Intune.

1. Choose the vendor, type the model or system id (for example `Latitude 7440`, `EliteBook 840 G10`, `ThinkPad T14 Gen 4`, `0BDA`, `8B41` or `21HD`), choose Windows, and press **Find driver packs**.
2. Select a pack, choose the folder under **Export to**, and press **Download and unpack**. The files go to `<folder>\DriverPacks\<vendor>\<model>\<Windows>\<version>`.
3. **Configuration Manager:** run the import script on a PC with the console:

   ```powershell
   .\Import-PatchViceDriverPack.ps1 -SiteCode ABC -SourcePath \\server\share\Drivers\Pack -PackagePath \\server\share\DriverPackages\Pack
   ```

   It makes a driver package. Use it with **Apply Driver Package** in the task sequence, with a condition for the model. Add `-Standard` to make a standard package for a DISM step: `DISM /Image:%OSDTargetSystemDrive%\ /Add-Driver /Driver:.\ /Recurse`.
4. **Intune or another tool:** run `powershell.exe -ExecutionPolicy Bypass -NoProfile -File Install-Drivers.ps1`. It installs the drivers with `pnputil`.

### Remediation scripts

Makes the scripts for Intune remediations and for a Configuration Manager configuration item. Choose the kinds and the least severe update to install (**Critical only**, **Recommended and critical** or **All**), and press **Save the scripts to a folder**. How to use them is in [Update with remediation scripts](DEPLOY.md#update-with-remediation-scripts).

The card **Other update tools** saves a second pair of scripts, which finds other update tools and can disable their update tasks. They do not follow the choices above. See [Scripts for other update tools](SMART-UPDATES.md#scripts-for-other-update-tools).

### Smart updates rollout

Saves what you need to roll out Smart updates: scripts, a `.reg` file for each ring, the policy templates and the files for hardware inventory. **Save everything...** saves them all. The steps are in [Deploy](DEPLOY.md#roll-out-smart-updates-with-intune).

**Ring settings as Intune policy** makes one configuration profile for each ring in Intune, so you import no files.

1. Press **Publish to Intune...** and read what will be created or changed. Nothing is sent until you press **Continue...** and then **Publish**.
2. Press **Assign to a group...**, choose the profile and the group, and press **Assign**. You can paste the object id of the group.

- The profiles are called **PatchVice Smart updates - Pilot**, **- Early** and **- Broad**. Their mode is **On**.
- PatchVice changes only profiles with its own mark in the description, and never deletes one. A profile with the same name but without the mark is left alone, and that ring is not published.
- Settings that you changed by hand in a marked profile are lost at the next publish. The preview says so.
- When a profile changed after the preview, publishing stops. Look at the new preview and publish again.
- PatchVice assigns a profile only when it has no assignment yet. Add more groups in Intune.
- PCs with these profiles ignore [central settings](CENTRAL.md#central-settings).

To find a group by name, turn on **Look up groups** in Settings. Read only mode and the demo publish nothing.

### Provisioning app for Intune

Builds and publishes the app that updates a PC [while Windows is set up](DEPLOY.md#update-a-pc-while-windows-is-set-up). The tab also shows the step for a Configuration Manager task sequence.

## Settings

Settings has a search box. A setting that your administrator set by policy cannot be changed.

| Part | What is there |
|---|---|
| **Appearance** | The theme (System, Light, Dark, Vice, Terminal, Amber or Synthwave), **Fold the sidebar**, and the page that PatchVice starts on |
| **Files** | The folder for reports, exports and `.intunewin` files, and the recent files |
| **Updates** | The check for a new version of PatchVice, **What's new**, and the release page |
| **Updates for this PC** | See below |
| **Sign in to Intune** | How you sign in, whether you stay signed in, **Look up groups**, and what PatchVice asks for |
| **Privacy** | Usage data, **What is sent**, where settings are kept, and **Report a problem** |

**Updates for this PC** is about the scan and the installs by hand:

- which kinds to look for, and whether to show optional updates
- how many hours to keep the catalog, from 1 to 168. The default is 24
- **Check when PatchVice opens**: scans the PC when the window opens
- **Suspend BitLocker** before a BIOS update. On by default
- **Allow on battery** for a BIOS update. Off by default
- **Stop installers from restarting the PC**. On by default
- **Proxy address** for the catalogs and the downloads

## Help

The **Help** menu has **Guide** (this page), **Keyboard shortcuts**, **What's new**, **Report a problem**, **Suggest a feature**, **Usage data**, **Check for updates** and **About**. A report or a suggestion fills in an issue on GitHub. You read it before you send it. See [Report a problem](HELP.md#report-a-problem).
