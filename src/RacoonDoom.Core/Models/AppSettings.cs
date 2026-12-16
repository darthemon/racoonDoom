namespace RacoonDoom.Core.Models;

/// <summary>
/// 사용자 설정 및 보호 대상 앱 필터링 구성.
/// </summary>
public sealed class AppSettings
{
    private static readonly HashSet<string> SystemIgnoredProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "RacoonDoom.App",
        "SearchHost",
        "ShellExperienceHost",
        "StartMenuExperienceHost",
        "LockApp",
        "Taskmgr",
        "ApplicationFrameHost",
        "explorer"
    };

    private static readonly HashSet<string> KakaoProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "KakaoTalk"
    };

    private static readonly HashSet<string> DiscordProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Discord",
        "DiscordPTB",
        "DiscordCanary"
    };

    private static readonly HashSet<string> BrowserProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome",
        "msedge",
        "firefox",
        "whale",
        "brave",
        "opera",
        "vivaldi"
    };

    public bool ProtectionEnabled { get; set; } = true;
    public MaskStyle MaskStyle { get; set; } = MaskStyle.SolidBox;
    public DetectionIntensity Intensity { get; set; } = DetectionIntensity.Standard;
    public bool ProtectKakaoTalk { get; set; } = true;
    public bool ProtectDiscord { get; set; } = true;
    public bool ProtectBrowsers { get; set; } = true;
    public bool ProtectAllActiveWindows { get; set; } = false;
    public bool EnableOcrFallback { get; set; } = true;

    public bool AutoStartWithWindows { get; set; } = false;
    public bool SidebarTopmost { get; set; } = false;
    public bool StartMinimized { get; set; } = false;
    public bool CloseToTray { get; set; } = false;
    public PerformanceProfile PerformanceProfile { get; set; } = PerformanceProfile.Balanced;

    private int _debounceMilliseconds = 350;
    public int DebounceMilliseconds
    {
        get => _debounceMilliseconds;
        set => _debounceMilliseconds = Math.Clamp(value, 150, 1000);
    }

    public List<string> CustomKeywords { get; set; } = [];

    public int GetEffectiveDebounceMs() => PerformanceProfile switch
    {
        PerformanceProfile.Eco => 500,
        PerformanceProfile.Fast => 250,
        _ => 350
    };

    public int GetEffectivePollIntervalMs() => PerformanceProfile switch
    {
        PerformanceProfile.Eco => 3200,
        PerformanceProfile.Fast => 1000,
        _ => 1800
    };

    public int GetEffectiveOcrMaxDimension() => PerformanceProfile switch
    {
        PerformanceProfile.Eco => 1024,
        PerformanceProfile.Fast => 1600,
        _ => 1280
    };

    /// <summary>
    /// 해당 프로세스 이름이 현재 보호 대상인지 판별합니다.
    /// </summary>
    public bool IsProcessTargeted(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            return false;
        }

        string trimmed = processName.Trim();
        if (trimmed.Equals("RacoonDoom.App", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (SystemIgnoredProcesses.Contains(trimmed))
        {
            return false;
        }

        if (ProtectAllActiveWindows)
        {
            return true;
        }

        if (ProtectKakaoTalk && KakaoProcesses.Contains(trimmed))
        {
            return true;
        }

        if (ProtectDiscord && DiscordProcesses.Contains(trimmed))
        {
            return true;
        }

        if (ProtectBrowsers && BrowserProcesses.Contains(trimmed))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// 카카오톡처럼 UIA 텍스트 노출이 제한되어 OCR 보완이 필수적인 앱인지 확인합니다.
    /// </summary>
    public static bool IsOcrPrimaryProcess(string? processName)
        => !string.IsNullOrWhiteSpace(processName) && KakaoProcesses.Contains(processName.Trim());

    public AppSettings Clone()
        => new()
        {
            ProtectionEnabled = ProtectionEnabled,
            MaskStyle = MaskStyle,
            Intensity = Intensity,
            ProtectKakaoTalk = ProtectKakaoTalk,
            ProtectDiscord = ProtectDiscord,
            ProtectBrowsers = ProtectBrowsers,
            ProtectAllActiveWindows = ProtectAllActiveWindows,
            EnableOcrFallback = EnableOcrFallback,
            AutoStartWithWindows = AutoStartWithWindows,
            SidebarTopmost = SidebarTopmost,
            StartMinimized = StartMinimized,
            CloseToTray = CloseToTray,
            PerformanceProfile = PerformanceProfile,
            DebounceMilliseconds = DebounceMilliseconds,
            CustomKeywords = [.. CustomKeywords]
        };
}
