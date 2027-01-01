# Manual read-only calibration, never a live attack. Does not take focus.
param([switch]$SelfTest)
$ErrorActionPreference = 'Stop'
if ($SelfTest) {
    $report = & "$PSScriptRoot\DragonLink.exe" combat-selftest | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or $report.ok -ne $true -or $report.mode -ne 'combat-selftest' -or
        $report.vision.model -ne 'hud-combat-cnn-green7-synthetic' -or $report.vision.parameters -ne 151586 -or $report.vision.cnn_evaluations -ne 2 -or
        $report.submitted -ne 0) { throw 'Offline model check failed' }
    $report | ConvertTo-Json -Depth 4
    return
}
Write-Host "Switch to Genshin within 5 seconds. Read-only check, no USB or input. Hold F12 to stop."
Start-Sleep -Seconds 5
$raw = & "$PSScriptRoot\DragonLink.exe" watch
$data = $raw | ConvertFrom-Json
if ($LASTEXITCODE -ne 0 -or $data.ok -ne $true -or $data.mode -ne 'watch' -or
    $data.submitted -ne 0 -or $data.vision.shadow -ne $true) {
    throw "Observation failed: $($data.error)"
}
$v = $data.vision
Write-Host ("{0} | frames {1} | CNN frames {2} | CNN calls {3} | stop {4} | inputs 0" -f
    $v.model,$v.samples,$v.cnn_frames,$v.cnn_evaluations,$v.reason)
$v | ConvertTo-Json -Depth 6
