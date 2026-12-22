# Updating the robeem Attendance demo server (IIS)

How to put a **new version** on the demo server that [`DEPLOYMENT_IIS.md`](DEPLOYMENT_IIS.md) installed. That guide is the first-time installation; this one is the repeatable update, start to finish. It uses the same names:

| Item | Value |
|---|---|
| Server folder | `C:\inetpub\robeem-attendance-poc` (`api`, `web`, `logs`; this guide adds `releases`) |
| Live modules (what an update replaces) | Api: `C:\inetpub\robeem-attendance-poc\api`, Web: `C:\inetpub\robeem-attendance-poc\web` |
| Sites / app pools | `robeem-attendance-poc-api`, `robeem-attendance-poc-web` |
| URLs | Web `https://preview.robeem.com:8080`, Api `https://preview.robeem.com:9080` |
| Database / role | `robeem_attendance_poc` / `robeem_attendance_poc_user` (tenant id `poc`, also the prime tenant) |

> **Status of this procedure.** It was written from `DEPLOYMENT_IIS.md` and the code, and has **not yet been run on the server**. Run it once, read what each step prints, and correct this file where the server differs.

The demo database may be wiped, so there are three ways to treat the data (step 5). The rest is the same for all three.

| Mode | What happens to the data | Use it when |
|---|---|---|
| **A. Keep the data** | New migrations are applied on top of what is there. | The demo data is worth keeping and the update only adds features. |
| **B. Fresh database** | The database is dropped and created again; the Api rebuilds the schema, seed data and catalog. | Something is inconsistent, or you want a clean demo. **Recommended default**: it also proves that the whole migration chain builds an empty database. |
| **C. Keep configuration, delete attendance data** | The *Delete all data* screen removes punches, records, exceptions, corrections and so on; integrations, devices, mappings, policies, rules and employees stay. | The set-up is right and only the imported attendance should go. |

---

## 1. On the build machine: make the release

Requirements: .NET SDK 11, a clean checkout of the commit to deploy.

```powershell
cd D:\Workplace\robeem\robeem.attendance
git status --short                      # must print nothing: deploy a commit, not a working tree
dotnet test robeem.attendance.slnx -c Release          # about 3 minutes; must be green

$commit = git rev-parse --short HEAD
$stamp  = Get-Date -Format 'yyyyMMdd-HHmm'
$name   = "$stamp-$commit"
$out    = "D:\@Deliveries\robeem.attendance\$name"

dotnet publish src/robeem.Api -c Release -o "$out\robeem-api"
dotnet publish src/robeem.Web -c Release -o "$out\robeem-web"

# Never ship the developer settings: they add the demo/acme tenants and the development user.
Remove-Item "$out\robeem-api\appsettings.Development.json", "$out\robeem-web\appsettings.Development.json" -ErrorAction SilentlyContinue

# A marker of what is on the server (not under wwwroot, so it is not served).
$commit | Set-Content "$out\robeem-api\VERSION.txt"
$commit | Set-Content "$out\robeem-web\VERSION.txt"

Compress-Archive -Path "$out\robeem-api", "$out\robeem-web" -DestinationPath "$out.zip"
"$out.zip"; $name
```

Write down the release name (`$name`, for example `20261205-0930-ef415e0`). Copy the zip to the server, for example to `C:\deploy\`.

### 1a. Only if the office agent changed: publish its installers

Needed when the release changes anything under `src\robeem.Agent`, `src\robeem.Contracts` (the agent uses it) or `installer\`. A release that does not touch them leaves the installers on the server as they are. Existing agents are not updated by this: an installed agent keeps running until someone installs the new MSI (there is no auto-update).

```powershell
# Give a changed agent a higher version than the one installed, so that the MSI upgrades it (same version: it repairs).
.\scripts\publish-agent.ps1 -Version 1.2.0 -Output "D:\@Deliveries\robeem.attendance\$name-agent"
Compress-Archive -Path "D:\@Deliveries\robeem.attendance\$name-agent\*" -DestinationPath "D:\@Deliveries\robeem.attendance\$name-agent.zip"
```

Copy that zip to the server too. The installers are about 100 MB per platform: publish one platform with `-Platform win-x64` when only that one is used.

If the release adds a migration, note the newest one; step 7 checks the server reached it:

```powershell
Get-ChildItem src\robeem.Infrastructure\Persistence\Migrations -Filter '2*.cs' |
  Where-Object Name -notlike '*.Designer.cs' | Sort-Object Name | Select-Object -Last 1 -ExpandProperty BaseName
