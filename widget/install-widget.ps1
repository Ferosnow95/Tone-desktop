# Installs the Tone Xbox Game Bar widget package (run elevated by Tone-Setup).
# Trusts its signing certificate, installs the package with its dependencies and lets it reach
# Tone's loopback API (127.0.0.1:47820).
$ErrorActionPreference = 'Continue'
$root = $PSScriptRoot
$logDir = Join-Path $env:ProgramData 'Tone'
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$log = Join-Path $logDir 'widget-install.log'
function Write-Log([string]$m) { "$(Get-Date -Format s) $m" | Add-Content -Path $log -Encoding utf8 }
trap { Write-Log "Error: $_"; continue }
Write-Log "Widget install started from $root as $([Security.Principal.WindowsIdentity]::GetCurrent().Name)"

$cer = Get-ChildItem (Join-Path $root '*.cer') | Select-Object -First 1
$pkg = Get-ChildItem (Join-Path $root '*.msix'), (Join-Path $root '*.appx') -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $pkg) { Write-Log 'No widget package found'; exit 1 }
if ($cer) {
    Import-Certificate -FilePath $cer.FullName -CertStoreLocation Cert:\LocalMachine\TrustedPeople | Out-Null
    Write-Log "Trusted $($cer.Name)"
}
$deps = @(Get-ChildItem (Join-Path $root 'Dependencies\*') -Include *.appx, *.msix -ErrorAction SilentlyContinue | ForEach-Object FullName)
try {
    if ($deps.Count -gt 0) {
        Add-AppxPackage -Path $pkg.FullName -DependencyPath $deps -ForceApplicationShutdown -ForceUpdateFromAnyVersion
    } else {
        Add-AppxPackage -Path $pkg.FullName -ForceApplicationShutdown -ForceUpdateFromAnyVersion
    }
    Write-Log "Installed $($pkg.Name)"
} catch {
    Write-Log "Add-AppxPackage failed: $_"
    exit 2
}
$pfn = (Get-AppxPackage -Name 'ToneGameBarWidget' | Select-Object -First 1).PackageFamilyName
if ($pfn) {
    & CheckNetIsolation.exe LoopbackExempt -a "-n=$pfn" | Out-Null
    Write-Log "Loopback exemption for $pfn"
}
exit 0
