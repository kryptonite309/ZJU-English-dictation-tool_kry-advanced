# Offline regression suite. All processes run in unique directories with synthetic state.
param([switch]$SkipVideo, [switch]$IsolatedPreview)
$ErrorActionPreference = 'Stop'
$source = Split-Path -Parent $PSScriptRoot
$data = if (Test-Path (Join-Path $source 'data\book2')) { Join-Path $source 'data' } else { Split-Path -Parent $source }
$qa = Join-Path ([IO.Path]::GetTempPath()) ("Kry-Regression-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $qa | Out-Null
Write-Output "Isolated QA: $qa"
$build = Join-Path $qa '_build'
& (Join-Path $source 'build.ps1') -IsolatedPreview:$IsolatedPreview -OutputDirectory $build | Out-Null
& (Join-Path $source 'build.ps1') -IsolatedPreview:$IsolatedPreview -OutputDirectory $build -StabilityTests | Out-Null
$exe = Join-Path $build 'main.exe'
$legacy = Join-Path $build 'regression'
& (Join-Path $source 'build.ps1') -IsolatedPreview:$IsolatedPreview -OutputDirectory $legacy -RegressionBuild | Out-Null
$results = New-Object 'System.Collections.Generic.List[string]'

function New-IsolatedTestFolder([string]$Name) {
    $folder = Join-Path $qa $Name
    New-Item -ItemType Directory -Path "$folder\data" -Force | Out-Null
    Set-Content -LiteralPath "$folder\isolated-build.txt" -Value 'Automated QA'
    Set-Content -LiteralPath "$folder\stability-test-only.flag" -Value 'Disposable'
    return $folder
}

function Invoke-IsolatedTest([string]$Name, [string]$Program, [string[]]$Arguments) {
    $folder = Split-Path -Parent $Program
    $quoted = ($Arguments | ForEach-Object { '"' + $_ + '"' }) -join ' '
    # An open output log inside the test profile can block the actual backup.
    $logs = $folder
    if ($Name -eq 'quick-start') {
        $logs = Join-Path $qa 'quick-start-logs'
        [void][IO.Directory]::CreateDirectory($logs)
    }
    $process = Start-Process -FilePath $Program -ArgumentList $quoted -WorkingDirectory $folder -WindowStyle Hidden -PassThru -RedirectStandardOutput "$logs\stdout.log" -RedirectStandardError "$logs\stderr.log"
    # Windows PowerShell 5 can lose the exit code unless the handle is opened before waiting.
    $null = $process.Handle
    if (!$process.WaitForExit(120000)) {
        $process.Kill()
        throw "Timeout in $Name. Inspect $folder"
    }
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) {
        Get-Content "$logs\stderr.log" -Tail 12
        if (Test-Path -LiteralPath "$folder\main-error.log") { Get-Content "$folder\main-error.log" -Tail 12 }
        throw "Failed $Name, code $($process.ExitCode). Inspect $folder"
    }
    $results.Add($Name)
    Write-Output "PASS $Name"
    $process.Dispose()
}

$cases = 'study','notebooks','v120','v131','v134','v135','v136','v137','v140','favorite-folders','self'
foreach ($name in $cases) {
    if ($SkipVideo -and $name -eq 'v134') { continue }
    $folder = New-IsolatedTestFolder $name
    $testProgram = if ($name -eq 'self') { $exe } else { Join-Path $legacy 'main.exe' }
    Copy-Item -LiteralPath $testProgram -Destination $folder
    $testArgs = @("--test-$name",$folder)
    if ($name -in 'study','notebooks','v120') {
        $testArgs = @("--test-$name","$folder\fixture","$folder\report.txt")
    }
    if ($name -eq 'self') {
        foreach ($item in 'book2','book3','parts_of_speech.csv') {
            Copy-Item -LiteralPath (Join-Path $data $item) -Destination "$folder\data" -Recurse
        }
        $testArgs = @('--self-test',"$folder\report.txt")
    }
    Invoke-IsolatedTest $name "$folder\main.exe" $testArgs
}

# Run the extra WPF probe in a fresh STA process so it cannot lock the build.
& powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File "$PSScriptRoot\WheelRegression.ps1" $exe
if ($LASTEXITCODE -ne 0) { throw 'Wheel test failed.' }
$results.Add('wheel')

$folder = New-IsolatedTestFolder 'pause'
Copy-Item -LiteralPath $exe -Destination $folder
New-Item -ItemType Directory "$folder\data\book-test" | Out-Null
Set-Content -LiteralPath "$folder\data\book-test\u1.csv" -Encoding UTF8 -Value @(
    'english,chinese,examples,part_of_speech'
    'formulate,制定,They are [[formulating]] a plan.,v.'
    'apple,苹果,This is an [[apple]].,n.'
)
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /r:System.Web.Extensions.dll "/out:$folder\PauseProbe.exe" "$PSScriptRoot\PauseHintRegressionProbe.cs"
if ($LASTEXITCODE -ne 0) { throw 'Pause probe compilation failed.' }
Invoke-IsolatedTest 'pause' "$folder\PauseProbe.exe" @("$folder\main.exe",$folder)
foreach ($name in 'functional','bindings','archives','flow','palettes','books','coverage','quick-start','voice-pack','retry','video','soak') {
    if ($SkipVideo -and $name -in 'video','soak') { continue }
    $folder = New-IsolatedTestFolder $name
    if ($name -eq 'voice-pack') {
        foreach ($item in 'book2','book3','parts_of_speech.csv') {
            Copy-Item -LiteralPath (Join-Path $data $item) -Destination "$folder\data" -Recurse
        }
    }
    Copy-Item -LiteralPath "$build\StabilityTests.exe" -Destination $folder
    Invoke-IsolatedTest $name "$folder\StabilityTests.exe" @($name)
}

[PSCustomObject]@{
    executableSha256 = (Get-FileHash -LiteralPath $exe).Hash
    checkedAt = (Get-Date).ToString('o')
    skipVideo = [bool]$SkipVideo
    isolatedPreview = [bool]$IsolatedPreview
    passed = $results.ToArray()
} | ConvertTo-Json | Set-Content -Encoding UTF8 -LiteralPath "$qa\result.json"
Write-Output "PASS $($results.Count) groups. Report: $qa\result.json"