```

---

## 2. On the server: unpack the release

Run PowerShell **as Administrator**. Keep every release in its own folder, so that a rollback is a copy.

```powershell
$root    = 'C:\inetpub\robeem-attendance-poc'
$release = '<release name from step 1>'
$zip     = "C:\deploy\$release.zip"

Unblock-File $zip                       # a zip copied over the network is marked as downloaded
New-Item -ItemType Directory -Force "$root\releases\$release" | Out-Null
Expand-Archive $zip "$root\releases\$release"

# robeem-api and robeem-web must sit directly in the release folder, each with web.config and the dll.
Test-Path "$root\releases\$release\robeem-api\robeem.Api.dll", "$root\releases\$release\robeem-web\robeem.Web.dll"   # True, True
```

---

## 3. Pre-flight: the settings the new version needs

The settings live on the **app pools** (`DEPLOYMENT_IIS.md` section 5), not in the folders, so an update does not touch them. Check that none is missing. Only names are printed, no passwords:

```powershell
Import-Module WebAdministration
$required = 'ASPNETCORE_ENVIRONMENT', 'Authentication__DevelopmentUser__Enabled', 'Tenancy__AllowUnauthenticatedTenantSelection',
            'Tenancy__DefaultTenantId', 'Tenancy__PrimeTenantId', 'Catalog__PrimeApiBaseUrl', 'Catalog__ServiceKey',
            'Database__InitializeOnStartup', 'Tenancy__Tenants__0__Id', 'Tenancy__Tenants__0__Name', 'Tenancy__Tenants__0__ConnectionString'
$have = Get-WebConfiguration -PSPath 'MACHINE/WEBROOT/APPHOST' `
          -Filter "system.applicationHost/applicationPools/add[@name='robeem-attendance-poc-api']/environmentVariables/add" |
        Select-Object -ExpandProperty name
$required | Where-Object { $_ -notin $have }        # must print nothing
```

If a name is listed, set it before going on: the Api refuses to start without the catalog and prime-tenant settings.

### 3.1 A server installed before the prime tenant (`Tenancy__PrimeTenantId`, `Catalog__*` missing)

The first version on the demo server predates the catalog move to the prime tenant, so the check lists `Tenancy__PrimeTenantId`, `Catalog__PrimeApiBaseUrl` and `Catalog__ServiceKey`. Set them on the **Api pool** (they are not needed on the Web pool). The values are the ones of `DEPLOYMENT_IIS.md` section 5.2 for this one-tenant server:

| Variable | Value | Why |
|---|---|---|
| `Tenancy__PrimeTenantId` | `poc` | The server has one tenant, so it is its own prime tenant: it owns the attendance catalog, which lives in its database. |
| `Catalog__PrimeApiBaseUrl` | `https://preview.robeem.com:9080/` | The Api calls its own `api/catalog` endpoints. The server must resolve this name and trust its certificate (the Web already depends on the same). |
| `Catalog__ServiceKey` | random, 32 characters or more | Sent by the calling Api and checked by the prime Api. Nothing else needs a copy. |

