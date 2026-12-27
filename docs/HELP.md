# Help

What to do when something goes wrong or looks strange. Find what you see in the list. For the central store there is a [list of its own](CENTRAL.md#troubleshooting).

**What do you see?**

- One PC: [SmartScreen warns](#smartscreen-warns-when-i-start-patchvice), [the catalog cannot be reached](#the-catalog-cannot-be-reached), [the catalog was refused](#the-catalog-was-refused), [HP has no catalog for this Windows](#hp-has-no-catalog-for-this-windows), [I cannot tick an update](#i-cannot-tick-an-update), [an update is missing](#an-update-is-missing), [Restart this PC first](#restart-this-pc-first), [an update failed or was skipped](#an-update-failed-or-was-skipped)
- Smart updates: [an update waits](#an-update-waits), [the PC does not restart](#the-pc-does-not-restart), [an update is on hold](#an-update-is-on-hold), [the page is read only](#the-smart-updates-page-is-read-only), [this PC only reports](#this-pc-only-reports), [there is no tray icon](#there-is-no-tray-icon), [another update tool was found](#another-update-tool-was-found)
- Administrators: [the sign-in fails](#the-sign-in-to-intune-fails), [Fleet is missing](#the-fleet-page-is-missing)
- [Limits](#limits) and [report a problem](#report-a-problem)

## SmartScreen warns when I start PatchVice

The files are not code signed, so Windows does not know the publisher. Compare the file with `SHA256SUMS.txt` from the release first, see [Checking a download](../SECURITY.md#checking-a-download). When the hash matches, choose **More info** and **Run anyway**. A PC with AppLocker or App Control for Business (WDAC) needs the file signed with your own certificate.

## The catalog cannot be reached

The catalog is the PC maker's list of updates. Home or the scan says that it could not be read.

- **Test the address.** Open `https://downloads.dell.com`, `https://hpia.hpcloud.hp.com` or `https://download.lenovo.com` in a browser on the PC. If it does not open, a firewall or proxy blocks it. Allow the [hosts](REFERENCE.md#hosts).
- **A proxy that asks for a sign-in** can block PatchVice. Allow the hosts without a sign-in, or type the proxy in **Settings > Updates for this PC > Proxy address**.
- **A proxy that inspects traffic** replaces certificates. The PC has to trust the certificate of the proxy.
- **A scan as SYSTEM,** for example from Intune, uses the proxy of the PC and not of the user.
- **No internet.** PatchVice uses its saved catalog while it is newer than the hours in Settings, and says so on Home. **Refresh catalog** needs the connection.

## The catalog was refused

Dell and HP sign their catalogs. PatchVice refuses one whose signature is not the maker's. Press **Refresh catalog** to download it again. The usual causes are:

- a proxy or security product changed the file
- a mirror serves a changed file
- the clock of the PC is far off
- the PC cannot reach the lists of withdrawn certificates

You cannot turn the check off. If it fails without a proxy in the way, [report it](#report-a-problem) with the address in the message.

## HP has no catalog for this Windows

HP does not always have a catalog for the newest Windows on a model. PatchVice then uses the one for an earlier Windows version, and Home says so: "HP has no catalog for Windows 11 24H2 on this model yet, so the one for Windows 11 23H2 was used." The result is a good guide, but a driver that exists only for the newer Windows is not in it. Scan again later.

## I cannot tick an update

The row says **Can't check** and the box is grey. PatchVice cannot tell what is installed, so it does not install the update for you. Read the reason in the row. If you need the update, choose **Open the vendor's page** in the details and install it by hand. Why this happens is in [How PatchVice decides what is new](GUIDE.md#how-patchvice-decides-what-is-new).

## An update is missing

Tick **Show up to date and not for this PC** on the Updates page. Each row there has a reason. An update that is not there at all is one of these:

- The PC maker does not list it for the model.
- Its kind is turned off, in **Settings > Updates for this PC** or by policy (`AllowedKinds`, `DisableBiosUpdates`).
- It is optional, and optional updates are turned off in Settings.

## Restart this PC first

A restart already waits, for example after Windows Update, a driver or an earlier update. A BIOS or firmware on top of it can fail, so PatchVice does not start one. Press **Restart now** on Home and try again. Drivers, software and docks install anyway and finish with the same restart. Home says what asks for the restart.

## An update failed or was skipped

Open **History**, read the note, and press **Open the log**. The log has the command and the exit code. What the code means is in [Exit codes of the vendors](REFERENCE.md#exit-codes-of-the-vendors). Common causes:

- The update needs another one that did not install.
- The PC was on battery.
- The package is not for this PC.
- The installer took longer than its time limit and was stopped.
- **Dell exit code 7:** the BIOS has a password, and none or a wrong one was given. Try again with the right one.

## An update waits

The Smart updates page gives a reason for each update under **What waits and why**.

| Reason | What it means | What you can do |
|---|---|---|
| **On hold** | An administrator holds it, or this PC does after a problem | See [An update is on hold](#an-update-is-on-hold) |
| **Paused** | An administrator [paused all updates](CENTRAL.md#pause-all-updates). PatchVice does not restart the PC either | Ask your administrator |
| **Waits for approval** | [Approve first](CENTRAL.md#approve-first) is on, and nobody approved it yet or the list cannot be read | Approve it on **Central > Approvals** |
| **Not part of Smart updates** | This kind is left out, or BIOS updates are off | Change `Kinds` or **BIOS updates** |
| **Optional** | Optional updates are left out | Turn on **Include optional updates** |
| **Waiting period** | The wait of the [ring](SMART-UPDATES.md#rings-how-long-to-wait) is not over | Nothing. The row has the date |
| **Restart window** | It needs a restart | Nothing. The row has the date |
| **Restart pending** | A restart is already needed, or it is installed and waits for that restart | Restart the PC |
| **Waits for a quiet moment** | It can blank the screen or drop a call | Lock or leave the PC, or wait for the restart window |
| **You are busy** | There is a call, a presentation or a full-screen app | Nothing |
| **Needs AC power** | It is a BIOS or firmware, or the battery is low | Plug in the PC |
| **Metered connection** | The download is larger than `MeteredMaxMB` | Use another network |
| **Needs a decision** | PatchVice cannot check it | Look at it on the Updates page. You may have to install it by hand |
| **Failed, tries again** | The install failed | PatchVice tries again after 1 day and then after 2 days. After three failures it waits for a newer version |

Nothing waits and nothing installs? Look at the mode at the top of the page. In **Report only** nothing installs.

## The PC does not restart

After the deadline, the Smart updates page, the notice and `PatchVice.exe /smartstatus` say what holds the restart.

| Text | What it means | What you can do |
|---|---|---|
| The deadline has passed. PatchVice restarts the PC outside your active hours (8:00-17:00). | PatchVice follows the active hours | Nothing. The latest is 72 hours after the deadline. To restart in active hours, set `ForceOutsideActiveHoursOnly` to 0 |
| PatchVice could not tell the signed-in user about the restart (the notice program is not running for them). It waits. | The tray icon does not run for that user, so nobody was told | See [There is no tray icon](#there-is-no-tray-icon) |
| The signed-in user has not been told enough yet (1 of 2 notices seen). PatchVice waits. | A notice counts when it was on screen for 5 seconds, with the PC unlocked and used in the last 5 minutes | Nothing, or lower `MinNoticesBeforeForce` |
| The first notice was shown less than 24 hours ago. PatchVice waits. | `MinNoticeHoursBeforeForce` | Nothing, or lower it |
| You are working. PatchVice restarts the PC at the next quiet moment. | Typing or mouse use in the last 2 minutes | Nothing |
| PatchVice cannot tell whether you are working. It restarts the PC at the next quiet moment. | The tray icon does not answer | See [There is no tray icon](#there-is-no-tray-icon) |
| You postponed the restart until 14:05. | Someone pressed **Postpone 1 hour**. It works once for each waiting restart | Nothing |
| The status that the notice program reads could not be updated, so the user cannot see the countdown. PatchVice tries again next run. | `status.json` could not be written or read | Check the permissions of `%ProgramData%\PatchVice\Smart`, then press **Run now** |
| The restart waits: a call or presentation is going on. | The microphone or camera is in use, someone presents, or an app is full screen | Nothing. It waits up to 72 hours after the deadline |
| Windows was already asked to restart at 09:12. PatchVice does not ask again so soon. | At most one automatic restart in 12 hours | Nothing |

Other reasons:

- The mode is **Report only** or Off, or updates are paused.
- **At the deadline** is **Only remind**. The person gets a notice every hour, and the status says Overdue.
- Another user is signed in, so **Restart now** and **Restart tonight** are refused.
- Someone stopped the countdown in the tray menu.
- **Restart tonight** was missed by more than an hour, because the PC was off or asleep. The person is asked again.
- `SmartMode` has a typing mistake. It then counts as Report only.

Every case and safeguard is in [When does PatchVice restart a PC?](SMART-UPDATES.md#when-does-patchvice-restart-a-pc)

## An update is on hold

Read the line under the update. It says who holds it.

- **Held by your administrator:** the policy `Hold`, or the central settings.
- **Held by fleet:** it failed on Pilot and Early PCs. An administrator can release it, see [Holds](SMART-UPDATES.md#holds).
- **Held on this PC:** the check after the update found a device with a problem, or the driver was rolled back. Fix the cause. Then press **Release holds on this PC** under **Health check**, or run `PatchVice.exe /smartreset holds` as administrator.

## The Smart updates page is read only

A policy sets the settings, or you did not start PatchVice as administrator. The bar at the top says which. Smart updates policies are under `HKLM\SOFTWARE\Policies\PatchVice\Smart`. If you expect no policy, look there for values that were left behind. A single row that says **Set centrally** comes from the [central settings](CENTRAL.md#central-settings).

## This PC only reports

- **You turned Smart updates on.** That starts in Report only. Look at **What waits and why** and press **Switch to On**.
- **A policy or the central settings** set Report only, or have a mode that PatchVice cannot read.
- **"The central settings could not be read".** The PC has the policy `SettingsFeed`, cannot read the file, and has no copy that is young enough. See [Troubleshooting](CENTRAL.md#troubleshooting) of the central store.

## There is no tray icon

The icon and the notices need Smart updates to be on.

1. Sign out and in again. The icon starts at sign-in.
2. Run `PatchVice.exe /smartstatus`.
3. **With the MSI:** check that **PatchVice Service** runs in Services, and that the policy `ServiceTray` is not 0. The log is `C:\ProgramData\PatchVice\Logs\Service.log`.
4. **Without the service:** run `PatchVice.exe /register` as administrator to make the tasks again.

## Another update tool was found

Two tools that install the same drivers fight each other. [Other update tools](SMART-UPDATES.md#other-update-tools) says what to change for each one. The message goes away at the next run.

## The sign-in to Intune fails

- **403 or "not allowed".** Your account needs an Intune role that can read devices, manage driver update profiles or create apps. The [permission](REFERENCE.md#microsoft-graph-permissions) has to be granted too. An administrator may have to consent for the app Microsoft Graph Command Line Tools, or for your own app.
- **Conditional Access blocked the sign-in.** Use a device that meets the rule.
- **The browser does not open.** Choose the device code method in **Settings > Sign in to Intune**.

## The Fleet page is missing

The policy `DisableGraphSignIn` is on.

## Limits

- PatchVice finds only what the PC maker lists for the model, and a catalog is only as current as the maker keeps it.
- It works on Dell, HP and Lenovo PCs. On another make it says that there is no catalog.
- It updates the PC maker's own software, not browsers or other apps. See the [roadmap](../ROADMAP.md).
- Fleet compares BIOS versions only. A version is as fresh as the last sync of the device.
- Driver approvals use a beta part of Microsoft Graph, which Microsoft can change.
- The central store in Azure works in the public Azure cloud only, see [the limits of the central store](CENTRAL.md#limits).
- Several parts are **Beta**: not yet proven on enough real systems. The list is in the [README](../README.md#how-mature-is-it).
- The files are not code signed.

## Report a problem

1. Choose **Help > Report a problem** in PatchVice. It fills in an issue on GitHub with the version, Windows and the last errors. Names of computers, users and tenants are replaced.
2. Read it, add what you did and what you saw, and send it. PatchVice sends nothing by itself.
3. Attach the log of the install if you have one. Take out names that you do not want to share. [LogVice](https://github.com/Baldissera88/LogVice) makes logs easier to read.

**A security problem** goes another way: see [Reporting a vulnerability](../SECURITY.md#reporting-a-vulnerability).
