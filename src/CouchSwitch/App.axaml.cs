using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using CouchSwitch.Models;
using CouchSwitch.Services;
using CouchSwitch.Views;

namespace CouchSwitch;

public partial class App : Application
{
    private IClassicDesktopStyleApplicationLifetime? _desktop;
    private ModeOrchestrator? _orchestrator;
    private SingleInstanceIpc? _ipc;
    private TrayIcon? _trayIcon;
    private NativeMenuItem? _trayStatusItem;
    private MainWindow? _mainWindow;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _desktop = desktop;
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            var settings = AppSettings.Load();
            var platform = Program.CreatePlatformServices();
            _orchestrator = new ModeOrchestrator(settings, platform);

            WindowIcon appIcon = MonochromeIconGenerator.CreateAppWindowIcon();
            SetupTrayIcon(appIcon);

            _mainWindow = new MainWindow(_orchestrator, appIcon);
            desktop.MainWindow = _mainWindow;

            _orchestrator.StateChanged += (mode, busy, _) =>
            {
                Dispatcher.UIThread.Post(() => UpdateTrayStatus(mode, busy));
            };

            _ipc = new SingleInstanceIpc();
            _ipc.StartServer(HandleIpcCommandAsync);

            _orchestrator.StartBackgroundServices();
            UpdateTrayStatus(_orchestrator.CurrentMode, _orchestrator.IsBusy);

            bool startMinimized = Program.StartMinimized || settings.Triggers.StartMinimizedToTray;
            if (!startMinimized)
            {
                ShowMainWindow();
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void SetupTrayIcon(WindowIcon icon)
    {
        _trayStatusItem = new NativeMenuItem("CouchSwitch — Desk Mode") { IsEnabled = false };

        var couchItem = new NativeMenuItem("Switch to Couch Mode (TV)");
        couchItem.Click += (_, _) => _ = _orchestrator?.SwitchToCouchAsync("System Tray");

        var deskItem = new NativeMenuItem("Return to Desk Mode");
        deskItem.Click += (_, _) => _ = _orchestrator?.SwitchToDeskAsync("System Tray");

        var openItem = new NativeMenuItem("Open CouchSwitch Dashboard");
        openItem.Click += (_, _) => Dispatcher.UIThread.Post(ShowMainWindow);

        var exitItem = new NativeMenuItem("Exit CouchSwitch");
        exitItem.Click += (_, _) => Dispatcher.UIThread.Post(ExitCleanly);

        var menu = new NativeMenu();
        menu.Items.Add(_trayStatusItem);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(couchItem);
        menu.Items.Add(deskItem);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(openItem);
        menu.Items.Add(exitItem);

        _trayIcon = new TrayIcon
        {
            Icon = icon,
            ToolTipText = "CouchSwitch — Desk Mode",
            Menu = menu,
            IsVisible = true
        };
        _trayIcon.Clicked += (_, _) => Dispatcher.UIThread.Post(ShowMainWindow);

        var icons = new TrayIcons { _trayIcon };
        TrayIcon.SetIcons(this, icons);
    }

    private void UpdateTrayStatus(OperatingMode mode, bool isBusy)
    {
        string label = isBusy
            ? "CouchSwitch — Switching..."
            : mode == OperatingMode.Couch
                ? "CouchSwitch — Couch Mode (TV)"
                : "CouchSwitch — Desk Mode";

        if (_trayIcon != null) _trayIcon.ToolTipText = label;
        if (_trayStatusItem != null) _trayStatusItem.Header = label;
    }

    private async Task<string> HandleIpcCommandAsync(string command)
    {
        if (_orchestrator == null) return "Not initialized";

        switch (command.ToUpperInvariant())
        {
            case "COUCH":
                await _orchestrator.SwitchToCouchAsync("CLI (--couch)");
                return _orchestrator.GetStatusSummary();
            case "DESK":
                await _orchestrator.SwitchToDeskAsync("CLI (--desk)");
                return _orchestrator.GetStatusSummary();
            case "TOGGLE":
                await _orchestrator.ToggleModeAsync("CLI (--toggle)");
                return _orchestrator.GetStatusSummary();
            case "STATUS":
                return _orchestrator.GetStatusSummary();
            case "SHOW":
                Dispatcher.UIThread.Post(ShowMainWindow);
                return "OK";
            default:
                return $"Unknown command: {command}";
        }
    }

    public void ShowMainWindow()
    {
        if (_mainWindow == null) return;

        if (!_mainWindow.IsVisible)
            _mainWindow.Show();

        if (_mainWindow.WindowState == WindowState.Minimized)
            _mainWindow.WindowState = WindowState.Normal;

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

        if (_trayIcon != null)
        {
            _trayIcon.IsVisible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        _ipc?.Dispose();
        _ipc = null;

        _orchestrator?.Dispose();
        _orchestrator = null;

        _desktop?.Shutdown();
    }
}
