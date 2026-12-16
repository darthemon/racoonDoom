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
/// 창 이동/포커스/스크롤 변화 + 디바운스 + 빠른 프레임 해시로 CPU 사용량을 최소화합니다.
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
    private ulong _lastFrameHash;
    private ScreenRect _lastScannedBounds;
    private IntPtr _lastScannedHwnd;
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
            Interval = TimeSpan.FromMilliseconds(_settings.DebounceMilliseconds)
        };
        _debounceTimer.Tick += async (_, _) =>
        {
            _debounceTimer.Stop();
            await ExecuteScanAsync(forceScan: true);
        };

        _dirtyCheckTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(900)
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
        _dirtyCheckTimer.Start();
        ScheduleDebouncedScan(immediate: true);
    }

    public void UpdateSettings(AppSettings updatedSettings)
    {
        _settings = updatedSettings.Clone();
        _debounceTimer.Interval = TimeSpan.FromMilliseconds(_settings.DebounceMilliseconds);

        if (!_settings.ProtectionEnabled)
        {
            CancelInFlightScan();
            _debounceTimer.Stop();
            PublishClearedStatus(_tracker.CurrentTarget);
            return;
        }

        _lastFrameHash = 0;
        ScheduleDebouncedScan(immediate: true);
    }

    public void DismissMatch(SpoilerMatch match)
    {
        _dismissals.Dismiss(match);
        _lastFrameHash = 0;
        ScheduleDebouncedScan(immediate: true);
    }

    public void RehideAllDismissed()
    {
        _dismissals.ClearAll();
        _lastFrameHash = 0;
        ScheduleDebouncedScan(immediate: true);
    }

    public void TriggerImmediateScan()
    {
        _lastFrameHash = 0;
        ScheduleDebouncedScan(immediate: true);
    }

    private void OnTargetWindowChanged(WindowInfo? target)
    {
        CancelInFlightScan();
        _lastFrameHash = 0;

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

        ScheduleDebouncedScan(immediate: false);
    }

    private void OnTargetContentPossiblyChanged(WindowInfo target)
    {
        if (!_settings.ProtectionEnabled || !IsWindowTargeted(target))
        {
            return;
        }

        ScheduleDebouncedScan(immediate: false);
    }

    private void ScheduleDebouncedScan(bool immediate)
    {
        if (_disposed)
        {
            return;
        }

        _debounceTimer.Stop();
        if (immediate)
        {
            _debounceTimer.Interval = TimeSpan.FromMilliseconds(40);
        }
        else
        {
            _debounceTimer.Interval = TimeSpan.FromMilliseconds(_settings.DebounceMilliseconds);
        }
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
            bool needCaptureForDirtyCheck = !forceScan || snapshot.MaskStyle == MaskStyle.FrostedBlur || (snapshot.EnableOcrFallback && isOcrPrimary);

            ScreenRect capturedBounds = target.Bounds;
            ulong currentHash = 0;

            if (needCaptureForDirtyCheck)
            {
                capturedBitmap = await Task.Run(() => _captureService.CaptureWindow(target.Hwnd, out capturedBounds), ct);
                if (capturedBitmap is not null)
                {
                    currentHash = _captureService.ComputeFastFrameHash(capturedBitmap);
                    if (!forceScan
                        && target.Hwnd == _lastScannedHwnd
                        && capturedBounds.Equals(_lastScannedBounds)
                        && currentHash == _lastFrameHash
                        && currentHash != 0)
                    {
                        return;
                    }
                }
            }

            IReadOnlyList<TextFragment> uiaFragments = await _uiaScanner.ScanAsync(
                target.Hwnd,
                target.Bounds,
                target.ProcessName,
                ct);

            List<TextFragment> allFragments = [.. uiaFragments];
            string engineLabel = "UIA";

            bool shouldRunOcr = snapshot.EnableOcrFallback
                                && _ocrScanner.IsAvailable
                                && !target.IsSelfTestWindow
                                && (isOcrPrimary || uiaFragments.Count < 4);

            // 테스트 창이라도 OCR 보완이 켜져 있고 UIA가 비어 있으면 OCR 수행
            if (target.IsSelfTestWindow && snapshot.EnableOcrFallback && _ocrScanner.IsAvailable && uiaFragments.Count == 0)
            {
                shouldRunOcr = true;
            }

            if (shouldRunOcr)
            {
                capturedBitmap ??= await Task.Run(() => _captureService.CaptureWindow(target.Hwnd, out capturedBounds), ct);
                if (capturedBitmap is not null)
                {
                    if (currentHash == 0)
                    {
                        currentHash = _captureService.ComputeFastFrameHash(capturedBitmap);
                    }

                    IReadOnlyList<TextFragment> ocrFragments = await _ocrScanner.ScanAsync(
                        capturedBitmap,
                        capturedBounds.IsEmpty ? target.Bounds : capturedBounds,
                        target.ProcessName,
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
            if (currentHash != 0)
            {
                _lastFrameHash = currentHash;
            }

            ScanStatusInfo status = new(
                snapshot.ProtectionEnabled,
                target.IsSelfTestWindow ? "자체 차단 테스트 창" : target.ProcessName,
                target.Title,
                cards.Count,
                _dismissals.Count,
                engineLabel,
                _ocrScanner.AvailableLanguagesSummary);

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

        MatchesUpdated?.Invoke([], status);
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
