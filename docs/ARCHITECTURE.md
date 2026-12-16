# PatchVice architecture

PatchVice finds and installs BIOS, driver, firmware and vendor software updates for Dell, HP and Lenovo PCs, from the vendors' own catalogs, and helps an administrator roll them out with Intune and Configuration Manager. It is a Vice-family app: one portable exe and an MSI, C# 5 on .NET Framework 4.5 (in Windows), built with Mono `mcs` and `wixl`, the same shell, themes, updater, Help and Settings as PatchVice and TrackVice.

## Goals

1. One tool for all three vendors, with the same answer on every PC: what is installed, what is newer, why, and how big.
2. Safe installs: verified downloads (SHA256, else MD5 from a signed catalog), BIOS last, AC power and BitLocker handled, exit codes understood, a log for every step.
3. Useful for both a supporter at one PC and an administrator of a fleet.
4. No dependencies: no Dell Command Update, HP Image Assistant or Lenovo System Update needed.

## Sources

| Vendor | Catalog | Device id | Signed |
|---|---|---|---|
| Dell | `https://downloads.dell.com/catalog/CatalogIndexPC.cab` → the model's `.cab` (fallback `CatalogPC.cab`) | `Win32_ComputerSystem.SystemSKUNumber` (4 hex) | Authenticode on the cab |
| HP | `https://hpia.hpcloud.hp.com/ref/<platform>/<platform>_64_<11.0\|10.0>.<osver>.cab` (fallback list `ref/platformList.cab`) | `Win32_BaseBoard.Product` (4 hex) | Authenticode on the cab |
| Lenovo | `https://download.lenovo.com/catalog/<MTM>_Win11.xml` (fallback `_Win10`) → package XML per update | first 4 characters of `Win32_ComputerSystem.Model` | SHA256 in each package XML |

Driver packs for OS deployment: Dell `catalog/DriverPackCatalog.cab`, HP `hpia.hpcloud.hp.com/downloads/driverpackcatalog/HPClientDriverPackCatalog.cab`, Lenovo `download.lenovo.com/cdrt/td/catalogv2.xml`.

Administrators can point each vendor to an internal mirror with a policy (`DellCatalogUrl`, `HpCatalogUrl`, `LenovoCatalogUrl`).

## Layers

```
UI (pages)              Home · Updates · Drivers · Software · History · Fleet · Packages · Settings · Help
  │
Engine facade           Scanner (inventory + catalogs → findings)  ·  Installer (plan → outcomes)
  │
Vendor engines          DellCatalog · HpCatalog · LenovoCatalog   (IVendorCatalog)
Device                  Inventory (WMI, registry) · Power · BitLocker
Network                 CatalogSource (https allow-list, cache, cab extract, Authenticode) · Downloader
Admin                   IntuneFleet · DriverApprovals (WUfB driver profiles) · BiosPackage (Win32 app) · DriverPacks · Scripts
Shared (from PatchVice)  Graph · BrowserSignIn · Account · IntuneWin · IntunePublisher · Json · NetSafety · Updater · Telemetry
```

The contract is `src/PatchModel.cs` and `src/Versions.cs`. Vendor engines are pure: XML in, findings out, so each has fixture tests that run on Linux.

## Flow

1. **Scan**: `Inventory.Read()` → `DeviceInfo` (model, ids, BIOS, Windows, drivers from `Win32_PnPSignedDriver`, apps from the uninstall keys, power, BitLocker).
2. **Catalog**: the engine for the vendor loads its catalog through `ICatalogSource` (cache 24 h in `%ProgramData%\PatchVice\Cache`, signature checked).
3. **Evaluate**: one `UpdateFinding` per update for the model: `Available`, `UpToDate`, `NotApplicable` or `Unknown`, with a plain-words reason. Drivers match by hardware id, then compare the driver version (date as tie-break where the vendor gives no version).
4. **Install**: the plan orders drivers, firmware, software, docks, then BIOS. Before a BIOS: AC power required, BitLocker suspended for one reboot, BIOS password passed when given (never stored). Each download is verified before it runs. Exit codes map to success, reboot needed, not applicable or failure. Everything is written to `%ProgramData%\PatchVice\Logs` and the history.
5. **Report**: HTML and CSV, Copy for ticket, logs open in LogVice.

