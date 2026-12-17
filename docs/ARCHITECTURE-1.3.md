# PatchVice 1.3 architecture

1.3 adds six things. Each is a separate part with its own files, tests and docs, built on the existing engines (catalogs, Installer, Smart updates, Fleet, Packages, policies).

## 1. Security advisories (CVE) for BIOS, firmware and drivers

Goal: show which updates fix which vulnerabilities, make them critical, and show the fleet's exposure.

- **Sources** (behind `IAdvisorySource`, each optional, cached like catalogs, https allow-list):
  - Vendor package metadata already loaded: Dell `ImportantInfo`/description text, HP CVA `[US.Enhancements]`/`[US.Fixes]` and the release notes, Lenovo package readme/description. Extract `CVE-\d{4}-\d{4,}` and vendor ids (`DSA-\d{4}-\d+`, `HPSBHF\d+`, `LEN-\d+`).
  - Machine-readable vendor advisories where they exist (CSAF 2.0 feeds, the OASIS standard used by many vendors; check which of Dell, HP, Lenovo and Intel publish CSAF and at which URLs) mapping advisory → affected product/model → fixed version.
  - Severity: CVSS from the advisory when given; else the vendor's own severity.
- **Model**: `Advisory { Id, Vendor, Title, Cves, Cvss, Severity, Url, Published, FixedIn (model ids + version) }`; `UpdateFinding` gains advisories via a side map (do not change existing types' meaning; add `AdvisoryMap` next to scan results).
- **Use**: Updates page and CLI show "Fixes CVE-2026-1234 (high, 8.1)"; severity raised to Critical when CVSS ≥ 7 or the vendor says critical; Smart updates policy `SecurityFixesSkipWait` (default on for CVSS ≥ 9, configurable threshold) lets them skip the ring wait (never the restart rules). Fleet "Security" tab: per advisory, how many PCs still run a version below the fixed one (from the fleet BIOS versions; drivers/firmware only for PCs that report status). Status line PV1 gains `cves=<count of open high/critical>`.

## 2. BIOS settings (read, compare, enforce)

Goal: one policy for Dell, HP and Lenovo BIOS settings through the vendors' official WMI interfaces.

- **Read**: Dell `root\dcim\sysman\biosattributes` (EnumerationAttribute, IntegerAttribute, StringAttribute, PasswordObject), HP `root\HP\InstrumentedBIOS` (HP_BIOSEnumeration, HP_BIOSSetting, HP_BIOSPassword), Lenovo `root\wmi` (Lenovo_BiosSetting, Lenovo_BiosPasswordSettings). Behind `IBiosSettingsProvider` per vendor.
- **Normalized settings** (a mapping table per vendor, data not code where possible): SecureBoot, Tpm, TpmActivation, Virtualization (VT-x/AMD-V), VtD (IOMMU), KernelDmaProtection, BootFromUsb, BootFromNetwork (PXE), WakeOnLan, Thunderbolt security level, AdminPasswordSet (read only), BootOrder (read only in 1.3).
- **Policy** (ADMX `BiosSettings` category): desired value per normalized setting (Not configured / On / Off or a value); `BiosSettingsEnforce` (off = report only, default).
- **Enforce**: Dell `BIOSAttributeInterface.SetAttribute`, HP `HP_BIOSSettingInterface.SetBIOSSetting`, Lenovo `Lenovo_SetBiosSetting` + `Lenovo_SaveBiosSettings`. BIOS admin password: from a file only (like BIOS updates), never stored or logged; without it, settings that need it are reported "needs the BIOS password". Changes take effect at the next restart: they count as restart updates for Smart updates (window, deadline, notices). Never change BootOrder or passwords in 1.3.
- **UI**: new page "BIOS settings" (This PC): each setting with current, desired, status (OK, differs, needs password, not supported on this model). CLI `/biossettings [/json]` and `/biossettings /apply`. Status PV1 `bios=<n differing>`; Fleet column.

## 3. Provisioning mode (Autopilot ESP and OSD task sequences)

Goal: bring BIOS, firmware and drivers current before the user gets the PC.

- `PatchVice.exe /provision [/kind ...] [/nobios] [/log <file>]`: scan, install everything Available (BIOS last, firmware, drivers; software only with /kind software), no Smart updates rules, no notices, no user prompts; pending-restart rule as in 1.2.9 (BIOS/firmware wait unless this run is the first action after boot).
- Exit codes made for the callers: 0 done, 3010 restart needed (ESP: Win32 app return code "soft reboot"; TS: restart step), 1641 when a BIOS/firmware was staged and must restart before more (ESP "hard reboot"), 1 failed (only when something required failed; optional items failing give 0 with a log entry).
- Log as CMTrace to `%ProgramData%\Microsoft\IntuneManagementExtension\Logs\PatchVice-Provision.log` when that folder exists (ESP; LogVice and TrackVice read it), else `%ProgramData%\PatchVice\Logs`; OSD: also `%_SMSTSLogPath%` when set.
- Detects ESP (`defaultuser0` session or `HKLM\SOFTWARE\Microsoft\Windows\Autopilot\EnrollmentStatusTracking` active) and OSD (`Microsoft.SMS.TSEnvironment` COM object) to choose logs and to skip anything that waits for a user.
- Packages page: "Provisioning app for Intune" (Win32 app: install command `PatchVice.exe /provision`, detection script: last provision run recorded in HKLM\SOFTWARE\PatchVice\Provision with result and version, return codes 3010 soft, 1641 hard) and a ConfigMgr task sequence step text.
- Time budget: default 45 minutes (`/timeout`), stops cleanly after the current item.

## 4. Driver rollback

Goal: undo a driver update that caused a problem.

- Before each driver install, record the device's current driver package (INF name in the driver store, version, date, provider) in the history entry (`RollbackInf`).
- Rollback = install that older package for that device with `UpdateDriverForPlugAndPlayDevices(hwnd, hardwareId, oemInfPath, INSTALLFLAG_FORCE)` (newdev.dll), the documented way to force a specific driver; the newer package stays in the store (no deletion in 1.3). Needs admin. Returns restart-needed when Windows says so.
- History page and CLI: "Roll back" on driver entries that have a `RollbackInf` still present in the driver store (`pnputil /enum-drivers` or SetupAPI). CLI `/rollback <history id>`.
- Automatic: when the Smart updates health check holds an update for a broken device and policy `AutoRollback` is on (default off), roll back that device's driver and report it.
- This is the one explicit exception to "never install an older version": only by a person's choice or the AutoRollback policy, and logged as such.

## 5. PatchVice Service

Goal: a professional background part with the tray kept.

- Windows service `PatchViceSvc` ("PatchVice Service"), LocalSystem, automatic (delayed start), installed and controlled by the MSI (`ServiceInstall`/`ServiceControl`: stop and remove on uninstall, stop before file replace and start after on upgrade). Failure actions: restart after 1 min.
- The service hosts the Smart updates schedule (the same rules as the scheduled task today: daily random time, after start + 5 min, every 2 h) and runs each cycle as a child process `PatchVice.exe /agent` from the admin-only shadow copy (existing code), so a service stop never interrupts an install; it waits for nothing.
- The service starts the tray notifier in every interactive session (WTSQueryUserToken + CreateProcessAsUser of the installed exe `/notify`, user's limited token) at session logon/unlock (SERVICE_CONTROL_SESSIONCHANGE) and every minute when none runs in a session (watchdog).
- Talks to the tray and the app over a named pipe `\\.\pipe\PatchVice` (ACL: SYSTEM, Administrators full; Interactive users read/write with only these requests: status, run now (admins), restart choice for the caller's own session). Messages are small JSON with a strict schema; the file-based status and choice files stay as the fallback.
- The scheduled tasks remain for the portable exe and PCs without the service (`/register`); when the service is installed, `/register` removes the tasks.
- Policy `LockTray` (default on when Smart updates are set by policy): the tray menu has no Exit; the watchdog restarts the tray within a minute if a user ends it.

## Safety rules (unchanged and extended)

- No unintended restarts: every restart rule of 1.2 applies to BIOS settings changes and provisioning outside ESP/OSD.
- Never older: unchanged, except explicit rollback.
- Passwords from files only; never stored, logged or sent over the pipe.
- All new network sources https only, allow-listed, cached, signature/hash checked where the source provides it.
- C# 5, .NET Framework 4.5, Mono build, WinPath for paths, no AI mentions, clean PowerShell.

## Decisions from the architecture review

These override the sections above where they differ.

**Advisories**
- Only Intel publishes CSAF (one document per advisory, github.com/intel/security-center/tree/main/advisories); it covers Intel component versions (ME/CSME, graphics, Wi-Fi, Bluetooth drivers), so it maps on the installed driver/firmware version: confidence "Fixes".
- Dell, HP and Lenovo advisories are HTML only: no scraping in 1.3. For them the catalog/CVA/readme text is the source, shown as "mentions CVE-…" (confidence "Mentions"); CVEs in notes of earlier versions or in negative wording are dropped. Dell Criticality and Lenovo Severity are used.
- CVSS from the CVE JSON 5 records (github.com/CVEProject/cvelistV5, the CNA's own score), and CISA KEV (known exploited) as the strongest signal. Both cached, https, allow-listed.
- Catalogs only carry the newest BIOS, so the first fixed version is unknown: PatchVice stores the earliest version seen per CVE and labels fleet exposure as "at most".
- `SecurityFixesSkipWait` defaults Off. When on: KEV or CVSS ≥ threshold (default 9) may skip the ring wait for drivers/firmware; BIOS never skips further than the Early ring; restart rules never change.

**BIOS settings**
- Dell: read `root\dcim\sysman\biosattributes`; `BIOSAttributeInterface.SetAttribute(SecType 1, SecHndCount, SecHandle bytes, Name, Value)`; passwords live in `root\dcim\sysman\wmisecurity`. Status codes 0 ok, 1 failed, 2 invalid, 3 access denied, 4 not supported. Models before ~2018: "not supported".
- Lenovo: probe `Lenovo_WmiOpcodeInterface` (2020+: `WmiOpcodePasswordAdmin:<pw>`, then `SetBiosSetting("Item,Value")`, `SaveBiosSettings()`), else the old form `"Item,Value,pw,ascii,us"` and `SaveBiosSettings("pw,ascii,us")`. String results: Success, Not Supported, Invalid Parameter, Access Denied, System Busy. Names are case-sensitive; cut `CurrentSetting` at `;`; allowed values from `Lenovo_GetBiosSelections`.
- HP: password `"<utf-16/>" + pw`; results 0 ok, 1 not supported, 2 unknown, 3 timeout, 4 failed, 5 invalid, 6 access denied. HP Sure Admin on → "managed by Sure Admin", no change.
- Tpm and TpmActivation are read only; the TPM is never cleared. SecureBoot is enforced only towards On, and only when Windows booted UEFI and CSM/legacy option ROMs are off; else "can't: the PC would not boot". TPM/Secure Boot changes are marked NeedsPresence.
- Every settings change suspends BitLocker (RebootCount 1), and settings are applied only right before a restart PatchVice already makes (restart window, riding along, provisioning), never at install time. Passwords from files only, in-process System.Management, never on a command line.

**Provisioning**
- `/provision` is the only switch; detection only chooses log locations. ESP hints: `EnrollmentStatusTracking\Device\Setup\HasProvisioningCompleted`, FirstSync; OSD: `Microsoft.SMS.TSEnvironment`; refuse in WinPE (`_SMSTSInWinPE`=true, exit 4).
- Return 3010 for everything that needs a restart (ESP batches it to the end of the device phase), BIOS last; no 1641 by default. In a TS also set `SMSTSRebootRequested`.
- Detection is true after any completed pass (done or restart needed); leftovers go to Smart updates. Must be a device-assigned, blocking app in the device phase (documented).
- BitLocker suspend stays (silent encryption may already be on). Default time budget 30 minutes and a size cap; skip what doesn't fit, with a log line.

**Rollback**
- Record `DEVPKEY_Device_DriverInfPath`, `MatchingDeviceId`, version, date, provider, and the store folder via `SetupGetInfDriverStoreLocation` (oemNN numbers get reused). Optionally `pnputil /export-driver` to `%ProgramData%\PatchVice\DriverBackup` (admin-only) with a size cap.
- Roll back with `DiInstallDevice` for the exact device instance using a driver node from `SetupDiBuildDriverInfoList` on the old INF; fallback `DiRollbackDriver` (Device Manager's one-level backup). Not `UpdateDriverForPlugAndPlayDevices` (all matching devices).
- After a rollback, add a local hold so Smart updates doesn't reapply it; warn that new device instances may still pick the newer package. `HistoryEntry.EntryId` (GUID) for `/rollback <id>`.

**Service**
- A separate small `PatchViceSvc.exe` is the service image (PatchVice.exe is never locked by the SCM). wixl authors ServiceInstall/ServiceControl; delayed start and failure actions are set with `ChangeServiceConfig2` by the service at first start (and by a `/serviceconfig` deferred CA if easy). OnStop returns within seconds and never waits for the child agent.
- `CanHandleSessionChangeEvent`; start the tray ~10 s after SessionLogon, skip session 0 and disconnected sessions; `CreateEnvironmentBlock`, `CREATE_UNICODE_ENVIRONMENT`, `winsta0\default`; watchdog finds tray processes per session with `WTSEnumerateProcesses` (not the Local\ mutex).
- Pipe: created by P/Invoke `CreateNamedPipe` with `FILE_FLAG_FIRST_PIPE_INSTANCE` and `PIPE_REJECT_REMOTE_CLIENTS`, ACL denying NETWORK; every message authorized by `GetNamedPipeClientSessionId`/`ProcessId` and `ImpersonateNamedPipeClient` + elevation check for admin requests; clients check the server process is the service (`GetNamedPipeServerProcessId`).
- When the service is installed the scheduled tasks (agent and notices) are removed.
- LockTray: Exit hidden when the policy is on, and by default when Smart updates are set by policy (the owner wants managed PCs locked); the tray is restarted at most 3 times an hour, never during logoff, and not on multi-session hosts (Windows Server / AVD multi-session).

**Contract**: src/Contract13.cs (Advisory, AdvisoryMap, BiosSettingState, RollbackRecord) and `HistoryEntry.EntryId`/`Rollback`. New PV1 fields `cves=`, `bios=` go before `sum=`; the parser ignores unknown keys; the line stays under 2048 characters.

**Build order**: step 1 in parallel: A advisories, B BIOS settings, C rollback, D provisioning, E service/pipe/MSI. Step 2: one agent integrates into SmartPlanner/SmartAgent/ADMX/PV1/Fleet (skip-wait, settings as restart items, AutoRollback, LockTray). Step 3: independent review.
