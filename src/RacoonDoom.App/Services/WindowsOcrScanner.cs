using System.Buffers;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using RacoonDoom.Core.Models;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using DrawingImaging = System.Drawing.Imaging;

namespace RacoonDoom.App.Services;

/// <summary>
/// 2차 폴백/보완 엔진: Windows 내장 로컬 OCR(Windows.Media.Ocr) 지연 초기화 + 단일 엔진 + 0할당 버퍼 풀링.
/// </summary>
public sealed class WindowsOcrScanner
{
    private readonly string? _preferredTag;
    private readonly object _engineLock = new();
    private OcrEngine? _primaryEngine;
    private bool _engineInitialized;

    public WindowsOcrScanner()
    {
        _preferredTag = DetectSupportedLanguageTag("ko")
                        ?? DetectSupportedLanguageTag("en-US")
                        ?? DetectProfileLanguageTag();

        AvailableLanguagesSummary = _preferredTag ?? "사용 가능 언어 없음";
    }

    public bool IsAvailable => _preferredTag is not null;
    public string AvailableLanguagesSummary { get; }

    public async Task<IReadOnlyList<TextFragment>> ScanAsync(
        Drawing.Bitmap sourceBitmap,
        ScreenRect windowBounds,
        string processName,
        int maxDimension,
        bool invertForDarkMode,
        CancellationToken cancellationToken)
    {
        List<TextFragment> results = [];
        if (!IsAvailable || windowBounds.IsEmpty || cancellationToken.IsCancellationRequested)
        {
            return results;
        }

        OcrEngine? engine = EnsureEngine();
        if (engine is null)
        {
            return results;
        }

        uint effectiveMaxDim = (uint)Math.Clamp(maxDimension, 512, (int)OcrEngine.MaxImageDimension);
        Drawing.Bitmap? scaledBitmap = null;
        double scaleBackX = 1.0;
        double scaleBackY = 1.0;

        try
        {
            Drawing.Bitmap targetBitmap = sourceBitmap;
            if (sourceBitmap.Width > effectiveMaxDim || sourceBitmap.Height > effectiveMaxDim)
            {
                double ratio = Math.Min((double)effectiveMaxDim / sourceBitmap.Width, (double)effectiveMaxDim / sourceBitmap.Height);
                int newW = Math.Max(32, (int)Math.Floor(sourceBitmap.Width * ratio));
                int newH = Math.Max(32, (int)Math.Floor(sourceBitmap.Height * ratio));

                scaledBitmap = new Drawing.Bitmap(newW, newH, DrawingImaging.PixelFormat.Format32bppPArgb);
                using (Drawing.Graphics g = Drawing.Graphics.FromImage(scaledBitmap))
                {
                    g.InterpolationMode = Drawing2D.InterpolationMode.Bilinear;
                    g.DrawImage(sourceBitmap, 0, 0, newW, newH);
                }

                scaleBackX = (double)sourceBitmap.Width / newW;
                scaleBackY = (double)sourceBitmap.Height / newH;
                targetBitmap = scaledBitmap;
            }

            using SoftwareBitmap softwareBitmap = ConvertToSoftwareBitmap(targetBitmap, invertForDarkMode);
            OcrResult ocrResult = await engine.RecognizeAsync(softwareBitmap).AsTask(cancellationToken);
            if (ocrResult?.Lines is null)
            {
                return results;
            }

            foreach (OcrLine line in ocrResult.Lines)
            {
                if (string.IsNullOrWhiteSpace(line.Text) || line.Words is null || line.Words.Count == 0)
                {
                    continue;
                }

                double minX = double.MaxValue;
                double minY = double.MaxValue;
                double maxX = double.MinValue;
                double maxY = double.MinValue;

                foreach (OcrWord word in line.Words)
                {
                    var r = word.BoundingRect;
                    minX = Math.Min(minX, r.X);
                    minY = Math.Min(minY, r.Y);
                    maxX = Math.Max(maxX, r.X + r.Width);
                    maxY = Math.Max(maxY, r.Y + r.Height);
                }

                if (maxX <= minX || maxY <= minY)
                {
                    continue;
                }

                ScreenRect screenRect = new ScreenRect(
                    windowBounds.Left + (minX * scaleBackX),
                    windowBounds.Top + (minY * scaleBackY),
                    (maxX - minX) * scaleBackX,
                    (maxY - minY) * scaleBackY)
                    .Inflate(6, 4)
                    .ClampTo(windowBounds);

                if (!screenRect.IsEmpty)
                {
                    results.Add(new TextFragment(line.Text.Trim(), screenRect, DetectionSource.Ocr, processName));
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            // OCR 단일 프레임 실패 시 다음 주기로 복구
        }
        finally
        {
            scaledBitmap?.Dispose();
        }

        return results;
    }

    private OcrEngine? EnsureEngine()
    {
        if (_engineInitialized)
        {
            return _primaryEngine;
        }

        lock (_engineLock)
        {
            if (_engineInitialized)
            {
                return _primaryEngine;
            }

            if (!string.IsNullOrWhiteSpace(_preferredTag))
            {
                try
                {
                    _primaryEngine = OcrEngine.TryCreateFromLanguage(new Language(_preferredTag));
                }
                catch
                {
                }
            }

            _primaryEngine ??= OcrEngine.TryCreateFromUserProfileLanguages();
            _engineInitialized = true;
            return _primaryEngine;
        }
    }

    private static string? DetectSupportedLanguageTag(string languageTag)
    {
        try
        {
            Language lang = new(languageTag);
            return OcrEngine.IsLanguageSupported(lang) ? lang.LanguageTag : null;
        }
        catch
        {
            return null;
        }
    }

    private static string? DetectProfileLanguageTag()
    {
        try
        {
            return OcrEngine.AvailableRecognizerLanguages.FirstOrDefault()?.LanguageTag;
        }
        catch
        {
            return null;
        }
    }

    private static SoftwareBitmap ConvertToSoftwareBitmap(Drawing.Bitmap bitmap, bool invertForDarkMode)
    {
        int w = bitmap.Width;
        int h = bitmap.Height;
        Drawing.Rectangle rect = new(0, 0, w, h);

        DrawingImaging.BitmapData data = bitmap.LockBits(
            rect,
            DrawingImaging.ImageLockMode.ReadOnly,
            DrawingImaging.PixelFormat.Format32bppPArgb);

        int tightByteCount = w * h * 4;
        byte[] rented = ArrayPool<byte>.Shared.Rent(tightByteCount);

        try
        {
            if (data.Stride == w * 4)
            {
                Marshal.Copy(data.Scan0, rented, 0, tightByteCount);
            }
            else
            {
                int rowBytes = w * 4;
                for (int y = 0; y < h; y++)
                {
                    Marshal.Copy(data.Scan0 + (y * data.Stride), rented, y * rowBytes, rowBytes);
                }
            }

            if (invertForDarkMode)
            {
                // 다크 모드(디스코드·카카오톡·브라우저 다크테마)에서 밝은 글씨/어두운 배경을 반전해 OCR 인식률 향상
                for (int i = 0; i < tightByteCount; i += 4)
                {
                    rented[i] = (byte)(255 - rented[i]);         // B
                    rented[i + 1] = (byte)(255 - rented[i + 1]); // G
                    rented[i + 2] = (byte)(255 - rented[i + 2]); // R
                }
            }

            IBuffer winRtBuffer = rented.AsBuffer(0, tightByteCount);
            return SoftwareBitmap.CreateCopyFromBuffer(
                winRtBuffer,
                BitmapPixelFormat.Bgra8,
                w,
                h,
                BitmapAlphaMode.Premultiplied);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
            bitmap.UnlockBits(data);
        }
    }
}
