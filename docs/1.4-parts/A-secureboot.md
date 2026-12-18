# 1.4 part A: Secure Boot certificates (2023 CA)

Reads the state of the 2023 Secure Boot certificates, says it in plain words, and (policy, default off) starts Windows' own update of them right before a restart that PatchVice makes anyway. It never writes a firmware variable.

## What was built

| File | What |
|---|---|
| `src/SecureBootCert.cs` | The pure part: `SecureBootCertSnapshot` (what was read), `SecureBootCertRules.Evaluate` to `SecureBootCertState` (`Status`, `Steps` KEK/DB/BootManager as Done/Pending/Failed/Unknown, `Text`, `NextAction`, `Details`, `ManagedByPolicy`, `OptedOut`), `WithBios`, `StartBlocker`, `ShowsCard`, `NeedsAttention`, the codes. |
| `src/SecureBootCertEfi.cs` | `EfiSignatureList`: parses EFI_SIGNATURE_LIST (X509 entries, `EFI_CERT_X509_GUID` a5c059a1-94e4-4aa7-87b5-ab155c2bf072, header size, several signatures per list, truncated data) and reads the subject CN with `X509Certificate2`. |
| `src/SecureBootCertSource.cs` | `ISecureBootCertSource` (registry, events, task, firmware variables, admin), `SecureBootCertReader.Read`, `WindowsSecureBootSource` (registry 64-bit view, `EventLogReader` on Microsoft-Windows-TPM-WMI ids 1808/1801/1795/1796/1799/1036/1043/1044/1045, `schtasks /query /tn "\Microsoft\Windows\PI\Secure-Boot-Update" /xml` read only, `GetFirmwareEnvironmentVariableExW` with SeSystemEnvironmentPrivilege switched on only around each call and only for an administrator), `ISecureBootCertWriter` + `WindowsSecureBootWriter` (the only code that writes: `AvailableUpdates` and `schtasks /run`). |
| `src/SecureBootCertService.cs` | `SecureBootCertService.Check(...)`, `AvailableBios(scan)`, `AgentInfo`, `Start`, `StartForAgent`, `Table`, `Json`; `SecureBootStatus` (the code of a run's `SmartStatus`); `SmartSecureBootInfo`. |
| `src/SecureBootCertCli.cs` | `/secureboot [/json [<file>]]`. |
| `src/SecureBootCertDemo.cs` | `DemoSecureBootSource` for `--demo` and `--shot` (a PC that needs a newer BIOS; `Which` = bios, updated, none, prog). |
| `src/Policy14SecureBoot.cs` | `Policy.SecureBootCertCheck`, `Policy.SecureBootCertUpdate`. |
| `src/Ui.SecureBootCert.cs` | The words and colour of the bar, and the background read. |
| `tests/SecureBootCert*Tests.cs`, `tests/fixtures/secureboot/*.txt` | 443 checks; one fixture per status plus the opt-out, policy and disabled-task variants. Signature lists are built in the tests with self-made certificates (hand-written DER) whose CN is the Microsoft name. |

### Status rules (first match wins)

1. Not UEFI: `NotUefi` (legacy BIOS). 2. Secure Boot off: `SecureBootOff`.
3. `Updated`: `UEFICA2023Status` = Updated, or `WindowsUEFICA2023Capable` = 2 with no KEK bit left and Windows not saying InProgress, or the newest of events 1808/1801/1795/1796 is 1808 and the registry says nothing.
4. `NeedsBios`: the KEK is not confirmed in the firmware and (only the KEK bit 0x4 left, that is `AvailableUpdates` 0x4004, or the newest state event, or `UEFICA2023ErrorEvent`, is 1795/1796).
5. `Error`: `UEFICA2023Error` is not 0. 6. `TaskMissing`: task missing or turned off (a task that could not be read does not count).
7. `InProgress`: status InProgress, or `AvailableUpdates` not 0, or Capable = 1. 8. `NotStarted`: some value was read. 9. `Unknown`: nothing at all was read (Windows without the servicing keys, no admin data).

Plain words, for example NeedsBios: "This PC needs a newer BIOS before the 2023 Secure Boot certificates can be added." and, with an Available BIOS in the scan, "Install BIOS 1.18.0, then the certificates can be applied."

### The optional action (policy `SecureBootCertUpdate`, default off)

`SecureBootCertService.Start` writes `AvailableUpdates` = 0x5944 and runs the task only when `StartBlocker` says null: status NotStarted, `AvailableUpdatesPolicy` not present (Intune or a group policy owns it), `HighConfidenceOptOut` 0 or missing, `AvailableUpdates` 0 or missing, the task present and enabled, and an administrator. BitLocker is suspended for one restart first through the existing `IBiosBitLocker` (`BiosSettingsService.BitLockerFactory`); if that fails nothing is written; if the write fails protection is turned on again. It is called only from the Smart agent, right after `EnforceBios` and before `StartRestart` (the restart PatchVice makes), never at install time and never outside a restart. Read only policy, Report only mode and a PC with no restart never reach it.

## Hooks that are already in (small marked edits `1.4 (A)`)

- `src/Ui.PageHome.cs`: a `NoticeBar` (button "BIOS settings") when `ShowsCard` (everything but Updated and a legacy PC), read in the background.
- `src/Ui.PageBiosSettings.cs`: the "Secure Boot certificates" bar (status, text, steps, next step) under the mode bars.
- `src/PatchCli.cs` (`CliMode.SecureBoot`, parse, `/json` to the console, `Run`, usage) and `src/Cli.cs` (`secureboot` in `Words`).
- PV1: `Pv1Status.Sbc`, `Pv1.Line` (`|sbc=<code>` after `bios=`, before `sum=`, only a valid code), `Pv1.ParseLine`, the remediation script (`SmartRollout.StatusScript`, reads the value `SecureBootCert` of HKLM\SOFTWARE\PatchVice\Smart), `SmartStatusWriter.Values` writes `SecureBootCert` ("" when not known). The line stays under 2048 characters (the summary is cut first).
- Smart agent: `SmartAgentDeps.SecureBootInfo` and `SecureBootStart` (`SmartAgent.cs`), wired in `SmartAgentReal.cs`; the code is also set in `Finish`, so every status carries it.
- Skip-wait: `SmartSecurity.SecureBootNeedsBios`, `SmartSecurityRules.SecureBootBios` in `SmartIntegration13.cs`. An Available BIOS gets the reason "Security fix (Secure Boot certificates)" and, under the same `SecurityFixesSkipWait`, waits at most as long as the Early ring.
- Fleet: `SmartFleet.SecureBootText`, `HasSecureBootWork`, `SmartSummary.SecureBoot`, a "Secure Boot certificates" column (sortable, column 10) and a count chip "Secure Boot certificates not done" on the Smart tab, a CSV column after "Last report (UTC)", demo data (`DemoFleetSmart`).
- Tests added to `tests/SmartAgentTests.cs` (rig fields `SecureBootInfo`, `SecureBootStart`, six tests).

## For the integrator

1. ADMX/ADML (both policies are plain DWORD on/off):
   - `SecureBootCertCheck`, class Machine, key `Software\Policies\PatchVice`, value `SecureBootCertCheck`, enabled 1, disabled 0. Default on (not set = on). Category: Security advisories (or a new "Secure Boot certificates" category). Text: "Show whether the 2023 Secure Boot certificates are in place (Home, BIOS settings, PatchVice.exe /secureboot, and the status line). Reads only."
   - `SecureBootCertUpdate`, class Machine, key `Software\Policies\PatchVice\Smart`, value `SecureBootCertUpdate`, enabled 1, disabled 0. Default off. Text: "Let Smart updates start the Windows update of the 2023 Secure Boot certificates on a PC where nothing has been set yet. It happens only right before a restart that PatchVice makes, with BitLocker suspended for that restart. PCs where Intune or a group policy sets AvailableUpdates (AvailableUpdatesPolicy), or that have HighConfidenceOptOut, are never touched."
2. PV1/status values: `sbc=` one of `upd, prog, bios, none, task, off, legacy, err, unk`; registry value `HKLM\SOFTWARE\PatchVice\Smart\SecureBootCert` (string, same codes, empty = not known). The status script text changed, so bump its version (`SmartRollout`), and `docs/ARCHITECTURE`/Packages text that lists the PV1 fields should name `sbc=`.
3. Command palette / help: nothing else needed. `Pages`/`Registry` untouched.
4. Screenshots: `docs/images/patchvice-home.png`, `patchvice-bios-settings.png` and `patchvice-fleet-smart.png` were retaken with `--demo dell` and show the new bar, section, column and chip. They also show whatever the other 1.4 parts had in the sidebar and tabs at that moment (Compare, Holds): retake all three at the end.
5. Not done here (yours): version, CHANGELOG, README, GUIDE, ADMX/ADML.

## CHANGELOG lines (style of 1.3.0)

- **Secure Boot certificates.** Microsoft's 2011 Secure Boot certificates expire in 2026. PatchVice now says whether the 2023 certificates are in place on a PC (KEK, DB and boot manager), in plain words and with the next step: Home shows a card when they are not, the BIOS settings page has a section, and `PatchVice.exe /secureboot [/json]` prints it (exit code 1 when they are not done). A PC that needs a newer BIOS first says so, and names the BIOS PatchVice has for it. Reading only; nothing is changed by default.
- **Secure Boot certificates and Smart updates.** A BIOS that a PC needs for the certificates counts as a security fix under `SecurityFixesSkipWait` (reason "Secure Boot certificates", at most as long as the Early ring). The optional policy `SecureBootCertUpdate` (off by default) lets Smart updates start the Windows update of the certificates right before a restart it makes, with BitLocker suspended for that restart, and never on a PC that Intune or a group policy manages or that is opted out. Policy `SecureBootCertCheck` (on by default) switches the reading off.
- **The PV1 line** has `sbc=` (upd, prog, bios, none, task, off, legacy, err, unk) before `sum=`. Fleet, Smart updates: a Secure Boot certificates column, a count of PCs where they are not done, and a CSV column.

## README / GUIDE text

README feature line: "Secure Boot certificates: shows whether the 2023 certificates are in place, and what to do when a BIOS is needed first."

GUIDE (new section next to BIOS settings): "**Secure Boot certificates.** The certificates in your PC's firmware that start Windows expire in 2026 (June and October). Windows replaces them in steps: the KEK and DB certificates, then the boot manager. PatchVice shows where this PC stands. *Updated*: nothing to do. *In progress*: restart the PC. *Needs BIOS*: install the BIOS update (PatchVice names it), then the steps can finish. *Not started*: Windows adds them with its updates. *Task missing*: the Windows task Secure-Boot-Update is missing or off. *Error*: install the latest Windows and BIOS updates. Run `PatchVice.exe /secureboot /json` for the details. Policy `SecureBootCertUpdate` lets Smart updates start the update before a restart it makes anyway (BitLocker is suspended for that restart); it never touches PCs that Intune or a group policy manages."

## Real-PC checks

- Read-only on a standard user: `PatchVice.exe /secureboot` prints a status, no administrator prompt; as administrator the "Firmware KEK / db" lines appear with the certificate names (the 2011 names, and the 2023 ones once added).
- A Dell, an HP and a Lenovo PC with the June/July 2026 Windows update: compare the status with `Get-ItemProperty HKLM:\SYSTEM\CurrentControlSet\Control\SecureBoot\Servicing` and with `([System.Text.Encoding]::ASCII.GetString((Get-SecureBootUEFI db).Bytes)) -match 'Windows UEFI CA 2023'`.
- A PC stuck at `AvailableUpdates` 0x4004 shows Needs BIOS; after the OEM BIOS (KEK signed by the OEM) the status moves on; the Smart plan shows "Security fix (Secure Boot certificates)" for the BIOS with `SecurityFixesSkipWait` on.
- Policy `SecureBootCertUpdate` on, a PC with status NotStarted and nothing set: the agent log has "update started (AvailableUpdates 0x5944)" right before the restart countdown; BitLocker shows suspended (`manage-bde -status`, RebootCount 1); after the restarts the status is Updated (events 1799, 1808). Check the same with `AvailableUpdatesPolicy` set (Intune) or `HighConfidenceOptOut` = 1: nothing is written.
- Task missing: delete the task on a lab PC and see Task missing; turn it off and see "turned off".
- Secure Boot off and a legacy (CSM) boot PC show Secure Boot off and Legacy BIOS, and `/secureboot` exits 0.
- The remediation output of an Intune run has `|sbc=` before `|sum=` and the Fleet Smart tab shows the column and the count.

## Notes and limits

- `schtasks /query /xml` may be denied for a standard user on some builds; then the task file under `System32\Tasks\Microsoft\Windows\PI` decides present or missing (enabled is not known).
- The firmware variables are read only as administrator; the SYSTEM agent does not read them (status from the registry and events only, so a daily run touches nothing else).
- BitLocker is suspended for one restart (as for BIOS settings). If a PC needs a second restart for the boot manager and BitLocker asks for the recovery key, raise it to two restarts in `SecureBootCertService.Start` (`SuspendOneRestart` is the helper's only form).
