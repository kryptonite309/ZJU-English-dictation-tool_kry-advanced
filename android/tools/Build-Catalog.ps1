# Run against the desktop engine and the two public books only. No installed profile is read.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$out = Join-Path $root ('android\app\build\reference\' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path "$out\data" -Force | Out-Null
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$gac = "$env:WINDIR\Microsoft.NET\assembly"
$refs = foreach ($assembly in 'System.Speech','PresentationFramework','PresentationCore','WindowsBase','WindowsFormsIntegration','System.Xaml') {
    $dll = Get-ChildItem -LiteralPath $gac -Filter ($assembly+'.dll') -Recurse -File | Sort-Object FullName -Descending | Select-Object -First 1
    if (!$dll) { throw "Cannot find $assembly" }
    '/reference:' + $dll.FullName
}
$refs += 'System','System.Core','System.Xml','System.Web.Extensions','System.IO.Compression','System.IO.Compression.FileSystem','System.Drawing','System.Windows.Forms' | ForEach-Object { '/reference:' + $_ + '.dll' }
$src = @(Get-ChildItem -LiteralPath $root -File -Filter *.cs | Where-Object Name -notlike '*Tests.cs' | ForEach-Object FullName)
& "$framework\csc.exe" /nologo /codepage:65001 /target:exe /platform:x64 /main:EnglishDictationTool.AndroidReference "/out:$out\Reference.exe" @refs @src "$PSScriptRoot\Reference.cs"
if ($LASTEXITCODE) { throw 'Desktop reference build failed' }
& "$out\Reference.exe" $root $out
if ($LASTEXITCODE) { throw 'Desktop comparison failed' }
