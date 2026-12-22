param([string]$Configuration = 'Release')
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
$dll = Resolve-Path "$PSScriptRoot/../MapleStory/bin/$Configuration-Review05/MapleStory.dll"
$form = [Reflection.Assembly]::LoadFrom($dll).GetType('MapleStory.Form1')
$flags = [Reflection.BindingFlags]'NonPublic,Static'
function Assert-ReviewResult([bool]$Condition, [string]$Scenario) {
    if (!$Condition) { throw "Failed $Scenario" }
    Write-Output "PASS $Scenario"
}
$result = [Activator]::CreateInstance($form.GetNestedType('SupplyResult','NonPublic'))
foreach ($i in 1..2) {
    $result.Sent(20)
    Assert-ReviewResult (!$result.Observe(20,50)) "no early warning $i"
}
$result.Sent(20)
$result.Reset()
Assert-ReviewResult (!$result.Observe(20,50) -and $result.Failures -eq 0) 'interrupted sample discarded'
foreach ($i in 1..4) {
    $result.Sent(20)
    Assert-ReviewResult ($result.Observe(20,50) -eq ($i -eq 3)) "warn once at third failure $i"
}
$result.Sent(20)
Assert-ReviewResult (!$result.Observe(21,50) -and $result.Failures -eq 0) 'recovery resets warning'
$measure = $form.GetMethod('MeasureBar',$flags)
foreach ($color in [Drawing.Color]::Red,[Drawing.Color]::Blue) {
    $image = [Drawing.Bitmap]::new(100,6)
    try {
        $bar = [Activator]::CreateInstance($form.GetNestedType('Bar','NonPublic'),[object[]]@(
            [Drawing.Rectangle]::new(0,0,100,6),$image.Size,$color.GetHue(),$color.GetSaturation()))
        Assert-ReviewResult ($null -eq $measure.Invoke($null,@($image,$bar))) "empty $color"
        foreach ($y in 0..5) { $image.SetPixel(0,$y,$color) }
        Assert-ReviewResult ($measure.Invoke($null,@($image,$bar)) -eq 1) "one percent $color"
    } finally { $image.Dispose() }
}
$deadline = $form.GetMethod('AttackReadyAt',$flags).Invoke($null,@([long]10000))
Assert-ReviewResult ($deadline -eq 11800) 'attack release plus 1800 ms'
$handle = $form.GetMethod('OpenProcess',$flags).Invoke($null,@([uint32]0x100000,$false,[uint32]$PID))
try {
    $wait = $form.GetMethod('WaitForSingleObject',$flags)
    Assert-ReviewResult ($wait.Invoke($null,@($handle,[uint32]0)) -eq 258) 'current process is alive'
} finally { $handle.Dispose() }
