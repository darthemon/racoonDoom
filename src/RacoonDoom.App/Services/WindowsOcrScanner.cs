using System.Runtime.InteropServices;
using RacoonDoom.Core.Models;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;
using Windows.Storage.Streams;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using DrawingImaging = System.Drawing.Imaging;

namespace RacoonDoom.App.Services;

/// <summary>
/// 2차 폴백/보완 엔진: Windows 내장 로컬 OCR(Windows.Media.Ocr)로 한국어/영어 텍스트와 단어 좌표를 추출합니다.
/// </summary>
public sealed class WindowsOcrScanner
{
    private readonly List<OcrEngine> _engines = [];

    public WindowsOcrScanner()
    {
        List<string> labels = [];

        TryAddLanguageEngine("ko", labels);
        TryAddLanguageEngine("en-US", labels);

        if (_engines.Count == 0)
        {
            OcrEngine? fallback = OcrEngine.TryCreateFromUserProfileLanguages();
            if (fallback is not null)
            {
                _engines.Add(fallback);
                labels.Add(fallback.RecognizerLanguage.LanguageTag);
            }
        }

        AvailableLanguagesSummary = labels.Count > 0 ? string.Join(", ", labels) : "사용 가능 언어 없음";
    }

    public bool IsAvailable => _engines.Count > 0;
    public string AvailableLanguagesSummary { get; }

    public async Task<IReadOnlyList<TextFragment>> ScanAsync(
        Drawing.Bitmap sourceBitmap,
        ScreenRect windowBounds,
        string processName,
        CancellationToken cancellationToken)
    {
        List<TextFragment> results = [];
        if (!IsAvailable || windowBounds.IsEmpty || cancellationToken.IsCancellationRequested)
        {
            return results;
        }

        uint maxDim = OcrEngine.MaxImageDimension;
        Drawing.Bitmap? scaledBitmap = null;
        double scaleBackX = 1.0;
        double scaleBackY = 1.0;

        try
        {
            Drawing.Bitmap targetBitmap = sourceBitmap;
            if (sourceBitmap.Width > maxDim || sourceBitmap.Height > maxDim)
            {
                double ratio = Math.Min((double)maxDim / sourceBitmap.Width, (double)maxDim / sourceBitmap.Height);
                int newW = Math.Max(32, (int)Math.Floor(sourceBitmap.Width * ratio));
                int newH = Math.Max(32, (int)Math.Floor(sourceBitmap.Height * ratio));

                scaledBitmap = new Drawing.Bitmap(newW, newH, DrawingImaging.PixelFormat.Format32bppPArgb);
                using (Drawing.Graphics g = Drawing.Graphics.FromImage(scaledBitmap))
                {
                    g.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBilinear;
                    g.DrawImage(sourceBitmap, 0, 0, newW, newH);
                }

                scaleBackX = (double)sourceBitmap.Width / newW;
                scaleBackY = (double)sourceBitmap.Height / newH;
                targetBitmap = scaledBitmap;
            }

            using SoftwareBitmap softwareBitmap = ConvertToSoftwareBitmap(targetBitmap);

            foreach (OcrEngine engine in _engines)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                OcrResult ocrResult = await engine.RecognizeAsync(softwareBitmap).AsTask(cancellationToken);
                if (ocrResult?.Lines is null)
                {
                    continue;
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

    private void TryAddLanguageEngine(string languageTag, List<string> labels)
    {
        try
        {
            Language lang = new(languageTag);
            if (!OcrEngine.IsLanguageSupported(lang))
            {
                return;
            }

            OcrEngine? engine = OcrEngine.TryCreateFromLanguage(lang);
            if (engine is not null && !_engines.Any(e => e.RecognizerLanguage.LanguageTag.Equals(engine.RecognizerLanguage.LanguageTag, StringComparison.OrdinalIgnoreCase)))
            {
                _engines.Add(engine);
                labels.Add(engine.RecognizerLanguage.LanguageTag);
            }
        }
        catch
        {
        }
    }

    private static SoftwareBitmap ConvertToSoftwareBitmap(Drawing.Bitmap bitmap)
    {
        int w = bitmap.Width;
        int h = bitmap.Height;
        Drawing.Rectangle rect = new(0, 0, w, h);

        DrawingImaging.BitmapData data = bitmap.LockBits(
            rect,
            DrawingImaging.ImageLockMode.ReadOnly,
            DrawingImaging.PixelFormat.Format32bppPArgb);

        try
        {
            int byteCount = Math.Abs(data.Stride) * h;
            byte[] buffer = new byte[byteCount];

            if (data.Stride == w * 4)
            {
                Marshal.Copy(data.Scan0, buffer, 0, byteCount);
            }
            else
            {
                byte[] tightBuffer = new byte[w * h * 4];
                int rowBytes = w * 4;
                for (int y = 0; y < h; y++)
                {
                    Marshal.Copy(data.Scan0 + (y * data.Stride), tightBuffer, y * rowBytes, rowBytes);
                }

                IBuffer tightIBuf = CryptographicBuffer.CreateFromByteArray(tightBuffer);
                return SoftwareBitmap.CreateCopyFromBuffer(
                    tightIBuf,
                    BitmapPixelFormat.Bgra8,
                    w,
                    h,
                    BitmapAlphaMode.Premultiplied);
            }

            IBuffer winRtBuffer = CryptographicBuffer.CreateFromByteArray(buffer);
            return SoftwareBitmap.CreateCopyFromBuffer(
                winRtBuffer,
                BitmapPixelFormat.Bgra8,
                w,
                h,
                BitmapAlphaMode.Premultiplied);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }
}
