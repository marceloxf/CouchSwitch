using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using CouchSwitch.Models;
using CouchSwitch.Services;
using CouchSwitch.Services.Tv;

namespace CouchSwitch.Views;

public class SmartPresetRowViewModel
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsEnabled { get; set; }
    public string UpscalerHint { get; set; } = "";
    public string InstalledBadge { get; set; } = "";
    public System.Windows.Media.Brush StatusBg { get; set; } = System.Windows.Media.Brushes.Transparent;
    public System.Windows.Media.Brush StatusFg { get; set; } = System.Windows.Media.Brushes.White;
}

public class CustomSnapshotRowViewModel
{
    public string Id { get; set; } = "";
    public string GameName { get; set; } = "";
    public string ConfigFilePath { get; set; } = "";
    public bool Enabled { get; set; }
    public string StatusSummary { get; set; } = "";
}

public partial class MainWindow : Window
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly ModeOrchestrator _orchestrator;
    private readonly ObservableCollection<SmartPresetRowViewModel> _presetRows = new();
    private readonly ObservableCollection<CustomSnapshotRowViewModel> _snapshotRows = new();
    private bool _suppressUiEvents;

    public bool AllowFullClose { get; set; }

    public MainWindow(ModeOrchestrator orchestrator, ImageSource windowIcon)
    {
        InitializeComponent();
        _orchestrator = orchestrator;
        Icon = windowIcon;

        SmartPresetsList.ItemsSource = _presetRows;
        CustomSnapshotsList.ItemsSource = _snapshotRows;

        SourceInitialized += (_, _) => ApplyDarkTitleBar();

        _orchestrator.LogAdded += line =>
        {
            Dispatcher.Invoke(() =>
            {
                ActivityLogBox.AppendText(line + Environment.NewLine);
                ActivityLogBox.ScrollToEnd();
            });
        };

        _orchestrator.StateChanged += (mode, busy, _) =>
        {
            Dispatcher.Invoke(() => UpdateHeaderAndButtons(mode, busy));
        };

        LoadAllIntoUi();
        _orchestrator.Log("CouchSwitch v1.1 initialized with Hardware-Aware Optimizer.");
    }

    private void ApplyDarkTitleBar()
    {
        try
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            int useDark = 1;
            DwmSetWindowAttribute(hwnd, 20, ref useDark, sizeof(int));
        }
        catch { }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowFullClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
    }

    private void LoadAllIntoUi()
    {
        var hw = _orchestrator.GameProfiles.Hardware.GetHardwareSummary();
        GpuBadgeText.Text = hw.ShortBadge;
        GpuBadgeText.ToolTip = $"CPU: {hw.CpuName} ({hw.CpuCores}C/{hw.CpuThreads}T)\nGPU: {hw.GpuName} ({hw.GpuVramGb} GB VRAM, Tier {hw.GpuTier}/5)\nSystem RAM: {hw.SystemRamGb} GB";

        RefreshHardwareDropdowns();
        LoadTvTab();
        LoadGamesAndTriggersTab();
        RefreshDashboardSummaries();
        UpdateHeaderAndButtons(_orchestrator.CurrentMode, _orchestrator.IsBusy);
    }

    private void UpdateHeaderAndButtons(OperatingMode mode, bool isBusy)
    {
        BtnSwitchCouch.IsEnabled = !isBusy;
        BtnSwitchDesk.IsEnabled = !isBusy;

        if (isBusy)
        {
            ModeBadgeText.Text = "SWITCHING...";
            ModeBadgeBorder.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(138, 138, 138));
            ModeBadgeText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(237, 237, 237));
        }
        else if (mode == OperatingMode.Couch)
        {
            ModeBadgeText.Text = "COUCH MODE";
            ModeBadgeBorder.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(237, 237, 237));
            ModeBadgeText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(237, 237, 237));
        }
        else
        {
            ModeBadgeText.Text = "DESK MODE";
            ModeBadgeBorder.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(58, 58, 58));
            ModeBadgeText.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(237, 237, 237));
        }
    }

    private void RefreshDashboardSummaries()
    {
        var s = _orchestrator.Settings;
        var hw = _orchestrator.GameProfiles.Hardware;

        string couchResShort = HardwareProfilerService.FormatResolutionShort(s.Couch.Width, s.Couch.Height);
        string deskResShort = HardwareProfilerService.FormatResolutionShort(s.Desk.Width, s.Desk.Height);

        var couchEval = hw.EvaluateForDisplay(s.Couch.Width, s.Couch.Height, s.Couch.RefreshRate, s.OptimizationPreference);
        var deskEval = hw.EvaluateForDisplay(s.Desk.Width, s.Desk.Height, s.Desk.RefreshRate, s.OptimizationPreference);

        DashCouchTitleText.Text = $"Couch Mode ({couchResShort} {s.Couch.RefreshRate}Hz TV)";
        DashDeskTitleText.Text = $"Desk Mode ({deskResShort} {s.Desk.RefreshRate}Hz)";

        string tvName = string.IsNullOrWhiteSpace(s.Couch.DisplayName)
            ? (string.IsNullOrWhiteSpace(s.Tv.FriendlyName) ? "TV" : s.Tv.FriendlyName)
            : s.Couch.DisplayName;

        string deskName = string.IsNullOrWhiteSpace(s.Desk.DisplayName) ? "Monitor" : s.Desk.DisplayName;

        DashCouchSummaryText.Text = $"{tvName} • {s.Couch.Width}x{s.Couch.Height} @ {s.Couch.RefreshRate}Hz • Games: {couchEval.HumanSummary}";
        DashDeskSummaryText.Text = $"{deskName} • {s.Desk.Width}x{s.Desk.Height} @ {s.Desk.RefreshRate}Hz • Games: {deskEval.HumanSummary}";

        DashCecStatusText.Text = s.Tv.ControllerType == "AndroidTv" && !string.IsNullOrWhiteSpace(s.Tv.IpAddress)
            ? $"Android TV ({s.Tv.IpAddress})"
            : "Display Switch Only";

        DashLauncherStatusText.Text = s.Triggers.Launcher switch
        {
            "SteamBigPicture" => "Steam Big Picture",
            "Playnite" => "Playnite Fullscreen",
            _ => "None (Desktop)"
        };

        DashHotkeysStatusText.Text = $"{s.Triggers.CouchHotkey} / {s.Triggers.DeskHotkey}";
        RefreshHardwareOptimizerBanner();
    }

    private void RefreshHardwareOptimizerBanner()
    {
        var s = _orchestrator.Settings;
        var profiler = _orchestrator.GameProfiles.Hardware;
        var hw = profiler.GetHardwareSummary();
        string pref = GetSelectedTag(CmbOptimizationPref, s.OptimizationPreference);

        var deskEval = profiler.EvaluateForDisplay(s.Desk.Width, s.Desk.Height, s.Desk.RefreshRate, pref);
        var couchEval = profiler.EvaluateForDisplay(s.Couch.Width, s.Couch.Height, s.Couch.RefreshRate, pref);

        TxtHwProfileSummary.Text = $"{hw.GpuName} ({hw.GpuVramGb} GB VRAM, Tier {hw.GpuTier}/5)  •  {hw.CpuName} ({hw.CpuCores}C/{hw.CpuThreads}T)  •  {hw.SystemRamGb} GB RAM";
        TxtEvaluatedTiersSummary.Text = $"Desk Profile -> {deskEval.HumanSummary}   |   Couch TV Profile -> {couchEval.HumanSummary}   |   VRAM Textures: {couchEval.TextureTier}";
    }

    private void RefreshHardwareDropdowns()
    {
        _suppressUiEvents = true;
        try
        {
            var s = _orchestrator.Settings;
            var displays = _orchestrator.Display.GetAvailableDisplays();
            var audios = _orchestrator.Audio.GetPlaybackDevices();

            CmbDeskDisplay.ItemsSource = displays;
            CmbCouchDisplay.ItemsSource = displays;

            CmbDeskDisplay.SelectedItem = displays.FirstOrDefault(d =>
                !string.IsNullOrWhiteSpace(s.Desk.DisplayToken) &&
                d.Token.Contains(s.Desk.DisplayToken, StringComparison.OrdinalIgnoreCase));

            CmbCouchDisplay.SelectedItem = displays.FirstOrDefault(d =>
                !string.IsNullOrWhiteSpace(s.Couch.DisplayToken) &&
                d.Token.Contains(s.Couch.DisplayToken, StringComparison.OrdinalIgnoreCase));

            TxtDeskToken.Text = s.Desk.DisplayToken;
            TxtDeskWidth.Text = s.Desk.Width.ToString();
            TxtDeskHeight.Text = s.Desk.Height.ToString();
            TxtDeskHz.Text = s.Desk.RefreshRate.ToString();

            TxtCouchToken.Text = s.Couch.DisplayToken;
            TxtCouchWidth.Text = s.Couch.Width.ToString();
            TxtCouchHeight.Text = s.Couch.Height.ToString();
            TxtCouchHz.Text = s.Couch.RefreshRate.ToString();

            PopulateEdidModesCombo(CmbDeskModes, s.Desk.DisplayToken, s.Desk.Width, s.Desk.Height, s.Desk.RefreshRate);
            PopulateEdidModesCombo(CmbCouchModes, s.Couch.DisplayToken, s.Couch.Width, s.Couch.Height, s.Couch.RefreshRate);

            var couchAudios = new List<AudioEndpointItem>
            {
                new(AudioEndpointItem.AutoTvHdmiId, "Auto (Match TV HDMI Audio)", IsDefault: false)
            };
            couchAudios.AddRange(audios);

            CmbDeskAudio.ItemsSource = audios;
            CmbCouchAudio.ItemsSource = couchAudios;

            CmbDeskAudio.SelectedItem = audios.FirstOrDefault(a => string.Equals(a.Id, s.Desk.AudioDeviceId, StringComparison.OrdinalIgnoreCase))
                ?? audios.FirstOrDefault(a => !string.IsNullOrWhiteSpace(s.Desk.AudioDeviceName) && a.Name.Contains(s.Desk.AudioDeviceName, StringComparison.OrdinalIgnoreCase));

            CmbCouchAudio.SelectedItem = couchAudios.FirstOrDefault(a => string.Equals(a.Id, s.Couch.AudioDeviceId, StringComparison.OrdinalIgnoreCase))
                ?? couchAudios.FirstOrDefault(a => !string.IsNullOrWhiteSpace(s.Couch.AudioDeviceName) && a.Name.Contains(s.Couch.AudioDeviceName, StringComparison.OrdinalIgnoreCase))
                ?? couchAudios[0];

            TxtDeskSavedAudio.Text = string.IsNullOrWhiteSpace(s.Desk.AudioDeviceName) ? "" : $"Saved: {s.Desk.AudioDeviceName}";
            TxtCouchSavedAudio.Text = string.IsNullOrWhiteSpace(s.Couch.AudioDeviceName) ? "" : $"Saved: {s.Couch.AudioDeviceName}";
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void PopulateEdidModesCombo(System.Windows.Controls.ComboBox combo, string token, int curW, int curH, int curHz)
    {
        var modes = _orchestrator.Display.GetSupportedModesForDisplay(token);
        combo.ItemsSource = modes;
        combo.SelectedItem = modes.FirstOrDefault(m => m.Width == curW && m.Height == curH && Math.Abs(m.RefreshRate - curHz) <= 2)
                             ?? modes.FirstOrDefault();
    }

    private void LoadTvTab()
    {
        var tv = _orchestrator.Settings.Tv;
        SelectComboByTag(CmbTvControllerType, tv.ControllerType);
        TxtTvName.Text = tv.FriendlyName;
        TxtTvIp.Text = tv.IpAddress;
        TxtTvMac.Text = tv.MacAddress;
        TxtHdmiUri.Text = tv.HdmiUri;
        ChkWakeTv.IsChecked = tv.WakeTvOnCouch;
        ChkSleepTv.IsChecked = tv.SleepTvOnDesk;

        if (!string.IsNullOrWhiteSpace(tv.HdmiUri))
        {
            var currentOpt = new List<HdmiInputOption> { new(string.IsNullOrWhiteSpace(tv.HdmiLabel) ? "Configured HDMI" : tv.HdmiLabel, tv.HdmiUri) };
            CmbHdmiInputs.ItemsSource = currentOpt;
            CmbHdmiInputs.SelectedIndex = 0;
        }

        UpdateAdbStatusLabel();
    }

    private void UpdateAdbStatusLabel()
    {
        string resolved = _orchestrator.AndroidTv.ResolveAdbPath(_orchestrator.Settings.Tv.AdbPath);
        bool exists = resolved != "adb" && File.Exists(resolved);
        TxtAdbStatus.Text = exists
            ? $"ADB Ready: {resolved}"
            : "ADB not found locally — click 'Download Official Google ADB' for 1-click setup.";
    }

    private void LoadGamesAndTriggersTab()
    {
        var s = _orchestrator.Settings;
        _suppressUiEvents = true;
        try
        {
            SelectComboByTag(CmbOptimizationPref, s.OptimizationPreference);
        }
        finally
        {
            _suppressUiEvents = false;
        }

        ReloadSmartPresetRows();
        RefreshCustomSnapshotRows();
        RefreshHardwareOptimizerBanner();

        SelectComboByTag(CmbLauncher, s.Triggers.Launcher);
        TxtCouchHotkey.Text = s.Triggers.CouchHotkey;
        TxtDeskHotkey.Text = s.Triggers.DeskHotkey;
        ChkAutoRevertExit.IsChecked = s.Triggers.AutoRevertOnLauncherExit;
        ChkControllerChord.IsChecked = s.Triggers.EnableControllerChord;
        ChkControllerAutoConnect.IsChecked = s.Triggers.AutoSwitchOnControllerConnect;
        ChkStartMinimized.IsChecked = s.Triggers.StartMinimizedToTray;
        ChkStartWithWindows.IsChecked = StartupHelper.IsStartupEnabled() || s.Triggers.StartWithWindows;
    }

    private void ReloadSmartPresetRows()
    {
        var disabledSnap = _presetRows.Count > 0
            ? _presetRows.Where(r => !r.IsEnabled).Select(r => r.Id).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : _orchestrator.Settings.DisabledSmartPresetIds.ToHashSet(StringComparer.OrdinalIgnoreCase);

        _presetRows.Clear();
        foreach (var status in _orchestrator.GameProfiles.GetSmartPresetStatuses(_orchestrator.Settings))
        {
            _presetRows.Add(new SmartPresetRowViewModel
            {
                Id = status.Definition.Id,
                Name = status.Definition.Name,
                IsEnabled = !disabledSnap.Contains(status.Definition.Id),
                UpscalerHint = status.UpscalerHint,
                InstalledBadge = status.IsInstalled ? "Detected" : "Not Installed",
                StatusBg = status.IsInstalled
                    ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(26, 26, 26))
                    : new SolidColorBrush(System.Windows.Media.Color.FromRgb(17, 17, 17)),
                StatusFg = status.IsInstalled
                    ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(237, 237, 237))
                    : new SolidColorBrush(System.Windows.Media.Color.FromRgb(102, 102, 102))
            });
        }
    }

    private void RefreshCustomSnapshotRows()
    {
        _snapshotRows.Clear();
        foreach (var snap in _orchestrator.Settings.CustomSnapshots)
        {
            bool hasDesk = _orchestrator.GameProfiles.HasSnapshot(snap.Id, couchMode: false);
            bool hasCouch = _orchestrator.GameProfiles.HasSnapshot(snap.Id, couchMode: true);
            _snapshotRows.Add(new CustomSnapshotRowViewModel
            {
                Id = snap.Id,
                GameName = snap.GameName,
                ConfigFilePath = snap.ConfigFilePath,
                Enabled = snap.Enabled,
                StatusSummary = $"Desk Snapshot: {(hasDesk ? "Ready" : "Not Captured")}  •  Couch Snapshot: {(hasCouch ? "Ready" : "Not Captured")}  •  {snap.ConfigFilePath}"
            });
        }
    }

    // ==================== EVENT HANDLERS ====================

    private async void BtnSwitchCouch_Click(object sender, RoutedEventArgs e) =>
        await _orchestrator.SwitchToCouchAsync("Dashboard Button");

    private async void BtnSwitchDesk_Click(object sender, RoutedEventArgs e) =>
        await _orchestrator.SwitchToDeskAsync("Dashboard Button");

    private void ClearLog_Click(object sender, RoutedEventArgs e) => ActivityLogBox.Clear();

    private void QuitApp_Click(object sender, RoutedEventArgs e)
    {
        if (System.Windows.Application.Current is App app)
            app.ExitCleanly();
    }

    private void RefreshHardware_Click(object sender, RoutedEventArgs e)
    {
        RefreshHardwareDropdowns();
        _orchestrator.Log("Refreshed connected displays, EDID modes, and audio playback devices.");
    }

    private void CmbDeskDisplay_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || CmbDeskDisplay.SelectedItem is not DisplayTargetItem item) return;
        TxtDeskToken.Text = item.Token;
        _suppressUiEvents = true;
        try
        {
            PopulateEdidModesCombo(CmbDeskModes, item.Token, item.NativeWidth, item.NativeHeight, item.NativeHz);
            if (item.NativeWidth > 0)
            {
                TxtDeskWidth.Text = item.NativeWidth.ToString();
                TxtDeskHeight.Text = item.NativeHeight.ToString();
                TxtDeskHz.Text = item.NativeHz.ToString();
            }
        }
        finally { _suppressUiEvents = false; }
    }

    private void CmbCouchDisplay_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || CmbCouchDisplay.SelectedItem is not DisplayTargetItem item) return;
        TxtCouchToken.Text = item.Token;
        _suppressUiEvents = true;
        try
        {
            PopulateEdidModesCombo(CmbCouchModes, item.Token, item.NativeWidth, item.NativeHeight, item.NativeHz);
            if (item.NativeWidth > 0)
            {
                TxtCouchWidth.Text = item.NativeWidth.ToString();
                TxtCouchHeight.Text = item.NativeHeight.ToString();
                TxtCouchHz.Text = item.NativeHz.ToString();
            }

            // Auto-select matching TV HDMI audio endpoint (even if currently in Standby!)
            if (CmbCouchAudio.ItemsSource is IEnumerable<AudioEndpointItem> couchAudios && !string.IsNullOrWhiteSpace(item.FriendlyName))
            {
                var matchedAudio = couchAudios.FirstOrDefault(a =>
                    a.Id != AudioEndpointItem.AutoTvHdmiId &&
                    a.Name.Contains(item.FriendlyName, StringComparison.OrdinalIgnoreCase));
                if (matchedAudio != null)
                    CmbCouchAudio.SelectedItem = matchedAudio;
            }
        }
        finally { _suppressUiEvents = false; }
    }

    private void CmbDeskModes_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || CmbDeskModes.SelectedItem is not DisplayResolutionMode mode) return;
        TxtDeskWidth.Text = mode.Width.ToString();
        TxtDeskHeight.Text = mode.Height.ToString();
        TxtDeskHz.Text = mode.RefreshRate.ToString();
    }

    private void CmbCouchModes_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || CmbCouchModes.SelectedItem is not DisplayResolutionMode mode) return;
        TxtCouchWidth.Text = mode.Width.ToString();
        TxtCouchHeight.Text = mode.Height.ToString();
        TxtCouchHz.Text = mode.RefreshRate.ToString();
    }

    private void AutoDetectDeskNative_Click(object sender, RoutedEventArgs e)
    {
        var modes = _orchestrator.Display.GetSupportedModesForDisplay(TxtDeskToken.Text.Trim());
        var best = modes.FirstOrDefault(m => m.IsNative) ?? modes.FirstOrDefault();
        if (best != null)
        {
            TxtDeskWidth.Text = best.Width.ToString();
            TxtDeskHeight.Text = best.Height.ToString();
            TxtDeskHz.Text = best.RefreshRate.ToString();
        }
    }

    private void AutoDetectCouchNative_Click(object sender, RoutedEventArgs e)
    {
        var modes = _orchestrator.Display.GetSupportedModesForDisplay(TxtCouchToken.Text.Trim());
        var best = modes.FirstOrDefault(m => m.IsNative) ?? modes.FirstOrDefault();
        if (best != null)
        {
            TxtCouchWidth.Text = best.Width.ToString();
            TxtCouchHeight.Text = best.Height.ToString();
            TxtCouchHz.Text = best.RefreshRate.ToString();
        }
    }

    private void PresetDesk1080_Click(object sender, RoutedEventArgs e) { TxtDeskWidth.Text = "1920"; TxtDeskHeight.Text = "1080"; }
    private void PresetDesk1440_Click(object sender, RoutedEventArgs e) { TxtDeskWidth.Text = "2560"; TxtDeskHeight.Text = "1440"; }
    private void PresetDesk4K_Click(object sender, RoutedEventArgs e) { TxtDeskWidth.Text = "3840"; TxtDeskHeight.Text = "2160"; }

    private void PresetCouch1080_Click(object sender, RoutedEventArgs e) { TxtCouchWidth.Text = "1920"; TxtCouchHeight.Text = "1080"; TxtCouchHz.Text = "60"; }
    private void PresetCouch1440_Click(object sender, RoutedEventArgs e) { TxtCouchWidth.Text = "2560"; TxtCouchHeight.Text = "1440"; TxtCouchHz.Text = "120"; }
    private void PresetCouch4K60_Click(object sender, RoutedEventArgs e) { TxtCouchWidth.Text = "3840"; TxtCouchHeight.Text = "2160"; TxtCouchHz.Text = "60"; }
    private void PresetCouch4K120_Click(object sender, RoutedEventArgs e) { TxtCouchWidth.Text = "3840"; TxtCouchHeight.Text = "2160"; TxtCouchHz.Text = "120"; }

    private void CmbOptimizationPref_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _orchestrator.Settings.OptimizationPreference = GetSelectedTag(CmbOptimizationPref, "Auto");
        RefreshHardwareOptimizerBanner();
        ReloadSmartPresetRows();
    }

    private void SaveDisplaysAndAudio_Click(object sender, RoutedEventArgs e)
    {
        var s = _orchestrator.Settings;

        s.Desk.DisplayToken = TxtDeskToken.Text.Trim();
        if (CmbDeskDisplay.SelectedItem is DisplayTargetItem dDisp)
            s.Desk.DisplayName = dDisp.FriendlyName;
        if (int.TryParse(TxtDeskWidth.Text, out int dw)) s.Desk.Width = Math.Clamp(dw, 640, 15360);
        if (int.TryParse(TxtDeskHeight.Text, out int dh)) s.Desk.Height = Math.Clamp(dh, 480, 8640);
        if (int.TryParse(TxtDeskHz.Text, out int dhz)) s.Desk.RefreshRate = Math.Clamp(dhz, 24, 540);
        if (CmbDeskAudio.SelectedItem is AudioEndpointItem dAud)
        {
            s.Desk.AudioDeviceId = dAud.Id;
            s.Desk.AudioDeviceName = dAud.Name;
        }

        s.Couch.DisplayToken = TxtCouchToken.Text.Trim();
        if (CmbCouchDisplay.SelectedItem is DisplayTargetItem cDisp)
            s.Couch.DisplayName = cDisp.FriendlyName;
        if (int.TryParse(TxtCouchWidth.Text, out int cw)) s.Couch.Width = Math.Clamp(cw, 640, 15360);
        if (int.TryParse(TxtCouchHeight.Text, out int ch)) s.Couch.Height = Math.Clamp(ch, 480, 8640);
        if (int.TryParse(TxtCouchHz.Text, out int chz)) s.Couch.RefreshRate = Math.Clamp(chz, 24, 540);
        if (CmbCouchAudio.SelectedItem is AudioEndpointItem cAud)
        {
            s.Couch.AudioDeviceId = cAud.Id;
            s.Couch.AudioDeviceName = cAud.Name;
        }

        s.Save();
        RefreshHardwareDropdowns();
        ReloadSmartPresetRows();
        RefreshDashboardSummaries();
        _orchestrator.Log("Saved Display & Audio profiles and updated Smart Game Optimization targets.");
    }

    private async void BtnScanTv_Click(object sender, RoutedEventArgs e)
    {
        BtnScanTv.IsEnabled = false;
        try
        {
            var progress = new Progress<string>(msg => TxtTvWizardFeedback.Text = msg);
            var found = await _orchestrator.AndroidTv.ScanNetworkForGoogleTvsAsync(progress);
            CmbDiscoveredTvs.ItemsSource = found;
            if (found.Count > 0)
                CmbDiscoveredTvs.SelectedIndex = 0;
        }
        finally
        {
            BtnScanTv.IsEnabled = true;
        }
    }

    private void CmbDiscoveredTvs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CmbDiscoveredTvs.SelectedItem is DiscoveredTvDevice dev)
        {
            TxtTvName.Text = dev.Name;
            TxtTvIp.Text = dev.IpAddress;
            if (!string.IsNullOrWhiteSpace(dev.MacAddress))
                TxtTvMac.Text = dev.MacAddress;
        }
    }

    private async void BtnDownloadAdb_Click(object sender, RoutedEventArgs e)
    {
        BtnDownloadAdb.IsEnabled = false;
        try
        {
            var progress = new Progress<string>(msg => TxtTvWizardFeedback.Text = msg);
            string adbExe = await _orchestrator.AndroidTv.DownloadOfficialAdbAsync(progress);
            if (File.Exists(adbExe))
            {
                _orchestrator.Settings.Tv.AdbPath = adbExe;
                _orchestrator.Settings.Save();
                UpdateAdbStatusLabel();
                _orchestrator.Log("Downloaded official Google Android Platform-Tools (ADB).");
            }
        }
        catch (Exception ex)
        {
            TxtTvWizardFeedback.Text = $"Download failed: {ex.Message}";
        }
        finally
        {
            BtnDownloadAdb.IsEnabled = true;
        }
    }

    private async void BtnPairTv_Click(object sender, RoutedEventArgs e)
    {
        BtnPairTv.IsEnabled = false;
        try
        {
            SyncTvFieldsToSettings();
            TxtTvWizardFeedback.Text = $"Connecting to {_orchestrator.Settings.Tv.IpAddress}:5555 via ADB...";
            var (authorized, inputs, message) = await _orchestrator.AndroidTv.PairAndDetectHdmiInputsAsync(_orchestrator.Settings.Tv);
            TxtTvWizardFeedback.Text = message;

            if (authorized && inputs.Count > 0)
            {
                CmbHdmiInputs.ItemsSource = inputs;
                CmbHdmiInputs.SelectedIndex = 0;
            }
        }
        finally
        {
            BtnPairTv.IsEnabled = true;
        }
    }

    private void CmbHdmiInputs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CmbHdmiInputs.SelectedItem is HdmiInputOption opt)
            TxtHdmiUri.Text = opt.Uri;
    }

    private void SaveTvSettings_Click(object sender, RoutedEventArgs e)
    {
        SyncTvFieldsToSettings();
        _orchestrator.Settings.Save();
        RefreshDashboardSummaries();
        TxtTvWizardFeedback.Text = "Smart TV settings saved!";
        _orchestrator.Log("Saved Smart TV (Virtual HDMI-CEC) configuration.");
    }

    private void SyncTvFieldsToSettings()
    {
        var tv = _orchestrator.Settings.Tv;
        tv.ControllerType = GetSelectedTag(CmbTvControllerType, "AndroidTv");
        tv.FriendlyName = TxtTvName.Text.Trim();
        tv.IpAddress = TxtTvIp.Text.Trim();
        tv.MacAddress = TxtTvMac.Text.Trim();
        tv.HdmiUri = TxtHdmiUri.Text.Trim();
        if (CmbHdmiInputs.SelectedItem is HdmiInputOption opt)
            tv.HdmiLabel = opt.Label;
        tv.WakeTvOnCouch = ChkWakeTv.IsChecked == true;
        tv.SleepTvOnDesk = ChkSleepTv.IsChecked == true;
    }

    private async void BtnTestWakeTv_Click(object sender, RoutedEventArgs e)
    {
        SyncTvFieldsToSettings();
        TxtTvWizardFeedback.Text = "Sending Wake-on-LAN & HDMI input command...";
        await _orchestrator.AndroidTv.WakeAndSwitchInputAsync(_orchestrator.Settings.Tv);
        TxtTvWizardFeedback.Text = "Wake & HDMI switch command sent!";
    }

    private async void BtnTestSleepTv_Click(object sender, RoutedEventArgs e)
    {
        SyncTvFieldsToSettings();
        TxtTvWizardFeedback.Text = "Sending ADB Sleep command...";
        await _orchestrator.AndroidTv.SleepTvAsync(_orchestrator.Settings.Tv);
        TxtTvWizardFeedback.Text = "Sleep command sent!";
    }

    private void OpenProfilesFolder_Click(object sender, RoutedEventArgs e)
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "game-profiles");
        if (!Directory.Exists(folder))
            folder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "game-profiles"));
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
    }

    private void AddCustomSnapshot_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select Game Graphics Config File (.xml, .json, .ini, .cfg)",
            Filter = "Game Config Files (*.xml;*.json;*.ini;*.cfg;*.txt)|*.xml;*.json;*.ini;*.cfg;*.txt|All Files (*.*)|*.*"
        };

        if (dlg.ShowDialog(this) == true)
        {
            string guessedGame = Directory.GetParent(dlg.FileName)?.Name ?? Path.GetFileNameWithoutExtension(dlg.FileName);
            _orchestrator.Settings.CustomSnapshots.Add(new CustomGameSnapshot
            {
                GameName = guessedGame,
                ConfigFilePath = dlg.FileName,
                Enabled = true
            });
            _orchestrator.Settings.Save();
            RefreshCustomSnapshotRows();
            _orchestrator.Log($"Added custom game config tracker for {guessedGame}.");
        }
    }

    private void CaptureDeskSnapshot_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string id)
            CaptureCustomSnapshotById(id, couchMode: false);
    }

    private void CaptureCouchSnapshot_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string id)
            CaptureCustomSnapshotById(id, couchMode: true);
    }

    private void CaptureCustomSnapshotById(string id, bool couchMode)
    {
        var snap = _orchestrator.Settings.CustomSnapshots.FirstOrDefault(s => s.Id == id);
        if (snap == null) return;

        bool ok = _orchestrator.GameProfiles.CaptureSnapshot(snap, couchMode, out string msg);
        _orchestrator.Log(msg);
        RefreshCustomSnapshotRows();
        System.Windows.MessageBox.Show(this, msg, "CouchSwitch Snapshot", MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void RemoveSnapshot_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string id)
        {
            _orchestrator.Settings.CustomSnapshots.RemoveAll(s => s.Id == id);
            _orchestrator.Settings.Save();
            RefreshCustomSnapshotRows();
        }
    }

    private void SaveGamesAndTriggers_Click(object sender, RoutedEventArgs e)
    {
        var s = _orchestrator.Settings;

        s.OptimizationPreference = GetSelectedTag(CmbOptimizationPref, "Auto");
        s.DisabledSmartPresetIds = _presetRows
            .Where(r => !r.IsEnabled)
            .Select(r => r.Id)
            .ToList();

        foreach (var row in _snapshotRows)
        {
            var target = s.CustomSnapshots.FirstOrDefault(c => c.Id == row.Id);
            if (target != null) target.Enabled = row.Enabled;
        }

        s.Triggers.Launcher = GetSelectedTag(CmbLauncher, "SteamBigPicture");
        s.Triggers.CouchHotkey = string.IsNullOrWhiteSpace(TxtCouchHotkey.Text) ? "Ctrl+Alt+T" : TxtCouchHotkey.Text.Trim();
        s.Triggers.DeskHotkey = string.IsNullOrWhiteSpace(TxtDeskHotkey.Text) ? "Ctrl+Alt+M" : TxtDeskHotkey.Text.Trim();
        s.Triggers.AutoRevertOnLauncherExit = ChkAutoRevertExit.IsChecked == true;
        s.Triggers.EnableControllerChord = ChkControllerChord.IsChecked == true;
        s.Triggers.AutoSwitchOnControllerConnect = ChkControllerAutoConnect.IsChecked == true;
        s.Triggers.StartMinimizedToTray = ChkStartMinimized.IsChecked == true;
        s.Triggers.StartWithWindows = ChkStartWithWindows.IsChecked == true;

        StartupHelper.SetStartupEnabled(s.Triggers.StartWithWindows);
        s.Save();
        _orchestrator.ReloadTriggerBindings();
        RefreshDashboardSummaries();
        _orchestrator.Log("Saved Hardware Optimization Strategy, Game Profiles & Triggers.");
    }

    private static void SelectComboByTag(System.Windows.Controls.ComboBox combo, string tagValue)
    {
        foreach (var item in combo.Items)
        {
            if (item is ComboBoxItem cbi && string.Equals(cbi.Tag?.ToString(), tagValue, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = cbi;
                return;
            }
        }
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }

    private static string GetSelectedTag(System.Windows.Controls.ComboBox combo, string fallback)
    {
        if (combo.SelectedItem is ComboBoxItem cbi && cbi.Tag != null)
            return cbi.Tag.ToString()!;
        return fallback;
    }
}
