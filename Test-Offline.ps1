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
    $raw = & $Python -B -X utf8 "$PSScriptRoot\skills\genshin-dragon\scripts\controller.py" preview interact
    if ($LASTEXITCODE -ne 0) { throw 'Skill preview failed' }
    $step = $raw | ConvertFrom-Json
    if ($step.ok -ne $true -or $step.mode -ne 'preview' -or $step.submitted -ne 0 -or $step.steps[0].keyboard_hex -ne '0000090000000000') {
        throw 'Unexpected skill receipt'
    }
    Write-Output 'Offline checks passed. No live device was tested.'
} finally {
    $env:DRAGONLINK_HOME = $previous
}
