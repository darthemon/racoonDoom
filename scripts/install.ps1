function Install-RacoonDoom {
    [CmdletBinding()]
    param(
        [switch]$AutoStart,
        [switch]$NoLaunch,
        [switch]$FromSource
    )

    $ErrorActionPreference = 'Stop'
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

    $repoOwner = 'darthemon'
    $repoName = 'racoonDoom'
    $installRoot = Join-Path $env:LOCALAPPDATA 'RacoonDoom'
    $appDir = Join-Path $installRoot 'app'
    $targetExe = Join-Path $appDir 'RacoonDoom.App.exe'
    $tempRoot = Join-Path $env:TEMP ("RacoonDoom_Setup_" + [Guid]::NewGuid().ToString('N'))

    Write-Host ''
    Write-Host '======================================================' -ForegroundColor DarkGreen
    Write-Host '   RacoonDoom (너굴둠) 간편 설치 마법사' -ForegroundColor Green
    Write-Host '   "이 스포일러는 너굴둠이 처리했으니 안심하라구!"' -ForegroundColor Gray
    Write-Host '======================================================' -ForegroundColor DarkGreen
    Write-Host ''

    try {
        New-Item -ItemType Directory -Path $tempRoot -Force | Out-Null
        New-Item -ItemType Directory -Path $appDir -Force | Out-Null

        # 1. 실행 중인 기존 프로세스 종료
        $running = Get-Process -Name 'RacoonDoom.App' -ErrorAction SilentlyContinue
        if ($running) {
            Write-Host '[1/5] 실행 중인 RacoonDoom 종료 중...' -ForegroundColor Cyan
            $running | Stop-Process -Force
            Start-Sleep -Milliseconds 600
        }
        else {
            Write-Host '[1/5] 설치 환경 확인 완료.' -ForegroundColor Cyan
        }

        $scriptDir = $PSScriptRoot
        $hasScriptDir = -not [string]::IsNullOrWhiteSpace($scriptDir)
        $repoRoot = if ($hasScriptDir) { Split-Path -Parent $scriptDir } else { $null }
        $resolvedExe = $null

        # 2-A. 동봉된 릴리스 바이너리 확인 (install.bat 옆 또는 publish 폴더)
        if (-not $FromSource -and $hasScriptDir) {
            $candidates = @(
                (Join-Path $repoRoot 'RacoonDoom.App.exe'),
                (Join-Path $scriptDir 'RacoonDoom.App.exe'),
                (Join-Path $repoRoot 'publish\RacoonDoom.App.exe'),
                (Join-Path $repoRoot 'dist\publish\RacoonDoom.App.exe')
            )
            foreach ($cand in $candidates) {
                if (Test-Path $cand) {
                    $resolvedExe = $cand
                    Write-Host "[2/5] 동봉된 실행 파일 발견: $cand" -ForegroundColor Cyan
                    break
                }
            }
        }

        # 2-B. GitHub Latest Release 다운로드 시도
        if (-not $resolvedExe -and -not $FromSource) {
            Write-Host '[2/5] GitHub 최신 릴리스 확인 중...' -ForegroundColor Cyan
            $releaseApi = "https://api.github.com/repos/$repoOwner/$repoName/releases/latest"
            try {
                $headers = @{ 'User-Agent' = 'RacoonDoom-Installer' }
                $release = Invoke-RestMethod -Uri $releaseApi -Headers $headers -TimeoutSec 15
                $zipAsset = $release.assets | Where-Object { $_.name -like '*.zip' } | Select-Object -First 1
                $exeAsset = $release.assets | Where-Object { $_.name -eq 'RacoonDoom.App.exe' } | Select-Object -First 1

                if ($zipAsset) {
                    $zipPath = Join-Path $tempRoot $zipAsset.name
                    $extractDir = Join-Path $tempRoot 'release'
                    Write-Host "      다운로드 중: $($zipAsset.name) ($($release.tag_name))" -ForegroundColor Gray
                    Invoke-WebRequest -Uri $zipAsset.browser_download_url -OutFile $zipPath -Headers $headers -UseBasicParsing
                    Expand-Archive -Path $zipPath -DestinationPath $extractDir -Force
                    $found = Get-ChildItem -Path $extractDir -Filter 'RacoonDoom.App.exe' -Recurse | Select-Object -First 1
                    if ($found) {
                        $resolvedExe = $found.FullName
                    }
                }
                elseif ($exeAsset) {
                    $dlExe = Join-Path $tempRoot 'RacoonDoom.App.exe'
                    Write-Host "      다운로드 중: $($exeAsset.name) ($($release.tag_name))" -ForegroundColor Gray
                    Invoke-WebRequest -Uri $exeAsset.browser_download_url -OutFile $dlExe -Headers $headers -UseBasicParsing
                    if (Test-Path $dlExe) {
                        $resolvedExe = $dlExe
                    }
                }
            }
            catch {
                Write-Host '      릴리스 바이너리를 아직 가져올 수 없어 소스 코드 빌드 모드로 전환합니다.' -ForegroundColor Yellow
            }
        }

        # 2-C. 소스 코드로부터 로컬 단일 실행 파일(Self-Contained) 빌드
        if (-not $resolvedExe) {
            Write-Host '[2/5] 소스 코드에서 단일 실행 파일 빌드 중 (최초 1회)...' -ForegroundColor Cyan
            $buildRoot = $null
            if ($repoRoot -and (Test-Path (Join-Path $repoRoot 'src\RacoonDoom.App\RacoonDoom.App.csproj'))) {
                $buildRoot = $repoRoot
            }
            else {
                $srcZip = Join-Path $tempRoot 'main.zip'
                $srcExtract = Join-Path $tempRoot 'src'
                $archiveUrl = "https://github.com/$repoOwner/$repoName/archive/refs/heads/main.zip"
                Write-Host "      소스 다운로드 중: $archiveUrl" -ForegroundColor Gray
                Invoke-WebRequest -Uri $archiveUrl -OutFile $srcZip -UseBasicParsing
                Expand-Archive -Path $srcZip -DestinationPath $srcExtract -Force
                $csproj = Get-ChildItem -Path $srcExtract -Filter 'RacoonDoom.App.csproj' -Recurse | Select-Object -First 1
                if (-not $csproj) {
                    throw '소스 아카이브에서 RacoonDoom.App.csproj를 찾을 수 없습니다.'
                }
                $buildRoot = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $csproj.FullName))
            }

            $dotnetExe = Resolve-DotNet8Sdk
            $appProj = Join-Path $buildRoot 'src\RacoonDoom.App\RacoonDoom.App.csproj'
            $pubDir = Join-Path $tempRoot 'publish'

            Write-Host '      .NET 8 단일 실행 파일(Self-Contained) 게시 중...' -ForegroundColor Gray
            & $dotnetExe publish $appProj `
                -c Release `
                -r win-x64 `
                --self-contained true `
                -p:PublishSingleFile=true `
                -p:IncludeNativeLibrariesForSelfExtract=true `
                -p:EnableCompressionInSingleFile=true `
                -p:DebugType=None `
                -p:DebugSymbols=false `
                -o $pubDir

            if ($LASTEXITCODE -ne 0) {
                throw "dotnet publish 실패 (종료 코드: $LASTEXITCODE)"
            }

            $builtExe = Join-Path $pubDir 'RacoonDoom.App.exe'
            if (-not (Test-Path $builtExe)) {
                throw '빌드된 RacoonDoom.App.exe를 찾을 수 없습니다.'
            }
            $resolvedExe = $builtExe
        }

        # 3. 설치 경로로 복사 및 제거 스크립트 배치
        Write-Host "[3/5] 설치 경로로 복사 중: $appDir" -ForegroundColor Cyan
        Copy-Item -Path $resolvedExe -Destination $targetExe -Force

        $scriptsOutDir = Join-Path $appDir 'scripts'
        New-Item -ItemType Directory -Path $scriptsOutDir -Force | Out-Null

        if ($repoRoot -and (Test-Path (Join-Path $repoRoot 'uninstall.bat'))) {
            Copy-Item -Path (Join-Path $repoRoot 'uninstall.bat') -Destination (Join-Path $appDir 'uninstall.bat') -Force
        }
        else {
            try {
                Invoke-WebRequest -Uri "https://raw.githubusercontent.com/$repoOwner/$repoName/main/uninstall.bat" -OutFile (Join-Path $appDir 'uninstall.bat') -UseBasicParsing
            }
            catch { }
        }

        if ($hasScriptDir -and (Test-Path (Join-Path $scriptDir 'uninstall.ps1'))) {
            Copy-Item -Path (Join-Path $scriptDir 'uninstall.ps1') -Destination (Join-Path $scriptsOutDir 'uninstall.ps1') -Force
        }
        else {
            try {
                Invoke-WebRequest -Uri "https://raw.githubusercontent.com/$repoOwner/$repoName/main/scripts/uninstall.ps1" -OutFile (Join-Path $scriptsOutDir 'uninstall.ps1') -UseBasicParsing
            }
            catch { }
        }

        # 4. 바로가기 생성 (시작 메뉴 + 바탕화면) & 자동 시작 설정
        Write-Host '[4/5] 시작 메뉴 및 바탕화면 바로가기 생성 중...' -ForegroundColor Cyan
        $wsh = New-Object -ComObject WScript.Shell

        $startMenuPath = Join-Path ([Environment]::GetFolderPath('Programs')) 'RacoonDoom (너굴둠).lnk'
        $desktopPath = Join-Path ([Environment]::GetFolderPath('Desktop')) 'RacoonDoom (너굴둠).lnk'

        foreach ($shortcutPath in @($startMenuPath, $desktopPath)) {
            $sc = $wsh.CreateShortcut($shortcutPath)
            $sc.TargetPath = $targetExe
            $sc.WorkingDirectory = $appDir
            $sc.Description = 'RacoonDoom (너굴둠) - 어벤져스: 둠스데이 스포일러 자동 가림기'
            $sc.Save()
        }

        $enableAutoStart = $AutoStart.IsPresent
        if (-not $AutoStart.IsPresent -and [Environment]::UserInteractive -and $Host.Name -eq 'ConsoleHost') {
            try {
                $ans = Read-Host 'Windows 시작 시 RacoonDoom을 자동 실행할까요? (Y/n, 기본값 N)'
                if ($ans -match '^(y|yes)$') {
                    $enableAutoStart = $true
                }
            }
            catch {
                $enableAutoStart = $false
            }
        }

        if ($enableAutoStart) {
            $runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
            Set-ItemProperty -Path $runKey -Name 'RacoonDoom' -Value "`"$targetExe`""
            Write-Host '      Windows 자동 실행이 등록되었습니다.' -ForegroundColor Green
        }

        # 5. Windows 로컬 OCR 언어 확인
        Write-Host '[5/5] Windows 로컬 OCR 언어(한국어/영어) 확인 중...' -ForegroundColor Cyan
        try {
            [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType = WindowsRuntime] | Out-Null
            $langs = [Windows.Media.Ocr.OcrEngine]::AvailableRecognizerLanguages | ForEach-Object { $_.LanguageTag }
            if ($langs -contains 'ko') {
                Write-Host "      OCR 준비 완료: $($langs -join ', ')" -ForegroundColor Green
            }
            else {
                Write-Host "      경고: 한국어(ko) OCR 팩이 감지되지 않았습니다. (감지됨: $($langs -join ', '))" -ForegroundColor Yellow
                Write-Host '      카카오톡 PC 등 OCR 보완을 위해 [Windows 설정 > 시간 및 언어 > 언어 및 지역 > 한국어 > 언어 옵션 > 광학 문자 인식]을 설치하세요.' -ForegroundColor Yellow
            }
        }
        catch {
            Write-Host '      OCR 언어 목록 조회를 건너뜁니다.' -ForegroundColor DarkGray
        }

        Write-Host ''
        Write-Host '설치가 완료되었습니다!' -ForegroundColor Green
        Write-Host " - 설치 경로: $targetExe" -ForegroundColor Gray
        Write-Host ' - 단축키: Ctrl + Shift + D (사이드바 열기/닫기)' -ForegroundColor Gray
        Write-Host ' - 제거 방법: 시작 메뉴/설치 폴더의 uninstall.bat 실행' -ForegroundColor Gray
        Write-Host ''

        if (-not $NoLaunch) {
            Write-Host 'RacoonDoom (너굴둠)을 실행합니다...' -ForegroundColor Green
            Start-Process -FilePath $targetExe -WorkingDirectory $appDir
        }
    }
    finally {
        if (Test-Path $tempRoot) {
            Remove-Item -Path $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

function Resolve-DotNet8Sdk {
    $candidates = @()
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) {
        $candidates += $cmd.Source
    }

    $localDotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
    if (Test-Path $localDotnet) {
        $candidates += $localDotnet
    }

    foreach ($exe in ($candidates | Select-Object -Unique)) {
        try {
            $sdks = & $exe --list-sdks 2>$null
            if ($sdks -match '^8\.') {
                return $exe
            }
        }
        catch { }
    }

    Write-Host '      .NET 8 SDK가 없어 사용자 로컬 경로에 자동 설치합니다 (관리자 권한 불필요)...' -ForegroundColor Yellow
    $dotnetDir = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet'
    $installer = Join-Path $env:TEMP 'racoon_dotnet-install.ps1'
    Invoke-WebRequest -Uri 'https://dot.net/v1/dotnet-install.ps1' -OutFile $installer -UseBasicParsing
    & $installer -Channel 8.0 -InstallDir $dotnetDir
    if (-not (Test-Path $localDotnet)) {
        throw '.NET 8 SDK 자동 설치에 실패했습니다.'
    }
    return $localDotnet
}

Install-RacoonDoom @args
