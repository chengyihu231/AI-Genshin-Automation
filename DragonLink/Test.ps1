param([string]$Python = "python")
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$tests = Join-Path $env:TEMP ("DragonOffline-"+[guid]::NewGuid().ToString("N")+".exe")
try {
    & $compiler /nologo /codepage:65001 /r:System.Runtime.Serialization.dll /r:System.Xml.Linq.dll "/out:$tests" "$PSScriptRoot\Session.cs" "$PSScriptRoot\Step.cs" "$PSScriptRoot\tests\HostTests.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed' }
    & $tests
    if ($LASTEXITCODE -ne 0) { throw 'Host test failed' }
    & $compiler /nologo /codepage:65001 /main:LaunchTests /r:System.Web.Extensions.dll /r:System.Management.dll /r:System.Runtime.Serialization.dll /r:System.Xml.Linq.dll "/out:$tests" "$PSScriptRoot\DragonLink.cs" "$PSScriptRoot\Session.cs" "$PSScriptRoot\Step.cs" "$PSScriptRoot\tests\LaunchTests.cs"
    if ($LASTEXITCODE -ne 0) { throw 'Launcher test compilation failed' }
    & $tests
    if ($LASTEXITCODE -ne 0) { throw 'Launcher tests failed' }
} finally {
    if (Test-Path -LiteralPath $tests) { Remove-Item -LiteralPath $tests }
}
& $Python -X utf8 -B -m unittest discover -s "$PSScriptRoot\tests" -p 'test_*.py' -v
if ($LASTEXITCODE -ne 0) { throw 'Offline test failed' }
