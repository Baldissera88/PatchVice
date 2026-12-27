# Testing PatchVice

This page is for administrators and testers who want to check PatchVice before they use it: with the built-in demo, and with a checklist for lab PCs of each make. Parts with the label [Beta](../README.md#how-mature-is-it) need this most.

**On this page:** [The demo](#try-it-with-the-demo) · [Pictures](#pictures-with---shot) · [Automatic tests](#automatic-tests) · [Test on lab machines](#test-on-lab-machines) · [Real systems for the central parts](#12-patchvice-150-on-real-systems) and [for the pause and alerts](#14-patchvice-160-on-real-systems) · [Report what you find](#reporting-what-you-find)

## Try it with the demo

`--demo` opens PatchVice with a made-up PC and made-up updates. Nothing is read from the PC, the network or the registry, nothing is installed, no update check is made and no sign-in is asked for. Settings stay in memory, so a demo run leaves nothing behind. It works on any Windows PC, whatever its make.

```text
PatchVice.exe --demo dell       # a Dell Latitude 7440
PatchVice.exe --demo hp         # an HP EliteBook
PatchVice.exe --demo lenovo     # a Lenovo ThinkPad
PatchVice.exe --demo            # Dell
```

What to look at in the demo:

- **Home** shows the headline, the PC card, a note from the last scan and recent installs. **Scan now** runs again.
- **Updates** has a BIOS (critical, restart needed), drivers, firmware, software and a dock. Select recommended, press **Install selected** and watch the steps. The BIOS shows the extra confirmation, password and BitLocker note. The demo "installs" without running anything: updates end as installed, and the BIOS and any update that needs a restart end as installed with a restart needed. History shows a made-up failed install from the past. The next scan shows the installed ones as up to date.
- **Drivers**, **Software** and **History** have made-up data. History also shows the installs of the demo run.
- **Fleet** shows made-up Intune devices in six models, with BIOS versions, and driver update profiles under **Driver approvals**. **Packages** builds a BIOS package, a driver pack and remediation scripts from made-up data. Publishing is not done in the demo.
- Use **Ctrl+K**, **Alt+1** to **Alt+7**, Back and Forward and the themes.

The three makes use different catalogs and different installer exit codes, so look at all three: the reasons, sizes and exit code sentences differ a little.

## Pictures with --shot

`--shot <file.png>` draws the window to a picture with made-up data and exits. Nothing is saved to the registry, no update check is made and no sign-in is asked for. It is how the pictures in `docs/images` are made, see [Pictures](dev/RELEASE.md#pictures).

```text
PatchVice.exe --demo dell --page updates --theme vice --size 1400x900 --shot updates.png
```

| Option | Meaning |
|---|---|
| `--page <id>` | `home`, `updates`, `smart`, `compare`, `drivers`, `biossettings`, `software`, `history`, `fleet`, `central`, `remote`, `packages` or `settings` |
| `--theme <name>` | `light`, `dark`, `vice`, `terminal`, `amber`, `synthwave` or `system` |
| `--size WxH` | The size of the window, such as `1400x900` |
| `--scale <percent>` | The display scale, such as `150`, to check that nothing is cut off |
| `--select <text>` | The state a page shows when it has more than one: Updates `install`, `done`, `details`, `all` or `cantcheck`; Fleet `approvals`, `automatic`, `busy` or `signedout`; Packages `built`, `published`, `drivers`, `scripts` or `smart-rollout`; Central `devices`, `rollout`, `approvals`, `holds`, `settings`, `alerts`, `setup`, `paused`, `guide` (`guide2` to `guide6`) or `nostore`; Smart updates `policy` or `notice-restart`; Home `scanning` |
| `--fold` | Start with the sidebar folded |

On Linux with Mono, the demo and the pictures run under a virtual screen:

```sh
xvfb-run -a -s "-screen 0 1600x1000x24" mono PatchVice.exe --demo hp --page updates --theme vice --size 1400x900 --shot updates.png
```

Look at every picture for a real name, path or computer before you use it.

## Automatic tests

`./tests/run.sh` builds the source with the tests and runs them under Mono. The vendor engines (Dell, HP, Lenovo), the matching of drivers, the installer, the exit codes, the command line, the policies, the scripts and the Graph code are tested with fixtures and fakes. It ends with `ALL TESTS PASSED`. A part of the name runs only those tests: `./tests/run.sh Policy`. The pages and the real PC are not covered: use the checklist below for them.

## Test on lab machines

Use lab PCs, not users' PCs, and an Intune test tenant that is not in production. Have at least one PC of each make you support, a model with a BIOS that is a version or two behind, and a way to recover a PC (the vendor's recovery tool, a spare of the same model). Take a note of the model, system id, BIOS version and Windows build of each.

### Before you start

- [ ] PatchVice is installed with the MSI on a lab PC of each make (`msiexec /i PatchVice.msi /qn`), or `PatchVice.exe` is on the PC
- [ ] The PC can reach the vendor hosts (see [Hosts](REFERENCE.md#hosts)), or a mirror is set
- [ ] BitLocker is on, and you have the recovery key
- [ ] LogVice is installed, to read the install logs
- [ ] Start PatchVice as administrator

### 1. First start and the window

- [ ] The window opens on Home without an error. The Activity strip says `PatchVice` and the version you installed
- [ ] The sidebar, themes, Ctrl+K, Back and Forward work
- [ ] **Settings > Privacy** says usage data is off until you turn it on

### 2. The MSI

- [ ] Install, upgrade over an earlier build with PatchVice closed, and uninstall (the command in [Deploy](DEPLOY.md#install-the-msi)). The Start menu shortcut appears and goes. The product code is found by Intune or Configuration Manager detection

### 3. Scan

- [ ] **Scan now** shows the right model, serial number, model id, BIOS version and date, Windows build, BitLocker state and power
- [ ] The catalog line says the make, whether it came from the saved copy, and that the signature was checked (Dell and HP)
- [ ] Every update has a reason in plain words, and the sizes look right
- [ ] The BIOS in the list is newer than the installed one. An update that is already installed is **Up to date** and one for other hardware is **Not for this PC** (show them with **Show up to date and not for this PC**)
- [ ] An update with the chip **Can't check** has a grey box and cannot be ticked
- [ ] On HP, with a Windows version HP has no catalog for yet, Home says which catalog was used instead
- [ ] With the network off, the saved catalog is used and Home says so. **Refresh catalog** then says it cannot reach the vendor
- [ ] **Drivers** lists the drivers with the right versions, and the ones with an update are marked. **Software** lists the vendor software and the installed apps

### 4. Install

- [ ] Install one driver. The steps run (Downloading, Checking, Installing, Done), History has a line, and a log is in `%ProgramData%\PatchVice\Logs`
- [ ] Change one byte of a downloaded file in `%ProgramData%\PatchVice\Downloads` between Checking and Installing, or use a test file whose hash is wrong. The install stops with a hash message and the file is deleted
- [ ] Install recommended updates together. The BIOS, if ticked, is last
- [ ] Cancel in the middle. The current update finishes, the rest are cancelled
- [ ] An update that needs a restart ends as **restart needed** and PatchVice does not restart the PC. A package that restarts the PC by itself is named in the window before **Install**
- [ ] Start a Windows update that leaves a restart pending, then start an install. A BIOS or firmware is refused with "Restart this PC first". A driver installs

### 5. The BIOS

Do this on a PC you can recover.

- [ ] On battery, the BIOS update is refused. On AC power but below 30 percent it is refused too
- [ ] The confirmation needs the tick. The password box is there (and the `.bin` file choice on HP)
- [ ] BitLocker protection is suspended before the BIOS runs (`manage-bde -status` shows protection off with 2 reboots left) and is on again after the restarts
- [ ] With **Suspend BitLocker** off in Settings, the window says BitLocker will not be suspended
- [ ] With a BIOS password set in the BIOS, a wrong password gives a failure with the vendor's message (Dell exit code 7), and the right one installs. The password is not in the log
- [ ] After the restart the BIOS version is the new one, and the next scan says the BIOS is up to date
- [ ] On each make, check the exit code of the BIOS in the log: Dell 2, HP 3010 or 273, Lenovo as the package says

### 6. Command line

- [ ] `PatchVice.exe /scan /json C:\Temp\scan.json` writes the JSON and exits 0. In PowerShell: `(Start-Process .\PatchVice.exe '/scan' -Wait -PassThru).ExitCode`
- [ ] `/detect` exits 1 when updates are available and 0 when none are
- [ ] `/install /kind driver /dryrun` shows what would run and installs nothing
- [ ] `/install /kind driver /noreboot` as administrator installs, and exits 0 or 3010. Without administrator rights it says so and exits 2
- [ ] `/install` without `/kind` leaves the BIOS out. `/install /kind bios` includes it
- [ ] On a PC that is not a Dell, HP or Lenovo, `/scan` exits 4
- [ ] A wrong switch exits 2 and shows the usage

### 7. Policies

Set each with a policy, or by hand under `HKLM\SOFTWARE\Policies\PatchVice`, and check the window and the command line:

- [ ] `ReadOnly` = 1: no install button, `/install` exits 4, `/scan` and `/detect` work, nothing can be published
- [ ] `DisableBiosUpdates` = 1: no BIOS in the list or in `/install /kind bios`
- [ ] `AllowedKinds` = `driver,dock`: only those kinds are listed. An empty or wrong list allows nothing
- [ ] `RequireAcPower` = 1: an install on battery is refused, and **Allow on battery** is locked
- [ ] `DellCatalogUrl`, `HpCatalogUrl` or `LenovoCatalogUrl` set to a mirror: the scan uses the mirror, and a mirror address that is not https is ignored
- [ ] `DisableUpdateCheck` and `DisableUsageData` = 1: no check, no question about usage data
- [ ] `DisableGraphSignIn` = 1: the Fleet page is hidden and Packages cannot publish. `GraphClientId` and `GraphTenant` are used at sign-in

### 8. Fleet, Packages and approvals (test tenant)

- [ ] Sign in. The Fleet page lists the Windows devices by model with BIOS versions. **Find the newest BIOS** works for each make (for Dell after **System id...**)
- [ ] **Behind**, **Up to date** and **Unknown or not checked** add up to the number of devices
- [ ] **Driver approvals** lists the profiles of the tenant. Approve, decline and pause change a driver in a **test** profile, and Intune shows it
- [ ] **Packages > BIOS app for Intune** builds a package, and **Publish to Intune** creates the app with its detection, requirement and return codes. Assign it to a test group of one PC and check that it installs, that the PC restarts as Intune says, and that detection then passes
- [ ] **Driver pack** downloads and unpacks a pack, and the import script runs in a lab Configuration Manager site
- [ ] **Remediation scripts** run as a proactive remediation on a lab PC: the detection output lists the updates, the remediation installs them, and the next detection exits 0

### 9. Updates of PatchVice and usage data

- [ ] With a newer release published, **Settings > Updates** offers it, shows the release notes, and **Install** checks the checksum and installs
- [ ] Usage data: the question on a fresh profile, **What is sent**, turning it off, and the policy `DisableUsageData`

### 10. Smart updates

Use a lab PC (a laptop for the battery checks), with PatchVice installed by the MSI and Windows PowerShell 5.1. These checks need a real PC: the demo cannot show them.

- [ ] 1. **Turn on from the page, no policy.** Open **Smart updates** as administrator and press **Turn on**. The mode is Report only, and the values are in `HKLM\SOFTWARE\PatchVice\SmartSettings`. A run reports `Enabled` 1 and `Mode` `ReportOnly` in `HKLM\SOFTWARE\PatchVice\Smart` and installs nothing. After **Switch to On** the next run installs what is due
- [ ] 2. **Two users signed in.** Sign in with two users (fast user switching). Each gets a tray icon
- [ ] 3. **A window install with nobody signed in** restarts the PC within about a minute. The run 5 minutes after the boot clears the pending restart and does not restart again
- [ ] 4. **A driver that needs no restart but returns 3010** outside the window: the deadline is the next window plus 48 hours, and no restart is forced earlier. A BIOS that rides along with a Windows restart keeps install plus 48 hours. BitLocker resumes after the restart
- [ ] 5. **A planted Smart folder.** Make `%ProgramData%\PatchVice\Smart` as a standard user before PatchVice does, with a `Users` junction to another folder and a `state.json`. After the next run the junction is gone, the folder it pointed to is unchanged, and the planted `state.json` is deleted
- [ ] 6. **A choice made in someone else's name.** User A makes the choice file of user B with "now". User B's PC is not restarted, and the file is removed
- [ ] 7. **Restart tonight with the laptop asleep through 22:00.** There is no restart in the morning, and the notice asks again
- [ ] 8. **The tray menu with the keyboard only** (Windows+B, the arrow keys, the menu key or Shift+F10): every choice can be reached and used
- [ ] 9. **A camera left in use** by a killed app stops blocking installs after 12 hours
- [ ] 10. **Health check.** A device that already has a problem gets no hold after an unrelated install. After an install that breaks a device, that update is held, `HealthProblems` is 1, and **Release holds on this PC** (and `PatchVice.exe /smartreset holds`) clears it and sets `HealthProblems` to 0
- [ ] 11. **The MSI.** `msiexec /i PatchVice.msi SMARTUPDATES=1 /qn` installs PatchVice Service, and no scheduled tasks stay. The service runs Smart updates, also after an upgrade. Uninstalling removes the service
- [ ] 12. **The generated scripts** from Packages > Smart updates rollout (register, unregister, status) run on Windows PowerShell 5.1, both the 64-bit and the 32-bit host, and the status script writes one `PV1|` line
- [ ] 13. **An update while PatchVice runs.** Use a PC where Restart Manager is off if you can (`DisableAutomaticApplicationShutdown` = 1 under `HKLM\SOFTWARE\Policies\Microsoft\Windows\Installer`), and test with a newer version (installing the same MSI again only runs maintenance mode and replaces nothing). With Smart updates on, open the window, check that the tray icon shows and that an agent cycle can run (`Get-Process PatchVice` shows the window and the notifier from `%LocalAppData%\PatchVice\Run`, the agent from `Smart\Run`). Home shows "Running from a copy so updates never wait for you to close PatchVice" under "Installed with the MSI". Install the newer MSI silently (`msiexec /i PatchVice.msi /qn /norestart`): no "files in use", no restart, and `C:\Program Files\PatchVice\PatchVice.exe` is replaced at once. Within about two minutes the window shows "PatchVice <new version> is installed. Restart PatchVice to use it." (strip at the bottom, and Home says "Restart PatchVice to use <new version>"), it does not close by itself, and **Restart PatchVice** asks about unsaved work, closes, and opens the new version on the same page. The tray icon switches to the new version by itself within about a minute, and `PatchVice.exe /smartstatus` lists the versions of the agent and the notifier (a warning appears when one still differs after 10 minutes). The in-app updater does the same as before (close, install, start again) and starts the new installed file, not the copy. Uninstall the MSI with the window open: it says "PatchVice was uninstalled. Close this window.", the copies in `Smart\Run` that do not run are gone, and the per-user copies are removed when the window and the notifier end. The portable `PatchVice.exe` (outside Program Files) runs in place and makes no copy. `PatchVice.exe /version` prints "PatchVice <version> (MSI, C:\Program Files\PatchVice)". Upgrading from 1.2.5 or older needs one close of the window for the first replacement
- [ ] 14. On a PC without PatchVice Service, **`schtasks /query /xml`** of both tasks matches what PatchVice made: the triggers, the account (SYSTEM for the agent, the log on user group for the notices), and the highest run level

Then look at **Fleet > Smart updates** in a test tenant after the status remediation has run, and check that the PC shows with its ring and its restart deadline.

### 11. No unintended restarts (1.2)

Use a lab PC with PatchVice installed by the MSI, Smart updates on, and an update that needs a restart waiting (so a restart is pending). For the countdown checks lower `RestartDeadlineHours` or set the deadline in `state.json` to the past. These checks need a real PC.

- [ ] 1. **Who counts as signed in.** Run `query session` in three situations: with the console locked, with fast user switching (a second user signed in and switched away) and with a disconnected remote session. In every one the user is listed, PatchVice counts the PC as signed in (the status page shows a user), and **no restart happens in the restart window**
- [ ] 2. **An administrator with an Entra ID account.** Run the agent elevated (`PatchVice.exe /agent`) while a user with an Entra ID account is signed in. The user counts as signed in (also when Windows gives no name for the SID) and no restart happens in the window
- [ ] 3. **The restart watch.** During an install of an update, run `shutdown /r /t 120` from another session. The watch stops it (`shutdown /a`), History shows "Stopped a restart started by ...", and `BlockedVendorRestarts` goes up. Then press **Restart now** in the app during an app install: it goes ahead and is not stopped
- [ ] 4. **HP BIOS with `-s -r -b`** in the CVA: the install command in the log has no `-r`, the BIOS installs without restarting the PC, and the exit code is 3010. Try `-sbr` too
- [ ] 5. **Dell DUP** with `/s`: exit code 2 (restart needed) and the PC does not restart. Try `/s/r` in the command too
- [ ] 6. **Lenovo `winuptp -s`**: no restart by the package
- [ ] 7. **Lenovo reboot type 1 or 4 package.** It installs only with nobody signed in. Sign in during the run (a second session): the next package of that kind is skipped with "someone is signed in now"
- [ ] 8. **A ring in Report only.** The ring's policy has `SmartMode` = `ReportOnly`. Intune shows `mode=ReportOnly` in the PV1 line, Fleet shows "(report only)" next to the ring, nothing is installed and no restart happens
- [ ] 9. **A typo.** Set `SmartMode` to `Onn`. The status says Report only
- [ ] 10. **A notice on an untouched PC.** Leave an unlocked PC alone for more than 5 minutes while a restart notice shows: `NoticesSeen` in `%ProgramData%\PatchVice\Smart\Users\<SID>.json` stays 0. After you touch the PC and the notice stays for 5 seconds, it counts
- [ ] 11. **Postpone.** Press **Postpone 1 hour** on a countdown after the deadline: the restart waits an hour. Damage `postpone.json` (make it text) and let the next deadline come: there is no second postpone
- [ ] 12. **Active hours.** Set the active hours in Windows Update (Settings > Windows Update > Advanced options > Active hours, also the automatic setting). A forced restart waits until they end, and the card says so
- [ ] 13. **A call during the forced restart window.** Start a call (microphone in use) after the deadline. The restart is held for up to 72 hours past the deadline (`DeadlineGraceHours`), and it goes on when the call ends
- [ ] 14. **Two users signed in.** **Restart now** from one is refused with: "Another user is signed in on this PC, so PatchVice can't restart it now. It restarts at the deadline, outside active hours." Neither the card nor the tray offers Restart now or Restart tonight, and `shutdown.exe` is not called. Sign the second user out and the buttons come back at the next status
- [ ] 15. **A policy change during a countdown.** Start a countdown (after the deadline), then switch the policy to Report only (or Off, or Remind). At the next agent run the countdown is stopped (`shutdown /a`), the status shows no countdown and the log says so

**Other update tools** (the Smart updates page, Home, `PatchVice.exe /smartstatus` and the Fleet column must name each one, with what to change):

- [ ] 16. **Windows Update drivers.** With `ExcludeWUDriversInQualityUpdate` not set: found. Set it to 1 in policy: gone at the next run
- [ ] 17. **Dell Command | Update** installed with an automatic or scheduled setting: found. After `dcu-cli /configure -scheduleManual`: gone
- [ ] 18. **HP Support Assistant** installed: found on an HP PC. Removed: gone
- [ ] 19. **HP Image Assistant** with a scheduled task: found. Task removed: gone
- [ ] 20. **Lenovo Commercial Vantage** with automatic updates: found. Turned off by its policy: gone
- [ ] 21. **Lenovo System Update** with its scheduled tasks, and **Thin Installer** with a scheduled task: found, and gone when the task is removed
- [ ] 22. **`WarnUpdateSourceConflicts` = 0**: nothing is found or shown. Any other value keeps the check on

### 12. PatchVice 1.5.0 on real systems

Built and tested on stand-ins only: tick each line on lab PCs and a test tenant before production. The guide is [CENTRAL.md](CENTRAL.md).

**Share store**

- [ ] The set-up script with `-WhatIf` on a lab file server lists the changes and changes nothing
- [ ] The script makes the folders, the three groups, the rights and the share, and a second run changes nothing
- [ ] A PC (computer account) writes its report to `status`, can write it again, and cannot list or read the other reports. After the PC is set up again, its old report is removed on **Devices** and it can write a new one
- [ ] A reader, an operator and an admin each see the right role on **Central**, and the store refuses what the role does not allow
- [ ] `/central /status` shows the store and the role

**Azure store**

- [ ] The set-up script with `-WhatIf`, then for real, creates the groups, the app, the account, the containers, the role assignments, the access rules and the values file
- [ ] Sign in on **Central** (with `CentralClientId` and `CentralTenant`), after consent, as reader, operator and admin
- [ ] The role is shown with and without the Intune sign-in
- [ ] A PC writes its report with the status key, and reads the lists and settings with the read key
- [ ] A PC key cannot list, read other reports, delete, or change approvals, holds or settings
- [ ] Running the script again with a new end date keeps the addresses working
- [ ] After rotating `key1` and running the script again, the old addresses no longer work

**Approve first**

- [ ] With `RequireApproval` and `ApprovalFeed`, an Early or Broad PC waits, and a Pilot PC installs
- [ ] An approval on the Approvals tab lets the next run install it. **This version only** holds back a newer version
- [ ] A held update stays held also when approved
- [ ] With the list unreachable, the saved copy is used, and after `ApprovalFeedMaxAgeDays` nothing new installs
- [ ] Two admins saving at the same time get "Someone else saved first"
- [ ] A hold saved on the Holds tab reaches a PC with `HoldFeed`, and stays while the list cannot be read
- [ ] With `ReadOnly` on the administrator's PC nothing is saved to the store

**Central settings**

- [ ] A PC with no Smart updates settings policy takes the settings, and the page says "Set centrally"
- [ ] A group, by `CentralGroup` and by the PC list, wins over All PCs
- [ ] With any one Smart updates settings policy the PC ignores the file
- [ ] With Smart updates off and `SettingsFeed` set, PatchVice Service runs the agent and a central On arrives
- [ ] With the file unreachable, the saved copy is used; with no copy young enough the PC only reports, and nothing installs or restarts
- [ ] A local hold stays in force next to central holds

**Remote PC and Check now**

- [ ] **Remote PC** reads another PC over `C$`, also with another account
- [ ] The messages for a PC that is off, without PatchVice, and with Smart updates off are right
- [ ] **Check now** starts one run of PatchVice Service there, and a second request within 5 minutes does not
- [ ] **Check now** is off for a PC with scheduled tasks only and under `ReadOnly`

**Intune policy**

- [ ] **Publish to Intune...** shows the preview and creates three profiles, and a PC in the group gets the values
- [ ] A second publish updates only the marked profiles, and a same-named profile without the mark is left alone
- [ ] **Assign to a group...** assigns, by name and by object id, and not to a profile that already has an assignment
- [ ] A PC that has a ring profile ignores central settings

### 13. PatchVice 1.5.1

- [ ] After an update from inside PatchVice, **Activity** says how long it took, and `PatchVice.exe /updatetiming` shows the table for the same log
- [ ] On a lab PC of each make, `Detect-PatchViceOtherUpdateTools.ps1` as SYSTEM in the 64-bit PowerShell names the tools that are there, and changes nothing
- [ ] `Remediate-PatchViceOtherUpdateTools.ps1` as delivered changes nothing. With one switch set to `$true` it disables only the update tasks of that tool, and `Enable-ScheduledTask` puts them back
- [ ] After a restart and after an update, **PatchVice on this PC** says **Starting** or **Updating**, and then the version
- [ ] On a PC with a Smart updates policy, the bar names the settings, and **Copy the policy values** copies no key from an address
- [ ] The lists fit their width when you open their page or tab

### 14. PatchVice 1.6.0 on real systems

Not yet checked: everything in part 12, and the points below. Use lab PCs, a test store and a test Teams channel.

- [ ] A pause from the **Central** page: a PC with `HoldFeed` installs nothing at its next run, says why, and the bar counts it as confirmed. A PC without `HoldFeed` is counted as not reached.
- [ ] A pause of one ring only: the other rings install as before.
- [ ] Rest the mouse on the tray icon of a paused PC: it says "Paused by your administrator", with the end when there is one. After **Resume...** and the next run it says what waits.
- [ ] A pause set during a run, before the first install: nothing installs. Set while a list of updates installs: the installer that runs finishes, the next ones wait (the PC looks again after two minutes), and no restart starts.
- [ ] A restart countdown that runs stops when the pause arrives. A person can still restart. After **Resume...** a deadline that passed has its full time again.
- [ ] A pause with an end: it ends at that time, also with the PC offline.
- [ ] An operator can pause and resume; a reader cannot. With `ReadOnly` nothing is saved.
- [ ] Save holds from **Central**, from **Fleet** and with `/fleetholds` while paused: the pause stays.
- [ ] `/central /pause` and `/central /resume`, and their exit codes.
- [ ] Rollout against what you know from a few lab PCs: counts, what waits and why, states, the CSV.
- [ ] A customer report: the figures, the note on how complete it is, printed on A4, and `/nopcs`.
- [ ] Alerts: a test and a real message to a Teams Workflows webhook and to your mail relay, with and without TLS. Each thing is sent once.
- [ ] `Register-PatchViceAlerts.ps1` with `-WhatIf`, then for real, for an Azure store and for a share with another account. The task sends without a window.
- [ ] The guide: from no store to the first report, in Azure and on a share. Close it halfway and open it again.
- [ ] A PC with PatchVice 1.5 beside PCs with 1.6: its report is read, and the pause says it does not know it.

### 15. PatchVice 1.6.2 during Windows setup

- [ ] Autopilot with the MSI and a Smart updates policy **On**, both assigned to the device: nothing installs and nothing restarts during the device phase and the account phase. `Service.log` says "Smart updates wait" once, and "Windows is set up. Smart updates start." about 10 minutes after the desktop.
- [ ] The same with pre-provisioning: seal the PC, start it a day later, and look at the log again.
- [ ] The same with a task sequence that installs the MSI.
- [ ] The provisioning app as a blocking app: it runs in the device phase, a Wi-Fi or LAN driver comes after the other drivers, and the page goes on after it.
- [ ] A PC that has been in use for long: Smart updates run as before, and `HKLM\SOFTWARE\PatchVice` has no `WindowsSetupSince`.

### 16. PatchVice 1.6.3

- [ ] **Turn on** on a PC without a policy starts in Report only, and the bar has **Switch to On**. A PC where Smart updates already run keeps its mode after the update
- [ ] Each preset sets the values in [Presets](SMART-UPDATES.md#presets), and keeps the mode, the holds and the kinds. After you change one value the row says **Custom**
- [ ] With a policy or a central setting for one of its values, the row **Preset** is read only
- [ ] **Export settings...** and `/exportsettings` write a `.reg` file that gives another PC the same settings, and a `.json` file that the Central page reads
- [ ] Neither file has an address, a key or a name of a PC or person. An existing file is kept without `/force`
- [ ] Central, Remote PC, Fleet and Packages have the chip **Beta**, and a screen reader reads its text

### Reporting what you find

Open an issue on GitHub, or use **Settings > Privacy > Report a problem** in PatchVice. Add the make, the model and system id, the BIOS version, the Windows build and the log of the install, without names you do not want to share.
