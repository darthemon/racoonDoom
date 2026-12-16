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
    Write-Host '   RacoonDoom (너굴둠) 제거 마법사' -ForegroundColor Green
    Write-Host '======================================================' -ForegroundColor DarkGreen
    Write-Host ''

    # 1. 실행 중인 앱 종료
    $running = Get-Process -Name 'RacoonDoom.App' -ErrorAction SilentlyContinue
    if ($running) {
        Write-Host '[1/4] 실행 중인 RacoonDoom 종료 중...' -ForegroundColor Cyan
        $running | Stop-Process -Force
        Start-Sleep -Milliseconds 600
    }
    else {
        Write-Host '[1/4] 실행 중인 프로세스 없음.' -ForegroundColor Cyan
    }

    # 2. Windows 자동 실행 레지스트리 제거
    Write-Host '[2/4] 시작프로그램 등록 확인 및 제거 중...' -ForegroundColor Cyan
    $runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
    if (Get-ItemProperty -Path $runKey -Name 'RacoonDoom' -ErrorAction SilentlyContinue) {
        Remove-ItemProperty -Path $runKey -Name 'RacoonDoom' -Force
        Write-Host '      자동 실행 항목을 제거했습니다.' -ForegroundColor Gray
    }

    # 3. 바로가기 제거
    Write-Host '[3/4] 시작 메뉴 및 바탕화면 바로가기 제거 중...' -ForegroundColor Cyan
    $shortcuts = @(
        (Join-Path ([Environment]::GetFolderPath('Programs')) 'RacoonDoom (너굴둠).lnk'),
        (Join-Path ([Environment]::GetFolderPath('Desktop')) 'RacoonDoom (너굴둠).lnk')
    )
    foreach ($sc in $shortcuts) {
        if (Test-Path $sc) {
            Remove-Item -Path $sc -Force
        }
    }

    # 4. 프로그램 파일 제거
    Write-Host '[4/4] 설치 파일 제거 중...' -ForegroundColor Cyan
    if (Test-Path $appDir) {
        Remove-Item -Path $appDir -Recurse -Force -ErrorAction SilentlyContinue
    }

    $shouldPurge = $PurgeSettings.IsPresent
    if (-not $PurgeSettings.IsPresent -and (Test-Path $installRoot) -and [Environment]::UserInteractive -and $Host.Name -eq 'ConsoleHost') {
        try {
            $ans = Read-Host '사용자 키워드 및 설정 파일(settings.json)도 함께 삭제할까요? (y/N)'
            if ($ans -match '^(y|yes)$') {
                $shouldPurge = $true
            }
        }
        catch { }
    }

    if ($shouldPurge -and (Test-Path $installRoot)) {
        Remove-Item -Path $installRoot -Recurse -Force -ErrorAction SilentlyContinue
        Write-Host '      설정 및 로그 폴더까지 모두 삭제했습니다.' -ForegroundColor Gray
    }

    Write-Host ''
    Write-Host 'RacoonDoom (너굴둠) 제거가 완료되었습니다.' -ForegroundColor Green
    Write-Host ''
}

Uninstall-RacoonDoom @args
