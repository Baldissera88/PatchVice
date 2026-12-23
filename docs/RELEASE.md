# Releasing PatchVice

How a release is made, on the author's Windows PC. `release.ps1` does the build, signing, hashes, tag and GitHub release in one run. Nothing here signs or publishes anything by itself: the certificate stays on that PC, and `-Publish` is always given by hand. The [Build workflow](../.github/workflows/build.yml) only builds and tests on every push and pull request; it makes no release.

## What you need

- Windows with .NET Framework 4.5 or later. `build.ps1` uses the C# compiler that ships with it.
- Git and the [GitHub CLI](https://cli.github.com/) (`gh auth login` once).
- For the MSI: [WiX Toolset 3](https://github.com/wixtoolset/wix3/releases) (3.14), or Linux/WSL with Mono and msitools for `package.sh`. See step 6.
- For signing: `signtool.exe` from the Windows SDK, and a code signing certificate or an Azure Trusted Signing account. See step 5. Signing is optional.
- To check a build before you push: Mono and msitools (with `wixl`) for `build.sh`, `package.sh` and `tests/run.sh`.
- A Windows PC for the manual checks below. The pages are not tested by the test run, only the engines are.
- A test tenant with an Intune role that can create apps and read devices, for the Fleet and Packages checks. Use a tenant that is not in production.
- For winget: `wingetcreate` (`winget install wingetcreate`), and Linux/WSL with msitools for `winget/manifests.sh`. See step 9.

## Steps

1. **Bump the version.** On a clean `main`:

   ```powershell
   .\bump.ps1 1.1.0
   ```

   or `./bump.sh 1.1.0` on Linux. It writes the version to `PatchVice.wxs` with a new product code (the upgrade code stays, so the MSI upgrades the old version) and to `src/AssemblyInfo.cs`. In `README.md` it sets the version badge, the uninstall command and the detection product code. In `CHANGELOG.md` it adds a row to the At a glance table, a dated section with the product code, and the product code in the install table at the end. It refuses a version that is not higher than the current one.

2. **Write the changelog.** Fill in the new section in `CHANGELOG.md` in the same style as the others: one short sentence on the release, then New, Changed and Fixed. Write the highlights in the At a glance row too. This text is what users read, and PatchVice shows it under What's new. It is also the release notes on GitHub, so keep the markdown simple: headings, bullets, bold, `code`, links with a full web address and small tables. `release.ps1` stops while the section has no items. Update `README.md` (features, policies, the command line) and the pictures if the look changed.

3. **Check the release.** `./release-check.sh` checks that the version is the same in `src/AssemblyInfo.cs`, `PatchVice.wxs` and `README.md`, that the top section of `CHANGELOG.md` is for it, dated and with items, that every picture the documents link is in `docs/images` and shows no Linux path, and that no tracked file has a word that must not be in the repository. With `--no-tests` it skips the build and the tests. The workflow runs it with `--no-tests`.

4. **Build and test.** `./build.sh` must print `EXE_OK`, or `.\build.ps1` on Windows. `./package.sh` builds the exe and the MSI, gives the MSI its long names, makes the policy templates `PatchVice-ADMX-<version>.zip` with `./admx-pack.sh` (the GPO and the Intune copy, checked), writes `SHA256SUMS.txt` with `./sums.sh` and must print `PACKAGE_OK`. `./tests/run.sh` must end with `ALL TESTS PASSED`. Go through the checklist below for anything that changed. Then commit and push:

   ```powershell
   git commit -am "PatchVice 1.1.0"
   git push
   ```

   The workflow runs on the push, builds and tests, and keeps `PatchVice.exe`, `PatchVice.msi` and `SHA256SUMS.txt` as an artifact of the run. Check that it is green before you release. Do not make the tag yourself: `release.ps1` does.

5. **Build and sign.** On Windows, in a clean checkout of the pushed commit, look first at what would happen. `-WhatIf` runs every check and changes nothing:

   ```powershell
   .\release.ps1 -WhatIf
   ```

   It stops when the tree has changes, when `PatchVice.wxs`, `src/AssemblyInfo.cs`, the top of `CHANGELOG.md` and the version badge of `README.md` give different versions, or when the tag `v<version>` already exists on origin. Then run it without `-WhatIf` to build and hash only, or with `-Publish` to release (step 8). Add one of these to sign:

   | Signing | Parameters |
   |---|---|
   | Certificate in the store, or on a token | `-Thumbprint <thumbprint>` |
   | Certificate in a .pfx file | `-PfxPath <file> -PfxPassword (Read-Host -AsSecureString)` |
   | Azure Trusted Signing | `-TrustedSigningMetadata <metadata.json>` |
   | No signing | nothing |

   With a .pfx file, `signtool.exe` gets the password on its command line, where every process on the PC can read it while it signs. Prefer a certificate in the store or on a token, or Trusted Signing, and never keep a .pfx, a key or a `metadata.json` in the repository folder.

   It signs `PatchVice.exe` first and builds the MSI around the signed exe, then signs the MSI. Every signature uses SHA-256 and an RFC 3161 time stamp (`-TimestampUrl`, by default `http://timestamp.acs.microsoft.com` for Trusted Signing and `http://timestamp.digicert.com` for a certificate; use the server of your CA). After signing, it checks each file with `signtool verify /pa` and `Get-AuthenticodeSignature`, and stops when a signature is not valid or has no time stamp.

   For Trusted Signing, install the client tools (`winget install -e --id Microsoft.Azure.ArtifactSigningClientTools`), sign in with `az login`, and write a `metadata.json`:

   ```json
   {
     "Endpoint": "https://weu.codesigning.azure.net",
     "CodeSigningAccountName": "<account>",
     "CertificateProfileName": "<certificate profile>"
   }
   ```

   The endpoint must be the region of the account. A wrong region gives 403 Forbidden. If the tools are not found, give the path of the x64 `Azure.CodeSigning.Dlib.dll` with `-TrustedSigningDlib`. Unsigned files work the same, but SmartScreen warns on them.

6. **The MSI.** `PatchVice.wxs` is plain WiX 3 source, so there are two ways:

   - **WiX Toolset 3 on Windows.** `release.ps1` runs `candle.exe -arch x64` and `light.exe` itself, after signing the exe. `.\build.ps1 -Msi` does the same without signing.
   - **Linux or WSL with `package.sh`.** Build it from the same commit, then give it to `release.ps1`:

     ```sh
     ./package.sh
     ```

     ```powershell
     .\release.ps1 -MsiPath \\wsl$\Ubuntu\home\<you>\PatchVice\PatchVice.msi -Publish
     ```

     `release.ps1` checks that its version and product code match `PatchVice.wxs`. The exe inside this MSI is the one Mono built, and it is not signed here; only the MSI itself is signed.

   Check the MSI on a test device: install, upgrade over the previous version with PatchVice running, uninstall.

7. **Hashes and notes.** `release.ps1` writes `out\release\<version>\SHA256SUMS.txt` and `out\release\<version>\release-notes.md`: the top section of `CHANGELOG.md`, a table of the files with their SHA-256, and the install and uninstall commands. Read the notes before you publish.

   `SHA256SUMS.txt` has one `<hash>  <file>` line, as `sha256sum` writes it, for `PatchVice.msi`, `PatchVice.exe`, `PatchViceSvc.exe` and `PatchVice-ADMX-<version>.zip`. PatchVice installs an update from Help > Check for updates only when the downloaded file has the hash this file gives. A release without it is only offered as a download.

8. **The GitHub release.** Run `release.ps1` with `-Publish` (and `-Prerelease` for a pre-release, with the same signing parameters as in step 5):

   ```powershell
   .\release.ps1 -Publish
   ```

   It builds and signs again, so the hashes in the notes are those of the uploaded files. It makes the tag `v<version>` on the pushed commit, pushes it, and creates the release "PatchVice <version>" with `PatchVice.exe`, `PatchViceSvc.exe`, `PatchVice.msi`, `PatchVice-ADMX-<version>.zip` and `SHA256SUMS.txt`, and the notes of step 7. Check that all files are attached. Then download the files from the release and compare them with `Get-FileHash` and `SHA256SUMS.txt`. Do not mark a normal release as a pre-release: PatchVice asks GitHub for the latest release, which leaves pre-releases out.

   If `gh` fails after the tag was pushed, the script says so. Delete the tag (`git push origin :refs/tags/v<version>` and `git tag -d v<version>`) and run it again.

9. **winget.** After the release is published, with the `PatchVice.msi` of the release, on Linux or WSL:

   ```sh
   winget/manifests.sh 1.1.0 PatchVice.msi out/release/1.1.0/release-notes.md out/winget
   ```

   It writes the version, installer and en-US locale manifests for `DanielBaldissera.PatchVice`, with the MSI's SHA-256 and the product code. Check them on a test device, then on Windows open [Baldissera88/winget-pkgs](https://github.com/Baldissera88/winget-pkgs), select **Sync fork**, and submit:

   ```powershell
   wingetcreate submit --no-open .\out\winget\manifests\d\DanielBaldissera\PatchVice\1.1.0
   ```

   Do not submit pre-releases.

## Screenshots

The pictures in `README.md`, `CHANGELOG.md` and `docs/` come from the app itself, in the demo, with made-up PCs, tenants and users. Take them again when the look of PatchVice changes, and for every major version, so the version in them is right. Each picture is one command. Copy `PatchVice.exe` to a short path first, so a path that is missed is easy to see, and run it under a virtual screen:

```sh
mkdir -p /tmp/pvs && cp PatchVice.exe /tmp/pvs/PatchVice.exe
xvfb-run -a -s "-screen 0 1600x1000x24" mono /tmp/pvs/PatchVice.exe --demo dell --page home --theme vice --size 1272x773 --shot docs/images/patchvice-home.png
xvfb-run -a -s "-screen 0 1600x1000x24" mono /tmp/pvs/PatchVice.exe --demo dell --page updates --theme vice --size 1272x773 --shot docs/images/patchvice-updates.png
xvfb-run -a -s "-screen 0 1600x1000x24" mono /tmp/pvs/PatchVice.exe --demo dell --page drivers --theme vice --size 1272x773 --shot docs/images/patchvice-drivers.png
xvfb-run -a -s "-screen 0 1600x1000x24" mono /tmp/pvs/PatchVice.exe --demo dell --page history --theme vice --size 1272x773 --shot docs/images/patchvice-history.png
xvfb-run -a -s "-screen 0 1600x1000x24" mono /tmp/pvs/PatchVice.exe --demo dell --page fleet --theme vice --size 1272x973 --shot docs/images/patchvice-fleet.png
xvfb-run -a -s "-screen 0 1600x1000x24" mono /tmp/pvs/PatchVice.exe --demo dell --page packages --select built --theme vice --size 1272x973 --shot docs/images/patchvice-packages.png
xvfb-run -a -s "-screen 0 1600x1000x24" mono /tmp/pvs/PatchVice.exe --demo dell --page updates --select install --theme vice --size 1272x773 --shot docs/images/patchvice-install.png
xvfb-run -a -s "-screen 0 1600x1000x24" mono /tmp/pvs/PatchVice.exe --demo dell --page fleet --select approvals --theme vice --size 1272x973 --shot docs/images/patchvice-approvals.png
```

The other pictures use the same command with these values. The screen must be larger than the picture, for example `-screen 0 1920x1800x24`, or the picture is blank. The picture comes out a little smaller than `--size`.

| Picture | `--demo` | `--page` | `--select` | `--size` |
|---|---|---|---|---|
| `patchvice-smart.png` | dell | smart | | 1280x1500 |
| `patchvice-smart-policy.png` | dell | smart | policy | 1280x773 |
| `patchvice-cantcheck.png` | dell | updates | cantcheck | 1272x773 |
| `patchvice-notice.png` | dell | smart | notice-restart | 1280x800, then cut to the notice |
| `patchvice-compare.png` | dell | compare | | 1272x1380 |
| `patchvice-bios-settings.png` | dell | biossettings | | 1272x773 |
| `patchvice-fleet-smart.png` | dell | fleet | smart | 1340x973 |
| `patchvice-fleet-holds.png` | dell | fleet | holds | 1272x973 |
| `patchvice-fleet-security.png` | dell | fleet | security | 1272x773 |
| `patchvice-smart-rollout.png` | dell | packages | smart-rollout | 1400x900 |
| `patchvice-central-devices.png` | dell | central | devices | 1680x1450 |
| `patchvice-central-approvals.png` | dell | central | approvals | 1420x1150 |
| `patchvice-central-holds.png` | dell | central | holds | 1420x1130 |
| `patchvice-central-settings.png` | dell | central | settings | 1300x1900 |
| `patchvice-central-setup.png` | dell | central | setup | 1300x1380 |
| `patchvice-remote.png` | lenovo | remote | | 1300x1500 |
| `patchvice-central-rollout.png` | dell | central | rollout | 1420x1400 |
| `patchvice-central-alerts.png` | dell | central | alerts | 1300x1265 |
| `patchvice-central-paused.png` | dell | central | paused | 1420x1000 |
| `patchvice-central-guide.png` | dell | central | guide | 1280x800, then cut to the guide |

`--page` is `home`, `updates`, `smart`, `compare`, `drivers`, `biossettings`, `software`, `history`, `fleet`, `central`, `remote`, `packages` or `settings`. `--select` picks a state a page has more than one of: Central has `devices`, `rollout`, `approvals`, `holds`, `settings`, `alerts`, `setup`, `paused` and `guide` (`guide2` to `guide6` for the later steps); Updates has `details`, `all`, `install`, `done` and `cantcheck`; Smart updates has `policy` and `notice-restart`; Fleet has `models`, `approvals`, `automatic`, `busy` and `signedout`; Packages has `bios`, `built`, `publishing`, `published`, `drivers`, `exported`, `scripts` and `scripts-bios`; the Updates and Home pages have `scanning`. The logo, `docs/images/logo.png`, is `PatchVice.ico` at 128 pixels. A run with `--shot` saves nothing to the registry, sends nothing, makes no update check and no sign-in.

Look at every picture before you keep it, and make sure no real name, tenant, user or computer is in it. Remove pictures that no page links to, and check the rest with `release-check.sh`: a picture with a Linux path in its text must be taken again.

## Before a release: checklist

The full test steps for a Windows PC are in [TESTING.md](TESTING.md). This list is the short form. Try these on lab PCs of each make and in a test tenant for the parts the release changes, and at least:

- [ ] A scan on a Dell, an HP and a Lenovo PC: model, BIOS, catalog source and signature line, and a reason for every update.
- [ ] An install of a driver, with the history line and the log, and a file with a wrong hash that is refused.
- [ ] A BIOS update on a PC that can be recovered: AC power and battery rules, the confirmation, BitLocker suspended and on again, the BIOS password, and the new version after the restart.
- [ ] The command line: `/scan`, `/detect`, `/install`, `/dryrun`, `/kind bios`, the JSON report and the exit codes 0, 1, 2, 3010 and 4.
- [ ] The policies `ReadOnly`, `DisableBiosUpdates`, `AllowedKinds`, `RequireAcPower`, the three catalog mirrors, `DisableGraphSignIn`, `DisableUpdateCheck` and `DisableUsageData`.
- [ ] Fleet, Driver approvals and a published BIOS app in a test tenant, and the driver pack and remediation scripts.
- [ ] The central store, approve first, central settings, Remote PC and the Intune ring profiles, when the release changes them (see [TESTING.md](TESTING.md)).
- [ ] The MSI: a clean install, an upgrade over the previous release, and an uninstall.
- [ ] The update from the previous release, once published: Settings > Updates, then Install.
- [ ] Usage data: the question on a fresh profile, **What is sent**, and turning it off.
- [ ] The pictures in `docs/images/` show this version.
- [ ] `./release-check.sh` passes on the commit that is released.
- [ ] Anything that failed is in the changelog or fixed before the release.
