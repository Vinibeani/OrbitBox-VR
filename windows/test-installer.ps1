# Installs, updates, rolls back and removes the real package in a temporary folder that stands in for
# %LOCALAPPDATA%. The user's own programs, Start menu and SteamVR are not touched.
$ErrorActionPreference = 'Stop'
$setup = (Resolve-Path "$PSScriptRoot\..\dist\OrbitBoxVR-Setup.exe").Path
$temp = Join-Path ([IO.Path]::GetTempPath()) "orbitbox-installer-$PID"
$env:LOCALAPPDATA = $temp
$app = "$temp\Programs\OrbitBoxVR\app"
$panel = "$app\OrbitBoxVR.exe"
$script:failed = 0
function Check($ok, $name) { if ($ok) { "ok      $name" } else { $script:failed++; "FALHOU  $name" } }
function Run($exe, $arguments) { (Start-Process $exe $arguments -PassThru -Wait).ExitCode }
function WaitFor([scriptblock] $done) { foreach ($i in 1..100) { if (& $done) { return $true }; Start-Sleep -Milliseconds 200 }; $false }
function Panels { @(Get-Process 'OrbitBoxVR' -ErrorAction SilentlyContinue | Where-Object Path -eq $panel) }

New-Item -ItemType Directory "$temp\openvr", "$temp\other" | Out-Null
try {
    Check ((Run $setup '--quiet --files-only') -eq 0) 'instala'
    $manifest = Get-Content "$app\manifest.json" -Raw | ConvertFrom-Json
    $bad = $manifest.files.PSObject.Properties | Where-Object { (Get-FileHash "$app\$($_.Name)").Hash -ne $_.Value }
    Check (-not $bad) "hashes dos $(@($manifest.files.PSObject.Properties).Count) arquivos"

    Set-Content "$app\session.json" '{"mine":1}'
    Check ((Run $setup '--quiet --files-only') -eq 0) 'atualiza'
    Check ((Get-Content "$app\session.json") -eq '{"mine":1}') 'atualizar preserva ajustes'
    Check (Test-Path "$temp\Programs\OrbitBoxVR\app.previous\manifest.json") 'guarda a versao anterior'

    Set-Content "$temp\Programs\OrbitBoxVR\app.previous\marker.txt" 'previous'
    Copy-Item $panel "$temp\rollback.exe"
    $ended = Start-Process cmd "/c exit" -PassThru -Wait -WindowStyle Hidden
    Start-Process "$temp\rollback.exe" "--rollback `"$temp\Programs\OrbitBoxVR`" $($ended.Id)"
    Check (WaitFor { (Panels) -and (Test-Path "$app\marker.txt") }) 'volta a versao anterior e abre o programa'
    Check ((Run $setup '--quiet --files-only') -eq 1) 'recusa atualizar com o programa aberto'
    Check (WaitFor { @(Get-Process 'ALVR Dashboard' -ErrorAction SilentlyContinue | Where-Object Path -like "$app\*") }) 'abre o auxiliar que o driver procura'
    # What the program does when the user accepts an update: starts the installer and closes.
    $before = (Panels).Id
    Start-Process $setup "--update `"$temp\Programs\OrbitBoxVR`" --files-only"
    Start-Sleep -Seconds 2
    Check ((Test-Path "$app\marker.txt") -and (Panels).Id -eq $before) 'atualizacao espera o programa fechar'
    Panels | Stop-Process
    Check (WaitFor { (Panels) -and -not (Test-Path "$app\marker.txt") }) 'atualiza sozinha e reabre o programa'
    Check ((Get-Content "$app\session.json") -eq '{"mine":1}') 'atualizacao sozinha preserva ajustes'
    Panels | Stop-Process
    Check (WaitFor { -not (Panels) }) 'programa fechado'

    $paths = "$temp\openvr\openvrpaths.vrpath"
    @{ external_drivers = @("$temp\other", $app); runtime = @('C:\SteamVR') } | ConvertTo-Json | Set-Content $paths
    Check ((Run $panel '--uninstall --quiet') -eq 0) 'desinstala'
    Check (WaitFor { -not (Test-Path "$temp\Programs\OrbitBoxVR") }) 'apaga a pasta'
    $left = (Get-Content $paths -Raw | ConvertFrom-Json)
    Check ((@($left.external_drivers).Count -eq 1) -and ($left.external_drivers[0] -eq "$temp\other") -and $left.runtime) 'so tira o proprio driver do SteamVR'
}
finally {
    Panels | Stop-Process
    Remove-Item -Recurse -Force $temp
}
"$script:failed falhas"
exit $script:failed
