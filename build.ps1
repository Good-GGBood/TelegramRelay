[CmdletBinding()]
param(
    [string] $XrayZip = "$PSScriptRoot\build\Xray-windows-64.zip",
    [string] $WixZip = "$PSScriptRoot\build\wix314-binaries.zip",
    [string] $YamlPackage = "$PSScriptRoot\build\yamldotnet.18.1.2.nupkg",
    [switch] $Test,
    [switch] $SkipInstaller
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

function Get-VerifiedZip($File, $Url, $Digest) {
    if (!(Test-Path -LiteralPath $File -PathType Leaf)) {
        Invoke-WebRequest -UseBasicParsing -Uri $Url -OutFile $File
    }
    if ((Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash -ne $Digest) {
        throw "Unexpected SHA256: $File"
    }
    (Resolve-Path -LiteralPath $File).Path
}

function Check-Exit($Tool) {
    Write-Host "$Tool exit=$LASTEXITCODE"
    if ($LASTEXITCODE -ne 0) { throw "$Tool failed." }
}

# Resolve optional local archive paths before changing the working directory.
$XrayZip = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($XrayZip)
$WixZip = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($WixZip)
$YamlPackage = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($YamlPackage)
Push-Location $PSScriptRoot
try {
    New-Item -ItemType Directory -Force -Path 'build\runtime','dist' | Out-Null
    $csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $yamlUrl = 'https://api.nuget.org/v3-flatcontainer/yamldotnet/18.1.2/yamldotnet.18.1.2.nupkg'
    $yaml = Get-VerifiedZip $YamlPackage $yamlUrl '96EAEBF79675B8A13E6C4ADD85E1FA1E327ADAE950ACEEDCC008FD46D70D33CF'
    $zip = [IO.Compression.ZipFile]::OpenRead($yaml)
    try {
        [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry('lib/net47/YamlDotNet.dll'), "$PSScriptRoot\build\YamlDotNet.dll", $true)
    } finally { $zip.Dispose() }
    $files = 'Relay Profiles Subscription SubscriptionDocument Speed Routing TelegramStatus MultiHub Smart App Settings Home Preferences Acceleration HomeRates'
    $sources = $files.Split(' ') | ForEach-Object { "src\$_.cs" }
    $flags = '/nologo /platform:x64 /optimize+ /codepage:65001 /r:System.Security.dll /r:System.Web.dll /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll' -split ' '
    $flags += '/r:build\YamlDotNet.dll'
    & $csc @flags /target:winexe /win32icon:src\app.ico /out:build\TelegramRelay.exe @sources
    Check-Exit 'csc'
    $version = [Reflection.AssemblyName]::GetAssemblyName("$PSScriptRoot\build\TelegramRelay.exe").Version.ToString(3)

    $xrayUrl = 'https://github.com/XTLS/Xray-core/releases/download/v26.11.9/Xray-windows-64.zip'
    $wixUrl = 'https://github.com/wixtoolset/wix3/releases/download/wix3141rtm/wix314-binaries.zip'
    $core = Get-VerifiedZip $XrayZip $xrayUrl '1262522266337B824F07BEB8E1375786B437683B3890105469088F8E17E0A69D'
    $zip = [IO.Compression.ZipFile]::OpenRead($core)
    try {
        foreach ($item in 'xray.exe','LICENSE') {
            [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry($item), "$PSScriptRoot\build\runtime\$item", $true)
        }
    } finally { $zip.Dispose() }
    if ($Test) {
        & $csc @flags /target:exe /main:SubscriptionTests /out:build\SubscriptionTests.exe @sources tests\SubscriptionTests.cs
        Check-Exit 'test build'
        & .\build\SubscriptionTests.exe
        Check-Exit 'subscription tests'
    }
    if ($SkipInstaller) { return }
    $tools = Get-VerifiedZip $WixZip $wixUrl '6AC824E1642D6F7277D0ED7EA09411A508F6116BA6FAE0AA5F2C7DAA2FF43D31'
    Expand-Archive -LiteralPath $tools -DestinationPath 'build\wix' -Force

    $license = foreach ($file in 'LICENSE','THIRD_PARTY.txt') {
        (Get-Content -LiteralPath $file -Raw).Replace('\','\\').Replace('{','\{').Replace('}','\}') -replace '\r?\n','\par '
    }
    $rtf = '{\rtf1\ansi\deff0{\fonttbl{\f0 Segoe UI;}}\f0\fs18 ' + ($license -join '\par ') + '}'
    Set-Content -LiteralPath 'build\License.rtf' -Value $rtf -Encoding Ascii
    & .\build\wix\candle.exe -nologo -arch x64 "-dVersion=$version" -out build\Product.wixobj Product.wxs
    Check-Exit 'candle'
    $name = "TelegramRelay-$version-x64.msi"
    & .\build\wix\light.exe -nologo -spdb -sval -ext WixUIExtension -cultures:zh-cn -out "dist\$name" build\Product.wixobj
    Check-Exit 'light'
    $hash = (Get-FileHash -Algorithm SHA256 "dist\$name").Hash.ToLowerInvariant()
    Set-Content -Encoding Ascii -Path "dist\$name.sha256" -Value "$hash  $name"
    Write-Host "$hash  $name"
} finally { Pop-Location }
