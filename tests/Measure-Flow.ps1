#requires -Version 5.1
<#
.SYNOPSIS
Exercise a Windows release executable on a private desktop with synthetic records.
.EXAMPLE
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests\Measure-Flow.ps1 -Exe ..\baseline\main.exe
.DESCRIPTION
Returns one JSON summary on stdout. Per-key timings and synthetic files remain
under a unique marked subdirectory. No application files except the specified
binary are copied. The measured desktop is never switched to the foreground.
The short and archive profiles each run in a fresh process. Warm-ups and the
five-answer unpaced burst are excluded from the nearest-rank percentiles.
Use identical parameters for comparisons. Changing Samples or Warmup will
also change the number of tasks in the active list, affecting its save cost.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true,Position=0)][Alias('Executable','MainExe')][string]$Exe,
    [string]$OutputDirectory = '',
    [ValidateRange(12,120)][int]$Samples = 20,
    [ValidateRange(1,20)][int]$Warmup = 3,
    [ValidateRange(20,1800)][int]$History = 480,
    [ValidateSet('Both','Short','Archive')][string]$Profile = 'Both',
    [ValidateRange(30,1800)][int]$TimeoutSeconds = 180
)
$ErrorActionPreference = 'Stop'
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot '..\_build\flow' }
$program = Get-Item -LiteralPath $Exe
if ($program.PSIsContainer -or $program.Extension -ne '.exe') { throw 'Supply a release main.exe.' }
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$source = Join-Path $PSScriptRoot 'FlowProbe.cs'
$runId = [Guid]::NewGuid().ToString('N')
$folder = Join-Path ($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)) "flow-$runId"
[void](New-Item -ItemType Directory -Path $folder -Force:$false)
$utf8 = New-Object System.Text.UTF8Encoding($false)
[IO.File]::WriteAllText((Join-Path $folder 'isolated-build.txt'), "flow-$runId", $utf8)
$probe = Join-Path $folder 'FlowProbe.exe'
$compilerArgs = @('/nologo','/platform:x64','/target:exe','/optimize+','/codepage:65001',
    '/reference:System.dll','/reference:System.Core.dll','/reference:System.Drawing.dll',
    '/reference:System.Windows.Forms.dll','/reference:System.Web.Extensions.dll',"/out:$probe",$source)
$manifest = Join-Path $PSScriptRoot '..\app.manifest'
if (Test-Path -LiteralPath $manifest -PathType Leaf) { $compilerArgs += "/win32manifest:$manifest" }
$diagnostic = & $compiler @compilerArgs 2>&1
if ($LASTEXITCODE -ne 0) { throw ($diagnostic -join [Environment]::NewLine) }
$hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $program.FullName).Hash
$profiles = if ($Profile -eq 'Both') { @('Short','Archive') } else { @($Profile) }
# The CLR can create an OLE window before a managed STA entry point. Select
# the private desktop at process creation, before any UI thread is initialized.
if (-not ('FlowDesktopLauncher' -as [type])) {
    Add-Type -TypeDefinition @"
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
public static class FlowDesktopLauncher {
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    struct Startup {
        public int size;
        public string reserved, desktop, title;
        public int x,y,cx,cy,xChars,yChars,fill,flags;
        public short show,reservedBytes;
        public IntPtr extra,input,output,error;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Child { public IntPtr process, thread; public uint id, threadId; }
    [DllImport("user32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern IntPtr CreateDesktop(string name,IntPtr device,IntPtr mode,uint flags,uint rights,IntPtr security);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr handle);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool CreateProcess(string exe,StringBuilder args,IntPtr p,IntPtr t,bool inherit,uint flags,
        IntPtr environment,string root,ref Startup info,out Child child);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h,uint ms);
    [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr h,uint code);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr h,out uint code);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    public static int Run(string root,string token,string args,int seconds) {
        var info = new Startup { size=Marshal.SizeOf(typeof(Startup)), desktop="Flow"+token };
        IntPtr desk = CreateDesktop(info.desktop,IntPtr.Zero,IntPtr.Zero,0,0x1ff,IntPtr.Zero);
        if(desk==IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        try {
            Child child;
            string exe = System.IO.Path.Combine(root,"FlowProbe.exe");
            var cmd = new StringBuilder("\""+exe+"\" "+token+" "+args);
            if(!CreateProcess(exe,cmd,IntPtr.Zero,IntPtr.Zero,false,0x08000000,IntPtr.Zero,root,ref info,out child))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            try {
                uint wait = WaitForSingleObject(child.process, (uint)seconds*1000);
                if(wait!=0) {
                    TerminateProcess(child.process,124);
                    WaitForSingleObject(child.process,5000);
                    return 124;
                }
                uint code;
                return GetExitCodeProcess(child.process,out code) ? (int)code : -1;
            } finally { CloseHandle(child.thread); CloseHandle(child.process); }
        } finally { CloseDesktop(desk); }
    }
}
"@
}
$results = @()
foreach ($name in $profiles) {
    $root = Join-Path $folder $name
    [void](New-Item -ItemType Directory -Path $root)
    $token = [Guid]::NewGuid().ToString('N')
    [IO.File]::WriteAllText((Join-Path $root 'isolated-build.txt'), "flow-$token", $utf8)
    $target = Join-Path $root 'main.exe'
    Copy-Item -LiteralPath $program.FullName -Destination $target
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $target).Hash -ne $hash) { throw 'Executable changed during copy.' }
    Copy-Item -LiteralPath $probe -Destination $root
    $count = if ($name -eq 'Short') { 0 } else { $History }
    $resultFile = Join-Path $root 'result.json'
    $exitCode = [FlowDesktopLauncher]::Run($root, $token, "$Samples $Warmup $count", $TimeoutSeconds)
    if ($exitCode -eq 124) {
        $stageFile = Join-Path $root 'stage.txt'
        $stage = if (Test-Path -LiteralPath $stageFile) { [IO.File]::ReadAllText($stageFile) } else { 'startup' }
        [IO.File]::WriteAllText($resultFile, (@{ok=$false;error="Timeout after $TimeoutSeconds seconds";stage=$stage} | ConvertTo-Json), $utf8)
    }
    if (-not (Test-Path -LiteralPath $resultFile)) { throw "Probe failed (exit $exitCode) in $root" }
    $report = [IO.File]::ReadAllText($resultFile) | ConvertFrom-Json
    if (-not $report.ok -or $exitCode -ne 0) { throw "Flow probe failed in $root at $($report.stage) - $($report.error)" }
    $results += [ordered]@{profile=$name; report=$resultFile; historyPerMode=$count; sizes=$report.sizes; checks=$report.checks; timings=$report.timings}
}
$summary = Join-Path $folder 'summary.json'
$json = [ordered]@{ok=$true; version=$program.VersionInfo.FileVersion; sha256=$hash; samples=$Samples; warmup=$Warmup; summary=$summary; method=$report.method; results=$results} | ConvertTo-Json -Depth 12
[IO.File]::WriteAllText($summary,$json,$utf8)
$json
