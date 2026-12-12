# The office agent: setup and operation

The machines are in a customer's office; the tenant is online. The cloud cannot reach into the office network, so a small program,
the **agent**, is installed on a computer there. It reads the punch machines on the office network and sends their punches to the tenant
over an outbound, encrypted connection. It keeps what it could not send and sends it when the connection is back.

```
 office computer                                      robeem (cloud)
┌─────────────────────────────┐  HTTPS, outbound   ┌────────────────────────────────┐
│ robeem.Agent (Windows service)│ ───────────────▶ │ api/agent/{tenant}/config      │
│  reads each machine over TCP  │  Bearer token    │                  /heartbeat    │
│  queue on disk (outbox)       │                  │                  /punches      │
│  status page 127.0.0.1:5199   │                  │ → raw → normalized → days      │
└─────────────────────────────┘                  └────────────────────────────────┘
```

## One-time, on the server (whoever runs robeem.Api)

1. Publish the agent: `.\scripts\publish-agent.ps1` (self-contained Windows x64, about 100 MB; the office computer needs no .NET).
   It publishes the agent and builds `installer/robeem.Agent.Installer.wixproj` (WiX, restored from NuGet) around it into
   `robeem-agent-win-x64.msi`, written to `src/robeem.Api/agent-packages` (the Api's `Agent:PackagesFolder`; relative paths start at the
   Api's content root). Nothing of any tenant is in it. `-Version 1.2.0` sets the MSI's version: a newer one upgrades an installed agent,
   the same one replaces it.
2. Outside Development, set `Agent:PublicApiBaseUrl` to the Api's public **https** address. A package is refused (409) rather than made
   with an `http` address, because the agent's token travels in every request.
3. Restart the Api once so that the catalog gets the new connector, **ZKTeco machine (office agent)** (`zkteco-agent`). The migration
   `AddAttendanceAgents` is applied at startup like every other.

## For each office (an integration administrator, in robeem)

1. **Settings → Agents → Make an agent** (e.g. "Head office PC").
2. **Settings → Devices → Set up a device**: vendor *ZKTeco*, connector *ZKTeco machine (office agent)*, transport *Device SDK*, choose the
   agent, then the machine: its name, **address on the office network** and port (4370 when empty), time zone, and what it sends. For a
   ZKTeco machine choose *No types* unless you know its check-in/check-out keys are used correctly: the punches are then typed in order and
   marked as inferred.
3. Map the machine's user ids to employees on the device page (as for any device).
4. **Agents → Download agent.** The package is a zip of the MSI, the `agent.json` made for this tenant and agent (address, tenant, agent
   key, a new token) and a README. Downloading a package again gives the agent a **new token; the one installed before stops working**.
5. On the office computer: **unzip the whole package**, then double-click `robeem-agent-win-x64.msi` and accept the administrator prompt
   (silent: `msiexec /i robeem-agent-win-x64.msi /qn` from an administrator prompt, in the folder). It installs the Windows service
   `RobeemAgent` (starts with the computer, restarts after a failure), copies the `agent.json` that lies beside the installer to the install
   folder (`C:\Program Files\Robeem Agent`) and restricts it to the system and administrators. No PowerShell and no execution policy are
   involved. An `agent.json` that is missing or unusable stops the install with nothing left behind.
6. Open `http://127.0.0.1:5199/` on that computer.

Update: run a newer MSI with a package's `agent.json` beside it. Uninstall: *Settings → Apps → Robeem Attendance Agent* (it removes the
service and `agent.json`; `%ProgramData%\Robeem Agent`, the queue, is kept).

## A folder of exported files (instead of a machine)

Some clocks are read with the maker's own software, which exports a file (CSV, XLS or XLSX). The agent can watch the folder that software
exports to, and send each file to the tenant. It is set up like a machine:

1. **Settings → Devices → Set up a device**: choose the vendor, then the connector **Folder of exported files (office agent)** (Generic
   CSV layout) or **Folder of ZKTeco exports (office agent)** (the ZKTeco export layout), transport *Device SDK*, and the agent.
   *A software whose export looks different needs a connector of its own, made by the platform administrator: key
   `folder-{software}-agent`, with that software's payload format as its default.*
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

The status page shows the folder like a machine, marked *(folder)*: its path, whether it can be opened, and how many **files** wait. The
service runs as the local system account, so the folder must be a **local path**, or a share that computer account may read and write; a
mapped drive letter (`Z:`) does not exist for the service. If the folder cannot be opened the agent says *FolderNotFound* and the Devices
screen shows the reason.

