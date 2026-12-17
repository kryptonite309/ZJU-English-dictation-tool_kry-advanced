#requires -Version 5.1
# Check a local pair of ZIPs against the source catalog and a trusted locally built executable.
# No GitHub calls. Never execute code obtained solely from a ZIP or a checksum list.
[CmdletBinding()]
param(
    [Alias('PackageDirectory')][string]$OutputDirectory = '_build\packages\v2.2.0',
    [string]$ReleaseBinary = '_build\main.exe',
    [switch]$CheckExplorer,
    [switch]$JointRelease
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
if ($PSVersionTable.PSEdition -ne 'Desktop') {
    $arguments = @('-NoProfile','-STA','-ExecutionPolicy','Bypass','-File',$PSCommandPath,
        '-OutputDirectory',$OutputDirectory,'-ReleaseBinary',$ReleaseBinary)
    if ($CheckExplorer) { $arguments += '-CheckExplorer' }
    if ($JointRelease) { $arguments += '-JointRelease' }
    & "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" @arguments
    if ($LASTEXITCODE -ne 0) { throw 'Windows PowerShell 发布包验收失败。' }
    return
}
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = Split-Path -Parent $PSScriptRoot
$utf8 = [Text.UTF8Encoding]::new($false, $true)
$flags = [Reflection.BindingFlags]'Static,Public,NonPublic'

function Resolve-CheckPath([string]$Path) {
    if (![IO.Path]::IsPathRooted($Path)) { $Path = [IO.Path]::Combine($root, $Path) }
    return [IO.Path]::GetFullPath($Path)
}

function Get-FileDigest([string]$Path) {
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash
}

function Get-BytesDigest([byte[]]$Bytes) {
    $algorithm = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($algorithm.ComputeHash($Bytes)).Replace('-', '') }
    finally { $algorithm.Dispose() }
}

$packages = Resolve-CheckPath $OutputDirectory
$binary = Resolve-CheckPath $ReleaseBinary
if (![IO.File]::Exists($binary)) { throw '请先完成标准构建，或通过 -ReleaseBinary 指定受信任的本机发布程序。' }
$binaryBytes = [IO.File]::ReadAllBytes($binary)
$binaryHash = Get-BytesDigest $binaryBytes
$assembly = [Reflection.Assembly]::Load($binaryBytes)
$updater = $assembly.GetType('EnglishDictationTool.UpdateService', $true)
$names = $assembly.GetType('EnglishDictationTool.ReleaseAssetNames', $true)
$version = $updater.GetField('CurrentVersion', $flags).GetRawConstantValue()
# Preview builds share the numeric version with production, but they cannot
# update in place and use their own directory as the only profile.
$productVersion = $updater.GetField('ProductVersion', $flags).GetRawConstantValue()
if ($version -cne '2.2.0' -or $productVersion -cne $version -or $updater.GetField('IsolatedPreview', $flags).GetValue($null) -or
    [Diagnostics.FileVersionInfo]::GetVersionInfo($binary).ProductVersion -cne $version -or
    $assembly.EntryPoint.DeclaringType.FullName -cne 'EnglishDictationTool.Program' -or
    $assembly.GetName().Version -ne [version]'2.2.0.0' -or $assembly.GetType('EnglishDictationTool.StudyTests') -or
    $assembly.EntryPoint.Name -cne 'Main' -or $assembly.GetType('EnglishDictationTool.StabilityTests')) {
    throw "程序必须为 v2.2.0 的正式入口，当前版本为 $productVersion。"
}
$full = 'ZJU-English-dictation-tool_kry-advanced-v2.2.0-full.zip'
$upgrade = 'ZJU-English-dictation-tool_kry-advanced-v2.2.0-upgrade.zip'
$sumFile = 'SHA256SUMS.txt'
if ($names.GetMethod('FullPackageName', $flags).Invoke($null, @([version]$version)) -cne $full -or
    $names.GetMethod('UpgradePackageName', $flags).Invoke($null, @([version]$version)) -cne $upgrade -or
    $names.GetField('ChecksumFileName', $flags).GetRawConstantValue() -cne $sumFile -or
    !$names.GetMethod('IsUpgradePackage', $flags).Invoke($null, @($upgrade)) -or
    $names.GetMethod('IsUpgradePackage', $flags).Invoke($null, @($full))) {
    throw '程序内更新器与附件命名规则不匹配。'
}
$sums = [IO.File]::ReadAllText([IO.Path]::Combine($packages, $sumFile), $utf8)
$lines = @($sums.TrimEnd([char[]]"`r`n") -split '\r?\n')
$artifacts = @($full, $upgrade)
if ($JointRelease) { $artifacts += 'KRY-Dictation-Android-v1.1.0.apk' }
if ($lines.Count -ne $artifacts.Count) { throw 'SHA256SUMS.txt 和预期的发布文件数不一致。' }
foreach ($name in $artifacts) {
    $actual = Get-FileDigest ([IO.Path]::Combine($packages, $name))
    $expected = $updater.GetMethod('ExpectedHash', $flags).Invoke($null, @($sums, $name))
    if ($expected -cne $actual -or $lines -cnotcontains ($actual.ToLowerInvariant() + '  ' + $name)) {
        throw "发布包指纹不匹配  $name"
    }
}
Write-Output "PASS v$version  正式程序 $binaryHash，更新器已识别 $($artifacts.Count) 份校验值。"

