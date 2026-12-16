using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using RacoonDoom.App.Controls;
using RacoonDoom.App.Native;
using RacoonDoom.App.Services;
using RacoonDoom.Core.Models;
using WpfPoint = System.Windows.Point;

namespace RacoonDoom.App.Windows;

/// <summary>
/// 스포일러가 없는 영역은 클릭 투과(WS_EX_TRANSPARENT)하고,
/// 감지된 영역 위 [해제] 버튼에 마우스가 올라갔을 때만 클릭을 허용하는 최상위 투명 오버레이 창.
/// </summary>
public partial class OverlayWindow : Window
{
    private readonly List<SpoilerOverlayCard> _activeCards = [];
    private readonly DispatcherTimer _hitTestTimer;
    private IntPtr _hwnd;
    private bool _isClickThrough = true;

    public OverlayWindow()
    {
        InitializeComponent();

        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        _hitTestTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(30)
        };
        _hitTestTimer.Tick += OnHitTestTick;
    }

    public event Action<SpoilerMatch>? DismissMatchRequested;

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
        OverlayCanvas.Children.Clear();
        _activeCards.Clear();

        if (models.Count == 0 || PresentationSource.FromVisual(OverlayCanvas) is null)
        {
            _hitTestTimer.Stop();
            SetClickThrough(true);
            return;
        }

        foreach (OverlayCardModel model in models)
        {
            ScreenRect r = model.Match.Bounds;
            if (r.IsEmpty)
            {
                continue;
            }

            WpfPoint topLeftDip;
            WpfPoint bottomRightDip;
            try
            {
                topLeftDip = OverlayCanvas.PointFromScreen(new WpfPoint(r.Left, r.Top));
                bottomRightDip = OverlayCanvas.PointFromScreen(new WpfPoint(r.Right, r.Bottom));
            }
            catch
            {
                continue;
            }

            double dipWidth = Math.Max(220, bottomRightDip.X - topLeftDip.X);
            double dipHeight = Math.Max(34, bottomRightDip.Y - topLeftDip.Y);

            double clampedLeft = Math.Clamp(topLeftDip.X, 0, Math.Max(0, ActualWidth - dipWidth));
            double clampedTop = Math.Clamp(topLeftDip.Y, 0, Math.Max(0, ActualHeight - dipHeight));

            SpoilerOverlayCard card = new(model, dipHeight)
            {
                Width = dipWidth,
                Height = dipHeight
            };
            card.DismissRequested += match => DismissMatchRequested?.Invoke(match);

            Canvas.SetLeft(card, clampedLeft);
            Canvas.SetTop(card, clampedTop);
            OverlayCanvas.Children.Add(card);
            _activeCards.Add(card);
        }

        if (_activeCards.Count > 0)
        {
            if (!_hitTestTimer.IsEnabled)
            {
                _hitTestTimer.Start();
            }
        }
        else
        {
            _hitTestTimer.Stop();
            SetClickThrough(true);
        }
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
            // [해제] 버튼 클릭 시에도 보호 중인 타 앱 창 포커스를 뺏지 않음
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
