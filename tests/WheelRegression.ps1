param([string]$Exe)
if (!$Exe) {
    $Exe = if (Test-Path "$PSScriptRoot\..\data\book2") { "$PSScriptRoot\..\_build\main.exe" } else { "$PSScriptRoot\..\..\_build\main.exe" }
}
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
$type = [Reflection.Assembly]::LoadFrom((Resolve-Path $Exe)).GetType('EnglishDictationTool.HomeDashboardView', $true)
$view = [Activator]::CreateInstance($type)
$flags = [Reflection.BindingFlags]'Instance,NonPublic'
$index = $type.GetField('selectedIndex',$flags)
$offset = $type.GetField('wheelOffset',$flags)
function Test-WheelInput([int]$delta,[int]$expected) {
    $before = $offset.GetValue($view) - $index.GetValue($view)
    $eventArgs = [Windows.Input.MouseWheelEventArgs]::new([Windows.Input.Mouse]::PrimaryDevice,0,$delta)
    $eventArgs.RoutedEvent = [Windows.Input.Mouse]::MouseWheelEvent
    $view.RaiseEvent($eventArgs)
    $after = $offset.GetValue($view) - $index.GetValue($view)
    if (!$eventArgs.Handled -or $index.GetValue($view) -ne $expected -or [Math]::Abs(($after-$before)%4) -gt 0.00001) {
        throw "Discontinuity or wrong selection for delta $delta, expected $expected"
    }
}
try {
    Test-WheelInput 0 0
    Test-WheelInput -30 0
    Test-WheelInput -90 1
    $offset.SetValue($view,0.25)
    Test-WheelInput 120 0
    Test-WheelInput 120 3
    Test-WheelInput -120 0
    Test-WheelInput -240 2
    Test-WheelInput -120 3
    $offset.SetValue($view,0.0)
    $type.GetMethod('ActivateHit',$flags).Invoke($view,@('mode:0'))
    if ($index.GetValue($view) -ne 0 -or $offset.GetValue($view) -ne 1) { throw 'Click wrap' }
    if ($type.GetMethod('WheelDistance',$flags).Invoke($view,@(2)) -ne -1) { throw 'Outgoing row missing' }
    $type.GetMethod('ActivateHit',$flags).Invoke($view,@('wheel-up'))
    if ($index.GetValue($view) -ne 3) { throw 'Up arrow' }
    $type.GetMethod('ActivateHit',$flags).Invoke($view,@('wheel-down'))
    if ($index.GetValue($view) -ne 0) { throw 'Down arrow' }
    Test-WheelInput -60 0
    $type.GetField('lastWheelTimestamp',$flags).SetValue($view,[long]0)
    Test-WheelInput -60 0
    Test-WheelInput -60 1
    $frame = [Windows.Threading.DispatcherFrame]::new()
    $timer = [Windows.Threading.DispatcherTimer]::new()
    $timer.Interval = [TimeSpan]::FromMilliseconds(920)
    $timer.Add_Tick({ $timer.Stop(); $frame.Continue = $false })
    $timer.Start()
    [Windows.Threading.Dispatcher]::PushFrame($frame)
    if ($offset.GetValue($view) -ne 0 -or $type.GetField('motionTimer',$flags).GetValue($view).IsEnabled) {
        throw 'Animation did not settle and release its timer'
    }
    'PASS wheel continuity, precision, reversal, burst, wrap, arrows and timer shutdown'
} finally { $view.Dispose() }