# Pin the normalized text of the 34 public data files to the v2.0.0 baseline.
# CRLF/LF and a UTF-8 BOM can differ between checkouts. ZIP bytes must still match the local files exactly.
$guard = 'data/preserve-archived-progress-v1.4.0.flag'
$catalog = @('data/parts_of_speech.csv', $guard)
foreach ($book in 2,3) {
    foreach ($unit in 1..8) { $catalog += @("data/book$book/unit$unit-1.csv", "data/book$book/unit$unit-2.csv") }
}
$records = foreach ($name in $catalog) {
    $content = [IO.File]::ReadAllText((Resolve-CheckPath $name), $utf8).Replace([Environment]::NewLine, [string][char]10)
    (Get-BytesDigest ($utf8.GetBytes($content))) + '  ' + $name
}
$catalogHash = Get-BytesDigest ($utf8.GetBytes(($records -join [char]10)))
if ($catalogHash -cne '3FA5A4171477F0C92D48C395BF68E19EF17E3CE41EECDB95177416672D2D6000') {
    throw '词书、词性表或进度保护标记的内容与 v2.0.0 公开基准不符。'
}
$fullList = @('main.exe', 'QUICK_START_v2.2.0.txt') + $catalog
$upgradeList = @('main.exe', 'UPGRADE_v2.2.0.txt', $guard)
$trusted = @{}
foreach ($name in ($fullList + $upgradeList)) {
    if ($name -ceq 'main.exe') { $trusted[$name] = $binaryHash; continue }
    $source = Resolve-CheckPath $name
    $trusted[$name] = Get-FileDigest $source
    if ($name.EndsWith('.txt')) {
        $bytes = [IO.File]::ReadAllBytes($source)
        if ([BitConverter]::ToString($bytes,0,3) -cne 'EF-BB-BF' -or
            !$utf8.GetString($bytes).Contains('v2.2.0')) { throw "说明文件版本或 UTF-8 BOM 有误  $name" }
    }
}

function Assert-ZipContents([string]$Zip, [string[]]$Expected) {
    $archive = [IO.Compression.ZipFile]::OpenRead($Zip)
    try {
        if ($archive.Entries.Count -ne $Expected.Count) { throw "ZIP 条目数量不符  $Zip" }
        $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach ($entry in $archive.Entries) {
            $name = $entry.FullName
            if ($Expected -cnotcontains $name -or !$seen.Add($name)) { throw "不允许的 ZIP 路径或重复文件  $name" }
            $source = if ($name -ceq 'main.exe') { $binary } else { Resolve-CheckPath $name }
            $size = (Get-Item -LiteralPath $source).Length
            if ($size -eq 0 -or $entry.Length -ne $size) { throw "ZIP 文件长度不匹配  $name" }
            $stream = $entry.Open()
            try {
                $buffer = [byte[]]::new($size)
                $offset = 0
                while ($offset -lt $size) {
                    $count = $stream.Read($buffer,$offset,$size - $offset)
                    if (!$count) { throw "ZIP 条目提前结束  $name" }
                    $offset += $count
                }
                if ($stream.ReadByte() -ne -1 -or (Get-BytesDigest $buffer) -cne $trusted[$name]) {
                    throw "ZIP 内文件内容不符  $name"
                }
            } finally { $stream.Dispose() }
        }
    } finally { $archive.Dispose() }
}

