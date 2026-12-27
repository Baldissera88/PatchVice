# PatchVice 1.5 architecture

PatchVice 1.5 adds a central side: one place where the PCs report, where updates are approved and held, and where the settings of the fleet are made, with roles that Entra or the file server enforces. Six parts are built in parallel, then one integration pass (the Central page, ADMX, docs) and an independent review.

## The safety rules (they bind every part)

1. Never older except rollback. No unintended restarts. Nothing in 1.5 changes these.
2. Everything a PC reads from the central store is data, never a command: strict parsers, size caps, https (normal port) or UNC or local path only, a cache with a maximum age.
3. A central file can never make a PC do more than the local Settings page and the existing policies could already make it do. It cannot name a download source, a program, a path or a script.
4. Order of authority on a PC: policy (GPO or Intune) wins over central settings, central settings win over local settings.
5. Holds always win over approvals. An approval never makes anything install that would not install without approve first.
6. Approve first fails closed: when the list cannot be read and there is no cached copy young enough, nothing that needs approval installs.
7. Roles are enforced by the store (Azure RBAC, NTFS or share rights, Intune RBAC), never only by hiding buttons. PatchVice shows the role it found, and says so plainly when the store refuses a write.
8. Secrets (a SAS) are never logged, never shown in full and never written to a report. A URL is logged without its query.
9. Files SYSTEM reads or writes stay in the admin-only folders under `%ProgramData%\PatchVice`.
10. C# 5, .NET Framework 4.5, no new dependencies. Tests for every rule. Made-up names only. Plain words in every text.

## The central store

A central store is a folder with three sub-folders. It is either a file share or an Azure storage account with three containers.

| Part | Share | Azure container | PCs | Reader | Operator | Admin |
|---|---|---|---|---|---|---|
| status | `<root>\status` | `pv-status` | write own file | read | read | read, delete |
| control | `<root>\control` | `pv-control` | read | read | read, write | read, write |
| config | `<root>\config` | `pv-config` | read | read | read | read, write |

Files:

- `status/<DEVICE>.json`: the fleet report of one PC (part B1). `<DEVICE>` is the computer name, upper case, only `A-Z 0-9 - _`, at most 63 characters.
- `control/PatchVice-approvals.json`: the approval list (part A).
- `control/PatchVice-holds.json`: the hold feed of 1.4, unchanged.
- `config/PatchVice-settings.json`: the central settings (part B2).
- `config/PatchVice-central.json`: the description of the store for administrators (part D1): schema, name, tenant id, client id, the ids and names of the three role groups.

Roles are three groups: PatchVice Admins, PatchVice Operators, PatchVice Readers. On Azure they are Entra groups with Storage Blob Data Reader or Contributor on the containers as in the table. On a share they are AD groups with NTFS rights as in the table. PCs: on a share the computer accounts (Domain Computers) get create and write in `status` and read in `control` and `config`; on Azure the PCs use SAS URLs from policy (a create and write SAS without read or list for `pv-status`, a read SAS for `pv-control` and `pv-config`), each bound to a stored access policy so it can be revoked.

A PC with the status SAS can write a report under another name. Reports are therefore only information: an approval is always a person's decision, and a false failure can at most cause a hold.

## Part A: approve first (device side)

Files: `src/ApprovalFeed.cs`, `src/ApprovalFeedClient.cs`, `src/ApprovalMerge.cs`, `src/Policy15Approvals.cs`, `src/ApprovalCli.cs`, tests.

- Approval list, schema 1, at most 256 KB and 5000 entries:
  `{"schema":1,"generated":"2026-12-23T09:30:00Z","approved":[{"key":"lenovo:n3xgt12w","version":"1.2.3","note":"ok on 5 Pilot PCs","by":"anna@contoso.example","at":"2026-12-23T09:30:00Z"}]}`
  `key` is `vendor:id` (SmartKeys) and is required. `version` is optional: when present, the approval is only for that version of the update. `note` (200), `by` (120) and `at` are optional. Strict reader like `HoldFeed.Parse`: any other shape gives null and an error sentence.
