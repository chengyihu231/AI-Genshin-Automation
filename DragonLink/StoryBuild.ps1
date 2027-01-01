# Use the installed Windows runtime metadata, without any additional downloads.
$ocrRefs = @('/r:System.Runtime.dll')
foreach($metadata in 'Foundation','Graphics','Globalization','Storage','Media'){
    $ocrRefs += "/r:$env:WINDIR\System32\WinMetadata\Windows.$metadata.winmd"
}
$storyFiles = @("$PSScriptRoot\StoryOcr.cs","$PSScriptRoot\StoryWeights.cs",
    "$PSScriptRoot\StoryFrame.cs","$PSScriptRoot\StoryLoop.cs","$PSScriptRoot\Story.cs")
