# E: PatchVice Service and tray lock

## What was built

A second program, `PatchViceSvc.exe`, is the Windows service `PatchViceSvc` ("PatchVice Service", LocalSystem, automatic, delayed start). The MSI installs and controls it. `PatchVice.exe` is never held by the service manager.

Build decision: `PatchViceSvc.exe` is compiled from **all of `src/*.cs` plus `src-svc/*.cs`** with `-main:PatchVice.SvcProgram` (build.sh, build.ps1). A list of "only the files the service needs" fell behind at once (the closure reaches Contracts, PatchModel, Smart*, Shadow*). The service logic is in plain classes under `src/` (so the tests build it and PatchVice.exe can use the client side); `src-svc/SvcHost.cs` is only the `ServiceBase` class and `Main`. Size is about 1.9 MB, the same as PatchVice.exe; the MSI is 1.5 MB.

### Files

| File | Content |
| --- | --- |
| `src-svc/SvcHost.cs` | `SvcHost : ServiceBase` (CanHandleSessionChangeEvent, CanHandlePowerEvent), `SvcProgram.Main`. OnStart starts a thread and returns; OnStop signals, joins 1.5 s at most, never waits for the agent. |
| `src/SvcConfig.cs` | `SvcConfig` (name, failure actions 60 s x2 then none, reset 1 day, delayed start), `SvcConfigNative.Apply()` (ChangeServiceConfig2), `SvcInstall.IsInstalled()` (key under Services), `SvcConfigCli` (`/serviceconfig`). |
| `src/SvcSchedule.cs` | Pure scheduler: `SvcSchedule.Due/Started/Resumed/AskRunNow/Next`, `ChooseMinutes` (random 0..300 minutes after 10:00, stored once). |
| `src/SvcSessions.cs` | `SvcTrayRules` (candidates, multi-session, process matching, 3 per hour, safe exe) and `SvcTrayWatch` (logon/unlock after 10 s, watchdog every 60 s, logoff stops, `Seed` at service start). |
| `src/SvcNative.cs` | `SvcWindowsSessions` (WTSEnumerateSessions/Processes, QueryFullProcessImageName, WTSQueryUserToken + CreateEnvironmentBlock + CreateProcessAsUser, `CREATE_UNICODE_ENVIRONMENT`, `winsta0\default`), `SvcOs` (ProductType, EditionID). |
| `src/SvcWorker.cs` | `SvcWorker` (loop every 2 s: tray, schedule), `SvcAgentProcess` (starts `<InstallDir>\PatchVice.exe /agent`, no window, child), `SvcLog` (CMTrace `%ProgramData%\PatchVice\Logs\Service.log`, 1 MB then `.old`), `SvcFileStore` (`Smart\service.json`), `SvcPipeActions`. |
| `src/PipeProtocol.cs` | Message schema, `PipeHandler.Handle` (authorization), `PipeServerCheck`, `PipeProtocol.Sddl`. |
| `src/PipeNative.cs` | `PipeNativeServer` (CreateNamedPipe with `FILE_FLAG_FIRST_PIPE_INSTANCE`, `PIPE_REJECT_REMOTE_CLIENTS`, SDDL, 5 s guard with CancelIoEx), `PipeCallerWin` (GetNamedPipeClientSessionId/ProcessId, ImpersonateNamedPipeClient, elevated admin), `PipeNativeTransport` (client, SECURITY_IDENTIFICATION), `SvcServicePid` (QueryServiceStatusEx). |
| `src/PipeClient.cs` | `PipeClient.Status()`, `.Choose(restart, until)`, `.RunNow()`, `.Call(...)` (identity check before anything is sent). |
| `src/PipeRelay.cs` | The tray's mirror of a choice to the service (background thread), `ServiceLine()`. |
| `src/Policy13Service.cs` | `Policy.LockTray`, `Policy.LockTrayPolicy`, `Policy.ServiceTray`, `Policy.FlagOrNull`. |
| `src/TrayLock.cs` | `TrayLockRules` (IsLocked, ServiceTrayOn, TrayWanted, ShowExit, ShowManagedLine, ManagedLine, SmartEnabled, SmartSetByPolicy). |
| Edited | `src/SmartNotify.cs` (Exit hidden when locked, "Managed by your organization" line, choices mirrored to the pipe), `src/SmartTasks.cs` (`ServiceInstalled`; `Register()` refuses and removes the tasks), `src/Cli.cs` (`/serviceconfig`), `PatchVice.wxs`, `build.sh`, `build.ps1`, `package.sh`, `sums.sh`, `patch_msi.sh`, `release-check.sh`, `release.ps1` (signs PatchViceSvc.exe), `tests/run.sh`, `.gitignore`. |

