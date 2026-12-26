$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$fx = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$refs = 'WindowsBase','PresentationCore','PresentationFramework' | ForEach-Object { "/r:$fx\WPF\$_.dll" }
& "$fx\csc.exe" /nologo /optimize+ /codepage:65001 /target:winexe /platform:x64 /win32manifest:app.manifest /win32icon:Orbit.ico /out:Orbit.exe @refs /r:System.Xaml.dll /r:System.Security.dll /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /resource:Panel.xaml,Panel.xaml Orbit.cs Sessions.cs Inbox.cs Week.cs SessionStore.cs TitleIndex.cs Meter.cs WindowList.cs Live.cs Placement.cs ClientActivity.cs Paste.cs ResultReader.cs SnippetStore.cs Workspace.cs Library.cs
if ($LASTEXITCODE) { throw 'Orbit build failed' }
