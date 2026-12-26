param([string] $Version=".\Orbit.exe",[int[]] $Phases=@())
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$fx = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$refs = 'WindowsBase','PresentationCore','PresentationFramework','UIAutomationTypes','UIAutomationProvider' | ForEach-Object { "/r:$fx\WPF\$_.dll" }
& "$fx\csc.exe" /nologo /codepage:65001 /platform:x64 /out:Latency.exe @refs /r:System.Xaml.dll Latency.cs TestProfile.cs
if ($LASTEXITCODE) { throw 'latency compile failed' }
if (!$Phases.Count) {
    .\Latency.exe $Version
    if ($LASTEXITCODE) { throw 'verification failed' }
}
foreach ($delay in $Phases) {
    .\Latency.exe $Version $delay
    if ($LASTEXITCODE) {throw 'phase test failed'}
}
