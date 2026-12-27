# Smart updates

Smart updates let PatchVice keep a PC current by itself: BIOS, drivers, firmware and the PC maker's software. This page is for administrators who want to know what happens on a PC, when, and why. To turn it on for the first time, follow [Get started](START.md). For many PCs, see [Deploy](DEPLOY.md).

> **Beta.** Smart updates are complete and covered by automatic tests, but not yet proven on enough real systems. Try them on lab PCs first.

**On this page**

- [What Smart updates do](#what-smart-updates-do)
- [How PatchVice decides](#how-patchvice-decides)
- [Rings: how long to wait](#rings-how-long-to-wait)
- [Presets](#presets)
- [The restart window](#the-restart-window)
- [When does PatchVice restart a PC?](#when-does-patchvice-restart-a-pc)
- [What people see](#what-people-see)
- [Stop updates: pause, holds and approve first](#stop-updates-pause-holds-and-approve-first)
- [The check after an update](#the-check-after-an-update)
- [What can ride along with a restart](#what-can-ride-along-with-a-restart)
- [While Windows is being set up](#while-windows-is-being-set-up)
- [Other update tools](#other-update-tools)
- [Where the settings come from](#where-the-settings-come-from)
- [Read the status of a PC](#read-the-status-of-a-pc)
- [What runs on the PC](#what-runs-on-the-pc)

## What Smart updates do

Updates that need no restart install when they do not disturb the person at the PC. Updates that need a restart are collected and installed in one **restart window**. After the restart PatchVice checks the devices, and holds an update that broke one.

Smart updates are off until you turn them on. They have three modes:

| Mode | What happens |
|---|---|
| **Off** | Nothing |
| **Report only** | PatchVice scans, plans and writes the status. It installs nothing and never restarts the PC |
| **On** | PatchVice installs updates and asks for restarts, by the rules on this page |

The button **Turn on** starts in Report only. You look at the plan first, and then choose **On**.

## How PatchVice decides

PatchVice goes through this list for each update that is new for the PC. The first answer that applies is the reason you see under **What waits and why**.

1. **Is it installed and waiting for a restart?** Then it is done after the restart.
2. **Is there a pause?** Then it waits. A pause wins over approvals and over every rule that skips a wait.
3. **Is it on hold?** Then it is not installed.
4. **Does it need an approval?** Then it waits until a person approved it.
5. **Is the kind left out?** Kinds that you left out, a BIOS when BIOS updates are off, and optional updates are not installed.
6. **Did it fail before?** PatchVice tries again after 1 day and then after 2 days. After three failures it waits for a newer version.
7. **Is the wait of the ring over?** See [Rings](#rings-how-long-to-wait).
8. **Is this a good moment?** See below.

**No restart needed.** The update installs at the next run. A driver that can blank the screen or drop a call waits for a quiet moment. These are drivers for display, network, Bluetooth, audio, USB controllers and docks. A quiet moment is when nobody is signed in, the session is locked or idle for 15 minutes (`IdleMinutes`), or the restart window is open.

**Restart needed.** A BIOS, firmware, and anything the vendor marks as needing a restart are downloaded in advance and installed together in the restart window. When Windows already needs a restart for another reason, they install at once and finish with that restart. PatchVice then adds no restart of its own, and this does not count against the limit of one restart a week.

**PatchVice does not disturb.** These rules apply to every install by Smart updates:

- Nothing installs during a call (microphone or camera in use), a presentation or a full-screen app.
- Nothing installs on battery under 50 percent (`MinBatteryPercent`).
- BIOS and firmware never install on battery.
- Nothing larger than 200 MB downloads on a metered connection (`MeteredMaxMB`).
- An update that PatchVice cannot check is never installed. It waits as **Needs a decision**.

## Rings: how long to wait

A ring says how many days a PC waits after the vendor released an update. Put a few PCs in Pilot and Early, so a bad update shows up there before it reaches everyone.

| Ring | Drivers and docks | Firmware | BIOS | Software |
|---|---|---|---|---|
| **Pilot** | 0 | 0 | 0 | 0 |
| **Early** | 3 | 7 | 14 | 3 |
| **Broad** (default) | 7 | 14 | 30 | 7 |

- You can set each number yourself by policy, for example `WaitDriverDays`.
- An update without a release date counts from the day PatchVice first saw it.
- Critical updates can skip the wait (`CriticalSkipsWait`, off by default).

**Security fixes can skip the wait.** Turn on the policy `SecurityFixesSkipWait`. An update then skips the wait when it fixes a problem that the American agency CISA lists as known exploited, or when its score is 9 or more (`SecuritySkipWaitCvss`). The score is the CVSS number, from 0 to 10.

- This is for drivers, firmware, docks and software. A BIOS waits as long as the Early ring, 14 days at most, because a BIOS is the riskiest update.
- Everything else stays the same: holds win, Report only installs nothing, and every restart rule applies.
- The plan says why, for example "Security fix (CVE-2026-1234, known exploited)".
- When the lookup of the advisories fails, the update waits as usual.
- You can set this by policy only.

## Presets

A preset sets the main choices at once. Choose it in the row **Preset**, the first row of **Settings** on the Smart updates page.

| Setting | Careful | Balanced | Fast |
|---|---|---|---|
| Ring | Broad | Broad | Pilot |
| Restart window | Monthly, second Wednesday, 17:00 | Weekly, Wednesday, 17:00 | Daily, 17:00 |
| At the deadline | Only remind | Restart, 48 hours | Restart, 24 hours |
| Critical updates skip the wait | No | No | Yes |
| BIOS updates | Off | On | On |
| Optional updates | No | No | No |

- **Balanced** is what a new PC has.
- All three restart by force only outside active hours, stop installers from restarting the PC, and check the PC after an update.
- A preset never changes the mode, the holds or the kinds of update.
- When your settings match none of the three, the row says **Custom**.
- The row is read only when a policy or the central settings set any value that a preset would change.

## The restart window

The restart window is the time when updates that need a restart are installed.

| You want | Set |
|---|---|
| Every Wednesday from 17:00 (the default) | **Weekly**, **Wednesday**, **17:00** |
| Every day from 18:00 | **Daily**, **18:00** |
| The second Wednesday of the month, the day after Patch Tuesday | **Monthly**, **Wednesday**, second, **17:00** |
| The last Friday of the month from 06:30 | **Monthly**, **Friday**, last, **06:30** |

- A weekly or monthly window is open from its start until midnight. If the PC was off all that time, the first run afterwards still counts as in the window, up to 6 days after the start.
- A daily window is open until 06:00 the next morning, or until the next start when that comes first.
- The window closes when PatchVice has asked for a restart in it.
- There is a fewest number of days between two restarts by PatchVice (`RestartEveryDays`): 1 for daily, 7 for weekly and 28 for monthly.

**An unexpected restart.** Sometimes a driver that should need no restart asks for one outside the window. Its deadline is then the start of the next allowed window plus 48 hours, so no restart is forced before the window. A BIOS or firmware keeps the time of the install plus 48 hours, because BitLocker is suspended only for a short time and must not wait for the next window. The same deadlines apply to updates that share a restart that Windows needed.

## When does PatchVice restart a PC?

This is the whole list. PatchVice restarts a PC in these cases and no others. Windows Update, other software and the person at the PC can still restart it, and PatchVice does not control them.

Every restart that PatchVice makes is shown first, as a notice or a countdown, and with a message from Windows. It is never silent.

### Every case

| # | Case | Who decides | Countdown | What it needs |
|---|---|---|---|---|
| 1 | **A person chose Restart now** in the notice or the tray menu, and confirmed | The person | 60 seconds, with **Cancel the restart** | They are the **only** one signed in. With two users, or one that Windows cannot name, the choice is refused |
| 2 | **A person chose Restart tonight** (22:00, `TonightTime`) | The person | 5 minutes, at that time | They are the only one signed in. It waits in steps of 15 minutes during a call or a presentation. It is dropped when the PC was off or asleep for more than an hour after that time, or when another user signs in first |
| 3 | **Nobody is signed in and it is the restart window** | The schedule | 60 seconds | A restart waits. Mode is On. No restart by PatchVice in the last 12 hours for the same updates |
| 4 | **The deadline passed**, and `RestartEnforcement` is Deadline | The deadline: 48 hours after the install (`RestartDeadlineHours`) | 15 minutes with someone signed in, 60 seconds with nobody signed in | All the safeguards below. Mode is On |
| 5 | **A vendor package restarts the PC by itself**: Lenovo reboot type 1 or 4, or a `.cmd` or `.bat` file that runs `shutdown /r` or HP `-r` | The package | The package's own | Nobody is signed in and it is the restart window, checked again right before it runs. For a script file, also when the only signed-in user chose **Restart now** |
| 6 | **A person pressed Restart now in the PatchVice window**, on Home, Updates or Smart updates, and confirmed | The person | 30 seconds, with **Stop the restart** | A restart is waiting, or an install ended with one. This button does not look for other signed-in users, so check first |

Cases 1 to 4 need a restart that waits. It waits because PatchVice installed something, or because [BIOS settings](#what-can-ride-along-with-a-restart) of your policy wait to be written. A PC with nothing waiting is not restarted.

**With Only remind** (`RestartEnforcement` = Remind) case 4 never happens. The person gets a notice every hour and the status says Overdue. Cases 1, 2 and 3 still work.

**With Report only or Off** Smart updates install nothing and restart nothing.

**While a [pause](#stop-updates-pause-holds-and-approve-first) is on** cases 2, 3 and 4 do not happen, and a countdown of PatchVice is stopped. A person can still restart.

**Manual installs.** PatchVice does not restart the PC after an install on the **Updates** page. Some vendor packages restart it themselves. The window names them before you press **Install**, and they run last.

### Safeguards before the deadline

- **The mode is safe when it is wrong.** A `SmartMode` that is set but cannot be read, for example `Onn`, counts as Report only and not as On.
- **Only a waiting restart counts.** There is a restart to do only when PatchVice installed something that needs one, or when BIOS settings wait and the policy `BiosSettingsEnforce` is on.
- **At least 12 hours apart.** PatchVice asks for an automatic restart (cases 3 and 4) at most once in 12 hours for the same updates. So a PC whose start time cannot be read is not restarted in a loop.
- **One window a week** by default, see [The restart window](#the-restart-window).
- **A call or a presentation holds a restart** in cases 2 and 4, and nothing installs then. With nobody signed in there is no call.
- **No extra restart.** When Windows already needs a restart, PatchVice uses that one.
- **A pause is checked again.** Before PatchVice restarts a PC by itself, it reads the hold list again when its last look is old.

### Safeguards after the deadline

With someone signed in, a forced restart (case 4) starts only when **all** of these are true. The Smart updates page, the notice and the status say which one holds it.

1. **It is outside active hours.** The hours come from Group Policy, then the MDM policy (for example from Intune), then the person's own Windows Update setting, else 8:00 to 17:00. `ForceOutsideActiveHoursOnly` = 0 turns this off. When the deadline passed more than 72 hours ago (`ForceAnyTimeAfterHours`), active hours no longer hold the restart.
2. **The person was told.** They saw at least 2 restart notices (`MinNoticesBeforeForce`), the first at least 24 hours ago (`MinNoticeHoursBeforeForce`).
   - A notice counts when it was on screen for 5 seconds, with the session unlocked and the PC used in the last 5 minutes.
   - Each new waiting restart starts again at 0.
   - Every signed-in user must have been told. When the notices do not run for one of them, the restart waits.
3. **Nobody is working.** There was no typing or mouse use in the last 2 minutes (`ActiveInputMinutes`). A locked session does not count as working. When PatchVice cannot tell, it counts as working, so **not knowing holds the restart**.
4. **There is no call or presentation.** This holds the restart for up to 72 hours after the deadline (`DeadlineGraceHours`). 72 is the most you can set. A call is cut off only when it goes on past that time.
5. **It is not postponed.** The countdown has **Postpone 1 hour**, once for each waiting restart. A damaged file never gives a second postpone.
6. **The countdown can be shown.** PatchVice writes the countdown to the status file and reads it back. When the file is older than 10 minutes or does not show the countdown, the restart waits for the next run.

Then the 15 minute countdown starts, with **Restart now**, **Postpone 1 hour** and the tray menu. A countdown with less than 5 minutes left cannot be closed.

**With nobody signed in** there is nobody to surprise, so the restart takes 60 seconds. These all count as **signed in**: a locked PC, a user who switched away, a disconnected remote session, and a user whose account Windows cannot name. An error while asking Windows counts as signed in too.

**With several users signed in,** nobody can choose **Restart now** or **Restart tonight** in the notice or the tray. They say: "Another user is signed in on this PC, so PatchVice can't restart it now. It restarts at the deadline, outside active hours." A user that Windows cannot name counts as another user. **Remind me later** works for everyone and never goes past the deadline.

**How long a choice counts.** Restart now counts for 15 minutes and Restart tonight for 24 hours. A Restart tonight that was missed by more than 60 minutes is dropped, and the person is asked again. So the PC is not restarted the next morning. A choice that another user made in someone's name is removed.

**When you change the settings during a countdown.** When the mode changes to Off or Report only, or the rule to Remind, the next run stops the countdown and logs it. The next run is within 2 hours. A restart that the person asked for is left alone.

### Vendor installers that restart the PC

PatchVice keeps installers from restarting the PC by themselves (`BlockVendorRestarts`, on by default).

- **The restart switches are taken out.** This is the real protection.
  - HP: `-r` and `/r`, also inside a group of letters of HpFirmwareUpdRec and HPBIOSUPDREC (`-sr`, `-rb` and `-sbr` lose only the `r`).
  - Dell: `/r`, also in `/s/r`, and `/reboot`, `-reboot`, `--reboot`, `/forcereboot` and `/forcerestart`.
  - `msiexec` gets `/norestart` and `REBOOT=ReallySuppress`. Inno Setup gets `/NORESTART`.
- **Script files are read before they run.** A `.cmd` or `.bat` with `shutdown` and `/r` or `/g`, or with a restart switch for the HP programs, is refused: "This package's script may restart the PC; install it in the restart window." It runs as in case 5.
- **Packages that restart by themselves** (Lenovo reboot type 1 and 4) run only when nobody is signed in. `BlockVendorRestarts` = 0 does not change this. It turns off the other three points.
- **A watch is the extra layer.** While an installer runs, and for 10 seconds after, PatchVice stops a restart that nobody asked for. It writes it to History and counts it in the status. A restart that PatchVice or a person asked for is left alone.

## What people see

![The notice that asks for a restart: Restart now, Restart tonight and Remind me later](images/patchvice-notice.png)

- **A tray icon.** Rest the mouse on it to read one line: what waits and the next window, a pause with its end, what Report only found, or when the PC must restart. The line is renewed once a minute.
- **A notice** when a restart is needed, with **Restart now**, **Restart tonight** and **Remind me later** (1 hour, 4 hours or tomorrow).
- **A countdown** of 15 minutes when the deadline has passed and nothing holds the restart.
- **Nothing** during a call, a presentation or a full-screen app.

The tray menu has the same choices, and **Open PatchVice**, a status line, **Cancel the restart** during a countdown, and **Exit for this session**. It works with the keyboard alone: press Windows+B, then the menu key or Shift+F10. A choice that does not apply is hidden.

## Stop updates: pause, holds and approve first

| You want to | Use |
|---|---|
| Stop everything on all PCs or some rings, now | A **pause** |
| Stop one update on all PCs | A **hold** by policy, or a **fleet hold** |
| Install an update only after a person said yes | **Approve first** |

None of them blocks an install by hand on the Updates page or from the command line.

### Pause

An administrator pauses all rings or some on the **Central** page, with a reason and an end if they want. It reaches only PCs with the policy `HoldFeed` and PatchVice 1.6 or later. A PC stops from its next run, and an installer that already runs is not interrupted.

While paused, nothing installs and PatchVice does not restart the PC. The PC still scans, plans and reports. A driver that failed its check can still be rolled back. After the pause, a restart deadline that passed starts again with its full time. The rest is in [Pause all updates](CENTRAL.md#pause-all-updates).

### Holds

An update on hold is not installed by Smart updates. There are three kinds:

- **By policy.** `Hold` lists vendor ids or words in titles, one on each line.
- **On this PC.** The [check after an update](#the-check-after-an-update) makes these.
- **Fleet holds.** An update that fails on the Pilot and Early PCs is held for everyone.

**Fleet holds** count, for each update, the PCs that installed it and the PCs where it failed. An update is held when it failed on at least 2 PCs (`AutoHoldMinFailures`) and on at least 10 percent of the PCs that tried it (`AutoHoldFailRatePercent`). Only Pilot and Early PCs count. PCs of the Broad ring are shown but do not count. PCs without a ring, with PatchVice older than 1.4, or without a report for 14 days count for nothing.

The PCs read the holds from the file or address in the policy `HoldFeed`, once in each run. You make the file on [Fleet > Holds](GUIDE.md#holds), on [Central > Holds](CENTRAL.md#holds) or with `/fleetholds`. The plan says, for example, "Held by fleet: failed on 3 of 12 Pilot PCs. It is not installed."

- The list can add holds and a pause. It never makes an update install sooner.
- When a PC cannot read the list, it keeps the holds of its last copy until it can read the list again, however old the copy is. The status says that the list could not be read. `HoldFeedMaxAgeDays` (14) changes only what the log says.
- A hold that was made from failures ends 14 days after the list was saved. Save the list again to keep it.

### Approve first

With `RequireApproval` an update installs on the Early and Broad PCs only after a person approved it. Holds still win, and an approval never makes an update install that would not install anyway. When the list cannot be read, the last copy counts for 14 days. After that, nothing that needs approval installs. The rules and the daily work are in [Approve first](CENTRAL.md#approve-first).

## The check after an update

Before updates that need a restart are installed, PatchVice saves the list of devices that have a problem, and the driver versions. After the restart it compares them. The same check runs after drivers that need no restart. The policy `HealthCheck` = 0 turns it off.

A device with a **new** problem that an update touched is reported, and the update is **held on this PC**. To release it, fix the cause, then press **Release holds on this PC** under **Health check** on the Smart updates page. Or run `PatchVice.exe /smartreset holds` as administrator. Both leave a hold from policy as it is.

- A device that had a problem before the install is never blamed on the update.
- When the devices could not be read before the install, nothing is compared, and the log says so.
- These codes of Device Manager are not counted as problems: 14 (waits for a restart), 21 (being removed), 22 (disabled by a person), 45 (not connected) and 47 (prepared for removal).
- The status counts findings of the last 7 days whose update is still held.

**Roll back by itself.** With the policy `AutoRollback` (off by default) PatchVice also puts the earlier driver back on that device. It holds the update, writes **Rolled back** in the history, and asks for a restart like any other when one is needed. Without a note of the earlier driver, or when the rollback fails, only the hold stays. You can also [roll back by hand](GUIDE.md#roll-back-a-driver).

## What can ride along with a restart

These two are off by default.

**BIOS settings.** With the policy `BiosSettingsEnforce`, PatchVice writes the BIOS settings of your policy right before a restart that it makes itself, or at the end of provisioning. It does not use a restart that Windows needed. BitLocker is suspended for that restart.

When **only** BIOS settings wait, they ask for a restart in the next restart window, with the usual notices and deadline. They never ask for one outside the window. When the same settings did not take after two such restarts, they ask for no more, and are written at the next restart that PatchVice makes for an update.

A write that fails is logged and never stops the restart. Without the policy, differences are only reported. See [BIOS settings](GUIDE.md#bios-settings).

**Secure Boot certificates.** With the policy `SecureBootCertUpdate`, PatchVice starts the Windows update of the 2023 Secure Boot certificates right before a restart it makes, with BitLocker suspended for it.

- It does this only on a PC with the status Not started, and never in Report only.
- It leaves a PC alone when Intune or a group policy sets the update of the certificates (`AvailableUpdates`, `AvailableUpdatesPolicy`), or when `HighConfidenceOptOut` is set.
- A BIOS that a PC needs for the certificates counts as a security fix for `SecurityFixesSkipWait`, and waits at most as long as the Early ring.

See [Secure Boot certificates](GUIDE.md#secure-boot-certificates) for the states.

## While Windows is being set up

Smart updates install nothing and restart nothing while Windows is being set up, and for 10 minutes after. **Check now** waits too. This covers:

- the first setup of Windows, also on a PC that lies in stock after pre-provisioning
- the Enrollment Status Page of Autopilot, in its device phase and its account phase
- a Configuration Manager task sequence

Windows can keep "not done" in the registry after a setup page that failed. Such a trace holds Smart updates for 8 hours at most. `Service.log` says why they wait and when they start. To install updates during the setup, use [provisioning](DEPLOY.md#update-a-pc-while-windows-is-set-up).

## Other update tools

Use **one** source for each kind of update. PatchVice reads the same vendor catalogs as Dell Command Update, HP Image Assistant, and Lenovo Vantage and System Update. Windows Update has a different set of drivers. Two tools replace each other's drivers and ask for restarts at different times.

PatchVice looks for other tools once in each run and says what to change. It only reads.

| Tool | Found when | What to change |
|---|---|---|
| Drivers from Windows Update | Drivers are not left out by policy (`ExcludeWUDriversInQualityUpdate`), Windows Update is on, and the PC does not use only a WSUS server | Turn on **Do not include drivers with Windows Updates** in Group Policy or the Intune settings catalog. Assign no driver update profile to these PCs |
| Dell Command \| Update | It is installed with a schedule or automatic installs | Set it to manual updates: `dcu-cli /configure -scheduleManual` |
| HP Support Assistant | It is installed on an HP PC | Turn off automatic updates in its settings, or remove it |
| HP Image Assistant | It has a scheduled task | Remove the task, and the script or package that makes it |
| Lenovo Commercial Vantage | Automatic updates are on in its policy, or it is on a Lenovo PC without a policy that turns them off | Turn off automatic updates in its policy (`HKLM\SOFTWARE\Policies\Lenovo\Commercial Vantage`) or its settings |
| Lenovo System Update | It has scheduled tasks | Remove its tasks, or uninstall it |
| Lenovo Thin Installer | It has a scheduled task | Remove the task |

You see the result on the Smart updates page under **Other update tools on this PC**, on Home, in the status and in Fleet. It goes away at the next run after you changed the tool. `WarnUpdateSourceConflicts` = 0 turns the check off, and only 0 does.

**PatchVice itself counts too.** Do not use Smart updates together with [remediation scripts](DEPLOY.md#update-with-remediation-scripts) that run `/install`, or with driver approvals for the same PCs.

You can keep the vendor tools for support use. [Compare and switch](GUIDE.md#compare) helps you move one PC over.

### Scripts for other update tools

**Packages > Remediation scripts > Other update tools** saves two scripts for an Intune remediation. PatchVice does not have to be installed. Run them as the system account, in 64-bit PowerShell.

> **Beta.** These scripts have not yet been run on Windows. Try them on a lab PC of each make first.

`Detect-PatchViceOtherUpdateTools.ps1` changes nothing. It makes the checks of the table above and writes one line. It exits with 1 when it finds a tool or when Windows Update installs drivers, and with 0 when it finds neither or cannot check. A tool whose update tasks are all disabled does not count.

`Remediate-PatchViceOtherUpdateTools.ps1` disables the scheduled update tasks of the tools you choose. It has one switch for each tool at the top. All are `$false`, so it changes nothing until you set one to `$true`.

| Switch | Tool |
|---|---|
| `$TurnOffDellCommandUpdate` | Dell Command \| Update |
| `$TurnOffHpSupportAssistant` | HP Support Assistant |
| `$TurnOffHpImageAssistant` | HP Image Assistant |
| `$TurnOffLenovoVantage` | Lenovo Vantage |
| `$TurnOffLenovoSystemUpdate` | Lenovo System Update |
| `$TurnOffLenovoThinInstaller` | Lenovo Thin Installer |

- It uninstalls nothing and sets no policy. It exits with 1 when a task could not be disabled, else 0.
- To undo it, enable the tasks that its output names, with `Enable-ScheduledTask`.
- When it finds no update task for a tool, it says so. Turn off automatic updates in the tool itself.
- Dell Command \| Update is judged by its own setting, so the first script can still report it. Set it to manual updates.
- Neither script sets anything for drivers from Windows Update. The PC is reported until you change the policy.

## Where the settings come from

Settings can come from three places. Use one of them for each PC.

| Place | Good for | Where it is |
|---|---|---|
| **Policy** | PCs that you manage with Group Policy or Intune | `HKLM\SOFTWARE\Policies\PatchVice\Smart` |
| **Central settings** | A few common settings for groups of PCs, without policy | The [central store](CENTRAL.md#central-settings) |
| **This PC** | One PC, or a test | The Smart updates page. Kept in `HKLM\SOFTWARE\PatchVice\SmartSettings` |

**A policy wins.** When any policy of the category **Smart updates** is set, even one set to Disabled, PatchVice uses only policies and defaults. The page is then read only and says "Set by policy: ..." with the names. The policies of the other categories do not count, for example those that point to a list or a store.

**Central settings come second.** They go on top of the settings of the PC. When a PC cannot read them and has no copy that is young enough, it only reports: nothing installs and nothing restarts.

**Export settings.** On the Smart updates page, under **Actions**, **Export settings...** saves the settings of this PC to a file. From the command line, use `/exportsettings`.

| File | Use it for |
|---|---|
| Registry file (`.reg`) | The policy values, for Group Policy preferences, an Intune script or another PC |
| Central settings file (`.json`) | The file `config\PatchVice-settings.json` of the central store, with the settings as **All PCs** |

The file never holds addresses of lists or stores (`HoldFeed`, `ApprovalFeed`, `SettingsFeed`, `StatusDrop`), keys, or names of PCs or people. Holds that were made on this PC are in the file.

- The mode is in the file. When this PC is in Report only, the other PCs start in Report only too.
- After you import the registry file on a PC, its Smart updates page is read only, because the values are policies.
- The central settings file cannot hold every setting, for example wait days of your own. PatchVice names what it left out. The registry file has all of them.

## Read the status of a PC

| Where | What you see |
|---|---|
| The **Smart updates** page on the PC | What waits and why. **Open the reports folder** and **Export the plan** save it |
| The page **Remote PC** | The same for another PC on your network, see [Remote PC](GUIDE.md#remote-pc) |
| **Central > Devices** | All PCs that write a report to your central store, see [Central](CENTRAL.md#devices) |
| **Fleet > Smart updates** | All PCs, from an Intune remediation or the central store, see [Fleet](GUIDE.md#smart-updates-in-fleet) |
| `PatchVice.exe /smartstatus` | The last status, as text |
| Registry and files on the PC | For your own reports and hardware inventory, see [Status values](REFERENCE.md#status-values) |

The reports hold no user name, serial number or IP address, except where your computer names contain them.

## What runs on the PC

**With the MSI, PatchVice Service does the work.** It is the Windows service `PatchViceSvc.exe`. It runs as the local system, starts a little after Windows, and starts again by itself after a failure. There are no scheduled tasks, except a one-time task when someone chose **Restart tonight**. It starts a run of Smart updates:

- at a random time between 10:00 and 15:00 each day
- 5 minutes after the PC starts, and 2 minutes after it wakes
- every 2 hours

**The tray icon** runs for each signed-in user. The service starts it at sign-in and when the session is unlocked. On Windows Server and on PCs with many users at once, it starts the icon only at sign-in.

- **LockTray** takes **Exit for this session** out of the menu and shows "Managed by your organization". It is on by default when Smart updates are set by policy. The service starts a locked icon again within a minute, at most 3 times an hour.
- An icon that is not locked stays closed after Exit, until the next sign-in or unlock.
- **ServiceTray** = 0 stops the service from starting the icon.

**Without the service, scheduled tasks do the work.** Run `PatchVice.exe /register` as administrator. It needs `PatchVice.exe` to be under Program Files. It makes two tasks:

- `\PatchVice\Smart updates` runs as SYSTEM each day at a random time between 10:00 and 15:00, 5 minutes after the PC starts, and every 2 hours.
- `\PatchVice\Smart updates notices` starts the tray icon at sign-in.

On a PC with the service, `/register` makes no tasks and removes old ones.

The rules on this page are the same with the service and with the tasks. An update of PatchVice can replace the files while they run, see [Update PatchVice](DEPLOY.md#update-patchvice).
