# The office agent: setup and operation

The machines are in a customer's office; the tenant is online. The cloud cannot reach into the office network, so a small program,
the **agent**, is installed on a computer there. It reads the punch machines on the office network and sends their punches to the tenant
over an outbound, encrypted connection. It keeps what it could not send and sends it when the connection is back.

```
 office computer                                      robeem (cloud)
┌─────────────────────────────┐  HTTPS, outbound   ┌────────────────────────────────┐
│ robeem.Agent (a service)      │ ───────────────▶ │ api/agent/{tenant}/config      │
│  reads each machine over TCP  │  Bearer token    │                  /heartbeat    │
│  queue on disk (outbox)       │                  │                  /punches      │
│  status page 127.0.0.1:5199   │                  │ → raw → normalized → days      │
└─────────────────────────────┘                  └────────────────────────────────┘
```

## Platforms

The agent is published for the systems an office computer may run. **Agents → Download agent** offers each one the server has published.

| Platform | Key | Installer in the package | Runs as |
|---|---|---|---|
| Windows 64-bit | `win-x64` | `robeem-agent-win-x64.msi` (in a zip with `agent.bin`) | Windows service `RobeemAgent` |
| Windows 32-bit | `win-x86` | `robeem-agent-win-x86.msi` (in a zip with `agent.bin`) | Windows service `RobeemAgent` |
| Linux 64-bit, ARM 64-bit | `linux-x64`, `linux-arm64` | `.tar.gz` with `install.sh` and `agent.bin` inside | systemd service `robeem-agent` (user `robeem-agent`) |
| macOS Apple silicon, Intel | `osx-arm64`, `osx-x64` | `.tar.gz` with `install.sh` and `agent.bin` inside | launchd daemon `com.robeem.agent` |

## One-time, on the server (whoever runs robeem.Api)

1. Publish the agent: `.\scripts\publish-agent.ps1` (self-contained, about 100 MB per platform; the office computer needs no .NET).
   `-Platform win-x86` (or any key above) publishes one platform only. For Windows it publishes the agent and builds
   `installer/robeem.Agent.Installer.wixproj` (WiX, restored from NuGet) around it into the MSI; for Linux and macOS it makes a
   `robeem-agent-<key>.tar.gz` of `installer/linux` or `installer/macos` and the program. The files are written to
   `src/robeem.Api/agent-packages` (the Api's `Agent:PackagesFolder`; relative paths start at the Api's content root). Nothing of any
   tenant is in them. `-Version 1.2.0` sets the MSI's version: a newer one upgrades an installed agent, the same one replaces it. The
   32-bit and 64-bit MSIs are different products to Windows Installer (each has its own upgrade code); install one of them on a computer.
2. Outside Development, set `Agent:PublicApiBaseUrl` to the Api's public **https** address. A package is refused (409) rather than made
   with an `http` address, because the agent's token travels in every request.
3. Restart the Api once so that the migrations (`AddAttendanceAgents`, `AddAgentSyncNow`) are applied at startup like every other.

## For each office (an integration administrator, in robeem)

1. **Settings → Agents → Make an agent** (e.g. "Head office PC").
2. **Settings → Devices → Set up a device**: vendor *ZKTeco*, connector *ZKTeco*, transport *Device SDK*, choose the
   agent, then the machine: its name, **address on the office network** and port (4370 when empty), time zone, and what it sends. For a
   ZKTeco machine choose *No types* unless you know its check-in/check-out keys are used correctly: the punches are then typed in order and
   marked as inferred.
