using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RacoonDoom.App.Services;
using RacoonDoom.Core.Models;
using WpfButton = System.Windows.Controls.Button;
using WpfColor = System.Windows.Media.Color;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfSolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace RacoonDoom.App.Windows;

public partial class SidebarWindow : Window
{
    private readonly Action<AppSettings> _onSettingsChanged;
    private readonly Action _onRehideAllRequested;
    private readonly Action _onOpenPreviewTestRequested;
    private readonly Action _onExitRequested;
    private readonly List<string> _customKeywords = [];

    private bool _isInitialized;
    private bool _suppressEvents;
    private bool _dockRight = true;
    private bool _allowClose;

    public SidebarWindow(
        AppSettings initialSettings,
        string ocrLanguagesSummary,
        Action<AppSettings> onSettingsChanged,
        Action onRehideAllRequested,
        Action onOpenPreviewTestRequested,
        Action onExitRequested)
    {
        InitializeComponent();
        _isInitialized = true;
        Icon = TrayIconService.CreateWindowIconSource();

        _onSettingsChanged = onSettingsChanged;
        _onRehideAllRequested = onRehideAllRequested;
        _onOpenPreviewTestRequested = onOpenPreviewTestRequested;
        _onExitRequested = onExitRequested;

        OcrLanguagesText.Text = $"OCR 언어: {ocrLanguagesSummary}";
        SyncSettingsFromExternal(initialSettings);
        DockToWorkArea();
    }

