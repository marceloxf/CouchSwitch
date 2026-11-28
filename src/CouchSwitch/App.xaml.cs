using CouchSwitch.Models;
using CouchSwitch.Services;
using CouchSwitch.Views;

namespace CouchSwitch;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private ModeOrchestrator? _orchestrator;
    private TrayIconManager? _tray;
    private MainWindow? _mainWindow;

    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, @"Global\CouchSwitch_SingleInstance_v1", out bool createdNew);
        if (!createdNew)
        {
            System.Windows.MessageBox.Show(
                "CouchSwitch is already running! Check your Windows System Tray (bottom-right clock area).",
                "CouchSwitch",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);
            Shutdown();
            return;
        }

        var settings = AppSettings.Load();
        _orchestrator = new ModeOrchestrator(settings);
        _tray = new TrayIconManager();
        _tray.UpdateModeStatus(_orchestrator.CurrentMode, _orchestrator.IsBusy);

        _orchestrator.StateChanged += (mode, busy, _) =>
        {
            Dispatcher.Invoke(() => _tray?.UpdateModeStatus(mode, busy));
        };

        _tray.OpenDashboardRequested += () => Dispatcher.Invoke(ShowMainWindow);
        _tray.SwitchToCouchRequested += () => _ = _orchestrator.SwitchToCouchAsync("System Tray");
        _tray.SwitchToDeskRequested += () => _ = _orchestrator.SwitchToDeskAsync("System Tray");
        _tray.ExitApplicationRequested += () => Dispatcher.Invoke(ExitCleanly);

        _mainWindow = new MainWindow(_orchestrator, _tray.WindowIconSource);
        _orchestrator.StartBackgroundServices();

        bool startMinimized = e.Args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase))
                              || settings.Triggers.StartMinimizedToTray;

        if (!startMinimized)
        {
            ShowMainWindow();
        }
    }

    private void ShowMainWindow()
    {
        if (_mainWindow == null) return;

        if (!_mainWindow.IsVisible)
            _mainWindow.Show();

        if (_mainWindow.WindowState == System.Windows.WindowState.Minimized)
            _mainWindow.WindowState = System.Windows.WindowState.Normal;

        _mainWindow.Activate();
    }

    public void ExitCleanly()
    {
        if (_mainWindow != null)
        {
            _mainWindow.AllowFullClose = true;
            _mainWindow.Close();
            _mainWindow = null;
        }

        _tray?.Dispose();
        _tray = null;

        _orchestrator?.Dispose();
        _orchestrator = null;

        _singleInstanceMutex?.Dispose();
        _singleInstanceMutex = null;

        Shutdown();
    }
}
