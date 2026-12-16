using System.Diagnostics;
using RacoonDoom.App.Native;
using RacoonDoom.Core.Models;

namespace RacoonDoom.App.Services;

public sealed record WindowInfo(
    IntPtr Hwnd,
    string ProcessName,
    string Title,
    ScreenRect Bounds,
    bool IsSelfTestWindow);

/// <summary>
/// SetWinEventHook 기반 활성 창 포커스·이동·스크롤 감지기.
/// Caps Lock OSD, 볼륨 HUD, IME 팝업 등 일시적 오버레이 창이 포커스 이벤트를 발생시켜도
/// 보호 중인 대상 창을 놓치지 않고 유지합니다.
/// </summary>
public sealed class ActiveWindowTracker : IDisposable
{
    private static readonly HashSet<string> TransientOsdProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "TextInputHost",
        "ShellExperienceHost",
        "SearchHost",
        "StartMenuExperienceHost",
        "LockApp",
        "LogiOverlay",
        "logioptionsplus_agent",
        "ScreenClippingHost",
        "SnippingTool",
        "LenovoUtility",
        "LGEOSD",
        "SamsungOSD",
        "AsusOSD",
        "HControl",
        "FnKey",
        "OSD"
    };

    private readonly WindowCaptureService _captureService;
    private readonly uint _ownProcessId;
    private readonly List<IntPtr> _hooks = [];
    private readonly NativeMethods.WinEventDelegate _winEventCallback;
    private readonly Dictionary<uint, string> _processNameCache = [];

    private IntPtr _allowedSelfTestHwnd;
    private WindowInfo? _currentTarget;
    private bool _disposed;

    public ActiveWindowTracker(WindowCaptureService captureService)
    {
        _captureService = captureService;
        _ownProcessId = (uint)Environment.ProcessId;
        _winEventCallback = OnWinEvent;
    }

    public IntPtr AllowedSelfTestHwnd
    {
        get => _allowedSelfTestHwnd;
        set
        {
            _allowedSelfTestHwnd = value;
            RefreshForegroundNow();
        }
    }

    public WindowInfo? CurrentTarget => _currentTarget;

    public event Action<WindowInfo?>? TargetWindowChanged;
    public event Action<WindowInfo>? TargetWindowMovedOrResized;
    public event Action<WindowInfo>? TargetContentPossiblyChanged;

    public void Start()
    {
        InstallHook(NativeMethods.EVENT_SYSTEM_FOREGROUND, NativeMethods.EVENT_SYSTEM_FOREGROUND);
        InstallHook(NativeMethods.EVENT_SYSTEM_MOVESIZEEND, NativeMethods.EVENT_SYSTEM_MOVESIZEEND);
        InstallHook(NativeMethods.EVENT_SYSTEM_SCROLLINGEND, NativeMethods.EVENT_SYSTEM_SCROLLINGEND);

        RefreshForegroundNow();
    }

    public void RefreshForegroundNow()
    {
        IntPtr fg = NativeMethods.GetForegroundWindow();
        HandleForegroundCandidate(fg);
    }

    /// <summary>
    /// 현재 포그라운드 창과 내부 추적 상태를 동기화합니다(일시적 OSD 팝업 무시 + 놓친 포커스 복구).
    /// </summary>
    public WindowInfo? EnsureSyncedWithForeground()
    {
        IntPtr fg = NativeMethods.GetForegroundWindow();
        if (fg != IntPtr.Zero && (_currentTarget is null || _currentTarget.Hwnd != fg))
        {
            HandleForegroundCandidate(fg);
        }

        WindowInfo? refreshed = RefreshCurrentTargetBounds();
        if (refreshed is null && fg != IntPtr.Zero)
        {
            HandleForegroundCandidate(fg);
            refreshed = _currentTarget;
        }

        return refreshed;
    }

    public WindowInfo? RefreshCurrentTargetBounds()
    {
        if (_currentTarget is null)
        {
            return null;
        }

        IntPtr hwnd = _currentTarget.Hwnd;
        if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd))
        {
            _currentTarget = null;
            TargetWindowChanged?.Invoke(null);
            return null;
        }

        ScreenRect bounds = _captureService.GetWindowBounds(hwnd);
        if (bounds.IsEmpty)
        {
            return null;
        }

        _currentTarget = _currentTarget with
        {
            Title = NativeMethods.ReadWindowTitle(hwnd),
            Bounds = bounds
        };
        return _currentTarget;
    }

    private void InstallHook(uint eventMin, uint eventMax)
    {
        IntPtr hook = NativeMethods.SetWinEventHook(
            eventMin,
            eventMax,
            IntPtr.Zero,
            _winEventCallback,
            0,
            0,
            NativeMethods.WINEVENT_OUTOFCONTEXT);

        if (hook != IntPtr.Zero)
        {
            _hooks.Add(hook);
        }
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_disposed || hwnd == IntPtr.Zero)
        {
            return;
        }

        if (eventType == NativeMethods.EVENT_SYSTEM_FOREGROUND)
        {
            HandleForegroundCandidate(hwnd);
            return;
        }

        if (_currentTarget is null || hwnd != _currentTarget.Hwnd)
        {
            return;
        }

        if (eventType == NativeMethods.EVENT_SYSTEM_MOVESIZEEND)
        {
            ScreenRect newBounds = _captureService.GetWindowBounds(hwnd);
            if (!newBounds.IsEmpty && !newBounds.Equals(_currentTarget.Bounds))
            {
                _currentTarget = _currentTarget with { Bounds = newBounds };
                TargetWindowMovedOrResized?.Invoke(_currentTarget);
            }
            return;
        }

        if (eventType == NativeMethods.EVENT_SYSTEM_SCROLLINGEND)
        {
            TargetContentPossiblyChanged?.Invoke(_currentTarget);
        }
    }

    private void HandleForegroundCandidate(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd))
        {
            return;
        }

        NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0)
        {
            return;
        }

        bool isSelfTest = _allowedSelfTestHwnd != IntPtr.Zero && hwnd == _allowedSelfTestHwnd;
        if (pid == _ownProcessId && !isSelfTest)
        {
            // 사이드바나 오버레이 클릭 시 기존 보호 대상 창을 유지
            return;
        }

        string processName = isSelfTest ? "RacoonDoom.PreviewTest" : ResolveProcessName(pid);
        ScreenRect bounds = _captureService.GetWindowBounds(hwnd);
        if (bounds.IsEmpty)
        {
            return;
        }

        if (!isSelfTest && IsTransientOrOverlayWindow(hwnd, processName, bounds))
        {
            // Caps Lock OSD, IME 팝업, 작은 플로팅 유틸리티 창 때문에 기존 오버레이가 꺼지지 않도록 무시
            return;
        }

        string title = NativeMethods.ReadWindowTitle(hwnd);
        WindowInfo info = new(hwnd, processName, title, bounds, isSelfTest);

        bool changed = _currentTarget is null
                       || _currentTarget.Hwnd != info.Hwnd
                       || !string.Equals(_currentTarget.ProcessName, info.ProcessName, StringComparison.OrdinalIgnoreCase);

        _currentTarget = info;

        if (changed)
        {
            TargetWindowChanged?.Invoke(info);
        }
        else
        {
            TargetContentPossiblyChanged?.Invoke(info);
        }
    }

    private static bool IsTransientOrOverlayWindow(IntPtr hwnd, string processName, ScreenRect bounds)
    {
        if (bounds.Width < 140 || bounds.Height < 90)
        {
            return true;
        }

        if (TransientOsdProcesses.Contains(processName))
        {
            return true;
        }

        try
        {
            int exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt32();
            if ((exStyle & NativeMethods.WS_EX_NOACTIVATE) != 0 || (exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0)
            {
                return true;
            }
        }
        catch
        {
        }

        return false;
    }

    private string ResolveProcessName(uint pid)
    {
        if (_processNameCache.TryGetValue(pid, out string? cached))
        {
            return cached;
        }

        try
        {
            using Process proc = Process.GetProcessById((int)pid);
            string name = proc.ProcessName;
            if (_processNameCache.Count > 128)
            {
                _processNameCache.Clear();
            }

            _processNameCache[pid] = name;
            return name;
        }
        catch
        {
            return string.Empty;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (IntPtr hook in _hooks)
        {
            NativeMethods.UnhookWinEvent(hook);
        }

        _hooks.Clear();
    }
}
