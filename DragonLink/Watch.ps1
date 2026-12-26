# Manual read-only calibration, never a live attack. Does not take focus.
$ErrorActionPreference = 'Stop'
Write-Host "Switch to Genshin within 5 seconds. Read-only check, no USB or input. Hold F12 to stop."
Start-Sleep -Seconds 5
$raw = & "$PSScriptRoot\DragonLink.exe" watch
$data = $raw | ConvertFrom-Json
if ($LASTEXITCODE -ne 0 -or $data.ok -ne $true -or $data.mode -ne 'watch' -or
    $data.submitted -ne 0 -or $data.vision.shadow -ne $true) {
    throw "Observation failed: $($data.error)"
}
$data.vision | ConvertTo-Json -Depth 6
