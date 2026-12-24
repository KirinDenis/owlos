# db.ps1 - the development database: a portable PostgreSQL in .pgdev\,
# no service, no install, started only when it is needed.
#
#   DB.BAT start     unpack it the first time, make the database, start it
#   DB.BAT stop      stop it
#   DB.BAT status    is it running
#
# The first start makes a random password and writes the connection into
# the server's user-secrets, Db:Connection (outside the repository). Port 5443, on
# localhost only. The archive is the official Windows build, reached from
# postgresql.org/download/windows (EnterpriseDB):
#   .pgdev\download\postgresql-17.11-5-windows-x64-binaries.zip
param([ValidateSet('start', 'stop', 'status')][string]$Do = 'status')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$dev = Join-Path $root '.pgdev'
$zip = Join-Path $dev 'download\postgresql-17.11-5-windows-x64-binaries.zip'
$bin = Join-Path $dev 'pgsql\bin'
$data = Join-Path $dev 'data'
$log = Join-Path $dev 'postgres.log'
$port = 5443

function Pg([string]$exe) { Join-Path $bin "$exe.exe" }

# pg_ctl start, without handing it our console: the postgres it leaves
# running would otherwise hold this script's output open, and the caller
# would wait for ever (it did, once).
function Start-Pg {
  $psi = New-Object Diagnostics.ProcessStartInfo (Pg 'pg_ctl'), ('-D "' + $data + '" -l "' + $log + '" -w start')
  $psi.UseShellExecute = $true
  $psi.WindowStyle = 'Hidden'
  $p = [Diagnostics.Process]::Start($psi)
  $p.WaitForExit()
  return $p.ExitCode
}

if ($Do -eq 'status') {
  if (-not (Test-Path (Pg 'pg_ctl'))) { 'not unpacked yet: DB.BAT start'; exit 1 }
  & (Pg 'pg_ctl') -D $data status
  exit $LASTEXITCODE
}
if ($Do -eq 'stop') {
  if (Test-Path (Pg 'pg_ctl')) { & (Pg 'pg_ctl') -D $data stop -m fast }
  exit 0
}

# start: unpack once
if (-not (Test-Path (Pg 'pg_ctl'))) {
  if (-not (Test-Path $zip)) { "The archive is missing: $zip - the Windows x64 binaries zip of PostgreSQL 17 (postgresql.org/download/windows) goes there."; exit 2 }
  # Only the server's own folders: the archive's pgAdmin and StackBuilder (four fifths of it) are not needed here.
  'Unpacking PostgreSQL (once: bin, lib, share)...'
  Add-Type -AssemblyName System.IO.Compression.FileSystem
  $archive = [IO.Compression.ZipFile]::OpenRead($zip)
  try {
    foreach ($e in $archive.Entries) {
      if ($e.Name.Length -eq 0 -or $e.FullName.Contains('..') -or $e.FullName -notmatch '^pgsql/(bin|lib|share)/') { continue }
      $to = Join-Path $dev ($e.FullName -replace '/', '\')
      New-Item -ItemType Directory -Force (Split-Path $to -Parent) | Out-Null
      [IO.Compression.ZipFileExtensions]::ExtractToFile($e, $to, $true)
    }
  } finally {
    $archive.Dispose()
  }
}
# make the database once
if (-not (Test-Path (Join-Path $data 'PG_VERSION'))) {
  'Making the database (once)...'
  $bytes = New-Object byte[] 24
  $rng = [Security.Cryptography.RandomNumberGenerator]::Create(); $rng.GetBytes($bytes); $rng.Dispose()   # Windows PowerShell 5.1 has no ::Fill
  $pw = [Convert]::ToBase64String($bytes) -replace '[+/=]', 'x'
  $pwFile = Join-Path $dev 'pw.tmp'
  [IO.File]::WriteAllText($pwFile, $pw)
  & (Pg 'initdb') -D $data -U owlos --pwfile=$pwFile -A scram-sha-256 -E UTF8 --locale=C | Out-Null
  Remove-Item $pwFile
  # localhost only, our port
  Add-Content (Join-Path $data 'postgresql.conf') "`nlisten_addresses = 'localhost'`nport = $port`n"
  if ((Start-Pg) -ne 0) { "did not start: see $log"; exit 3 }
  $env:PGPASSWORD = $pw
  & (Pg 'createdb') -h localhost -p $port -U owlos owlos
  & (Pg 'createdb') -h localhost -p $port -U owlos owlos_test
  Remove-Item Env:PGPASSWORD
  # the connection into the server's user-secrets (outside the repository: tools\secrets.ps1)
  $conn = "Host=localhost;Port=$port;Database=owlos;Username=owlos;Password=$pw"
  $env:OWLOS_SECRET = $conn
  & (Join-Path $PSScriptRoot 'secrets.ps1') set 'Db:Connection' | Out-Null
  Remove-Item Env:OWLOS_SECRET
  "Database ready on localhost:$port; the connection is in the user-secrets (Db:Connection)."
  exit 0
}
# already made: start if not running
& (Pg 'pg_ctl') -D $data status | Out-Null
if ($LASTEXITCODE -eq 0) { "running on localhost:$port"; exit 0 }
if ((Start-Pg) -eq 0) { "started on localhost:$port" } else { "did not start: see $log"; exit 3 }
