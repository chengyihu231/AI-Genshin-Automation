$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$options = @('/nologo','/optimize+','/codepage:65001','/r:System.Web.Extensions.dll',
  '/r:System.Management.dll','/r:System.Runtime.Serialization.dll','/r:System.Xml.Linq.dll')
$shared = @("$PSScriptRoot\Step.cs","$PSScriptRoot\Session.cs","$PSScriptRoot\Hud.cs","$PSScriptRoot\Combat.cs","$PSScriptRoot\ClientCapture.cs")
$shared += @("$PSScriptRoot\PatchNet.cs","$PSScriptRoot\PatchWeights.cs","$PSScriptRoot\TrailObserver.cs")
$shared += "$PSScriptRoot\CombatWeights.cs"
. "$PSScriptRoot\StoryBuild.ps1"
& $compiler @options @ocrRefs "/out:$PSScriptRoot\DragonLink.exe" @shared @storyFiles "$PSScriptRoot\DragonLink.cs"
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed' }
