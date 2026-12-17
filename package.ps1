#requires -Version 5.1
# Build and verify local release assets. No online lookup or upload.
[CmdletBinding()]
param(
    [string]$OutputDirectory = '_build\packages\v2.1.1',
    [string]$ReleaseBinary,
    [switch]$CheckExplorer
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0

if ($PSVersionTable.PSEdition -ne 'Desktop') {
    $arguments = @('-NoProfile','-STA','-ExecutionPolicy','Bypass','-File',$PSCommandPath,'-OutputDirectory',$OutputDirectory)
    if ($ReleaseBinary) { $arguments += @('-ReleaseBinary',$ReleaseBinary) }
    if ($CheckExplorer) { $arguments += '-CheckExplorer' }
    & "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" @arguments
    if ($LASTEXITCODE -ne 0) { throw 'Windows PowerShell 打包失败。' }
    return
}

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$root = $PSScriptRoot
$version = '2.1.1'
$prefix = "ZJU-English-dictation-tool_kry-advanced-v$version"
$full = "$prefix-full.zip"
$upgrade = "$prefix-upgrade.zip"
$assets = @($full, $upgrade, 'SHA256SUMS.txt')

function Resolve-ReleasePath([string]$Path) {
    if (![IO.Path]::IsPathRooted($Path)) { $Path = [IO.Path]::Combine($root, $Path) }
    return [IO.Path]::GetFullPath($Path)
}

function Assert-ReleaseSource([string]$Path) {
    $file = Get-Item -LiteralPath $Path -Force
    if ($file.PSIsContainer -or $file.Length -eq 0) { throw "发布文件缺失或为空  $Path" }
    for ($item = $file; $null -ne $item; $item = $parent) {
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "发布源包含链接  $($item.FullName)" }
        if ($item -is [IO.DirectoryInfo]) { $parent = $item.Parent } else { $parent = $item.Directory }
    }
}

function New-ReleaseArchive([string]$Path, [string[]]$Names) {
    # ASCII archive paths and forward slashes work with Explorer's built-in compressed folders.
    $output = [IO.File]::Open($Path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try {
        $archive = [IO.Compression.ZipArchive]::new($output, [IO.Compression.ZipArchiveMode]::Create, $true)
        try {
            foreach ($name in $Names) {
                $source = if ($name -ceq 'main.exe') { $binary } else { Resolve-ReleasePath $name }
                Assert-ReleaseSource $source
                $entry = $archive.CreateEntry($name, [IO.Compression.CompressionLevel]::Optimal)
                $entry.LastWriteTime = $timestamp
                $inputFile = [IO.File]::OpenRead($source)
                try {
                    $target = $entry.Open()
                    try { $inputFile.CopyTo($target) } finally { $target.Dispose() }
                } finally { $inputFile.Dispose() }
            }
        } finally { $archive.Dispose() }
        $output.Flush($true)
    } finally { $output.Dispose() }
}

function Get-ReleaseSums([string]$Folder) {
    $lines = foreach ($file in $full,$upgrade) {
        $hash = (Get-FileHash -LiteralPath ([IO.Path]::Combine($Folder, $file)) -Algorithm SHA256).Hash
        $hash.ToLowerInvariant() + '  ' + $file
    }
    return ($lines -join [Environment]::NewLine) + [Environment]::NewLine
}

$destination = Resolve-ReleasePath $OutputDirectory
if ($ReleaseBinary) {
    $binary = Resolve-ReleasePath $ReleaseBinary
} else {
    $build = Resolve-ReleasePath '_build'
    & (Join-Path $root 'build.ps1') -OutputDirectory $build | Out-Null
    $binary = Join-Path $build 'main.exe'
}
Assert-ReleaseSource $binary
$timestamp = [DateTimeOffset]::new([IO.File]::GetLastWriteTimeUtc($binary))
$check = Join-Path $root 'tests\Check-Package.ps1'
Assert-ReleaseSource $check

# Positive list, never enumerate a data directory, even under an official book name.
$guard = 'data/preserve-archived-progress-v1.4.0.flag'
$catalog = foreach ($book in 'book2','book3') {
    foreach ($unit in 1..8) {
        foreach ($part in 1,2) { "data/$book/unit$unit-$part.csv" }
    }
}
$fullFiles = @('main.exe', "QUICK_START_v$version.txt", $guard, 'data/parts_of_speech.csv') + $catalog
$upgradeFiles = @('main.exe', "UPGRADE_v$version.txt", $guard)

[void][IO.Directory]::CreateDirectory($destination)
$present = @($assets | Where-Object { Test-Path -LiteralPath ([IO.Path]::Combine($destination, $_)) })
if ($present.Count -gt 0) {
    foreach ($file in $present) { Assert-ReleaseSource ([IO.Path]::Combine($destination,$file)) }
    if ($present.Count -ne 3 -or [IO.File]::ReadAllText((Join-Path $destination 'SHA256SUMS.txt')) -cne (Get-ReleaseSums $destination)) {
        throw '目标目录中有同名文件且无法核实为本版本的完整发布包。请使用另一个输出目录。'
    }
}
$stage = [IO.Path]::Combine($destination, '.stage-' + [Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($stage)
$published = [Collections.Generic.List[string]]::new()
$keepStage = $false
try {
    New-ReleaseArchive (Join-Path $stage $full) $fullFiles
    New-ReleaseArchive (Join-Path $stage $upgrade) $upgradeFiles
    # ASCII is UTF-8 without BOM and also works with sha256sum -c.
    [IO.File]::WriteAllText((Join-Path $stage 'SHA256SUMS.txt'), (Get-ReleaseSums $stage), [Text.Encoding]::ASCII)
    & $check -OutputDirectory $stage -ReleaseBinary $binary -CheckExplorer:$CheckExplorer
    try {
        foreach ($file in $assets) {
            $candidate = [IO.Path]::Combine($stage, $file)
            $target = [IO.Path]::Combine($destination, $file)
            if ($present.Count -eq 3) {
                [IO.File]::Replace($candidate, $target, [IO.Path]::Combine($stage, "$file.previous"))
            } else {
                [IO.File]::Move($candidate, $target)
            }
            $published.Add($file)
        }
        if ([IO.File]::ReadAllText((Join-Path $destination 'SHA256SUMS.txt')) -cne (Get-ReleaseSums $destination)) {
            throw '最终输出文件指纹不匹配。'
        }
    } catch {
        $failure = $_
        $keepStage = $true
        foreach ($file in $published) {
            $target = [IO.Path]::Combine($destination, $file)
            $previous = [IO.Path]::Combine($stage, "$file.previous")
            if ([IO.File]::Exists($previous)) {
                # PS 5.1 coerces a null string argument to an empty path. Retire the failed candidate here instead.
                [IO.File]::Replace($previous, $target, [IO.Path]::Combine($stage, $file))
            }
            else { [IO.File]::Move($target, [IO.Path]::Combine($stage, $file)) }
        }
        $keepStage = $false
        throw $failure
    }
} finally {
    if (!$keepStage) {
        foreach ($file in $assets) {
            [IO.File]::Delete([IO.Path]::Combine($stage, $file))
            [IO.File]::Delete([IO.Path]::Combine($stage, "$file.previous"))
        }
        [IO.Directory]::Delete($stage, $false)
    } else { Write-Warning "原发布包备份保留在 $stage" }
}
foreach ($file in $assets) { Get-Item -LiteralPath ([IO.Path]::Combine($destination, $file)) }
