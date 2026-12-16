using System.Text;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RacoonDoom.Core.Detection;
using RacoonDoom.Core.Models;
using Drawing = System.Drawing;

namespace RacoonDoom.App.Services;

public sealed record OverlayCardModel(
    SpoilerMatch Match,
    MaskStyle MaskStyle,
    BitmapSource? BlurredBackdrop);

public sealed record ScanStatusInfo(
    bool ProtectionEnabled,
    string TargetProcessName,
    string TargetTitle,
    int ActiveSpoilerCount,
    int DismissedCount,
    string EngineUsed,
    string OcrLanguages);

/// <summary>
/// UIA(1차) + Windows 로컬 OCR(2차 폴백/보완) 하이브리드 감지 오케스트레이터.
/// 무할당 썸네일 해시와 선택적 타이머로 유휴 시 CPU/메모리 점유를 최소화합니다.
/// </summary>
public sealed class HybridDetectionCoordinator : IDisposable
{
    private readonly ActiveWindowTracker _tracker;
    private readonly WindowCaptureService _captureService;
    private readonly UiaTextScanner _uiaScanner;
    private readonly WindowsOcrScanner _ocrScanner;
    private readonly SpoilerDetector _detector = new();
    private readonly DismissalRegistry _dismissals = new();
    private readonly SemaphoreSlim _scanLock = new(1, 1);

    private readonly DispatcherTimer _debounceTimer;
    private readonly DispatcherTimer _dirtyCheckTimer;

    private AppSettings _settings;
    private CancellationTokenSource? _scanCts;
    private ulong _lastThumbHash;
    private ScreenRect _lastScannedBounds;
    private IntPtr _lastScannedHwnd;
    private DateTimeOffset _lastOcrRunUtc = DateTimeOffset.MinValue;
    private string _lastPublishedSignature = string.Empty;
    private bool _disposed;

    public HybridDetectionCoordinator(
        ActiveWindowTracker tracker,
        WindowCaptureService captureService,
        UiaTextScanner uiaScanner,
        WindowsOcrScanner ocrScanner,
        AppSettings initialSettings)
    {
        _tracker = tracker;
        _captureService = captureService;
        _uiaScanner = uiaScanner;
        _ocrScanner = ocrScanner;
        _settings = initialSettings.Clone();

        _debounceTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(_settings.GetEffectiveDebounceMs())
        };
        _debounceTimer.Tick += async (_, _) =>
        {
            _debounceTimer.Stop();
            await ExecuteScanAsync(forceScan: true);
        };

