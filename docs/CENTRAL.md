# The central store: manage all PCs from one place

This guide is for the administrator. It takes you from nothing to a working central store, and then through every tab of the **Central** page. Everything here is new in PatchVice 1.5.0 and is off until you set it up.

**On this page:** [What it is](#what-it-is) · [The three roles](#the-three-roles) · [Set up in Azure](#set-up-in-azure) · [Set up on a file share](#set-up-on-a-file-share) · [Set the policy values](#set-the-policy-values) · [First sign-in](#first-sign-in) · [The tabs](#the-tabs) · [Approve first](#approve-first) · [Central settings](#central-settings) · [Policy or central settings?](#which-one-should-i-use-policy-or-central-settings) · [The status report](#the-status-report) · [The keys of the PCs](#the-keys-of-the-pcs) · [Troubleshooting](#troubleshooting) · [Limits of 1.5.0](#limits-of-150)

## What it is

A central store is one place that you own, where:

- every PC writes a short report of what waits and why,
- you keep the approval list, the holds and the settings, and the PCs read them.

The **Central** page (in the group Administrators) reads the store and writes your decisions to it. PatchVice has no server of its own. The store is one of two things:

| Store | Use it when | The PCs | The administrators |
|---|---|---|---|
| **A file share** | The PCs are joined to Active Directory and can reach a file server on your network | Use their computer account | Use their Windows account |
| **An Azure storage account** | The PCs are managed with Intune, work from anywhere, or are joined to Entra only | Use a key in the address (a SAS) | Sign in with Microsoft Entra ID |

The share store needs each PC to reach the share with its computer account. So it is for domain joined and hybrid joined PCs. PCs that are joined to Entra only use the Azure store.

A store holds three folders (on a share) or three containers (in Azure):

| Part | Share folder | Azure container | Holds |
|---|---|---|---|
| Reports | `status` | `pv-status` | One report for each PC |
| Decisions | `control` | `pv-control` | `PatchVice-approvals.json` and `PatchVice-holds.json` |
| Settings | `config` | `pv-config` | `PatchVice-settings.json` and `PatchVice-central.json` (the description of the store) |

## The three roles

| Role (group) | Reports of the PCs | Approvals and holds | Settings |
|---|---|---|---|
| **PatchVice Admins** | Read and remove | Read and change | Read and change |
| **PatchVice Operators** | Read | Read and change | Read |
| **PatchVice Readers** | Read | Read | Read |
| The PCs | Write their own report | Read | Read |

**The store enforces the roles**, not PatchVice. In Azure the three groups are Entra groups with rights on the containers. On a share they are Active Directory groups with rights on the folders. The Central page only offers what your role allows, and the store refuses the rest, whatever program asks.

Put only the people who need it in **PatchVice Admins**: an admin can change how all PCs restart.

## Set up in Azure

You need:

- an Azure subscription, with **Owner**, or **Contributor** and **User Access Administrator**, on it or on the resource group,
- the right to create Entra groups and app registrations,
- PowerShell with the modules `Az.Accounts`, `Az.Storage`, `Az.Resources` and `Microsoft.Graph.Applications`.

Steps:

1. **Make the script.** Open **Central**, the tab **Setup**, and in **Setup script** choose **Azure storage**. Fill in the storage account name (3 to 24 small letters and digits), the resource group, the region and **Keys of the PCs end** (a date). The tenant ID and subscription ID are optional. Press **Save the script...**. A value you leave empty becomes a question that the script asks. From the command line: `PatchVice.exe /central /setup azure /out Set-PatchViceCentralAzure.ps1`.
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

The values file lists what to set. Use `PatchVice-ADMX-1.5.0.zip` from the release. **The templates of 1.4.0 do not have these settings.**

- **Group Policy:** copy `GPO\PatchVice.admx` and `GPO\en-US\PatchVice.adml` to the Central Store, and make a GPO.
- **Intune:** **Devices**, **Configuration**, **Import ADMX**, upload `Intune\PatchVice-1.5.admx` and `Intune\en-US\PatchVice-1.5.adml`, wait for **Available**, then make an Imported Administrative templates profile.

**On the PCs** (category PatchVice, **Central store** and **Approve first**):

| Policy | Value |
|---|---|
| Place for the status report of each PC (`StatusDrop`) | The `status` folder, or the `pv-status` address with its key |
| Approval list (`ApprovalFeed`) | The approval list in `control` |
| Hold feed (`HoldFeed`, category Smart updates) | The hold file in `control` |
| Central settings (`SettingsFeed`) | The settings file in `config` |
| Require approval before updates install (`RequireApproval`) | Only for [approve first](#approve-first). The script does not set it |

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

The list **Devices** has **Show**, a ring list, **Search** and **Export...** (a CSV file). Choose a PC to see **The chosen PC**: what waits and why, and what was installed or failed in the last 14 days. **Open in Remote PC** opens the [Remote PC page](GUIDE.md#remote-pc). **Remove the report** (admins only) deletes its report; a PC that still runs writes a new one.

![Central, Devices: the PCs that report to the store](images/patchvice-central-devices.png)

### Approvals

Which updates the PCs may install, when you use [approve first](#approve-first).

![Central, Approvals](images/patchvice-central-approvals.png)

### Holds

Updates that failed, counted from the reports. An update is held when it failed on at least 2 PCs and at least 10 percent of the PCs that tried it, counting the Pilot and Early rings over 14 days. The policies `AutoHoldMinFailures` and `AutoHoldFailRatePercent` on your PC change these numbers. **Hold**, **Release**, **Pin** and **Automatic** are your own decisions. **Save to the store** writes the hold list, and **Discard changes** drops what you did not save.

Three things to remember:

- **Nothing is saved by itself.** A hold that was made from failures ends 14 days after the list was saved. Save again regularly.
- A **Release** is remembered on your PC only, because the hold list has no way to say it. When another administrator saves, the update can be held again.
- The PCs read holds only when they have the policy `HoldFeed`. When a PC cannot read the list, the holds from its last copy stay until it can be read again.

![Central, Holds](images/patchvice-central-holds.png)

### Settings

Smart updates settings for all PCs or for a group, see [Central settings](#central-settings). Only admins can save.

![Central, Settings](images/patchvice-central-settings.png)

### Setup

**Roles** shows the table above. **Setup script** makes the scripts. **Policy values** shows the values to set, with **Copy**.

![Central, Setup](images/patchvice-central-setup.png)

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

Without the Central page, you can work with a list on a share: `PatchVice.exe /approvals /feed <file or folder>`, with `/list`, `/add <key> [/version <v>] [/note <text>] [/by <name>]` or `/remove <key>`. Without `/version`, `/add` approves every version. A list that is not valid is never overwritten. A change takes the same lock file as the Central page, so the two do not overwrite each other.

## Central settings

You can set Smart updates for your PCs from the Central page, without Group Policy or Intune for each setting.

> **Important.** A PC uses central settings only when **no Smart updates settings policy is set on it**. Any one such policy, even one set to Disabled, even `HealthCheck` or the warning about other update tools, means that the PC behaves as in 1.4 (policy and defaults) and ignores the central settings completely.

The policies that only point to places do not count: `SettingsFeed`, `SettingsFeedMaxAgeDays`, `CentralGroup`, `StatusDrop`, `HoldFeed`, `ApprovalFeed`, `RequireApproval`. The ring profiles of **Packages** and the ring `.reg` files **do** set Smart updates settings, so those PCs ignore central settings.

### Set them

1. Set `SettingsFeed` on the PCs, and remove other Smart updates settings policies from them.
2. On **Central**, **Settings**, choose **All PCs** in **Settings for**, tick **Set here** on each setting you want to decide, choose its value and press **Save settings**.
3. For a group, press **Add group...** and set only what differs from All PCs. Add PCs in the card **PCs** with **Add to the group**, or set the policy `CentralGroup` on the PC.

The settings are: Smart updates (Off, Report only, On), Ring, Restart window, Restart day, Which one in the month, Starts at, Restart deadline, Include optional updates, BIOS updates, At the deadline, Only outside active hours, and Stop installers from restarting the PC.

Turning Smart updates on, or making the deadline shorter, shows a warning that says "at least" how many PCs that report are reached, and you type that number to confirm. When no PC is known, or the reports could not be read, you type the name of the settings (for example All PCs) instead.

### How a PC chooses

- The order is: the built-in values, then the local settings of the PC, then the central settings on top.
- The group of a PC is `CentralGroup` if set, else the group in the file, else none (only All PCs).
- With a central Ring, that ring's own wait days are used, and local wait days are not. A central schedule ignores the local minimum gap between restarts.
- Holds add up: the holds of the default, of the PC's group and of the PC itself are all in force. A central file never removes a local hold.
- Turning Smart updates on from here needs a PC that runs: with PatchVice Service (installed by the MSI) it runs daily when `SettingsFeed` is set. A PC with scheduled tasks only needs its tasks first (`/register`).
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

## The status report

With `StatusDrop` set, a PC writes its report at the end of every Smart updates run, also in Report only and when the run failed. It tries once and gives up after 20 seconds; if the store cannot be reached, the next run writes again.

**It holds:** computer name, maker, model, BIOS version, Windows build, PatchVice version, mode, ring, restart window, counts, the pending restart and its deadline, the number of health problems, the last error and a summary, the other update tools found, the number of security advisories and of BIOS settings that differ, the state of the Secure Boot certificates, the `CentralGroup` of the PC, what waits and why, and what was installed or failed in the last 14 days.

**It does not hold:** a user name, serial number or IP address, except where your computer names contain them. Text such as error messages is cleaned by pattern, which does not catch everything, see [PRIVACY.md](../PRIVACY.md#the-status-report-and-the-central-store).

The file is named after the computer (letters A to Z, digits, `-` and `_`; other letters become `_`).

The PC also keeps a local copy, one report a day for 30 days, in `%ProgramData%\PatchVice\Smart\Reports`, which users of the PC can read. On the Smart updates page, **Open the reports folder** shows it.

## The keys of the PCs

This part is about Azure. A share uses computer accounts and has no keys.

A PC gets two keys: one that can only **create and write** in `pv-status`, and one that can only **read** `pv-control` and `pv-config`. Each is bound to an access rule of the storage account with an end date.

The keys are in policy values, which every user of a PC can read. So treat them as known to every user of your PCs.

**What someone with these keys can do:**

- write a report, under its own name or any other name,
- read the approval list, the holds and the settings.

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

**The store refused.** "You are not allowed to..." names the role you need. Ask an admin to add you to the group, then sign out of Windows and in again (share), or sign in again (Azure). A new role assignment in Azure can take some minutes to work.

**The central store is not set up, or cannot be reached.** Check the address, and that the folders `status`, `control` and `config` or the containers exist.

**"The approval list could not be read, so nothing new is installed."** Check `ApprovalFeed` on that PC: the address, the key, and that the file is valid (`/approvals /feed <file> /list`).

**Two people saved at once.** PatchVice does not overwrite another person's save without asking. Choose **Save my changes on top** (every confirmation is asked again, against the merged result) or **Not now** and read again. "Someone else is saving this file." means wait a moment.

**The sign-in fails, or asks for consent.** An administrator of the tenant has to consent to the app PatchVice Central. Check `CentralClientId` and `CentralTenant`. If the policy `DisableGraphSignIn` is set, you cannot sign in.

**A PC only reports, with "The central settings could not be read".** It has `SettingsFeed` but cannot read the file and has no copy young enough. Check the address, the key and that the file is valid.

**The central settings have no effect on a PC.** It has a Smart updates settings policy. Look at the card **PCs**, column **Group policy on the PC**, and at the Smart updates page of the PC.

## Limits of 1.5.0

- Azure works in the **public Azure cloud** only.
- The central parts have **not yet been run on real systems**: a real storage account and Entra sign-in, a real file share, or the set-up scripts. Try them on lab PCs and a test tenant first. The list is in [TESTING.md](TESTING.md#12-patchvice-150-on-real-systems).
- At most 20,000 PCs.
