# Builds dist\OrbitBoxVR-Setup.exe with the C# compiler that comes with Windows.
#   .\build.ps1 -Streamer <alvr_streamer_windows.zip or its extracted folder> -Apk <OrbitBoxVR.apk>
# The streamer is ALVR's official v20.14.1 release, which is not changed:
# https://github.com/alvr-org/ALVR/releases/download/v20.14.1/alvr_streamer_windows.zip
param(
    [Parameter(Mandatory)] [string] $Streamer,
    [Parameter(Mandatory)] [string] $Apk,
    # owner/OrbitBox-VR once it is published; empty hides the links and the update check.
    [string] $Repository = 'Vinibeani/OrbitBox-VR'
)
$ErrorActionPreference = 'Stop'
$Streamer = (Resolve-Path $Streamer).Path
$Apk = (Resolve-Path $Apk).Path
$driverHash = '5b2dc0012254fa3c45268ed655c3f589b2d460a62907c620670cfb5d22a48fa8'
$zipHash = '6fbb85432822e9e3162d29b2919cd843bd9805262aef0c4797ffec7c57654a83'
$here = $PSScriptRoot
$repo = (Resolve-Path "$here\..").Path
# One version for the app and the program; versioning.gradle computes the same code.
$properties = Get-Content -Raw "$repo\android\version.properties" | ConvertFrom-StringData
$Version = $properties.VERSION_NAME
$parts = [int[]] $properties.VERSION.Split('.')
$ApkVersionCode = $parts[0] * 10000 + $parts[1] * 100 + $parts[2]
$work = "$here\.work"
$dist = "$repo\dist"
$net = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$csc = "$net\csc.exe"
$wpf = @('PresentationFramework', 'PresentationCore', 'WindowsBase', 'UIAutomationTypes' | ForEach-Object { "/r:$net\WPF\$_.dll" }) +
    "/r:$net\System.Xaml.dll"
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Sha($file) { (Get-FileHash -Algorithm SHA256 -LiteralPath $file).Hash.ToLowerInvariant() }
function Compile($arguments) {
    & $csc '@refs.rsp' /win32icon:app.ico @arguments
    if ($LASTEXITCODE) { throw "csc: $LASTEXITCODE" }
}

New-Item -ItemType Directory -Force $work, $dist | Out-Null
Push-Location $here
try {
    if ($Repository -notmatch '^([\w.-]+/[\w.-]+)?$') { throw "not owner/name: $Repository" }
    $number = ($Version -split '-')[0]
    [IO.File]::WriteAllText("$work\Build.cs", @"
[assembly: System.Reflection.AssemblyVersion("$number.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("$Version")]
[assembly: System.Reflection.AssemblyCompany("Marcos Vinicius Beani de Oliveira")]
[assembly: System.Reflection.AssemblyCopyright("Marcos Vinicius Beani de Oliveira, GPL-3.0")]
static class BuildInfo
{
    public const string Version = "$Version";
    public static readonly string Repository = "$Repository";
}
"@)
    $build = "$work\Build.cs"

    Compile @("/out:$work\OrbitBox.Tests.exe", 'Tests.cs', 'Core.cs', 'Services.cs')
    & "$work\OrbitBox.Tests.exe"
    if ($LASTEXITCODE) { throw 'tests failed' }

    if ($Streamer -like '*.zip') {
        if ((Sha $Streamer) -ne $zipHash) { throw "not ALVR's v20.14.1 release: $Streamer" }
        $extracted = Join-Path $work 'streamer'
        if (Test-Path $extracted) { Remove-Item -Recurse -Force $extracted }
        [IO.Compression.ZipFile]::ExtractToDirectory($Streamer, $extracted)
        $Streamer = $extracted
    }
    if ((Sha "$Streamer\bin\win64\driver_alvr_server.dll") -ne $driverHash) { throw 'unknown ALVR driver' }

    $stage = Join-Path $work 'payload'
    if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
    New-Item -ItemType Directory $stage, "$stage\bin\win64" | Out-Null
    Copy-Item "$Streamer\driver.vrdrivermanifest" $stage
    Copy-Item "$Streamer\bin\win64\*.dll" "$stage\bin\win64"
    Copy-Item -Recurse "$Streamer\licenses" $stage
    Copy-Item "$repo\LICENSE" "$stage\licenses\OrbitBoxVR.txt"
    Copy-Item "$repo\CHANGELOG.md" $stage
    Copy-Item $Apk "$stage\OrbitBoxVR.apk"
    Compile ($wpf + @('/target:winexe', '/win32manifest:app.manifest', '/resource:Theme.xaml,Theme.xaml',
        "/out:$stage\OrbitBoxVR.exe", 'Program.cs', 'MainWindow.cs', 'Orbit.cs', 'Look.cs', 'Engine.cs', 'Core.cs',
        'Services.cs', $build))
    Compile @('/target:winexe', '/win32manifest:app.manifest', "/out:$stage\ALVR Dashboard.exe", 'Companion.cs', $build)

    $files = [ordered]@{}
    Get-ChildItem -Recurse -File $stage | Sort-Object FullName | ForEach-Object {
        $files[$_.FullName.Substring($stage.Length + 1)] = Sha $_.FullName
    }
    $manifest = [ordered]@{ orbitbox = $Version; alvr = '20.14.1'; apkVersionCode = $ApkVersionCode; files = $files }
    [IO.File]::WriteAllText("$stage\manifest.json", ($manifest | ConvertTo-Json))

    $zip = "$work\payload.zip"
    if (Test-Path $zip) { Remove-Item $zip }
    [IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip)
    Compile ($wpf + @('/target:winexe', '/win32manifest:app.manifest', '/resource:Theme.xaml,Theme.xaml',
        "/resource:$zip,payload.zip", "/out:$dist\OrbitBoxVR-Setup.exe", 'Setup.cs', 'Look.cs', 'Core.cs', 'Services.cs', $build))
    Copy-Item $Apk "$dist\OrbitBoxVR-$Version.apk"
    $sums = Get-ChildItem $dist -File | Where-Object Name -in 'OrbitBoxVR-Setup.exe', "OrbitBoxVR-$Version.apk" |
        ForEach-Object { "$(Sha $_.FullName)  $($_.Name)" }
    [IO.File]::WriteAllText("$dist\SHA256SUMS.txt", ($sums -join "`n") + "`n") # sha256sum rejects CRLF
    $sums
}
finally { Pop-Location }
