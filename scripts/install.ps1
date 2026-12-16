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

    Write-Host '      .NET 8 SDK not found. Installing locally to %LocalAppData%\Microsoft\dotnet...' -ForegroundColor Yellow
    $dotnetDir = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet'
    $installer = Join-Path $env:TEMP 'racoon_dotnet-install.ps1'
    Invoke-WebRequest -Uri 'https://dot.net/v1/dotnet-install.ps1' -OutFile $installer -UseBasicParsing
    & $installer -Channel 8.0 -InstallDir $dotnetDir
    if (-not (Test-Path $localDotnet)) {
        throw 'Failed to install .NET 8 SDK locally.'
    }
    return $localDotnet
}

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
    $tempRoot = Join-Path $env:TEMP ('RacoonDoom_Setup_' + [Guid]::NewGuid().ToString('N'))

    Write-Host ''
    Write-Host '======================================================' -ForegroundColor DarkGreen
    Write-Host '   RacoonDoom Installer (Avengers: Doomsday Shield)' -ForegroundColor Green
    Write-Host '   100% Local Windows Spoiler Blocker' -ForegroundColor Gray
    Write-Host '======================================================' -ForegroundColor DarkGreen
    Write-Host ''

    try {
        New-Item -ItemType Directory -Path $tempRoot -Force | Out-Null
        New-Item -ItemType Directory -Path $appDir -Force | Out-Null

        # 1. Stop any running RacoonDoom instance
        $running = Get-Process -Name 'RacoonDoom.App' -ErrorAction SilentlyContinue
        if ($running) {
            Write-Host '[1/5] Stopping running RacoonDoom instance...' -ForegroundColor Cyan
            $running | Stop-Process -Force
            Start-Sleep -Milliseconds 600
        }
        else {
            Write-Host '[1/5] Environment check complete.' -ForegroundColor Cyan
        }

        $scriptDir = $PSScriptRoot
        $hasScriptDir = -not [string]::IsNullOrWhiteSpace($scriptDir)
        $repoRoot = if ($hasScriptDir) { Split-Path -Parent $scriptDir } else { $null }
        $resolvedExe = $null

        # 2-A. Check local prebuilt binary (when run from extracted Release zip)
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
                    Write-Host "[2/5] Found local executable: $cand" -ForegroundColor Cyan
                    break
                }
            }
        }

        # 2-B. Download latest GitHub Release
        if (-not $resolvedExe -and -not $FromSource) {
            Write-Host '[2/5] Checking latest GitHub Release...' -ForegroundColor Cyan
            $releaseApi = "https://api.github.com/repos/$repoOwner/$repoName/releases/latest"
            try {
                $headers = @{ 'User-Agent' = 'RacoonDoom-Installer' }
                $release = Invoke-RestMethod -Uri $releaseApi -Headers $headers -TimeoutSec 20
                $zipAsset = $release.assets | Where-Object { $_.name -like '*.zip' } | Select-Object -First 1
                $exeAsset = $release.assets | Where-Object { $_.name -eq 'RacoonDoom.App.exe' } | Select-Object -First 1

                if ($zipAsset) {
                    $zipPath = Join-Path $tempRoot $zipAsset.name
                    $extractDir = Join-Path $tempRoot 'release'
                    Write-Host "      Downloading $($zipAsset.name) ($($release.tag_name))..." -ForegroundColor Gray
                    Invoke-WebRequest -Uri $zipAsset.browser_download_url -OutFile $zipPath -Headers $headers -UseBasicParsing
                    Expand-Archive -Path $zipPath -DestinationPath $extractDir -Force
                    $found = Get-ChildItem -Path $extractDir -Filter 'RacoonDoom.App.exe' -Recurse | Select-Object -First 1
                    if ($found) {
                        $resolvedExe = $found.FullName
                    }
                }
                elseif ($exeAsset) {
                    $dlExe = Join-Path $tempRoot 'RacoonDoom.App.exe'
                    Write-Host "      Downloading $($exeAsset.name) ($($release.tag_name))..." -ForegroundColor Gray
                    Invoke-WebRequest -Uri $exeAsset.browser_download_url -OutFile $dlExe -Headers $headers -UseBasicParsing
                    if (Test-Path $dlExe) {
                        $resolvedExe = $dlExe
                    }
                }
            }
            catch {
                Write-Host '      Could not download Release binary; falling back to source build.' -ForegroundColor Yellow
            }
        }

        # 2-C. Fallback: build self-contained single-file from source
        if (-not $resolvedExe) {
            Write-Host '[2/5] Building self-contained executable from source...' -ForegroundColor Cyan
            $buildRoot = $null
            if ($repoRoot -and (Test-Path (Join-Path $repoRoot 'src\RacoonDoom.App\RacoonDoom.App.csproj'))) {
                $buildRoot = $repoRoot
            }
            else {
                $srcZip = Join-Path $tempRoot 'main.zip'
                $srcExtract = Join-Path $tempRoot 'src'
                $archiveUrl = "https://github.com/$repoOwner/$repoName/archive/refs/heads/main.zip"
                Write-Host "      Downloading source archive: $archiveUrl" -ForegroundColor Gray
                Invoke-WebRequest -Uri $archiveUrl -OutFile $srcZip -UseBasicParsing
                Expand-Archive -Path $srcZip -DestinationPath $srcExtract -Force
                $csproj = Get-ChildItem -Path $srcExtract -Filter 'RacoonDoom.App.csproj' -Recurse | Select-Object -First 1
                if (-not $csproj) {
                    throw 'Could not locate RacoonDoom.App.csproj in source archive.'
                }
                $buildRoot = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $csproj.FullName))
            }

            $dotnetExe = Resolve-DotNet8Sdk
            $appProj = Join-Path $buildRoot 'src\RacoonDoom.App\RacoonDoom.App.csproj'
            $pubDir = Join-Path $tempRoot 'publish'

            Write-Host '      Publishing .NET 8 single-file executable (win-x64)...' -ForegroundColor Gray
            & $dotnetExe publish $appProj `
                -c Release `
                -r win-x64 `
                --self-contained true `
                -p:PublishSingleFile=true `
                -p:IncludeNativeLibrariesForSelfExtract=true `
                -p:EnableCompressionInSingleFile=false `
                -p:DebugType=None `
                -p:DebugSymbols=false `
                -o $pubDir

            if ($LASTEXITCODE -ne 0) {
                throw "dotnet publish failed with exit code $LASTEXITCODE"
            }

            $builtExe = Join-Path $pubDir 'RacoonDoom.App.exe'
            if (-not (Test-Path $builtExe)) {
                throw 'Built RacoonDoom.App.exe was not found.'
            }
            $resolvedExe = $builtExe
        }

        # 3. Copy executable and uninstaller to %LocalAppData%\RacoonDoom\app
        Write-Host "[3/5] Installing to: $appDir" -ForegroundColor Cyan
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

        # 4. Create Start Menu and Desktop shortcuts + optional startup entry
        Write-Host '[4/5] Creating Start Menu & Desktop shortcuts...' -ForegroundColor Cyan
        $wsh = New-Object -ComObject WScript.Shell

        $startMenuPath = Join-Path ([Environment]::GetFolderPath('Programs')) 'RacoonDoom.lnk'
        $desktopPath = Join-Path ([Environment]::GetFolderPath('Desktop')) 'RacoonDoom.lnk'

        foreach ($shortcutPath in @($startMenuPath, $desktopPath)) {
            $sc = $wsh.CreateShortcut($shortcutPath)
            $sc.TargetPath = $targetExe
            $sc.WorkingDirectory = $appDir
            $sc.IconLocation = "$targetExe,0"
            $sc.Description = 'RacoonDoom - Avengers: Doomsday Spoiler Blocker'
            $sc.Save()
        }

        $enableAutoStart = $AutoStart.IsPresent
        if (-not $AutoStart.IsPresent -and [Environment]::UserInteractive -and $Host.Name -eq 'ConsoleHost') {
            try {
                $ans = Read-Host 'Start RacoonDoom automatically on Windows login? (y/N)'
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
            Write-Host '      Added Windows startup auto-run entry.' -ForegroundColor Green
        }

        # 5. Verify Windows local OCR languages
        Write-Host '[5/5] Checking Windows local OCR languages (ko / en-US)...' -ForegroundColor Cyan
        try {
            [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType = WindowsRuntime] | Out-Null
            $langs = [Windows.Media.Ocr.OcrEngine]::AvailableRecognizerLanguages | ForEach-Object { $_.LanguageTag }
            if ($langs -contains 'ko') {
                Write-Host "      OCR ready: $($langs -join ', ')" -ForegroundColor Green
            }
            else {
                Write-Host "      Warning: Korean (ko) OCR pack not detected (found: $($langs -join ', '))." -ForegroundColor Yellow
                Write-Host '      For KakaoTalk PC OCR fallback, install Korean OCR in Windows Settings > Time & Language > Language & Region.' -ForegroundColor Yellow
            }
        }
        catch {
            Write-Host '      Skipped OCR language check.' -ForegroundColor DarkGray
        }

        Write-Host ''
        Write-Host 'Installation complete!' -ForegroundColor Green
        Write-Host " - Installed path : $targetExe" -ForegroundColor Gray
        Write-Host ' - Hotkey         : Ctrl + Shift + D (Toggle sidebar)' -ForegroundColor Gray
        Write-Host ' - Uninstall      : Run uninstall.bat in the install folder' -ForegroundColor Gray
        Write-Host ''

        if (-not $NoLaunch) {
            Write-Host 'Launching RacoonDoom...' -ForegroundColor Green
            Start-Process -FilePath $targetExe -WorkingDirectory $appDir
        }
    }
    finally {
        if (Test-Path $tempRoot) {
            Remove-Item -Path $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

Install-RacoonDoom @args
