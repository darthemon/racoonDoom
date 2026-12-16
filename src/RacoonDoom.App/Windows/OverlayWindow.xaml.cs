using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using RacoonDoom.App.Controls;
using RacoonDoom.App.Native;
using RacoonDoom.App.Services;
using RacoonDoom.Core.Models;

namespace RacoonDoom.App.Windows;

/// <summary>
/// 스포일러가 없을 때는 숨김(0 비용) 상태를 유지하고,
/// 스포일러가 감지되면 해당 영역들만 감싸는 최소 크기 최상위 오버레이로 표시합니다.
/// </summary>
public partial class OverlayWindow : Window
{
    private readonly List<SpoilerOverlayCard> _activeCards = [];
    private readonly DispatcherTimer _hitTestTimer;
    private IntPtr _hwnd;
    private bool _isClickThrough = true;
    private string _lastRenderSignature = string.Empty;

    public OverlayWindow()
    {
        InitializeComponent();

        _hitTestTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(35)
        };
        _hitTestTimer.Tick += OnHitTestTick;
    }

    public event Action<SpoilerMatch>? DismissMatchRequested;

    public void InitializeHidden()
    {
        Show();
        Hide();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        int exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt32();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW
                   | NativeMethods.WS_EX_NOACTIVATE
                   | NativeMethods.WS_EX_TOPMOST
                   | NativeMethods.WS_EX_TRANSPARENT;

        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(exStyle));
        _isClickThrough = true;

        // 자체 캡처/OCR 루프에서 오버레이가 자기 자신을 찍지 않도록 제외
        NativeMethods.SetWindowDisplayAffinity(_hwnd, NativeMethods.WDA_EXCLUDEFROMCAPTURE);

        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
    }

    public void UpdateCards(IReadOnlyList<OverlayCardModel> models)
    {
        if (models.Count == 0)
        {
            if (_activeCards.Count > 0 || IsVisible)
            {
                OverlayCanvas.Children.Clear();
                _activeCards.Clear();
                _lastRenderSignature = string.Empty;
                _hitTestTimer.Stop();
                SetClickThrough(true);
                Hide();
            }
            return;
        }

        string signature = BuildRenderSignature(models);
        if (IsVisible && string.Equals(signature, _lastRenderSignature, StringComparison.Ordinal))
        {
            EnsureTopmost();
            return;
        }

        (double scaleX, double scaleY) = ResolveDpiScaleForCard(models[0].Match.Bounds);

        double vLeft = SystemParameters.VirtualScreenLeft;
        double vTop = SystemParameters.VirtualScreenTop;
        double vRight = vLeft + SystemParameters.VirtualScreenWidth;
        double vBottom = vTop + SystemParameters.VirtualScreenHeight;

        List<(OverlayCardModel Model, double Left, double Top, double Width, double Height)> layoutItems = new(models.Count);
        double unionLeft = double.MaxValue;
        double unionTop = double.MaxValue;
        double unionRight = double.MinValue;
        double unionBottom = double.MinValue;

        foreach (OverlayCardModel model in models)
        {
            ScreenRect r = model.Match.Bounds;
            if (r.IsEmpty)
            {
                continue;
            }

            double dipWidth = Math.Max(220, r.Width / scaleX);
            double dipHeight = Math.Max(34, r.Height / scaleY);
            double dipLeft = Math.Clamp(r.Left / scaleX, vLeft, Math.Max(vLeft, vRight - dipWidth));
            double dipTop = Math.Clamp(r.Top / scaleY, vTop, Math.Max(vTop, vBottom - dipHeight));

            layoutItems.Add((model, dipLeft, dipTop, dipWidth, dipHeight));
            unionLeft = Math.Min(unionLeft, dipLeft);
            unionTop = Math.Min(unionTop, dipTop);
            unionRight = Math.Max(unionRight, dipLeft + dipWidth);
            unionBottom = Math.Max(unionBottom, dipTop + dipHeight);
        }

        if (layoutItems.Count == 0)
        {
            OverlayCanvas.Children.Clear();
            _activeCards.Clear();
            _lastRenderSignature = string.Empty;
            _hitTestTimer.Stop();
            SetClickThrough(true);
            Hide();
            return;
        }

        const double pad = 2.0;
        unionLeft = Math.Max(vLeft, unionLeft - pad);
        unionTop = Math.Max(vTop, unionTop - pad);
        unionRight = Math.Min(vRight, unionRight + pad);
        unionBottom = Math.Min(vBottom, unionBottom + pad);

        Left = unionLeft;
        Top = unionTop;
        Width = Math.Max(1, unionRight - unionLeft);
        Height = Math.Max(1, unionBottom - unionTop);

        OverlayCanvas.Children.Clear();
        _activeCards.Clear();

        foreach ((OverlayCardModel model, double left, double top, double width, double height) in layoutItems)
        {
            SpoilerOverlayCard card = new(model, height)
            {
                Width = width,
                Height = height
            };
            card.DismissRequested += match => DismissMatchRequested?.Invoke(match);

            Canvas.SetLeft(card, left - unionLeft);
            Canvas.SetTop(card, top - unionTop);
            OverlayCanvas.Children.Add(card);
            _activeCards.Add(card);
        }

        _lastRenderSignature = signature;

        if (!IsVisible)
        {
            Show();
        }

        EnsureTopmost();

        if (!_hitTestTimer.IsEnabled)
        {
            _hitTestTimer.Start();
        }
    }

    private (double ScaleX, double ScaleY) ResolveDpiScaleForCard(ScreenRect rect)
    {
        try
        {
            NativeMethods.POINT pt = new()
            {
                X = (int)Math.Round(rect.CenterX),
                Y = (int)Math.Round(rect.CenterY)
            };
            IntPtr monitor = NativeMethods.MonitorFromPoint(pt, NativeMethods.MONITOR_DEFAULTTONEAREST);
            if (monitor != IntPtr.Zero
                && NativeMethods.GetDpiForMonitor(monitor, NativeMethods.MDT_EFFECTIVE_DPI, out uint dpiX, out uint dpiY) == 0
                && dpiX > 0 && dpiY > 0)
            {
                return (dpiX / 96.0, dpiY / 96.0);
            }
        }
        catch
        {
        }

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        return (dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0, dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0);
    }

    private void EnsureTopmost()
    {
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.SetWindowPos(
                _hwnd,
                NativeMethods.HWND_TOPMOST,
                0,
                0,
                0,
                0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }
    }

    private static string BuildRenderSignature(IReadOnlyList<OverlayCardModel> models)
    {
        StringBuilder sb = new();
        foreach (OverlayCardModel m in models)
        {
            sb.Append(m.MaskStyle).Append('|')
              .Append(m.Match.MatchKey).Append('|')
              .Append(Math.Round(m.Match.Bounds.Left)).Append(',')
              .Append(Math.Round(m.Match.Bounds.Top)).Append(',')
              .Append(Math.Round(m.Match.Bounds.Width)).Append(',')
              .Append(Math.Round(m.Match.Bounds.Height)).Append(';');
        }

        return sb.ToString();
    }

    private void OnHitTestTick(object? sender, EventArgs e)
    {
        if (_activeCards.Count == 0 || !NativeMethods.GetCursorPos(out NativeMethods.POINT cursor))
        {
            SetClickThrough(true);
            return;
        }

        bool overDismissButton = false;
        foreach (SpoilerOverlayCard card in _activeCards)
        {
            ScreenRect btnRect = card.GetDismissButtonScreenRect();
            if (btnRect.IsEmpty)
            {
                continue;
            }

            ScreenRect hitRect = btnRect.Inflate(5, 5);
            if (cursor.X >= hitRect.Left
                && cursor.X <= hitRect.Right
                && cursor.Y >= hitRect.Top
                && cursor.Y <= hitRect.Bottom)
            {
                overDismissButton = true;
                break;
            }
        }

        SetClickThrough(!overDismissButton);
    }

    private void SetClickThrough(bool enableClickThrough)
    {
        if (_hwnd == IntPtr.Zero || _isClickThrough == enableClickThrough)
        {
            return;
        }

        int exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt32();
        if (enableClickThrough)
        {
            exStyle |= NativeMethods.WS_EX_TRANSPARENT;
        }
        else
        {
            exStyle &= ~NativeMethods.WS_EX_TRANSPARENT;
        }

        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(exStyle));
        _isClickThrough = enableClickThrough;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_MOUSEACTIVATE)
        {
            handled = true;
            return new IntPtr(NativeMethods.MA_NOACTIVATE);
        }

        return IntPtr.Zero;
    }

    protected override void OnClosed(EventArgs e)
    {
        _hitTestTimer.Stop();
        base.OnClosed(e);
    }
}
