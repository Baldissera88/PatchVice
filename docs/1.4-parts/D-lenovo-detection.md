# Part D: fewer "Not sure" results for Lenovo

## What was built
1. **Lenovo's detection program** (`<_ExternalDetection>`) is run safely during a scan, like Lenovo System Update does.
2. **Own SSD firmware check** (no program needed): reads the model and firmware of each NVMe/SATA disk and decides for the Lenovo
   "Solid State Drive Firmware" packages. A package for another drive is Not applicable, so the duplicate disappears.
3. **Empty DetectInstall** (patchers): plain words, and a version marker is used when the package gives one.
4. **Policy** `RunVendorDetection`.

## Files
- `src/LenovoExternalDetection.cs`: `IExternalDetector`, `LenovoDetectCommand` (parse/refuse/build arguments), `LenovoExternalDetector` (the checks and the run),
  `LenovoDetectionCache`, `LenovoExternalDetection` (scan scope, factory, return codes). Interfaces for tests: `IDetectionFiles`, `IDetectionSignature`, `IProcessRunner` (existing).
- `src/LenovoExternalDetectionReal.cs`: real download folder + `Downloader`, WinVerifyTrust (`WINTRUST_ACTION_GENERIC_VERIFY_V2`, no UI, whole chain, revocation from cache only).
- `src/StorageFirmware.cs`, `StorageFirmwareModels.cs`, `StorageFirmwareWmi.cs`: `IStorageInfo`, `StorageInfoWmi`, `StorageModels` (extractor), `StorageFirmware.Check`.
- `src/Policy14VendorDetection.cs`: `Policy.RunVendorDetection`.
- Small marked edits (`1.4 D`) in `src/LenovoRules.cs` (new `Evaluate(..., IExternalDetector)` overloads, `_ExternalDetection`, the empty DetectInstall words) and `src/LenovoCatalog.cs`
  (scan scope in `Evaluate`, storage check and patcher marker in `EvaluateOne`, `InstallMarker` captured in `ParsePackage`).
- No edit in `Ui.DeviceUpdateList.cs` or `PatchCli.cs` was needed: "Your drive: ..." is part of the finding's reason, which both already show (details, Copy details, `/scan` text and JSON).

