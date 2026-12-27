# Central: manage all PCs from one place

This page is for administrators. It takes you from nothing to a working central store, and then through the daily work on the **Central** page. You need it when you want to see all PCs, pause updates, approve them first, or set Smart updates without Group Policy or Intune. Everything here is off until you set it up.

> **Beta.** Everything on this page is complete and covered by automatic tests, but has not yet been run on real systems. Try it on lab PCs and in a test tenant first. What is missing is in [Limits](#limits).

**On this page**

- Understand it: [What it is](#what-it-is), [the three roles](#the-three-roles)
- Set it up: [with the guide](#set-up-with-the-guide), [in Azure](#set-up-in-azure), [on a file share](#set-up-on-a-file-share), [the policy values](#set-the-policy-values), [the first sign-in](#first-sign-in)
- Daily work: [the tabs](#the-tabs), [pause all updates](#pause-all-updates), [approve first](#approve-first), [central settings](#central-settings), [policy or central settings?](#which-one-should-i-use-policy-or-central-settings)
- Look and tell: [rollout](#rollout), [customer report](#customer-report), [the status report of a PC](#the-status-report), [alerts](#alerts)
- [The keys of the PCs](#the-keys-of-the-pcs), [troubleshooting](#troubleshooting) and [limits](#limits)

## What it is

A central store is one place that you own, where:

- every PC writes a short report of what waits and why,
- you keep the approval list, the holds and the settings, and the PCs read them.

The **Central** page (in the group Administrators) reads the store and writes your decisions to it. PatchVice has no server of its own. The store is one of two things:

| Store | Use it when | The PCs | The administrators |
|---|---|---|---|
| **A file share** | The PCs are joined to Active Directory and can reach a file server on your network | Use their computer account | Use their Windows account |
| **An Azure storage account** | The PCs are managed with Intune, work from anywhere, or are joined to Entra only | Use a key in the address, a shared access signature (SAS) | Sign in with Microsoft Entra ID |

On a share each PC uses its computer account. So a share is for domain joined and hybrid joined PCs. PCs that are joined to Entra only use the Azure store.

A store holds three folders (on a share) or three containers (in Azure):

| Part | Share folder | Azure container | Holds |
|---|---|---|---|
| Reports | `status` | `pv-status` | One report for each PC |
| Decisions | `control` | `pv-control` | `PatchVice-approvals.json` and `PatchVice-holds.json` (holds and a pause) |
| Settings | `config` | `pv-config` | `PatchVice-settings.json` and `PatchVice-central.json` (the description of the store) |

## The three roles

| Role (group) | Reports of the PCs | Approvals, holds and the pause | Settings |
|---|---|---|---|
| **PatchVice Admins** | Read and remove | Read and change | Read and change |
| **PatchVice Operators** | Read | Read and change | Read |
| **PatchVice Readers** | Read | Read | Read |
| The PCs | Write their own report | Read | Read |

**The store enforces the roles**, not PatchVice. In Azure the three groups are Entra groups with rights on the containers. On a share they are Active Directory groups with rights on the folders. The Central page only offers what your role allows, and the store refuses the rest, whatever program asks.

Put only the people who need it in **PatchVice Admins**: an admin can change how all PCs restart.

## Set up with the guide

Open **Central**. While no store is chosen, the page has **Set up a central store...**. It takes you through six steps in one window:

1. **Where the store is.** Azure storage when your PCs are managed in the cloud or often work away from the office, a file share when they can always reach a file server in your network.
2. **Details.** The names for the things the script makes. What you leave empty, the script asks for.
3. **Save and run the script.** **Save the script...**, then read it. The step shows the two commands with **Copy**: first with `-WhatIf`, then without. **PatchVice never runs the script.**
4. **Connect and check.** The address of the store, and for Azure the client ID and tenant ID (**Read them from the file...**) and **Sign in**. **Check** says for each part whether it is OK: the address, the sign-in, the store, the reports, the approvals and holds, the settings and your role, with what to do when one failed.
5. **Policy values for the PCs.** What to set by Group Policy or Intune. For Azure the real addresses hold keys, so they are not shown: **Copy from the values file...** puts the file the script wrote on the clipboard.
6. **The first PC.** **Look for reports** until one arrives, then **Use this store**.

You can close the window at any step and go on later. What you typed is kept for your Windows account. Keys are never kept.

![The guide that sets up a central store, step 1 of 6](images/patchvice-central-guide.png)

The next two sections say what the script needs and makes, and what to do by hand.

## Set up in Azure

You need:

- an Azure subscription, with **Owner**, or **Contributor** and **User Access Administrator**, on it or on the resource group,
- the right to create Entra groups and app registrations,
- PowerShell with the modules `Az.Accounts`, `Az.Storage`, `Az.Resources` and `Microsoft.Graph.Applications`.

Steps:

1. **Make the script.** Open **Central**, the tab **Setup**, and in **Setup script** choose **Azure storage**. Fill in the fields and press **Save the script...**. A value you leave empty becomes a question that the script asks.
   - The name of the storage account has 3 to 24 small letters and digits.
   - **Keys of the PCs end** is a date.
   - The tenant ID and subscription ID are optional.
   - From the command line: `PatchVice.exe /central /setup azure /out Set-PatchViceCentralAzure.ps1`.
2. **Read the script.** PatchVice never runs it. It is yours to check.
3. **Try it first:** `.\Set-PatchViceCentralAzure.ps1 -WhatIf` shows what would change and changes nothing.
4. **Run it.** Each change is asked for separately. `-Confirm:$false` skips the questions, and `-WhatIf` changes nothing.

The script signs in and sets the tenant and subscription for its own PowerShell window only. `-SasEndDate` is written as year-month-day and must be in the future. The script stops when shared key access is turned off on the storage account, because it cannot make the keys of the PCs then. It keeps permissions that an administrator added to the app registration.

What it creates, or keeps when it is already there:

- the three groups,
- the app registration **PatchVice Central**, for the sign-in of the administrators (public client, delegated permissions Azure Storage `user_impersonation` and Graph `User.Read`),
- the resource group and the storage account (https only, TLS 1.2, no public access to blobs),
- the three containers and the role assignments of the table above,
- the access rules behind the keys of the PCs, with your end date,
- an empty approval list, hold list and settings file, and the description of the store,
- the file **`PatchVice-central-values.txt`** next to the script, with the policy values.

**The values file is a secret.** It holds the addresses with the keys of the PCs. Keep it where only administrators can read it, and do not send it by mail or chat.

5. **Add people** to the three groups.
6. An administrator of your tenant may have to **consent** to the app PatchVice Central before the first sign-in.

## Set up on a file share

You need a file server joined to Active Directory, an account that may create groups there, and the PowerShell modules `ActiveDirectory` and `SmbShare`.

1. **Make the script.** **Central**, **Setup**, **File share**: fill in the server name, the folder on the server (for example `D:\PatchViceCentral`) and the share name. Press **Save the script...**, or use `PatchVice.exe /central /setup share /out Set-PatchViceCentralShare.ps1`.
2. **Read it.**
3. Copy it to the file server. **Try it first:** `.\Set-PatchViceCentralShare.ps1 -WhatIf`.
4. **Run it** as an administrator. Each change is asked for separately. `-Confirm:$false` skips the questions, and `-WhatIf` changes nothing.

The script refuses a folder that holds anything other than `status`, `control` and `config`. Use `-UncRoot` to give the address the PCs use, for a clustered or DFS name.

What it creates, or keeps when it is already there:

- the folders `status`, `control` and `config`,
- the three groups in Active Directory,
- the NTFS rights on the folders (inherited rights are removed; SYSTEM and local administrators keep full control) and the share rights (Everyone is removed),
- **Domain Computers** may create files in `status`, and a PC can change only its own report. A PC cannot list the reports of others,
- an empty approval list, hold list and settings file, and the file `PatchVice-central-values.txt` next to the script.

Add people to the three groups. A new membership counts from their next sign-in to Windows.

## Set the policy values

The values file lists what to set. First [add the policy templates](DEPLOY.md#add-the-policy-templates) to Group Policy or Intune. **You need the templates of version 1.5 or later.** Then make a GPO or an Imported Administrative templates profile.

**On the PCs** (category PatchVice, **Central store** and **Approve first**):

| Policy | Value |
|---|---|
| Place for the status report of each PC (`StatusDrop`) | The `status` folder, or the `pv-status` address with its key |
| Approval list (`ApprovalFeed`) | The approval list in `control` |
| Hold feed of the fleet (`HoldFeed`, category **Fleet holds**) | The hold file in `control`. Without it a PC gets no holds and cannot be paused |
| Central settings (`SettingsFeed`) | The settings file in `config` |
| Require approval before updates install (`RequireApproval`) | Only for [approve first](#approve-first). The script does not set it |

Set nothing in the category **Smart updates** on PCs that shall use [central settings](#central-settings).

**On the PCs of the administrators:**

| Policy | Value |
|---|---|
| Central store of the administrator (`CentralStore`) | `\\server.contoso.example\PatchViceCentral`, or `https://contosopatchvice.blob.core.windows.net` |
| Client ID for the sign-in to the central store (`CentralClientId`) | Azure only |
| Tenant for the sign-in to the central store (`CentralTenant`) | Azure only |

Without policy, you can type the store in the box on the Central page and press **Use this store**. For Azure, set `CentralClientId` and `CentralTenant` before the first sign-in: PatchVice can read the description of the store only after you have signed in.

Every user of a PC can read the policy values, and so the keys in them. That is why the keys of the PCs have very small rights, see [The keys of the PCs](#the-keys-of-the-pcs).

## First sign-in

Open **Central**. A share needs no sign-in: your Windows account is used. For Azure, press **Sign in** (**Switch account** later) and sign in with an account that is in one of the three groups.

The card **Central store** then says what you are, for example "You are a PatchVice operator: you can approve and hold updates, and read everything." The line under it says how that was found:

- **Share:** from the rights of your Windows account on the folders. Share permissions cannot be seen, only folder rights.
- **Azure:** from the groups you are in. PatchVice asks Microsoft Graph, with the Intune sign-in (for example from **Fleet**). Without it, the page says that reading works, and changes are tried and the store decides.

Finding your role never writes anything. "No PatchVice role was found for you." means you are in none of the three groups, or the store does not let you read. **Read again** reads the store anew. **Change the store...** picks another one (it is hidden when the policy `CentralStore` sets the store).

On a share, built-in groups do not count, such as the local Administrators group of your own PC. Your role comes from the three groups. In Azure, the group check is used only when the Intune sign-in and the storage sign-in are the same person. Otherwise the page says that the role is assumed, and the store decides.

With the policy `ReadOnly` on your PC, nothing is changed in the store from it: no approvals, holds, settings or report removal are saved. The page says so.

The same from the command line: `PatchVice.exe /central /status`.

## The tabs

### Devices

The card **PCs that report to the store** counts the reports: devices reporting, restart pending or overdue, health problems, errors, not reporting in 3 days, other update tools, report only, waits for approval, and Secure Boot certificates not done.

The list **Devices** has **Show**, a ring list, **Search** and **Export...** (a CSV file). Choose a PC to see **The chosen PC**: what waits and why, and what was installed or failed in the last 45 days. A PC with PatchVice 1.5 reports 14 days.

- **Open in Remote PC** opens the [Remote PC page](GUIDE.md#remote-pc).
- **Remove the report** (admins only) deletes its report. A PC that still runs writes a new one.

![Central, Devices: the PCs that report to the store](images/patchvice-central-devices.png)

### Rollout, Approvals and Alerts

- **Rollout** shows how each update goes out, see [Rollout](#rollout).
- **Approvals** says which updates the PCs may install, see [Approve first](#approve-first).
- **Alerts** sends messages to Teams or by e-mail, see [Alerts](#alerts).

### Holds

Updates that failed, counted from the reports. When an update is held is in [Holds](SMART-UPDATES.md#holds). The policies `AutoHoldMinFailures` and `AutoHoldFailRatePercent` on **your** PC change the numbers. **Hold**, **Release**, **Pin** and **Automatic** are your own decisions. **Save to the store** writes the hold list, and **Discard changes** drops what you did not save.

Three things to remember:

- **Nothing is saved by itself.** A hold that was made from failures ends 14 days after the list was saved. Save again regularly.
- A **Release** is remembered on your PC only, because the hold list has no way to say it. When another administrator saves, the update can be held again.
- The PCs read holds only when they have the policy `HoldFeed`. When a PC cannot read the list, the holds from its last copy stay until it can be read again.

Saving holds keeps a pause as it is. It never ends or changes one.

![Central, Holds](images/patchvice-central-holds.png)

### Settings

Smart updates settings for all PCs or for a group, see [Central settings](#central-settings). Only admins can save.

![Central, Settings](images/patchvice-central-settings.png)

### Setup

**Roles** shows the [table of the roles](#the-three-roles). **Setup script** makes the scripts. **Policy values** shows the values to set, with **Copy**.

![Central, Setup](images/patchvice-central-setup.png)

## Pause all updates

For the day when an update is breaking PCs and you want everything to stop. **Pause all updates...** is in the card **Central store**, on every tab. Admins and operators have it.

1. Choose the rings. All three are ticked.
2. Type a **Reason**. The people at paused PCs see it.
3. If you want, tick **End the pause by itself at** and choose a time. Without it the pause stays until somebody ends it.
4. Press **Pause updates**. It is saved at once.

A bar above the tabs then says since when, by whom, why, and how many PCs have confirmed the pause in a report. **Change the pause...** edits it, and **Resume...** ends it.

![Central, updates paused: the bar with the reason and how many PCs confirmed](images/patchvice-central-paused.png)

### Which PCs it reaches

The pause is part of the hold list (`PatchVice-holds.json`). So it reaches only PCs that have the policy `HoldFeed` and PatchVice 1.6 or later. It works also for PCs whose Smart updates settings come from policy. The bar says how many PCs do not read the hold list, and how many report from an older PatchVice.

**Update all administrator PCs to 1.6 before you use the pause.** PatchVice 1.5 does not know the pause, and an administrator with 1.5 who saves the holds removes it.

A PC counts as confirmed only when its report names the pause that is set now.

When the hold list would pass 64 KB, the reasons are shortened. When the holds still do not fit, a pause or a save on the Central page is refused, and no hold is dropped.

### When a PC stops

A PC reads the list at the start of a Smart updates run, and again right before the first install of that run. It stops from its next run.

A run that works through a list looks at the hold list again before each install, once its last look is two minutes old (ten minutes after a failed read). **An installer that runs is not interrupted.** Before PatchVice restarts a PC by itself, it looks for a pause again when its last look is old.

### What a paused PC does

- Smart updates installs nothing. It still scans, plans and reports.
- PatchVice does not restart the PC, shows no countdown and stops one that runs. The person can still restart.
- The Smart updates page and the status say "Paused by your administrator" with your reason.
- **Manual installs are not blocked.** The Updates page shows a warning.
- AutoRollback may still take back a driver that failed its health check. It never restarts the PC.
- After the pause, a restart deadline that passed starts again with its full time, so nobody is restarted at once.

While the list cannot be read, the last copy counts, also its pause. A pause with an end stops at that time even when the PC is offline.

### From the command line

`PatchVice.exe /central /pause` and `/central /resume` do the same, for all rings or some. The options are in the [Reference](REFERENCE.md#fleet-and-central-switches). If somebody else changes the pause while the command runs, nothing is changed and the command says so. With the policy `ReadOnly` on your PC, neither is saved.

## Approve first

With approve first, Smart updates installs an update only after a person approved it.

### Turn it on

1. Set `ApprovalFeed` on the PCs to the approval list in your store.
2. Set `RequireApproval` = 1 on the PCs that need approval.
3. By default the rings **Early** and **Broad** need approval and **Pilot** does not. Change this with `ApprovalRings` (for example `Pilot,Early,Broad`). A word that PatchVice does not know keeps Early and Broad.

The Approvals tab takes its test rings from the `ApprovalRings` policy on the administrator's PC. Set the same policy there as on the PCs.

A `RequireApproval` value that is there and is not `0`, `false`, `no` or `off` means that approval is required, so a typing mistake keeps the gate. An `ApprovalFeedMaxAgeDays` outside 1 to 365 is read as the nearest limit.

### Work with it

The Pilot PCs get each update first. Then, on **Central**, **Approvals**:

![Central, Approvals: updates with how many PCs installed, failed and wait](images/patchvice-central-approvals.png)

- The list shows each update with **Installed** and **Failed** on the test PCs (the rings that need no approval), **Waiting**, **For approval** (PCs of any ring that wait for you), **Since** and **State**.
- **Approve** an update. **This version only** (ticked by default) approves just this version; without it, later versions of the same update are approved too. With it ticked, a row that has no version is not approved. **Note** is for your own words.
- **Approve all without a failure...** approves the updates that installed on at least **Installed on at least** test PCs (3 by default) and failed nowhere. Held updates and updates without a known version are left out. The preview lists the names of the PCs behind each update.
- **Withdraw** takes an approval back.
- **Nothing is written until you press Save.** The PCs read the list at their next run.

A held update cannot be approved. Release the hold on the Holds tab and save it first. If someone else saved while you worked, PatchVice says "Someone else saved first" and offers **Save my changes on top**. That asks every confirmation again, against the merged result.

### The rules

- **Holds win.** A held update does not install, approved or not.
- **An approval never makes anything install that would not install without approve first.** Waits, restart windows and all other rules stay.
- **It fails closed.** When the list cannot be read, the PC uses its last copy for `ApprovalFeedMaxAgeDays` (14 days). After that, or with no copy, nothing that needs approval installs.
- **Manual installs are not gated.** A person who installs on the Updates page, or with `/install` or `/provision`, does not need an approval.
- **Pilot is not gated** unless you list it.
- A PC in Report only shows what would wait.

On the PC, the Smart updates page says "Waits for approval by your administrator."

**Without the Central page,** you can work with a list on a share from the command line, with [`/approvals`](REFERENCE.md#fleet-and-central-switches). A list that is not valid is never overwritten. The command and the Central page use the same lock file, so they do not overwrite each other.

## Central settings

You can set Smart updates for your PCs from the Central page, without Group Policy or Intune for each setting.

> **Important.** A PC uses central settings only when **no Smart updates settings policy is set on it**. These are the 32 policies of the category **Smart updates**. Any one of them, even one set to Disabled, even `HealthCheck` or the warning about other update tools, means that the PC uses only policies and defaults, and ignores the central settings completely.

The policies of the other categories do not count, such as `SettingsFeed`, `SettingsFeedMaxAgeDays`, `CentralGroup`, `StatusDrop`, `HoldFeed`, `ApprovalFeed` and `RequireApproval`. The ring profiles of **Packages** and the ring `.reg` files **do** set Smart updates settings, so those PCs ignore central settings.

### Set them

1. Set `SettingsFeed` on the PCs, and remove other Smart updates settings policies from them.
2. On **Central**, **Settings**, choose **All PCs** in **Settings for**, tick **Set here** on each setting you want to decide, choose its value and press **Save settings**.
3. For a group, press **Add group...** and set only what differs from All PCs. Add PCs in the card **PCs** with **Add to the group**, or set the policy `CentralGroup` on the PC.

**To start from a PC that is already set up,** open **Smart updates** on it and choose **Export settings...** with the type central settings file. It writes the settings of that PC as **All PCs**, for `config\PatchVice-settings.json`. It replaces the groups in a file that is there, so use it for a new store.

The settings are: Smart updates (Off, Report only, On), Ring, Restart window, Restart day, Which one in the month, Starts at, Restart deadline, Include optional updates, BIOS updates, At the deadline, Only outside active hours, and Stop installers from restarting the PC.

Turning Smart updates on, or making the deadline shorter, shows a warning that says "at least" how many PCs that report are reached, and you type that number to confirm. When no PC is known, or the reports could not be read, you type the name of the settings (for example All PCs) instead.

### How a PC chooses

- The order is: the built-in values, then the local settings of the PC, then the central settings on top.
- The group of a PC is `CentralGroup` if set, else the group in the file, else none (only All PCs).
- With a central Ring, that ring's own wait days are used, and local wait days are not. A central schedule ignores the local minimum gap between restarts.
- Holds add up: the holds of the default, of the PC's group and of the PC itself are all in force. A central file never removes a local hold.
- Turning Smart updates on from here needs a PC that runs: with PatchVice Service (installed by the MSI) it runs daily when `SettingsFeed` is set, also while Smart updates are off. A PC with scheduled tasks only needs its tasks first (`/register`).
- When the settings cannot be read, the PC uses its last copy for `SettingsFeedMaxAgeDays` (30 days; a value outside 1 to 365 is read as the nearest limit).
- With no file and no copy young enough, also on a PC that has never read it, the PC **only reports**: nothing is installed and nothing restarts. It does not go back to its local settings. The Smart updates page says so. Holds from the last copy stay until the file can be read again.
- A renewed key in the address keeps the copy, because the copy is matched on the address without the key. A failed read never replaces a good copy. One read is given up after 60 seconds.
- The PC keeps two copies of the central settings: one that only SYSTEM and administrators can open, which decides, and one that users can read, which the page and the tray show.
- The PC shows central values as read only, with "Set centrally (group Office)".

The file is at most 1 MB, with at most 200 groups and 20,000 PCs. A file with one wrong name or value is not used at all; saving from the Central page replaces it.

## Which one should I use: policy or central settings?

| | Group Policy or Intune | Central settings |
|---|---|---|
| Set where | Your management tool | The Central page |
| Who can change | Who manages your policies | PatchVice Admins |
| Every setting of Smart updates | Yes | Only the list above |
| PC groups | Your management groups | Groups in the settings file |

**Use policy** when you already manage these PCs with Group Policy or Intune, or need a setting that is not in the list. **Use central settings** when you want one place for a few common settings. Do not mix them on one PC: the policy wins and the central settings are ignored.

## Rollout

The tab **Rollout** has one row for each update and version that the reports name: kind, version, release date, **Pilot**, **Early** and **Broad**, **Failed**, **Waiting and why** (approval, ring wait, window, hold, paused, report only), **First installed** and **State**.

![Central, Rollout: one row per update with its state, and the PCs of the chosen update](images/patchvice-central-rollout.png)

**Read the numbers as what the reports hold, not as your whole fleet.** "3 / 5" means installed on 3 of the 5 PCs whose reports show that they have or need the update. A report holds what waits now and what was installed or failed in the last 45 days, at most 100 entries. A PC with PatchVice 1.5 reports 14 days.

A PC that installed the update earlier does not show. There are no percentages for this reason. A PC that leaves the update out by its settings is not counted, and the line above the PC list says how many.

| State | Meaning |
|---|---|
| Stuck | It failed on 2 or more PCs, or PCs wait for the restart window and none has installed it for 14 days |
| Held | It is on hold |
| Paused | At least one PC waits for the pause to end |
| Rolling out | Some PCs have it or failed, and it is not done |
| Not started | No report shows an install or a failure |
| Done | No PC waits and none failed |

Choose an update to see its PCs, failures first, with what each PC says. **Open in Remote PC** opens one. **Show**, the kind list and **Search** narrow the list, and **Export...** writes a CSV file.

## Customer report

**Customer report...** on the Rollout tab writes one HTML file for a customer. Type the name of the customer and choose the period (the last 30 days to start with). The file has no script and loads nothing from outside. It opens in a browser and prints on A4.

It shows what was installed, by kind, what failed, the advisory numbers (CVE) of installed updates, what the PCs look like today, the held and approved updates, and **how complete the data is**. A figure that the reports cannot support is left out or marked. An appendix lists the PCs by name. Untick **Add an appendix with the PC names** to leave it out.

Two limits to tell the reader about:

- It counts only what the reports hold, so a long period can have gaps at its start. The report says so.
- Advisory numbers are kept only for installs by Smart updates, not for installs by hand on the Updates page. Advisories of installs that were undone are left out.

`PatchVice.exe /central /report` writes the same file from the command line, see the [Reference](REFERENCE.md#fleet-and-central-switches).

## The status report

With `StatusDrop` set, a PC writes its report at the end of every Smart updates run, also in Report only and when the run failed. It tries once and gives up after 20 seconds; if the store cannot be reached, the next run writes again.

**It holds:** computer name, maker, model, BIOS version, Windows build, PatchVice version, mode, ring, restart window, counts, the pending restart and its deadline, the number of health problems, the last error and a summary, the other update tools found, the number of security advisories and of BIOS settings that differ, the state of the Secure Boot certificates, the `CentralGroup` of the PC, what waits and why, and what was installed or failed in the last 45 days (at most 100 entries, and it says when some were left out), with the advisory numbers (CVE) of installs by Smart updates, and whether the PC has the policy `HoldFeed` and is paused.

**It does not hold:** a user name, serial number or IP address, except where your computer names contain them. Text such as error messages is cleaned by pattern, which does not catch everything, see [PRIVACY.md](../PRIVACY.md#the-status-report-and-the-central-store).

The file is named after the computer (letters A to Z, digits, `-` and `_`; other letters become `_`).

The PC also keeps a local copy, one report a day for 30 days, in `%ProgramData%\PatchVice\Smart\Reports`, which users of the PC can read. On the Smart updates page, **Open the reports folder** shows it.

## Alerts

PatchVice has no server. Alerts are sent when `PatchVice.exe /central /alerts` runs, so set up a scheduled task for it on **one** administrator PC or server.

![Central, Alerts: what is sent, the Teams channel and the mail server](images/patchvice-central-alerts.png)

### What is sent

Each rule can be turned off.

| Rule | To start with |
|---|---|
| An update failed on this many PCs or more | 3 PCs |
| An update was put on hold | On |
| A pause of all updates started or ended | On |
| A PC has not reported for this many days (only PCs that reported in the last 60 days) | 7 days |
| PCs wait for approval for this many days, counted from the first run that sees it | 3 days |

Each thing is sent once. The first message is a summary of what is there. One run sends at most one message to each channel, with at most 20 lines. A run that cannot read a part of the store says so in the message. **Messages name PCs**, so send them only to people who may see the names.

A report file that cannot be read is told once. Only that PC is unknown, and the other rules go on. An invalid hold or approval list, or a list of reports that was cut, is told once until it changes. A store that cannot be reached is told once a day.

### Teams

In Teams, add the workflow that posts to a channel when a webhook request is received, and paste the address it gives into **Webhook address**. Use a workflow: the Office 365 connectors were retired in May 2026.

**The address is a secret.** Anyone who has it can post in the channel. PatchVice keeps it encrypted for your Windows account and shows only the server name.

### E-mail

Enter the mail server, port, sender and up to 10 addresses. **There is no sign-in**: use a mail relay in your network that accepts mail from this PC. **Encrypt with TLS** uses STARTTLS. Port 465 does not work.

### Schedule it

1. Press **Save**, then **Send a test**.
2. Press **Save the task script...**. PatchVice writes `Register-PatchViceAlerts.ps1` and never runs it.
3. Read it, run it with `-WhatIf`, then without. It runs once a day at 07:00. `-Time` and `-EveryHours` change that. With `-EveryHours` the task starts every day at `-Time` and repeats for one day.

The task reads the alert settings of the account it runs as. For an **Azure** store it runs as you, while you are signed in to Windows, with **Stay signed in** on for the store. For a **share** it can run as another account with the Reader role (`-Account`). That account needs its own set-up on the Alerts tab and the right to log on as a batch job.

The command exits with 0, or with 2 when something could not be read or sent. What was sent is remembered in `%LOCALAPPDATA%\PatchVice\Alerts`.

## The keys of the PCs

This part is about Azure. A share uses computer accounts and has no keys.

A PC gets two keys: one that can only **create and write** in `pv-status`, and one that can only **read** `pv-control` and `pv-config`. Each is bound to an access rule of the storage account with an end date.

The keys are in policy values, which every user of a PC can read. So treat them as known to every user of your PCs.

**What someone with these keys can do:**

- write a report, under its own name or any other name,
- read the approval list, the holds (with a pause, who set it and why) and the settings.

**What they cannot do:** list or read the reports of other PCs, remove anything, or change an approval, a hold or a setting.

So treat reports as **information, not proof**. An approval is always a person's decision. A false report of a failure can at most lead to a hold, which stops an install and never causes one.

**Before the keys end.** Run the script again with a new end date. The addresses stay the same, so the PCs need no change. Put the date in your calendar: after it the PCs can no longer report or read. Once the saved copies are too old, approve first installs nothing new and PCs with `SettingsFeed` only report. Saved holds stay.

**If a key leaked.** In the Azure portal, rotate the access key `key1` of the storage account, run the script again, and set the new values on the PCs. The old addresses stop working.

## Troubleshooting

**A PC does not show up.**
- Is `StatusDrop` set on it (`HKLM\SOFTWARE\Policies\PatchVice\Smart`)?
- Does Smart updates run on it? A PC where Smart updates are off does not run, so it writes no report (unless it has `SettingsFeed` and no settings policy). Run `PatchVice.exe /smartstatus` on it.
- Can the PC reach the share or `*.blob.core.windows.net`? On a share, is it a domain PC in Domain Computers?
- On a share: a PC that was set up again, or joined the domain again, cannot replace its old report. Remove the report on **Central**, **Devices**. The same helps when another computer made a file under this PC's name first.
- Azure: are the keys past their end date?
- Press **Read again**.

**The pause does not reach a PC.** It needs the policy `HoldFeed`, PatchVice 1.6 or later and a ring that is paused. It reads the list at its next run. Check `HoldFeed` the same way as `ApprovalFeed` below. A PC whose install was already running finishes it.

**The pause is gone.** An administrator with PatchVice 1.5 saved the holds, or the end time passed. Update the administrator PCs and set it again.

**"The hold list in the store has a pause that cannot be read."** Set the pause again with **Pause all updates...**, or correct the file. Until then holds are not saved over it, and the PCs keep the last list they could read.

**No alert arrives.** Run `PatchVice.exe /central /alerts` as the account of the task and read what it says. "nothing new" means that each thing was sent before.
- Check that a channel is on for that account.
- For Azure, sign in again with **Stay signed in**.
- For Teams, check that the workflow is on.
- For e-mail, check that the relay accepts mail from this PC.

**Rollout shows fewer PCs than you have.** It counts only what reports hold, see [Rollout](#rollout).

**The store refused.** "You are not allowed to..." names the role you need. Ask an admin to add you to the group, then sign out of Windows and in again (share), or sign in again (Azure). A new role assignment in Azure can take some minutes to work.

**The central store is not set up, or cannot be reached.** Check the address, and that the folders `status`, `control` and `config` or the containers exist.

**"The approval list could not be read, so nothing new is installed."** Check `ApprovalFeed` on that PC: the address, the key, and that the file is valid (`/approvals /feed <file> /list`).

**Two people saved at once.** PatchVice does not overwrite another person's save without asking. Choose **Save my changes on top** (every confirmation is asked again, against the merged result) or **Not now** and read again. "Someone else is saving this file." means wait a moment.

**The sign-in fails, or asks for consent.** An administrator of the tenant has to consent to the app PatchVice Central. Check `CentralClientId` and `CentralTenant`. If the policy `DisableGraphSignIn` is set, you cannot sign in.

**A PC only reports, with "The central settings could not be read".** It has `SettingsFeed` but cannot read the file and has no copy young enough. Check the address, the key and that the file is valid.

**The central settings have no effect on a PC.** It has a Smart updates settings policy. Look at the card **PCs**, column **Group policy on the PC**, and at the Smart updates page of the PC.

## Limits

- Azure works in the **public Azure cloud** only.
- The central parts have **not yet been run on real systems**: a real storage account and Entra sign-in, a real file share, the set-up scripts, alerts to a real Teams channel and mail server, the script of the alert task, or the pause on real PCs. Try them on lab PCs and a test tenant first. The list is in [TESTING.md](TESTING.md#12-patchvice-150-on-real-systems).
- At most 20,000 PCs.
- Mail for alerts goes through a server without a sign-in.
