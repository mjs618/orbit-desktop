param(
    [ValidateSet('v02','v03','v04','v05','v06','v07','v08')][string[]] $Versions=@('v08'),
    [switch] $ReuseCopies
)
$ErrorActionPreference='Stop'
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$refs = 'WindowsBase','PresentationCore','PresentationFramework' | ForEach-Object { "/r:$fx\WPF\$_.dll" }
$runner=Join-Path $PSScriptRoot 'StreamBench.exe'
& "$fx\csc.exe" /nologo /codepage:65001 /platform:x64 "/out:$runner" @refs /r:System.Xaml.dll /r:System.Windows.Forms.dll "$PSScriptRoot\StreamBench.cs" "$PSScriptRoot\..\TestProfile.cs"
if ($LASTEXITCODE) { throw 'benchmark build failed' }
foreach ($version in $Versions) {
    $copy=Join-Path $PSScriptRoot "Orbit-$version.exe"
    if (!$ReuseCopies) {
        $source=if ($version -eq 'v08') { "$PSScriptRoot\..\Orbit.exe" } else { "$PSScriptRoot\..\..\$version\Orbit.exe" }
        Copy-Item -LiteralPath $source -Destination $copy -Force
    }
    Write-Output "Orbit-$version.exe SHA256=$((Get-FileHash -LiteralPath $copy).Hash)"
    & $runner $copy
    if ($LASTEXITCODE) { throw "benchmark failed for $version" }
}
