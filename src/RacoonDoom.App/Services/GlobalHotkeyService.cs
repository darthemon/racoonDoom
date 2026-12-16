using System.Windows.Interop;
using RacoonDoom.App.Native;

namespace RacoonDoom.App.Services;

/// <summary>
/// 전역 단축키(Ctrl+Shift+D)로 사이드바를 열고 닫는 서비스.
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const int HotkeyId = 0x5244; // "RD"
    private readonly HwndSource _hwndSource;
    private bool _registered;
    private bool _disposed;

    public GlobalHotkeyService()
    {
        HwndSourceParameters parameters = new("RacoonDoomHotkeySink")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };

        _hwndSource = new HwndSource(parameters);
        _hwndSource.AddHook(WndProc);

        _registered = NativeMethods.RegisterHotKey(
            _hwndSource.Handle,
            HotkeyId,
            NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT | NativeMethods.MOD_NOREPEAT,
            NativeMethods.VK_D);
    }

    public bool IsRegistered => _registered;
    public event Action? HotkeyPressed;

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            HotkeyPressed?.Invoke();
            handled = true;
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_registered)
        {
            NativeMethods.UnregisterHotKey(_hwndSource.Handle, HotkeyId);
            _registered = false;
        }

        _hwndSource.RemoveHook(WndProc);
        _hwndSource.Dispose();
    }
}
