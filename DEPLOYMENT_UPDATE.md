# Updating the robeem Attendance demo server (IIS)

How to put a **new version** on the demo server that [`DEPLOYMENT_IIS.md`](DEPLOYMENT_IIS.md) installed. That guide is the first-time installation; this one is the repeatable update, start to finish. It uses the same names:

| Item | Value |
|---|---|
| Server folder | `C:\inetpub\robeem-attendance-poc` (`api`, `web`, `logs`; this guide adds `releases`) |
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

Requirements: .NET SDK 10, a clean checkout of the commit to deploy.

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

If a name is listed, set it as in `DEPLOYMENT_IIS.md` section 5.2 before going on (the Api refuses to start without the catalog and prime-tenant settings).

**Keep `Database__InitializeOnStartup` set to `true` on this server.** The migrations and the seed contributors are idempotent, so the Api may run them at every start. That removes the "turn it on for an upgrade, off afterwards" step. (Changing a pool's environment variable recycles it, which is another reason not to toggle it.)

Two optional switches, off on the server because `appsettings.Development.json` is not deployed (they are on only on a developer machine). Set them on the Api pool only if you want the screens:

| Variable | Screen |
|---|---|
| `Attendance__DataReset__Enabled` = `true` | *System → Delete all data* (mode C, and a quick reset any time) |
| `Attendance__TestEmployees__Enabled` = `true` | *System → Load test employees* / *Delete test employees* (CSV in `tests\scenario-data`) |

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

### Checks for the release of 2026-12-05 (`ef415e0`)

These are specific to that release; replace them with the checks of the next one.

- **Attendance** (`/Records`): the new *Punches* filter, with 0, > 0 … > 4, keeps working through paging, sorting and *Next day*.
- **A day's *Correct* page**: *Save draft* keeps what was typed and shows it again; *Send for approval* is refused, with the reason, when the change would raise a new exception.
- **Compensation → an employee**: a *No punch* under time line offers *Ignore*, and keeps it after *Approve*.
- The migration `AddAttendanceCorrectionDrafts` is the newest one in the history table.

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
2. **Server:** unzip into `releases\<name>`; check the pool settings; back up; stop Web then Api. (2–4)
3. **Database:** mode A keep it, **B** drop and create it (default for the demo), C delete the attendance data from the screen afterwards. (5)
4. **Files:** `robocopy /MIR` each folder from the release. (6)
5. **Start the Api, wait for `/api/tenants`, start the Web;** check the migration names and the screens. (7)
6. **Problem?** Event Log, then step 8.
