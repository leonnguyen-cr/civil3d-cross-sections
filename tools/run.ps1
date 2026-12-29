# Run one plugin command on a DWG in the background Core Console with Civil 3D loaded.
# Usage: run.ps1 -Dwg <file.dwg> -Dll <plugin.dll> -Command XSADD [-Save] [-Env @{XS_ALIGN='...'}] [-Log <file>]
# -Save on the real file: backs it up first, checks the hash did not change, restores the user's .bak afterwards.
param([Parameter(Mandatory)][string]$Dwg, [Parameter(Mandatory)][string]$Dll, [Parameter(Mandatory)][string]$Command,
      [switch]$Save, [hashtable]$Env = @{}, [string]$Log, [string]$BackupDir, [string]$Acad)
$ErrorActionPreference = 'Stop'
if (-not $Acad) {
  $Acad = @('2026', '2025', '2027') | ForEach-Object { "C:\Program Files\Autodesk\AutoCAD $_" } |
    Where-Object { Test-Path "$_\C3D\AeccDbMgd.dll" } | Select-Object -First 1
}
$work = Join-Path ([IO.Path]::GetTempPath()) 'xs_run'; New-Item -ItemType Directory -Force $work | Out-Null
if (-not $Log) { $Log = Join-Path $work 'run.log' }
$bak = [IO.Path]::ChangeExtension($Dwg, '.bak')
$h0 = (Get-FileHash -LiteralPath $Dwg).Hash
if ($Save -and $BackupDir) {
  New-Item -ItemType Directory -Force $BackupDir | Out-Null
  Copy-Item -LiteralPath $Dwg $BackupDir -Force
  if (Test-Path -LiteralPath $bak) { Copy-Item -LiteralPath $bak $BackupDir -Force }
}
$dllFwd = $Dll -replace '\\', '/'
$scr = "SECURELOAD 0`nNETLOAD `"$dllFwd`"`n$Command`nSECURELOAD 1`n"
if ($Save) { $scr += "_.QSAVE`n" }
$scr += "_.QUIT _Y`n"
$scrFile = Join-Path $work "run_$PID.scr"; $scr | Set-Content $scrFile -Encoding ascii -NoNewline
foreach ($k in $Env.Keys) { Set-Item "env:$k" $Env[$k] }
if ($Save -and (Get-FileHash -LiteralPath $Dwg).Hash -ne $h0) { throw 'DWG changed before run' }
$p = Start-Process "$Acad\accoreconsole.exe" -ArgumentList "/i `"$Dwg`" /s `"$scrFile`" /product C3D /l en-US" -WindowStyle Hidden -PassThru -RedirectStandardOutput $Log
$null = $p.Handle   # keeps the exit code readable
if (-not $p.WaitForExit(900000)) { Stop-Process -Id $p.Id -Force; throw 'TIMEOUT' }
if ($Save -and $BackupDir) {
  $ob = Join-Path $BackupDir ([IO.Path]::GetFileName($bak))
  if (Test-Path -LiteralPath $ob) { Copy-Item -LiteralPath $ob $bak -Force }
}
if ($Save) {
  # DWG version of the saved file (AC1032 = 2018 format)
  $fs = [IO.File]::OpenRead($Dwg)
  try { $b = New-Object byte[] 6; [void]$fs.Read($b, 0, 6) } finally { $fs.Dispose() }
  "version " + [Text.Encoding]::ASCII.GetString($b)
}
"exit $($p.ExitCode)"
