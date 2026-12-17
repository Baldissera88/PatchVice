# B: BIOS settings (read, compare, apply)

## What was built

Files: `src/BiosSettings.cs` (raw types, provider and platform interfaces, secrets helper), `src/BiosSettingsMap.cs` (mapping table),
`src/BiosProviders.cs` (Dell, HP, Lenovo), `src/BiosSettingsWmi.cs` (real WMI, firmware type, BitLocker, password file),
`src/BiosSettingsEngine.cs` (compare, plan, ApplyNow), `src/BiosSettingsService.cs` (report, enforce, confirmed apply),
`src/Policy13BiosSettings.cs`, `src/BiosSettingsCli.cs`, `src/Ui.PageBiosSettings.cs`, `src/DemoBiosSettings.cs`,
tests `tests/BiosSettings{Map,Engine,Provider}Tests.cs`, fixtures `tests/fixtures/biossettings/`, shot `docs/images/patchvice-bios-settings.png`.

Shared hooks touched (small): `PageIds.BiosSettings` + `PageIds.All` (Contracts.cs), the page row after Drivers (Ui.Registry.cs),
`CliMode.BiosSettings`, `CliArgs.BiosApply`, `/biossettings`, `/apply`, `/json` without a file (PatchCli.cs, Cli.cs),
`SidebarFit.Pages` 9 to 10 (ShellModel.cs) and the sidebar order and fit heights in tests/ShellTests.cs.
`/confirm` is the `CliArgs.Confirm` that the rollback part already added.

## Public API (for the integrator)

- `BiosSettingsService.Report(Vendor vendor, string typedPasswordOrNull)` returns `BiosReport` (`States` = `List<BiosSettingState>`, `Plan`, `Differing`, `Enforce`, `Error`, `NotSupported`).
  Use `report.Differing` for PV1 `bios=<n>` and the Fleet column. `BiosSettingsEngine.DifferingCount(states)` is the same number (Differs, NeedsPassword and Refused).
- `BiosSettingsService.EnforceBeforeRestart(Vendor vendor, CancellationToken, Action<string> log)`: call it right before a restart PatchVice makes anyway
  (restart window, riding along, provisioning), never at install time. It does nothing (returns null) unless the policy `BiosSettingsEnforce` is 1 and something differs.
  It reads the BIOS again, plans again, suspends BitLocker for one restart (WMI `DisableKeyProtectors(1)`), writes, and returns `BiosApplyOutcome`
  (`Applied`, `Failed`, `RestartNeeded`, `BitLockerSuspended`, `Text`). Write the `Text` and per-setting `Results` to the Smart log (no password is ever in them).
- `BiosSettingsEngine.ApplyNow(provider, plan, password, bitLocker, cancel, log)`: the lower level call (`IBiosBitLocker` can be faked).
- For "settings as restart items" in Smart updates: ask `BiosSettingsService.Report(...).Plan.HasChanges` and `Enforce`.
- `BiosSettingsService.ApplyConfirmed(vendor, typedPassword, confirmed, cancel, log)`: the page and `/biossettings /apply` use it. `confirmed` must be true; false writes nothing.
- Test hooks: `BiosSettingsService.ProviderFactory`, `PlatformFactory`, `BitLockerFactory`, `AclFactory`, `DesiredSource`, `EnforceSource`, `PasswordFileSource`; `Policy.BiosSource`.

## Policy (ADMX needs)

Key `HKLM\SOFTWARE\Policies\PatchVice\BiosSettings` (machine hive only; a user policy never changes the BIOS). Category `BiosSettings`.

| Value | Type | Meaning |
|---|---|---|
| `SecureBoot`, `Virtualization`, `VtD`, `KernelDmaProtection`, `BootFromUsb`, `BootFromNetwork`, `WakeOnLan` | REG_SZ | `On`, `Off`, or a vendor value (also accepted: enable/disable, 1/0 as DWORD). Empty or missing = not configured. |
| `ThunderboltSecurity` | REG_SZ | A vendor value, for example `Secure Connect` (HP), written only if the BIOS lists it. |
| `Tpm`, `TpmActivation`, `AdminPasswordSet`, `BootOrder` | REG_SZ | Read only. They may be set so that the page says "differs", but PatchVice never changes them. |
| `BiosSettingsEnforce` | DWORD | 0 report only (default), 1 write at the next restart PatchVice makes. |
| `BiosPasswordFile` | REG_SZ | Path of a text file (first line = BIOS password). Used only when its owner is SYSTEM, Administrators or TrustedInstaller and Users/Everyone/Authenticated Users cannot read it. Never logged. A `.bin` file is not used (WMI needs text). |

## PV1 / status

`bios=<n>` (before `sum=`): `BiosReport.Differing`. Not present when the PC has no interface or the read failed.

## Safety rules as built

- Tpm, TpmActivation, AdminPasswordSet, BootOrder: read only. The TPM is never cleared.
- SecureBoot only towards On, and only when Windows booted UEFI (registry `PEFirmwareType`, else `GetFirmwareType`) and legacy boot/CSM is not on. Unknown firmware type: refused.
  Legacy state unknown (no known setting name on this model): not blocking (Windows runs in UEFI, which is the risk that matters). Review this choice.
