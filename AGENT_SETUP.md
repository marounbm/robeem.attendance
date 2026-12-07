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
   It writes `robeem-agent-win-x64.zip` to `src/robeem.Api/agent-packages` (the Api's `Agent:PackagesFolder`; relative paths start at the
   Api's content root). Nothing of any tenant is in it.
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
4. **Agents → Download agent.** The package is the agent already configured for this tenant (`agent.json`: address, tenant, agent key, a
   new token), `install.ps1`, `uninstall.ps1` and a README. Downloading a package again gives the agent a **new token; the one installed
   before stops working**.
5. On the office computer: unzip, open PowerShell **as Administrator** in the folder, run `.\install.ps1`. It installs the Windows service
   `RobeemAgent` (starts with the computer, restarts after a failure) and restricts `agent.json` to the system and administrators.
6. Open `http://127.0.0.1:5199/` on that computer.

## What you see

| Where | What |
|---|---|
| **Agents** (cloud) | Online / Offline / not installed yet, last seen, the computer and version, how many devices, when its package was issued |
| **Devices** (cloud) | *Read by* (agent and address), *Machine* (Connected, Unreachable with the reason, not reported), *Last extraction*, *Punches (last / total)* |
| `http://127.0.0.1:5199/` (office) | Server reachable, punches waiting to be sent, and per machine: connection, last extraction, taken (last / total), delivered, waiting, firmware. `/status.json` is the same as data |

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