    public void ShowAndDock()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        DockToWorkArea();
        Show();
        Activate();
    }

    public void ForceClose()
    {
        _allowClose = true;
        Close();
    }

    public void SyncSettingsFromExternal(AppSettings settings)
    {
        _suppressEvents = true;
        try
        {
            ProtectionToggle.IsChecked = settings.ProtectionEnabled;
            SolidBoxRadio.IsChecked = settings.MaskStyle == MaskStyle.SolidBox;
            FrostedBlurRadio.IsChecked = settings.MaskStyle == MaskStyle.FrostedBlur;

            KakaoCheck.IsChecked = settings.ProtectKakaoTalk;
            DiscordCheck.IsChecked = settings.ProtectDiscord;
            BrowsersCheck.IsChecked = settings.ProtectBrowsers;
            AllWindowsCheck.IsChecked = settings.ProtectAllActiveWindows;
            OcrFallbackCheck.IsChecked = settings.EnableOcrFallback;

            StandardRadio.IsChecked = settings.Intensity == DetectionIntensity.Standard;
            IroncladRadio.IsChecked = settings.Intensity == DetectionIntensity.Ironclad;

            _customKeywords.Clear();
            _customKeywords.AddRange(settings.CustomKeywords);
            RebuildCustomKeywordChips();
            UpdateIntensityDescription(settings.Intensity);
            UpdateStatusPill(settings.ProtectionEnabled);
        }
        finally
        {
            _suppressEvents = false;
        }
    }

    public void UpdateStatus(ScanStatusInfo status)
    {
        UpdateStatusPill(status.ProtectionEnabled);
        ActiveTargetText.Text = string.IsNullOrWhiteSpace(status.TargetTitle)
            ? $"대상 창: {status.TargetProcessName}"
            : $"대상 창: {status.TargetProcessName} ({status.TargetTitle})";
        BlockedCountText.Text = $"현재 가림: {status.ActiveSpoilerCount}건";
        EngineModeText.Text = $"엔진: {status.EngineUsed}";
        RehideAllButton.Content = $"해제된 항목 모두 다시 가리기 ({status.DismissedCount})";
        RehideAllButton.IsEnabled = status.DismissedCount > 0;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            _onExitRequested();
            return;
        }

        base.OnClosing(e);
    }

    private void DockToWorkArea()
    {
        Rect work = SystemParameters.WorkArea;
        Height = Math.Min(780, Math.Max(560, work.Height - 24));
        Top = work.Top + ((work.Height - Height) / 2.0);
        Left = _dockRight ? (work.Right - Width) : work.Left;
        DockSideButton.Content = _dockRight ? "◀" : "▶";
    }

    private AppSettings BuildSettingsFromUi()
    {
        return new AppSettings
        {
            ProtectionEnabled = ProtectionToggle.IsChecked == true,
            MaskStyle = FrostedBlurRadio.IsChecked == true ? MaskStyle.FrostedBlur : MaskStyle.SolidBox,
            ProtectKakaoTalk = KakaoCheck.IsChecked == true,
            ProtectDiscord = DiscordCheck.IsChecked == true,
            ProtectBrowsers = BrowsersCheck.IsChecked == true,
            ProtectAllActiveWindows = AllWindowsCheck.IsChecked == true,
            EnableOcrFallback = OcrFallbackCheck.IsChecked == true,
            Intensity = IroncladRadio.IsChecked == true ? DetectionIntensity.Ironclad : DetectionIntensity.Standard,
            CustomKeywords = [.. _customKeywords]
        };
    }

    private void OnAnySettingChanged(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized || _suppressEvents)
        {
            return;
        }

        AppSettings updated = BuildSettingsFromUi();
        UpdateIntensityDescription(updated.Intensity);
        UpdateStatusPill(updated.ProtectionEnabled);
        _onSettingsChanged(updated);
    }

    private void UpdateIntensityDescription(DetectionIntensity intensity)
    {
        IntensityDescText.Text = intensity == DetectionIntensity.Ironclad
            ? "철통 방어: 표준 규칙 + 판타스틱4·엑스맨·썬더볼츠·MCU 출연진·멀티버스 전체 차단"
            : "표준 보호: 둠스데이·어벤져스·닥터 둠·라트베리아·시크릿 워즈 + 로다주/루소형제 조합 (DOOM Eternal/doomscrolling 제외)";
    }

    private void UpdateStatusPill(bool enabled)
    {
        if (enabled)
        {
            StatusPillBorder.Background = new WpfSolidColorBrush(WpfColor.FromRgb(21, 115, 71));
            StatusPillBorder.BorderBrush = new WpfSolidColorBrush(WpfColor.FromRgb(52, 211, 153));
            StatusPillText.Text = "보호 중";
        }
        else
        {
            StatusPillBorder.Background = new WpfSolidColorBrush(WpfColor.FromRgb(71, 85, 105));
            StatusPillBorder.BorderBrush = new WpfSolidColorBrush(WpfColor.FromRgb(148, 163, 184));
            StatusPillText.Text = "일시 정지";
        }
    }

    private void RebuildCustomKeywordChips()
    {
        CustomKeywordsPanel.Children.Clear();
        if (_customKeywords.Count == 0)
        {
            TextBlock hint = new()
            {
                Text = "등록된 사용자 키워드가 없습니다.",
                Foreground = new WpfSolidColorBrush(WpfColor.FromRgb(100, 116, 139)),
                FontSize = 11
            };
            CustomKeywordsPanel.Children.Add(hint);
            return;
        }

        foreach (string kw in _customKeywords)
        {
            Border chip = new()
            {
                Background = new WpfSolidColorBrush(WpfColor.FromRgb(19, 78, 50)),
                BorderBrush = new WpfSolidColorBrush(WpfColor.FromRgb(52, 211, 153)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(9, 3, 5, 3),
                Margin = new Thickness(0, 0, 6, 6)
            };

            StackPanel row = new() { Orientation = System.Windows.Controls.Orientation.Horizontal };
            row.Children.Add(new TextBlock
            {
                Text = kw,
                Foreground = new WpfSolidColorBrush(WpfColor.FromRgb(236, 253, 245)),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0)
            });

            WpfButton removeBtn = new()
            {
                Content = "×",
                Tag = kw,
                Background = System.Windows.Media.Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = new WpfSolidColorBrush(WpfColor.FromRgb(167, 243, 208)),
                FontWeight = FontWeights.Bold,
                FontSize = 12,
                Padding = new Thickness(3, 0, 3, 0),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            removeBtn.Click += OnRemoveCustomKeywordClicked;
            row.Children.Add(removeBtn);

            chip.Child = row;
            CustomKeywordsPanel.Children.Add(chip);
        }
    }

    private void AddCustomKeywordFromInput()
    {
        string raw = CustomKeywordInput.Text.Trim();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        if (!_customKeywords.Any(k => k.Equals(raw, StringComparison.OrdinalIgnoreCase)))
        {
            _customKeywords.Add(raw);
            RebuildCustomKeywordChips();
            _onSettingsChanged(BuildSettingsFromUi());
        }

        CustomKeywordInput.Clear();
    }

    private void OnAddCustomKeywordClicked(object sender, RoutedEventArgs e)
        => AddCustomKeywordFromInput();

    private void OnCustomKeywordKeyDown(object sender, WpfKeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            AddCustomKeywordFromInput();
            e.Handled = true;
        }
    }

    private void OnRemoveCustomKeywordClicked(object sender, RoutedEventArgs e)
    {
        if (sender is WpfButton { Tag: string kw })
        {
            _customKeywords.RemoveAll(k => k.Equals(kw, StringComparison.OrdinalIgnoreCase));
            RebuildCustomKeywordChips();
            _onSettingsChanged(BuildSettingsFromUi());
        }
    }

    private void OnToggleDockClicked(object sender, RoutedEventArgs e)
    {
        _dockRight = !_dockRight;
        DockToWorkArea();
    }

    private void OnMinimizeClicked(object sender, RoutedEventArgs e)
        => WindowState = WindowState.Minimized;
    private void OnRehideAllClicked(object sender, RoutedEventArgs e) => _onRehideAllRequested();
    private void OnOpenPreviewTestClicked(object sender, RoutedEventArgs e) => _onOpenPreviewTestRequested();
    private void OnExitClicked(object sender, RoutedEventArgs e) => _onExitRequested();

    private void OnHeaderMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }
}