### Behaviour

- Scheduler (only when Smart updates are enabled by the existing settings reader): a random daily time 10:00 to 15:00 chosen once and kept in `%ProgramData%\PatchVice\Smart\service.json`, 5 minutes after the service starts, every 2 hours after the last run, 2 minutes after a resume from sleep. A missed daily run is made up. One run answers every trigger that is due. No new run while the agent child runs. A failed start is tried again after 10 minutes.
- Tray: logon and unlock (a PC) start `PatchVice.exe /notify` 10 s later; every 60 s the watchdog starts it in active sessions (not 0, not disconnected) that have no tray; not in a session that is logging off; at most 3 watchdog restarts per session per hour. Windows Server or multi-session (`ProductType != 1`, or EditionID with `ServerRdsh` / `Multi-Session`): only at logon (and for users already signed in when the service starts); no unlock start, no watchdog. The exe must be under Program Files. A tray process is `PatchVice-notify-*.exe` in a `PatchVice\Run` folder or the install folder, or `PatchVice.exe` of the install folder (a launcher or an in-place notifier).
- Starting the tray needs `TrayWanted`: `ServiceTray` policy on (default) and (Smart updates enabled or `LockTray` = 1).
- Pipe `\\.\pipe\PatchVice`: one JSON line in, one out, 4 KB, 5 s timeouts, strict schema. `status` (anyone), `runnow` (elevated administrator by the impersonated token), `choice` (`restart` now|tonight|later and `snoozeUntil` `yyyy-MM-ddTHH:mm:ss`; only when the client's pipe session equals its process session and is not 0; written for the caller's SID with the 1.2 rules: clamp to the deadline from status.json, and a week at most). The service writes the same file as the tray (`SmartUserState`) and gives the user Modify on it. Clients check `GetNamedPipeServerProcessId` against the service pid (QueryServiceStatusEx) before sending; no pipe or a wrong process gives null and the files are used as before.
- `/register` with the service installed: refuses with "PatchVice Service runs Smart updates on this PC, so no scheduled tasks are made. Old tasks of PatchVice were removed." (exit code 1) and removes the tasks. Without the service it works as before. `/serviceconfig` (administrator) sets delayed start and the failure actions and removes the old tasks; the MSI runs it at sequence 5950. The "restart tonight" one-shot task stays a task.
- MSI: component `PatchViceSvcExe` with `ServiceInstall` (Name PatchViceSvc, DisplayName "PatchVice Service", Description, Type ownProcess, Start auto, Account LocalSystem, ErrorControl normal, Vital yes) and `ServiceControl` (Start install, Stop both, Remove uninstall, Wait yes); verified in the built MSI with msiinfo (ServiceInstall: type 16, start 2, error 1, StartName LocalSystem; ServiceControl event 163). `SmartRegister`, `RestartNotices`, `SmartUnregister` are kept. SHA256SUMS.txt now has a line for `PatchViceSvc.exe` too.

## Policies for the ADMX (HKLM\SOFTWARE\Policies\PatchVice, same under HKCU, machine wins)

| Name | Type | Default | Meaning |
| --- | --- | --- | --- |
| `LockTray` | DWORD 1/0 | not set: 1 when Smart updates are set by policy, else 0 | The tray menu has no "Exit for this session"; a disabled line "Managed by your organization" instead. |
| `ServiceTray` | DWORD 1/0 | 1 | 0: the service does not start or watch the tray. |

Both are in the main key, not in `\Smart`, read through `Policy.Source`. Any value other than 0 or 1 counts as not set.

## PV1 / status values

None needed. The pipe `status` reply is a service-side object (`SvcStatus`: version, smart, agentRunning, lastRun, nextRun, traysStarted).

## Hooks for the integrator

