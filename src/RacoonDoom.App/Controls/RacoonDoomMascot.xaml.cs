using System.Windows;
using WpfUserControl = System.Windows.Controls.UserControl;

namespace RacoonDoom.App.Controls;

public partial class RacoonDoomMascot : WpfUserControl
{
    public static readonly DependencyProperty IsCompactHeadProperty = DependencyProperty.Register(
        nameof(IsCompactHead),
        typeof(bool),
        typeof(RacoonDoomMascot),
        new PropertyMetadata(false, OnIsCompactHeadChanged));

    public RacoonDoomMascot()
    {
        InitializeComponent();
    }

    public bool IsCompactHead
    {
        get => (bool)GetValue(IsCompactHeadProperty);
        set => SetValue(IsCompactHeadProperty, value);
    }

    private static void OnIsCompactHeadChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is RacoonDoomMascot mascot)
        {
            bool compact = (bool)e.NewValue;
            mascot.FullMascotView.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            mascot.CompactMascotView.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
