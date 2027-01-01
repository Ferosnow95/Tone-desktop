# CI only: installs Tone 0.2.1 from its GitHub release, writes settings for it, updates over it with the new setup,
# runs the installed app and uninstalls. Needs an elevated shell and GH_TOKEN.
param(
    [Parameter(Mandatory)][string]$Setup,
    [Parameter(Mandatory)][string]$Repo
)

$ErrorActionPreference = 'Stop'
$logs = (New-Item -ItemType Directory -Force install-logs).FullName
$app = Join-Path $env:ProgramFiles 'Tone'
$data = Join-Path $env:LOCALAPPDATA 'Tone'
$appLog = Join-Path $data 'tone.log'
$driverLog = Join-Path $env:ProgramData 'Tone\driver-install.log'
$problems = @()

function Stop-Tone { Get-Process Tone -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep -Seconds 2 }

# The driver step may hang or fail on a runner; it is reported, never hidden.
function Invoke-Setup([string]$exe, [string]$name) {
    $p = Start-Process $exe -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=$logs\$name.log" -PassThru
    if (-not $p.WaitForExit(360000)) {
        Write-Host "::warning::$name did not finish in 6 minutes; ending the driver tool it waits for"
        Get-Process fxdevcon64, DfxSetupDrv -ErrorAction SilentlyContinue | Stop-Process -Force
        if (-not $p.WaitForExit(240000)) { throw "$name hung" }
    }
    if ($p.ExitCode -ne 0) { throw "$name exited with $($p.ExitCode)" }
    # the installer opens Tone when it is done
    Start-Sleep -Seconds 5
    Stop-Tone
}

function Show-Driver([string]$name) {
    if (Test-Path $driverLog) {
        Copy-Item $driverLog "$logs\driver-$name.log"
        Write-Host "Driver log after ${name}:"
        Get-Content $driverLog | Select-Object -Last 8 | Write-Host
    }
    $device = Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue | Where-Object FriendlyName -like '*FxSound Audio Enhancer*'
    if ($device) { Write-Host "Audio driver: installed" }
    else { Write-Host "::warning::The audio driver did not install on this runner (after $name)" }
}

# Runs the installed app for 20 s; it has to stay up and log no error.
function Test-Run([string]$name, [string[]]$arguments) {
    Remove-Item $appLog -ErrorAction SilentlyContinue
    $p = Start-Process "$app\Tone.exe" -ArgumentList $arguments -PassThru
    Start-Sleep -Seconds 20
    if ($p.HasExited) { $script:problems += "$name`: Tone closed by itself (exit $($p.ExitCode))" }
    Stop-Tone
    if (-not (Test-Path $appLog)) { $script:problems += "$name`: no log written"; return }
    Copy-Item $appLog "$logs\tone-$name.log"
    Get-Content $appLog | Write-Host
    if (Select-String -Path $appLog -Pattern 'ERROR|Unhandled') { $script:problems += "$name`: errors in the log" }
}

gh release download v0.2.1 --repo $Repo --pattern 'Tone-Setup-*.exe' --dir old-setup --clobber
if ($LASTEXITCODE -ne 0) { throw 'Could not download the 0.2.1 setup' }
Stop-Tone
Invoke-Setup (Get-Item old-setup\Tone-Setup-*.exe).FullName 'install-0.2.1'
if (-not (Test-Path "$app\Tone.exe")) { throw '0.2.1 did not install' }
Show-Driver 'install-0.2.1'

Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $data | Out-Null
$sample = Join-Path $PSScriptRoot '..\app\Tone.Core.Tests\Reference\settings-0.2.1-used.json'
Copy-Item $sample "$data\settings.json"
$before = (Get-FileHash "$data\settings.json").Hash

Invoke-Setup $Setup 'update'
Show-Driver 'update'
foreach ($file in 'Tone.exe', 'ToneEngine.dll', 'jamesdsp.dll', 'LICENSE', 'THIRD-PARTY-NOTICES.md', 'Licenses\GPL-3.0.txt',
    'Licenses\Android-NOTICE.txt', 'Assets\Sound\ddc_index.txt', 'Assets\Presets\Music.tone.json', 'Driver\install-driver.ps1') {
    if (-not (Test-Path (Join-Path $app $file))) { $problems += "update: $file is missing" }
}
if (Test-Path "$app\Factsoft") { $problems += 'update: the old preset folder is still there' }
Write-Host "Installed version: $((Get-Item "$app\Tone.exe").VersionInfo.FileVersion)"
# --minimized starts may have migrated already: either way the old file must survive, in place or as the copy
$kept = @("$data\settings-0.2.backup.json", "$data\settings.json") | Where-Object { (Test-Path $_) -and (Get-FileHash $_).Hash -eq $before }
if (-not $kept) { $problems += 'update: the 0.2.1 settings were lost' }

Test-Run 'demo' @('--demo', 'effects')
Test-Run 'first-start' @('--no-engine')
foreach ($file in 'settings-0.2.backup.json', 'migrated-0.2', 'profiles\Global.json', 'profiles\autoeq.json') {
    if (-not (Test-Path (Join-Path $data $file))) { $problems += "migration: $file is missing" }
}
if ((Test-Path "$data\settings-0.2.backup.json") -and (Get-FileHash "$data\settings-0.2.backup.json").Hash -ne $before) {
    $problems += 'migration: the copy differs from the 0.2.1 file'
}

# Tone's device code against the real devices here (the driver just installed adds one): disable, still listed, enable.
Start-Service Audiosrv -ErrorAction SilentlyContinue
dotnet run --project "$PSScriptRoot\..\app\Tone.UiTests" -c Release -- --endpoints
if ($LASTEXITCODE -ne 0) { $problems += 'the real disable and enable path failed' }

$uninstall = Start-Process "$app\unins000.exe" -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=$logs\uninstall.log" -PassThru
if (-not $uninstall.WaitForExit(360000)) { throw 'uninstall hung' }
Start-Sleep -Seconds 10
if (Test-Path "$app\Tone.exe") { $problems += 'uninstall: Tone.exe is still there' }
if (-not (Test-Path "$data\profiles\Global.json")) { $problems += 'uninstall: the settings were removed' }

if ($problems) { $problems | ForEach-Object { Write-Host "::error::$_" }; exit 1 }
Write-Host 'Install, update, run and uninstall checks passed'