- ADMX/ADML: the two policies above (text: "Lock the tray icon on managed PCs", "Let the PatchVice service start the tray").
- `Ui.PageSmart.cs` line ~471 calls `SmartTasks.ForThisPc().Register()`: with the service it now returns the "PatchVice Service runs Smart updates ..." sentence as an error. Better: hide the register switch or show "Run by PatchVice Service" when `SvcInstall.IsInstalled()`. `SmartStatus` page can show `PipeClient.Status()` (null without a service).
- `PatchCli` help text: add `PatchVice.exe /serviceconfig   set the service options and remove old tasks (administrator)`.
- The Smart updates "Tasks:" line of `/smartstatus` could say "PatchVice Service" when `SvcInstall.IsInstalled()`.
- `SmartRestartNotices.RunHere` only starts notices when the notices task is registered; with the service there is no task, and the service starts the trays itself when it starts after the MSI (`SvcTrayWatch.Seed`).
- `docs/ARCHITECTURE-1.3.md` line 64 has the words "no AI mentions", which `release-check.sh` step 4 flags (it matches the short word as a whole word). Reword before the release check.
- release.ps1: the asset table (line ~437) could list `PatchViceSvc.exe`; only signing was added.

## CHANGELOG lines

- PatchVice Service: a Windows service (PatchViceSvc, delayed automatic start, LocalSystem) runs the Smart updates schedule in place of the scheduled tasks, starts the tray in every signed-in session and starts it again within a minute if it ends. It restarts itself after a failure.
- The service and the tray talk over a named pipe that only signed-in users and administrators can open; the old status and choice files still work.
- New policy LockTray: on managed PCs the tray has no Exit. It is on by default when Smart updates are set by policy. New policy ServiceTray switches the service's tray starting off.
- /register does nothing on a PC with the service, and removes the old scheduled tasks. New /serviceconfig.

## README / GUIDE text

"PatchVice Service. The MSI installs PatchVice Service. It runs Smart updates on the schedule (a random time between 10:00 and 15:00, 5 minutes after the PC starts, every 2 hours, after the PC wakes) and keeps the PatchVice notice icon running for people who are signed in. Its log is C:\ProgramData\PatchVice\Logs\Service.log. On PCs with the service there are no scheduled tasks. The portable PatchVice.exe still uses /register and the tasks. Policy LockTray removes Exit from the icon menu; ServiceTray = 0 stops the service from starting the icon."

## Tests

`tests/SvcScheduleTests.cs`, `SvcSessionTests.cs`, `SvcServiceTests.cs`, `PipeProtocolTests.cs`, `PipeClientTests.cs`, `TrayLockTests.cs`: 245 checks (Svc 144, Pipe 79, TrayLock 22). Scheduler decisions, session and tray rules, process matching, message parsing and authorization with fake callers, server identity, LockTray defaults, service values, MSI source (wxs), worker with fakes, register refusal, choice file, store and log. `tests/run.sh` also compiles `src-svc/*.cs` and references System.ServiceProcess.

## Real-PC checks

1. Install the MSI: `sc qc PatchViceSvc` shows AUTO_START (DELAYED), LocalSystem; `sc qfailure PatchViceSvc` shows restart 60000 twice, reset 86400. `PatchVice.exe /serviceconfig` is idempotent.
2. Upgrade over 1.2.9 with tasks: the tasks are gone afterwards, the service runs, the tray is back in each session within ~10 s, PatchVice.exe was replaced without a restart. Uninstall removes the service.
3. `taskkill /f` the service: it comes back after 60 s. Kill the tray: it comes back within a minute, 3 times, then stays down for the hour. With LockTray the menu has no Exit; with ServiceTray = 0 nothing is started.
4. Log off during a watchdog tick: no tray starts in the closing session. RDP session: tray starts. Server / AVD multi-session: only at logon.
5. Pipe: as a user run a client `status`; from a non-elevated admin `runnow` is refused, from an elevated one it starts the agent; a second `New-Object IO.Pipes.NamedPipeServerStream('PatchVice')` before the service starts fails for the service (log says the name is in use); a remote client is refused. A fake server under the same name is not trusted by the tray (pid differs).
6. A restart choice from a user's tray: the file `Smart\Users\<SID>.json` is written and the tray can still write it afterwards (the ACL given to the user); the agent honours it.
7. Sleep and wake: the agent starts about 2 minutes after the wake (Service.log "The PC woke from sleep").
8. `PatchVice.exe /register` on a PC with the service says the tasks are not needed and removes any task.
