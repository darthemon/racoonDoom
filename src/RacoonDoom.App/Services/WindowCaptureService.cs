using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using RacoonDoom.App.Native;
using RacoonDoom.Core.Models;
using Drawing = System.Drawing;
using DrawingImaging = System.Drawing.Imaging;

namespace RacoonDoom.App.Services;

public readonly record struct ThumbnailProbe(ulong Hash, double DiffRatio, double AverageLuminance);

/// <summary>
/// Windows 공식 API(DwmGetWindowAttribute, PrintWindow, CopyFromScreen, StretchBlt) 기반 활성 창 캡처 서비스.
/// </summary>
public sealed class WindowCaptureService : IDisposable
{
    private const int ThumbWidth = 64;
    private const int ThumbHeight = 48;
    private const int ThumbSampleCount = ThumbWidth * ThumbHeight;
    private readonly Drawing.Bitmap _thumbBitmap = new(ThumbWidth, ThumbHeight, DrawingImaging.PixelFormat.Format32bppPArgb);
    private readonly byte[] _prevLumaSamples = new byte[ThumbSampleCount];
    private readonly byte[] _currLumaSamples = new byte[ThumbSampleCount];
    private readonly object _thumbLock = new();
    private IntPtr _prevSampleHwnd;
    private bool _hasPrevSamples;
    private bool _disposed;
    public ScreenRect GetWindowBounds(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd))
        {
            return default;
        }

        if (NativeMethods.DwmGetWindowAttribute(
                hwnd,
                NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS,
                out NativeMethods.RECT dwmRect,
                Marshal.SizeOf<NativeMethods.RECT>()) == 0)
        {
            ScreenRect rect = ScreenRect.FromBounds(dwmRect.Left, dwmRect.Top, dwmRect.Right, dwmRect.Bottom);
            if (!rect.IsEmpty)
            {
                return rect;
            }
        }

        if (NativeMethods.GetWindowRect(hwnd, out NativeMethods.RECT winRect))
        {
            return ScreenRect.FromBounds(winRect.Left, winRect.Top, winRect.Right, winRect.Bottom);
        }

        return default;
    }

    public Drawing.Bitmap? CaptureWindow(IntPtr hwnd, out ScreenRect bounds)
    {
        bounds = GetWindowBounds(hwnd);
        if (bounds.IsEmpty || bounds.Width < 32 || bounds.Height < 32)
        {
            return null;
        }

        int width = Math.Clamp((int)Math.Round(bounds.Width), 32, 7680);
        int height = Math.Clamp((int)Math.Round(bounds.Height), 32, 4320);

        Drawing.Bitmap? bitmap = new(width, height, DrawingImaging.PixelFormat.Format32bppPArgb);
        try
        {
            bool capturedByPrintWindow = false;
            using (Drawing.Graphics g = Drawing.Graphics.FromImage(bitmap))
            {
                IntPtr hdc = g.GetHdc();
                try
                {
                    capturedByPrintWindow = NativeMethods.PrintWindow(hwnd, hdc, NativeMethods.PW_RENDERFULLCONTENT);
                }
                finally
                {
                    g.ReleaseHdc(hdc);
                }
            }

            if (!capturedByPrintWindow || IsBitmapMostlyBlank(bitmap))
            {
                using Drawing.Graphics g = Drawing.Graphics.FromImage(bitmap);
                g.CopyFromScreen(
                    (int)Math.Round(bounds.Left),
                    (int)Math.Round(bounds.Top),
                    0,
                    0,
                    new Drawing.Size(width, height),
                    Drawing.CopyPixelOperation.SourceCopy);
            }

            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            return null;
        }
    }

    /// <summary>
    /// 32x24 샘플 그리드 해시로 화면 변화 여부를 1ms 미만으로 빠르게 판별합니다.
    /// </summary>
    public ulong ComputeFastFrameHash(Drawing.Bitmap bitmap)
    {
        int w = bitmap.Width;
        int h = bitmap.Height;
        if (w <= 0 || h <= 0)
        {
            return 0;
        }

        Drawing.Rectangle rect = new(0, 0, w, h);
        DrawingImaging.BitmapData data = bitmap.LockBits(
            rect,
            DrawingImaging.ImageLockMode.ReadOnly,
            DrawingImaging.PixelFormat.Format32bppPArgb);

        try
        {
            ulong hash = 14695981039346656037UL;
            const ulong prime = 1099511628211UL;

            const int cols = 32;
            const int rows = 24;
            int stepX = Math.Max(1, w / cols);
            int stepY = Math.Max(1, h / rows);
            int stride = data.Stride;
            nint scan0 = data.Scan0;

            for (int y = stepY / 2; y < h; y += stepY)
            {
                nint rowPtr = scan0 + (y * stride);
                for (int x = stepX / 2; x < w; x += stepX)
                {
                    int pixel = Marshal.ReadInt32(rowPtr, x * 4);
                    // 상위 비트 위주로 양자화하여 미세한 안티앨리어싱 노이즈 무시
                    uint quantized = (uint)(pixel & 0x00F0F0F0);
                    hash ^= quantized;
                    hash *= prime;
                }
            }

            return hash;
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    /// <summary>
    /// 반투명 블러 가림 카드의 배경으로 사용할 영역 이미지를 잘라 동결된 BitmapSource로 반환합니다.
    /// </summary>
    public BitmapSource? CropRegionAsFrozenBitmapSource(
        Drawing.Bitmap fullCapture,
        ScreenRect windowBounds,
        ScreenRect targetScreenRect)
    {
        if (windowBounds.IsEmpty || targetScreenRect.IsEmpty)
        {
            return null;
        }

        int relLeft = Math.Clamp((int)Math.Floor(targetScreenRect.Left - windowBounds.Left), 0, fullCapture.Width - 1);
        int relTop = Math.Clamp((int)Math.Floor(targetScreenRect.Top - windowBounds.Top), 0, fullCapture.Height - 1);
        int relRight = Math.Clamp((int)Math.Ceiling(targetScreenRect.Right - windowBounds.Left), relLeft + 1, fullCapture.Width);
        int relBottom = Math.Clamp((int)Math.Ceiling(targetScreenRect.Bottom - windowBounds.Top), relTop + 1, fullCapture.Height);

        int cropW = relRight - relLeft;
        int cropH = relBottom - relTop;
        if (cropW <= 1 || cropH <= 1)
        {
            return null;
        }

        Drawing.Rectangle srcRect = new(relLeft, relTop, cropW, cropH);
        using Drawing.Bitmap cropped = fullCapture.Clone(srcRect, DrawingImaging.PixelFormat.Format32bppPArgb);
        IntPtr hBitmap = cropped.GetHbitmap();
        try
        {
            BitmapSource source = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap,
                IntPtr.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            NativeMethods.DeleteObject(hBitmap);
        }
    }

    /// <summary>
    /// 힙 할당 및 PrintWindow GPU 정지 없이 64x48 화면 썸네일 해시·변화 비율·평균 휘도를 0.5ms 미만으로 계산합니다.
    /// </summary>
    public ThumbnailProbe ComputeScreenThumbnailProbe(IntPtr hwnd, ScreenRect bounds)
    {
        if (_disposed || bounds.IsEmpty || bounds.Width < 32 || bounds.Height < 32)
        {
            return default;
        }

        lock (_thumbLock)
        {
            if (_disposed)
            {
                return default;
            }

            IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
            if (screenDc == IntPtr.Zero)
            {
                return default;
            }

            try
            {
                using (Drawing.Graphics g = Drawing.Graphics.FromImage(_thumbBitmap))
                {
                    IntPtr destHdc = g.GetHdc();
                    try
                    {
                        NativeMethods.SetStretchBltMode(destHdc, NativeMethods.HALFTONE);
                        bool ok = NativeMethods.StretchBlt(
                            destHdc,
                            0,
                            0,
                            ThumbWidth,
                            ThumbHeight,
                            screenDc,
                            (int)Math.Round(bounds.Left),
                            (int)Math.Round(bounds.Top),
                            Math.Max(1, (int)Math.Round(bounds.Width)),
                            Math.Max(1, (int)Math.Round(bounds.Height)),
                            NativeMethods.SRCCOPY);

                        if (!ok)
                        {
                            return default;
                        }
                    }
                    finally
                    {
                        g.ReleaseHdc(destHdc);
                    }
                }

                return AnalyzeThumbnailBitmap(hwnd);
            }
            catch
            {
                return default;
            }
            finally
            {
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }
    }

    public ulong ComputeScreenThumbnailHash(ScreenRect bounds)
        => ComputeScreenThumbnailProbe(IntPtr.Zero, bounds).Hash;

    private ThumbnailProbe AnalyzeThumbnailBitmap(IntPtr hwnd)
    {
        DrawingImaging.BitmapData data = _thumbBitmap.LockBits(
            new Drawing.Rectangle(0, 0, ThumbWidth, ThumbHeight),
            DrawingImaging.ImageLockMode.ReadOnly,
            DrawingImaging.PixelFormat.Format32bppPArgb);

        try
        {
            ulong hash = 14695981039346656037UL;
            const ulong prime = 1099511628211UL;
            long lumaSum = 0;
            int changedCells = 0;
            bool sameHwnd = _hasPrevSamples && hwnd != IntPtr.Zero && _prevSampleHwnd == hwnd;

            int idx = 0;
            for (int y = 0; y < ThumbHeight; y++)
            {
                nint rowPtr = data.Scan0 + (y * data.Stride);
                for (int x = 0; x < ThumbWidth; x++)
                {
                    int pixel = Marshal.ReadInt32(rowPtr, x * 4);
                    uint quantized = (uint)(pixel & 0x00F0F0F0);
                    hash ^= quantized;
                    hash *= prime;

                    int r = (pixel >> 16) & 0xFF;
                    int g = (pixel >> 8) & 0xFF;
                    int b = pixel & 0xFF;
                    byte luma = (byte)(((r * 77) + (g * 150) + (b * 29)) >> 8);
                    _currLumaSamples[idx] = luma;
                    lumaSum += luma;

                    if (sameHwnd && Math.Abs(luma - _prevLumaSamples[idx]) >= 14)
                    {
                        changedCells++;
                    }

                    idx++;
                }
            }

            Buffer.BlockCopy(_currLumaSamples, 0, _prevLumaSamples, 0, ThumbSampleCount);
            _prevSampleHwnd = hwnd;
            _hasPrevSamples = true;

            double diffRatio = sameHwnd ? (double)changedCells / ThumbSampleCount : 1.0;
            double avgLuminance = (double)lumaSum / ThumbSampleCount;
            return new ThumbnailProbe(hash, diffRatio, avgLuminance);
        }
        finally
        {
            _thumbBitmap.UnlockBits(data);
        }
    }

    public void Dispose()
    {
        lock (_thumbLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _thumbBitmap.Dispose();
        }
    }

    private static bool IsBitmapMostlyBlank(Drawing.Bitmap bitmap)
    {
        int w = bitmap.Width;
        int h = bitmap.Height;
        if (w < 8 || h < 8)
        {
            return true;
        }

        DrawingImaging.BitmapData data = bitmap.LockBits(
            new Drawing.Rectangle(0, 0, w, h),
            DrawingImaging.ImageLockMode.ReadOnly,
            DrawingImaging.PixelFormat.Format32bppPArgb);
        try
        {
            int nonZeroSamples = 0;
            int firstPixel = Marshal.ReadInt32(data.Scan0);
            int differentPixels = 0;

            for (int sy = 1; sy <= 5; sy++)
            {
                int y = (h * sy) / 6;
                nint rowPtr = data.Scan0 + (y * data.Stride);
                for (int sx = 1; sx <= 5; sx++)
                {
                    int x = (w * sx) / 6;
                    int px = Marshal.ReadInt32(rowPtr, x * 4);
                    if ((px & 0x00FFFFFF) != 0)
                    {
                        nonZeroSamples++;
                    }
                    if (px != firstPixel)
                    {
                        differentPixels++;
                    }
                }
            }

            return nonZeroSamples < 2 || differentPixels < 2;
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }
}