- `ApprovalFeed.ToJson(...)` writes the same shape (used by the CLI and the Central page). `ApprovalFeed.FileName = "PatchVice-approvals.json"`.
- `ApprovalFeedClient` mirrors `HoldFeedClient` (same fetch rules, own cache file `approvals.cache.json` in the Smart folder): `ApprovalFeedResult Read(string source, int maxAgeDays)` with `Source` ("fresh", "cache" or "none"), `Approved`, `FetchedUtc`, `Note`.
- Policies under `HKLM\SOFTWARE\Policies\PatchVice\Smart`: `RequireApproval` (DWORD 0/1, default 0), `ApprovalFeed` (REG_SZ, https or path, like `HoldFeed`), `ApprovalFeedMaxAgeDays` (DWORD 1 to 365, default 14), `ApprovalRings` (REG_SZ list of rings that need approval, default `Early,Broad`). A `RequireApproval` value that is present and is not 0, "0", false, no or off means required. The two `...FeedMaxAgeDays` values out of range go to the nearest limit. Feed caches are keyed on the address without its query, a failed read never overwrites a good copy, and holds from a cached hold feed or cached central settings never expire with the age of the copy. A feed read is given up after 60 seconds.
- The agent: `SmartAgentDeps.ApprovalFeed` (`Func<ApprovalFeedResult>`), read once per run after the hold feed. `ApprovalMerge.Apply(settings, result, required, rings)` hangs the result on the settings object of the run (the way `FleetHoldMerge` does).
- The planner, right after the holds step: when approval is required for the ring of this PC and the update is not approved, the update waits. Text: "Waits for approval by your administrator." or, when the list could not be read, "Waits for approval. The approval list could not be read, so nothing new is installed." A new `WaitReason.NeedsApproval` is appended at the end of the enum if every reader of the status tolerates it (status.json of an older notifier, PV1, the Smart page groups); if not, use `Held` with a fixed text start like the fleet hold does. The summary says how many wait for approval. The Smart page shows them in their own group "Waits for approval".
- Report only mode plans the same way, so the report shows what would wait for approval.
- Manual installs on the Updates page are not gated by approve first (a person at the PC with administrator rights decides). Say so in the docs.
- `PatchVice.exe /approvals /feed <file> [/list | /add <key> [/version <v>] [/note <text>] | /remove <key>]`: edits a list file in place (atomic write, under the store's lock file), for scripting. `/by` defaults to the user name.
- PV1 and status: `apw=<n>` (updates waiting for approval) in the PV1 line when approval is required; `Pv1Status.AwaitingApproval`.

## Part B1: fleet report, status drop, report history, exports

Files: `src/FleetReport.cs` (model and JSON), `src/StatusDrop.cs`, `src/ReportHistory.cs`, `src/Policy15Status.cs`, UI bits, tests.

- `FleetReport`, schema 1, at most 256 KB: `schema`, `device`, `vendor`, `model`, `patchvice` (version), `written` (UTC), `mode`, `ring`, `schedule`, `on`, `waiting`, `installed`, `held`, `awaitingApproval`, `restartPending`, `deadline`, `nextWindow`, `health`, `error`, `summary`, `conflicts` (source ids), `cves`, `biosDiffers`, `secureBoot`, `bios` (the BIOS version), `os` (build), `items` (the plan, at most 200: `key`, `title`, `kind`, `version`, `installedVersion`, `severity`, `action`, `reason`, `text`, `notBefore`, `needsRestart`), `recent` (installs and failures of the last 14 days, at most 100: `key`, `title`, `version`, `when`, `result` = installed, failed or rolledback). No user name, serial number or IP address, except where computer names contain them. The text scrubbing works by patterns (see PRIVACY.md).
- `FleetReport.From(SmartStatus, SmartState, DeviceInfo, history, now)`, `ToJson()`, strict `Parse(text, out error)`, and `ToSmartDevice()` which maps a report to the existing `SmartDevice` with a `Pv1Status` (including `InstalledKeys` and `FailedKeys`), so every existing Fleet list, chip, export and hold rule works on reports.
- `FleetReportFolder.Read(folder, notes)`: reads every `*.json` of a folder (at most 20000 files, each at most 256 KB), skipping files that do not parse, newest report per device name.
- Policy `StatusDrop` (REG_SZ under `...\Policies\PatchVice\Smart`): a UNC or local folder, or an https address of a container with a SAS. The agent writes `<DEVICE>.json` there at the end of every run (also in Report only), best effort: a failure is one log line and never changes the result of the run. Share: write `<DEVICE>.json.tmp`, then replace. Https: one `PUT` with `x-ms-blob-type: BlockBlob` to `<container>/<DEVICE>.json?<sas>` (https only, normal port, a name not an IP, given up after 20 s, at most one try per run). `StatusDropRules.Target(policyValue, device)` builds and checks the target and `StatusDropRules.ForLog(url)` removes the query.
- `SmartAgentDeps.StatusDrop` (`Action<FleetReport>`), wired in `SmartAgentReal`.
- Report history on the PC: `%ProgramData%\PatchVice\Smart\Reports\report-YYYY-MM-DD.json`, the last report of each day, 30 days kept, readable by users like `status.json`. The Smart updates page gets "Open the reports folder" and "Export the plan" (CSV of what waits and why).
- The Updates page gets "Export CSV" (uses `PcReport.UpdatesCsv`), like Drivers and History.
- PRIVACY.md: what the report holds and that it goes only to the place the administrator set.

## Part B2: central settings (device side)

Files: `src/CentralSettings.cs`, `src/CentralSettingsClient.cs`, `src/Policy15Central.cs`, a small change in `SmartSettingsReader.Read`, the Smart page, tests.

- `PatchVice-settings.json`, schema 1, at most 1 MB:
  `{"schema":1,"generated":"...","by":"...","default":{...},"groups":{"Pilot":{...},"Office":{...}},"devices":{"PC-0123":"Pilot"}}`
  A settings object may hold only these names, with the same value rules as the policies of the same name (`SmartSettingsReader` validators): `SmartMode`, `Ring`, `RestartSchedule`, `RestartDay`, `MonthlyWeek`, `RestartWindowStart`, `RestartDeadlineHours`, `RestartEnforcement`, `IncludeOptional`, `AllowBios`, `ForceOutsideActiveHoursOnly`, `BlockVendorRestarts`, `Kinds`, `Holds`. An unknown name, a wrong value or any other shape makes the whole file invalid. At most 200 groups and 20000 devices; group names at most 64 characters, letters, digits, space, `-` and `_`.
- Which group a PC is in: policy `CentralGroup` (REG_SZ), else the `devices` map (computer name, case ignored), else none. The settings of a PC are `default` with the values of its group on top. Holds are the exception: the holds of the default, of the group and of the PC itself are all in force, and a central file never removes a local hold. A central `Ring` uses that ring's own wait days, not local ones.
- Policies under `...\Policies\PatchVice\Smart`: `SettingsFeed` (REG_SZ, https or path), `SettingsFeedMaxAgeDays` (1 to 365, default 30), `CentralGroup`. These three do not count for `SmartSettingsReader.AnyPolicy()` (they point to settings, they are not settings).
- `CentralSettingsClient` mirrors `HoldFeedClient` (cache `settings.cache.json`). When the feed cannot be read and there is no cache young enough (also on a PC that has never read it), the PC does not fall back to its local settings: it only reports, nothing is installed and nothing restarts, and the page says so. Two copies are kept: `settings.cache.json` (SYSTEM and administrators only), which decides, and `settings.view.json`, which users can read and the page and tray show.
- `SmartSettingsReader.Read()`: defaults, then local, then central (each value the feed gives), then policy (each value a policy gives). Today policy replaces everything when any policy value exists; keep that rule for policy and add the central layer below it. `SmartSettings.FromPolicy` stays as it is; a new static `SmartSettingsOrigin.Of(settings)` tells per value "policy", "central" or "local" (held beside the settings object, `SmartModel.cs` stays as it is).
- The Smart updates page: values from the central settings are read-only with "Set centrally (group Office)", and the status card names the feed and its age.
- Rule 3 above is tested: a feed cannot set `HoldFeed`, `ApprovalFeed`, `StatusDrop`, `SettingsFeed`, catalog sources or anything not in the list.

## Part C: remote PC

Files: `src/RemotePc.cs`, `src/RemotePcReader.cs`, `src/Ui.PageRemote.cs`, the page registry, the service, tests.

- A new page "Remote PC" in the Administrators group, between Fleet and Packages (no Alt key). Type a computer name, press Connect.
- It reads over the administrative share, read only: `\\<pc>\C$\ProgramData\PatchVice\Smart\status.json`, `state.json` (only what the local page shows), `Reports\*.json` when they exist, `History.jsonl`, the tail of `Logs\Service.log` (last 200 lines), and the version of `\\<pc>\C$\Program Files\PatchVice\PatchVice.exe`. The drive letter comes from a setting "System drive of remote PCs" (default C).
- The computer name is checked first: a NetBIOS or DNS name (letters, digits, `-`, `.`), at most 253 characters, no `\`, `/`, `:`, `..`, spaces or wildcards. Nothing else is put into a path.
- Access denied: offer other credentials with the existing `RemoteLogin` (Windows credential prompt, never saved by PatchVice). Not reachable, no PatchVice there, or Smart updates off: one plain sentence each, and what to do.
- The page shows: the PC (name, PatchVice version, mode, ring, last run), what waits and why (same wording as the local Smart page), installed recently and History, the other update tools, the log tail, and "Export" (the plan as CSV, the status as JSON).
- "Check now": writes an empty file `Smart\run-now.request` over the share. PatchVice Service on that PC sees it within its 2 second loop, deletes it and starts one agent cycle, at most once per 5 minutes (a request inside that time is deleted and logged). The Smart folder is writable by administrators and SYSTEM only (verify with `ProgramDataAcl`), so only an administrator of that PC can ask. The file's content is never read. The button asks for confirmation and says that the mode of that PC decides whether anything installs.
- All file reads go through one interface (`IRemoteFiles`) so the tests use a fake, with size caps (status 2 MB, history 5 MB tail, log 256 KB tail).
- Demo mode shows a made-up PC.

## Part D1: central store client, Entra sign-in for storage, roles, setup script

Files: `src/CentralStore.cs` (interface and folder store), `src/CentralStoreAzure.cs`, `src/CentralAuth.cs`, `src/CentralRoles.cs`, `src/CentralSetup.cs` (script maker), `src/Policy15CentralAdmin.cs`, tests. No pages (the Central page comes in the integration pass).

- `ICentralStore`: `string Describe()`, `CentralFile Read(part, name)` (text, ETag or last write time, null when missing), `void Write(part, name, text, ifMatch)` (atomic on a share; `If-Match` or `If-None-Match: *` on Azure, so two administrators cannot overwrite each other without notice: a conflict is `CentralConflictException`), `List<CentralEntry> List(part)` (name, size, modified), `void Delete(part, name)`. `part` is `CentralPart.Status`, `Control` or `Config`. Refused by the store: `CentralDeniedException` with a plain sentence.
- `FolderCentralStore(root)`: the three sub-folders. `AzureCentralStore(accountUrl, tokenSource, http)`: `https://<account>.blob.core.windows.net`, containers `pv-status`, `pv-control`, `pv-config`, Blob REST with `Authorization: Bearer`, `x-ms-version: 2021-08-06`, list with paging (`comp=list`, `marker`), names URL-encoded, only that host. An `ICentralHttp` interface lets tests fake the wire.
- Where the store is: setting `CentralStore` (a UNC or local folder, or the https address of the storage account), overridden by policy `CentralStore` under `HKLM\SOFTWARE\Policies\PatchVice`. Policies `CentralClientId` and `CentralTenant` for the sign-in.
- `CentralAuth`: a token for the scope `https://storage.azure.com/user_impersonation offline_access`, with the existing `Account` and browser sign-in code (PKCE, device code as the fallback), its own client id (`CentralClientId`, else the client id of `PatchVice-central.json`, else the Graph one) and its own entry in the account store. Find the smallest change in `Account.cs` that lets the scope be given; the Graph sign-in must behave exactly as before.
- `CentralRoles.Detect(...)`: never writes anything to find the role. On a share, built-in groups do not count. On Azure the group check is used only when the Intune and the storage sign-in are the same person; otherwise the role is assumed and the store decides. Azure: read `config/PatchVice-central.json` for the three group ids and ask Graph `me/checkMemberGroups` when a Graph session exists; without one, the role is `Reader` when the read worked and the page says that writes are tried and the store decides. Share: the effective rights of the folders `control` and `config` for the signed-in Windows user, without creating files. Result `CentralRole.None`, `Reader`, `Operator` or `Admin`, and how it was found. The role only decides what the page offers; the store still decides.
- `CentralSetup.AzureScript(options)` and `CentralSetup.ShareScript(options)`: clean PowerShell that an administrator reads and runs once. Azure (Az modules): the storage account settings (https only, no public blob access, TLS 1.2), the three containers, the three Entra groups (created or reused by name), the role assignments of the table, the app registration "PatchVice Central" (public client, redirect `http://localhost`, delegated permission Azure Storage `user_impersonation` and Graph `User.Read`), the stored access policies and the two SAS URLs for the PCs with an end date the administrator chooses, `PatchVice-central.json` uploaded to `pv-config`, and at the end the policy values to set on the PCs (`StatusDrop`, `ApprovalFeed`, `HoldFeed`, `SettingsFeed`) and on the administrators' PCs (`CentralStore`). Share: the folders, the three AD groups (reused when they exist), the NTFS and share rights of the table, and the same list of policy values. The scripts change nothing before `-Confirm` style prompts, and never print a SAS to a transcript without saying so. Each change is asked for separately (`-Confirm:$false` skips, `-WhatIf` changes nothing). The Azure script sets tenant and subscription for its own window only, needs `-SasEndDate` as a future year-month-day, stops when shared key access is disabled, and keeps permissions added to the app registration. The share script refuses a folder holding anything but `status`, `control` and `config`; `-UncRoot` gives the address for clustered or DFS names.
- `/central [/status | /setup azure|share /out <file>]` on the command line.

## Part E: ring settings as Intune policy

Files: `src/IntunePolicy.cs`, `src/IntunePolicyPublisher.cs`, a button on Packages, Smart updates, tests.

- From the ring settings of the rollout page (`SmartRolloutRings`), make one Intune custom configuration profile per ring: `POST deviceManagement/deviceConfigurations` with `#microsoft.graph.windows10CustomConfiguration` and `omaSettings`: the ADMX ingestion (`./Device/Vendor/MSFT/Policy/ConfigOperations/ADMXInstall/PatchVice/Policy/PatchViceAdmx`, the text of the Intune ADMX of this version) and one `omaSettingString` per policy value under `./Device/Vendor/MSFT/Policy/Config/PatchVice~Policy~<category>/<policy>` with the `<enabled/><data id="..." value="..."/>` text that the ADMX defines. The names and ids come from the real ADMX file, parsed, never typed twice.
- Profiles are named "PatchVice Smart updates - Pilot" (Early, Broad) and carry a marker in the description. PatchVice only updates (`PATCH`) or lists profiles with its marker. It never deletes and never changes a profile without the marker.
- Publishing shows exactly what will be created or changed first, and asks. Assignment to a group is a second, separate question with the group picked by name (`groups?$filter=startswith(displayName,'...')`), and is never done by default. A ring profile is assigned only when it has no assignments (further groups are added in Intune). Publishing stops with "changed since the preview" when a profile changed in between.
- Scope needed: `DeviceManagementConfiguration.ReadWrite.All`. When the token lacks it, say which role or permission is missing. Read only mode (policy `ReadOnly`) and demo mode publish nothing.
- All Graph calls go through `IAdminGraph` (add `Patch` if it is missing, with a fake in tests).

## Integration pass (after the six parts are merged)

- The policy `ReadOnly` on the administrator's PC saves nothing to the store: no approvals, holds, settings or report removal.
- "Save my changes on top" asks every confirmation again against the merged result. "This version only" does not approve a row without a version. The test rings come from `ApprovalRings` on the administrator's PC, and the bulk preview lists the PC names behind each update.
- The settings warning says "at least N PCs that report"; with no known PC or unreadable reports the name of the scope is typed instead.
- A share store needs PCs that reach it as their computer account (domain or hybrid joined). A PC that was set up again cannot replace its old report, and another domain computer could create a file under a PC's name first: an administrator removes it on Devices.

- A new page "Central" in the Administrators group: sign in, the store and the role found; tabs Devices (reports, with the plan of a PC on selection and "Open in Remote PC"), Approvals (updates seen on Pilot PCs with how they went, approve or withdraw, save with conflict handling), Holds (the 1.4 Holds tab can save to the store), Settings (default and groups, the same controls as the local Smart page, which PCs are in which group), Setup (the scripts and the policy values).
- Fleet, Smart updates tab: a source choice, "Intune remediation" or "Central store".
- ADMX and ADML for every new policy, the Intune ADMX, the ADMX zip, `docs/`, README, CHANGELOG, PRIVACY, SECURITY, ROADMAP, screenshots.

## What cannot be checked in the build environment

The build runs on Linux with Mono. Azure Blob with Entra sign-in, Intune policy publishing, the administrative share and the service trigger are covered by tests with fakes, and need a round on real Windows PCs and a real tenant before a customer gets them. The release notes say so.