3. Map the machine's user ids to employees on the device page (as for any device).
4. **Agents → Download agent → (the office computer's system).** The package holds the installer and `agent.bin`: the configuration made
   for this tenant and agent (address, tenant, agent key, a new token), **encrypted**, so the token is not readable text. There is no
   README: the steps are on the Agents screen and below. Downloading a package again gives the agent a **new token; the one installed
   before stops working**.
5. Install, on the office computer, from the **whole** unpacked package (the installer reads `agent.bin` from beside itself):
   - **Windows:** unzip, double-click `robeem-agent-win-x64.msi` (or `-win-x86.msi`) and accept the administrator prompt (silent:
     `msiexec /i robeem-agent-win-x64.msi /qn` from an administrator prompt, in the folder). It installs the service `RobeemAgent` (starts
     with the computer, restarts after a failure) and imports `agent.bin` into the install folder (`C:\Program Files\robeem Agent`), sealed
     to that computer (Windows data protection) and restricted to the system and administrators. No PowerShell and no execution policy are
     involved. An `agent.bin` that is missing or unusable stops the install with nothing left behind.
   - **Linux:** `tar xzf robeem-agent-<tenant>-<key>-linux-x64.tar.gz && cd robeem-agent && sudo ./install.sh`. It installs the program in
     `/opt/robeem-agent`, makes the system user `robeem-agent`, imports `agent.bin` (mode 0600), and enables the systemd service
     `robeem-agent`. The queue and logs are in `/var/lib/robeem-agent`. A watched folder must be readable and writable by `robeem-agent`.
     Needs systemd, and the usual system libraries of .NET (OpenSSL).
   - **macOS:** `tar xzf robeem-agent-<tenant>-<key>-osx-arm64.tar.gz && cd robeem-agent && sudo ./install.sh`. It installs the program in
     `/usr/local/robeem-agent`, clears the download quarantine mark (the program is not signed by Apple), imports `agent.bin`, and starts
     the launchd daemon `com.robeem.agent`. The queue and logs are in `/Library/Application Support/robeem Agent`.
6. Open `http://127.0.0.1:5199/` on that computer.

Update: run a newer installer with a package's `agent.bin` beside it. Uninstall: Windows, *Settings → Apps → robeem Attendance Agent* (it
removes the service and `agent.bin`; `%ProgramData%\robeem Agent`, the queue, is kept); Linux and macOS, `sudo ./uninstall.sh` from the
unpacked folder (the queue and logs are kept).

**How `agent.bin` is protected.** The package's file is AES-256-GCM encrypted with a key compiled into every agent, because the agent has
to open it with no one typing anything. That keeps the token unreadable in a zip, an e-mail or a folder; it does not stop someone who takes
the agent program apart. The copy the installer keeps on the office computer is sealed again to that computer (Windows) or readable only by
its owner (Linux, macOS), so the installed token does not rest on that key. An `agent.json` left by an earlier package is still read when
there is no `agent.bin`, and is deleted when one is imported.

## Next extraction, and Sync now

The **Agents** screen shows each agent's **next extraction**: when it will next read its machines and folders (every 60 seconds; the agent
reports it with each heartbeat, so it is the agent's own clock and it shows only while the agent is online).

**Sync now** is on the agent's own status page, on the office computer (`http://127.0.0.1:5199/`). It reads the machines and folders at
once and sends what it finds, instead of waiting for the next round. There is no Sync now on the **Agents** screen of robeem: it is
pressed where the agent is. The page shows *Sync now is running…* while it works (the page reloads every 10 seconds), then what it did
("Last Sync now on this computer (<time>): Looked at 2 machines and folders: took 7 punches …"). Only that page can press it: a request
that is not addressed to `127.0.0.1`/`localhost`, or that a browser says came from another site, is refused (403). Pressing it while a sync
is running does nothing.

What is written, so that it can be found afterwards:

- **The agent's log** (below): `Sync now pressed on this computer. Reading the machines and folders.`, then the usual lines for each
  machine and file (`Took 2 punches from Front door.`, `Sent export.csv from Exports: 5 punches.`), then
  `Sync now pressed on this computer finished: Looked at 2 machines and folders: took 7 punches from 1 file; 0 punches are still waiting to be sent.` (a warning,
  `finished with problems`, when a machine could not be read or punches are still waiting after a minute).
