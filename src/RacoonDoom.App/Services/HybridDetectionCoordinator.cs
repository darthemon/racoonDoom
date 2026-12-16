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
/// 포커스 자가 동기화, UIA/OCR 해시 분리 및 쿨다운 재시도로 오버레이 꺼짐과 텍스트 누락을 방지합니다.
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
    private ulong _lastOcrThumbHash;
    private ScreenRect _lastScannedBounds;
    private IntPtr _lastScannedHwnd;
    private IntPtr _lastOcrHwnd;
    private ScreenRect _lastOcrBounds;
    private string _lastUiaSignature = string.Empty;
    private DateTimeOffset _lastOcrRunUtc = DateTimeOffset.MinValue;
    private bool _pendingOcrRetry;
    private IReadOnlyList<TextFragment> _cachedOcrFragments = [];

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

        ResetDirtyTracking();
        ScheduleDebouncedScan(immediate: true);
    }

    public void DismissMatch(SpoilerMatch match)
    {
        _dismissals.Dismiss(match);
        ResetDirtyTracking();
        _lastPublishedSignature = string.Empty;
        ScheduleDebouncedScan(immediate: true);
    }

    public void RehideAllDismissed()
    {
        _dismissals.ClearAll();
        ResetDirtyTracking();
        _lastPublishedSignature = string.Empty;
        ScheduleDebouncedScan(immediate: true);
    }

    public void TriggerImmediateScan()
    {
        ResetDirtyTracking();
        _lastPublishedSignature = string.Empty;
        ScheduleDebouncedScan(immediate: true);
    }

    private void OnTargetWindowChanged(WindowInfo? target)
    {
        CancelInFlightScan();
        ResetDirtyTracking();
        _cachedOcrFragments = [];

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
        _lastOcrThumbHash = 0;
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

    private void ScheduleDebouncedScan(bool immediate, int? customDelayMs = null)
    {
        if (_disposed)
        {
            return;
        }

        int delay = customDelayMs ?? (immediate ? 40 : _settings.GetEffectiveDebounceMs());
        _debounceTimer.Stop();
        _debounceTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(30, delay));
        _debounceTimer.Start();
    }

    private async Task ExecuteScanAsync(bool forceScan)
    {
        if (_disposed)
        {
            return;
        }

        WindowInfo? target = _tracker.EnsureSyncedWithForeground();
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

            // 1. 0할당 64x48 화면 썸네일 프로브 (변화 비율 + 다크모드 휘도 측정)
            ThumbnailProbe probe = _captureService.ComputeScreenThumbnailProbe(target.Hwnd, target.Bounds);
            if (!forceScan
                && !_pendingOcrRetry
                && probe.Hash != 0
                && target.Hwnd == _lastScannedHwnd
                && target.Bounds.Equals(_lastScannedBounds)
                && probe.Hash == _lastThumbHash)
            {
                return;
            }

            // 2. UIA 1차 스캔
            IReadOnlyList<TextFragment> uiaFragments = await _uiaScanner.ScanAsync(
                target.Hwnd,
                target.Bounds,
                target.ProcessName,
                ct);

            string uiaSignature = BuildUiaSignature(uiaFragments);
            bool uiaChanged = !string.Equals(uiaSignature, _lastUiaSignature, StringComparison.Ordinal);

            List<TextFragment> allFragments = [.. uiaFragments];
            string engineLabel = "UIA";

            // 3. OCR 보완/폴백 조건:
            //    - 카카오톡: 화면 변화 또는 강제 스캔 시 항상 OCR 수행
            //    - 브라우저·디스코드 등: UIA가 빈약하거나(<8), UIA 내용이 바뀌었거나, 화면 변화율 >= 6%(이미지·임베드·딥DOM 스크롤)일 때 보완 OCR 수행
            bool hasFreshVisualChange = probe.Hash == 0 || probe.Hash != _lastOcrThumbHash || target.Hwnd != _lastOcrHwnd || !target.Bounds.Equals(_lastOcrBounds);
            bool wantsOcr = snapshot.EnableOcrFallback
                            && _ocrScanner.IsAvailable
                            && !target.IsSelfTestWindow
                            && hasFreshVisualChange
                            && (isOcrPrimary
                                || forceScan
                                || _pendingOcrRetry
                                || uiaFragments.Count < 8
                                || uiaChanged
                                || probe.DiffRatio >= 0.06);

            if (target.IsSelfTestWindow && snapshot.EnableOcrFallback && _ocrScanner.IsAvailable && uiaFragments.Count == 0)
            {
                wantsOcr = true;
            }

            bool ocrRanNow = false;
            if (wantsOcr)
            {
                int cooldownMs = snapshot.GetEffectivePollIntervalMs();
                double elapsedMs = (DateTimeOffset.UtcNow - _lastOcrRunUtc).TotalMilliseconds;
                bool bypassCooldown = target.Hwnd != _lastOcrHwnd || (forceScan && elapsedMs >= 350);

                if (!bypassCooldown && elapsedMs < cooldownMs)
                {
                    // 쿨다운으로 밀린 변화는 버리지 않고 쿨다운 만료 시점에 반드시 OCR 재시도 예약
                    _pendingOcrRetry = true;
                    int waitMs = Math.Max(80, (int)Math.Ceiling(cooldownMs - elapsedMs) + 60);
                    ScheduleDebouncedScan(immediate: false, customDelayMs: waitMs);
                }
                else
                {
                    _lastOcrRunUtc = DateTimeOffset.UtcNow;
                    capturedBitmap = await Task.Run(() => _captureService.CaptureWindow(target.Hwnd, out capturedBounds), ct);
                    if (capturedBitmap is not null)
                    {
                        bool isDarkMode = probe.AverageLuminance > 0 && probe.AverageLuminance < 95.0;
                        IReadOnlyList<TextFragment> ocrFragments = await _ocrScanner.ScanAsync(
                            capturedBitmap,
                            capturedBounds.IsEmpty ? target.Bounds : capturedBounds,
                            target.ProcessName,
                            snapshot.GetEffectiveOcrMaxDimension(),
                            isDarkMode,
                            ct);

                        _cachedOcrFragments = ocrFragments;
                        _lastOcrHwnd = target.Hwnd;
                        _lastOcrBounds = target.Bounds;
                        _lastOcrThumbHash = probe.Hash;
                        _pendingOcrRetry = false;
                        ocrRanNow = true;

                        allFragments.AddRange(ocrFragments);
                        engineLabel = uiaFragments.Count > 0 ? "UIA + OCR" : "OCR";
                    }
                }
            }

            // 쿨다운 대기 중이거나 동일 창 유지 중이면 직전 OCR 프래그먼트를 유지하여 카드 깜빡임·누락 방지
            if (!ocrRanNow
                && snapshot.EnableOcrFallback
                && _cachedOcrFragments.Count > 0
                && target.Hwnd == _lastOcrHwnd
                && target.Bounds.Equals(_lastOcrBounds))
            {
                allFragments.AddRange(_cachedOcrFragments);
                engineLabel = uiaFragments.Count > 0 ? "UIA + OCR" : "OCR";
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
            _lastUiaSignature = uiaSignature;
            if (probe.Hash != 0)
            {
                _lastThumbHash = probe.Hash;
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

    private void ResetDirtyTracking()
    {
        _lastScannedHwnd = IntPtr.Zero;
        _lastThumbHash = 0;
        _lastOcrThumbHash = 0;
        _lastUiaSignature = string.Empty;
        _pendingOcrRetry = false;
    }

    private bool IsWindowTargeted(WindowInfo target)
        => target.IsSelfTestWindow || _settings.IsProcessTargeted(target.ProcessName);

    private void PublishClearedStatus(WindowInfo? target)
    {
        ResetDirtyTracking();
        _cachedOcrFragments = [];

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

    private static string BuildUiaSignature(IReadOnlyList<TextFragment> fragments)
    {
        if (fragments.Count == 0)
        {
            return "0";
        }

        ulong hash = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;
        foreach (TextFragment f in fragments)
        {
            foreach (char c in f.Text)
            {
                hash ^= c;
                hash *= prime;
            }

            hash ^= (uint)Math.Round(f.Bounds.Top);
            hash *= prime;
        }

        return $"{fragments.Count}:{hash:X16}";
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
