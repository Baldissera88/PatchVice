# Roadmap

What is planned for the next versions of PatchVice.

Released in 1.0.0: BIOS, driver, firmware, dock and vendor software updates for Dell, HP and Lenovo from the vendors' own catalogs, verified downloads, a safe BIOS install, History, reports, the Fleet view of BIOS versions, driver approvals for Windows Update for Business, a BIOS app for Intune, driver packs for Configuration Manager, remediation scripts, the command line, twelve policies and catalog mirrors. See CHANGELOG.md.

Wishes are welcome: [Discussions](https://github.com/Baldissera88/PatchVice/discussions) or an issue on GitHub. The order below is not a promise.

## 1. Signed exe and MSI

Today SmartScreen says "Unknown publisher" on a downloaded PatchVice.msi, and AppLocker or WDAC need your own certificate.

- Sign PatchVice.exe and PatchVice.msi with SignPath, with a timestamp, from the GitHub workflow.
- The updater checks the signature of a downloaded file as well as its checksum.

## 2. Software updates with winget

PatchVice updates the software that the PC maker provides. Browsers, runtimes and tools are not covered.

- Show updates from winget next to the vendor software, with the same reasons, the same checks and the same history.
- Respect `AllowedKinds` and read only mode like every other kind.

## 3. Offline and air-gapped catalog bundle

For PCs that cannot reach the vendors, even through a mirror.

- Export the catalogs and the files for chosen models into one folder or share, with their hashes.
- Point PatchVice to that folder, and scan and install from it, with the same checks as from the internet.

## 4. Scheduled scan with notifications

- Scan at a time you choose, and tell the user with a Windows notification when something critical is new.
- Settings and a policy for how often, and for who is told. Nothing is installed without the person choosing it, unless an administrator sets it up with remediation.

## 5. Deeper links with TrackVice and LogVice

- From a failed install in History, open the install log in LogVice at the failing line.
- From TrackVice, open PatchVice on the device that is being provisioned, to see which BIOS and driver updates are waiting.

## 6. BIOS settings, not only updates

- Read and set BIOS settings through the vendors' own interfaces: Dell, HP and Lenovo each have one for settings such as Secure Boot, TPM and boot order.
- A BIOS password is handled the same way as for updates: given for the run, never saved or logged.

## 7. Microsoft Surface

- Find Surface firmware and driver updates from Microsoft's own sources, with the same states, reasons and checks.

## 8. Better dock detection

- Find more docks and their firmware, and say which dock is attached, so an update is not offered for a dock that is not there.

## 9. Intune remediation reporting

- A view in Fleet of how remediations ran: how many devices found updates, how many installed them, and which ones failed or are waiting for a restart.
