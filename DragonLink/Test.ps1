param([string]$Python = "python")
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$tests = Join-Path $env:TEMP ("DragonOffline-"+[guid]::NewGuid().ToString("N")+".exe")
try {
    & $compiler /nologo /codepage:65001 /r:System.Runtime.Serialization.dll /r:System.Xml.Linq.dll "/out:$tests" "$PSScriptRoot\Session.cs" "$PSScriptRoot\Step.cs" "$PSScriptRoot\tests\HostTests.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed' }
    & $tests
    if ($LASTEXITCODE -ne 0) { throw 'Host test failed' }
    $net = @("$PSScriptRoot\PatchNet.cs","$PSScriptRoot\PatchWeights.cs","$PSScriptRoot\CombatWeights.cs")
    & $compiler /nologo /optimize+ /codepage:65001 "/out:$tests" @net "$PSScriptRoot\Hud.cs" "$PSScriptRoot\tests\HudTests.cs"
    if ($LASTEXITCODE -ne 0) { throw 'HUD test compilation failed' }
    & $tests
    if ($LASTEXITCODE -ne 0) { throw 'HUD tests failed' }
    $vision = $net + @("$PSScriptRoot\Hud.cs","$PSScriptRoot\Combat.cs","$PSScriptRoot\ClientCapture.cs","$PSScriptRoot\TrailObserver.cs")
    & $compiler /nologo /optimize+ /codepage:65001 /r:System.Web.Extensions.dll "/out:$tests" @net "$PSScriptRoot\Hud.cs" "$PSScriptRoot\ClientCapture.cs" "$PSScriptRoot\TrailObserver.cs" "$PSScriptRoot\tests\TrailTests.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Trail test compilation failed' }
    & $tests
    if ($LASTEXITCODE -ne 0) { throw 'Trail tests failed' }
    & $compiler /nologo /codepage:65001 /main:CombatTests /r:System.Web.Extensions.dll /r:System.Runtime.Serialization.dll /r:System.Xml.Linq.dll "/out:$tests" @vision "$PSScriptRoot\Session.cs" "$PSScriptRoot\Step.cs" "$PSScriptRoot\tests\CombatTests.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Combat test compilation failed' }
    & $tests
    if ($LASTEXITCODE -ne 0) { throw 'Combat tests failed' }
    & $compiler /nologo /codepage:65001 /main:TestCombo /r:System.Web.Extensions.dll /r:System.Runtime.Serialization.dll /r:System.Xml.Linq.dll "/out:$tests" @vision "$PSScriptRoot\Session.cs" "$PSScriptRoot\Step.cs" "$PSScriptRoot\tests\TestCombo.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Combo test compilation failed' }
    & $tests
    if ($LASTEXITCODE -ne 0) { throw 'Combo tests failed' }
    . "$PSScriptRoot\StoryBuild.ps1"
    foreach ($storyTest in 'StoryOcrTests','StoryLoopTests','StoryTests') {
        & $compiler /nologo /optimize+ /codepage:65001 "/main:$storyTest" /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.Runtime.Serialization.dll /r:System.Xml.Linq.dll "/out:$tests" @ocrRefs @vision @storyFiles "$PSScriptRoot\Session.cs" "$PSScriptRoot\Step.cs" "$PSScriptRoot\tests\$storyTest.cs"
        if ($LASTEXITCODE -ne 0) { throw "$storyTest compilation failed" }
        & $tests
        if ($LASTEXITCODE -ne 0) { throw "$storyTest failed" }
    }
    & $compiler /nologo /codepage:65001 /main:LaunchTests /r:System.Web.Extensions.dll /r:System.Management.dll /r:System.Runtime.Serialization.dll /r:System.Xml.Linq.dll "/out:$tests" @vision @ocrRefs @storyFiles "$PSScriptRoot\DragonLink.cs" "$PSScriptRoot\Session.cs" "$PSScriptRoot\Step.cs" "$PSScriptRoot\tests\LaunchTests.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Launcher test compilation failed' }
    & $tests
    if ($LASTEXITCODE -ne 0) { throw 'Launcher tests failed' }
} finally {
    if (Test-Path -LiteralPath $tests) { Remove-Item -LiteralPath $tests }
}
& $Python -X utf8 -B -m unittest discover -s "$PSScriptRoot\tests" -p 'test_*.py' -v
if ($LASTEXITCODE -ne 0) { throw 'Offline test failed' }
if (Get-Command node -ErrorAction SilentlyContinue) {
    & node "$PSScriptRoot\tests\trail-checkpoints.test.mjs"
    if ($LASTEXITCODE -ne 0) { throw 'Route handoff tests failed' }
} else {
    Write-Warning 'Node.js missing, route handoff tests skipped.'
}
