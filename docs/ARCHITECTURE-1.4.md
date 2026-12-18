# PatchVice 1.4 architecture

Three parts, built in parallel, then one integration pass and an independent review.

## 1. Secure Boot certificates (2023 CA)

Microsoft's 2011 Secure Boot certificates expire in 2026 (KEK CA 2011 and UEFI CA 2011 in June, Windows Production PCA 2011 in October). PCs need the 2023 certificates in KEK and DB and the boot manager signed by Windows UEFI CA 2023; some need an OEM BIOS update first (a KEK signed by the OEM's platform key).

Read (no admin needed for most; never change anything by default):
- `HKLM\SYSTEM\CurrentControlSet\Control\SecureBoot`: `AvailableUpdates` (bitmask; 0x5944 = all steps requested; 0x4004 left = the OEM-signed KEK is not available → usually a BIOS update is needed), `AvailableUpdatesPolicy` (read only, set by Intune/GPO), `HighConfidenceOptOut`.
- `...\SecureBoot\Servicing`: `UEFICA2023Status` (NotStarted, InProgress, Updated), `UEFICA2023Error`, `UEFICA2023ErrorEvent`, `WindowsUEFICA2023Capable` (0 not in DB, 1 in DB, 2 in DB and booting the 2023 boot manager), `BucketHash`, confidence values when present.
- Secure Boot on (`...\SecureBoot\State\UEFISecureBootEnabled`), UEFI boot.
- Optional (admin): UEFI variables db/KEK via `GetFirmwareEnvironmentVariableEx` (needs SeSystemEnvironmentPrivilege) to look for "Windows UEFI CA 2023", "Microsoft UEFI CA 2023", "Microsoft Option ROM UEFI CA 2023", "Microsoft Corporation KEK 2K CA 2023" (search the DER subject strings in the EFI_SIGNATURE_LIST data).
- System event log, provider Microsoft-Windows-TPM-WMI: 1808 (certificates applied), 1801 (available but not applied), 1795/1796 (firmware errors), 1799 (2023 boot manager installed), 1036/1043/1044/1045 (DB updates applied). Read the newest few with EventLogReader.
- Task `\Microsoft\Windows\PI\Secure-Boot-Update` present and enabled.

Result: `SecureBootCertState` with one plain status — Updated, InProgress, NeedsBios (0x4004 / 1795-1796 / OEM KEK missing), NotStarted, TaskMissing, SecureBootOff, NotUefi, Error, Unknown — plus the steps (KEK, DB, boot manager) and the next action in plain words. When NeedsBios and PatchVice has an Available BIOS for this PC, say "Install BIOS x.y, then the certificates can be applied" and treat that BIOS as a security fix for the skip-wait rule (reason "Secure Boot certificates").

Optional action (policy `SecureBootCertUpdate`, default off): when status is NotStarted and nothing is set by Intune/GPO, set `AvailableUpdates` = 0x5944 and start the Secure-Boot-Update task, only as part of a run that ends in a PatchVice restart window (the steps finish over restarts), with BitLocker suspended for one restart as for BIOS. Never touch a PC where `AvailableUpdatesPolicy` is set (Intune/GPO own it) or `HighConfidenceOptOut` is set.

Shown on: Home (a card when not Updated), a "Secure Boot certificates" section on the BIOS settings page, `/secureboot [/json]`, PV1 `sbc=<status code>`, Fleet column + count, remediation script.

## 2. Fleet auto-hold

Goal: an update that fails on Pilot PCs is held for Early and Broad automatically.

- Every PC reports, in PV1, `hf=` (updates that failed to install or failed the health check in the last 14 days) and `hi=` (updates installed in the last 14 days), as `vendor:id` keys (SmartKeys), at most 8 each, newest first, shortened to fit the 2048-character line.
- Fleet computes per update: installed, failed (by ring) → `FleetHoldRules`: hold when failed ≥ `AutoHoldMinFailures` (default 2) and failed / tried ≥ `AutoHoldFailRatePercent` (default 10) within the Pilot and Early rings. Shown on a new Fleet "Holds" tab with the evidence, and the admin can hold, release or pin.
- Distribution, so clients don't need Graph: a **hold feed**: a small JSON file (`PatchVice-holds.json`, schema v1: generated time, holds [{key, reason, until}]) that Fleet writes to a folder or file share, or that `PatchVice.exe /fleetholds /out <file>` writes from an exported Fleet CSV/remediation output so it can be scheduled. Clients read it from the policy `HoldFeed` (https URL or UNC path, cached, max 64 KB, 1000 entries). A feed can only add holds: it can never make anything install sooner. If the feed can't be read, the last good copy is used for 14 days.
- The agent merges feed holds with policy holds and local holds; plan text says "Held by fleet: failed on 3 of 12 Pilot PCs".

## 3. Compare with vendor tools, and switching

- Read what the vendor tool on this PC would install, and show it next to PatchVice's scan on a "Compare" page and with `/compare [/json]`:
  - Dell Command Update: `dcu-cli.exe /scan -report=<folder>` (report XML of applicable updates) when installed.
  - HP Image Assistant: `HPImageAssistant.exe /Operation:Analyze /Action:List /Silent /ReportFolder:<folder>` (JSON/XML report) when present.
  - Lenovo: Thin Installer / System Update search mode where present, else Commercial Vantage / System Update history and logs; plus PatchVice's own Lenovo rules (already the same as System Update).
  - Run their CLI only on request, with a time limit, never their install mode, output into an admin-only temp folder.
- Match items by vendor id/softpaq/release id first, then normalized title + version; show "Both", "Only PatchVice", "Only <vendor tool>", "Different version" and why (PatchVice's never-older rule, detection rules, hidden by policy). Export CSV/HTML for a customer demo.
- Switching: read their settings (DCU `/configure -exportSettings`, Lenovo System Update / Commercial Vantage policy and settings registry, HP Support Assistant presence) and map them to PatchVice Smart settings (schedule, kinds, BIOS on/off) as a suggested Smart settings .reg / policy text. "Turn off the vendor tool's updates" disables only their scheduled tasks/update services (the ones the conflict check already knows), after a confirmation, records exactly what it changed in `%ProgramData%\PatchVice\Switch\changes.json`, and "Undo" restores it. It never uninstalls; it shows the uninstall command. Also `/switch /report` and `/switch /apply /confirm` and `/switch /undo`.

## Safety rules (unchanged)
Never older except rollback; no unintended restarts; feeds and vendor reports are data, never commands; admin-only folders for anything SYSTEM reads; https or UNC only for feeds; plain words.
