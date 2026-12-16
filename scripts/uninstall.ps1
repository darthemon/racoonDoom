function Uninstall-RacoonDoom {
    [CmdletBinding()]
    param(
        [switch]$PurgeSettings
    )

    $ErrorActionPreference = 'Stop'

    $installRoot = Join-Path $env:LOCALAPPDATA 'RacoonDoom'
    $appDir = Join-Path $installRoot 'app'

    Write-Host ''
    Write-Host '======================================================' -ForegroundColor DarkGreen
    Write-Host '   RacoonDoom Uninstaller' -ForegroundColor Green
    Write-Host '======================================================' -ForegroundColor DarkGreen
    Write-Host ''

    # 1. Stop running app
    $running = Get-Process -Name 'RacoonDoom.App' -ErrorAction SilentlyContinue
    if ($running) {
        Write-Host '[1/4] Stopping running RacoonDoom instance...' -ForegroundColor Cyan
        $running | Stop-Process -Force
        Start-Sleep -Milliseconds 600
    }
    else {
        Write-Host '[1/4] No running process found.' -ForegroundColor Cyan
    }

    # 2. Remove startup entry
    Write-Host '[2/4] Removing Windows startup entry (if any)...' -ForegroundColor Cyan
    $runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
    if (Get-ItemProperty -Path $runKey -Name 'RacoonDoom' -ErrorAction SilentlyContinue) {
        Remove-ItemProperty -Path $runKey -Name 'RacoonDoom' -Force
        Write-Host '      Removed startup auto-run entry.' -ForegroundColor Gray
    }

    # 3. Remove shortcuts (both current and legacy Korean shortcut names)
    Write-Host '[3/4] Removing Start Menu & Desktop shortcuts...' -ForegroundColor Cyan
    $legacyKo = -join ([char]0xB108, [char]0xAD74, [char]0xB460)
    $shortcutNames = @('RacoonDoom.lnk', "RacoonDoom ($legacyKo).lnk")
    $folders = @(
        [Environment]::GetFolderPath('Programs'),
        [Environment]::GetFolderPath('Desktop')
    )
    foreach ($folder in $folders) {
        foreach ($name in $shortcutNames) {
            $sc = Join-Path $folder $name
            if (Test-Path $sc) {
                Remove-Item -Path $sc -Force
            }
        }
    }

    # 4. Remove installed app files
    Write-Host '[4/4] Removing installed files...' -ForegroundColor Cyan
    if (Test-Path $appDir) {
        Remove-Item -Path $appDir -Recurse -Force -ErrorAction SilentlyContinue
    }

    $shouldPurge = $PurgeSettings.IsPresent
    if (-not $PurgeSettings.IsPresent -and (Test-Path $installRoot) -and [Environment]::UserInteractive -and $Host.Name -eq 'ConsoleHost') {
        try {
            $ans = Read-Host 'Also delete custom keywords and settings.json? (y/N)'
            if ($ans -match '^(y|yes)$') {
                $shouldPurge = $true
            }
        }
        catch { }
    }

    if ($shouldPurge -and (Test-Path $installRoot)) {
        Remove-Item -Path $installRoot -Recurse -Force -ErrorAction SilentlyContinue
        Write-Host '      Removed settings and log directory.' -ForegroundColor Gray
    }

    Write-Host ''
    Write-Host 'RacoonDoom has been uninstalled.' -ForegroundColor Green
    Write-Host ''
}

Uninstall-RacoonDoom @args