## How the detection program is run (all must hold, else Unsupported with a plain reason)
- Policy `RunVendorDetection` is not 0, and the call is inside `LenovoCatalog.Evaluate` (a scan, also the Smart agent's scan). Nothing runs elsewhere, so an install decision never uses an old answer.
- The command is split with the Windows rules. Refused: `| & > < ^` and backtick, control characters, `%` variables other than `%PACKAGEPATH%`, `..`, a path other than `%PACKAGEPATH%\name.exe` or `name.exe`, Windows tools (cmd, powershell, wscript, ...), arguments that are not plain (letters, digits, `_ . / : = , + -`, backslash).
- The file is one the package XML lists in `Files` (not the main installer) with a size and a SHA256 (or MD5), from the same `https://download.lenovo.com/...` folder as the package XML.
- Download with the existing `Downloader`/`PatchHttp` into `ProgramData\PatchVice\Downloads\LenovoDetect` (admin-only ACL, when elevated) or `%LocalAppData%\PatchVice\Cache\LenovoDetect` (not elevated). Hash checked by the downloader and again by the detector.
- Authenticode valid (whole chain, revocation from the cache; when no revocation list is cached at all (0x80092012/0x80092013) the chain is checked without a revocation answer) and the signer certificate O= or CN= has the word "Lenovo".
- Run without a shell, no window, working directory = its folder, `%PACKAGEPATH%` = that folder, 60 s limit (process tree killed), exit code compared with every `ReturnCode` (also the `rc` attribute; none: 0). In list: installed. Else: not installed.
- Cache: package id + version + boot session + command, cleared when an outermost scan starts.
- Failure text: "Lenovo's detection program could not be checked: not signed by Lenovo." (or: no size, no checksum, not in the package folder, could not be downloaded, does not match Lenovo's checksum, did not start, did not finish in 60 seconds).

## SSD firmware check
- Runs first for Lenovo packages with "Solid State Drive" + "Firmware" in the title, or category Storage with firmware/SSD in the title. Source: `StorageFirmware.Source` (set by the integrator, see hooks). Models are read from the package title, description, rules (hardware ids, command arguments) and, only when those name no drive, the readme (`StorageFirmware.ReadmeSource`).
- Extractor: Samsung (MZ... codes, PM9xx names), SK hynix (HFS... codes, PC/BC names), KIOXIA/Toshiba (KXG/KBG codes, XG/BG names), Micron (MTFD... codes, 4-digit names next to "Micron"), Western Digital (SDDPN codes, SNxxx), Intel/Solidigm (SSDPE codes).
- Not applicable only when sure: no drive of that maker, or the same maker and a different model of the same kind (code against code, name against name). Otherwise Not sure, then Lenovo's detection program decides.
- A matching drive: firmware equal to the package's firmware: Installed; same shape and same leading letters (e.g. GXA7102Q and GXA7301Q): compared; otherwise Not sure. An Available result is never preselected (drive firmware).
- "Your drive: <model>, firmware <rev>." is always added (several drives: "Your drives: ...; ..."). Also in `CatalogUpdate.Extra["YourDrive"]`.

## Policy for the ADMX (integrator)
| Name | Where | Type | Default |
|---|---|---|---|
| `RunVendorDetection` | `HKLM\SOFTWARE\Policies\PatchVice` (and HKCU, as the others) | DWORD 1/0 | 1 (not set = on); 0 = PatchVice never runs a vendor detection program |

Getter: `Policy.RunVendorDetection`. Suggested ADMX text: "Run Lenovo's detection programs. When on (default), PatchVice runs the signed detection program that a Lenovo package lists, only while scanning, after it checks the checksum and that Lenovo signed it, as Lenovo System Update does. When off, those packages show Not sure."

## PV1 / status values
None.

## Integration hooks (integrator must call)
- At startup of the app and of the service/Smart agent, once: `StorageFirmware.Source = new StorageInfoWmi();` and (Windows) `StorageFirmware.ReadmeSource = <fetches CatalogUpdate.ReleaseNotesUrl, https vendor host only, max 256 KB, text>` (optional; without it the XML text alone is used). Without the first line the SSD check is off and the detection program decides.
- Nothing else: `LenovoCatalog.Evaluate` starts the scan scope itself, and `LenovoExternalDetection.For` builds the real detector on Windows. Tests/Mono run nothing (factory null).

## CHANGELOG lines
- Lenovo packages that use their own detection program (the NVMe SSD firmware utility, dock tools and others) are no longer all "Not sure": while scanning, PatchVice runs the small detection program that the package lists, as Lenovo System Update does, but only when it is listed in the package with a size and checksum, comes from the package folder on download.lenovo.com, matches the checksum and is signed by Lenovo. It runs without a window, stops after 60 seconds, and never through a shell. New policy RunVendorDetection (0 turns it off).
- SSD firmware: PatchVice reads the model and firmware of your drives and compares them with the package. An update for a drive that this PC does not have is now "Not for this PC" (so the same utility no longer shows twice), and the details always say "Your drive: model, firmware revision". Drive firmware is never preselected.
- Lenovo patcher packages with no install check now explain what Lenovo System Update does with them and why PatchVice does not install them on its own; when the package gives a version marker (a file or registry version), PatchVice uses it.

## README / GUIDE text
"**Not sure for Lenovo.** Some Lenovo packages have no rule PatchVice can read; they come with a small program of their own. PatchVice runs that program while scanning, the same way Lenovo System Update does, but only after it checks that the package lists it with a checksum, that the file is the one Lenovo published, and that Lenovo signed it. Set the policy RunVendorDetection to 0 to stop this. For SSD firmware PatchVice does not need the program: it reads your drive's model and firmware and shows 'Your drive: ...'. Drive firmware is never installed without you selecting it."

## Real-PC checks (ThinkPad P16s Gen 3, 21KS)
1. `PatchVice /scan` as admin: the two "Lenovo NVMe Solid State Drive Firmware Update Utility" entries: the one for another maker is gone/Not for this PC; the other says "Your drive: <model>, firmware <rev>" and is Installed, Available or has a Lenovo answer (not "does not run vendor programs").
2. Same as a standard user: the program is in `%LocalAppData%\PatchVice\Cache\LenovoDetect`; as admin in `ProgramData\PatchVice\Downloads\LenovoDetect` (check the ACL: SYSTEM and Administrators only).
3. Policy `RunVendorDetection` = 0: Not sure again with "turns this off"; no file downloaded.
4. Offline: the reason says it could not be downloaded; scan still finishes.
5. TrackPoint Quick Menu Assistant Patcher: Not sure with the System Update words.
6. Authenticode: `Get-AuthenticodeSignature` of a downloaded detect program shows a Lenovo signer; check that the signature test passes without internet (revocation fallback).

## Unfinished / notes
- What System Update does with an empty DetectInstall (offers the package whenever its conditions fit) is written from how Lenovo's packages are built; it was not verified on a PC.
- The readme fetch (`ReadmeSource`) is only a hook; no real implementation was wired.
- Real WMI, WinVerifyTrust and the process run cannot be tested on Mono; only their fakes are.
