using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RacoonDoom.App.Native;
using RacoonDoom.Core.Models;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Drawing2D;
using Forms = System.Windows.Forms;

namespace RacoonDoom.App.Services;

/// <summary>
/// 시스템 트레이 아이콘 및 컨텍스트 메뉴 관리 서비스.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ToolStripMenuItem _protectionMenuItem;
    private readonly Forms.ToolStripMenuItem _solidBoxMenuItem;
    private readonly Forms.ToolStripMenuItem _frostedBlurMenuItem;
    private readonly Drawing.Icon _trayIcon;
    private bool _disposed;

    public TrayIconService()
    {
        _trayIcon = CreateRacoonDoomTrayIcon();

        Forms.ContextMenuStrip menu = new();
        Forms.ToolStripMenuItem toggleSidebarItem = new("너굴둠 창 열기/최소화 (Ctrl+Shift+D)");
        toggleSidebarItem.Click += (_, _) => ToggleSidebarRequested?.Invoke();

        _protectionMenuItem = new Forms.ToolStripMenuItem("전체 보호 활성화") { Checked = true };
        _protectionMenuItem.Click += (_, _) => ToggleProtectionRequested?.Invoke();

        Forms.ToolStripMenuItem maskSubMenu = new("가림 방식");
        _solidBoxMenuItem = new Forms.ToolStripMenuItem("불투명 박스 가림") { Checked = true };
        _solidBoxMenuItem.Click += (_, _) => MaskStyleSelected?.Invoke(MaskStyle.SolidBox);
        _frostedBlurMenuItem = new Forms.ToolStripMenuItem("반투명 블러 가림");
        _frostedBlurMenuItem.Click += (_, _) => MaskStyleSelected?.Invoke(MaskStyle.FrostedBlur);
        maskSubMenu.DropDownItems.Add(_solidBoxMenuItem);
        maskSubMenu.DropDownItems.Add(_frostedBlurMenuItem);

        Forms.ToolStripMenuItem rehideItem = new("해제된 항목 모두 다시 가리기");
        rehideItem.Click += (_, _) => RehideAllRequested?.Invoke();

        Forms.ToolStripMenuItem exitItem = new("종료");
        exitItem.Click += (_, _) => ExitRequested?.Invoke();

        menu.Items.Add(toggleSidebarItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(_protectionMenuItem);
        menu.Items.Add(maskSubMenu);
        menu.Items.Add(rehideItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(exitItem);

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _trayIcon,
            Text = "RacoonDoom (너굴둠) - 둠스데이 스포일러 차단기",
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                ToggleSidebarRequested?.Invoke();
            }
        };
    }

    public event Action? ToggleSidebarRequested;
    public event Action? ToggleProtectionRequested;
    public event Action<MaskStyle>? MaskStyleSelected;
    public event Action? RehideAllRequested;
    public event Action? ExitRequested;

    public void UpdateState(AppSettings settings, int activeSpoilers)
    {
        _protectionMenuItem.Checked = settings.ProtectionEnabled;
        _solidBoxMenuItem.Checked = settings.MaskStyle == MaskStyle.SolidBox;
        _frostedBlurMenuItem.Checked = settings.MaskStyle == MaskStyle.FrostedBlur;

        string status = settings.ProtectionEnabled ? $"보호 중 ({activeSpoilers}건 차단)" : "일시 정지";
        string text = $"RacoonDoom (너굴둠) - {status}";
        _notifyIcon.Text = text.Length > 63 ? text[..63] : text;
    }

    private const string EmbeddedIconResourceName = "RacoonDoom.App.Assets.racoondoom.ico";

    public static ImageSource CreateWindowIconSource()
    {
        try
        {
            using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(EmbeddedIconResourceName);
            if (stream is not null)
            {
                using MemoryStream ms = new();
                stream.CopyTo(ms);
                ms.Position = 0;
                BitmapDecoder decoder = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                BitmapFrame? bestFrame = decoder.Frames
                    .OrderByDescending(f => f.PixelWidth)
                    .FirstOrDefault();
                if (bestFrame is not null)
                {
                    bestFrame.Freeze();
                    return bestFrame;
                }
            }
        }
        catch
        {
        }

        using Drawing.Bitmap bmp = CreateRacoonDoomIconBitmap();
        IntPtr hIcon = bmp.GetHicon();
        try
        {
            BitmapSource source = Imaging.CreateBitmapSourceFromHIcon(
                hIcon,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            NativeMethods.DestroyIcon(hIcon);
        }
    }

    private static Drawing.Icon CreateRacoonDoomTrayIcon()
    {
        try
        {
            using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(EmbeddedIconResourceName);
            if (stream is not null)
            {
                return new Drawing.Icon(stream, new Drawing.Size(32, 32));
            }
        }
        catch
        {
        }

        using Drawing.Bitmap bmp = CreateRacoonDoomIconBitmap();
        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using Drawing.Icon temp = Drawing.Icon.FromHandle(hIcon);
            return (Drawing.Icon)temp.Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(hIcon);
        }
    }

    private static Drawing.Bitmap CreateRacoonDoomIconBitmap()
    {
        Drawing.Bitmap bmp = new(32, 32);
        using Drawing.Graphics g = Drawing.Graphics.FromImage(bmp);
        g.SmoothingMode = Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Drawing.Color.Transparent);

        using Drawing.SolidBrush cloakBrush = new(Drawing.Color.FromArgb(20, 108, 67));
        using Drawing.SolidBrush innerBrush = new(Drawing.Color.FromArgb(6, 36, 20));
        using Drawing.SolidBrush steelBrush = new(Drawing.Color.FromArgb(176, 190, 205));
        using Drawing.SolidBrush maskBandBrush = new(Drawing.Color.FromArgb(15, 23, 42));
        using Drawing.SolidBrush eyeBrush = new(Drawing.Color.FromArgb(74, 222, 128));
        using Drawing.Pen borderPen = new(Drawing.Color.FromArgb(4, 29, 17), 1.5f);

        // 너구리 귀
        g.FillEllipse(cloakBrush, 5, 3, 8, 9);
        g.FillEllipse(cloakBrush, 19, 3, 8, 9);

        // 닥터 둠 후드
        g.FillEllipse(cloakBrush, 3, 5, 26, 25);
        g.DrawEllipse(borderPen, 3, 5, 26, 25);
        g.FillEllipse(innerBrush, 6, 9, 20, 19);

        // 강철 마스크
        g.FillEllipse(steelBrush, 8, 10, 16, 17);
        g.FillRectangle(maskBandBrush, 9, 14, 14, 4);
        g.FillEllipse(eyeBrush, 11, 15, 3, 2);
        g.FillEllipse(eyeBrush, 18, 15, 3, 2);

        // 코 & 입 그릴
        g.FillEllipse(maskBandBrush, 14, 19, 4, 2);
        using Drawing.Pen grillPen = new(Drawing.Color.FromArgb(51, 65, 85), 1f);
        g.DrawLine(grillPen, 12, 22, 12, 25);
        g.DrawLine(grillPen, 16, 22, 16, 25);
        g.DrawLine(grillPen, 20, 22, 20, 25);

        return bmp;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _trayIcon.Dispose();
    }
}