## Command line (for Intune and ConfigMgr)

```
PatchVice.exe /scan [/json <file>] [/kind bios,driver,firmware,software,dock]
PatchVice.exe /install [/kind ...] [/severity critical|recommended|all] [/noreboot] [/biospassword-file <file>] [/log <file>]
PatchVice.exe /detect            exit 1 when updates of the chosen kinds are available (Intune remediation detection)
```

Exit codes: 0 done, 1 updates found (detect), 3010 reboot needed, 2 failed, 4 not supported.

## Administrators

- **Fleet** (Graph, read only by default): Windows devices by vendor and model, with the BIOS version from `hardwareInformation`, against the newest BIOS in the vendor catalog.
- **Driver approvals**: Windows Update for Business driver and firmware profiles (`deviceManagement/windowsDriverUpdateProfiles`, beta): see inventories, approve, decline or suspend.
- **Packages**: a BIOS update as an Intune Win32 app (install script that suspends BitLocker and maps exit codes, BIOS version detection, model requirement), published with the PatchVice publisher; a driver pack for ConfigMgr OSD with an import script; Intune remediation scripts that run `PatchVice.exe /detect` and `/install`.
- **Policies** (ADMX): `ReadOnly`, `DisableBiosUpdates`, `AllowedKinds`, `RequireAcPower`, catalog mirror URLs, `DisableUsageData`, `DisableUpdateCheck`.

## Safety rules

- https only, to an allow-list of vendor hosts (plus mirror hosts from policy).
- Never run a download whose hash does not match. A catalog cab whose signature fails is refused.
- BIOS updates never start on battery, and never without a clear confirmation in the window.
- BIOS passwords are read from a file or typed, kept in memory only, and never logged.
- Read only mode (policy) hides every install.

## Decisions from the architecture review

- Driver updates compare `CatalogUpdate.CompareVersion` (the per-device driver version: Dell `vendorVersion`, Lenovo `_Driver/Version`, HP CVA) with the installed driver, never the package version. `Version` is for display.
- Hardware ids come from `Win32_PnPEntity` (HardwareID and CompatibleID arrays). Matches are ranked: exact/REV 4, SUBSYS 3, VEN&DEV 2, compatible id 1, on `&` boundaries. An inbox Microsoft driver is never "an older Intel driver": versions are compared only when the provider matches or the vendor names the device.
- `Versions.TryCompare` returns null for an empty version or versions of different forms; that gives `Unknown`, never `Available`.
- Lenovo BIOS and detection use `DetectInstall`/`Dependencies` rules (`_Bios` level wildcards, `_EmbeddedControllerVersion`, `_Driver`, `_PnPID`, `_FileVersion`, `_FileExists`, `_RegistryKey(Value)`, `_OS`, `_CPUAddressWidth`, `And`/`Not`), through `IDeviceProbe`.
- Cache and download folders are ACL'd to SYSTEM and Administrators; a file is hashed again right before it runs.
- Generated scripts use `%SystemRoot%\Sysnative` when run 32-bit; uninstall keys are read in both registry views; the exe is AnyCPU.
- Exit codes: Dell DUP 0 ok, 1 failed, 2 reboot, 3 soft dependency (not applicable), 4 hard dependency, 5 qualification (not applicable), 6 rebooting now (stop the queue), 7 password. HP 0, 3010/1641 reboot, 273/282 BIOS states. Lenovo `rc` list; reboot type 1 = package reboots (run last), 3 required, 4 shutdown, 5 delayed.
- ARM64 is a device property; packages with another architecture are NotApplicable.
- A pending reboot stops an install; BIOS needs AC power and at least 30 % battery; BitLocker is suspended with reboot count 2 for BIOS.