        _dirtyCheckTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(_settings.GetEffectivePollIntervalMs())
        };
        _dirtyCheckTimer.Tick += async (_, _) =>
        {
            await ExecuteScanAsync(forceScan: false);
        };

        _tracker.TargetWindowChanged += OnTargetWindowChanged;
        _tracker.TargetWindowMovedOrResized += OnTargetWindowChangedOrMoved;
        _tracker.TargetContentPossiblyChanged += OnTargetContentPossiblyChanged;
    }

    public AppSettings Settings => _settings;
    public int DismissedCount => _dismissals.Count;
    public string OcrLanguagesSummary => _ocrScanner.AvailableLanguagesSummary;

    public event Action<IReadOnlyList<OverlayCardModel>, ScanStatusInfo>? MatchesUpdated;

    public void Start()
    {
        if (_settings.ProtectionEnabled)
        {
            _dirtyCheckTimer.Start();
            ScheduleDebouncedScan(immediate: true);
        }
        else
        {
            PublishClearedStatus(_tracker.CurrentTarget);
        }
    }

    public void UpdateSettings(AppSettings updatedSettings)
    {
        _settings = updatedSettings.Clone();
        _debounceTimer.Interval = TimeSpan.FromMilliseconds(_settings.GetEffectiveDebounceMs());
        _dirtyCheckTimer.Interval = TimeSpan.FromMilliseconds(_settings.GetEffectivePollIntervalMs());
        _lastPublishedSignature = string.Empty;

        if (!_settings.ProtectionEnabled)
        {
            CancelInFlightScan();
            _debounceTimer.Stop();
            _dirtyCheckTimer.Stop();
            PublishClearedStatus(_tracker.CurrentTarget);
            return;
        }

        if (!_dirtyCheckTimer.IsEnabled)
        {
            _dirtyCheckTimer.Start();
        }

        _lastThumbHash = 0;
        ScheduleDebouncedScan(immediate: true);
    }

    public void DismissMatch(SpoilerMatch match)
    {
        _dismissals.Dismiss(match);
        _lastThumbHash = 0;
        _lastPublishedSignature = string.Empty;
        ScheduleDebouncedScan(immediate: true);
    }

    public void RehideAllDismissed()
    {
        _dismissals.ClearAll();
        _lastThumbHash = 0;
        _lastPublishedSignature = string.Empty;
        ScheduleDebouncedScan(immediate: true);
    }

    public void TriggerImmediateScan()
    {
        _lastThumbHash = 0;
        _lastPublishedSignature = string.Empty;
        ScheduleDebouncedScan(immediate: true);
    }

    private void OnTargetWindowChanged(WindowInfo? target)
    {
        CancelInFlightScan();
        _lastThumbHash = 0;

        if (!_settings.ProtectionEnabled || target is null || !IsWindowTargeted(target))
        {
            PublishClearedStatus(target);
            return;
        }

        ScheduleDebouncedScan(immediate: true);
    }

    private void OnTargetWindowChangedOrMoved(WindowInfo target)
    {
        if (!_settings.ProtectionEnabled || !IsWindowTargeted(target))
        {
            return;
        }

        _lastThumbHash = 0;
        ScheduleDebouncedScan(immediate: false);
    }

    private void OnTargetContentPossiblyChanged(WindowInfo target)
    {
        if (!_settings.ProtectionEnabled || !IsWindowTargeted(target))
        {
            return;
        }

        _lastThumbHash = 0;
        ScheduleDebouncedScan(immediate: false);
    }

    private void ScheduleDebouncedScan(bool immediate)
    {
        if (_disposed)
        {
            return;
        }

        _debounceTimer.Stop();
        _debounceTimer.Interval = TimeSpan.FromMilliseconds(immediate ? 40 : _settings.GetEffectiveDebounceMs());
        _debounceTimer.Start();
    }

    private async Task ExecuteScanAsync(bool forceScan)
    {
        if (_disposed)
        {
            return;
        }

        WindowInfo? target = _tracker.RefreshCurrentTargetBounds() ?? _tracker.CurrentTarget;
        if (!_settings.ProtectionEnabled || target is null || !IsWindowTargeted(target))
        {
            PublishClearedStatus(target);
            return;
        }

        if (!await _scanLock.WaitAsync(0))
        {
            return;
        }

        Drawing.Bitmap? capturedBitmap = null;
        try
        {
            CancelInFlightScan();
            _scanCts = new CancellationTokenSource();
            CancellationToken ct = _scanCts.Token;

            AppSettings snapshot = _settings.Clone();
            bool isOcrPrimary = AppSettings.IsOcrPrimaryProcess(target.ProcessName);
            ScreenRect capturedBounds = target.Bounds;
            ulong currentThumbHash = 0;

            // 1. 주기 폴링(forceScan == false) 시 0할당 64x48 썸네일 해시로 화면 변화가 없으면 UIA/OCR 전체 건너뜀
            currentThumbHash = _captureService.ComputeScreenThumbnailHash(target.Bounds);
            if (!forceScan
                && currentThumbHash != 0
                && target.Hwnd == _lastScannedHwnd
                && target.Bounds.Equals(_lastScannedBounds)
                && currentThumbHash == _lastThumbHash)
            {
                return;
            }

            // 2. UIA 1차 스캔 (일반 앱은 주기 폴링 시 캡처 없이 UIA만 수행)
            IReadOnlyList<TextFragment> uiaFragments = await _uiaScanner.ScanAsync(
                target.Hwnd,
                target.Bounds,
                target.ProcessName,
                ct);

            List<TextFragment> allFragments = [.. uiaFragments];
            string engineLabel = "UIA";

            bool ocrCooldownElapsed = (DateTimeOffset.UtcNow - _lastOcrRunUtc).TotalMilliseconds >= snapshot.GetEffectivePollIntervalMs();
            bool shouldRunOcr = snapshot.EnableOcrFallback
                                && _ocrScanner.IsAvailable
                                && !target.IsSelfTestWindow
                                && ocrCooldownElapsed
                                && (isOcrPrimary || (uiaFragments.Count == 0 && forceScan));

            if (target.IsSelfTestWindow && snapshot.EnableOcrFallback && _ocrScanner.IsAvailable && uiaFragments.Count == 0)
            {
                shouldRunOcr = true;
            }

            if (shouldRunOcr)
            {
                _lastOcrRunUtc = DateTimeOffset.UtcNow;
                capturedBitmap = await Task.Run(() => _captureService.CaptureWindow(target.Hwnd, out capturedBounds), ct);
                if (capturedBitmap is not null)
                {
                    IReadOnlyList<TextFragment> ocrFragments = await _ocrScanner.ScanAsync(
                        capturedBitmap,
                        capturedBounds.IsEmpty ? target.Bounds : capturedBounds,
                        target.ProcessName,
                        snapshot.GetEffectiveOcrMaxDimension(),
                        ct);

                    allFragments.AddRange(ocrFragments);
                    engineLabel = uiaFragments.Count > 0 ? "UIA + OCR" : "OCR";
                }
            }

            if (ct.IsCancellationRequested)
            {
                return;
            }

            List<SpoilerMatch> rawMatches = [];
            foreach (TextFragment fragment in allFragments)
            {
                DetectionResult? eval = _detector.Evaluate(fragment.Text, snapshot.Intensity, snapshot.CustomKeywords);
                if (eval is not { IsSpoiler: true })
                {
                    continue;
                }

                string norm = TextNormalizer.NormalizeForComparison(fragment.Text);
                string key = $"{fragment.ProcessName}:{norm}:{Math.Round(fragment.Bounds.Left)}:{Math.Round(fragment.Bounds.Top)}";
                SpoilerMatch candidate = new(
                    key,
                    fragment.Text,
                    norm,
                    eval.MatchedRule,
                    eval.Category,
                    fragment.Bounds,
                    fragment.Source,
                    fragment.ProcessName);

                if (_dismissals.IsDismissed(candidate))
                {
                    continue;
                }

                rawMatches.Add(candidate);
            }

            IReadOnlyList<SpoilerMatch> mergedMatches = RegionMerger.Merge(rawMatches);

            // 반투명 블러 모드는 실제 스포일러가 1건 이상 감지됐을 때만 배경 캡처
            if (snapshot.MaskStyle == MaskStyle.FrostedBlur && mergedMatches.Count > 0 && capturedBitmap is null)
            {
                capturedBitmap = await Task.Run(() => _captureService.CaptureWindow(target.Hwnd, out capturedBounds), ct);
            }

            List<OverlayCardModel> cards = new(mergedMatches.Count);
            ScreenRect cropOrigin = capturedBounds.IsEmpty ? target.Bounds : capturedBounds;

            foreach (SpoilerMatch match in mergedMatches)
            {
                BitmapSource? backdrop = null;
                if (snapshot.MaskStyle == MaskStyle.FrostedBlur && capturedBitmap is not null)
                {
                    backdrop = _captureService.CropRegionAsFrozenBitmapSource(capturedBitmap, cropOrigin, match.Bounds);
                }

                cards.Add(new OverlayCardModel(match, snapshot.MaskStyle, backdrop));
            }

            _lastScannedHwnd = target.Hwnd;
            _lastScannedBounds = target.Bounds;
            if (currentThumbHash != 0)
            {
                _lastThumbHash = currentThumbHash;
            }

            ScanStatusInfo status = new(
                snapshot.ProtectionEnabled,
                target.IsSelfTestWindow ? "자체 차단 테스트 창" : target.ProcessName,
                target.Title,
                cards.Count,
                _dismissals.Count,
                engineLabel,
                _ocrScanner.AvailableLanguagesSummary);

            string signature = BuildStateSignature(cards, status);
            if (!forceScan && string.Equals(signature, _lastPublishedSignature, StringComparison.Ordinal))
            {
                return;
            }

            _lastPublishedSignature = signature;
            MatchesUpdated?.Invoke(cards, status);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            capturedBitmap?.Dispose();
            _scanLock.Release();
        }
    }

    private bool IsWindowTargeted(WindowInfo target)
        => target.IsSelfTestWindow || _settings.IsProcessTargeted(target.ProcessName);

    private void PublishClearedStatus(WindowInfo? target)
    {
        string procName = target is null
            ? "대기 중"
            : (target.IsSelfTestWindow ? "자체 차단 테스트 창" : target.ProcessName);

        ScanStatusInfo status = new(
            _settings.ProtectionEnabled,
            procName,
            target?.Title ?? string.Empty,
            0,
            _dismissals.Count,
            _settings.ProtectionEnabled ? "대기" : "일시 정지",
            _ocrScanner.AvailableLanguagesSummary);

        string signature = BuildStateSignature([], status);
        if (string.Equals(signature, _lastPublishedSignature, StringComparison.Ordinal))
        {
            return;
        }

        _lastPublishedSignature = signature;
        MatchesUpdated?.Invoke([], status);
    }

    private static string BuildStateSignature(IReadOnlyList<OverlayCardModel> cards, ScanStatusInfo status)
    {
        StringBuilder sb = new();
        sb.Append(status.ProtectionEnabled).Append('|')
          .Append(status.TargetProcessName).Append('|')
          .Append(status.TargetTitle).Append('|')
          .Append(status.ActiveSpoilerCount).Append('|')
          .Append(status.DismissedCount).Append('|')
          .Append(status.EngineUsed);

        foreach (OverlayCardModel c in cards)
        {
            sb.Append(';').Append(c.MaskStyle).Append(':')
              .Append(c.Match.MatchKey).Append(':')
              .Append(Math.Round(c.Match.Bounds.Left)).Append(',')
              .Append(Math.Round(c.Match.Bounds.Top)).Append(',')
              .Append(Math.Round(c.Match.Bounds.Width)).Append(',')
              .Append(Math.Round(c.Match.Bounds.Height));
        }

        return sb.ToString();
    }

    private void CancelInFlightScan()
    {
        try
        {
            _scanCts?.Cancel();
            _scanCts?.Dispose();
        }
        catch
        {
        }
        finally
        {
            _scanCts = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _debounceTimer.Stop();
        _dirtyCheckTimer.Stop();
        _tracker.TargetWindowChanged -= OnTargetWindowChanged;
        _tracker.TargetWindowMovedOrResized -= OnTargetWindowChangedOrMoved;
        _tracker.TargetContentPossiblyChanged -= OnTargetContentPossiblyChanged;
        CancelInFlightScan();
        _scanLock.Dispose();
    }
}