- **The status page**: *Next extraction* (also per machine) and the last Sync now.

A machine is never read twice at the same time: a Sync now that coincides with the timer waits for it. Nothing about a local Sync now goes
to the server; the punches it sends arrive like any others.

(The Api still has `POST api/attendance/agents/{id}/sync-now`, which an agent hears of with its next configuration and reports back to
the server. The Agents screen no longer has a button for it.)

## A folder of exported files (instead of a machine)

Some clocks are read with the maker's own software, which exports a file (CSV, XLS or XLSX). The agent can watch the folder that software
exports to, and send each file to the tenant. It is set up like a machine:

1. **Settings → Devices → Set up a device**: choose the vendor, then the connector **ZKTeco** (its export layout) or **Folder of exported files (office agent)** (Generic
   CSV layout), transport *Device SDK*, and the agent.
   *The agent reads a device as a folder when its address is a path (`C:\Exports`, `\\server\share`, `/srv/exports`), whatever the connector:
   a vendor's own connector with its payload format as default (such as ZKTeco) serves both its machines and its exported files. A software
   whose export looks different needs a connector of its own, made by the platform administrator, with that software's payload format as its default
   and the `DeviceSdk` transport.*
2. As the device's address, give the **folder's full path on the agent's computer**, e.g. `C:\Exports\Attendance`. Set the **time zone** the
   export's times are in (a time with no offset is read in it), then **map the file's employee ids** to employees on the device page, as
   for any device. Every punch of a file belongs to this device.
3. Save. The agent picks the folder up at its next contact (within a minute).