- TPM and Secure Boot changes are marked `NeedsPresence`; the text warns that the BIOS may ask someone at the PC.
- HP Sure Admin (`Enhanced BIOS Authentication Mode` or `Sure Admin` enabled): "managed by Sure Admin", no write; checked again right before a write.
- A value is only written when it is in the Allowed list the BIOS gave; no list, no write; unknown names are "not supported".
- Every change needs BitLocker suspended for one restart (RebootCount 1). If it cannot be suspended, nothing is written. If nothing could be written, protection is turned on again.
- After the first "access denied" the run stops (a BIOS can lock after repeated wrong passwords).
- Passwords: file or masked field only, in process (System.Management), never on a command line, never in a result, exception text or log (scrubbed).
- The page and the CLI need an explicit confirmation, and then say: takes effect after a restart; BitLocker suspended for one restart; PatchVice does not restart.
- Policy `ReadOnly` blocks applying.

## Mapping notes

Table: `BiosSettingsMap.Table` (data in code). Vendor names are tried in order; the first one the BIOS reports is used. On/Off lists give the preferred value to write (first one the BIOS allows),
for example Dell Wake on LAN On writes `LanOnly`, HP `Boot to Network`, Lenovo `ACOnly`.
Entries marked `Uncertain` in the table are from memory of vendor documents and need a real-PC check: Dell KernelDmaProtection, UsbBootSupport, UefiNwStack values, ThunderboltSecurityLevel, BootSequence, LegacyOrom;
HP Kernel DMA Protection, Network (PXE) Boot variants, Thunderbolt values, Legacy Support; Lenovo SecurityChip values, SVMSupport, VTdFeature, KernelDMAProtection, USBBootSupport/BootFromUSB, PXEIPV4NetworkStack,
ThunderboltSecurityLevel, CSMSupport. Lenovo TpmActivation has no known name (shown as not supported). HP older models with the combined "Configure Legacy Support and Secure Boot" show Secure Boot as not supported.
Dell password state: `root\dcim\sysman\wmisecurity` `PasswordObject` (`NameId` Admin, `IsPasswordSet`). Dell SecHandle is the UTF-8 bytes of the password (SecType 1); no password is SecType 0.
Lenovo password state bits: 2 supervisor, 64 system management (from memory). Read only HP/Lenovo boot order from `HP_BIOSOrderedList` / `BootOrder`.

## CLI

- `PatchVice.exe /biossettings [/json [<file>]]`: table; `/json` alone prints JSON (schema 1, mode `biossettings`); exit 0 all as wanted, 1 some differ, 2 failed, 4 no interface.
- `PatchVice.exe /biossettings /apply /confirm [/biospassword-file <file>]`: administrator; exit 3010 when written (restart needed), 0 nothing to do, 2 failed or no `/confirm`.

## CHANGELOG lines

- New page BIOS settings: shows Secure Boot, virtualization, USB and network boot, Wake on LAN and more against the policy (HKLM\SOFTWARE\Policies\PatchVice\BiosSettings), for Dell, HP and Lenovo.
- BIOS settings can be applied after a confirmation; the change takes effect after a restart and BitLocker is suspended for one restart. With `BiosSettingsEnforce` PatchVice writes them right before a restart it makes anyway.
- Command line: `/biossettings [/json]` and `/biossettings /apply /confirm [/biospassword-file <file>]`.
- Never changed: TPM, administrator password, boot order; Secure Boot only towards on; HP Sure Admin PCs are left alone.

## README / GUIDE text

"BIOS settings (This PC): the BIOS of this PC against the values your administrator set by policy. Settings that differ can be written with Apply at next restart (administrator, with a confirmation).
The change takes effect after a restart; BitLocker is suspended for that one restart. PatchVice never changes the TPM, the BIOS password or the boot order, and only turns Secure Boot on when the PC starts in UEFI mode."
Image: `docs/images/patchvice-bios-settings.png` (`--demo dell --page biossettings --theme vice --size 1272x773`).

## Real-PC checks

1. Dell (2018+), HP EliteBook (with and without a setup password), ThinkPad (2020+ and older): `/biossettings /json` and compare values and Allowed lists with the BIOS screen.
2. Apply one harmless setting (Wake on LAN) with and without a password; wrong password stops after one try; check the BitLocker protector is suspended for one restart and turns on again.
3. HP with Sure Admin on: all settings "managed by Sure Admin", no write.
4. Secure Boot off on a UEFI PC: planned; on a legacy-installed PC: refused; check the presence prompt on models that show one.
5. Confirm the uncertain names in the list above with `Get-CimInstance` per vendor and fix the table.
6. Run `/biossettings` as a standard user: the read error says it needs administrator rights.

## Unfinished / for the integrator

- The status column is text (no drawn chip); the shared list draws one colour per row.
- ADMX/ADML for the policies above, PV1 `bios=`, the Fleet column, and the call of `EnforceBeforeRestart` in SmartAgent are left to the integration step.
- Dell Integer/String attributes are not read (only EnumerationAttribute).
