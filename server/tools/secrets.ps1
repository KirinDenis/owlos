# OWLOS's development secrets, outside the repository: the server's
# user-secrets file %APPDATA%\Microsoft\UserSecrets\owlos-server\secrets.json
# (UserSecretsId in server\Owlos.Server\Owlos.Server.csproj; the server
# reads it in Development only). A server people use takes its secrets from
# environment variables instead (Accounts__Pepper, Admin__Key, Db__Connection).
#
#   tools\secrets.ps1 ensure     makes what is missing: Accounts:Pepper, Admin:Key (RUN.BAT calls it)
#   tools\secrets.ps1 set <Key>  sets one key to the value in $env:OWLOS_SECRET (never on a command line)
#   tools\secrets.ps1 has <Key>  exit 0 when the key is there
#
# It never prints a value - only which keys it made, kept or took.
param(
  [Parameter(Position = 0)][ValidateSet('ensure', 'set', 'has')][string]$What = 'ensure',
  [Parameter(Position = 1)][string]$Key = ''
)
$ErrorActionPreference = 'Stop'
$dir = Join-Path $env:APPDATA 'Microsoft\UserSecrets\owlos-server'
$file = Join-Path $dir 'secrets.json'

function Read-Secrets {
  $s = [ordered]@{}
  if (Test-Path $file) {
    $json = Get-Content -Raw -Encoding UTF8 $file | ConvertFrom-Json
    foreach ($p in $json.PSObject.Properties) { $s[$p.Name] = [string]$p.Value }
  }
  return $s
}

function Write-Secrets($s) {
  New-Item -ItemType Directory -Force $dir | Out-Null
  $o = New-Object PSObject
  foreach ($k in $s.Keys) { $o | Add-Member -NotePropertyName $k -NotePropertyValue $s[$k] }
  [IO.File]::WriteAllText($file, ($o | ConvertTo-Json), (New-Object Text.UTF8Encoding($false)))
}

function New-Base64([int]$n) {
  $b = New-Object byte[] $n
  [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b)
  return [Convert]::ToBase64String($b)
}

function New-Hex([int]$n) {
  $b = New-Object byte[] $n
  [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b)
  return -join ($b | ForEach-Object { $_.ToString('X2') })
}

$s = Read-Secrets

if ($What -eq 'has') {
  if ($s.Contains($Key) -and $s[$Key].Length -gt 0) { exit 0 } else { exit 1 }
}

if ($What -eq 'set') {
  if ($Key.Length -eq 0 -or [string]::IsNullOrEmpty($env:OWLOS_SECRET)) { "set <Key> takes its value from `$env:OWLOS_SECRET"; exit 2 }
  $s[$Key] = $env:OWLOS_SECRET
  Write-Secrets $s
  "secrets: $Key set ($file)"
  exit 0
}

# ensure
$made = @()
if (-not ($s.Contains('Accounts:Pepper') -and $s['Accounts:Pepper'].Length -gt 0)) { $s['Accounts:Pepper'] = New-Base64 32; $made += 'Accounts:Pepper' }
if (-not ($s.Contains('Admin:Key') -and $s['Admin:Key'].Length -gt 0)) { $s['Admin:Key'] = New-Hex 32; $made += 'Admin:Key' }
if ($made.Count -gt 0) {
  Write-Secrets $s
  "secrets: made $($made -join ', ') ($file). The pepper: BACK IT UP apart from the database - without it no e-mail finds its account."
}
