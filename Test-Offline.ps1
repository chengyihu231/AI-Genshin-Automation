# Run from PowerShell. Does not open a game or connect to the board.
param([string]$Python = 'python', [string]$Node = 'node')
$ErrorActionPreference = 'Stop'
$previous = $env:DRAGONLINK_HOME
try {
    $env:DRAGONLINK_HOME = $null
    & $Python -B -X utf8 "$PSScriptRoot\tests\verify.py"
    if ($LASTEXITCODE -ne 0) { throw 'Catalog or documentation checks failed' }
    & $Node "$PSScriptRoot\tests\checkpoints.test.mjs"
    if ($LASTEXITCODE -ne 0) { throw 'Checkpoint tests failed' }
    & "$PSScriptRoot\DragonLink\Test.ps1" -Python $Python
    & "$PSScriptRoot\DragonLink\Build.ps1"
    & $Python -B -X utf8 "$PSScriptRoot\examples\preview.py"
    if ($LASTEXITCODE -ne 0) { throw 'SDK preview failed' }
    $raw = & $Python -B -X utf8 "$PSScriptRoot\skills\genshin-dragon\scripts\controller.py" preview combat
    if ($LASTEXITCODE -ne 0) { throw 'Combat preview failed' }
    $combat = $raw | ConvertFrom-Json
    if ($combat.vision.reason -ne 'offline_preview' -or $combat.vision.max_taps -ne 8 -or $combat.submitted -ne 0 -or $combat.vision.step.buttons -ne 1) {
        throw 'Unexpected combat preview'
    }
    $reports = @{ interact = '0000090000000000'; grapple = '0000170000000000'; track = '0000190000000000' }
    foreach ($action in $reports.Keys) {
        $raw = & $Python -B -X utf8 "$PSScriptRoot\skills\genshin-dragon\scripts\controller.py" preview $action
        if ($LASTEXITCODE -ne 0) { throw "Skill preview failed for $action" }
        $step = $raw | ConvertFrom-Json
        if ($step.ok -ne $true -or $step.mode -ne 'preview' -or $step.submitted -ne 0 -or $step.steps.Count -ne 1 -or $step.steps[0].keyboard_hex -ne $reports[$action]) {
            throw "Unexpected skill receipt for $action"
        }
    }
    foreach ($action in 'forward','sprint') {
        $duration = if ($action -eq 'forward') { 6000 } else { 5000 }
        $count = if ($action -eq 'forward') { 3 } else { 2 }
        $report = if ($action -eq 'forward') { '00001A0000000000' } else { '02001A0000000000' }
        $raw = & $Python -B -X utf8 "$PSScriptRoot\skills\genshin-dragon\scripts\controller.py" preview $action $duration
        if ($LASTEXITCODE -ne 0) { throw "Preview failed for $action" }
        $batch = $raw | ConvertFrom-Json
        if ($batch.ok -ne $true -or $batch.mode -ne 'preview' -or $batch.submitted -ne 0 -or $batch.steps.Count -ne $count) {
            throw "Unexpected batch for $action"
        }
        foreach ($part in $batch.steps) {
            if ($part.keyboard_hex -ne $report -or $part.ms -ne ($duration / $count) -or $part.gap_ms -ne 0) {
                throw "Unexpected step for $action"
            }
        }
    }
    Write-Output 'Offline checks passed. No live device was tested.'
} finally {
    $env:DRAGONLINK_HOME = $previous
}
