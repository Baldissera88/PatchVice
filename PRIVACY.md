# Privacy and data

This page says what PatchVice reads, keeps and sends, for how long, and how to delete it or turn parts off. It is for administrators and consultants who have to answer for it, for example in a record of processing under the GDPR.

**On this page:** [In short](#in-short) · [What it reads on the PC](#what-patchvice-reads-on-the-pc) · [What goes to a vendor](#what-goes-to-a-vendor) · [Security advisories](#security-advisories) · [Intune](#what-patchvice-reads-from-intune) · [On the PC](#on-the-pc) · [The status report and the central store](#the-status-report-and-the-central-store) · [Alerts](#alerts) · [The update check](#the-update-check) · [Anonymous usage data](#anonymous-usage-data) · [Delete everything](#everything-on-a-pc) · [Who can read what](#who-can-read-what)

PatchVice has no server of its own. A [central store](#the-status-report-and-the-central-store), if you set one up, is a file share or storage account that you own. [Alerts](#alerts), if you set them up, go to your own Teams channel or mail server. The one thing it can send to its author is anonymous usage data, and only after you turn it on (see [Anonymous usage data](#anonymous-usage-data)). Everything else stays on the PC where PatchVice runs, or goes to the vendor of the PC, to GitHub, to CISA or to Microsoft as described below. [SECURITY.md](SECURITY.md) has the trust model.

## In short

| | |
|---|---|
| Why | To find and install BIOS, driver, firmware and software updates for a PC, and, for administrators, to see BIOS versions across a fleet and to make packages for Intune and Configuration Manager. |
| Whose data | The PC where PatchVice runs (model, serial number, BIOS, Windows, drivers, installed software), its user (Windows account name in the logs), and, on the pages for administrators, the Intune devices of your tenant (device name, make, model, serial number, user principal name, BIOS version, last sync). |
| Where | On the PC where PatchVice runs, see [On the PC](#on-the-pc). Intune data is read from Microsoft Graph and kept in memory and in a cache file on that PC. |
| Sent to anyone | A status report and the lists of the central store, only to the place you set yourself. Alerts, with PC names, only to the Teams webhook and mail server you set. Requests to the vendor of the PC for catalogs and files, requests to CISA and GitHub for security advisories, a request to GitHub for the latest release, Microsoft Graph and the Entra ID sign-in when you use the pages for administrators, and, if you turn it on, anonymous usage data. The vendors and the author never get a name, a serial number or a log line. |
| Delete | [Everything on a PC](#everything-on-a-pc). |

## What PatchVice reads on the PC

The scan reads, with the rights of the user who runs PatchVice:

- **The model and the maker** (WMI `Win32_ComputerSystem` and `Win32_BaseBoard`): manufacturer, model, system id (the Dell SKU, the HP platform id, the Lenovo machine type), serial number and computer name.
- **The BIOS**: version, date and embedded controller version.
- **Windows**: version, build and architecture, whether a restart is pending, whether the user is an administrator.
- **Drivers** (`Win32_PnPSignedDriver` and `Win32_PnPEntity`): name, class, provider, version, date, INF and hardware ids.
- **Installed software**: the names, versions and publishers in the uninstall keys of the registry.
- **Power and BitLocker**: whether the PC is on AC power and the battery level, and whether BitLocker protection is on.

None of it is sent anywhere by PatchVice, except as described in [What goes to a vendor](#what-goes-to-a-vendor). It is shown on screen, kept in memory while PatchVice runs, and written to a file only in the cases below.

## What goes to a vendor

PatchVice asks the vendor of the PC for the catalog of its model and downloads the update files you choose. That is all.

| Vendor | What is in the request |
|---|---|
| Dell | The address of the catalog index, the cab of the model (found by its system id, a 4-character id such as `0BDA` in the address) and the update files |
| HP | The platform list, the cab of the platform and Windows version (the platform id, a 4-character id, is in the address) and the update files |
| Lenovo | The catalog of the machine type (the first 4 characters of the model, in the address) and the package files |

Like any web request, it also shows the vendor the IP address of the PC and the program name `PatchVice` with its version. PatchVice sends no computer name, serial number, user name, tenant or list of installed software. The vendor sees which model asked for which file, as it would with its own tools. A mirror set with `DellCatalogUrl`, `HpCatalogUrl` or `LenovoCatalogUrl` receives the same requests instead of the vendor.

## Security advisories

After a scan PatchVice looks up the security problems that the updates mention. It reads the list of known exploited problems from `www.cisa.gov`, and Intel's advisories and the CVE entries from `api.github.com` and `raw.githubusercontent.com`. The address of a request can name an advisory or a CVE number, but nothing about the PC. Like any web request it shows the IP address of the PC. The answers are kept for 24 hours, and CVE scores for 7 days.

Turn the lookups off with the policy `AdvisoryOnline` = 0, or the advisories with `Advisories` = 0.

## What PatchVice reads from Intune

Only when an administrator signs in on the Fleet, Driver approvals or Packages pages (or on the Central page, to show the role). PatchVice uses the delegated permissions in [Microsoft Graph permissions](docs/REFERENCE.md#microsoft-graph-permissions) and can read only what the signed-in account may read.

- **Fleet** reads the Windows devices of Intune: device name, make, model, serial number, user principal name, operating system version, last sync time, and the BIOS version the device reports. It changes nothing.
- **Driver approvals** reads the Windows Update for Business driver update profiles and their drivers (name, version, maker, class, release date, approval state, device counts), and changes an approval only when you press Approve, Decline or Pause.
- **Packages** reads the apps of your tenant to find an app to update, and creates or updates a Win32 app only when you press Publish. It reads groups only when you turn on **Look up groups**, and assigns a published app only when you ask.
- **Ring settings as Intune policy** reads the configuration profiles of your tenant, and creates, updates or assigns the three ring profiles only after you confirm.

The Fleet data is shown on screen and exported only when you press Export. A cache file keeps the list of devices and their BIOS versions for 24 hours so the next read is fast (see below). Nothing from Intune is sent anywhere else, and the tokens go only to Microsoft.

## On the PC

| What | Where | Holds | Deleted |
|---|---|---|---|
| Logs | `%ProgramData%\PatchVice\Logs` | The log of every install run and of every update: time, the computer name, the update, the command that was run (with a BIOS password masked), the exit code and the result | Delete the files |
| History | `%ProgramData%\PatchVice\History.jsonl` | One line per install: time, update, kind, versions, result and note | Delete the file |
| Catalog cache and downloads | `%ProgramData%\PatchVice\Cache` and `Downloads` (a standard user has a cache in `%LOCALAPPDATA%\PatchVice\Cache`) | The vendor catalogs for the model and the update files that were downloaded | Delete the folders. The catalog is read again |
| Settings | `HKCU\Software\PatchVice` | Theme, start page, the kinds of update, optional updates, hours to keep the catalog, BitLocker and battery choices, the proxy address, the sign-in method, the folder for output, the recent files, the position of the window, and the usage data choice with the install ID and the counts that wait to be sent | **Reset** in Settings for the settings; delete the key for everything |
| Intune sign-in | `%LOCALAPPDATA%\PatchVice\Accounts` | The account name and, when you chose to stay signed in, the refresh token, encrypted with DPAPI for your Windows user | **Sign out** on the page, or delete the folder |
| Fleet cache | `%LOCALAPPDATA%\PatchVice\fleet-<tenant>.json` | The Intune devices that were read, and their BIOS versions | Delete the file |
| Packages | `%LOCALAPPDATA%\PatchVice\Packages` by default | The vendor files, scripts and `.intunewin` files you built. A BIOS password file you gave is copied into a package folder | Delete the folder |
| Updates | `%LOCALAPPDATA%\PatchVice\Updates` | The downloaded MSI or exe of a PatchVice update | Delete the folder |
| Daily status reports | `%ProgramData%\PatchVice\Smart\Reports` | The report of each day, see below. Users of the PC can read them | By itself after 30 days, or delete the folder |
| Saved copies of the central lists | `%ProgramData%\PatchVice\Smart\approvals.cache.json`, `settings.cache.json` and `settings.view.json` | The approval list or settings file that was read last, and a hash of its address without the query. `settings.view.json` is the copy that users of the PC can read, for the page and the tray. `settings.cache.json`, which only SYSTEM and administrators can open, decides | Delete the files |
| Sign-in to an Azure store | `%LOCALAPPDATA%\PatchVice\Accounts\central-<tenant>.bin` | The account name and refresh token, encrypted with DPAPI for your Windows user | Delete the file |
| Alerts | `HKCU\Software\PatchVice` and `%LOCALAPPDATA%\PatchVice\Alerts`, of the account that sends | The rules, the mail server and addresses, and the webhook address encrypted with DPAPI for that Windows user. The state file holds what was sent, which can include computer names | Delete the values and the folder |
| Set-up guide | `HKCU\Software\PatchVice` | The names typed in the guide (storage account or server, tenant and client ID, addresses without a key) | Delete the key |
| Central store choice | `HKCU\Software\PatchVice` | The address of the store and the system drive of remote PCs | Delete the key |
| Exported settings | Where you save them | The Smart updates settings of the PC, from **Export settings...** or `/exportsettings`. No addresses of lists or stores, no keys, and no names of PCs or people. Holds that were made on this PC are in the file | They are yours |
| Reports and exports | Where you save them | The HTML report, **Copy for ticket** and the CSV files hold the computer name, serial number, model, BIOS, drivers and software of the PC, or the devices of the fleet, that you choose | They are yours: handle them as the ticket they go into |

A BIOS password you type is never saved, logged or written to a file by PatchVice. A demo or screenshot run writes none of this: its settings stay in memory and nothing is read from the PC or the registry. PatchVice Service and the scheduled tasks of Smart updates run PatchVice on its schedule and keep nothing other than the above and the Smart updates state in `%ProgramData%\PatchVice\Smart`.

### Help pages and reports of a problem

**Report a problem** and **Suggest a feature** open a GitHub issue filled in with what is on the page. You read it and send it: PatchVice sends nothing by itself. What it adds is the version, Windows, what was open and the last errors, with names of computers, users and tenants replaced.

## The status report and the central store

Off until an administrator sets the policy `StatusDrop` on a PC. Then the PC writes a report at the end of every Smart updates run to the folder or storage address that the policy names. It goes there and nowhere else. **Nothing goes to the author of PatchVice.**

- **In the report:** computer name, maker, model, BIOS version, Windows build, PatchVice version, mode, ring, restart window, counts, restart state, health problems, last error and summary, other update tools found, number of security advisories and of BIOS settings that differ, Secure Boot certificate state, the group set by `CentralGroup`, what waits and why, what was installed or failed in the last 45 days (14 days from PatchVice 1.5), the advisory numbers (CVE) of installs by Smart updates, and whether the PC has the policy `HoldFeed` and is paused.
- **Not in the report:** no user name, serial number or IP address, except where your computer names contain them.
- **Limits of the cleaning:** free text, such as error messages, is cleaned by pattern. It knows the English words for serial numbers. A bare user name in an error text, or the path of a home share, can pass. Check your error texts if that matters to you.
- **Who reads it:** the people in the three groups of the store. Whoever runs the storage or the file server can read it too. A computer name can point to a person, so treat the reports as personal data where that applies.
- **How long:** one report for each PC, replaced at each run, until an admin removes it. The PC keeps its own copies for 30 days. With Azure, your storage account's own logging and backup settings apply.
- **The sign-in to an Azure store:** you sign in to Microsoft Entra ID in your browser. PatchVice never sees your password. The tokens go only to Microsoft and to your own storage account. To show your role, it asks Microsoft Graph which of the three groups you are in.
- **The keys of the PCs** are part of policy values, which every user of a PC can read. With them a user can read the approval list, holds and settings, and write a false report. See [The keys of the PCs](docs/CENTRAL.md#the-keys-of-the-pcs).
- **The pause:** the hold list holds who paused (the account name of the administrator), when, why and until when. Whoever can read the hold list can read this, also a user of a PC that has its key. Do not put names of people in the reason.
- **The customer report** is a file you save yourself. It holds computer names and models in an appendix, unless you leave it out, and the name of the customer that you type.
- **Remote PC** reads status, history, reports and the service log of another PC over its administrative share, only when you connect, and keeps nothing unless you export.

## Alerts

Off until you set them up. Then `PatchVice.exe /central /alerts`, run by a scheduled task on a PC or server that you choose, reads the store and sends a message to your Teams webhook, your mail server, or both. **Nothing goes to the author of PatchVice.**

- **In a message:** computer names (of PCs where an update failed or that have not reported), update names and versions, hold reasons, who paused and why, counts, the address of the store (the host name or the share path) and the time.
- **Who sees it:** everyone in the Teams channel and everyone who gets the e-mail, and whoever runs those services. Teams and your mail system keep messages by their own rules.
- **E-mail** goes to your server without a sign-in, encrypted only when you tick TLS.
- **Turn it off** by turning off the channels on the Alerts tab, or by removing the scheduled task.

## The update check

Shortly after PatchVice opens (at most once in 4 hours), and then every 6 hours while it stays open, PatchVice asks GitHub for the latest release of `Baldissera88/PatchVice`. It is one request, like a browser would make, so GitHub sees the address of the PC and the version of PatchVice in the request. PatchVice sends no name and no identifier. It does not ask as SYSTEM, in Windows PE, during Windows setup or the Enrollment Status Page, or while a task sequence runs. The command line never asks, and the demo does not ask at all.

Turn it off in Settings > Updates, or for everyone with the policy `DisableUpdateCheck = 1` under `HKLM\SOFTWARE\Policies\PatchVice`.

## Anonymous usage data

Off until you turn it on. PatchVice asks once, with a bar on the start page: **Turn on**, **No thanks** or **What is sent**. You can change the answer at any time under **Settings > Privacy**.

- **What is sent**, once a day for each finished day PatchVice was used: the PatchVice version, the Windows build and version, the .NET release, the theme, the language of Windows, MSI or exe, which pages were opened and which features were used and how often (for example scan, install, report export, sign-in, publish, Fleet read, palette), and, after a crash, the type of the error and the names of the PatchVice functions it went through, not its message.
- **What is never sent:** the name of a computer, user, domain or tenant, a serial number, a model, an update name, a path, a file name, a BIOS password, an address or a line of a log. A message can only hold names from a fixed list, and every value is cut down to letters, digits and a few signs before it is sent.
- **The install ID** is a random number made when you turn usage data on. It is not made from anything on the PC and is deleted when you turn usage data off.
- **Where it goes:** Azure Application Insights of the author, over HTTPS. Every message sets the address of the PC to `0.0.0.0`, so the service does not keep it.
- **Only the PatchVice window** sends. The command line never counts and never sends, and nothing is sent from the demo, from a screenshot run, as SYSTEM, in Windows PE, during Windows setup or the Enrollment Status Page, or while a task sequence runs.
- **See it yourself:** Settings > Privacy > **What is sent** shows the next message exactly as it is sent.
- **Turn it off for an organization** with the policy **Turn off usage data** (`policy/PatchVice.admx`), the DWORD `DisableUsageData = 1` under `HKLM\SOFTWARE\Policies\PatchVice`. PatchVice then counts nothing, sends nothing, does not ask, and the user cannot turn it on.
- **Delete what was kept:** turning usage data off deletes the install ID and the counts on the PC. Data that was already sent holds no name, so it cannot be tied to a person or a PC.

## Everything on a PC

To remove what PatchVice keeps on a PC, close PatchVice, uninstall it (or delete `PatchVice.exe`) and delete:

```powershell
Remove-Item -Recurse -Force "$env:ProgramData\PatchVice"
Remove-Item -Recurse -Force "$env:LOCALAPPDATA\PatchVice"
Remove-Item -Recurse -Force 'HKCU:\Software\PatchVice'
```

The first removes the logs, the history, the cache and the downloads. The second removes the sign-in, the Fleet cache, the packages and the updates. The third removes the settings and the usage data choice. What was installed on the PC, and what was published to Intune, is not undone by this.

## Who can read what

- **The logs and the history** in `%ProgramData%\PatchVice` can be read by the users of the PC. They hold the computer name and what was installed, but no password. Collect them as you collect other logs if your records require it.
- **The cache and downloads** can be used only by SYSTEM and Administrators when PatchVice ran as administrator.
- **The sign-in** is in the user's own profile, encrypted with DPAPI for that Windows user, so another user on the PC cannot read it, but whoever runs code as that user can use it.
- **Intune** is read with the account that signed in. What that account may read is set in Entra ID and Intune.

## Questions

Write to dbal.itx@gmail.com. Please do not send computer names, serial numbers or log lines in the first mail.
