# Plan: several agents on one PC (instances)

**Status: approved on 2026-12-13, implemented on 2026-12-14 except the *Verification* steps 2 to 5, which need a PC where you are an administrator.** The code is in `src/robeem.Agent/Instances`, the notes in `CLAUDE.md` and `AGENT_SETUP.md`. Original instruction: open the repository, tell Claude *"execute AGENT_INSTANCES_PLAN.md"*, and
review the result on a PC where you can install the MSI with administrator rights (see *Verification*).

## Context

Today one PC can run **one** agent: the MSI installs the Windows service `RobeemAgent`, one install folder
(`C:\Program Files\robeem Agent`), one data/queue folder (`%ProgramData%\robeem Agent`) and one status page port (5199), and a
second package for another agent **replaces** the first one's token. The wish is to run several agents on the same PC or server
(for example one per floor or per kind of machine), all sending to the same tenant, and still working when the link to robeem is down.

Decided with the product owner (2026-12-13):

- **Both**: the single default agent stays exactly as it is, and extra agents can be added on the same PC as separate *instances*.
- **Offline = keep working when the link is down.** The outbox already queues punches on disk and sends them later (per machine), and the
  installer is self-contained, so an offline PC can be installed from a copied package. **No change needed.**
- **Other machines = software export files.** Already supported (folder connectors + payload formats). **No change needed.**

Also true today and worth saying in the docs: *one* agent can already read every machine and folder assigned to it (all floors, same
tenant). Instances are only for keeping things apart (per floor, per type, per risk).

## Design: an "instance" is one agent identity on the PC

| | Default instance (as today) | Additional instance (new) |
|---|---|---|
| Windows service | `RobeemAgent` | `RobeemAgent-{agentKey}` (the key is 12 hex characters, safe in a name) |
| Program | `C:\Program Files\robeem Agent\robeem.Agent.exe` | the **same exe**, started with `--instance {agentKey}` |
| Config (sealed `agent.bin`) | beside the exe | `%ProgramData%\robeem Agent\instances\{agentKey}\agent.bin` |
| Data, queue, logs | `%ProgramData%\robeem Agent` | `%ProgramData%\robeem Agent\instances\{agentKey}` |
| Status page | 5199 | the next free port from 5200, chosen when it is added and kept in its sealed config |
| Added by | the MSI, as today | the same MSI run with another agent's package, or `robeem.Agent.exe --add-instance` |

One program on disk, N identities. Existing installs keep working untouched (no migration of anything).

## Changes

1. **Instance model** (new `src/robeem.Agent/Instances/`)
   - `AgentInstances`: key validation, service name, folders, `NextFreePort(taken, isFree)`.
   - `InstanceInstaller` with an `IServiceRegistrar` seam (the Windows implementation runs `sc.exe` with fixed arguments, no shell,
     creating the service with `binPath= "<exe>" --instance {key}`, auto start, restart on failure, a description naming the agent).
     Operations: add (seal the config with `StatusPort`/`DataFolder` merged in, register, start), replace the config and restart,
     remove (stop, delete the service, delete its `agent.bin`; the queue is kept, as on uninstall today), list, stop all, start all.
   - Reuse: `ConfigImport.Write`/`WriteRestricted`, `AgentConfigFile.Seal`/`ReadJson`, `AgentConfigProtection`, and
     `AgentOptions.DataFolder` / `StatusPort`, which already bind from the `Agent` section, so the instance's sealed JSON needs no new options.
2. **`src/robeem.Agent/Program.cs`**: a small, testable command-line parser. New verbs `--add-instance <package folder or agent.bin>`,
   `--remove-instance <key>`, `--list-instances`; and `--instance <key>` when run as a service (service name, config and
   `devices.local.json` from the instance folder, the data folder defaults to it). No `--instance` means today's behaviour exactly.
3. **`src/robeem.Agent/ConfigImport.cs`** (run by the MSI after the files are in place): read the package's agent key, then
   - no agent installed yet, or the **same key** as the default agent: today's behaviour (the default instance);
   - **a different key**: add or replace an additional instance (the new rule; before, this silently replaced the first agent);
   - a missing `agent.bin` with an agent already installed still keeps what is installed; a bad file still stops the install.
