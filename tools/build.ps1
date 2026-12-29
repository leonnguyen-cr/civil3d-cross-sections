# Compile a Civil 3D plugin (.cs) without a .NET SDK, using the Roslyn that ships with AutoCAD.
# Usage: build.ps1 -Src <file.cs> -Out <file.dll> [-Acad <AutoCAD folder>]
param([Parameter(Mandatory)][string]$Src, [Parameter(Mandatory)][string]$Out, [string]$Acad)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $Acad) {
  $Acad = @('2026', '2025', '2027') | ForEach-Object { "C:\Program Files\Autodesk\AutoCAD $_" } |
    Where-Object { Test-Path "$_\C3D\AeccDbMgd.dll" } | Select-Object -First 1
}
if (-not $Acad) { throw 'AutoCAD/Civil 3D folder not found' }

# compiler host: built once with the .NET Framework csc, run under the .NET runtime
$rc = Join-Path $here 'rc.exe'
if (-not (Test-Path $rc)) {
  & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 "/out:$rc" (Join-Path $here 'rc.cs')
}

# pick the .NET runtime version that the AutoCAD assemblies were built against
$bytes = [IO.File]::ReadAllBytes("$Acad\acdbmgd.dll")
$txt = [Text.Encoding]::ASCII.GetString($bytes)
$m = [regex]::Match($txt, '\.NETCoreApp,Version=v(\d+)')
$major = if ($m.Success) { $m.Groups[1].Value } else { '8' }
$core = Get-ChildItem 'C:\Program Files\dotnet\shared\Microsoft.NETCore.App' -Directory | Where-Object Name -like "$major.*" | Sort-Object { [version]$_.Name } | Select-Object -Last 1
if (-not $core) { $core = Get-ChildItem 'C:\Program Files\dotnet\shared\Microsoft.NETCore.App' -Directory | Sort-Object { [version]$_.Name } | Select-Object -Last 1 }
$wd = Get-ChildItem 'C:\Program Files\dotnet\shared\Microsoft.WindowsDesktop.App' -Directory -EA 0 | Where-Object Name -like "$($core.Name.Split('.')[0]).*" | Sort-Object { [version]$_.Name } | Select-Object -Last 1
'{"runtimeOptions":{"tfm":"net' + $core.Name.Split('.')[0] + '.0","framework":{"name":"Microsoft.NETCore.App","version":"' + $core.Name + '"}}}' |
  Set-Content (Join-Path $here 'rc.runtimeconfig.json') -Encoding ascii

$refs = @($core.FullName, $wd.FullName, "$Acad\acdbmgd.dll", "$Acad\accoremgd.dll", "$Acad\acmgd.dll", "$Acad\C3D\AeccDbMgd.dll", "$Acad\ACA\AecBaseMgd.dll") | Where-Object { $_ }
$env:RC_ACAD = $Acad
& dotnet $rc $Src $Out ($refs -join ';') | Select-Object -Unique
