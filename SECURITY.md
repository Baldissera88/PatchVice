# Security

How PatchVice protects a PC, what it runs, and how to report a vulnerability. This page is for administrators who approve software and for people who look for security problems.

**On this page:** [Supported versions](#supported-versions) · [Reporting a vulnerability](#reporting-a-vulnerability) · [What PatchVice runs](#what-patchvice-runs-on-your-pc) · [How downloads are verified](#how-downloads-are-verified) · [Signature checks](#signature-checks-on-catalogs) · [Files](#where-files-are-kept-and-who-can-read-them) · [Passwords and tokens](#passwords-and-tokens) · [The trust model](#the-trust-model) · [The central store](#the-central-store) · [Pause, alerts and reports](#pause-alerts-and-reports) · [Checking a download](#checking-a-download)

## Supported versions

Security fixes go into a new release of the newest version. Older versions do not get fixes of their own.

| Version | Fixes |
|---|---|
| The newest release | Yes |
| Older releases | No: update PatchVice |

PatchVice checks GitHub for a newer version and can install it from Settings > Updates or the banner. Administrators can turn the check off for everyone with a policy, see [Policies](docs/REFERENCE.md#policies).

## Reporting a vulnerability

Please do not open a public issue, discussion or pull request for a vulnerability.

- Report it privately on GitHub: [Report a vulnerability](https://github.com/Baldissera88/PatchVice/security/advisories/new) (the repository's Security tab, private vulnerability reporting).
- Or send an e-mail to dbal.itx@gmail.com.

Say what is affected, the version, and how to reproduce it. Leave out real computer names, serial numbers, tenant names and account names; made-up ones such as CONTOSO and PC-0417 are enough. When it is fixed, the release notes say so.

## What PatchVice runs on your PC

PatchVice is a program that installs software, so what it runs is the main thing to understand.

- **Reading changes nothing.** Home, Updates, Drivers, Software, History, reports and the scan only read this PC (WMI, the registry and the uninstall keys) and download the vendor catalog and the security advisories.
- **An install runs the vendor's own package.** When you choose to install, PatchVice downloads the vendor's file (a Dell Update Package, an HP SoftPaq, a Lenovo package) and starts it with the silent switches the vendor's catalog gives. It runs with the rights of the user who started PatchVice, which must be an administrator, or SYSTEM when Intune or Configuration Manager runs it. PatchVice runs nothing else that it downloaded, apart from two things: its own update from GitHub, and the signed detection programs of Lenovo packages during a scan. The policy `RunVendorDetection` = 0 stops the second. Its checks are in [How PatchVice decides what is new](docs/GUIDE.md#how-patchvice-decides-what-is-new).
- **Tools of Windows.** PatchVice reads a catalog cabinet with `expand.exe` of Windows, and suspends BitLocker with the tools of Windows. Their output is read as text.
- **A BIOS update is the riskiest step**, since a failed one can leave a PC that does not start. PatchVice starts it only on AC power with at least 30 percent battery (unless you allow battery in Settings, and never when a policy requires AC power), only after a clear confirmation in the window, and last. On the command line it must be asked for by name with `/kind bios`.
- **On a schedule only when you set it up.** The MSI installs PatchVice Service, and Smart updates (off until you turn it on) runs PatchVice on a schedule, as the local system. Intune remediations and Configuration Manager can run it too.
- **Policies limit it.** `ReadOnly`, `DisableBiosUpdates`, `AllowedKinds` and `RequireAcPower` under `HKLM\SOFTWARE\Policies\PatchVice` are enforced in the window and on the command line. `DisableGraphSignIn` turns off the pages for administrators.

## How downloads are verified

- **https only, to an allow-list.** Catalogs and files come over https on the default port, without a user name in the address, from the hosts of the three makers (`downloads.dell.com`, `dl.dell.com`, `hpia.hpcloud.hp.com`, `ftp.hp.com`, `ftp.ext.hp.com` and `download.lenovo.com`) and from the hosts of a mirror set with a policy. Every redirect is checked again against the same list, and one that leads anywhere else is refused.
- **Every file is hashed.** The file is compared with the SHA-256 in the vendor's catalog. Where the vendor gives only an MD5, it is used when the catalog itself is signed. A file whose hash does not match is deleted and never run. The hash is checked again right before the file runs, so a file that was swapped on disk in between is not run.
- **A file with no hash is not run.** When the catalog gives no checksum for a file, PatchVice refuses to run it.
- **Size limits.** A catalog, and a download that is larger than the size the catalog gives plus a small margin, is refused, so a wrong address cannot fill the disk.
- **Passwords never reach the log.** A BIOS password is masked in every logged command line, and a password with a quote or a control character is refused instead of being passed on.

## Signature checks on catalogs

- **Dell and HP catalogs are cabinet files signed with Authenticode.** PatchVice checks the signature of the cab before it reads it. The signer has to be the maker of the PC. A catalog whose signature fails is refused and removed from the cache. Because those catalogs are signed, the hashes inside them can be trusted.
- **Lenovo catalogs are plain XML over https.** The trust is in https to `download.lenovo.com` and in the SHA-256 in each package XML.
- **A mirror may serve an unsigned cab**, since the mirror is your own copy and you choose it. The vendor hosts may never do so. Downloads from a mirror are still checked against the hash in the catalog.

## Where files are kept and who can read them

- `%ProgramData%\PatchVice` holds the catalog cache, the downloads, the logs and the history. The cache and downloads folders are set, when PatchVice runs as administrator, so only SYSTEM and Administrators can use them, so a standard user cannot swap a file that an administrator or SYSTEM is about to run. The logs can be read by users. A user without administrator rights gets a cache folder under their own profile.
- Settings are in `HKCU\Software\PatchVice` for the user. They hold no password.
- The tray icon and PatchVice Service talk over a named pipe that only signed-in users and administrators can open.
- Packages built on the Packages page go to a work folder under the user's profile (`%LOCALAPPDATA%\PatchVice\Packages` by default).

## Passwords and tokens

- **BIOS passwords are never stored.** The password is typed in the window, or read from the file you name for the run, and is held in memory for that one update. It is not written to the settings, the history or the log. A password file on disk is yours to protect: keep it where only the account that runs PatchVice can read it, and delete it after the run. For Dell it is a plain text file, for HP the `.bin` file that HP's password tool makes.
- **The sign-in to Intune uses your browser.** PatchVice never sees your Entra ID password. It gets tokens for delegated permissions only, listed in [Microsoft Graph permissions](docs/REFERENCE.md#microsoft-graph-permissions). Tokens go only to `graph.microsoft.com` and `login.microsoftonline.com`, and, for an Azure central store, to your own `<account>.blob.core.windows.net`, over https. The upload of a BIOS app goes to the address Intune gives in Azure Blob Storage, and no token is sent there. The refresh token is kept only if you choose to stay signed in, encrypted with DPAPI for your Windows user.
- **Publishing needs your say.** Nothing is created in Intune until you press Publish, and an assignment is made only if you ask for it.

## The trust model

What PatchVice keeps and sends is in [PRIVACY.md](PRIVACY.md).

- **The vendor is trusted for what it publishes.** If a maker publishes a bad update with a correct hash in a signed catalog, PatchVice installs it when you choose to. PatchVice checks that the file is the one the catalog names, and that the catalog is the vendor's, not that the update is good. Test BIOS and driver updates on a pilot group first, see [Deploy](docs/DEPLOY.md).
- **Your PC is trusted.** Whoever runs code as an administrator on the PC can make PatchVice install what they want. Keep an administrator's PC as one.
- **What is read is data.** Catalogs, the release notes from GitHub and the output of tools are read as text and are never run. Names and texts are cleaned and cut before they are shown.
- **CSV and HTML are made safe.** A CSV cell that starts with `=`, `+`, `-` or `@` gets a leading apostrophe, so a spreadsheet does not run it as a formula. The HTML report holds no script.
- **Updates of PatchVice are checked.** PatchVice downloads only from GitHub's own hosts, over https, follows redirects only to those hosts, and compares the MSI or exe with the SHA-256 in `SHA256SUMS.txt` of the same release, or the one GitHub gives for the file, after the download and again just before it runs. It does not offer pre-releases or drafts. It does not check, install or send usage data as SYSTEM, in Windows PE, during Windows setup or the Enrollment Status Page, or while a task sequence runs.
- **GitHub is trusted for PatchVice's own updates.** `SHA256SUMS.txt` comes from the same release as the files, so it shows that a download is complete and unchanged on the way, not who made the release.

What remains open, by design: the exe and MSI are not code signed (see the [Roadmap](ROADMAP.md)), so SmartScreen warns and AppLocker or WDAC need your own certificate; someone who controls the GitHub release can hold back a newer release or publish a file with a matching `SHA256SUMS.txt`; a BIOS password in a file is only as safe as that file; and the vendors are trusted for their own updates.

## The central store

The central store is a file share or an Azure storage account that you own. **The store enforces who may do what, not PatchVice.** The page only offers what your role allows.

- **Three groups.** Admins change settings, approvals and holds, and can remove reports. Operators change approvals and holds. Readers read. Keep the Admins group small: the settings can turn Smart updates on and shorten restart deadlines. Whoever owns the storage account or the file server can do all of this too.
- **The PCs** can write their report and read the lists and settings. They cannot change an approval, a hold or a setting. On a share they use their computer account, and a PC can replace only its own report. In Azure they use two keys (SAS) in policy values, see below.
- **Every user of a PC can read the keys of the PCs.** Policy values are readable by all users. So any user of a PC can read the approval, hold and settings files, and can write a false report. That is why the keys have minimal rights (one only creates and writes in the reports container, one only reads the other two) and why reports are only information.
- **On a share,** another domain computer could create a report file under a PC's name first. That PC's report is then blocked until an administrator removes the file.
- **Reports are information, not proof.** Someone with the report key can write a report under any computer name. So nothing is installed because of a report. A person approves. A false report of failures can at most cause a hold, which stops an install.
- **What a stolen key allows:** writing false or many reports, and reading the approval list, holds and settings, until the end date. Nothing more.
- **How to end a key:** rotate the access key `key1` of the storage account, run the set-up script again and set the new values on the PCs. Deleting the access rule alone is not enough if you run the script again, because it makes the rule again under the same name.
- **The set-up scripts** are made by PatchVice and never run by it. Read them first and try them with `-WhatIf`. The values file they write holds the keys: keep it for administrators only.
- **The approve first and hold lists only ever stop or allow.** An approval cannot make an update install that Smart updates would not install anyway. An approval list that cannot be read and has no young copy approves nothing. Holds from a saved copy stay until the list can be read again, and holds from the central settings never remove a local hold.
- **Central settings** can change only a fixed list of Smart updates settings. They cannot point a PC to another catalog, list or store, and they are ignored when a Smart updates settings policy is set. A PC that cannot read them and has no young copy only reports.
- **Remote PC and Check now** use the administrative share, so they need an administrator of the other PC. Check now writes an empty file, whose content is never read.

The central store is **Beta**: it has not yet been run against real Azure, Entra, Intune or file server systems. Check the rights on your own store before you rely on them.

## Pause, alerts and reports

- **The pause** is part of the hold list, so whoever may change holds may pause: admins and operators. It can only block. It makes nothing install and restarts nothing. A hold list with a pause that cannot be read is not used, and the PC keeps its last good copy.
- **Administrator PCs with 1.5** remove the pause when they save holds. Update them first.
- **The webhook address** of Teams is a secret: anyone who has it can post in the channel. PatchVice keeps it encrypted for one Windows account, shows only the server name and does not write it to a log. It takes only https addresses with a DNS name, and follows no redirect.
- **Text from reports is data.** In messages and in the customer report it is cleaned or encoded, so what a PC wrote does not become a link, a mention or a script. A false report can put a wrong line in a message or a report.
- **E-mail** is sent without a sign-in. Use a relay in your network that accepts mail only from the hosts you choose.
- **The alert task** only reads the store. Run it with an account that has the Reader role where you can.
- **The scripts** of the set-up and of the alert task are made by PatchVice and never run by it.

These parts are **Beta** too: they have not yet been run against a real Teams channel or mail server, and the pause has not been tried on real PCs.

## Checking a download

Each release has `SHA256SUMS.txt`, with one `<hash>  <file>` line for each of the other files. Download it from the [release page](https://github.com/Baldissera88/PatchVice/releases/latest) with the file, then compare.

In PowerShell:

```powershell
$want = (Select-String -Path .\SHA256SUMS.txt -Pattern '  PatchVice\.msi$').Line.Split(' ')[0]
$have = (Get-FileHash -Path .\PatchVice.msi -Algorithm SHA256).Hash
if ($have -eq $want) { 'OK' } else { 'The hash does not match. Do not run this file.' }
```

On Linux or macOS, in the folder with the downloads:

```sh
sha256sum --check --ignore-missing SHA256SUMS.txt
```

The files are not code signed, so the file properties show no publisher and SmartScreen warns on the first start.
