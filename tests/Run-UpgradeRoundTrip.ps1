#requires -Version 5.1
param(
    [Parameter(Mandatory=$true)][string]$PreviousExe,
    [string]$ReleaseExe = (Join-Path (Split-Path -Parent $PSScriptRoot) '_build\main.exe')
)
$ErrorActionPreference = 'Stop'
$previous = (Resolve-Path -LiteralPath $PreviousExe).Path
$current = (Resolve-Path -LiteralPath $ReleaseExe).Path
$directory = Join-Path ([IO.Path]::GetTempPath()) ('Kry-RoundTrip-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path "$directory\data\book1" | Out-Null
Write-Output $directory
Set-Content -LiteralPath "$directory\isolated-build.txt","$directory\roundtrip-test-only.flag" -Value 'Synthetic test'
$words = 'alpha','bravo','charlie','delta','echo','fox','golf','hotel','india'
$rows = @('english,chinese,examples') + @($words | ForEach-Object { "$_,测试词,They said [[$_]]." })
Set-Content -LiteralPath "$directory\data\book1\unit1.csv" -Value $rows -Encoding UTF8
$probe = Join-Path $directory 'RoundTrip.exe'
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 "/out:$probe" "$PSScriptRoot\UpgradeRoundTrip.cs"
if ($LASTEXITCODE) { throw 'Probe compilation failed.' }
foreach ($step in 0..5) {
    $binary = if ($step % 2) { $current } else { $previous }
    Copy-Item -LiteralPath $binary -Destination "$directory\main.exe" -Force
    & $probe $step
    if ($LASTEXITCODE) { throw "Round trip failed at step $step." }
}