```powershell
Import-Module WebAdministration
$appcmd = "$env:windir\system32\inetsrv\appcmd.exe"
function Set-PoolEnv([string]$Pool, [string]$Name, [string]$Value) {
    $section = '-section:system.applicationHost/applicationPools'
    & $appcmd set config $section "/-[name='$Pool'].environmentVariables.[name='$Name']" /commit:apphost 2>$null | Out-Null   # fails quietly when not set yet
    & $appcmd set config $section "/+[name='$Pool'].environmentVariables.[name='$Name',value='$Value']" /commit:apphost | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Could not set $Name on $Pool." }
}

$api = 'robeem-attendance-poc-api'
Set-PoolEnv $api 'Tenancy__PrimeTenantId'   'poc'
Set-PoolEnv $api 'Catalog__PrimeApiBaseUrl' 'https://preview.robeem.com:9080/'
# A random key. Not `RandomNumberGenerator]::GetBytes(48)`: that static method exists only in PowerShell 7; the server's Windows PowerShell 5.1 has none.
$bytes = New-Object byte[] 48
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($bytes)
$rng.Dispose()
Set-PoolEnv $api 'Catalog__ServiceKey'      ([Convert]::ToBase64String($bytes))
Remove-Variable bytes, rng

# The check of step 3 again: it must now print nothing.
$have = Get-WebConfiguration -PSPath 'MACHINE/WEBROOT/APPHOST' `
          -Filter "system.applicationHost/applicationPools/add[@name='$api']/environmentVariables/add" | Select-Object -ExpandProperty name
$required | Where-Object { $_ -notin $have }
```

- Each `Set-PoolEnv` recycles the Api pool. That is harmless now: the old version is still running and ignores these settings.
- Running the block again replaces the key, which is harmless too.
- Values cannot contain a single quote, comma, square bracket or double quote (the `appcmd` syntax); the base64 key does not.
- **Use mode B (fresh database) in step 5 for this update.** A database from before the catalog move would be changed by the migration `MoveCatalogToPrime`, which cannot be undone and drops any catalog changes made inside the tenant. Mode B rebuilds the schema and the catalog from nothing, and proves that the whole migration chain works on an empty database. Mode A is safe only after this update has been done once.

**Keep `Database__InitializeOnStartup` set to `true` on this server.** The migrations and the seed contributors are idempotent, so the Api may run them at every start. That removes the "turn it on for an upgrade, off afterwards" step. (Changing a pool's environment variable recycles it, which is another reason not to toggle it.)

Two optional switches, off on the server because `appsettings.Development.json` is not deployed (they are on only on a developer machine). Set them on the Api pool only if you want the screens:

| Variable | Screen |
|---|---|
| `Attendance__DataReset__Enabled` = `true` | *System → Delete all data* (mode C, and a quick reset any time) |
| `Attendance__TestEmployees__Enabled` = `true` | *System → Load test employees* / *Delete test employees* (CSV in `tests\scenario-data`) |

### 3.1a The office agent's installers (optional)

If the server hands out the office agent (*Agents → Download agent*), two more settings belong on the **Api pool**. They are not in the required list above, because the Api starts without them; the *Download agent* button then answers 409.

| Variable | Value |
|---|---|
| `Agent__PackagesFolder` | `C:\inetpub\robeem-attendance-poc\agent-packages`, a folder **outside** `api` (step 6 empties `api`) |
| `Agent__PublicApiBaseUrl` | `https://preview.robeem.com:9080/` (must be https) |

```powershell
Set-PoolEnv 'robeem-attendance-poc-api' 'Agent__PackagesFolder'   "$root\agent-packages"     # the helper of 3.1
Set-PoolEnv 'robeem-attendance-poc-api' 'Agent__PublicApiBaseUrl' 'https://preview.robeem.com:9080/'
```

The folder, its permission and the installers themselves are set up once as in `DEPLOYMENT_IIS.md` section 5.4. An update replaces them only when the agent itself changed (step 1a and step 6a). A server that kept its installers inside `api` (the default, `agent-packages` under the Api) **loses them at step 6**: move them out first.

### 3.2 A separate prime tenant (`prime`) that owns the catalog

3.1 made `poc` its own prime tenant, which is enough to run. To keep the platform catalog (vendors, connectors, transports, device types, payload formats) apart from the company's data, as the developer machines do (`demo`, `acme`, `prime`), create a **second tenant, `prime`**, with its own database, and name it as the prime. Both tenants are then served by the same Api; `poc` reads the catalog by calling the Api's `api/catalog` endpoints, and only the prime tenant can change it (the *Vendors*, *Connectors*, *Transports* and *Device types* screens, which are shown while the prime tenant is the current one).

