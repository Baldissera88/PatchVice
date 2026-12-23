# Roadmap

What is planned for the next versions of PatchVice.

Released in 1.6.0: Pause all updates, a Rollout view of how each update goes out, a report for a customer, alerts to a Teams channel or by e-mail, and a guide that sets up the central store. See CHANGELOG.md and docs/CENTRAL.md.

Released in 1.5.0: a central store (file share or Azure storage) with three roles that the store enforces, the Central page (Devices, Approvals, Holds, Settings, Setup), approve first, central settings for groups of PCs, a status report from every PC, the Remote PC page with Check now, ring settings as Intune policy, CSV export on Updates and 11 new policies. See CHANGELOG.md and docs/CENTRAL.md.

Released in 1.2.0: no unintended restarts. A mode (Off, Report only, On) and a restart rule (Remind or Deadline), a forced restart only outside active hours, after proof that the user was told, not while typing and not in a call (grace 72 hours), one postpone of an hour, a stop for a countdown that is no longer allowed, no Restart now when another user is signed in, vendor restart switches taken out of install commands with script wrappers read first and a restart watch, a check for other update tools (Windows Update drivers, Dell Command Update, HP Support Assistant, HP Image Assistant, Lenovo Vantage, System Update, Thin Installer) shown on the PC, Home, status, the PV1 line and Fleet, and nine new policies. See CHANGELOG.md and docs/SMART-UPDATES.md.

Released in 1.1.0: Smart updates, with rings, one restart window (daily, weekly or monthly), notices and a deadline for the user, a health check after the restart, its own scheduled tasks and local settings, the Fleet view of the status, the rollout files in Packages and 23 policies. See CHANGELOG.md.

Released in 1.0.0: BIOS, driver, firmware, dock and vendor software updates for Dell, HP and Lenovo from the vendors' own catalogs, verified downloads, a safe BIOS install, History, reports, the Fleet view of BIOS versions, driver approvals for Windows Update for Business, a BIOS app for Intune, driver packs for Configuration Manager, remediation scripts, the command line, twelve policies and catalog mirrors. See CHANGELOG.md.

Wishes are welcome: [Discussions](https://github.com/Baldissera88/PatchVice/discussions) or an issue on GitHub. The order below is not a promise.

## 1. Installed version and update check on start, the same in every Vice app

Released in 1.2.4 for PatchVice; the other Vice apps follow. The goal stays: the same for PatchVice, LogVice, TrackVice, PolicyVice, PxeVice, NotifyVice and PackVice, so they look and behave alike.

- The start page shows the installed version (for example "PatchVice 1.2.1"), how it was installed (MSI or portable), and when it last checked for updates.
- When a Vice app opens, it checks GitHub in the background for a newer release. Nothing blocks the start, and nothing is installed without the person choosing it.
- When there is a newer version, the start page shows it with its release notes and an Update button that uses the existing updater (checksum checked, the app closes, installs and starts again).
- `DisableUpdateCheck` (policy) still turns the check off, for example when Intune or ConfigMgr deploys the updates. The start page then says so.
- No network, or GitHub not reachable: a quiet "Could not check for updates" with a Try again link, never an error box.

## 2. Signed exe and MSI

Today SmartScreen says "Unknown publisher" on a downloaded PatchVice.msi, and AppLocker or WDAC need your own certificate.

- Sign PatchVice.exe and PatchVice.msi with SignPath, with a timestamp, from the GitHub workflow.
- The updater checks the signature of a downloaded file as well as its checksum.

## 3. Software updates with winget

PatchVice updates the software that the PC maker provides. Browsers, runtimes and tools are not covered.

- Show updates from winget next to the vendor software, with the same reasons, the same checks and the same history.
- Respect `AllowedKinds` and read only mode like every other kind.

## 4. Offline and air-gapped catalog bundle

For PCs that cannot reach the vendors, even through a mirror.

- Export the catalogs and the files for chosen models into one folder or share, with their hashes.
- Point PatchVice to that folder, and scan and install from it, with the same checks as from the internet.

## 5. Notice of critical updates

- Tell the user with a Windows notification when something critical is new, also when Smart updates are off.
- Settings and a policy for who is told. Nothing is installed without the person choosing it.

## 6. Deeper links with TrackVice and LogVice

- From a failed install in History, open the install log in LogVice at the failing line.
- From TrackVice, open PatchVice on the device that is being provisioned, to see which BIOS and driver updates are waiting.

## 7. BIOS settings, not only updates

- Read and set BIOS settings through the vendors' own interfaces: Dell, HP and Lenovo each have one for settings such as Secure Boot, TPM and boot order.
- A BIOS password is handled the same way as for updates: given for the run, never saved or logged.

## 8. Microsoft Surface

- Find Surface firmware and driver updates from Microsoft's own sources, with the same states, reasons and checks.

## 9. Better dock detection

- Find more docks and their firmware, and say which dock is attached, so an update is not offered for a dock that is not there.

## 10. Intune remediation reporting

The Central page (1.5.0) shows what each PC installed, what failed and what waits. What is left is the same for remediations:

- A view in Fleet of how remediations ran: how many devices found updates, how many installed them, and which ones failed or are waiting for a restart.

## 11. Rings by model and BIOS in Fleet

Groups in the central settings (1.5.0) can set a ring for chosen PCs. What is left:

- Set the ring per model, or per BIOS version, and see which ring each PC is in and what it waits for.
- Show which model has not got a Pilot PC yet.

## 12. Teams presence

- Read the presence of the user from Microsoft Graph (in a call, presenting, do not disturb) as well as the microphone, camera and full-screen checks on the PC.

## 13. Maintenance windows from Intune and ConfigMgr

- Read the maintenance window of the PC from Configuration Manager or Intune, and use it as the restart window.

## 14. Report to TrackVice

PCs can write a status report to a store of your own (1.5.0). What is left:

- Send the Smart updates status of a PC to TrackVice, so a new PC shows what was installed and what waits.

## 15. A round on real systems for 1.5 and 1.6

- Run the lists in [docs/TESTING.md](docs/TESTING.md#12-patchvice-150-on-real-systems) and [for 1.6](docs/TESTING.md#14-patchvice-160-on-real-systems) against a real storage account, Entra sign-in, Intune tenant, file share, Teams channel and mail server, and fix what they find.

## 16. Other Azure clouds

- The central store works in the public Azure cloud only. Add the government and national clouds.

## 17. Firmware of parts the PC maker does not cover

- Firmware for retail SSDs, docks and monitors that are not in the catalog of the PC maker, with the same checks as other updates.

## 18. More for alerts

- Sign in to the mail server.
- Send alerts without a task on an administrator PC, for example from a scheduled job in Azure.
