$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$fx = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$refs='WindowsBase','PresentationCore','PresentationFramework' | ForEach-Object { "/r:$fx\WPF\$_.dll" }
& "$fx\csc.exe" /nologo /platform:x64 /codepage:65001 /win32manifest:..\app.manifest /out:Check.exe @refs /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Xaml.dll ..\WindowList.cs ..\Placement.cs Check.cs
if ($LASTEXITCODE) { throw 'Compile failed' }
.\Check.exe
if ($LASTEXITCODE) { throw 'Placement checks failed' }
