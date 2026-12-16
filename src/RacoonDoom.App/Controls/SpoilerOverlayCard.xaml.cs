using System.Windows;
using RacoonDoom.App.Services;
using RacoonDoom.Core.Models;
using WpfButton = System.Windows.Controls.Button;
using WpfColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;
using WpfSolidColorBrush = System.Windows.Media.SolidColorBrush;
using WpfUserControl = System.Windows.Controls.UserControl;

namespace RacoonDoom.App.Controls;

public partial class SpoilerOverlayCard : WpfUserControl
{
    private readonly OverlayCardModel _model;
    private readonly bool _isCompact;

    public SpoilerOverlayCard(OverlayCardModel model, double dipHeight)
    {
        InitializeComponent();
        _model = model;
        _isCompact = dipHeight < 58;

        ConfigureVisuals();
    }

    public event Action<SpoilerMatch>? DismissRequested;

    private void ConfigureVisuals()
    {
        if (_isCompact)
        {
            CompactLayout.Visibility = Visibility.Visible;
            FullLayout.Visibility = Visibility.Collapsed;
        }
        else
        {
            CompactLayout.Visibility = Visibility.Collapsed;
            FullLayout.Visibility = Visibility.Visible;
            RuleBadgeText.Text = $"{_model.Match.Category} · {_model.Match.MatchedRule}";
        }

        if (_model.MaskStyle == MaskStyle.FrostedBlur)
        {
            if (_model.BlurredBackdrop is not null)
            {
                BackdropImage.Source = _model.BlurredBackdrop;
                BackdropImage.Visibility = Visibility.Visible;
                CardVeil.Background = new WpfSolidColorBrush(WpfColor.FromArgb(196, 6, 30, 19));
            }
            else
            {
                // 캡처가 없는 경우에도 스포일러가 비치지 않도록 고불투명 프로스트 베일 적용
                BackdropImage.Visibility = Visibility.Collapsed;
                CardVeil.Background = new WpfSolidColorBrush(WpfColor.FromArgb(240, 7, 31, 20));
            }
        }
        else
        {
            BackdropImage.Visibility = Visibility.Collapsed;
            CardVeil.Background = new WpfSolidColorBrush(WpfColor.FromArgb(250, 6, 30, 19));
        }
    }

    public ScreenRect GetDismissButtonScreenRect()
    {
        WpfButton targetBtn = _isCompact ? CompactDismissBtn : FullDismissBtn;
        if (!targetBtn.IsVisible || PresentationSource.FromVisual(targetBtn) is null)
        {
            return default;
        }

        try
        {
            WpfPoint topLeft = targetBtn.PointToScreen(new WpfPoint(0, 0));
            WpfPoint bottomRight = targetBtn.PointToScreen(new WpfPoint(targetBtn.ActualWidth, targetBtn.ActualHeight));
            return ScreenRect.FromBounds(topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y);
        }
        catch
        {
            return default;
        }
    }

    private void OnDismissClicked(object sender, RoutedEventArgs e)
    {
        DismissRequested?.Invoke(_model.Match);
    }
}