| Item | Value |
|---|---|
| Database | `robeem_attendance_prime` |
| Login role | `robeem_attendance_prime_user` |
| Tenant id / name | `prime` / `robeem (prime tenant)` |
| Tenant index in the settings | `1` (`poc` stays `0`) |

Do it **before** the first start of the new version (steps 4–7), together with mode B. The databases are separate, so each tenant has its own role; the prime database's password is not the `poc` one.

**1. Create the role and the database** (as `postgres`; `\password` asks for the password twice and keeps it out of the shell history):

```powershell
$psql = 'C:\Program Files\PostgreSQL\17\bin'      # adjust to the installed version
& "$psql\psql.exe" -h localhost -p 5432 -U postgres
```

```sql
CREATE ROLE robeem_attendance_prime_user LOGIN;
\password robeem_attendance_prime_user
CREATE DATABASE robeem_attendance_prime OWNER robeem_attendance_prime_user ENCODING 'UTF8';
\q
```

Use a strong password without spaces or semicolons. The role owns the database and needs no superuser rights; the Api creates the `HR`, `Attendance` and `Catalog` schemas itself.

**2. Add the tenant to the Api pool and name it the prime.** The password is typed at a prompt (the helper of 3.1 must be defined in this window):

```powershell
$api = 'robeem-attendance-poc-api'
$secure = Read-Host 'Password of robeem_attendance_prime_user' -AsSecureString
$dbPassword = [System.Runtime.InteropServices.Marshal]::PtrToStringAuto([System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure))

Set-PoolEnv $api 'Tenancy__Tenants__1__Id'               'prime'
Set-PoolEnv $api 'Tenancy__Tenants__1__Name'             'robeem (prime tenant)'
Set-PoolEnv $api 'Tenancy__Tenants__1__ConnectionString' "Host=localhost;Port=5432;Database=robeem_attendance_prime;Username=robeem_attendance_prime_user;Password=$dbPassword"
Set-PoolEnv $api 'Tenancy__PrimeTenantId'                'prime'     # replaces the 'poc' of 3.1
Remove-Variable dbPassword, secure

# The default tenant stays poc; Catalog__PrimeApiBaseUrl and Catalog__ServiceKey stay as set in 3.1.
Get-WebConfiguration -PSPath 'MACHINE/WEBROOT/APPHOST' `
  -Filter "system.applicationHost/applicationPools/add[@name='$api']/environmentVariables/add" |
  Where-Object name -like 'Tenancy__*' |
  Select-Object name, @{ n = 'value'; e = { $_.value -replace 'Password=[^;]*', 'Password=***' } }
