using System.Windows;
using System.Windows.Interop;
using RacoonDoom.App.Services;

namespace RacoonDoom.App.Windows;

public partial class PreviewTestWindow : Window
{
    private readonly ActiveWindowTracker _tracker;
    private readonly Action _triggerScan;

    public PreviewTestWindow(ActiveWindowTracker tracker, Action triggerScan)
    {
        InitializeComponent();
        _tracker = tracker;
        _triggerScan = triggerScan;

        Loaded += (_, _) =>
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            _tracker.AllowedSelfTestHwnd = hwnd;
            _triggerScan();
        };

        Activated += (_, _) =>
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            _tracker.AllowedSelfTestHwnd = hwnd;
            _triggerScan();
        };

        Closed += (_, _) =>
        {
            _tracker.AllowedSelfTestHwnd = IntPtr.Zero;
        };
    }
}
