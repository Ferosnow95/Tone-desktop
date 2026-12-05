# Installs (or removes) the FxSound Audio Enhancer virtual audio driver that Tone routes audio through.
# Mirrors Installer/DfxInstall (the FxSound MSI custom action) for x64. Must run elevated.
# Layout expected next to this script: Drivers\x64\{fxdevcon64.exe,fxvad.inf,...} and Apps\DfxSetupDrv.exe.
param(
    [switch]$Uninstall,
    [switch]$Force
)

$ErrorActionPreference = 'Continue'
$root = $PSScriptRoot
$logDir = Join-Path $env:ProgramData 'Tone'
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$log = Join-Path $logDir 'driver-install.log'
function Write-Log([string]$m) { "$(Get-Date -Format s) $m" | Add-Content -Path $log -Encoding utf8 }

function Test-FxSoundDevice {
    $d = Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue | Where-Object { $_.FriendlyName -like '*FxSound Audio Enhancer*' }
    return [bool]$d
}

function Invoke-Tool([string]$exe, [string]$arguments, [string]$dir) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $exe
    $psi.Arguments = $arguments
    $psi.WorkingDirectory = $dir
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $p = [System.Diagnostics.Process]::Start($psi)
    $out = $p.StandardOutput.ReadToEnd() + $p.StandardError.ReadToEnd()
    $p.WaitForExit()
    Write-Log "$([IO.Path]::GetFileName($exe)) $arguments -> $($out.Trim())"
    return $out.Trim()
}

if ([Environment]::Is64BitOperatingSystem -eq $false -or $env:PROCESSOR_ARCHITECTURE -eq 'ARM64') {
    Write-Log 'Only x64 Windows is supported by this script.'
    exit 3
}

$drv = Join-Path $root 'Drivers\x64'
$apps = Join-Path $root 'Apps'
$fxdevcon = Join-Path $drv 'fxdevcon64.exe'
$setup = Join-Path $apps 'DfxSetupDrv.exe'
$regPath = 'HKLM:\SOFTWARE\DFX\23\devices'

if ($Uninstall) {
    Write-Log 'Removing driver'
    $out = Invoke-Tool $fxdevcon 'remove' $drv
    if ($out -notmatch 'Success') { exit 1 }
    exit 0
}

if ((Test-FxSoundDevice) -and -not $Force) {
    Write-Log 'FxSound Audio Enhancer already present; nothing to install.'
    exit 0
}

Write-Log "Installing driver from $drv"
$out = Invoke-Tool $fxdevcon "install `"$(Join-Path $drv 'fxvad.inf')`"" $drv
if ($out -notmatch 'Success') {
    Write-Log 'fxdevcon install failed'
    exit 1
}

for ($i = 0; $i -lt 20 -and -not (Test-FxSoundDevice); $i++) { Start-Sleep -Milliseconds 500 }

# Re-enable the endpoint if Windows left it disabled (DeviceState 1 = active).
Get-ChildItem 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render' -ErrorAction SilentlyContinue | ForEach-Object {
    $props = Get-ItemProperty -Path (Join-Path $_.PSPath 'Properties') -ErrorAction SilentlyContinue
    if ($props -and ($props.PSObject.Properties.Value -match 'FxSound Audio Enhancer')) {
        $state = (Get-ItemProperty -Path $_.PSPath -Name DeviceState -ErrorAction SilentlyContinue).DeviceState
        if ($state -ne 1) {
            Set-ItemProperty -Path $_.PSPath -Name DeviceState -Value 1 -Type DWord -ErrorAction SilentlyContinue
            Write-Log "Enabled endpoint $($_.PSChildName)"
        }
    }
}

New-Item -Path $regPath -Force | Out-Null
$guid = Invoke-Tool $setup 'getguid' $apps
if ($guid.StartsWith('{') -and $guid.EndsWith('}')) {
    Set-ItemProperty -Path $regPath -Name 'dfx_guid' -Value $guid -Type String
} else {
    Write-Log 'getguid failed'
    exit 2
}
$null = Invoke-Tool $setup 'setname' $apps
$buffer = Invoke-Tool $setup 'defaultbuffersize' $apps
if ($buffer -and $buffer -notmatch 'Failed') {
    Set-ItemProperty -Path $regPath -Name 'default_buffer_size' -Value $buffer -Type String
}
Write-Log 'Driver installed'
exit 0
