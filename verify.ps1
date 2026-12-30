# Run from a disposable source checkout on Windows 11 with an interactive desktop.
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
if (!(Test-Path -LiteralPath .\Orbit.exe)) { .\build.ps1 }
$fx = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$refs='WindowsBase','PresentationCore','PresentationFramework' | ForEach-Object { "/r:$fx\WPF\$_.dll" }
function Invoke-OrbitCheck([string] $name,[string[]] $sources) {
    & "$fx\csc.exe" /nologo /platform:x64 /codepage:65001 "/out:$name.exe" @refs /r:System.Security.dll /r:System.Web.Extensions.dll /r:System.Xaml.dll @sources
    if ($LASTEXITCODE) { throw "$name build" }
    & ".\$name.exe"
    if ($LASTEXITCODE) { throw "$name failed" }
}
(Get-FileHash .\Orbit.exe).Hash
Invoke-OrbitCheck MeterTest Meter.cs,meter-test\Check.cs
Invoke-OrbitCheck ReaderTest Meter.cs,ResultReader.cs,reader-test\Check.cs
Invoke-OrbitCheck SnippetTest SnippetStore.cs,snippet-test\Check.cs
Invoke-OrbitCheck TitleTest TitleIndex.cs,title-test\Check.cs
Invoke-OrbitCheck StateTest SnippetStore.cs,SessionStore.cs,state-test\Check.cs
Invoke-OrbitCheck HistoryTest Meter.cs,ResultReader.cs,history-test\Check.cs
Invoke-OrbitCheck ClientTest ClientActivity.cs,client-test\Check.cs
.\layout-test\check.ps1
Set-Location -LiteralPath $PSScriptRoot
.\probe.ps1 test
Invoke-OrbitCheck WindowTest WindowList.cs,win-test\Test.cs,win-test\ReadBench.cs
.\Probe.exe daily
if ($LASTEXITCODE) {throw 'daily workflow failed'}
.\Probe.exe reading
if ($LASTEXITCODE) {throw 'reply reading failed'}
.\Probe.exe review
if ($LASTEXITCODE) {throw 'in-reader reminders failed'}
.\Probe.exe queue
if ($LASTEXITCODE) {throw 'unread queue failed'}
.\Probe.exe lookup
if ($LASTEXITCODE) {throw 'search preview failed'}
.\Probe.exe bundle
if ($LASTEXITCODE) {throw 'file selection failed'}
.\Probe.exe continuity
if ($LASTEXITCODE) {throw 'continuity failed'}
.\Probe.exe background
if ($LASTEXITCODE) {throw 'background workflow failed'}
.\Probe.exe glance
if ($LASTEXITCODE) {throw 'overview workflow failed'}
.\Probe.exe layout
if ($LASTEXITCODE) {throw 'layout failed'}
.\latency.ps1