What the agent does, every round (the server's poll interval, 60 seconds):

- It looks at the files **directly in the folder** (never subfolders), oldest first. It skips hidden files, `~$` and `.` names, `.tmp`
  `.part` `.crdownload` and similar, and any file touched in the last 5 seconds (`Agent:FolderSettleSeconds`), so a file still being
  written is not sent half done.
- It sends the file **whole**. The server reads it with the connector's payload format, exactly as an uploaded file, and lists it in the
  *Uploads* history (no uploader). The file stays where it is until the server has confirmed it, so a server that is down costs nothing.
- Then it **zips the file into the `processed` subfolder** (`export_20261212-101500.zip`, the file inside under its own name) and removes
  the original. A second file with the same name gets its own zip.
- A file the server will not take (empty, over 10 MB, or not readable by the format) is **moved to `rejected`**, with the reason in a
  `.reason.txt` beside it, and is not sent again. Fix the cause and drop the file in again.
- If the file was sent but could not be zipped away, it stays and is **not sent a second time**; after a restart it would be sent again,
  which the server shows as a repeat and normalization ignores (raw storage tolerates duplicates).

The status page shows the folder like a machine, marked *(folder)*: its path, whether it can be opened, and how many **files** wait. On
Windows the service runs as the local system account, so the folder must be a **local path**, or a share that computer account may read and
write; a mapped drive letter (`Z:`) does not exist for the service. If the folder cannot be opened the agent says *FolderNotFound* and the
Devices screen shows the reason.

### A folder on a network share, with a user name and password

For a share the computer account may not open, give the folder its own sign-in. **Nothing is typed or edited on the office computer**: the
sign-in is set on the platform and arrives inside the agent's sealed `agent.bin`, like the agent's token.

1. **The secret, on the server.** Keep the share's user name and password as a JSON secret in the server's secret store (user-secrets in
   Development, Key Vault or an environment variable in production), under `Secrets:{tenant id}:{name}`, for example `Secrets:demo:hr-share`:
   `{"userName": "DOMAIN\\svc-attendance", "password": "the password"}`. It is never in a table and never typed into a screen.
2. **The reference, on the platform.** The folder device's address is the **UNC path** (`\\fileserver\hr\exports\attendance`). In the folder's
   connection (*Connections*, the device's own or its integration's default) set **Secret reference** to the name (`hr-share`).
3. **Deliver it.** *Agents → Download agent* (a new install) or *Agents → More → Download configuration (agent.bin)* (an agent that is
   installed already). The server reads the secret and seals it into `agent.bin` under `Shares`, keyed by the folder's **device id**. Nothing is
   sent if a secret is missing or is not that JSON: the server answers with the reason and **keeps the agent's current token**.
4. **On the office computer, replace the configuration.** Either install again from the new package, or replace the installed `agent.bin`
   with the downloaded one (Windows: `C:\Program Files\robeem Agent\agent.bin`, or `%ProgramData%\robeem Agent\instances\{key}\agent.bin` for an
   instance; Linux `/opt/robeem-agent/agent.bin` and macOS `/usr/local/robeem-agent/agent.bin`, keeping the owner and mode 0600) and restart the
   service (`Restart-Service RobeemAgent`). The agent reads the file at start; a configuration changed on the platform changes nothing there
   until that is done.

Rules:

- The agent takes share sign-ins **only from `agent.bin`**. A `devices.local.json` cannot add or change one, so a person at the computer
  cannot point a folder at another account. Changing a sign-in is a new configuration from the platform.
- **A new configuration carries a new token** (the server stores only a token's hash, so it cannot put the old one back). The configuration that
  was installed stops working until the file is replaced, so download it when you can replace it at once.
- The account needs **read, write and delete** on the folder (the agent zips each file into `processed` and removes the original).
- Each round the agent signs in to the share (`\\fileserver\hr`), reads the folder, and signs out again. It does this with the Windows
  network API, in the service's own session; no drive letter is made.
- `agent.bin` is encrypted (the sign-in is not readable text in the package, on disk or in a zip), and the installer keeps its own copy sealed
  to the computer. The password is never written to the log, the status page, the audit log or an error message, and is not stored by robeem.
  The limits of the encryption are those of the rest of `agent.bin` (see *How `agent.bin` is protected*): it keeps the secret out of sight, it
  does not stop someone who takes the agent apart.
- A wrong user or password, a locked or expired account, or Windows refusing two accounts for one server (error 1219: another program already
  holds a connection to that server under a different account) is reported as *FolderAccessDenied*; a server or share that cannot be found is
  *FolderNotFound*. The log has the Windows error number. A folder that has a sign-in but whose address is not a UNC path is reported as a mistake.
  The server only puts a sign-in on a folder device whose address is a UNC path.
- Windows only.

## Connect now, and the log files (on the office computer)

The agent's status page, `http://127.0.0.1:5199/`, has two more things for the person at that computer:

- **Connect now** calls the server at once, with the very call the agent makes every 30 seconds (its configuration, then the heartbeat), and
  the page answers as soon as it is back (at most 20 seconds): *Connected to https://… in 230 ms. The server accepted this agent and its
  heartbeat, and named 2 machines and folders.* or *Could not connect to … (35 ms): The server could not be reached. (No such host is
  known.)* A token the server does not accept says so, and to download a new package. The answer stays on the page ("Connection test
  (time)") until the next press. It carries no token, and it also refreshes the page's *Server … reachable* line.
- **View the log files** (`/logs`) lists the agent's log files, newest first, with size and last-written time, and each file opens as plain
  text (`/logs/agent-20261213.log`; a file over 1 MB is shown from its end, from a whole line, with a note). Only the agent's own
  `agent-yyyyMMdd.log` files can be opened: any other name, or a path, is not found. The folder is shown on the page
  (`%ProgramData%\robeem Agent\logs` on Windows).

Both, like Sync now, answer only the page itself: a request not addressed to `127.0.0.1`/`localhost`, or that a browser says came from
another site, is refused (403).

**"The server did not accept this agent's token"** (Connect now, or the status page): the server answers, but the token the installed agent
holds is not the current one. **Every download of a package replaces the agent's token** (the earlier one stops working at once), and the
installer takes the new token from the `agent.bin` that lies **beside the `.msi`**. If the `.msi` is run without it (for example by
double-clicking it inside the zip, which opens only that one file), it installs without error and **keeps the token already installed**.
Fix: unzip the whole latest package into a folder and run the `.msi` from that folder; if unsure which package is the latest, download
again, unzip all of it, and install that one (the Agents screen's *Package issued* is when the current token was made).

## Several agents on one Windows computer

One agent can already read **every** machine and folder assigned to it, on any floor, for one tenant. Run more than one only to keep things
apart (a floor, a kind of machine, a risk): each agent has its own token, queue, log files and status page, and one stopping does not stop
the others. Each is a separate agent made on the Agents screen, with its own package.

| | The first agent (the installer's) | Another agent on the same computer (an *instance*) |
|---|---|---|
| Windows service | `RobeemAgent` | `RobeemAgent-{agent key}` (the key is 12 characters, shown on the Agents screen) |
| Program | `C:\Program Files\robeem Agent\robeem.Agent.exe` | **the same file**, started with `--instance {agent key}` |
| Sealed configuration | beside the program | `%ProgramData%\robeem Agent\instances\{agent key}\agent.bin` |
| Queue, state, logs | `%ProgramData%\robeem Agent` | `%ProgramData%\robeem Agent\instances\{agent key}` |
| Status page | `http://127.0.0.1:5199/` | the next free port from `5200` (`5200`, `5201`, ...), chosen when it is added and kept |

**To add one.** Download the second agent's package (*Agents → Download agent*), unzip **all of it** into its own folder, then either:

- run its `.msi` from that folder, as for the first agent (the installer sees that the package is of another agent than the one installed and
  makes an instance instead of replacing the first agent; **this is a change from before, when it replaced the first agent**), or
- from an administrator prompt: `"C:\Program Files\robeem Agent\robeem.Agent.exe" --add-instance "D:\path\to\the\unzipped\package"`. It prints
  the service made and the address of its status page. This needs no installer and is the way to try it first.

A package of the **same** agent as the first replaces the first (a new token, as always). A package of an instance's agent replaces that
instance's configuration and keeps its port; it is restarted.

**To see and remove them** (administrator prompt, same program): `robeem.Agent.exe --list-instances` lists the additional agents (key, name,
status page, whether the service exists); `robeem.Agent.exe --remove-instance {agent key}` stops and deletes that service and its
`agent.bin`, and keeps its queue and logs in its folder (as uninstalling does for the first agent). The first agent and the others are untouched.
Uninstalling from *Settings → Apps* removes every instance's service and `agent.bin`.

**Upgrading the program** (a newer MSI) stops the additional agents before the files are replaced and starts them again afterwards.

**Offline.** An agent keeps working when the link to robeem is down: punches wait in its queue on disk and go out when the link is back (a
punch leaves the queue only when the server confirmed it). The installer is self-contained, so an offline computer can be installed from a copy
of the package on a USB drive; the agent sends what it holds when it can reach the server.

**Not for Linux and macOS** (`install.sh`, the systemd unit and the launchd plist stay one agent per computer). The Agents screen does not show an
instance's status page port; open it on that computer.

## Deleting an agent

**Agents → More → Delete** removes an agent nothing uses (`DELETE api/attendance/agents/{id}`). It is refused, with the reason, when:

- **a connection names it**, whatever the state of the connection or its integration (the connection's `agentId` setting holds the agent's key, so
  the database would be left pointing at nothing): choose another agent for those connections, or remove them, first; or
- **it is online** (it called the server within the last minute and a half): switch it off, and uninstall it on its computer, first.

The button is disabled, with the reason as its tooltip, while either holds. Deleting is permanent and is recorded in the audit log
(`AgentChanged`: "Agent 'name' (key) deleted"). An agent still installed somewhere is refused from then on (401), like one that is switched off.

## What you see

| Where | What |
|---|---|
| **Agents** (cloud) | Online / Offline / not installed yet, last seen, **next extraction**, the computer, platform and version, how many devices, when its package was issued, and **Download agent** |
| **Devices** (cloud) | *Read by* (agent and address), *Machine* (Connected, Unreachable with the reason, not reported), *Last extraction* (the punch counts, time zone, model, software and SDK are on the device's own page, not in the grid) |
| `http://127.0.0.1:5199/` (office) | Server reachable, next extraction, the **Sync now** button and its last result, punches waiting to be sent, and per machine: connection, last and next extraction, taken (last / total), delivered, waiting, firmware. `/status.json` is the same as data |
| `http://127.0.0.1:5199/waiting` (office) | The punches waiting to be sent, a page at a time (10 to 200), in the order they will go: machine, user id, time, type, when taken. Linked from the waiting counts on the status page (`?device=` for one machine). Read only |

*Last extraction* is when punches were last taken from the machine, and the count is how many that took. A round that finds nothing new
changes neither; the heartbeat (every 30 seconds) says the agent and the machine are alive.

## How it behaves

- A ZKTeco machine can only give its whole log, so the agent remembers every punch it has taken, one by one (the file
  `punches-{device id}.bin` in the data folder), and sends each punch once **whatever its date**: a punch back-dated by a wrong device clock, a
  clock corrected backwards or a late upload is taken the first time it appears, and nothing is sent twice, also after a restart. The first read
  of a machine goes back 90 days (`Agent:InitialLookbackDays`, 0 for everything). **It never clears, deletes or changes anything on a
  machine**; it disables the machine only for the instant of a read and always enables it again. The machine stays a second copy.
- **Punch memory (per machine).** On the machine's form (*Devices*, *Set up a device*) **Punch memory (days)** says how far back its punches
  are looked at and how long they are remembered: 730 days (two years) unless changed, 0 for no limit, otherwise 30 to 3650. A punch older
  than that is not taken, and the log says how many (`... 1 skipped (older than 2024-12-24 ...)`). Raise it, or give 0, for a machine that is
  never cleared and whose history matters; a longer memory only makes the agent's file larger (12 bytes a punch). The agent has the value
  with its configuration, within one heartbeat of saving it.
- **The agent's log says what a read left out.** `Front door: 4 read, 1 new, 3 skipped (already taken).` is written when something is taken or
  the counts change, not every minute. After an upgrade from an agent that decided by the newest punch taken, the punches that agent had
  skipped are taken once (a warning says how many) and the rest are not sent again.
- Punches are written to disk before they count as taken, and removed only when the server has confirmed them. If the server is down, they
  wait and go out in order when it is back. A batch the server refuses is set aside in `rejected\` in the data folder (it is never sent
  again), and the reason is in the log.
- A machine that cannot be reached is shown *Unreachable* with a fixed reason (refused, timeout, key not accepted, unreadable answer);
  the other machines are still read.
- Times are the machine's own clock, with no offset. The server reads them in the device's time zone.
- Data folder: `%ProgramData%\robeem Agent` on Windows, `/var/lib/robeem-agent` on Linux, `/Library/Application Support/robeem Agent` on
  macOS (`state.json`, `sync-state.json`, `outbox\`, `rejected\`, `config-cache.json`, `logs\`). The configuration the server sent is
  cached there, so the agent keeps reading its machines while the server is out of reach.

## The agent's log

The service writes a log file, **one file a day**, to `logs\agent-yyyyMMdd.log` in the data folder (on Windows, for example
`C:\ProgramData\robeem Agent\logs\agent-20261212.log`), beside the queue. Only the **last ten days are kept**: older files are deleted when
the service starts and every six hours after, by the date in the file name. A line reads
`2026-12-12 09:30:00.123 +02:00 [WRN] robeem.Agent.Sync.FolderPoller: ...`.

It holds what the agent did and what went wrong: punches taken from a machine, files sent, every Sync now (pressed, and finished), a machine or
folder that could not be read, a server that did not answer or did not accept the token, a file or batch that was refused, and the reason
an agent **did not start** (for example an `agent.bin` that is missing or cannot be opened). It never holds the agent's token. The
framework's own messages (every HTTP request, the listening address) are left out. If the status page at `http://127.0.0.1:5199/` does not
open, this file says why. On Linux, `journalctl -u robeem-agent` has the service's console output as well.

## A machine's communication key

A machine with a communication key (a password) needs it on the agent. The key is never kept in robeem. In the folder the agent is
installed in, create `devices.local.json` (administrators only) and restart the service:

```json
{ "Devices": { "ZK-SIM-1": { "CommKey": 1234 } } }
```

The name is the device's id as set up in robeem. This file is the one thing still kept by hand on the computer, and only for a machine's
communication key. A network share's sign-in cannot be put here: it comes from the platform inside `agent.bin`.

## Not verified, and not built

- **A share with a user name and password: not tried against a real file server.** The choice of when to sign in, the error codes and the
  mapping of Windows error numbers, the secret resolution and the sealed delivery are tested; the `WNetAddConnection2` call itself needs a
  share. Check once: set the secret and the connection's secret reference, download the configuration, replace `agent.bin`, restart the
  service, drop a file in the share and see it zipped into `processed`; then use a wrong password in the secret, download again and see
  *FolderAccessDenied* on the Devices screen.
- **Verified against the ZKTeco simulator only** (`ZkSimulatorTests`, opt in). The framing and checksum follow pyzk and node-zklib, and the
  communication-key proof follows pyzk, but a real machine's firmware may differ. A machine with a communication key, a record format
  other than 40 bytes, or a log larger than one packet is untested. Try one real machine before relying on it.
- **Several agents on one computer: not installed on a real computer yet.** The instance logic (names, folders, ports, the add / replace /
  remove / list verbs, what the installer decides for a package) is tested against a fake service manager, and the MSI builds, but creating a
  real Windows service (`sc.exe`) and the ordering of the installer's stop, import and start steps during an upgrade can only be proven on a
  computer where you are an administrator. Check, in order: upgrade a computer that has the first agent; add a second agent with
  `--add-instance`, then with its `.msi`; `sc query` shows both services and `:5199` and `:5200` answer; unplug the network, punch on a
  machine of each agent, reconnect, and both deliver; `--list-instances`, `--remove-instance`; uninstall removes every service. One thing to
  watch: running the same `.msi` again on a computer that already has it may open Windows Installer's maintenance mode instead of importing the
  package; if so use `--add-instance`.
- **Installing on the other systems is not verified.** The Windows 32-bit MSI, the Linux archives (`install.sh`, the systemd unit) and the
  macOS archives (`install.sh`, the launchd plist) are built by `publish-agent.ps1` and the packages are tested (contents, modes, the
  sealed configuration), but they have not been installed on a real computer of that kind. The installers need one try each; the macOS
  agent is also not signed or notarized, so a download that keeps its quarantine mark is held back by Gatekeeper.
- Not built: updating the agent from the server, a list of a machine's users to help map employee ids, real-time push, a history of every
  extraction (only the last and the total), other vendors' drivers (a new driver is a connector row `xxx-agent` and one `IDeviceDriver`),
  Windows on ARM, and a Sync now that starts in less than a heartbeat (the agent has to call to hear of it).

## Tests

`dotnet test robeem.attendance.slnx` covers the protocol bytes, the queue and state, the whole agent flow (outage, refusals, restart, Sync
now), the sealed configuration and its import, the Api's agent endpoints and the packages of each platform, the gateway against a database,
and the Devices and Agents screens. Against a running machine or the simulator:

```
dotnet test robeem.attendance.slnx --filter "FullyQualifiedName~ZkSimulatorTests" -e ROBEEM_TEST_ZK=localhost:4370 -e ROBEEM_TEST_ZK_HTTP=http://localhost:3030
```

The second variable lets one test make a punch on the simulator (user 1001); leave it out to only read.
