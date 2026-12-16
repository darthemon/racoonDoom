using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using RacoonDoom.App.Native;
using RacoonDoom.App.Services;
using RacoonDoom.App.Windows;
using RacoonDoom.Core.Models;
using RacoonDoom.Core.Services;

namespace RacoonDoom.App;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private SettingsStore? _settingsStore;
    private WindowCaptureService? _captureService;
    private UiaTextScanner? _uiaScanner;
    private WindowsOcrScanner? _ocrScanner;
    private ActiveWindowTracker? _windowTracker;
    private HybridDetectionCoordinator? _coordinator;
    private OverlayWindow? _overlayWindow;
    private SidebarWindow? _sidebarWindow;
    private TrayIconService? _trayService;
    private GlobalHotkeyService? _hotkeyService;
    private PreviewTestWindow? _previewWindow;
    private bool _isShuttingDown;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;

        _singleInstanceMutex = new Mutex(true, "RacoonDoom_SingleInstance_Mutex", out bool createdNew);
        if (!createdNew)
        {
            System.Windows.MessageBox.Show(
                "RacoonDoom (너굴둠)이 이미 실행 중입니다.\n시스템 트레이 또는 Ctrl+Shift+D로 사이드바를 열어주세요.",
                "RacoonDoom",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        _settingsStore = new SettingsStore();
        AppSettings settings = _settingsStore.Load();
        settings.AutoStartWithWindows = StartupRegistrationService.IsEnabled();

        _captureService = new WindowCaptureService();
        _uiaScanner = new UiaTextScanner();
        _ocrScanner = new WindowsOcrScanner();
        _windowTracker = new ActiveWindowTracker(_captureService);
        _coordinator = new HybridDetectionCoordinator(
            _windowTracker,
            _captureService,
            _uiaScanner,
            _ocrScanner,
            settings);

        _overlayWindow = new OverlayWindow();
        _overlayWindow.DismissMatchRequested += match => _coordinator.DismissMatch(match);
        _overlayWindow.InitializeHidden();

        _sidebarWindow = new SidebarWindow(
            settings,
            _ocrScanner.AvailableLanguagesSummary,
            onSettingsChanged: updated =>
            {
                StartupRegistrationService.SetEnabled(updated.AutoStartWithWindows);
                _settingsStore.Save(updated);
                _coordinator.UpdateSettings(updated);
                _trayService?.UpdateState(updated, 0);
            },
            onRehideAllRequested: () => _coordinator.RehideAllDismissed(),
            onOpenPreviewTestRequested: OpenOrFocusPreviewTestWindow,
            onExitRequested: ShutdownApplication);

        _trayService = new TrayIconService();
        _trayService.ToggleSidebarRequested += ToggleSidebar;
        _trayService.ToggleProtectionRequested += () =>
        {
            AppSettings next = _coordinator.Settings.Clone();
            next.ProtectionEnabled = !next.ProtectionEnabled;
            _settingsStore.Save(next);
            _coordinator.UpdateSettings(next);
            _sidebarWindow.SyncSettingsFromExternal(next);
            _trayService.UpdateState(next, 0);
        };
        _trayService.MaskStyleSelected += style =>
        {
            AppSettings next = _coordinator.Settings.Clone();
            next.MaskStyle = style;
            _settingsStore.Save(next);
            _coordinator.UpdateSettings(next);
            _sidebarWindow.SyncSettingsFromExternal(next);
            _trayService.UpdateState(next, 0);
        };
        _trayService.RehideAllRequested += () => _coordinator.RehideAllDismissed();
        _trayService.ExitRequested += ShutdownApplication;

        _hotkeyService = new GlobalHotkeyService();
        _hotkeyService.HotkeyPressed += ToggleSidebar;

        _coordinator.MatchesUpdated += (cards, status) =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                _overlayWindow?.UpdateCards(cards);
                _sidebarWindow?.UpdateStatus(status);
                _trayService?.UpdateState(_coordinator.Settings, status.ActiveSpoilerCount);
            });
        };

        _trayService.UpdateState(settings, 0);
        if (settings.StartMinimized)
        {
            _sidebarWindow.WindowState = WindowState.Minimized;
        }
        _sidebarWindow.Show();
        _windowTracker.Start();
        _coordinator.Start();

        _ = Task.Delay(2500).ContinueWith(_ =>
        {
            try
            {
                GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
                using Process p = Process.GetCurrentProcess();
                NativeMethods.SetProcessWorkingSetSize(p.Handle, new IntPtr(-1), new IntPtr(-1));
            }
            catch
            {
            }
        }, TaskScheduler.Default);
    }

    private void ToggleSidebar()
    {
        if (_sidebarWindow is null)
        {
            return;
        }

        if (_sidebarWindow.IsVisible && _sidebarWindow.WindowState != WindowState.Minimized)
        {
            _sidebarWindow.WindowState = WindowState.Minimized;
        }
        else
        {
            _sidebarWindow.ShowAndDock();
        }
    }

    private void OpenOrFocusPreviewTestWindow()
    {
        if (_windowTracker is null || _coordinator is null)
        {
            return;
        }

        if (_previewWindow is { IsLoaded: true })
        {
            _previewWindow.Activate();
            return;
        }

        _previewWindow = new PreviewTestWindow(_windowTracker, () => _coordinator.TriggerImmediateScan())
        {
            Icon = TrayIconService.CreateWindowIconSource()
        };
        _previewWindow.Closed += (_, _) => _previewWindow = null;
        _previewWindow.Show();
        _previewWindow.Activate();
    }

    private void ShutdownApplication()
    {
        if (_isShuttingDown)
        {
            return;
        }

        _isShuttingDown = true;
        _previewWindow?.Close();
        _hotkeyService?.Dispose();
        _trayService?.Dispose();
        _coordinator?.Dispose();
        _windowTracker?.Dispose();
        _captureService?.Dispose();
        _overlayWindow?.Close();
        _sidebarWindow?.ForceClose();

        if (_singleInstanceMutex is not null)
        {
            try
            {
                _singleInstanceMutex.ReleaseMutex();
            }
            catch
            {
            }

            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
        }

        Shutdown();
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        WriteCrashLog(e.Exception);
    }

    private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            WriteCrashLog(ex);
        }
    }

    private static void WriteCrashLog(Exception ex)
    {
        try
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RacoonDoom");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "crash.log");
            File.AppendAllText(path, $"[{DateTimeOffset.Now:O}] {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
        }
    }
}
