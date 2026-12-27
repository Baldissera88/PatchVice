# Roadmap

What is planned for the next versions of PatchVice. What each version brought is in the [changelog](CHANGELOG.md).

The order is not a promise. Wishes are welcome in [Discussions](https://github.com/Baldissera88/PatchVice/discussions) or as an issue on GitHub.

## First

### A round on real systems

- Run the lists in [docs/TESTING.md](docs/TESTING.md) against real Dell and HP PCs, a storage account, Entra sign-in, an Intune tenant, a file share, a Teams channel and a mail server, and fix what they find. Parts that pass lose the label [Beta](README.md#how-mature-is-it).

### Signed exe and MSI

Today SmartScreen says "Unknown publisher" on a downloaded PatchVice.msi, and AppLocker or WDAC need your own certificate.

- Sign PatchVice.exe and PatchVice.msi with SignPath, with a timestamp, from the GitHub workflow.
- The updater checks the signature of a downloaded file as well as its checksum.

## Updates for a PC

### Software updates with winget

PatchVice updates the software that the PC maker provides. Browsers, runtimes and tools are not covered.

- Show updates from winget next to the vendor software, with the same reasons, the same checks and the same history.
- Respect `AllowedKinds` and read only mode like every other kind.

### Notice of critical updates

- Tell the user with a Windows notification when something critical is new, also when Smart updates are off.
- Settings and a policy for who is told. Nothing is installed without the person choosing it.

### Microsoft Surface

- Find Surface firmware and driver updates from Microsoft's own sources, with the same states, reasons and checks.

### Better dock detection

- Find more docks and their firmware, and say which dock is attached, so an update is not offered for a dock that is not there.

### Firmware of parts the PC maker does not cover

- Firmware for retail SSDs, docks and monitors that are not in the catalog of the PC maker, with the same checks as other updates.

### Offline and air-gapped catalog bundle

For PCs that cannot reach the vendors, even through a mirror.

- Export the catalogs and the files for chosen models into one folder or share, with their hashes.
- Point PatchVice to that folder, and scan and install from it, with the same checks as from the internet.

## Rings, restarts and people

### Rings by model and BIOS in Fleet

Groups in the central settings can set a ring for chosen PCs. What is left:

- Set the ring per model, or per BIOS version, and see which ring each PC is in and what it waits for.
- Show which model has not got a Pilot PC yet.

### Teams presence

- Read the presence of the user from Microsoft Graph (in a call, presenting, do not disturb) as well as the microphone, camera and full-screen checks on the PC.

### Maintenance windows from Intune and ConfigMgr

- Read the maintenance window of the PC from Configuration Manager or Intune, and use it as the restart window.

## Many PCs

### Intune remediation reporting

The Central page shows what each PC installed, what failed and what waits. What is left is the same for remediations:

- A view in Fleet of how remediations ran: how many devices found updates, how many installed them, and which ones failed or are waiting for a restart.

### Report to TrackVice

PCs can write a status report to a store of your own. What is left:

- Send the Smart updates status of a PC to TrackVice, so a new PC shows what was installed and what waits.

### Other Azure clouds

- The central store works in the public Azure cloud only. Add the government and national clouds.

### More for alerts

- Sign in to the mail server.
- Send alerts without a task on an administrator PC, for example from a scheduled job in Azure.

## The Vice family

### Deeper links with TrackVice and LogVice

- From a failed install in History, open the install log in LogVice at the failing line.
- From TrackVice, open PatchVice on the device that is being provisioned, to see which BIOS and driver updates are waiting.
- The check for a new version on the start page, as PatchVice has it, comes to the other Vice apps too.
