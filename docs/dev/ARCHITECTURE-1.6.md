# PatchVice 1.6 architecture

1.6 builds on the central store of 1.5 (docs/dev/ARCHITECTURE-1.5.md; its ten safety rules still bind). Five parts: Pause everything, a Rollout view, a customer report, alerts, and a guided set-up. No new policy.

## P. Pause everything

- The pause is a field of the hold feed (`control/PatchVice-holds.json`), so every PC with the policy `HoldFeed` gets it, also PCs whose settings come from policy, and Operators may set it:
  `"pause":{"since":"2026-12-23T22:00:00Z","by":"anna@contoso.example","reason":"Wi-Fi driver breaks docking","until":"2026-12-28T08:00:00Z","rings":["Early","Broad"]}`
  `since` is required. `until` is optional. `rings` is optional; missing means every ring. An empty list, an unknown ring, an unknown name in the object, a wrong type or a bad date makes the whole feed invalid, and the PC keeps its last good copy. An older PatchVice ignores the field.
- Every writer of the hold feed keeps the pause it read: Central Holds, Fleet Holds, automatic holds and `/fleetholds`. Saving holds never ends or changes a pause. The pause is written first and is never dropped for size.
- While a pause covers the ring of a PC and has not ended, Smart updates on that PC installs nothing, starts no restart and no countdown, and stops a countdown it started. It still scans, plans and reports. A person can still restart the PC. An update waiting says "Paused by your administrator: <reason>". New `WaitReason.Paused`, appended at the end of the enum.
- A pause only blocks. It follows the rule for holds: the last good copy counts until the feed can be read again. `until` ends it even offline.
- The agent reads the feed at the start of a run and again right before the first install, then before each install once the last look is two minutes old (ten minutes after a failed read). A PC therefore stops at its next run, and never starts installing under a pause it could have read. An installer that already runs is not interrupted. The page says this in plain words.
- Manual installs on the Updates page are not blocked. The page shows a warning bar when the PC is paused.
- Without the policy `HoldFeed` a PC cannot be paused. The report gets `paused` (bool) and `holdFeed` (bool: the policy is set), so Central can say "3 PCs do not read the hold list, so the pause does not reach them" and how many PCs have confirmed the pause since it was set.
- Central: a button "Pause all updates..." in the head card, on every tab (Operator and Admin). It asks for the rings, a reason and an optional end, and states what it does. While paused, a warning bar above the tabs says since when, by whom, why, and how many PCs confirmed, with "Resume...". Both save at once with the conflict handling of 1.5. `ReadOnly` refuses both.
- `/central /pause [/reason <text>] [/until <yyyy-MM-ddTHH:mm>] [/ring <name>]...`, `/central /resume`.

## R. Rollout view and customer report

- Central tab "Rollout", after Devices: one row per update (key and version) over all reports: name, kind, version, released, and per ring "installed / PCs that have or need it", failed, waiting and why (approval, ring wait, window, hold, paused), first installed, state ("Not started", "Rolling out", "Stuck", "Done", "Held", "Paused"). Stuck: failures on 2 or more PCs, or nothing installed for 14 days while PCs wait for the window. Selecting a row lists the PCs, with "Open in Remote PC". Search, filters, CSV. The counts say what they are based on: only what the reports hold.
- `FleetReport` keeps 45 days of `recent` instead of 14 (still at most 100, newest first) and says `recentCut` when it had to drop some. A recent item may carry `cves` (at most 20 ids), so the report can say which advisories an install closed.
- Customer report: "Customer report..." on the Rollout tab and `/central /report /out <file> [/from <date>] [/to <date>] [/customer <name>]`. One self-contained HTML file (no script, no outside address, prints on A4) with: the customer name typed by the user, the period, PCs that report, updates installed by kind, failures, advisories closed, PCs with problems, restarts waiting, holds and approvals of the period, and how complete the data is. Everything from a report is HTML-encoded. A number that the data cannot support is left out or marked, never guessed. A period longer than the data is said so on the page.

## A. Alerts

- PatchVice has no server, so alerts are sent by `PatchVice.exe /central /alerts`, meant for a scheduled task on one administrator PC or server, and by the button "Send a test". Central tab "Alerts", after Settings, sets them up.
- Rules, each on or off: an update failed on N or more PCs (default 3); an update was put on hold; a pause started or ended; a PC has not reported for N days (default 7, only PCs that reported in the last 60 days); PCs wait for approval longer than N days (default 3). Each event is sent once; a state file (admin PC, per store) remembers what was sent. The first run only records what is there and sends one summary.
- Channels: a Teams Workflows webhook (POST of `{"type":"message","attachments":[{"contentType":"application/vnd.microsoft.card.adaptive","contentUrl":null,"content":{...}}]}`, https, a DNS name, no redirect, 20 s) and e-mail through an SMTP server (host, port, TLS, from, to; without a sign-in, for an internal relay). At most 20 lines per message and one message per run.
- The webhook address is a secret: DPAPI for the user of the settings, never logged, shown as host only. A task that runs as another account needs its own set-up; the page says so. For an Azure store the task runs as the signed-in user; for a share as an account with the Reader role.
- "Save the task script..." makes the PowerShell that registers the task. PatchVice does not run it.
- Names of PCs appear in messages. PRIVACY.md says so.

## W. Guided set-up

- Central without a store shows "Set up a central store..." next to the address box: a guide of six steps in one dialog: where (Azure or share, with one sentence on when to choose which), details, save and run the script (PatchVice never runs it; the exact command with `-WhatIf` and without is shown to copy), connect (the address, sign in for Azure, "Check": store found, each part readable, role found), the policy values for the PCs to copy, and the first PC ("Look for reports" until one arrives). Every step can be left and resumed; what was typed is kept, never a key.
- It reuses `CentralSetup`, `CentralRoles`, `CentralLocation` and the Setup tab's code.