## What you see

| Where | What |
|---|---|
| **Agents** (cloud) | Online / Offline / not installed yet, last seen, the computer and version, how many devices, when its package was issued |
| **Devices** (cloud) | *Read by* (agent and address), *Machine* (Connected, Unreachable with the reason, not reported), *Last extraction*, *Punches (last / total)* |
| `http://127.0.0.1:5199/` (office) | Server reachable, punches waiting to be sent, and per machine: connection, last extraction, taken (last / total), delivered, waiting, firmware. `/status.json` is the same as data |
| `http://127.0.0.1:5199/waiting` (office) | The punches waiting to be sent, a page at a time (10 to 200), in the order they will go: machine, user id, time, type, when taken. Linked from the waiting counts on the status page (`?device=` for one machine). Read only |

*Last extraction* is when punches were last taken from the machine, and the count is how many that took. A round that finds nothing new
changes neither; the heartbeat (every 30 seconds) says the agent and the machine are alive.

## How it behaves

- A ZKTeco machine can only give its whole log, so the agent keeps what it has taken and sends each punch once (the first read goes back 90
  days: `Agent:InitialLookbackDays`, 0 for everything). **It never clears, deletes or changes anything on a machine**; it disables the
  machine only for the instant of a read and always enables it again. The machine stays a second copy.
- Punches are written to disk before they count as taken, and removed only when the server has confirmed them. If the server is down, they
  wait and go out in order when it is back. A batch the server refuses is set aside in `rejected\` in the data folder (it is never sent
  again), and the reason is in the log.
- A machine that cannot be reached is shown *Unreachable* with a fixed reason (refused, timeout, key not accepted, unreadable answer);
  the other machines are still read.
- Times are the machine's own clock, with no offset. The server reads them in the device's time zone.
- Data folder: `%ProgramData%\Robeem Agent` (`state.json`, `outbox\`, `rejected\`, `config-cache.json`). The configuration the server
  sent is cached there, so the agent keeps reading its machines while the server is out of reach.

## The agent's log

The service writes a log file, **one file a day**, to `%ProgramData%\Robeem Agent\logs\agent-yyyyMMdd.log` (for example
`C:\ProgramData\Robeem Agent\logs\agent-20261212.log`), beside the queue. Only the **last ten days are kept**: older files are deleted when
the service starts and every six hours after, by the date in the file name. A line reads
`2026-12-12 09:30:00.123 +02:00 [WRN] robeem.Agent.Sync.FolderPoller: ...`.

It holds what the agent did and what went wrong: punches taken from a machine, files sent, a machine or folder that could not be read, a
server that did not answer or did not accept the token, a file or batch that was refused, and the reason an agent **did not start** (for
example an `agent.json` that is missing or unusable). It never holds the agent's token. The framework's own messages (every HTTP request,
the listening address) are left out. If the status page at `http://127.0.0.1:5199/` does not open, this file says why.

## A machine's communication key

A machine with a communication key (a password) needs it on the agent. The key is never kept in robeem. In the folder the agent is
installed in, create `devices.local.json` (administrators only) and restart the service:

```json
{ "Devices": { "ZK-SIM-1": { "CommKey": 1234 } } }
```

The name is the device's id as set up in robeem.

## Not verified, and not built

- **Verified against the ZKTeco simulator only** (`ZkSimulatorTests`, opt in). The framing and checksum follow pyzk and node-zklib, and the
  communication-key proof follows pyzk, but a real machine's firmware may differ. A machine with a communication key, a record format
  other than 40 bytes, or a log larger than one packet is untested. Try one real machine before relying on it.
- Not built: updating the agent from the server, a list of a machine's users to help map employee ids, real-time push, a history of every
  extraction (only the last and the total), other vendors' drivers (a new driver is a connector row `xxx-agent` and one `IDeviceDriver`).

## Tests

`dotnet test robeem.attendance.slnx` covers the protocol bytes, the queue and state, the whole agent flow (outage, refusals, restart), the
Api's agent endpoints and the package, the gateway against a database, and the Devices and Agents screens. Against a running machine or
the simulator:

```
dotnet test robeem.attendance.slnx --filter "FullyQualifiedName~ZkSimulatorTests" -e ROBEEM_TEST_ZK=localhost:4370 -e ROBEEM_TEST_ZK_HTTP=http://localhost:3030
```

The second variable lets one test make a punch on the simulator (user 1001); leave it out to only read.