4. **`installer/Package.wxs`** (the risky part, see *Risks*): deferred custom actions `--stop-instances` before the files are replaced,
   `--start-instances` after the service starts, and `--remove-instances` on uninstall (services and their sealed config; queues kept).
   `UpgradeCode`, the default service and `MajorUpgrade` stay as they are, so existing installs upgrade normally.
5. **Status page**: shows which instance it is (agent name, key, port) in its header and in `/status.json`.
6. **Docs**: `AGENT_SETUP.md` gets "Several agents on one PC" (steps, ports, offline install from USB, how to remove one);
   `CLAUDE.md` gets the instance rules, loses the one-agent-per-PC assumption and gets a roadmap entry.
7. **Not in this change**: Linux and macOS (`install.sh`, the systemd unit and the launchd plist stay single-agent; the same instance idea
   can follow); showing an instance's status port on the robeem Agents screen (it would need a heartbeat field and a migration); a floor
   label on devices. Ask if you want any of these.

## Tests (xUnit, nothing starts a real service)

- `AgentInstances`: names, paths, rejected keys (path characters, empty, too long), port allocation skipping used and busy ports.
- `InstanceInstaller` with a fake registrar: add, replace (restart, port kept), remove (service and `agent.bin` gone, queue kept), list, stop and start all.
- `ConfigImport` decision matrix: the first agent becomes the default; the same key replaces the default; a second key becomes the instance on 5200;
  a third gets 5201; an unusable file stops the install; no file with an agent installed keeps it; the token never appears in output or exceptions.
- The command-line parser; `AgentHostTests` builds the host with an instance key; the status page names its instance.
- The existing suite stays green (`dotnet format` clean, no new warnings; the only known one is NU1903).

## Verification

The MSI cannot be installed from the coding environment (it needs an elevated session), so steps 2 to 5 are done on a PC where you are an administrator.

1. Build and run the tests; publish with `scripts\publish-agent.ps1 -Platform win-x64`.
2. On the PC that already has agent A: run the new MSI with A's package, then check A still works (the upgrade path, default service `RobeemAgent`).
3. Download agent B's package, unzip it whole, run its MSI: `sc query` shows `RobeemAgent` and `RobeemAgent-{keyB}`; `http://127.0.0.1:5199/` and `:5200/` answer, each with its own name; both show Online on the Agents screen.
4. Unplug the network: punch on a machine of each agent; reconnect: both deliver, nothing lost or doubled.
5. `robeem.Agent.exe --list-instances`, then `--remove-instance {keyB}`: its service is gone, A is untouched. Uninstalling from Apps removes every service.

## Risks to watch

- **MSI upgrade while instance services run:** they hold `robeem.Agent.exe` open, so they must be stopped before the files are replaced and started again after (the custom actions above). Windows Installer ordering can only be proven on a real PC.
- Service creation needs the deferred, elevated custom action (it runs as SYSTEM, like the existing config import).
- Port clashes (probed when an instance is added; recorded in its sealed config so a restart keeps it).
- **Behaviour change to announce:** installing a package for **another agent key** on a PC that already has an agent now **adds** an instance instead of replacing the first agent.

## Facts this plan rests on (checked 2026-12-13)

- The service name `RobeemAgent` is set in `src/robeem.Agent/Program.cs` (`UseWindowsService`) and in `installer/Package.wxs` (`ServiceInstall`, `ServiceControl`, `ServiceConfig`).
- `ConfigImport` writes `agent.bin` into the folder of the running exe; `Program.cs` reads `agent.bin` and `devices.local.json` from `AppContext.BaseDirectory`.
- `AgentOptions.DataFolder` and `StatusPort` already exist and bind from the `Agent` section of the configuration.
- The agent key is 12 lower-case hex characters (`AgentTokens.Create`), so it is safe in a service name and a folder name.
- Each agent's queue, state and logs live under its data folder (`Outbox`, `AgentStateStore`, `LogFiles`), so separate data folders keep instances apart.