function Assert-ExtractedFiles([string]$Folder, [string[]]$Expected) {
    $files = [IO.Directory]::GetFiles($Folder, '*', [IO.SearchOption]::AllDirectories)
    if ($files.Count -ne $Expected.Count) { throw "解压后的文件数不符  $Folder" }
    foreach ($name in $Expected) {
        if ((Get-FileDigest ([IO.Path]::Combine($Folder,$name))) -cne $trusted[$name]) {
            throw "解压后的文件指纹不匹配  $name"
        }
    }
}

function Expand-WithExplorer([string]$Zip, [string]$Folder, [string[]]$Expected) {
    [void][IO.Directory]::CreateDirectory($Folder)
    $shell = New-Object -ComObject Shell.Application
    $from = $shell.NameSpace($Zip)
    $to = $shell.NameSpace($Folder)
    if (!$from -or !$to) { throw '资源管理器未能打开 ZIP 或目标文件夹。' }
    # FOF_NO_UI. The destination is a new test folder and has no existing files.
    $to.CopyHere($from.Items(), 1556)
    $watch = [Diagnostics.Stopwatch]::StartNew()
    do {
        try { Assert-ExtractedFiles $Folder $Expected; return }
        catch {
            if ($watch.Elapsed.TotalSeconds -gt 30) { throw }
            Start-Sleep -Milliseconds 150
        }
    } while ($true)
}

