# Turn the pet's logon autostart on or off.
#
# Usage:  autostart.ps1 on
#         autostart.ps1 off
#
# ASCII only on purpose: everything here must survive any console codepage.
# The exe is located by wildcard so its Chinese file name never appears.

param([string]$mode = "on")

$root = Split-Path -Parent $PSScriptRoot
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$valueName = 'YuProMax'
$legacyNames = @('AhJingPet')

$exe = Get-ChildItem $root -Filter *.exe -File -ErrorAction SilentlyContinue |
       Select-Object -First 1

if ($mode -eq 'off') {
    foreach ($n in @($valueName) + $legacyNames) {
        try {
            Remove-ItemProperty -Path $runKey -Name $n -ErrorAction Stop
            Write-Host ("Removed autostart entry: " + $n)
        } catch { }
    }
    Write-Host "Autostart is now OFF."
    Write-Host "Press any key to close..."
    $null = $Host.UI.RawUI.ReadKey('NoEcho,IncludeKeyDown')
    exit 0
}

if (-not $exe) {
    Write-Host "ERROR: no .exe found in the project folder."
    Write-Host "Press any key to close..."
    $null = $Host.UI.RawUI.ReadKey('NoEcho,IncludeKeyDown')
    exit 1
}

# Quoted, because the path contains no spaces today but might later.
$cmd = '"' + $exe.FullName + '"'

try {
    Set-ItemProperty -Path $runKey -Name $valueName -Value $cmd -ErrorAction Stop

    # drop the old entry left by earlier versions, so Task Manager shows one item
    foreach ($n in $legacyNames) {
        try { Remove-ItemProperty -Path $runKey -Name $n -ErrorAction Stop } catch { }
    }

    Write-Host "Autostart ON"
    Write-Host ("  " + $cmd)
    Write-Host ("  registry value name: " + $valueName)
} catch {
    Write-Host ("ERROR: " + $_.Exception.Message)
}

Write-Host "Press any key to close..."
$null = $Host.UI.RawUI.ReadKey('NoEcho,IncludeKeyDown')
