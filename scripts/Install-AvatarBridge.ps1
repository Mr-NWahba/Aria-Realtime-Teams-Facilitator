<#
.SYNOPSIS
    Prepares the media host to show Aria's D-ID avatar on her Teams video tile.

.DESCRIPTION
    The Teams tile avatar runs a small Python helper (src/RtBot/avatar-bridge) that joins
    D-ID's LiveKit stream. This script checks Python 3.9+ on the VM and installs the helper's
    one package (livekit) for every account, so the bot's service account can load it.

    Run it once, after Publish-ToHost.ps1 has put the bot on the VM. It sends no keys.
    The D-ID key itself is set separately with Set-DidAvatarKey.ps1.

    If Python is missing, install Python 3.12 (64-bit) on the VM first, ticking
    "Install for all users" and "Add python.exe to PATH", then run this again.
#>
[CmdletBinding()]
param(
    # Python on the VM. Set the same value as RtBot:Avatar:PythonPath if it is not "python".
    [string]$PythonPath = "python"
)

$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
New-Item -ItemType Directory -Force -Path artifacts | Out-Null
if (Test-Path "$PSScriptRoot\deployment.local.ps1") { . "$PSScriptRoot\deployment.local.ps1" }
$rg = $env:RTBOT_RESOURCE_GROUP
$vm = $env:RTBOT_VM_NAME
if (-not $rg -or -not $vm) { throw 'Set RTBOT_RESOURCE_GROUP and RTBOT_VM_NAME (see scripts/deployment.example.ps1).' }

$remote = @"
`$ErrorActionPreference = 'Stop'
`$py = '$PythonPath'
`$req = 'C:\rtbot\app\avatar-bridge\requirements.txt'
try { `$ver = & `$py -c "import sys; print('%d.%d' % sys.version_info[:2])" } catch { `$ver = `$null }
if (-not `$ver) { Write-Output "PYTHON_MISSING: '`$py' was not found on the VM."; exit 0 }
if ([version]`$ver -lt [version]'3.9') { Write-Output "PYTHON_TOO_OLD: `$ver (need 3.9 or newer)"; exit 0 }
if (-not (Test-Path `$req)) { Write-Output "BRIDGE_MISSING: run Publish-ToHost.ps1 first (`$req not found)."; exit 0 }
& `$py -m pip install --disable-pip-version-check --upgrade -r `$req 2>&1 | Select-Object -Last 3
& `$py -c "import livekit.rtc; print('AVATAR_BRIDGE_OK livekit', livekit.rtc.__version__)"
"@
$remote | Set-Content artifacts/install-avatar-bridge.ps1 -Encoding UTF8

Write-Host '==> preparing the avatar bridge on the VM' -ForegroundColor Cyan
$out = az vm run-command invoke -g $rg -n $vm --command-id RunPowerShellScript `
    --scripts '@artifacts/install-avatar-bridge.ps1' -o json |
    ConvertFrom-Json | Select-Object -ExpandProperty value |
    Select-Object -ExpandProperty message
$out | Out-Host

if ($out -match 'AVATAR_BRIDGE_OK') {
    Write-Host 'Avatar bridge ready. Restart the RtBot service, then invite Aria to a meeting.' -ForegroundColor Green
} else {
    Write-Warning 'The avatar bridge is not ready. Aria will use the rendered tile until it is.'
}