```

The list must show `Tenancy__PrimeTenantId` = `prime` and tenants `0` (`poc`) and `1` (`prime`), each with an id, a name and a connection string.

**3. Start as in step 7.** At startup the Api migrates **both** tenant databases (the prime tenant is also an ordinary tenant), then creates and seeds the catalog in the prime tenant's database only. Check it:

```powershell
& "$psql\psql.exe" -h localhost -p 5432 -U robeem_attendance_prime_user -W -d robeem_attendance_prime -c "SELECT schema_name FROM information_schema.schemata WHERE schema_name IN ('HR','Attendance','Catalog') ORDER BY 1;"
& "$psql\psql.exe" -h localhost -p 5432 -U robeem_attendance_poc_user  -W -d robeem_attendance_poc  -c "SELECT schema_name FROM information_schema.schemata WHERE schema_name IN ('HR','Attendance','Catalog') ORDER BY 1;"
```

The prime database lists `Attendance`, `Catalog` and `HR`; the `poc` database lists `Attendance` and `HR` and **no** `Catalog`. Then:

```powershell
Invoke-RestMethod 'https://preview.robeem.com:9080/api/tenants' | Select-Object id, name                 # poc and prime
Invoke-RestMethod 'https://preview.robeem.com:9080/api/tenants/current' -Headers @{ 'X-Tenant-Id' = 'prime' }   # isPrime = True
Invoke-RestMethod 'https://preview.robeem.com:9080/api/tenants/current' -Headers @{ 'X-Tenant-Id' = 'poc' }     # isPrime = False
```

In the Web, choose the tenant in the tenant picker: **`robeem (prime tenant)`** to manage the catalog, **`Robeem Attendance PoC`** for the company's data. The demo's employees, schedules and punches go in `poc`; the prime tenant holds only the catalog.

Notes:

- **Do not change the prime on a database that already holds a catalog.** The catalog lives in the prime tenant's database, so naming a different prime later leaves the old catalog behind and the new one empty (until seeded). Decide it once; for this demo, do it with mode B.
- The catalog is read over HTTP, so a stopped or failing Api stops catalog reads (ingestion, normalization, forms) in `poc` too. With one Api that is the same process.
- Back-ups (step 4) and the removal of a tenant follow `DEPLOYMENT_IIS.md` sections 4.3 and 4.4, once for each database.

---

## 4. Back up, stop the sites

```powershell
$psql   = 'C:\Program Files\PostgreSQL\17\bin'      # adjust to the installed version
$backup = "C:\deploy\backups\robeem_attendance_poc-$(Get-Date -Format 'yyyyMMdd-HHmm').dump"
New-Item -ItemType Directory -Force (Split-Path $backup) | Out-Null

# Asks for the role's password. Skip this for mode B if the demo data is not wanted back.
& "$psql\pg_dump.exe" -h localhost -p 5432 -U robeem_attendance_poc_user -W -Fc -f $backup robeem_attendance_poc

foreach ($site in 'robeem-attendance-poc-web', 'robeem-attendance-poc-api') {
    Stop-Website $site
    Stop-WebAppPool $site -ErrorAction SilentlyContinue
    while ((Get-WebAppPoolState $site).Value -ne 'Stopped') { Start-Sleep -Seconds 1 }   # until the dlls are released
}
```

The Web is stopped first and the Api second, so no request reaches the Api while it is going down. A stopped site shows a plain error page: do this when nobody is using the demo.

---

## 5. Prepare the database (choose a mode)

### Mode A. Keep the data

Nothing to do now. The new migrations are applied by the Api when it starts (step 7).

### Mode B. Fresh database

This **destroys** everything in `robeem_attendance_poc`: employees, attendance, rules, and the catalog (it is rebuilt and re-seeded by the Api). `WITH (FORCE)` closes any connection still open.

```powershell
& "$psql\psql.exe" -h localhost -p 5432 -U postgres -c "DROP DATABASE IF EXISTS robeem_attendance_poc WITH (FORCE);"
& "$psql\psql.exe" -h localhost -p 5432 -U postgres -c "CREATE DATABASE robeem_attendance_poc OWNER robeem_attendance_poc_user ENCODING 'UTF8';"
```

Each command asks for the `postgres` password. The role keeps its password; only the database is replaced, so the connection string on the pool does not change. After the first start (step 7) the database holds the schema, the default policy, the *Standard Week* schedule and the catalog, and no employees: add some (the *Employees* screen, or *Load test employees* from `tests\scenario-data\employees.csv`).

### Mode C. Keep the configuration, delete the attendance data

Done **after** the new version runs (step 7): open *System → Delete all data*, type the tenant id (`poc`) and confirm. It needs `Attendance__DataReset__Enabled=true` (step 3). It keeps integrations, connections, devices, employee-id mappings, policies, rule sets, pay periods, employees and the audit log.

---

## 6. Replace the files

`robocopy /MIR` makes each site folder an exact copy of the release, so files the new version no longer has are removed (a plain copy over the old folder leaves stale dlls behind). `logs` is a sibling folder and is not touched. `appsettings.Production.json`, if you use one, is excluded from the copy and the purge.

```powershell
function Sync-Site([string]$From, [string]$To) {
    robocopy $From $To /MIR /XF appsettings.Production.json /NFL /NDL /NJH /NP
    if ($LASTEXITCODE -ge 8) { throw "robocopy failed ($LASTEXITCODE) for $To" }   # 0-7 are success codes
}
Sync-Site "$root\releases\$release\robeem-api" "$root\api"
Sync-Site "$root\releases\$release\robeem-web" "$root\web"