function Invoke-OfflineSelfTest([string]$Folder) {
    [IO.File]::WriteAllText((Join-Path $Folder 'isolated-build.txt'), 'Isolated offline package check')
    $report = Join-Path $Folder 'self-test.json'
    $run = [Diagnostics.ProcessStartInfo]::new()
    $run.FileName = Join-Path $Folder 'main.exe'
    $run.Arguments = '--self-test "' + $report + '"'
    $run.WorkingDirectory = $Folder
    $run.UseShellExecute = $false
    $run.CreateNoWindow = $true
    $run.WindowStyle = 'Hidden'
    $run.EnvironmentVariables['ENGLISH_DICTATION_PROJECT_ROOT'] = $Folder
    $process = [Diagnostics.Process]::Start($run)
    try {
        if (!$process.WaitForExit(60000)) { $process.Kill(); throw '隔离完整包自检超时。' }
        if ($process.ExitCode -ne 0) { throw "隔离完整包自检失败  $($process.ExitCode)" }
    } finally { $process.Dispose() }
    $result = [IO.File]::ReadAllText($report, $utf8) | ConvertFrom-Json
    if (!$result.ok -or $result.projectRoot.TrimEnd('\') -ne $Folder -or $result.books -ne 2 -or
        $result.units -ne 32 -or $result.words -ne 1550) { throw '完整包自检未读到预期的独立词书目录。' }
    Write-Output "PASS  隔离包自检，共 $($result.books) 本词书，$($result.units) 个单元，$($result.words) 个词条。"
}

function Assert-OfflineUpgrade([string]$Folder, [string]$Zip) {
    [void][IO.Directory]::CreateDirectory($Folder)
    $newExe = [string]$updater.GetMethod('ExtractExecutable', $flags).Invoke($null, @($Zip, $Folder))
    if ((Get-FileDigest $newExe) -cne $binaryHash) { throw '更新器提取的程序指纹不匹配。' }
    $target = [IO.Path]::Combine($Folder,'main.exe')
    $old = [IO.Path]::Combine($Folder,'main.previous.exe')
    $report = [IO.Path]::Combine($Folder,'install-report.json')
    [IO.File]::WriteAllText($target, 'Synthetic old version. Never executed.')
    [IO.File]::Copy($target, $old)
    $before = @{}
    foreach ($name in 'study_state.json','practice_state.json','notebook_state.json','appearance.json',
        'study_lists/one.json','appearance_images/local.png','data/custom/mine.csv',$guard) {
        $path = [IO.Path]::Combine($Folder,$name)
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
        [IO.File]::WriteAllText($path, 'Synthetic private state ' + $name)
        $before[$path] = Get-FileDigest $path
    }
    $install = $updater.GetMethod('ApplyUpdate', $flags)
    foreach ($rollback in $false,$true) {
        $source = $newExe
        if ($rollback) { $source = [IO.Path]::Combine($Folder,'missing.exe') }
        # No restart and no real PID, only a synthetic target below the disposable QA root.
        $code = $install.Invoke($null, @($source, $target, $old, -1, $report, $false))
        $expectedHash = if ($rollback) { Get-FileDigest $old } else { $binaryHash }
        $result = [IO.File]::ReadAllText($report, $utf8) | ConvertFrom-Json
        if ($code -ne [int]$rollback -or $result.ok -eq $rollback -or (Get-FileDigest $target) -cne $expectedHash) {
            throw "隔离更新或回退验证失败  rollback=$rollback"
        }
        foreach ($path in $before.Keys) {
            if ((Get-FileDigest $path) -cne $before[$path]) { throw "模拟个人文件被改变  $path" }
        }
    }
    Write-Output "PASS  生产更新器离线提取、替换和失败回退，$($before.Count) 个模拟个人文件指纹不变。"
}

$build = Resolve-CheckPath '_build'
$token = 'package-check-' + [Guid]::NewGuid().ToString('N')
$work = [IO.Path]::Combine($build, $token)
if (Test-Path -LiteralPath $work) { throw "测试目录已存在  $work" }
[void][IO.Directory]::CreateDirectory($work)
$complete = $false
try {
    $fullZip = [IO.Path]::Combine($packages, $full)
    $upgradeZip = [IO.Path]::Combine($packages, $upgrade)
    # Inspect both containers before extracting either.
    Assert-ZipContents $fullZip $fullList
    Assert-ZipContents $upgradeZip $upgradeList
    $fresh = Join-Path $work '完整包 测试'
    $patch = Join-Path $work '升级包 测试'
    [IO.Compression.ZipFile]::ExtractToDirectory($fullZip, $fresh)
    [IO.Compression.ZipFile]::ExtractToDirectory($upgradeZip, $patch)
    Assert-ExtractedFiles $fresh $fullList
    Assert-ExtractedFiles $patch $upgradeList
    Write-Output "PASS  白名单与逐文件 SHA-256 校验，完整包 $($fullList.Count) 项，升级包 $($upgradeList.Count) 项。"
    if ($CheckExplorer) {
        Expand-WithExplorer $fullZip (Join-Path $work '资源管理器 完整包') $fullList
        Expand-WithExplorer $upgradeZip (Join-Path $work '资源管理器 升级包') $upgradeList
        Write-Output 'PASS  Windows 资源管理器分别解压两份发布包，全部内容逐项匹配。'
    }
    Invoke-OfflineSelfTest $fresh
    Assert-OfflineUpgrade (Join-Path $work '模拟升级') $upgradeZip
    $complete = $true
} finally {
    if ($complete) {
        $resolved = (Resolve-Path -LiteralPath $work).ProviderPath
        if ([IO.Path]::GetDirectoryName($resolved) -ne $build -or [IO.Path]::GetFileName($resolved) -cne $token -or
            ((Get-Item -LiteralPath $resolved -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) -or
            (Get-ChildItem -LiteralPath $resolved -Force -Recurse -Attributes ReparsePoint)) {
            throw "测试目录结构已变化，保留原目录  $work"
        }
        [IO.Directory]::Delete($resolved, $true)
    } else { Write-Warning "验收未完成，保留隔离现场  $work" }
}
