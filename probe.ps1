param([string] $Mode="view")
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$fx = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$refs = 'WindowsBase','PresentationCore','PresentationFramework','UIAutomationTypes','UIAutomationProvider' | ForEach-Object { "/r:$fx\WPF\$_.dll" }
& "$fx\csc.exe" /nologo /codepage:65001 /platform:x64 /t:winexe /out:OrbitFixture.exe /r:System.Windows.Forms.dll fixture.cs
if ($LASTEXITCODE) { throw 'Fixture build failed' }
& "$fx\csc.exe" /nologo /codepage:65001 /platform:x64 /out:Probe.exe @refs /r:System.Xaml.dll probe.cs advanced.cs followup.cs background.cs TestProfile.cs
if ($LASTEXITCODE) { throw 'Probe build failed' }
.\Probe.exe $Mode | Tee-Object -FilePath probe.log
if ($LASTEXITCODE) { throw 'Probe failed' }