Get-Content "$root\api\VERSION.txt", "$root\web\VERSION.txt"            # the commit you built
Test-Path "$root\api\appsettings.Development.json", "$root\web\appsettings.Development.json"   # False, False
```

The folder permissions of `DEPLOYMENT_IIS.md` step 4 stay: the folders are kept and new files inherit them.

`web.config` is regenerated by every publish, so the optional `stdoutLogEnabled` of its step 8 is off again. Turn it on in `$root\api\web.config` only if you need to find a startup problem, and off afterwards.

### 6a. Only if you published installers in step 1a

The installers live outside the two site folders, so the copy above neither removes nor updates them. Replace them without stopping anything (the Api reads the folder on every download):

```powershell
$agentZip = "C:\deploy\$release-agent.zip"
Unblock-File $agentZip
Expand-Archive $agentZip "$root\agent-packages" -Force          # adds and replaces; platforms you did not publish stay as they were
Get-ChildItem "$root\agent-packages" | Select-Object Name, Length, LastWriteTime
```

---

## 7. Start and verify

Start the **Api first**: it migrates the database (and in mode B creates the schema), then seeds the catalog.

```powershell
Start-WebAppPool robeem-attendance-poc-api
Start-Website    robeem-attendance-poc-api

# The first start can take a minute (migrations). Wait for the tenant list to answer.
$ok = $false
foreach ($i in 1..30) {
    try { $r = Invoke-RestMethod 'https://preview.robeem.com:9080/api/tenants'; $ok = $true; break } catch { Start-Sleep -Seconds 4 }
}
if (-not $ok) { throw 'The Api did not answer. See "If it does not start" below.' }
$r | Select-Object id, name                      # must list the PoC tenant

Start-WebAppPool robeem-attendance-poc-web
Start-Website    robeem-attendance-poc-web
```

Check the migrations reached the newest one (compare with the name noted in step 1):

```powershell
& "$psql\psql.exe" -h localhost -p 5432 -U robeem_attendance_poc_user -W -d robeem_attendance_poc -c `
  "SELECT (SELECT max(""MigrationId"") FROM public.""__EFMigrationsHistory"") AS tenant_schema, (SELECT max(""MigrationId"") FROM ""Catalog"".""__CatalogMigrationsHistory"") AS catalog;"
```

Then open `https://preview.robeem.com:8080` and check:

1. The home page and the tenant open; the *Act as* screen lets you pick an employee.
2. **System → Background jobs** lists runs after a few minutes (normalization every few seconds).
3. The screens of the change you shipped (see below).
4. After mode B or C: load or add employees and upload a punch file (*Upload attendance*) so the demo has data again.

### Checks for the release of 2026-12-22

These are specific to that release; replace them with the checks of the next one. Before it: the release of 2026-12-05 (`ef415e0`: the *Punches* filter, correction drafts, *Ignore* on a *No punch* line).

