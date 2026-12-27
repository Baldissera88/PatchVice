# Reference

Every policy, command line switch, exit code, file, registry value, host and permission of PatchVice. This page is for looking things up. How the parts work is in [Smart updates](SMART-UPDATES.md), [Central](CENTRAL.md) and [Deploy](DEPLOY.md).

**On this page**

- [Policies](#policies): [General](#general), [Smart updates](#smart-updates), [Security advisories](#security-advisories), [BIOS settings](#bios-settings), [Driver rollback](#driver-rollback), [Provisioning](#provisioning), [Service and tray](#service-and-tray), [Secure Boot certificates](#secure-boot-certificates), [Fleet holds](#fleet-holds), [Compare and switch](#compare-and-switch), [Approve first](#approve-first), [Central store](#central-store)
- [Command line](#command-line) and [exit codes](#exit-codes)
- [Exit codes of the vendors](#exit-codes-of-the-vendors)
- [Files and folders](#files-and-folders)
- [Registry](#registry) and [status values](#status-values)
- [The PV1 line](#the-pv1-line)
- [Hosts](#hosts)
- [Microsoft Graph permissions](#microsoft-graph-permissions)

## Policies

How to add the templates to Group Policy or Intune is in [Add the policy templates](DEPLOY.md#add-the-policy-templates). The source files are in [`policy/`](../policy).

- A policy is a value in the registry, under `HKLM\SOFTWARE\Policies\PatchVice`. Each table names its key.
- A policy that is set for the user, under `HKCU\SOFTWARE\Policies\PatchVice`, is read too. The value for the PC wins.
- A setting that a policy sets cannot be changed in the app. The policies apply to the command line too.
- **On or off** means a DWORD: `1` is on and `0` is off.
- **Name in the template** is what you see in Group Policy and Intune.

### General

Category **PatchVice**. Key `HKLM\SOFTWARE\Policies\PatchVice`.

| Value | Name in the template | Type and values | Default | What it does |
|---|---|---|---|---|
| `ReadOnly` | Read only mode: scan and report, install nothing | On or off | Off | PatchVice shows updates but installs and publishes nothing. The buttons for it are hidden. `/install` does nothing and exits with 4. `/scan` and `/detect` work |
| `DisableBiosUpdates` | Do not offer BIOS updates | On or off | Off | BIOS updates are not offered and not installed |
| `AllowedKinds` | Kinds of updates that are allowed | Text, such as `driver,firmware,dock` | All | Only these kinds are offered and installed. The kinds are `bios`, `driver`, `firmware`, `software` and `dock`. A list with no kind that PatchVice knows allows nothing |
| `RequireAcPower` | Require AC power for every install | On or off | Off | Every install needs AC power, not only a BIOS. It also locks **Allow on battery** in Settings |
| `RunVendorDetection` | Run Lenovo detection programs | On or off | On | Runs the signed detection programs of Lenovo packages during a scan. `0` never runs one, and those packages show Can't check |
| `DellCatalogUrl` | Dell catalog mirror | Text, an https address | Not set | Reads the Dell catalog from your mirror and not from downloads.dell.com, for example `https://updates.example.com/dell/CatalogIndexPC.cab` |
| `HpCatalogUrl` | HP catalog mirror | Text, an https address | Not set | Reads the HP catalog from your mirror: the folder with `ref/platformList.cab` and the platform files |
| `LenovoCatalogUrl` | Lenovo catalog mirror | Text, an https address | Not set | Reads the Lenovo catalog and package files from your mirror |
| `DisableGraphSignIn` | Turn off the Intune sign-in | On or off | Off | No sign-in to Microsoft Entra ID. Fleet is hidden, and Packages cannot publish |
| `GraphClientId` | Client ID for the sign-in to Intune | Text, a GUID | Microsoft Graph Command Line Tools | Signs in with the app registration of your organization |
| `GraphTenant` | Tenant for the sign-in to Intune | Text, a tenant ID or domain | Not set | The tenant that PatchVice signs in to, for example `example.onmicrosoft.com` |
| `DisableUpdateCheck` | Turn off the update check | On or off | Off | No check for a new version of PatchVice, and no install of one |
| `DisableUsageData` | Turn off usage data | On or off | Off | No usage data is counted or sent, and PatchVice does not ask |

A mirror address that is not https is ignored. The host of a mirror is trusted, and downloads are still checked against the hash in the catalog.

### Smart updates

Category **Smart updates**. Key `HKLM\SOFTWARE\Policies\PatchVice\Smart`. When **any** of these 32 is set, the settings of the PC and the central settings are ignored.

**Turn on and choose what to install**

| Value | Name in the template | Type and values | Default | What it does |
|---|---|---|---|---|
| `SmartUpdates` | Turn on Smart updates | On or off | Off | Turns Smart updates on. `0` always turns them off |
| `SmartMode` | Mode | Text: `Off`, `ReportOnly` or `On` | On, when `SmartUpdates` is 1 | `ReportOnly` scans, plans and writes the status, and installs and restarts nothing. When set it wins over `SmartUpdates` = 1. A value that cannot be read counts as `ReportOnly` |
| `Kinds` | Kinds of updates | Text, such as `driver,firmware,dock` | All five | The kinds that Smart updates install |
| `IncludeOptional` | Include optional updates | On or off | Off | Also installs optional updates |
| `AllowBios` | Allow BIOS updates | On or off | On | Installs a BIOS, in the restart window and not on battery. `0` never installs one |
| `Hold` | Hold updates | List of text | Empty | Vendor ids or words in titles that never install, one on each line |
| `WarnUpdateSourceConflicts` | Warn about other update tools | On or off | On | Looks for other update tools on the PC. Only `0` turns it off |

**How long to wait**

| Value | Name in the template | Type and values | Default | What it does |
|---|---|---|---|---|
| `Ring` | Ring | Text: `Pilot`, `Early` or `Broad` | `Broad` | How long to wait after the vendor's release, see [Rings](SMART-UPDATES.md#rings-how-long-to-wait) |
| `WaitDriverDays` | Days to wait for drivers | DWORD 0 to 365 | From the ring | Days to wait for drivers and docks |
| `WaitFirmwareDays` | Days to wait for firmware | DWORD 0 to 365 | From the ring | Days to wait for firmware |
| `WaitBiosDays` | Days to wait for BIOS | DWORD 0 to 365 | From the ring | Days to wait for a BIOS |
| `WaitSoftwareDays` | Days to wait for vendor software | DWORD 0 to 365 | From the ring | Days to wait for the PC maker's software |
| `CriticalSkipsWait` | Critical updates skip the wait | On or off | Off | Critical updates do not wait |

**The restart window and the deadline**

| Value | Name in the template | Type and values | Default | What it does |
|---|---|---|---|---|
| `RestartSchedule` | Restart schedule | Text: `Daily`, `Weekly` or `Monthly` | `Weekly` | How often the restart window comes |
| `RestartDay` | Restart day | Text, a weekday such as `Wednesday` | `Wednesday` | The day of the window. Not used for Daily |
| `MonthlyWeek` | Week of the month (monthly schedule) | DWORD 1 to 5 | 2 | For Monthly: which restart day of the month. 5 is the last |
| `RestartWindowStart` | Restart window starts at | Text, such as `17:00` | `17:00` | When the window opens, in local time |
| `RestartEveryDays` | Days between restarts | DWORD 1 to 30 | 1 daily, 7 weekly, 28 monthly | The fewest days between two restarts by PatchVice |
| `TonightTime` | Time for "Restart tonight" | Text, such as `22:00` | `22:00` | The time that Restart tonight means |
| `RestartEnforcement` | At the restart deadline | Text: `Deadline` or `Remind` | `Deadline` | `Deadline` restarts the PC after the deadline, with the safeguards. `Remind` never forces a restart. The person gets a notice every hour |
| `RestartDeadlineHours` | Hours until the restart is required | DWORD 4 to 336 | 48 | Hours from the install until Windows restarts after a countdown |

**Safeguards of a forced restart**

| Value | Name in the template | Type and values | Default | What it does |
|---|---|---|---|---|
| `ForceOutsideActiveHoursOnly` | Force a restart only outside active hours | On or off | On | A forced restart waits until active hours are over. They come from Group Policy, MDM or the person's own setting, else 8:00 to 17:00 |
| `ForceAnyTimeAfterHours` | Force a restart at any time after (hours) | DWORD 0 to 336 | 72 | So many hours after the deadline, active hours no longer hold the restart. 0 means that they always do |
| `MinNoticesBeforeForce` | Notices to show before a forced restart | DWORD 0 to 10 | 2 | Notices that the person must have seen |
| `MinNoticeHoursBeforeForce` | Hours since the first notice before a forced restart | DWORD 0 to 168 | 24 | Hours between the first notice and a forced restart |
| `ActiveInputMinutes` | No forced restart while the user is working (minutes) | DWORD 0 to 60 | 2 | No forced restart so soon after typing or mouse use. 0 turns it off |
| `DeadlineGraceHours` | Grace hours after the deadline | DWORD 0 to 72 | 72 | How long after the deadline a restart waits for a call or a presentation to end |
| `BlockVendorRestarts` | Stop vendor installers from restarting the PC | On or off | On | See [Vendor installers](SMART-UPDATES.md#vendor-installers-that-restart-the-pc) |

**When to install, and the check after**

| Value | Name in the template | Type and values | Default | What it does |
|---|---|---|---|---|
| `MinBatteryPercent` | Lowest battery level for installs | DWORD 0 to 100 | 50 | The lowest battery level for installs. BIOS and firmware never install on battery |
| `MeteredMaxMB` | Largest download on a metered connection | DWORD 0 to 100000 | 200 | The largest download on a metered connection. 0 means none |
| `IdleMinutes` | Minutes of idle time before disruptive drivers | DWORD 1 to 240 | 15 | How long the PC must be idle before drivers for display, network, Bluetooth, audio, USB and docks install |
| `HealthCheck` | Check the PC after the restart | On or off | On | Checks the devices after an install and holds an update that broke one |

### Security advisories

Category **Security advisories**. `Advisories` and `AdvisoryOnline` are under `HKLM\SOFTWARE\Policies\PatchVice`, the other two under its `\Smart`.

| Value | Name in the template | Type and values | Default | What it does |
|---|---|---|---|---|
| `Advisories` | Show security advisories | On or off | On | Shows which updates mention or fix security problems |
| `AdvisoryOnline` | Look up advisories online | On or off | On | Looks up Intel advisories, CVE scores and the CISA list of known exploited problems. `0` uses only the vendor's text |
| `SecurityFixesSkipWait` | Let security fixes skip the ring wait | On or off | Off | A fix for a known exploited problem, or with a high enough score, does not wait for its ring. A BIOS waits as long as the Early ring. Restart rules do not change |
| `SecuritySkipWaitCvss` | Score from which a security fix skips the wait | DWORD 1 to 10 | 9 | The score that is high enough |

### BIOS settings

Category **BIOS settings**. Key `HKLM\SOFTWARE\Policies\PatchVice\BiosSettings`. A value that is not set is not compared.

| Value | Name in the template | Type and values | What it does |
|---|---|---|---|
| `SecureBoot` | Secure Boot | Text: `On`, `Off` or a value of the vendor | The value you want |
| `Virtualization` | Virtualization (VT-x, AMD-V) | The same | The value you want |
| `VtD` | Virtualization for I/O (VT-d, IOMMU) | The same | The value you want |
| `KernelDmaProtection` | Kernel DMA Protection | The same | The value you want |
| `BootFromUsb` | Boot from USB | The same | The value you want |
| `BootFromNetwork` | Boot from the network (PXE) | The same | The value you want |
| `WakeOnLan` | Wake on LAN | The same | The value you want |
| `ThunderboltSecurity` | Thunderbolt security level | Text | The value you want |
| `Tpm` | TPM (read only) | Text | Only compared and reported. PatchVice never changes it |
| `TpmActivation` | TPM activation (read only) | Text | Only compared and reported |
| `AdminPasswordSet` | BIOS administrator password is set (read only) | Text | Only compared and reported |
| `BootOrder` | Boot order (read only) | Text | Only compared and reported |
| `BiosSettingsEnforce` | Write BIOS settings before a restart | On or off. Default off | Writes the values right before a restart that PatchVice makes. When only BIOS settings wait, they ask for a restart in the restart window. `0` only reports |
| `BiosPasswordFile` | BIOS password file | Text, a path | A text file with the BIOS password on its first line. It is used only when nobody but SYSTEM and administrators can read it. Never logged |

### Driver rollback

Category **Driver rollback**. `AutoRollback` is under `HKLM\SOFTWARE\Policies\PatchVice\Smart`, the other two under `HKLM\SOFTWARE\Policies\PatchVice`.

| Value | Name in the template | Type and values | Default | What it does |
|---|---|---|---|---|
| `AutoRollback` | Roll a driver back when the health check finds a problem | On or off | Off | Puts the earlier driver back when the check finds a new problem after an install |
| `DriverBackup` | Keep a copy of the driver that is replaced | On or off | On | Keeps a copy of the driver that is replaced |
| `DriverBackupMaxMB` | Most disk space for driver backups | DWORD 64 to 20480 | 2048 | The most disk space for all copies together |

### Provisioning

Category **Provisioning**. Key `HKLM\SOFTWARE\Policies\PatchVice`.

| Value | Name in the template | Type and values | Default | What it does |
|---|---|---|---|---|
| `ProvisionTimeoutMinutes` | Time budget of provisioning mode | DWORD 1 to 720 | 30 | How many minutes `/provision` may take |
| `ProvisionMaxItemMB` | Size cap of one item in provisioning mode | DWORD 1 to 102400 | 1024 | The largest single update that `/provision` takes |

### Service and tray

Category **Service and tray**. Key `HKLM\SOFTWARE\Policies\PatchVice`.

| Value | Name in the template | Type and values | Default | What it does |
|---|---|---|---|---|
| `LockTray` | Lock the tray icon on managed PCs | On or off | On, when Smart updates are set by policy | The tray menu has no Exit and shows "Managed by your organization" |
| `ServiceTray` | Let the PatchVice Service start the tray icon | On or off | On | `0` stops the service from starting and watching the tray icon |

### Secure Boot certificates

Category **Secure Boot certificates**. `SecureBootCertCheck` is under `HKLM\SOFTWARE\Policies\PatchVice`, `SecureBootCertUpdate` under its `\Smart`.

| Value | Name in the template | Type and values | Default | What it does |
|---|---|---|---|---|
| `SecureBootCertCheck` | Show the state of the 2023 Secure Boot certificates | On or off | On | Reads and shows whether the certificates are in place |
| `SecureBootCertUpdate` | Let Smart updates start the update of the 2023 Secure Boot certificates | On or off | Off | Starts the Windows update of the certificates right before a restart that PatchVice makes, see [the rules](SMART-UPDATES.md#what-can-ride-along-with-a-restart) |

### Fleet holds

Category **Fleet holds**. The first two are for the PCs, under `HKLM\SOFTWARE\Policies\PatchVice\Smart`. The last two are for the PC of an administrator, under `HKLM\SOFTWARE\Policies\PatchVice`.

| Value | Name in the template | Type and values | Default | What it does |
|---|---|---|---|---|
| `HoldFeed` | Hold feed of the fleet | Text, an https address or a share path | Not set | Where the PCs read `PatchVice-holds.json`, or the folder with it. It can add holds and pause updates. Without it a PC gets no fleet holds and cannot be paused. The file is at most 64 KB with 1000 holds |
| `HoldFeedMaxAgeDays` | Days to use the last good hold feed | DWORD 1 to 365 | 14 | After how many days the log says that the saved copy is old. The holds of the copy stay until the list can be read again |
| `AutoHoldMinFailures` | Fleet hold: failures needed | DWORD 1 to 100 | 2 | An update is held when it failed on at least this many Pilot and Early PCs ... |
| `AutoHoldFailRatePercent` | Fleet hold: percent of PCs | DWORD 1 to 100 | 10 | ... and on at least this percent of those that tried it |

### Compare and switch

Category **Compare and switch**. Key `HKLM\SOFTWARE\Policies\PatchVice`.

| Value | Name in the template | Type and values | Default | What it does |
|---|---|---|---|---|
| `CompareHpiaPath` | Path of HP Image Assistant for Compare | Text, a path | `C:\HPIA`, then `Program Files\HP\HPIA` | Where `HPImageAssistant.exe` is, or its folder |
| `SwitchDisableServices` | Let Switch also turn off the Dell service | On or off | Off | **Turn off vendor updates** also disables the Dell Client Management Service, when Dell Command Update is the scheduler |

### Approve first

Category **Approve first**. Key `HKLM\SOFTWARE\Policies\PatchVice\Smart`.

| Value | Name in the template | Type and values | Default | What it does |
|---|---|---|---|---|
| `RequireApproval` | Require approval before updates install | On or off | Off | Updates install on the rings below only after an approval. Any value other than `0`, `false`, `no` or `off` turns it on |
| `ApprovalFeed` | Approval list | Text, an https address or a share path | Not set | Where the PCs read `PatchVice-approvals.json`, or the folder with it |
| `ApprovalFeedMaxAgeDays` | Days to use the last good approval list | DWORD 1 to 365 | 14 | How long the last copy counts when the list cannot be read. A value outside the range is read as the nearest limit |
| `ApprovalRings` | Rings that need approval | Text, such as `Early,Broad` | `Early,Broad` | The rings that need an approval |

### Central store

Category **Central store**. The first four are for the PCs, under `HKLM\SOFTWARE\Policies\PatchVice\Smart`. The last three are for the PC of an administrator, under `HKLM\SOFTWARE\Policies\PatchVice`.

| Value | Name in the template | Type and values | Default | What it does |
|---|---|---|---|---|
| `StatusDrop` | Place for the status report of each PC | Text, a folder or an https address | Not set | Where each PC writes its status report |
| `SettingsFeed` | Central settings | Text, an https address or a share path | Not set | Where the PCs read `PatchVice-settings.json` |
| `SettingsFeedMaxAgeDays` | Days to use the last good central settings | DWORD 1 to 365 | 30 | How long the last copy counts when the file cannot be read. After that, or with no copy, the PC only reports. A value outside the range is read as the nearest limit |
| `CentralGroup` | Group of this PC in the central settings | Text | Not set | The group of this PC in the central settings |
| `CentralStore` | Central store of the administrator | Text, a folder or a storage account address | Not set | The store that the **Central** page opens |
| `CentralClientId` | Client ID for the sign-in to the central store | Text, a GUID | Not set | For the sign-in to an Azure store |
| `CentralTenant` | Tenant for the sign-in to the central store | Text, a tenant ID or domain | Not set | For the sign-in to an Azure store |

## Command line

`/`, `-` and `--` all work, and upper and lower case are the same. A value follows with a space, `=` or `:`. "Administrator" means that the command needs administrator rights.

In PowerShell, use `Start-Process` to wait for the end and get the exit code:

```powershell
(Start-Process .\PatchVice.exe '/scan' -Wait -PassThru).ExitCode
```

### Scan and install

```text
PatchVice.exe /scan    [/json <file>] [/kind <list>] [/severity critical|recommended|all] [/refresh]
PatchVice.exe /detect  [/kind <list>] [/severity ...] [/json <file>]
PatchVice.exe /install [/kind <list>] [/severity ...] [/noreboot] [/dryrun]
                       [/biospassword-file <file>] [/log <file>] [/json <file>] [/refresh]
PatchVice.exe /help
```

`/scan` lists the updates. A line such as `- Fixes INTEL-SA-...` or `- Mentions CVE-...` under an update names its security advisories. `/detect` does the same and exits with 1 when updates are available. `/install` installs them (administrator).

| Option | Meaning |
|---|---|
| `/kind <list>` | A list with commas of `bios`, `driver`, `firmware`, `software`, `dock` and `other`. Without it, `/scan` shows every kind, and `/detect` and `/install` leave the BIOS out. Ask for a BIOS with `/kind bios`. Policies can cut the list further |
| `/severity <level>` | `critical` is Critical only. `recommended` is Critical, Recommended, and updates that the vendor did not rate. `all` is every one. The default is `all` for `/scan`, and `recommended` for `/detect` and `/install` |
| `/json <file>` | Writes a JSON report (schema 1) with the PC, the catalog, a summary, the updates with their security `advisories`, and for `/install` each result |
| `/refresh` | Downloads the catalog again and does not use the saved copy |
| `/noreboot` | Does not run a package that restarts the PC by itself |
| `/dryrun` | Shows what would be downloaded and run, and changes nothing |
| `/biospassword-file <file>` | A text file with the BIOS password on its first line, or the `.bin` file of HP's password tool |
| `/log <file>` | Where to write the log. The default is the folder `%ProgramData%\PatchVice\Logs` |

```powershell
# What is new for this PC
.\PatchVice.exe /scan /json "$env:TEMP\patchvice.json"

# Install drivers, firmware, software and docks that are critical or recommended
.\PatchVice.exe /install /kind driver,firmware,software,dock /severity recommended /noreboot /log C:\Windows\Temp\PatchVice.log

# A BIOS update, with the BIOS password in a file
.\PatchVice.exe /install /kind bios /biospassword-file C:\Temp\bios.txt
```

### Smart updates switches

| Command | What it does |
|---|---|
| `/smartstatus` | Shows the last status, whether the tasks exist, and the versions of the parts |
| `/smartreset holds` | Releases the holds that the check after an update made on this PC (administrator) |
| `/exportsettings <file.reg>` or `/exportsettings <file.json>` | Saves the Smart updates settings of this PC as a registry file or a central settings file, see [Export settings](SMART-UPDATES.md#where-the-settings-come-from). Other file types are refused. An existing file is kept unless you add `/force`. Returns 0 when the file is saved and 2 when it is not |
| `/register` | Makes the scheduled tasks (administrator). `PatchVice.exe` must be under Program Files. On a PC with PatchVice Service it makes none and removes old ones |
| `/unregister` | Removes the tasks (administrator) |
| `/agent` | One run of Smart updates: check, plan, install, ask for a restart. The service or the task starts it as SYSTEM |
| `/notify` | The tray icon and the notices of one user. The service or the task starts it |
| `/restartnotices` | Starts the notices for the signed-in users (administrator). The MSI runs it after an install |
| `/serviceconfig` | Sets the options of PatchVice Service and removes old tasks (administrator). The MSI runs it |

```powershell
.\PatchVice.exe /exportsettings C:\Temp\PC-0123.reg
.\PatchVice.exe /exportsettings C:\Temp\PatchVice-settings.json /force
```

### Other switches for one PC

| Command | What it does |
|---|---|
| `/version` | Prints the version, how it is installed and where it runs from |
| `/provision [/kind <list>] [/nobios] [/timeout <minutes>] [/maxsize <MB>] [/log <file>]` | Updates the PC [while Windows is set up](DEPLOY.md#update-a-pc-while-windows-is-set-up) (administrator) |
| `/biossettings [/json [<file>]]` | Shows the BIOS settings against the policy |
| `/biossettings /apply /confirm [/biospassword-file <file>]` | Writes them for the next restart (administrator) |
| `/secureboot [/json [<file>]]` | Shows the state of the 2023 Secure Boot certificates |
| `/rollback /list` | Lists the driver installs that can be rolled back, with their ids |
| `/rollback <id> /confirm` | Puts the earlier driver back on that device (administrator). Without `/confirm` it only shows what it would do |
| `/compare [/run] [/json [<file>]] [/csv <file>] [/html <file>]` | Compares PatchVice with the vendor tool. `/run` asks the tool for its list |
| `/switch /report [/dellexport]` | Shows how the vendor tools are set, and the Smart updates settings that match |
| `/switch /apply /confirm` | Turns off the update tasks of the vendor tools (administrator). It uninstalls nothing |
| `/switch /undo` | Puts back what `/switch /apply` turned off (administrator) |
| `/updatetiming [<log file>]` | Shows how long each step of the last update of PatchVice took |

### Fleet and Central switches

| Command | What it does |
|---|---|
| `/fleetholds /in <csv or folder> /out <file> [/minfailures <n>] [/failrate <percent>] [/overrides <file>]` | Makes the hold list from exported statuses, see below |
| `/approvals /feed <file or folder> [/list]` | Shows the approval list |
| `/approvals /feed <file or folder> /add <key> [/version <v>] [/note <text>] [/by <name>]` | Approves an update. A key is `vendor:id`. Without `/version`, every version |
| `/approvals /feed <file or folder> /remove <key> [/version <v>]` | Withdraws an approval |
| `/central [/status]` | Shows the central store and your role |
| `/central /setup azure\|share /out <file.ps1>` | Writes the script that sets up a store. PatchVice does not run it |
| `/central /pause [/reason <text>] [/until <yyyy-MM-ddTHH:mm>] [/ring Pilot\|Early\|Broad]...` | Pauses updates on the PCs that read the hold list. Without `/ring` all rings. `/until` is the local time of your PC |
| `/central /resume` | Ends the pause |
| `/central /report /out <file.html> [/from <yyyy-MM-dd>] [/to <yyyy-MM-dd>] [/customer <name>] [/nopcs]` | Writes the customer report. `/nopcs` leaves out the names of PCs |
| `/central /alerts` | Sends the alerts that are new, for a scheduled task |

`/fleetholds` can run every night on a server:

```powershell
PatchVice.exe /fleetholds /in C:\PatchVice\export /out \\server\share\PatchVice-holds.json
```

`/in` is the CSV file that you exported on **Fleet > Smart updates**, or a folder with exported output of the remediation. The command uses your own decisions from `%LocalAppData%\PatchVice\fleet-holds-overrides.json`. For a task under another account, name the file with `/overrides`. When it fails, the old list stays as it was. A pause in the list stays too.

### Start PatchVice with a demo PC

`PatchVice.exe --demo dell`, `--demo hp` and `--demo lenovo` open a made-up PC. Nothing is read, installed or sent. The options for pictures (`--shot`, `--page` and others) are in [Testing](TESTING.md#pictures-with---shot).

## Exit codes

| Code | Meaning |
|---|---|
| `0` | Done, or nothing to do |
| `1` | `/detect` found updates |
| `2` | Failed, or a wrong command line. When some updates failed and a restart is needed too, the code is 2 and the text says so |
| `3010` | Done, and a restart is needed |
| `4` | This PC is not supported (not a Dell, HP or Lenovo), or `ReadOnly` turned `/install` off |

Some commands use the codes in their own way:

| Command | Codes |
|---|---|
| `/agent` | 0 done, 3010 a restart is pending, 2 failed |
| `/provision` | 0 done, partly done, or the make is not supported, so that the setup does not fail. 3010 a restart is needed. 1 the installer of a BIOS or firmware ran and failed, or no administrator rights. 4 Windows PE |
| `/biossettings` | 0 as wanted, 1 some differ, 2 failed, 4 the PC has no way to read them. With `/apply`: 3010 when written |
| `/secureboot` | 0 done or it does not apply, 1 not done, 2 failed |
| `/compare` | 0 the same, 1 different, 2 failed, 4 no vendor tool |
| `/central /status` | 0 when a role was found, else 2 |
| `/fleetholds`, `/central /report`, `/central /pause`, `/central /resume`, `/central /alerts`, `/updatetiming` | 0 done, 2 failed |

## Exit codes of the vendors

PatchVice turns the exit code of an installer into a sentence in History. For a vendor that gives no list, 0 is success and 3010 means that a restart is needed.

| Vendor | Code | Meaning |
|---|---|---|
| Dell | 0 | Installed |
| Dell | 1 | Failed |
| Dell | 2 | Installed, a restart is needed |
| Dell | 3 | Not needed: already installed, or a related part is missing |
| Dell | 4 | Not possible: something that the update needs is missing |
| Dell | 5 | Not for this PC |
| Dell | 6 | The update restarts the PC now. Run PatchVice again after the restart |
| Dell | 7 | A BIOS password is needed, or the one given is wrong |
| HP | 0 | Installed |
| HP | 3010 | Installed, a restart is needed |
| HP | 1641 | Installed, the installer started a restart |
| HP | 273 | A BIOS update is ready. Restart to finish it |
| HP | 282 | The PC already has this BIOS or a newer one |
| HP | 1602 | Cancelled |
| HP | 1603 | The installer failed |
| Lenovo | 0 | Installed |
| Lenovo | 3010, 1641 | Installed, a restart is needed, or the PC restarts |
| Lenovo | Others | As the package lists them |

A Lenovo package also has a reboot type: 1 the package restarts the PC, 3 a restart is needed, 4 a shutdown, 5 a restart later.

## Files and folders

What each file holds and who can read it is in [Privacy](../PRIVACY.md#on-the-pc).

**In `%ProgramData%\PatchVice`, for the whole PC**

| Path | What it is |
|---|---|
| `Logs` | The log of each run and each install |
| `Logs\Service.log` | The log of PatchVice Service |
| `History.jsonl` | The history |
| `Cache`, `Downloads` | The vendor catalogs, kept 24 hours by default, and the update files. For SYSTEM and administrators |
| `DriverBackup` | Copies of replaced drivers. For administrators |
| `Switch\changes.json` | What **Turn off vendor updates** changed, for **Undo** |

**In `%ProgramData%\PatchVice\Smart`, for Smart updates**

| Path | What it is |
|---|---|
| `status.json` | The status of the last run. Users can read it |
| `Reports\report-YYYY-MM-DD.json` | The last report of each day, kept 30 days. Users can read it |
| `Users\<SID>.json` | The choice of one user, and how many notices they saw. A user can only delay their own notices. The agent removes a file that another user made, and a link that a user put there |
| `state.json` | What the next run needs: when an update was first seen, the waiting restart and its deadline, what waits for the check, holds on this PC, failures, and the last 20 findings. For SYSTEM and administrators |
| `postpone.json` | The one postpone of the waiting restart. Only the agent writes it. A damaged file counts as used |
| `holdfeed.json`, `approvals.cache.json`, `settings.cache.json` | The last good copies of the lists. They hold a hash of the address, not the address, and a renewed key in the address keeps the copy |
| `settings.view.json` | A copy of the central settings that users can read, for the page and the tray icon |
| `Run` | The copy of `PatchVice.exe` that the agent runs from |

A read of a list is given up after 60 seconds, and writing the status report after 20. A failed read never replaces a good copy.

**In `%LocalAppData%\PatchVice`, for one user**

| Path | What it is |
|---|---|
| `Run` | The copies of `PatchVice.exe` that the window and the tray icon run from |
| `Accounts` | The sign-ins, encrypted for the Windows user |
| `fleet-<tenant>.json` | The devices read from Intune, kept for a day |
| `fleet-holds-overrides.json` | Your own Hold, Release and Pin decisions |
| `Packages`, `Updates` | What you built, and downloaded updates of PatchVice |
| `Alerts` | What was already sent |

The log of `/provision` is `PatchVice-Provision.log`, in the format of CMTrace. It is in `%ProgramData%\Microsoft\IntuneManagementExtension\Logs`, else in `%ProgramData%\PatchVice\Logs`.

## Registry

| Key | What it holds |
|---|---|
| `HKLM\SOFTWARE\Policies\PatchVice` | The [policies](#policies), with `\Smart` and `\BiosSettings` |
| `HKLM\SOFTWARE\PatchVice` | `InstallDir`, the folder of the MSI install |
| `HKLM\SOFTWARE\PatchVice\SmartSettings` | The Smart updates settings of this PC. The names are those of the policies with `Smart` in front, such as `SmartRing`. Two differ: `SmartMode` is the same, and `SmartUpdates` is `SmartEnabled` |
| `HKLM\SOFTWARE\PatchVice\Smart` | The [status values](#status-values) |
| `HKLM\SOFTWARE\PatchVice\Provision` | The result of `/provision`: `Result`, `Installed`, `Failed`, `Skipped`, `Duration` and `Context` |
| `HKCU\Software\PatchVice` | The settings of the app for one user |

### Status values

Smart updates write these after each run, to `HKLM\SOFTWARE\PatchVice\Smart`. Most are also in `status.json`.

| Value | Meaning |
|---|---|
| `Enabled`, `Mode` | 1 when Smart updates are on, and `On`, `ReportOnly` or `Off` |
| `Ring`, `Schedule` | The ring, and `Daily`, `Weekly` or `Monthly` |
| `Waiting`, `Installed`, `Held` | How many updates wait, were installed in the last run, and are on hold |
| `AwaitingApproval` | How many wait for an approval. -1 when approval is not required |
| `RestartPending`, `RestartDeadline` | 1 when a restart waits, and by when |
| `ForceHeld` | Why a forced restart waits, in words. Empty when nothing holds it. In `status.json` it is `ForceHeldBecause` |
| `BlockedVendorRestarts` | Restarts by vendor installers that PatchVice stopped in the last 30 days |
| `HealthProblems`, `LastHealthText` | Findings of the last 7 days whose update is still on hold, and the last one in words |
| `Conflicts`, `ConflictCount` | The other update tools on this PC, and how many |
| `Cves` | Open advisories with a score of 7 or more, or known exploited. -1 when not known |
| `BiosDiffering` | BIOS settings that differ from the policy. -1 without a policy |
| `SecureBootCert` | The state of the certificates, with the codes of `sbc=` below |
| `FailedKeys`, `InstalledKeys` | Updates that failed or were installed in the last 14 days |
| `LastRun`, `LastError`, `Summary` | When it ran, what went wrong, and what it did in one sentence |

`status.json` also has `RestartPendingSince` and `OtherUsersSignedIn`.

## The PV1 line

The status script for Intune (`Report-PatchViceSmartStatus.ps1`) writes one line that starts with `PV1|`. Fleet reads it. It exits with 1 when a restart is pending or a device has a problem, else 0. The line has at most 2048 characters.

```text
PV1|ring=Early|sched=Weekly|on=1|mode=On|waiting=3|installed=2|held=1|restart=1|deadline=2026-12-18T17:00|health=0|run=2026-12-16T13:12|err=|sum=text
```

| Field | Meaning |
|---|---|
| `ring=`, `sched=`, `on=`, `mode=` | The ring, the schedule, 1 when on, and `Off`, `ReportOnly` or `On` |
| `waiting=`, `installed=`, `held=` | Counts of updates |
| `restart=`, `deadline=` | 1 when a restart waits, and by when |
| `health=` | Health problems |
| `run=`, `err=`, `sum=` | The last run, the last error, and a summary |
| `conflicts=` | Other update tools, with commas |
| `cves=` | Open serious advisories. Fleet shows it on the tab Security |
| `bios=` | BIOS settings that differ, only with a policy for them |
| `sbc=` | The Secure Boot certificates: `upd`, `prog`, `bios`, `none`, `task`, `off`, `legacy`, `err` or `unk` |
| `apw=` | Updates that wait for approval, only when approval is required |
| `hf=`, `hi=` | Updates that failed and that were installed in the last 14 days, as `vendor:id`, newest first, at most 8 each |

A field that a PC does not know is left out. An older PatchVice or an older status script writes fewer fields, and Fleet still reads the line. Upload the script again to get the new fields: `hf=`, `hi=` and `sbc=` need the script of 1.4, and `apw=` the one of 1.5.

## Hosts

PatchVice uses https for all of these. Allow the hosts of the PC makers you have.

| Vendor | Hosts | What is read | Checked by |
|---|---|---|---|
| Dell | `downloads.dell.com`, `dl.dell.com` | `catalog/CatalogIndexPC.cab`, the catalog of the model, `DriverPackCatalog.cab`, and the files | The signature of the catalog, and SHA-256 or MD5 of each file |
| HP | `hpia.hpcloud.hp.com`, `ftp.hp.com`, `ftp.ext.hp.com` | `ref/platformList.cab`, the catalog of the model and Windows version, `HPClientDriverPackCatalog.cab`, and the files | The signature of the catalog, and SHA-256 of each file |
| Lenovo | `download.lenovo.com` | `catalog/<machine type>_Win11.xml` or `_Win10`, the description of each package, `cdrt/td/catalogv2.xml` for driver packs, and the files | SHA-256 in the description of each package |

These are for other features:

| Host | Used for |
|---|---|
| `api.github.com`, `github.com`, `objects.githubusercontent.com`, `release-assets.githubusercontent.com` | The check for a new version of PatchVice, and its download |
| `www.cisa.gov`, `raw.githubusercontent.com`, `api.github.com` | Security advisories. Kept for 24 hours, CVE scores for 7 days. Turn it off with `AdvisoryOnline` |
| `login.microsoftonline.com`, `graph.microsoft.com` | The sign-in for Fleet, Packages and an Azure central store. Only when you sign in |
| `*.blob.core.windows.net` | The upload of an app that you publish to Intune. No sign-in token goes there |
| Your central store: `<account>.blob.core.windows.net` or your file share | Only when you set one up |
| Your Teams webhook and mail server | Only when you set up [alerts](CENTRAL.md#alerts) |
| `northeurope-2.in.applicationinsights.azure.com` | Anonymous usage data, only when you turn it on |

With a mirror policy, PatchVice uses the host of your mirror for that vendor.

## Microsoft Graph permissions

Only the pages for administrators sign in. A scan, an install and the command line never ask you to. PatchVice opens your browser and asks for delegated permissions, so it can do only what your own account may do. By default it uses the app Microsoft Graph Command Line Tools. Use your own app registration with `GraphClientId` and `GraphTenant`.

| Permission | Used for |
|---|---|
| `openid`, `profile`, `offline_access` | To know who signed in and to stay signed in |
| `DeviceManagementManagedDevices.Read.All` | **Fleet**: reads the Windows devices and the BIOS version each reports |
| `DeviceManagementConfiguration.ReadWrite.All` | **Driver approvals**: reads the profiles, changes approvals and syncs an inventory. **Ring settings as Intune policy**: creates, updates and assigns the three profiles |
| `DeviceManagementApps.ReadWrite.All` | **BIOS app** and **provisioning app**: creates, updates and assigns the app |
| `GroupMember.Read.All` | Finds groups by name. Off by default (**Look up groups** in Settings) |

- Your account also needs an Intune role that allows what you do.
- The permissions for Fleet and Driver approvals are asked for when you sign in, unless you turn that off in Settings.
- `DisableGraphSignIn` turns the sign-in off for everyone.

**An Azure central store** has its own sign-in, with the app **PatchVice Central** that the set-up script makes. It uses Azure Storage `user_impersonation`, to read and write the store as you, and Graph `User.Read`. To show your role, PatchVice asks Microsoft Graph which of the three groups you are in, with the Intune sign-in when you have one. A file share needs no sign-in.
