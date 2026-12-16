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
/// SetWinEventHook 기반 활성 창 포커스·이동·스크롤·텍스트 변경 감지기.
/// </summary>
public sealed class ActiveWindowTracker : IDisposable
{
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
        InstallHook(NativeMethods.EVENT_OBJECT_LOCATIONCHANGE, NativeMethods.EVENT_OBJECT_VALUECHANGE);

        RefreshForegroundNow();
    }

    public void RefreshForegroundNow()
    {
        IntPtr fg = NativeMethods.GetForegroundWindow();
        HandleForegroundCandidate(fg);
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

        if (eventType is NativeMethods.EVENT_SYSTEM_MOVESIZEEND or NativeMethods.EVENT_OBJECT_LOCATIONCHANGE)
        {
            if (idObject != 0) // OBJID_WINDOW == 0
            {
                return;
            }

            ScreenRect newBounds = _captureService.GetWindowBounds(hwnd);
            if (!newBounds.IsEmpty && !newBounds.Equals(_currentTarget.Bounds))
            {
                _currentTarget = _currentTarget with { Bounds = newBounds };
                TargetWindowMovedOrResized?.Invoke(_currentTarget);
            }
            return;
        }

        if (eventType is NativeMethods.EVENT_SYSTEM_SCROLLINGEND
            or NativeMethods.EVENT_OBJECT_NAMECHANGE
            or NativeMethods.EVENT_OBJECT_VALUECHANGE)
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