- **Agents** (`/Agents`): each agent has an **Open locally** button (it links to `http://127.0.0.1:5199/`, which answers only on the agent's own computer, so only check that the link is there).
- **Agents → Download agent**: the platforms whose installers are in the packages folder (3.1a, 6a) are enabled. A greyed platform means the file is missing from the folder, or the Api pool cannot read it. Use a test agent: a download replaces the agent's token.
- **Devices → Set up a device** with vendor *ZKTeco*: the one connector *ZKTeco* offers the *Device SDK* transport (machines) and also reads an exported file. A catalog made before this release keeps its old `zkteco-agent` and `folder-zkteco-agent` connectors (the seeder never deletes); see `CLAUDE.md` for moving them, in the prime tenant.
- **A UNC folder device** (a network share with its own sign-in) needs the secret its connection names under `Secrets__<tenant>__<reference>` on the Api pool, as `{"userName": "...", "password": "..."}`; otherwise *Download agent* and *Download configuration* answer 409 naming the secret. Skip this if no agent reads a share.
- **Migrations.** A server on the release of 2026-12-05 gets two: `AddAttendanceAgents` and `AddAgentSyncNow` (the newest; it is what step 1's command prints). Both are in the history table after the first start, and the `AttendanceAgent` table exists in the tenant's `Attendance` schema.

### If it does not start

- The Windows Event Log, source *IIS AspNetCore Module*, names the exception. For a file, set `stdoutLogEnabled="true"` in `$root\api\web.config` (`stdoutLogFile="..\logs\api-stdout"`), recycle the pool, read `$root\logs`, and turn it off again.
- `...only allowed in Development`: `ASPNETCORE_ENVIRONMENT` is not `Development` on the Api pool.
- A missing catalog or prime-tenant setting: run the check of step 3.
- `password authentication failed`, or the database does not exist: the connection string on the pool, or mode B's `CREATE DATABASE` did not run.
- `HTTP Error 500.19, 0x8007000d`: the ASP.NET Core Module is missing; see `DEPLOYMENT_IIS.md` section 2.
- A migration fails half-way: the error is in the log; restore the backup of step 4 (modes A and C) or run mode B again, and tell the developer which migration it was.

---

## 8. Rollback

The previous release is still in `$root\releases`.

```powershell
$previous = '<an older release folder name>'
foreach ($site in 'robeem-attendance-poc-web', 'robeem-attendance-poc-api') {
    Stop-Website $site; Stop-WebAppPool $site -ErrorAction SilentlyContinue
    while ((Get-WebAppPoolState $site).Value -ne 'Stopped') { Start-Sleep -Seconds 1 }
}
Sync-Site "$root\releases\$previous\robeem-api" "$root\api"
Sync-Site "$root\releases\$previous\robeem-web" "$root\web"
```

Migrations are never reversed. If the failed release applied one, also put the data back: restore the dump, or use mode B (the previous code builds its own schema).

```powershell
# restore the step 4 dump into an empty database (mode B's two commands first), then:
& "$psql\pg_restore.exe" -h localhost -p 5432 -U robeem_attendance_poc_user -W -d robeem_attendance_poc --no-owner $backup
```

Start the Api, then the Web, as in step 7. Do not keep a database that a newer release migrated under older code unless you have checked it: older code usually ignores a new table, but that is not guaranteed.

---

## 9. Housekeeping

- Keep the last three or four releases and delete the rest: `Get-ChildItem "$root\releases" | Sort-Object Name -Descending | Select-Object -Skip 4 | Remove-Item -Recurse -Force`.
- Keep a few dumps; each is small on a demo.
- `appsettings.Development.json` must never reach the server (step 6 checks it), and no password belongs in a release folder or zip.
- Keep the sites on a closed network; the demo has no sign-in (`DEPLOYMENT_IIS.md` section 6).

---

## The short version

1. **Build machine:** `git status` clean, `dotnet test`, `dotnet publish` both projects, delete `appsettings.Development.json`, add `VERSION.txt`, zip, copy to the server. (1)
2. **Server:** unzip into `releases\<name>`; check the pool settings (an older server needs the three prime-tenant and catalog settings, 3.1); back up; stop Web then Api. (2–4)
3. **Database:** mode A keep it, **B** drop and create it (default for the demo), C delete the attendance data from the screen afterwards. (5)
4. **Files:** `robocopy /MIR` each folder from the release. (6) The agent installers live outside those folders (`Agent__PackagesFolder`, 3.1a) and are replaced only when the agent changed (1a, 6a).
5. **Start the Api, wait for `/api/tenants`, start the Web;** check the migration names and the screens. (7)
6. **Problem?** Event Log, then step 8.
