using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using SkiaSharp;
using WatercoolerLcd.App.Controls;
using WatercoolerLcd.App.Services;
using WatercoolerLcd.Core;
using WatercoolerLcd.Core.Transports;
using WatercoolerLcd.Renderer;
using WatercoolerLcd.Telemetry;

namespace WatercoolerLcd.App;

public partial class MainWindow : Window
{
    private const int MaxUndoHistory = 35;
    private readonly string _userPreferencesPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Open-TRCC",
        "user-preferences.json");
    private readonly string _lastSessionThemePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Open-TRCC",
        "last-session-theme.json");
    private System.Windows.Threading.DispatcherTimer? _lastSessionSaveTimer;

    private readonly LcdDriver _driver;
    private readonly TelemetryMonitor _telemetry;
    private readonly LcdRenderer _renderer;
    private readonly bool _offlinePreviewOnly;
    private ThemeConfig _theme;
    private readonly List<ThemeConfig> _builtInPresets;
    private System.Windows.Forms.NotifyIcon? _notifyIcon;
    private UltrawideDisplayWindow? _ultrawideWindow;
    private readonly object _ultrawideFrameSync = new();
    private byte[]? _pendingUltrawideFrame;
    private int _pendingUltrawideWidth;
    private int _pendingUltrawideHeight;
    private LcdMonitorRect _pendingUltrawideBounds;
    private bool _ultrawideDispatchPending;
    private readonly CancellationTokenSource _renderCts = new();
    private Task? _renderLoopTask;
    private bool _isClosingExplicit;
    private bool _suppressUiEvents;
    private bool _hasUnsavedChanges;
    private string? _startupDriverError;
    private bool _sleepOnSessionLock = true;
    private bool _sleepWhenMonitorOff = true;
    private bool _hasCompletedOnboarding;
    private bool _thermalAlertEnabled;
    private float _thermalAlertCpu = 85f;
    private float _thermalAlertGpu = 85f;
    private SensorSelectionPreferences _sensorPreferences = new();
    private List<AutoProfileRule> _autoProfileRules = new();
    private ThemeConfig? _preAutoProfileThemeBackup;
    private TelemetryWidgetConfig? _copiedWidgetClipboard;
    private readonly DisplayPowerService _powerService = new();
    private readonly AutoProfileService _autoProfileService = new();
    private volatile bool _isDisplaySleepingBySessionLock;
    private int _isDriverReconnectInProgress;
    private long _lastAutoReconnectTickMs;
    private System.Windows.Threading.DispatcherTimer? _toastTimer;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    // Undo / Redo snapshot stacks (serialized ThemeConfig JSON)
    private readonly List<string> _undoStack = new();
    private readonly List<string> _redoStack = new();
    private DateTime _lastSliderUndoTimestamp = DateTime.MinValue;

    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeLegacy = 19;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int valueSize);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyDarkTitleBar();
        _powerService.AttachToWindow(this);
    }

    private void ApplyDarkTitleBar()
    {
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;

            int enabled = 1;
            int result = DwmSetWindowAttribute(
                hwnd,
                DwmwaUseImmersiveDarkMode,
                ref enabled,
                sizeof(int));

            if (result != 0)
            {
                DwmSetWindowAttribute(
                    hwnd,
                    DwmwaUseImmersiveDarkModeLegacy,
                    ref enabled,
                    sizeof(int));
            }
        }
        catch
        {
            // O modo escuro da moldura é um refinamento; versões antigas do Windows podem ignorá-lo.
        }
    }

    // Semantic brushes (WCAG >= 4.5:1 compliant)
    private static readonly System.Windows.Media.SolidColorBrush BrushTextNeutral = CreateFrozenBrush(0xF8, 0xFA, 0xFC);
    private static readonly System.Windows.Media.SolidColorBrush BrushTempWarn = CreateFrozenBrush(0xF5, 0x9E, 0x0B);
    private static readonly System.Windows.Media.SolidColorBrush BrushTempAlert = CreateFrozenBrush(0xEF, 0x44, 0x44);
    private static readonly System.Windows.Media.SolidColorBrush BrushStateReady = CreateFrozenBrush(0x10, 0xB9, 0x81);
    private static readonly System.Windows.Media.SolidColorBrush BrushStateIdle = CreateFrozenBrush(0x64, 0x74, 0x8B);

    private static System.Windows.Media.SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    // Interactive Preview Gizmo (Move, 8-Handle Resize, Top-Knob Rotate) & Viewport state
    private WriteableBitmap? _previewWriteableBitmap;
    private volatile bool _isWindowActiveForPreview = true;
    private TelemetryWidgetConfig? _selectedWidget;
    private WidgetGizmoHandle _activeGizmoHandle = WidgetGizmoHandle.None;
    private bool _isRotatingWidget;
    private bool _gestureUndoCaptured;
    private System.Windows.Point _dragStartCanvas;
    private float _dragStartWidgetX;
    private float _dragStartWidgetY;
    private float _dragStartWidgetScale;
    private float _dragStartGaugeRadius;
    private float _dragStartFontSize;
    private float _dragStartDistFromCenter;
    private float _dragStartLocalAbsX;
    private float _dragStartLocalAbsY;

    // Carousel (Lunbo) state
    private bool _isCarouselEnabled;
    private int _carouselIntervalSeconds = 15;
    private int _carouselIndex;
    private DateTime _lastCarouselSwitch = DateTime.UtcNow;
    private DateTime _lastOverviewStatusRefresh = DateTime.MinValue;

    private static readonly string[] FontFamilyCatalog =
    {
        "Segoe UI",
        "Bahnschrift",
        "Consolas",
        "Trebuchet MS",
        "Arial Black",
        "Impact",
        "Verdana"
    };

    private static readonly (int Width, int Height)[] VirtualResolutionPresets =
    {
        (0, 0),       // 0 = Automático (seguir hardware)
        (320, 240),
        (240, 320),
        (240, 240),
        (320, 320),
        (480, 480),
        (1280, 480),
        (1600, 720),
        (1920, 462),
        (2560, 720)
    };

    private static readonly (MetricType Metric, string DisplayName, string DefaultLabel, string DefaultUnit)[] MetricCatalog =
    {
        (MetricType.CpuTemperature, "CPU — Temperatura (°C)", "CPU", "°C"),
        (MetricType.GpuTemperature, "GPU — Temperatura (°C)", "GPU", "°C"),
        (MetricType.CpuUsage, "CPU — Uso (%)", "CPU LOAD", "%"),
        (MetricType.GpuUsage, "GPU — Uso (%)", "GPU LOAD", "%"),
        (MetricType.RamUsage, "RAM — Uso (%)", "RAM", "%"),
        (MetricType.RamUsedGb, "RAM — Usada (GB)", "RAM", "GB"),
        (MetricType.CpuClockMhz, "CPU — Clock (MHz)", "CPU CLK", "MHz"),
        (MetricType.GpuClockMhz, "GPU — Clock (MHz)", "GPU CLK", "MHz"),
        (MetricType.CpuPowerWatts, "CPU — Potência (W)", "CPU W", "W"),
        (MetricType.GpuPowerWatts, "GPU — Potência (W)", "GPU W", "W"),
        (MetricType.CpuVoltage, "CPU — Tensão (V)", "VCORE", "V"),
        (MetricType.GpuHotSpotTemperature, "GPU — HotSpot (°C)", "HOTSPOT", "°C"),
        (MetricType.GpuMemoryUsage, "GPU — Uso VRAM (%)", "VRAM", "%"),
        (MetricType.CpuFanRpm, "Cooler — Fan CPU (RPM)", "CPU FAN", "RPM"),
        (MetricType.PumpFanRpm, "Watercooler — Bomba (RPM)", "PUMP", "RPM"),
        (MetricType.GpuFanRpm, "GPU — Fan (RPM)", "GPU FAN", "RPM"),
        (MetricType.DiskTemperature, "SSD/NVMe — Temperatura (°C)", "SSD", "°C"),
        (MetricType.DiskUsage, "SSD/NVMe — Atividade (%)", "DISK", "%"),
        (MetricType.DiskReadRate, "SSD/NVMe — Leitura (MB/s)", "READ", "MB/s"),
        (MetricType.DiskWriteRate, "SSD/NVMe — Escrita (MB/s)", "WRITE", "MB/s"),
        (MetricType.NetDownload, "Rede — Download (KB/s)", "NET ↓", "KB/s"),
        (MetricType.NetUpload, "Rede — Upload (KB/s)", "NET ↑", "KB/s"),
        (MetricType.Time, "Relógio — Hora (HH:mm)", "", ""),
        (MetricType.TimeWithSeconds, "Relógio — Hora (HH:mm:ss)", "", ""),
        (MetricType.Date, "Calendário — Data (dd/MM/yyyy)", "", ""),
        (MetricType.CustomText, "Texto Livre Customizado", "Open-TRCC", "")
    };

    public MainWindow(bool offlinePreviewOnly = false, bool directScsiRequested = false, bool startMinimized = false)
    {
        _offlinePreviewOnly = offlinePreviewOnly;
        _isWindowActiveForPreview = !startMinimized;
        _suppressUiEvents = true;
        InitializeComponent();
        App.ApplyLocalization(this);
        CmbLanguage.SelectedIndex = App.CurrentLanguage == "en-US" ? 1 : 0;

        if (_offlinePreviewOnly)
        {
            Title = App.Translate("Open-TRCC Studio • Thermalright LCD • Prévia offline");
        }

        _lastSessionSaveTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(450)
        };
        _lastSessionSaveTimer.Tick += (_, _) =>
        {
            _lastSessionSaveTimer.Stop();
            SaveLastSessionTheme();
        };

        _builtInPresets = ThemeConfig.GetBuiltInPresets();
        _theme = LoadLastSessionTheme() ?? ThemeConfig.CreateUniversalDashboard();
        _renderer = new LcdRenderer(_theme);
        _telemetry = new TelemetryMonitor(updateIntervalMs: 750);
        _driver = new LcdDriver(initialMode: directScsiRequested
            ? LcdDriverMode.DirectScsiPassThrough
            : LcdDriverMode.SharedMemoryUsbLcd)
        {
            UltrawideFramePresenter = PresentUltrawideFrameOnUiThread
        };
        LoadUserPreferences();
        _driver.TargetUltrawideMonitorBounds = _preferredUltrawideMonitorBounds;
        _telemetry.SelectionPreferences = _sensorPreferences;
        _renderer.ThermalAlertEnabled = _thermalAlertEnabled;
        _renderer.ThermalAlertCpuThreshold = _thermalAlertCpu;
        _renderer.ThermalAlertGpuThreshold = _thermalAlertGpu;

        if (ChkSleepOnSessionLock != null) ChkSleepOnSessionLock.IsChecked = _sleepOnSessionLock;
        if (ChkSleepWhenMonitorOff != null) ChkSleepWhenMonitorOff.IsChecked = _sleepWhenMonitorOff;
        if (ChkThermalAlert != null) ChkThermalAlert.IsChecked = _thermalAlertEnabled;
        if (SliderThermalAlertCpu != null) SliderThermalAlertCpu.Value = Math.Clamp(_thermalAlertCpu, 60f, 100f);
        if (SliderThermalAlertGpu != null) SliderThermalAlertGpu.Value = Math.Clamp(_thermalAlertGpu, 60f, 100f);
        if (TxtThermalAlertCpuVal != null) TxtThermalAlertCpuVal.Text = $"{_thermalAlertCpu:0} °C";
        if (TxtThermalAlertGpuVal != null) TxtThermalAlertGpuVal.Text = $"{_thermalAlertGpu:0} °C";

        _powerService.SleepOnSessionLock = _sleepOnSessionLock;
        _powerService.SleepWhenMonitorOff = _sleepWhenMonitorOff;
        _powerService.DisplaySleepStateChanged += shouldSleep =>
        {
            if (_offlinePreviewOnly) return;
            if (shouldSleep && !_isDisplaySleepingBySessionLock)
            {
                _isDisplaySleepingBySessionLock = true;
                _driver.SendBlackFrameIfConnected();
            }
            else if (!shouldSleep && _isDisplaySleepingBySessionLock)
            {
                _isDisplaySleepingBySessionLock = false;
            }
        };
        _powerService.SystemResumedFromSleep += () =>
        {
            if (_offlinePreviewOnly) return;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(2500, _renderCts.Token);
                    _driver.Stop();
                    StartDeviceServices(isSilentAutoRetry: true);
                }
                catch { }
            });
        };
        _powerService.UsbDeviceEventDetected += (eventType, details) =>
        {
            UsbDiagnosticLogger.Log("WIN32_USB", $"{eventType} | {details}");
            if (eventType is "DBT_DEVICEREMOVECOMPLETE" or "DBT_DEVICEARRIVAL")
            {
                var m = _telemetry?.CurrentMetrics;
                WindowsUsbEventCorrelator.CaptureDisconnectContextAsync(
                    eventType,
                    m?.CpuTemperature ?? 0f,
                    m?.CpuPowerWatts ?? 0f,
                    m?.GpuTemperature ?? 0f,
                    m?.GpuPowerWatts ?? 0f);

                if (eventType == "DBT_DEVICEARRIVAL" &&
                    (details.Contains("VID_0402&PID_3922", StringComparison.OrdinalIgnoreCase) ||
                     details.Contains("Ven_USBLCD", StringComparison.OrdinalIgnoreCase)))
                {
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await Task.Delay(1200, _renderCts.Token);
                            if (!_offlinePreviewOnly && !_driver.IsRunning)
                            {
                                StartDeviceServices(isSilentAutoRetry: true);
                            }
                        }
                        catch { }
                    });
                }
            }
        };

        UsbDiagnosticLogger.EnsureInitialized();
        var shielded = _telemetry.GetProtectedVirtualStorageDevices();
        UsbDiagnosticLogger.Log(
            "SESSION",
            $"MainWindow iniciada (Admin={LcdDriver.IsRunningAsAdmin()}, Mode={_driver.Mode}, Minimized={startMinimized}, ShieldedLcdStorage=[{string.Join(", ", shielded)}], Exe={Environment.ProcessPath})");

        _autoProfileService.UpdateRules(_autoProfileRules);
        _autoProfileService.ActiveRuleChanged += rule =>
        {
            _ = Dispatcher.BeginInvoke(new Action(() => HandleAutoProfileChanged(rule)));
        };

        StateChanged += (_, _) => _isWindowActiveForPreview = IsVisible && WindowState != WindowState.Minimized;
        IsVisibleChanged += (_, _) => _isWindowActiveForPreview = IsVisible && WindowState != WindowState.Minimized;
        Activated += (_, _) => _isWindowActiveForPreview = true;

        PopulateStaticDropdowns();
        PopulateUltrawideMonitorChoices();
        PopulateCloudResolutionOptions();
        RefreshOfficialThemesList();
        RefreshSensorCatalogDropdowns();
        RefreshAutoProfileList();
        InitializeSystemTray();
        LoadApplicationVisuals();
        LoadStartupRegistryState();
        SyncUiFromTheme();
        ApplyPreviewZoomMode();
        _suppressUiEvents = false;
        ClearDirtyState();

        CleanupStaleImportedThemes(_theme.BackgroundMediaFile, _theme.MaskPngFile);
        LoadPresetThumbnailsAsync();
        StartDeviceServices();

        if (File.Exists(_lastSessionThemePath))
        {
            _hasCompletedOnboarding = true;
        }
        if (!_offlinePreviewOnly && !startMinimized && !_hasCompletedOnboarding && OnboardingOverlay != null)
        {
            OnboardingOverlay.Visibility = Visibility.Visible;
        }

        _renderLoopTask = Task.Run(RenderingLoopAsync);
    }

    private void StartDeviceServices(bool isSilentAutoRetry = false)
    {
        if (_offlinePreviewOnly)
        {
            UpdateHeaderBadges();
            TxtHeaderDriverBadge.Text = App.Translate("Prévia local • USB desativado");
            HeaderStatusDot.Fill = BrushStateIdle;
            BtnOverviewPauseResume.IsEnabled = false;
            BtnOverviewCalibration.IsEnabled = false;
            return;
        }

        if (Interlocked.CompareExchange(ref _isDriverReconnectInProgress, 1, 0) != 0)
        {
            return;
        }

        if (isSilentAutoRetry)
        {
            UsbDiagnosticLogger.Log("DRIVER", "Disparando reconexao automatica em background...");
        }

        // Do not depend on Window.Loaded: startup with --minimized keeps this window
        // hidden in the tray, so Loaded never fires and the LCD would remain idle.
        Task.Run(() =>
        {
            try
            {
                if (isSilentAutoRetry)
                {
                    _driver.Stop();
                }
                _driver.Start();
                _startupDriverError = null;
                Dispatcher.BeginInvoke(() =>
                {
                    ApplyDetectedDriverProfile();
                    UpdateHeaderBadges();
                });
            }
            catch (Exception ex)
            {
                _startupDriverError = ex.Message;
                if (!isSilentAutoRetry)
                {
                    Dispatcher.BeginInvoke(() =>
                    {
                        TxtOverviewDeviceStatus.Text = App.Translate("Display não conectado");
                        TxtOverviewDeviceDetail.Text = _driver.Mode == LcdDriverMode.DirectScsiPassThrough
                            ? App.Translate(ex.Message)
                            : App.Translate("O auxiliar USBLCD.exe não foi encontrado ao lado do Open-TRCC. Clique em Reconectar para tentar o transporte SCSI integrado.");
                        TxtHeaderDriverBadge.Text = App.Translate("Display não conectado");
                        HeaderStatusDot.Fill = BrushTempWarn;
                        OverviewStatusDot.Fill = BrushTempWarn;
                    });
                }
            }
            finally
            {
                Volatile.Write(ref _isDriverReconnectInProgress, 0);
            }
        });
    }

    private LcdMonitorRect? _preferredUltrawideMonitorBounds;

    private sealed record UserPreferences(
        LcdMonitorRect? UltrawideMonitorBounds,
        string LanguageCode = "pt-BR",
        bool SleepOnSessionLock = true,
        bool SleepWhenMonitorOff = true,
        bool HasCompletedOnboarding = false,
        bool ThermalAlertEnabled = false,
        float ThermalAlertCpuThreshold = 85f,
        float ThermalAlertGpuThreshold = 85f,
        SensorSelectionPreferences? SensorPreferences = null,
        List<AutoProfileRule>? AutoProfileRules = null);

    private void LoadUserPreferences()
    {
        try
        {
            if (!File.Exists(_userPreferencesPath)) return;
            var prefs = JsonSerializer.Deserialize<UserPreferences>(File.ReadAllText(_userPreferencesPath));
            if (prefs != null)
            {
                _preferredUltrawideMonitorBounds = prefs.UltrawideMonitorBounds;
                _sleepOnSessionLock = prefs.SleepOnSessionLock;
                _sleepWhenMonitorOff = prefs.SleepWhenMonitorOff;
                _hasCompletedOnboarding = prefs.HasCompletedOnboarding;
                _thermalAlertEnabled = prefs.ThermalAlertEnabled;
                _thermalAlertCpu = prefs.ThermalAlertCpuThreshold > 0 ? prefs.ThermalAlertCpuThreshold : 85f;
                _thermalAlertGpu = prefs.ThermalAlertGpuThreshold > 0 ? prefs.ThermalAlertGpuThreshold : 85f;
                _sensorPreferences = prefs.SensorPreferences ?? new SensorSelectionPreferences();
                _autoProfileRules = prefs.AutoProfileRules ?? new List<AutoProfileRule>();
            }
        }
        catch
        {
            _preferredUltrawideMonitorBounds = null;
            _sleepOnSessionLock = true;
            _sleepWhenMonitorOff = true;
            _hasCompletedOnboarding = false;
        }
    }

    private void SaveUserPreferences()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_userPreferencesPath)!);
            string json = JsonSerializer.Serialize(new UserPreferences(
                _preferredUltrawideMonitorBounds,
                App.CurrentLanguage,
                _sleepOnSessionLock,
                _sleepWhenMonitorOff,
                _hasCompletedOnboarding,
                _thermalAlertEnabled,
                _thermalAlertCpu,
                _thermalAlertGpu,
                _sensorPreferences,
                _autoProfileRules));
            File.WriteAllText(_userPreferencesPath, json);
        }
        catch
        {
            // Preferência não persistida não deve interromper a seleção ativa.
        }
    }

    private void PopulateUltrawideMonitorChoices()
    {
        bool wasSuppressingUiEvents = _suppressUiEvents;
        _suppressUiEvents = true;
        try
        {
            CmbUltrawideMonitor.Items.Clear();
            CmbUltrawideMonitor.Items.Add(new ComboBoxItem
            {
                Content = App.Translate("Automático (só quando houver uma tela compatível)"),
                Tag = null
            });

            var monitors = UltrawideMonitorTransport.EnumerateWindowsMonitors()
                .Where(UltrawidePacketBuilder.IsUltrawideDisplayBounds)
                .ToArray();
            LcdMonitorRect? savedBounds = _preferredUltrawideMonitorBounds;
            bool savedMonitorIsMissing = savedBounds is { } existingBounds && !monitors.Contains(existingBounds);

            if (savedMonitorIsMissing && savedBounds is { } missingBounds)
            {
                CmbUltrawideMonitor.Items.Add(new ComboBoxItem
                {
                    Content = $"{App.Translate("Saída salva indisponível")} • ({missingBounds.X}, {missingBounds.Y})",
                    Tag = missingBounds,
                    IsEnabled = false
                });
            }

            for (int index = 0; index < monitors.Length; index++)
            {
                LcdMonitorRect bounds = monitors[index];
                CmbUltrawideMonitor.Items.Add(new ComboBoxItem
                {
                    Content = $"Monitor {index + 1} • {bounds.Width} × {bounds.Height} • ({bounds.X}, {bounds.Y})",
                    Tag = bounds
                });
            }

            int monitorStartIndex = savedMonitorIsMissing ? 2 : 1;
            int preferredIndex = _preferredUltrawideMonitorBounds is { } preferred && !savedMonitorIsMissing
                ? Array.FindIndex(monitors, monitor => monitor == preferred) + monitorStartIndex
                : savedMonitorIsMissing ? 1 : 0;
            CmbUltrawideMonitor.SelectedIndex = preferredIndex >= 0 && preferredIndex < CmbUltrawideMonitor.Items.Count
                ? preferredIndex
                : 0;

            TxtUltrawideMonitorStatus.Text = App.Translate(monitors.Length == 0
                ? "Nenhum monitor 2560 × 720 ou 720 × 2560 foi detectado."
                : savedMonitorIsMissing
                    ? "A saída salva não está conectada. Escolha outra tela ou use Automático."
                    : monitors.Length > 1 && _preferredUltrawideMonitorBounds == null
                        ? "Há mais de uma tela compatível. Escolha onde o LCD está conectado."
                        : "A seleção fica salva neste computador e é validada ao reconectar.");
        }
        finally
        {
            _suppressUiEvents = wasSuppressingUiEvents;
        }
    }

    private void CmbUltrawideMonitor_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || _driver == null || CmbUltrawideMonitor.SelectedItem is not ComboBoxItem item)
        {
            return;
        }

        _preferredUltrawideMonitorBounds = item.Tag is LcdMonitorRect bounds ? bounds : null;
        _driver.TargetUltrawideMonitorBounds = _preferredUltrawideMonitorBounds;
        SaveUserPreferences();
        PopulateUltrawideMonitorChoices();

        if (CmbDriverMode.SelectedIndex == 3 || _driver.Mode == LcdDriverMode.UltrawideMonitor)
        {
            try
            {
                CloseUltrawideWindowOnUiThread();
                _driver.SetMode(LcdDriverMode.UltrawideMonitor);
                ApplyDetectedDriverProfile();
                UpdateHeaderBadges();
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"{App.Translate("Falha ao associar a saída ultrawide ao monitor selecionado:")}\n{App.Translate(ex.Message)}", App.Translate("Saída Ultrawide"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    private void BtnRefreshUltrawideMonitors_Click(object sender, RoutedEventArgs e) =>
        PopulateUltrawideMonitorChoices();

    #region Histórico Undo / Redo & Indicador de Alterações Não Salvas

    private void RecordUndoSnapshot(bool markDirty = true)
    {
        try
        {
            string snapshot = JsonSerializer.Serialize(_theme);
            if (_undoStack.Count > 0 && _undoStack[^1] == snapshot)
            {
                if (markDirty) MarkDirty();
                return;
            }

            _undoStack.Add(snapshot);
            if (_undoStack.Count > MaxUndoHistory)
            {
                _undoStack.RemoveAt(0);
            }
            _redoStack.Clear();
            if (markDirty) MarkDirty();
            UpdateUndoRedoButtons();
        }
        catch { }
    }

    private void RecordThrottledUndoSnapshot()
    {
        var now = DateTime.UtcNow;
        if ((now - _lastSliderUndoTimestamp).TotalMilliseconds > 650)
        {
            RecordUndoSnapshot();
        }
        else
        {
            MarkDirty();
        }
        _lastSliderUndoTimestamp = now;
    }

    private void MarkDirty()
    {
        _hasUnsavedChanges = true;
        if (BdUnsavedIndicator != null)
        {
            BdUnsavedIndicator.Visibility = Visibility.Visible;
        }

        QueueLastSessionThemeSave();
    }

    private ThemeConfig? LoadLastSessionTheme()
    {
        try
        {
            if (!File.Exists(_lastSessionThemePath)) return null;

            var theme = JsonSerializer.Deserialize<ThemeConfig>(File.ReadAllText(_lastSessionThemePath));
            if (theme == null || theme.CanvasWidth < 64 || theme.CanvasHeight < 64)
            {
                return null;
            }

            theme.Widgets ??= new List<TelemetryWidgetConfig>();
            return theme;
        }
        catch
        {
            return null;
        }
    }

    private void QueueLastSessionThemeSave()
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(new Action(QueueLastSessionThemeSave));
            return;
        }

        if (_lastSessionSaveTimer == null)
        {
            SaveLastSessionTheme();
            return;
        }

        _lastSessionSaveTimer.Stop();
        _lastSessionSaveTimer.Start();
    }

    private void SaveLastSessionTheme()
    {
        try
        {
            if (_theme == null || _renderer == null) return;

            ThemeConfig snapshot;
            lock (_renderer.RenderLock)
            {
                snapshot = _theme.Clone();
            }

            string? directory = Path.GetDirectoryName(_lastSessionThemePath);
            if (string.IsNullOrEmpty(directory)) return;
            Directory.CreateDirectory(directory);

            string tempPath = _lastSessionThemePath + ".tmp";
            string json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _lastSessionThemePath, overwrite: true);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Não foi possível salvar o tema da última sessão: {ex.Message}");
        }
    }

    private void FlushLastSessionThemeSave()
    {
        _lastSessionSaveTimer?.Stop();
        SaveLastSessionTheme();
    }

    private void ClearDirtyState()
    {
        _hasUnsavedChanges = false;
        if (BdUnsavedIndicator != null)
        {
            BdUnsavedIndicator.Visibility = Visibility.Collapsed;
        }
        UpdateUndoRedoButtons();
    }

    private void UpdateUndoRedoButtons()
    {
        if (BtnUndo != null) BtnUndo.IsEnabled = _undoStack.Count > 0;
        if (BtnRedo != null) BtnRedo.IsEnabled = _redoStack.Count > 0;
    }

    private void PerformUndo()
    {
        if (_undoStack.Count == 0) return;
        try
        {
            string currentJson = JsonSerializer.Serialize(_theme);
            string prevJson = _undoStack[^1];
            _undoStack.RemoveAt(_undoStack.Count - 1);

            var restored = JsonSerializer.Deserialize<ThemeConfig>(prevJson);
            if (restored != null)
            {
                _redoStack.Add(currentJson);
                RestoreThemeSnapshotInternal(restored);
            }
        }
        catch { }
        UpdateUndoRedoButtons();
    }

    private void PerformRedo()
    {
        if (_redoStack.Count == 0) return;
        try
        {
            string currentJson = JsonSerializer.Serialize(_theme);
            string nextJson = _redoStack[^1];
            _redoStack.RemoveAt(_redoStack.Count - 1);

            var restored = JsonSerializer.Deserialize<ThemeConfig>(nextJson);
            if (restored != null)
            {
                _undoStack.Add(currentJson);
                RestoreThemeSnapshotInternal(restored);
            }
        }
        catch { }
        UpdateUndoRedoButtons();
    }

    private void RestoreThemeSnapshotInternal(ThemeConfig restored)
    {
        string? prevSelectedId = _selectedWidget?.Id;
        lock (_renderer.RenderLock)
        {
            _theme = restored;
            _renderer.SetTheme(_theme);
            _selectedWidget = (prevSelectedId != null ? _theme.Widgets.Find(w => w.Id == prevSelectedId) : null)
                              ?? (_theme.Widgets.Count > 0 ? _theme.Widgets[0] : null);
            _renderer.SelectedWidgetId = _selectedWidget?.Id;
        }
        MarkDirty();
        SyncUiFromTheme();
    }

    private void BtnUndo_Click(object sender, RoutedEventArgs e) => PerformUndo();
    private void BtnRedo_Click(object sender, RoutedEventArgs e) => PerformRedo();

    #endregion

    #region Inicialização de Listas, Sincronização de UI e Preview Zoom

    private void PopulateStaticDropdowns()
    {
        _suppressUiEvents = true;
        CmbMetricType.Items.Clear();
        foreach (var item in MetricCatalog)
        {
            CmbMetricType.Items.Add(App.Translate(item.DisplayName));
        }
        CmbMetricType.SelectedIndex = 0;
        _suppressUiEvents = false;
    }

    private void LoadStartupRegistryState()
    {
        try
        {
            StartupTaskService.MigrateLegacyRunEntry(Environment.ProcessPath);
            bool hasEntry = StartupTaskService.IsStartupEnabled();
            _suppressUiEvents = true;
            ChkStartWithWindows.IsChecked = hasEntry;
            _suppressUiEvents = false;
        }
        catch { }
    }

    private void PopulateCloudResolutionOptions()
    {
        CmbCloudResolution.ItemsSource = TrccBinaryFormats.SupportedCloudResolutions;
        SelectCloudResolution(_renderer.CanvasWidth, _renderer.CanvasHeight);
    }

    private void SelectCloudResolution(int width, int height)
    {
        if (TrccBinaryFormats.TryFindCloudResolution(width, height, out var exact) && exact != null)
        {
            CmbCloudResolution.SelectedItem = exact;
            if (BdCloudResolutionNotice != null) BdCloudResolutionNotice.Visibility = Visibility.Collapsed;
        }
        else
        {
            if (CmbCloudResolution.SelectedItem == null && TrccBinaryFormats.SupportedCloudResolutions.Count > 0)
            {
                CmbCloudResolution.SelectedItem = TrccBinaryFormats.SupportedCloudResolutions[2]; // 320x240 padrão
            }
            if (BdCloudResolutionNotice != null && TxtCloudCompatibilityHint != null)
            {
                BdCloudResolutionNotice.Visibility = Visibility.Visible;
                TxtCloudCompatibilityHint.Text = string.Format(
                    App.Translate("A resolução atual da tela ({0} × {1}) não possui pasta dedicada conhecida no catálogo online. Escolha abaixo uma pasta compatível para baixar o recurso — o formato da sua tela será preservado."),
                    width,
                    height);
            }
        }
    }

    private void SyncUiFromTheme()
    {
        if (!IsInitialized) return;
        _suppressUiEvents = true;
        try
        {
            TxtThemeName.Text = _theme.Name;
            SliderBrightness.Value = _theme.Brightness;
            TxtBrightnessVal.Text = $"{_theme.Brightness}%";

            float dispAngle = (_theme.DisplayChassisRotationDegrees % 360f + 360f) % 360f;
            if (MathF.Abs(dispAngle - 360f) < 0.05f) dispAngle = 0f;
            if (SliderDisplayRot != null) SliderDisplayRot.Value = dispAngle;
            if (TxtInputDisplayRot != null) TxtInputDisplayRot.Text = $"{dispAngle:0}";
            if (ChassisRotateTransform != null) ChassisRotateTransform.Angle = dispAngle;

            float imgAngle = _theme.GetEffectiveImageRotationDegrees();
            if (SliderImageRot != null) SliderImageRot.Value = imgAngle;
            if (TxtInputImageRot != null) TxtInputImageRot.Text = $"{imgAngle:0}";

            CmbBackgroundStyle.SelectedIndex = Math.Clamp((int)_theme.BackgroundStyle, 0, 5);
            if (CmbMediaFitMode != null) CmbMediaFitMode.SelectedIndex = Math.Clamp((int)_theme.BackgroundFitMode, 0, 4);
            if (SliderMediaOffsetX != null) SliderMediaOffsetX.Value = Math.Clamp(_theme.BackgroundOffsetX, -100f, 100f);
            if (SliderMediaOffsetY != null) SliderMediaOffsetY.Value = Math.Clamp(_theme.BackgroundOffsetY, -100f, 100f);
            if (TxtMediaOffsetXVal != null) TxtMediaOffsetXVal.Text = $"{_theme.BackgroundOffsetX:0}%";
            if (TxtMediaOffsetYVal != null) TxtMediaOffsetYVal.Text = $"{_theme.BackgroundOffsetY:0}%";
            TxtMediaFilePath.Text = _theme.BackgroundMediaFile ?? "";
            TxtVideoTrimStart.Text = _theme.VideoTrimStartSeconds.ToString("0.#", CultureInfo.InvariantCulture);
            TxtVideoTrimDuration.Text = _theme.VideoTrimDurationSeconds.ToString("0.#", CultureInfo.InvariantCulture);
            TxtBgColor.Text = _theme.BackgroundColorHex;
            TxtAccentColor.Text = _theme.AccentColorHex;
            UpdateColorSwatch(BdBgColorSwatch, _theme.BackgroundColorHex);
            UpdateColorSwatch(BdAccentColorSwatch, _theme.AccentColorHex);
            ChkLoopMedia.IsChecked = _theme.IsLoop;

            CmbHudMask.SelectedIndex = Math.Clamp((int)_theme.HudMask, 0, 6);
            TxtMaskFilePath.Text = _theme.MaskPngFile ?? "";
            SliderMaskOpacity.Value = _theme.MaskOpacity;
            TxtMaskOpacityVal.Text = $"{_theme.MaskOpacity}%";
            CmbBezelMode.SelectedIndex = Math.Clamp(_theme.BezelMode, 0, 2);

            ChkScreenCaptureMode.IsChecked = _theme.IsScreenCaptureMode;
            TxtCapX.Text = _theme.ScreenCaptureX.ToString();
            TxtCapY.Text = _theme.ScreenCaptureY.ToString();
            TxtCapW.Text = _theme.ScreenCaptureWidth.ToString();
            TxtCapH.Text = _theme.ScreenCaptureHeight.ToString();

            SliderFps.Value = Math.Clamp(_theme.Fps, 10, 60);
            TxtFpsTargetVal.Text = $"{_theme.Fps} FPS";
            ChkBigEndianRgb565.IsChecked = _theme.IsBigEndianRgb565;
            if (CmbDriverMode != null && _driver != null)
            {
                CmbDriverMode.SelectedIndex = Math.Clamp((int)_driver.Mode, 0, 3);
            }

            UpdateCanvasCoordinateBounds();
            RefreshWidgetList();
            UpdateHeaderBadges();
        }
        finally
        {
            _suppressUiEvents = false;
        }

        RefreshPreviewImmediate();
    }

    private static void UpdateColorSwatch(Border? swatchBorder, string? hex)
    {
        if (swatchBorder == null || string.IsNullOrWhiteSpace(hex)) return;
        try
        {
            if (SKColor.TryParse(hex.Trim(), out var sk))
            {
                swatchBorder.Background = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromArgb(sk.Alpha, sk.Red, sk.Green, sk.Blue));
            }
        }
        catch { }
    }

    private void RefreshWidgetList()
    {
        bool prevSuppress = _suppressUiEvents;
        _suppressUiEvents = true;
        try
        {
            LstWidgets.ItemsSource = null;
            LstWidgets.ItemsSource = _theme.Widgets;

            if (_selectedWidget == null || !_theme.Widgets.Contains(_selectedWidget))
            {
                _selectedWidget = _theme.Widgets.Count > 0 ? _theme.Widgets[0] : null;
            }

            LstWidgets.SelectedItem = _selectedWidget;
            _renderer.SelectedWidgetId = _selectedWidget?.Id;

            if (TxtLayerCountBadge != null)
            {
                TxtLayerCountBadge.Text = _theme.Widgets.Count == 1
                    ? $"1 {App.Translate("elemento")}"
                    : $"{_theme.Widgets.Count} {App.Translate("elementos")}";
            }

            if (CmbWidgetSelector != null)
            {
                CmbWidgetSelector.Items.Clear();
                for (int i = 0; i < _theme.Widgets.Count; i++)
                {
                    var w = _theme.Widgets[i];
                    CmbWidgetSelector.Items.Add($"#{i + 1} — {w.DisplaySummary}");
                }
                if (_selectedWidget != null)
                {
                    int selIdx = _theme.Widgets.IndexOf(_selectedWidget);
                    CmbWidgetSelector.SelectedIndex = selIdx;
                }
            }

            UpdateWidgetControlValues();
        }
        finally
        {
            _suppressUiEvents = prevSuppress;
        }
    }

    private void UpdateWidgetControlValues()
    {
        bool hasSelection = _selectedWidget != null;
        if (BtnDuplicateWidget != null) BtnDuplicateWidget.IsEnabled = hasSelection;
        if (BtnDeleteWidget != null) BtnDeleteWidget.IsEnabled = hasSelection;
        if (BtnToggleWidgetVisible != null) BtnToggleWidgetVisible.IsEnabled = hasSelection;
        if (BtnToggleWidgetLock != null) BtnToggleWidgetLock.IsEnabled = hasSelection;
        if (BtnMoveWidgetUp != null) BtnMoveWidgetUp.IsEnabled = hasSelection;
        if (BtnMoveWidgetDown != null) BtnMoveWidgetDown.IsEnabled = hasSelection;
        if (BdNoWidgetSelectedHint != null) BdNoWidgetSelectedHint.Visibility = hasSelection ? Visibility.Collapsed : Visibility.Visible;
        if (PnlWidgetInspector != null)
        {
            PnlWidgetInspector.IsEnabled = hasSelection;
            PnlWidgetInspector.Visibility = hasSelection ? Visibility.Visible : Visibility.Collapsed;
        }

        if (_selectedWidget == null) return;

        bool prevSuppress = _suppressUiEvents;
        _suppressUiEvents = true;
        try
        {
            if (BtnToggleWidgetVisible != null)
            {
                BtnToggleWidgetVisible.Content = App.Translate(_selectedWidget.IsVisible ? "Ocultar" : "Mostrar");
            }
            if (BtnToggleWidgetLock != null)
            {
                BtnToggleWidgetLock.Content = App.Translate(_selectedWidget.IsLocked ? "Desbloquear" : "Bloquear");
            }

            int metricIdx = Array.FindIndex(MetricCatalog, m => m.Metric == _selectedWidget.Metric);
            CmbMetricType.SelectedIndex = metricIdx >= 0 ? metricIdx : 0;
            CmbDisplayType.SelectedIndex = Math.Clamp((int)_selectedWidget.DisplayType, 0, 5);

            if (PnlCustomTextControls != null)
            {
                PnlCustomTextControls.Visibility = _selectedWidget.Metric == MetricType.CustomText
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }
            if (PnlDimensionControls != null)
            {
                bool isTextOnly = _selectedWidget.DisplayType == WidgetDisplayType.TextOnly;
                PnlDimensionControls.Visibility = isTextOnly ? Visibility.Collapsed : Visibility.Visible;
                if (!isTextOnly && TxtRadiusLabel != null && TxtThicknessLabel != null)
                {
                    bool isCircular = _selectedWidget.DisplayType is WidgetDisplayType.CircularGauge or WidgetDisplayType.DualRingGauge;
                    TxtRadiusLabel.Text = App.Translate(isCircular ? "Raio do anel:" : "Largura:");
                    TxtThicknessLabel.Text = App.Translate(isCircular ? "Espessura do arco:" : "Altura:");
                }
            }

            TxtWidgetLabel.Text = _selectedWidget.Label;
            TxtWidgetUnit.Text = _selectedWidget.Unit;
            TxtWidgetCustomText.Text = _selectedWidget.CustomTextValue;
            TxtWidgetColorHex.Text = _selectedWidget.ColorHex;
            TxtWidgetSecondaryColorHex.Text = _selectedWidget.SecondaryColorHex;
            UpdateColorSwatch(BdPrimaryColorSwatch, _selectedWidget.ColorHex);
            UpdateColorSwatch(BdSecondaryColorSwatch, _selectedWidget.SecondaryColorHex);
            ChkDynamicColor.IsChecked = _selectedWidget.UseDynamicTempColor;

            int fontIdx = Array.FindIndex(FontFamilyCatalog, f =>
                string.Equals(f, _selectedWidget.FontFamily, StringComparison.OrdinalIgnoreCase));
            if (CmbFontFamily != null) CmbFontFamily.SelectedIndex = fontIdx >= 0 ? fontIdx : 0;
            if (ChkWidgetBold != null) ChkWidgetBold.IsChecked = _selectedWidget.IsBold;
            if (ChkWidgetShadow != null) ChkWidgetShadow.IsChecked = _selectedWidget.ShowShadow;

            SliderX.Value = Math.Clamp(_selectedWidget.X, SliderX.Minimum, SliderX.Maximum);
            SliderY.Value = Math.Clamp(_selectedWidget.Y, SliderY.Minimum, SliderY.Maximum);
            TxtInputX.Text = $"{_selectedWidget.X:0}";
            TxtInputY.Text = $"{_selectedWidget.Y:0}";

            SliderRot.Value = Math.Clamp(_selectedWidget.RotationDegrees, SliderRot.Minimum, SliderRot.Maximum);
            TxtInputRot.Text = $"{_selectedWidget.RotationDegrees:0}";

            float scaleVal = _selectedWidget.Scale > 0 ? _selectedWidget.Scale : 1.0f;
            SliderScale.Value = Math.Clamp(scaleVal, SliderScale.Minimum, SliderScale.Maximum);
            TxtValScale.Text = $"{scaleVal:0.00}x";

            SliderFontSize.Value = Math.Clamp(_selectedWidget.FontSize, SliderFontSize.Minimum, SliderFontSize.Maximum);

            bool isGauge = _selectedWidget.DisplayType == WidgetDisplayType.CircularGauge ||
                           _selectedWidget.DisplayType == WidgetDisplayType.DualRingGauge;
            double rawRadius = isGauge ? _selectedWidget.GaugeRadius : _selectedWidget.Width;
            double rawThick = isGauge ? _selectedWidget.GaugeThickness : _selectedWidget.Height;
            SliderRadius.Value = Math.Clamp(rawRadius, SliderRadius.Minimum, SliderRadius.Maximum);
            SliderThickness.Value = Math.Clamp(rawThick, SliderThickness.Minimum, SliderThickness.Maximum);

            TxtValFontSize.Text = $"{_selectedWidget.FontSize:0} pt";
            TxtValRadius.Text = $"{rawRadius:0} px";
            TxtValThickness.Text = $"{rawThick:0} px";

            if (CmbWidgetSelector != null && _theme.Widgets.Contains(_selectedWidget))
            {
                int idx = _theme.Widgets.IndexOf(_selectedWidget);
                if (CmbWidgetSelector.SelectedIndex != idx)
                {
                    CmbWidgetSelector.SelectedIndex = idx;
                }
            }
        }
        finally
        {
            _suppressUiEvents = prevSuppress;
        }
    }

    private void RbPreviewZoom_Checked(object sender, RoutedEventArgs e)
    {
        ApplyPreviewZoomMode();
    }

    private void PreviewViewportScroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        ApplyPreviewZoomMode();
    }

    private void ApplyPreviewZoomMode()
    {
        if (PreviewViewbox == null || _renderer == null) return;

        if (RbZoom100?.IsChecked == true)
        {
            PreviewViewbox.Stretch = System.Windows.Media.Stretch.None;
            PreviewViewbox.Width = double.NaN;
            PreviewViewbox.Height = double.NaN;
            PreviewViewbox.MaxWidth = double.PositiveInfinity;
            PreviewViewbox.MaxHeight = double.PositiveInfinity;
        }
        else if (RbZoom150?.IsChecked == true)
        {
            PreviewViewbox.Stretch = System.Windows.Media.Stretch.Uniform;
            PreviewViewbox.Width = _renderer.OutputWidth * 1.5 + 48;
            PreviewViewbox.Height = _renderer.OutputHeight * 1.5 + 48;
            PreviewViewbox.MaxWidth = double.PositiveInfinity;
            PreviewViewbox.MaxHeight = double.PositiveInfinity;
        }
        else
        {
            PreviewViewbox.Stretch = System.Windows.Media.Stretch.Uniform;
            PreviewViewbox.Width = double.NaN;
            PreviewViewbox.Height = double.NaN;
            PreviewViewbox.MaxWidth = Math.Max(100, PreviewViewportScroll.ActualWidth - 20);
            PreviewViewbox.MaxHeight = Math.Max(100, PreviewViewportScroll.ActualHeight - 20);
        }
    }

    private void CmbVirtualResolution_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || _renderer == null || CmbVirtualResolution == null) return;
        int idx = CmbVirtualResolution.SelectedIndex;
        if (idx < 0 || idx >= VirtualResolutionPresets.Length) return;

        RecordUndoSnapshot();

        if (idx == 0)
        {
            if (_driver.DetectedProfile != null && _driver.DetectedProfile.Width > 0 && _driver.DetectedProfile.Height > 0)
            {
                _renderer.SetDeviceProfile(_driver.DetectedProfile);
            }
            else
            {
                _renderer.SetDeviceProfile(LcdDeviceCatalog.VirtualCanvasProfile);
            }
        }
        else
        {
            var (vw, vh) = VirtualResolutionPresets[idx];
            int wireW = 0;
            int wireH = 0;
            int wirePreRot = 0;

            if (_driver.DetectedProfile is { } hw &&
                ((vw == hw.Width && vh == hw.Height) || (vw == hw.EffectiveWireWidth && vh == hw.EffectiveWireHeight)))
            {
                wireW = hw.EffectiveWireWidth;
                wireH = hw.EffectiveWireHeight;
                wirePreRot = (vw == hw.Width && vh == hw.Height) ? hw.WirePreRotationDegrees : 0;
            }

            var simProfile = new LcdDeviceProfile(
                $"sim-{vw}x{vh}",
                $"Canvas simulado {vw} × {vh}",
                vw,
                vh,
                LcdProtocolFamily.VirtualCanvas,
                _theme.IsBigEndianRgb565 ? LcdPixelByteOrder.BigEndian : LcdPixelByteOrder.LittleEndian,
                WireWidth: wireW,
                WireHeight: wireH,
                WirePreRotationDegrees: wirePreRot);
            _renderer.SetDeviceProfile(simProfile);
        }

        SelectCloudResolution(_renderer.CanvasWidth, _renderer.CanvasHeight);
        ApplyPreviewZoomMode();
        SyncUiFromTheme();
    }

    private void UpdateCanvasCoordinateBounds()
    {
        if (_renderer == null) return;
        int cw = Math.Max(64, _renderer.CanvasWidth);
        int ch = Math.Max(64, _renderer.CanvasHeight);

        if (SliderX != null) SliderX.Maximum = cw + 40;
        if (SliderY != null) SliderY.Maximum = ch + 40;
        if (SliderFontSize != null) SliderFontSize.Maximum = Math.Max(48, Math.Min(cw, ch) / 2);
        if (SliderRadius != null) SliderRadius.Maximum = Math.Max(240, cw);
        if (SliderThickness != null) SliderThickness.Maximum = Math.Max(100, ch);

        if (TxtPositionSectionHeader != null)
        {
            TxtPositionSectionHeader.Text = string.Format(App.Translate("POSIÇÃO FINA ({0} × {1} px)"), cw, ch);
        }
        if (BtnCenterX != null)
        {
            BtnCenterX.Content = App.Translate("Centro");
            BtnCenterX.ToolTip = $"{App.Translate("Centralizar horizontalmente (")}{cw / 2} px)";
        }
        if (BtnCenterY != null)
        {
            BtnCenterY.Content = App.Translate("Centro");
            BtnCenterY.ToolTip = $"{App.Translate("Centralizar verticalmente (")}{ch / 2} px)";
        }
    }

    #endregion

    #region Drag & Drop Direto de Arquivos e Atalhos Globais de Teclado

    private static readonly HashSet<string> SupportedDropExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".gif", ".zt", ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".mkv", ".avi", ".mov", ".webm",
        ".tr", ".lzt", ".otrcc", ".json", ".dc"
    };

    private void Window_PreviewDragOver(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) &&
            e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files &&
            files.Length > 0 &&
            SupportedDropExtensions.Contains(Path.GetExtension(files[0])))
        {
            e.Effects = System.Windows.DragDropEffects.Copy;
            e.Handled = true;
            return;
        }

        e.Effects = System.Windows.DragDropEffects.None;
        e.Handled = true;
    }

    private async void Window_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) ||
            e.Data.GetData(System.Windows.DataFormats.FileDrop) is not string[] files ||
            files.Length == 0)
        {
            return;
        }

        string droppedPath = files[0];
        if (!File.Exists(droppedPath)) return;

        string ext = Path.GetExtension(droppedPath).ToLowerInvariant();
        try
        {
            if (ext == ".json")
            {
                var loaded = LoadOpenTrccThemeJson(droppedPath);
                RecordUndoSnapshot(markDirty: false);
                ApplyThemeInstance(loaded, preserveCurrentRotations: false);
                ClearDirtyState();
            }
            else if (ext == ".otrcc")
            {
                var loaded = LoadOpenTrccThemePackage(droppedPath);
                RecordUndoSnapshot(markDirty: false);
                ApplyThemeInstance(loaded, preserveCurrentRotations: false);
                ClearDirtyState();
            }
            else if (ext is ".tr" or ".lzt")
            {
                string importDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Open-TRCC", "ImportedThemes", Path.GetFileNameWithoutExtension(droppedPath));
                var imported = TrccBinaryFormats.ImportTrPackage(droppedPath, importDir);
                if (imported != null)
                {
                    RecordUndoSnapshot();
                    ApplyThemeInstance(imported, preserveCurrentRotations: false);
                }
            }
            else if (ext == ".dc")
            {
                var loaded = TrccBinaryFormats.LoadFromTrccConfigDc(droppedPath);
                if (loaded != null)
                {
                    RecordUndoSnapshot();
                    ApplyThemeInstance(loaded, preserveCurrentRotations: false);
                }
            }
            else if (SupportedDropExtensions.Contains(ext))
            {
                RecordUndoSnapshot();
                _theme.BackgroundMediaFile = droppedPath;
                _theme.BackgroundStyle = BackgroundStylePreset.CustomMediaOrSolid;
                TxtMediaFilePath.Text = droppedPath;
                _suppressUiEvents = true;
                CmbBackgroundStyle.SelectedIndex = 0;
                _suppressUiEvents = false;
                await ReloadVideoOrMediaAsync();
                RefreshPreviewImmediate();
            }
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"{App.Translate("Não foi possível abrir o arquivo solto:")}\n{App.Translate(ex.Message)}", App.Translate("Arquivo"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
        bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;

        if (ctrl && e.Key == Key.Z && Keyboard.FocusedElement is not System.Windows.Controls.TextBox)
        {
            PerformUndo();
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.Y && Keyboard.FocusedElement is not System.Windows.Controls.TextBox)
        {
            PerformRedo();
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.S)
        {
            BtnSaveTheme_Click(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }

        if (Keyboard.FocusedElement is System.Windows.Controls.TextBox
            or System.Windows.Controls.ComboBox
            or System.Windows.Controls.Slider)
        {
            return;
        }

        if (ctrl && e.Key == Key.C && _selectedWidget != null)
        {
            _copiedWidgetClipboard = _selectedWidget.Clone();
            ShowToast(App.Translate("Elemento copiado (Ctrl+V para colar)."));
            e.Handled = true;
            return;
        }

        if (ctrl && e.Key == Key.V && _copiedWidgetClipboard != null)
        {
            RecordUndoSnapshot();
            var pasted = _copiedWidgetClipboard.Clone();
            pasted.X = Math.Clamp(pasted.X + 10f, -40f, _renderer.CanvasWidth + 40f);
            pasted.Y = Math.Clamp(pasted.Y + 10f, -40f, _renderer.CanvasHeight + 40f);
            _theme.Widgets.Add(pasted);
            _selectedWidget = pasted;
            _renderer.SelectedWidgetId = pasted.Id;
            RefreshWidgetList();
            RefreshPreviewImmediate();
            e.Handled = true;
            return;
        }

        if (_selectedWidget == null) return;

        if (ctrl && e.Key == Key.D)
        {
            BtnDuplicateWidget_Click(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Delete)
        {
            BtnDeleteWidget_Click(this, new RoutedEventArgs());
            e.Handled = true;
            return;
        }

        if (!_selectedWidget.IsLocked &&
            e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            RecordUndoSnapshot();
            float step = shift ? 5f : 1f;
            switch (e.Key)
            {
                case Key.Left: _selectedWidget.X -= step; break;
                case Key.Right: _selectedWidget.X += step; break;
                case Key.Up: _selectedWidget.Y -= step; break;
                case Key.Down: _selectedWidget.Y += step; break;
            }

            _selectedWidget.X = Math.Clamp(_selectedWidget.X, -40f, _renderer.CanvasWidth + 40f);
            _selectedWidget.Y = Math.Clamp(_selectedWidget.Y, -40f, _renderer.CanvasHeight + 40f);
            UpdateWidgetControlValues();
            LstWidgets.Items.Refresh();
            RefreshPreviewImmediate();
            e.Handled = true;
        }
    }

    #endregion

    #region Status de Conexão, Ultrawide Window e Loop de Renderização

    private bool PresentUltrawideFrameOnUiThread(byte[] bgraPixels, int width, int height, LcdMonitorRect monitorBounds)
    {
        lock (_ultrawideFrameSync)
        {
            if (_ultrawideDispatchPending)
            {
                return false;
            }

            int byteCount = checked(width * height * 4);
            if (_pendingUltrawideFrame == null || _pendingUltrawideFrame.Length != byteCount)
            {
                _pendingUltrawideFrame = new byte[byteCount];
            }

            Buffer.BlockCopy(bgraPixels, 0, _pendingUltrawideFrame, 0, byteCount);
            _pendingUltrawideWidth = width;
            _pendingUltrawideHeight = height;
            _pendingUltrawideBounds = monitorBounds;
            _ultrawideDispatchPending = true;
        }

        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            lock (_ultrawideFrameSync)
            {
                _ultrawideDispatchPending = false;
            }
            return false;
        }

        try
        {
            _ = Dispatcher.BeginInvoke(new Action(() =>
            {
                lock (_ultrawideFrameSync)
                {
                    try
                    {
                        if (_isClosingExplicit || _driver.Mode != LcdDriverMode.UltrawideMonitor || !_driver.IsRunning)
                        {
                            CloseUltrawideWindowOnUiThread();
                            return;
                        }

                        if (_ultrawideWindow == null || _ultrawideWindow.IsClosed)
                        {
                            _ultrawideWindow = new UltrawideDisplayWindow();
                            _ultrawideWindow.Closed += (_, _) => _ultrawideWindow = null;
                        }

                        _ultrawideWindow.PresentFrame(
                            _pendingUltrawideFrame!,
                            _pendingUltrawideWidth,
                            _pendingUltrawideHeight,
                            _pendingUltrawideBounds);
                    }
                    finally
                    {
                        _ultrawideDispatchPending = false;
                    }
                }
            }));
            return true;
        }
        catch (InvalidOperationException)
        {
            lock (_ultrawideFrameSync)
            {
                _ultrawideDispatchPending = false;
            }
            return false;
        }
    }

    private void CloseUltrawideWindowOnUiThread()
    {
        if (_ultrawideWindow != null)
        {
            try { _ultrawideWindow.Close(); } catch { }
            _ultrawideWindow = null;
        }
    }

    private void UpdateHeaderBadges()
    {
        if (TxtHeaderFpsBadge != null)
        {
            TxtHeaderFpsBadge.Text = $"{_theme.Fps} FPS{App.Translate(" • Brilho ")}{_theme.Brightness}%";
        }
        if (TxtHeaderDriverBadge != null && _driver != null)
        {
            TxtHeaderDriverBadge.Text = _startupDriverError != null
                ? App.Translate("Display não conectado")
                : _driver.IsRunning
                ? _driver.StatusSummary
                : $"{App.Translate("Prévia Local • ")}{_renderer.CanvasWidth}×{_renderer.CanvasHeight}";
        }
        UpdateOverviewDeviceStatus();
    }

    private void ApplyDetectedDriverProfile()
    {
        if (_driver.Mode != LcdDriverMode.UltrawideMonitor)
        {
            CloseUltrawideWindowOnUiThread();
        }

        // Respeita simulação manual se o usuário escolheu explicitamente outra resolução na barra de prévia
        if (CmbVirtualResolution != null && CmbVirtualResolution.SelectedIndex > 0)
        {
            UpdateCanvasCoordinateBounds();
            return;
        }

        if (_driver.DetectedProfile == null || _driver.DetectedProfile.Width <= 0 || _driver.DetectedProfile.Height <= 0)
        {
            UpdateCanvasCoordinateBounds();
            return;
        }

        _renderer.SetDeviceProfile(_driver.DetectedProfile);
        SelectCloudResolution(_renderer.CanvasWidth, _renderer.CanvasHeight);
        ApplyPreviewZoomMode();
        SyncUiFromTheme();
    }

    private void UpdateOverviewDeviceStatus()
    {
        if (TxtOverviewDeviceStatus == null || _driver == null) return;

        var diag = _driver.GetDiagnostics();
        var stateBrush = diag.ConnectionState switch
        {
            LcdConnectionState.Streaming or LcdConnectionState.TransportReady =>
                diag.IsTransmissionPaused ? BrushTempWarn : BrushStateReady,
            LcdConnectionState.DeviceDetected or LcdConnectionState.HandshakeVerified or LcdConnectionState.UnsupportedVariant =>
                BrushTempWarn,
            LcdConnectionState.Faulted => BrushTempAlert,
            _ => BrushStateIdle
        };

        OverviewStatusDot.Fill = stateBrush;
        if (HeaderStatusDot != null)
        {
            HeaderStatusDot.Fill = stateBrush;
        }

        string pauseLabel = App.Translate(diag.IsTransmissionPaused ? "Retomar USB" : "Pausar USB");
        if (BtnOverviewPauseResume != null)
        {
            BtnOverviewPauseResume.Content = pauseLabel;
            BtnOverviewPauseResume.IsEnabled = _driver.IsRunning;
        }
        if (BtnToggleUsbPause != null)
        {
            BtnToggleUsbPause.Content = diag.IsTransmissionPaused
                ? App.Translate("Retomar Envio ao Hardware")
                : App.Translate("Pausar Envio ao Hardware");
        }

        switch (diag.ConnectionState)
        {
            case LcdConnectionState.Streaming:
                TxtOverviewDeviceStatus.Text = diag.IsTransmissionPaused
                    ? App.Translate("Envio pausado • ") + diag.ProfileName
                    : App.Translate("Transmitindo ao vivo • ") + diag.ProfileName;
                TxtOverviewDeviceDetail.Text = $"{diag.StatusSummary} • {diag.FramesSent:N0} {App.Translate("quadros enviados ao display.")}";
                break;

            case LcdConnectionState.TransportReady:
                TxtOverviewDeviceStatus.Text = App.Translate("Display identificado e pronto • ") + diag.ProfileName;
                TxtOverviewDeviceDetail.Text = diag.StatusSummary;
                break;

            case LcdConnectionState.UnsupportedVariant:
                TxtOverviewDeviceStatus.Text = App.Translate("Dispositivo detectado com bloqueio preventivo");
                TxtOverviewDeviceDetail.Text = diag.LastError ?? diag.StatusSummary;
                break;

            case LcdConnectionState.DeviceDetected:
            case LcdConnectionState.HandshakeVerified:
                TxtOverviewDeviceStatus.Text = App.Translate("Verificando comunicação com o display…");
                TxtOverviewDeviceDetail.Text = App.Translate("O driver iniciou e aguarda confirmação do modelo pelo cabo USB.");
                break;

            case LcdConnectionState.Faulted:
                TxtOverviewDeviceStatus.Text = App.Translate("Falha de comunicação com o display");
                TxtOverviewDeviceDetail.Text = diag.LastError ?? App.Translate("Verifique o cabo USB e clique em Reconectar Display USB.");
                break;

            default:
                TxtOverviewDeviceStatus.Text = App.Translate("Modo de criação local (nenhum display USB ativo)");
                TxtOverviewDeviceDetail.Text = App.Translate("Você pode criar, pré-visualizar e salvar temas normalmente. Ao conectar o USB, o envio iniciará sozinho.");
                break;
        }

        if (TxtBenchDiagnosticsLive != null)
        {
            string monitorInfo = diag.SecondaryMonitorBounds is { } rect ? $" | Monitor: {rect}" : "";
            string errInfo = !string.IsNullOrWhiteSpace(diag.LastError) ? $"\nAviso: {diag.LastError}" : "";
            TxtBenchDiagnosticsLive.Text =
                $"Estado: {diag.ConnectionState} ({diag.DriverModeName}) | ID: {diag.FormattedVidPid} | {diag.FormattedPmSub}\n" +
                $"Perfil: {diag.ProfileName} ({diag.ActiveWidth}×{diag.ActiveHeight}){monitorInfo} | Enviados: {diag.FramesSent:N0} | Descartados: {diag.DroppedFrames:N0}{errInfo}";
        }
    }

    private void InitializeSystemTray()
    {
        System.Drawing.Icon trayIcon = System.Drawing.SystemIcons.Application;
        try
        {
            string icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app_icon.ico");
            if (File.Exists(icoPath))
            {
                trayIcon = new System.Drawing.Icon(icoPath);
            }
        }
        catch { }

        _notifyIcon = new System.Windows.Forms.NotifyIcon
        {
            Icon = trayIcon,
            Visible = true,
            Text = App.Translate("Open-TRCC • Thermalright LCD Studio")
        };

        UpdateTrayMenu();
        _notifyIcon.DoubleClick += (_, _) => ShowAndRestore();
    }

    private void UpdateTrayMenu()
    {
        if (_notifyIcon == null) return;
        var contextMenu = new System.Windows.Forms.ContextMenuStrip();
        contextMenu.Items.Add(App.Translate("Abrir Open-TRCC"), null, (_, _) => ShowAndRestore());
        contextMenu.Items.Add(App.Translate("Girar conteúdo 90°"), null, (_, _) => CycleRotation());
        contextMenu.Items.Add(App.Translate("Próximo Tema Pronto"), null, (_, _) => AdvanceCarouselTheme());
        contextMenu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        contextMenu.Items.Add(App.Translate("Sair do Open-TRCC"), null, (_, _) => ExitApplication());

        _notifyIcon.ContextMenuStrip = contextMenu;
        _notifyIcon.Text = App.Translate("Open-TRCC • Thermalright LCD Studio");
    }

    private void LoadApplicationVisuals()
    {
        try
        {
            string baseDir = AppContext.BaseDirectory;
            string logoPath = Path.Combine(baseDir, "Assets", "app_logo.png");

            if (File.Exists(logoPath) && ImgHeaderLogo.Source == null)
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(logoPath, UriKind.Absolute);
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
                ImgHeaderLogo.Source = bmp;
            }
        }
        catch { }
    }

    internal void ShowAndRestore()
    {
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
        try
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero) SetForegroundWindow(hwnd);
        }
        catch { }
        _isWindowActiveForPreview = true;
        RefreshPreviewImmediate();
    }

    internal void PrepareForWindowsSessionEnding()
    {
        _isClosingExplicit = true;
        FlushLastSessionThemeSave();
    }

    private void CycleRotation()
    {
        float nextAngle = (_theme.GetEffectiveImageRotationDegrees() + 90f) % 360f;
        _theme.SetEffectiveImageRotationDegrees(nextAngle);
        MarkDirty();
        if (Dispatcher.CheckAccess())
        {
            SyncUiFromTheme();
        }
        else
        {
            _ = Dispatcher.BeginInvoke(new Action(SyncUiFromTheme));
        }
    }

    private void AdvanceCarouselTheme()
    {
        _carouselIndex = (_carouselIndex + 1) % _builtInPresets.Count;
        ApplyThemeInstance(_builtInPresets[_carouselIndex], preserveCurrentRotations: true);
    }

    private void ApplyThemeInstance(ThemeConfig newTheme, bool preserveCurrentRotations = false)
    {
        float prevDisplayAngle = _theme.DisplayChassisRotationDegrees;
        float prevImageAngle = _theme.GetEffectiveImageRotationDegrees();
        int prevBrightness = _theme.Brightness;
        bool prevBigEndian = _theme.IsBigEndianRgb565;

        lock (_renderer.RenderLock)
        {
            _theme = newTheme.Clone();
            if (preserveCurrentRotations)
            {
                _theme.DisplayChassisRotationDegrees = prevDisplayAngle;
                _theme.SetEffectiveImageRotationDegrees(prevImageAngle);
            }
            if (preserveCurrentRotations)
            {
                _theme.Brightness = prevBrightness;
            }
            _theme.IsBigEndianRgb565 = prevBigEndian || (_driver?.DetectedProfile?.IsBigEndianRgb565 ?? false);
            _renderer.SetTheme(_theme);
            _selectedWidget = _theme.Widgets.Count > 0 ? _theme.Widgets[0] : null;
            _renderer.SelectedWidgetId = _selectedWidget?.Id;
        }

        if (Dispatcher.CheckAccess())
        {
            SyncUiFromTheme();
        }
        else
        {
            _ = Dispatcher.BeginInvoke(new Action(SyncUiFromTheme));
        }

        QueueLastSessionThemeSave();
    }

    private void UpdatePreviewImage(byte[] previewPixels)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => UpdatePreviewImage(previewPixels)));
            return;
        }

        try
        {
            int previewWidth = _renderer.OutputWidth;
            int previewHeight = _renderer.OutputHeight;
            if (previewPixels.Length < previewWidth * previewHeight * 4)
            {
                return;
            }

            TxtPreviewResolution.Text = $"{_renderer.CanvasWidth} × {_renderer.CanvasHeight} px";
            if (LcdPreviewImage.Width != previewWidth || LcdPreviewImage.Height != previewHeight)
            {
                LcdPreviewImage.Width = previewWidth;
                LcdPreviewImage.Height = previewHeight;
            }

            if (_previewWriteableBitmap == null ||
                _previewWriteableBitmap.PixelWidth != previewWidth ||
                _previewWriteableBitmap.PixelHeight != previewHeight)
            {
                _previewWriteableBitmap = new WriteableBitmap(
                    previewWidth,
                    previewHeight,
                    96, 96,
                    System.Windows.Media.PixelFormats.Bgra32,
                    null);
                LcdPreviewImage.Source = _previewWriteableBitmap;
            }

            _previewWriteableBitmap.WritePixels(
                new Int32Rect(0, 0, previewWidth, previewHeight),
                previewPixels,
                previewWidth * 4,
                0);
        }
        catch { }
    }

    private void RefreshPreviewImmediate()
    {
        try
        {
            var metrics = _telemetry?.CurrentMetrics ?? new HardwareMetrics();
            _ = _renderer.RenderFrame(metrics, includePreview: true, advanceAnimation: false);
            byte[] previewPixels = _renderer.GetPreviewBgraBytes();
            UpdatePreviewImage(previewPixels);
        }
        catch { }
    }

    private async Task RenderingLoopAsync()
    {
        var token = _renderCts.Token;
        string logDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Open-TRCC");
        string logPath = Path.Combine(logDir, "render_loop.log");
        try
        {
            Directory.CreateDirectory(logDir);
            File.WriteAllText(logPath, $"[{DateTime.Now:O}] RenderingLoopAsync started.\n");
        }
        catch { }

        while (!token.IsCancellationRequested)
        {
            int frameIntervalMs = 1000 / Math.Clamp(_theme.Fps, 10, 60);
            try
            {
                if (_isCarouselEnabled && (DateTime.UtcNow - _lastCarouselSwitch).TotalSeconds >= _carouselIntervalSeconds)
                {
                    _lastCarouselSwitch = DateTime.UtcNow;
                    AdvanceCarouselTheme();
                }

                var metrics = _telemetry.CurrentMetrics;
                bool renderPreview = _isWindowActiveForPreview && !_isDisplaySleepingBySessionLock;
                byte[] rgb565 = _renderer.RenderFrame(metrics, includePreview: renderPreview, advanceAnimation: true);

                if (_driver.IsRunning && !_driver.IsTransmissionPaused && !_isDisplaySleepingBySessionLock)
                {
                    if (_driver.Mode == LcdDriverMode.HighResolutionHid && _driver.DetectedProfile is { } hidProfile)
                    {
                        if (hidProfile.HidFrameEncoding == LcdHidFrameEncoding.Rgb565BigEndian)
                        {
                            _driver.SendHighResolutionRgb565Frame(rgb565);
                        }
                        else
                        {
                            byte[] jpeg = _renderer.RenderJpegFrame(hidProfile.MaxJpegBytes);
                            _driver.SendHighResolutionJpegFrame(jpeg);
                        }
                    }
                    else if (_driver.Mode == LcdDriverMode.UltrawideMonitor)
                    {
                        byte[] bgra = _renderer.GetPhysicalBgraBytes();
                        _driver.SendUltrawideBgraFrame(bgra, _renderer.WireWidth, _renderer.WireHeight);
                    }
                    else
                    {
                        _driver.SendFrame(rgb565);
                    }
                }

                if ((DateTime.UtcNow - _lastOverviewStatusRefresh).TotalSeconds >= 1)
                {
                    _lastOverviewStatusRefresh = DateTime.UtcNow;
                    if (_driver.DetectedProfile != null &&
                        _driver.DetectedProfile.Width > 0 &&
                        _driver.DetectedProfile.Height > 0 &&
                        (_renderer.OutputWidth != _driver.DetectedProfile.Width ||
                         _renderer.OutputHeight != _driver.DetectedProfile.Height ||
                         _renderer.WireWidth != _driver.DetectedProfile.EffectiveWireWidth ||
                         _renderer.WireHeight != _driver.DetectedProfile.EffectiveWireHeight ||
                         _renderer.WirePreRotationDegrees != _driver.DetectedProfile.WirePreRotationDegrees))
                    {
                        _ = Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (CmbVirtualResolution == null || CmbVirtualResolution.SelectedIndex == 0)
                            {
                                ApplyDetectedDriverProfile();
                            }
                        }));
                    }

                    long nowTick = Environment.TickCount64;
                    if (!_offlinePreviewOnly &&
                        !_driver.IsTransmissionPaused &&
                        !_isDisplaySleepingBySessionLock &&
                        !_driver.IsRunning &&
                        nowTick - _lastAutoReconnectTickMs >= 6000)
                    {
                        _lastAutoReconnectTickMs = nowTick;
                        StartDeviceServices(isSilentAutoRetry: true);
                    }

                    if (_isWindowActiveForPreview)
                    {
                        _ = Dispatcher.BeginInvoke(new Action(() =>
                        {
                            UpdateOverviewDeviceStatus();
                            if (BdSensorAdminNotice != null)
                            {
                                BdSensorAdminNotice.Visibility =
                                    _telemetry.RequiresElevationForThermalSensors && !LcdDriver.IsRunningAsAdmin()
                                        ? Visibility.Visible
                                        : Visibility.Collapsed;
                            }
                        }));
                    }
                }

                if (_isWindowActiveForPreview)
                {
                    byte[] previewPixels = _renderer.GetPreviewBgraBytes();
                    _ = Dispatcher.BeginInvoke(new Action(() =>
                    {
                        UpdatePreviewImage(previewPixels);
                        TxtCpuLive.Text = $"{metrics.CpuTemperature:0.#} °C • {metrics.CpuUsage:0}%";
                        TxtCpuLive.Foreground = metrics.CpuTemperature >= 80f ? BrushTempAlert : (metrics.CpuTemperature >= 70f ? BrushTempWarn : BrushTextNeutral);
                        bool needAdminSensors = _telemetry.RequiresElevationForThermalSensors && !LcdDriver.IsRunningAsAdmin();
                        if (needAdminSensors)
                        {
                            TxtCpuSubLive.Text = App.Translate("🔒 Clique p/ ativar °C e W (Admin)");
                            TxtCpuSubLive.Foreground = BrushTempWarn;
                            if (BdCpuLiveCard != null) BdCpuLiveCard.Cursor = System.Windows.Input.Cursors.Hand;
                        }
                        else
                        {
                            TxtCpuSubLive.Text = $"{metrics.CpuClockMhz:0} MHz • {metrics.CpuPowerWatts:0.#} W";
                            TxtCpuSubLive.Foreground = CreateFrozenBrush(0xB0, 0xBE, 0xD0);
                            if (BdCpuLiveCard != null) BdCpuLiveCard.Cursor = System.Windows.Input.Cursors.Arrow;
                        }

                        TxtGpuLive.Text = $"{metrics.GpuTemperature:0.#} °C • {metrics.GpuUsage:0}%";
                        TxtGpuLive.Foreground = metrics.GpuTemperature >= 82f ? BrushTempAlert : (metrics.GpuTemperature >= 72f ? BrushTempWarn : BrushTextNeutral);
                        TxtGpuSubLive.Text = $"{metrics.GpuClockMhz:0} MHz • {metrics.GpuPowerWatts:0.#} W";

                        TxtRamLive.Text = $"{metrics.RamUsagePercent:0}% ({metrics.RamUsedGb:0.1} GB)";
                        TxtDiskLive.Text = $"SSD: {metrics.DiskTemperature:0.#} °C • {metrics.DiskReadMbPerSec + metrics.DiskWriteMbPerSec:0.1} MB/s";
                        TxtNetLive.Text = $"↓ {metrics.NetDownloadKbPerSec:0} KB/s • ↑ {metrics.NetUploadKbPerSec:0} KB/s";
                        TxtFramesSentLive.Text = $"{App.Translate("Quadros enviados:")} {_driver.FramesSentCount:N0}";
                        TxtHeaderDriverBadge.Text = _driver.IsRunning
                            ? _driver.StatusSummary
                            : $"{App.Translate("Prévia Local • ")}{_renderer.CanvasWidth}×{_renderer.CanvasHeight}";
                    }));
                }
            }
            catch (Exception ex)
            {
                try { File.AppendAllText(logPath, $"[{DateTime.Now:O}] Render loop error: {ex}\n"); } catch { }
            }

            try
            {
                await Task.Delay(frameIntervalMs, token);
            }
            catch (TaskCanceledException)
            {
                break;
            }
        }
    }

    #endregion

    #region Interação Direta no Preview (Mover, Redimensionar Pelas Alças, Girar Pela Bolinha & Scroll)

    private System.Windows.Point GetCanvasPosition(System.Windows.Point previewPosition)
    {
        double width = Math.Max(1, LcdPreviewImage.ActualWidth);
        double height = Math.Max(1, LcdPreviewImage.ActualHeight);
        float physX = (float)(previewPosition.X * _renderer.OutputWidth / width);
        float physY = (float)(previewPosition.Y * _renderer.OutputHeight / height);
        var (cx, cy) = _renderer.MapPhysicalToCanvas(physX, physY);
        return new System.Windows.Point(cx, cy);
    }

    private void BeginGizmoInteraction(TelemetryWidgetConfig widget, WidgetGizmoHandle handle, float canvasX, float canvasY)
    {
        _selectedWidget = widget;
        _renderer.SelectedWidgetId = widget.Id;
        _activeGizmoHandle = handle;
        _gestureUndoCaptured = false;
        _dragStartCanvas = new System.Windows.Point(canvasX, canvasY);
        _dragStartWidgetX = widget.X;
        _dragStartWidgetY = widget.Y;
        _dragStartWidgetScale = widget.Scale > 0 ? widget.Scale : 1.0f;
        _dragStartGaugeRadius = widget.GaugeRadius;
        _dragStartFontSize = widget.FontSize > 0 ? widget.FontSize : 15f;

        float dx = canvasX - widget.X;
        float dy = canvasY - widget.Y;
        _dragStartDistFromCenter = MathF.Max(8f, MathF.Sqrt(dx * dx + dy * dy));

        var (lx, ly) = LcdRenderer.MapCanvasToWidgetLocal(widget, canvasX, canvasY);
        _dragStartLocalAbsX = MathF.Max(6f, MathF.Abs(lx));
        _dragStartLocalAbsY = MathF.Max(6f, MathF.Abs(ly));

        LcdPreviewImage.CaptureMouse();

        _suppressUiEvents = true;
        LstWidgets.SelectedItem = widget;
        if (RightInspectorTabs != null && RightInspectorTabs.SelectedIndex != 0)
        {
            RightInspectorTabs.SelectedIndex = 0;
        }
        _suppressUiEvents = false;
        UpdateWidgetControlValues();
        RefreshPreviewImmediate();
    }

    private System.Windows.Input.Cursor ResolveGizmoCursor(WidgetGizmoHandle handle)
    {
        if (handle == WidgetGizmoHandle.RotateKnob)
        {
            return System.Windows.Input.Cursors.Hand;
        }
        if (handle == WidgetGizmoHandle.BodyMove)
        {
            return System.Windows.Input.Cursors.SizeAll;
        }
        if (handle == WidgetGizmoHandle.None)
        {
            return System.Windows.Input.Cursors.Arrow;
        }

        float totalAngle = (_theme.DisplayChassisRotationDegrees +
                            _theme.GetEffectiveImageRotationDegrees() +
                            (_selectedWidget?.RotationDegrees ?? 0f)) % 360f;
        if (totalAngle < 0) totalAngle += 360f;

        float baseAxis = handle switch
        {
            WidgetGizmoHandle.Left or WidgetGizmoHandle.Right => 0f,
            WidgetGizmoHandle.TopLeft or WidgetGizmoHandle.BottomRight => 45f,
            WidgetGizmoHandle.Top or WidgetGizmoHandle.Bottom => 90f,
            WidgetGizmoHandle.TopRight or WidgetGizmoHandle.BottomLeft => 135f,
            _ => 0f
        };

        float effective = (baseAxis + totalAngle) % 180f;
        return effective switch
        {
            >= 22.5f and < 67.5f => System.Windows.Input.Cursors.SizeNWSE,
            >= 67.5f and < 112.5f => System.Windows.Input.Cursors.SizeNS,
            >= 112.5f and < 157.5f => System.Windows.Input.Cursors.SizeNESW,
            _ => System.Windows.Input.Cursors.SizeWE
        };
    }

    private void LcdPreviewImage_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var pos = e.GetPosition(LcdPreviewImage);
        var canvasPos = GetCanvasPosition(pos);
        float canvasX = (float)canvasPos.X;
        float canvasY = (float)canvasPos.Y;

        if (e.ClickCount == 2 && _selectedWidget != null && !_selectedWidget.IsLocked)
        {
            RecordUndoSnapshot();
            _selectedWidget.X = Math.Clamp(canvasX, -40f, _renderer.CanvasWidth + 40f);
            _selectedWidget.Y = Math.Clamp(canvasY, -40f, _renderer.CanvasHeight + 40f);
            UpdateWidgetControlValues();
            LstWidgets.Items.Refresh();
            RefreshPreviewImmediate();
            return;
        }

        // 1. Prioriza alças de redimensionamento e bolinha de rotação do elemento já selecionado
        if (_selectedWidget != null && !_selectedWidget.IsLocked && _selectedWidget.IsVisible)
        {
            var gizmoHit = _renderer.HitTestSelectedGizmo(canvasX, canvasY);
            if (gizmoHit != WidgetGizmoHandle.None)
            {
                BeginGizmoInteraction(_selectedWidget, gizmoHit, canvasX, canvasY);
                LcdPreviewImage.Cursor = ResolveGizmoCursor(gizmoHit);
                return;
            }
        }

        // 2. Testa clique sobre qualquer outro widget visível e desbloqueado
        var hit = _renderer.HitTestWidget(canvasX, canvasY);
        if (hit != null)
        {
            BeginGizmoInteraction(hit, WidgetGizmoHandle.BodyMove, canvasX, canvasY);
            LcdPreviewImage.Cursor = System.Windows.Input.Cursors.SizeAll;
            return;
        }

        // 3. Clique no fundo vazio desmarca a caixa de seleção para visualizar limpo
        _activeGizmoHandle = WidgetGizmoHandle.None;
        _selectedWidget = null;
        _renderer.SelectedWidgetId = null;
        _suppressUiEvents = true;
        LstWidgets.SelectedItem = null;
        _suppressUiEvents = false;
        UpdateWidgetControlValues();
        LcdPreviewImage.Cursor = System.Windows.Input.Cursors.Arrow;
        RefreshPreviewImmediate();
    }

    private void LcdPreviewImage_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var pos = e.GetPosition(LcdPreviewImage);
        var canvasPos = GetCanvasPosition(pos);
        float canvasX = (float)canvasPos.X;
        float canvasY = (float)canvasPos.Y;

        var hit = _renderer.HitTestWidget(canvasX, canvasY);
        if (hit != null)
        {
            _selectedWidget = hit;
            _renderer.SelectedWidgetId = hit.Id;
            _isRotatingWidget = !hit.IsLocked;
            _gestureUndoCaptured = false;
            if (_isRotatingWidget)
            {
                LcdPreviewImage.CaptureMouse();
            }

            _suppressUiEvents = true;
            LstWidgets.SelectedItem = hit;
            _suppressUiEvents = false;
            UpdateWidgetControlValues();
            RefreshPreviewImmediate();
        }
        else if (_selectedWidget != null && !_selectedWidget.IsLocked && _selectedWidget.IsVisible)
        {
            _isRotatingWidget = true;
            _gestureUndoCaptured = false;
            LcdPreviewImage.CaptureMouse();
        }
    }

    private void LcdPreviewImage_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        var pos = e.GetPosition(LcdPreviewImage);
        var canvasPos = GetCanvasPosition(pos);
        float canvasX = (float)canvasPos.X;
        float canvasY = (float)canvasPos.Y;
        TxtCursorCoords.Text = $"X: {Math.Clamp(canvasX, 0, _renderer.CanvasWidth):0} | Y: {Math.Clamp(canvasY, 0, _renderer.CanvasHeight):0}";

        if (_activeGizmoHandle != WidgetGizmoHandle.None &&
            _selectedWidget != null &&
            !_selectedWidget.IsLocked &&
            e.LeftButton == MouseButtonState.Pressed)
        {
            if (!_gestureUndoCaptured)
            {
                RecordUndoSnapshot();
                _gestureUndoCaptured = true;
            }

            bool shiftHeld = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
            float maxDim = Math.Max(240f, Math.Max(_renderer.CanvasWidth, _renderer.CanvasHeight));
            float curScale = _selectedWidget.Scale > 0 ? _selectedWidget.Scale : 1.0f;

            switch (_activeGizmoHandle)
            {
                case WidgetGizmoHandle.BodyMove:
                {
                    float dx = (float)(canvasPos.X - _dragStartCanvas.X);
                    float dy = (float)(canvasPos.Y - _dragStartCanvas.Y);
                    float newX = _dragStartWidgetX + dx;
                    float newY = _dragStartWidgetY + dy;

                    if (!shiftHeld)
                    {
                        float centerX = _renderer.CanvasWidth / 2f;
                        float centerY = _renderer.CanvasHeight / 2f;
                        float? snapX = MathF.Abs(newX - centerX) <= 4f ? centerX : null;
                        float? snapY = MathF.Abs(newY - centerY) <= 4f ? centerY : null;

                        if (!snapX.HasValue || !snapY.HasValue)
                        {
                            for (int i = 0; i < _theme.Widgets.Count; i++)
                            {
                                var other = _theme.Widgets[i];
                                if (other == _selectedWidget || !other.IsVisible) continue;
                                if (!snapX.HasValue && MathF.Abs(newX - other.X) <= 3f) snapX = other.X;
                                if (!snapY.HasValue && MathF.Abs(newY - other.Y) <= 3f) snapY = other.Y;
                            }
                        }

                        if (snapX.HasValue)
                        {
                            newX = snapX.Value;
                            _renderer.SnapGuideVerticalCanvasX = snapX.Value;
                        }
                        else
                        {
                            _renderer.SnapGuideVerticalCanvasX = null;
                            if (ChkSnapGrid.IsChecked == true) newX = MathF.Round(newX / 5f) * 5f;
                        }

                        if (snapY.HasValue)
                        {
                            newY = snapY.Value;
                            _renderer.SnapGuideHorizontalCanvasY = snapY.Value;
                        }
                        else
                        {
                            _renderer.SnapGuideHorizontalCanvasY = null;
                            if (ChkSnapGrid.IsChecked == true) newY = MathF.Round(newY / 5f) * 5f;
                        }
                    }
                    else
                    {
                        _renderer.SnapGuideVerticalCanvasX = null;
                        _renderer.SnapGuideHorizontalCanvasY = null;
                    }

                    _selectedWidget.X = Math.Clamp(newX, -40f, _renderer.CanvasWidth + 40f);
                    _selectedWidget.Y = Math.Clamp(newY, -40f, _renderer.CanvasHeight + 40f);
                    LstWidgets.Items.Refresh();
                    break;
                }

                case WidgetGizmoHandle.RotateKnob:
                {
                    float dx = canvasX - _selectedWidget.X;
                    float dy = canvasY - _selectedWidget.Y;
                    float angle = MathF.Atan2(dy, dx) * 180f / MathF.PI;
                    angle = (angle + 450f) % 360f;
                    if (shiftHeld)
                    {
                        angle = MathF.Round(angle / 15f) * 15f;
                    }
                    _selectedWidget.RotationDegrees = MathF.Round(angle) % 360f;
                    break;
                }

                case WidgetGizmoHandle.TopLeft:
                case WidgetGizmoHandle.TopRight:
                case WidgetGizmoHandle.BottomLeft:
                case WidgetGizmoHandle.BottomRight:
                {
                    float dx = canvasX - _selectedWidget.X;
                    float dy = canvasY - _selectedWidget.Y;
                    float dist = MathF.Max(6f, MathF.Sqrt(dx * dx + dy * dy));
                    float ratio = dist / _dragStartDistFromCenter;
                    _selectedWidget.Scale = Math.Clamp(_dragStartWidgetScale * ratio, 0.30f, 3.50f);
                    break;
                }

                case WidgetGizmoHandle.Left:
                case WidgetGizmoHandle.Right:
                {
                    var (lx, _) = LcdRenderer.MapCanvasToWidgetLocal(_selectedWidget, canvasX, canvasY);
                    float absLx = MathF.Max(8f, MathF.Abs(lx));
                    if (_selectedWidget.DisplayType is WidgetDisplayType.CircularGauge or WidgetDisplayType.DualRingGauge)
                    {
                        _selectedWidget.GaugeRadius = Math.Clamp(absLx / curScale, 16f, maxDim * 0.8f);
                    }
                    else if (_selectedWidget.DisplayType is WidgetDisplayType.BarMeter or WidgetDisplayType.MiniSparkline or WidgetDisplayType.DigitalCard)
                    {
                        _selectedWidget.Width = Math.Clamp((absLx * 2f) / curScale, 36f, maxDim * 1.2f);
                    }
                    else
                    {
                        float ratio = absLx / _dragStartLocalAbsX;
                        _selectedWidget.Scale = Math.Clamp(_dragStartWidgetScale * ratio, 0.30f, 3.50f);
                    }
                    break;
                }

                case WidgetGizmoHandle.Top:
                case WidgetGizmoHandle.Bottom:
                {
                    var (_, ly) = LcdRenderer.MapCanvasToWidgetLocal(_selectedWidget, canvasX, canvasY);
                    float absLy = MathF.Max(6f, MathF.Abs(ly));
                    if (_selectedWidget.DisplayType is WidgetDisplayType.CircularGauge or WidgetDisplayType.DualRingGauge)
                    {
                        float ratio = absLy / _dragStartLocalAbsY;
                        _selectedWidget.GaugeRadius = Math.Clamp(_dragStartGaugeRadius * ratio, 16f, maxDim * 0.8f);
                    }
                    else if (_selectedWidget.DisplayType is WidgetDisplayType.BarMeter or WidgetDisplayType.MiniSparkline or WidgetDisplayType.DigitalCard)
                    {
                        _selectedWidget.Height = Math.Clamp((absLy * 2f) / curScale, 14f, maxDim);
                    }
                    else
                    {
                        float ratio = absLy / _dragStartLocalAbsY;
                        _selectedWidget.FontSize = Math.Clamp(_dragStartFontSize * ratio, 8f, 96f);
                    }
                    break;
                }
            }

            UpdateWidgetControlValues();
            RefreshPreviewImmediate();
            return;
        }

        if (_isRotatingWidget && _selectedWidget != null && !_selectedWidget.IsLocked && e.RightButton == MouseButtonState.Pressed)
        {
            if (!_gestureUndoCaptured)
            {
                RecordUndoSnapshot();
                _gestureUndoCaptured = true;
            }

            float dx = canvasX - _selectedWidget.X;
            float dy = canvasY - _selectedWidget.Y;
            float angle = MathF.Atan2(dy, dx) * 180f / MathF.PI;
            angle = (angle + 450f) % 360f;

            if ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
            {
                angle = MathF.Round(angle / 15f) * 15f;
            }

            _selectedWidget.RotationDegrees = MathF.Round(angle) % 360f;
            UpdateWidgetControlValues();
            RefreshPreviewImmediate();
            return;
        }

        // Atualiza dinamicamente o cursor do mouse conforme a alça sob o ponteiro
        var hoverGizmo = _renderer.HitTestSelectedGizmo(canvasX, canvasY);
        if (hoverGizmo != WidgetGizmoHandle.None)
        {
            LcdPreviewImage.Cursor = ResolveGizmoCursor(hoverGizmo);
        }
        else if (_renderer.HitTestWidget(canvasX, canvasY) != null)
        {
            LcdPreviewImage.Cursor = System.Windows.Input.Cursors.SizeAll;
        }
        else
        {
            LcdPreviewImage.Cursor = System.Windows.Input.Cursors.Arrow;
        }
    }

    private void LcdPreviewImage_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _renderer.SnapGuideVerticalCanvasX = null;
        _renderer.SnapGuideHorizontalCanvasY = null;
        if (_activeGizmoHandle != WidgetGizmoHandle.None)
        {
            _activeGizmoHandle = WidgetGizmoHandle.None;
            _gestureUndoCaptured = false;
            if (!_isRotatingWidget)
            {
                LcdPreviewImage.ReleaseMouseCapture();
            }
            RefreshPreviewImmediate();
        }
    }

    private void LcdPreviewImage_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isRotatingWidget)
        {
            _isRotatingWidget = false;
            _gestureUndoCaptured = false;
            if (_activeGizmoHandle == WidgetGizmoHandle.None)
            {
                LcdPreviewImage.ReleaseMouseCapture();
            }
            RefreshPreviewImmediate();
        }
    }

    private void LcdPreviewImage_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_selectedWidget == null || _selectedWidget.IsLocked) return;
        RecordUndoSnapshot();

        float delta = e.Delta > 0 ? 0.05f : -0.05f;
        if (Keyboard.IsKeyDown(Key.LeftAlt) || Keyboard.IsKeyDown(Key.RightAlt))
        {
            float rotStep = e.Delta > 0 ? 5f : -5f;
            _selectedWidget.RotationDegrees = (_selectedWidget.RotationDegrees + rotStep + 360f) % 360f;
        }
        else if (Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift))
        {
            float pxDelta = e.Delta > 0 ? 2f : -2f;
            float maxDim = Math.Max(240f, _renderer.CanvasWidth);
            if (_selectedWidget.DisplayType == WidgetDisplayType.CircularGauge ||
                _selectedWidget.DisplayType == WidgetDisplayType.DualRingGauge)
            {
                _selectedWidget.GaugeRadius = Math.Clamp(_selectedWidget.GaugeRadius + pxDelta, 16f, maxDim * 0.75f);
            }
            else
            {
                _selectedWidget.Width = Math.Clamp(_selectedWidget.Width + pxDelta * 2f, 20f, maxDim);
            }
        }
        else
        {
            float curScale = _selectedWidget.Scale > 0 ? _selectedWidget.Scale : 1.0f;
            _selectedWidget.Scale = Math.Clamp(curScale + delta, 0.30f, 3.50f);
        }

        UpdateWidgetControlValues();
        RefreshPreviewImmediate();
        e.Handled = true;
    }

    private void ChkEditorGrid_Changed(object sender, RoutedEventArgs e)
    {
        if (_renderer != null)
        {
            _renderer.ShowEditorGrid = ChkShowGrid.IsChecked == true;
            RefreshPreviewImmediate();
        }
    }

    #endregion

    #region Brilho, Orientação, Temas Prontos e Arquivos (Aba 1)

    private void SliderBrightness_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || _theme == null) return;
        RecordThrottledUndoSnapshot();
        _theme.Brightness = (int)Math.Round(SliderBrightness.Value);
        if (TxtBrightnessVal != null) TxtBrightnessVal.Text = $"{_theme.Brightness}%";
        UpdateHeaderBadges();
        RefreshPreviewImmediate();
    }

    private void ApplyDisplayChassisRotation(float degrees, bool recordUndo)
    {
        if (_theme == null) return;
        float normalized = (degrees % 360f + 360f) % 360f;
        if (MathF.Abs(normalized - 360f) < 0.05f) normalized = 0f;
        if (recordUndo) RecordUndoSnapshot();
        else RecordThrottledUndoSnapshot();

        _theme.DisplayChassisRotationDegrees = normalized;
        if (ChassisRotateTransform != null)
        {
            ChassisRotateTransform.Angle = normalized;
        }

        bool prev = _suppressUiEvents;
        _suppressUiEvents = true;
        if (SliderDisplayRot != null) SliderDisplayRot.Value = normalized;
        if (TxtInputDisplayRot != null) TxtInputDisplayRot.Text = $"{normalized:0}";
        _suppressUiEvents = prev;
    }

    private void SliderDisplayRot_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || _theme == null) return;
        ApplyDisplayChassisRotation((float)Math.Round(SliderDisplayRot.Value), recordUndo: false);
    }

    private void BtnQuickDisplayRot_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && TryParseFlexibleFloat(btn.Tag?.ToString(), out float angle))
        {
            ApplyDisplayChassisRotation(angle, recordUndo: true);
        }
    }

    private void TxtInputDisplayRot_LostFocus(object sender, RoutedEventArgs e) => CommitManualDisplayRot();
    private void TxtInputDisplayRot_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter) CommitManualDisplayRot();
    }

    private void CommitManualDisplayRot()
    {
        if (_suppressUiEvents || _theme == null) return;
        if (TryParseFlexibleFloat(TxtInputDisplayRot.Text, out float angle))
        {
            ApplyDisplayChassisRotation(angle, recordUndo: true);
        }
    }

    private void ApplyImageContentRotation(float degrees, bool recordUndo)
    {
        if (_theme == null || _renderer == null) return;
        if (recordUndo) RecordUndoSnapshot();
        else RecordThrottledUndoSnapshot();

        int prevCw = _renderer.CanvasWidth;
        int prevCh = _renderer.CanvasHeight;

        _theme.SetEffectiveImageRotationDegrees(degrees);
        float normalized = _theme.GetEffectiveImageRotationDegrees();

        bool prev = _suppressUiEvents;
        _suppressUiEvents = true;
        if (SliderImageRot != null) SliderImageRot.Value = normalized;
        if (TxtInputImageRot != null) TxtInputImageRot.Text = $"{normalized:0}";
        _suppressUiEvents = prev;

        RefreshPreviewImmediate();
        if (_renderer.CanvasWidth != prevCw || _renderer.CanvasHeight != prevCh)
        {
            UpdateCanvasCoordinateBounds();
            UpdateWidgetControlValues();
            LstWidgets.Items.Refresh();
        }
    }

    private void SliderImageRot_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || _theme == null) return;
        ApplyImageContentRotation((float)Math.Round(SliderImageRot.Value), recordUndo: false);
    }

    private void BtnQuickImageRot_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && TryParseFlexibleFloat(btn.Tag?.ToString(), out float angle))
        {
            ApplyImageContentRotation(angle, recordUndo: true);
        }
    }

    private void TxtInputImageRot_LostFocus(object sender, RoutedEventArgs e) => CommitManualImageRot();
    private void TxtInputImageRot_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter) CommitManualImageRot();
    }

    private void CommitManualImageRot()
    {
        if (_suppressUiEvents || _theme == null) return;
        if (TryParseFlexibleFloat(TxtInputImageRot.Text, out float angle))
        {
            ApplyImageContentRotation(angle, recordUndo: true);
        }
    }

    private void BtnPresetTheme_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn &&
            int.TryParse(btn.Tag?.ToString(), out int presetIdx))
        {
            var freshPresets = ThemeConfig.GetBuiltInPresets();
            if (presetIdx >= 0 && presetIdx < freshPresets.Count)
            {
                RecordUndoSnapshot();
                ApplyThemeInstance(freshPresets[presetIdx], preserveCurrentRotations: true);
            }
        }
    }

    private void TxtThemeName_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUiEvents || _theme == null) return;
        _theme.Name = TxtThemeName.Text.Trim();
        MarkDirty();
    }

    private void ChkEnableCarousel_Changed(object sender, RoutedEventArgs e)
    {
        _isCarouselEnabled = ChkEnableCarousel.IsChecked == true;
        _lastCarouselSwitch = DateTime.UtcNow;
    }

    private void SliderCarouselSeconds_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        _carouselIntervalSeconds = Math.Max(5, (int)Math.Round(SliderCarouselSeconds.Value));
        if (TxtCarouselInterval != null)
        {
            TxtCarouselInterval.Text = $"{_carouselIntervalSeconds}{App.Translate(" segundos")}";
        }
    }

    private void BtnSaveTheme_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = App.Translate("Exportar Tema"),
            Filter = App.Translate("Pacote Open-TRCC com mídias (*.otrcc)|*.otrcc|Arquivo de Tema JSON (*.json)|*.json"),
            FilterIndex = 1,
            AddExtension = false,
            FileName = (string.IsNullOrWhiteSpace(_theme.Name) ? "MeuTema" : _theme.Name).Replace(' ', '_')
        };

        if (dlg.ShowDialog() == true)
        {
            try
            {
                string outputPath = dlg.FileName;
                string extension = Path.GetExtension(outputPath);
                if (string.IsNullOrEmpty(extension))
                {
                    extension = dlg.FilterIndex == 1 ? ".otrcc" : ".json";
                    outputPath += extension;
                }
                if (!extension.Equals(".otrcc", StringComparison.OrdinalIgnoreCase) &&
                    !extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(App.Translate("Escolha a extensão .otrcc ou .json para exportar o tema."));

                if (extension.Equals(".otrcc", StringComparison.OrdinalIgnoreCase))
                    OpenTrccThemePackage.Save(outputPath, _theme);
                else
                    OpenTrccThemeJson.Save(outputPath, _theme);
                ClearDirtyState();
                string savedMessage = extension.Equals(".json", StringComparison.OrdinalIgnoreCase)
                    ? App.Translate("Tema JSON salvo junto com a pasta de mídias .assets.")
                    : App.Translate("Tema salvo com sucesso!");
                ShowToast(savedMessage);
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"{App.Translate("Não foi possível exportar o tema:")}\n{ex.Message}", App.Translate("Erro"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void BtnLoadTheme_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = App.Translate("Abrir Tema"),
            Filter = App.Translate("Temas Open-TRCC e JSON (*.otrcc;*.json)|*.otrcc;*.json|Pacote Open-TRCC (*.otrcc)|*.otrcc|Arquivo de Tema JSON (*.json)|*.json")
        };

        if (dlg.ShowDialog() == true)
        {
            try
            {
                var loaded = Path.GetExtension(dlg.FileName).Equals(".otrcc", StringComparison.OrdinalIgnoreCase)
                    ? LoadOpenTrccThemePackage(dlg.FileName)
                    : LoadOpenTrccThemeJson(dlg.FileName);
                if (loaded != null)
                {
                    RecordUndoSnapshot(markDirty: false);
                    ApplyThemeInstance(loaded, preserveCurrentRotations: false);
                    ClearDirtyState();
                }
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"{App.Translate("Não foi possível abrir o tema:")}\n{ex.Message}", App.Translate("Erro"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private static ThemeConfig LoadOpenTrccThemePackage(string packagePath)
    {
        string baseName = Path.GetFileNameWithoutExtension(packagePath);
        string importDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Open-TRCC", "ImportedThemes", "Package_" + baseName + "_" + Guid.NewGuid().ToString("N"));
        return OpenTrccThemePackage.Load(packagePath, importDirectory);
    }

    private static ThemeConfig LoadOpenTrccThemeJson(string jsonPath)
    {
        string importedMediaRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Open-TRCC", "ImportedThemes", "Json");
        return OpenTrccThemeJson.Load(jsonPath, importedMediaRoot);
    }

    private void BtnImportTr_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = App.Translate("Importar Pacote de Tema Thermalright (.tr / .lzt)"),
            Filter = App.Translate("Pacotes de Tema Thermalright (*.tr;*.lzt)|*.tr;*.lzt|Todos os Arquivos (*.*)|*.*")
        };

        if (dlg.ShowDialog() == true)
        {
            string importDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Open-TRCC", "ImportedThemes", Path.GetFileNameWithoutExtension(dlg.FileName));
            var imported = TrccBinaryFormats.ImportTrPackage(dlg.FileName, importDir);
            if (imported != null)
            {
                RecordUndoSnapshot();
                ApplyThemeInstance(imported, preserveCurrentRotations: false);
                System.Windows.MessageBox.Show(
                    string.Format(App.Translate("Pacote '{0}' importado e adaptado à sua tela!\nArquivos extraídos em: {1}"), imported.Name, importDir),
                    App.Translate("Importação Concluída"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            else
            {
                System.Windows.MessageBox.Show(
                    App.Translate("O arquivo selecionado não pôde ser lido como um pacote .tr válido."),
                    App.Translate("Erro na Importação"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
    }

    private void BtnExportTr_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = App.Translate("Exportar Pacote de Tema (.tr)"),
            Filter = App.Translate("Pacote de Tema Thermalright (*.tr)|*.tr"),
            FileName = $"{(string.IsNullOrWhiteSpace(_theme.Name) ? "Tema" : _theme.Name).Replace(' ', '_')}.tr"
        };

        if (dlg.ShowDialog() == true)
        {
            byte packageMagic = _driver.DetectedProfile?.TrccPackageMagic ?? TrccBinaryFormats.MagicByte320x240;
            bool ok = TrccBinaryFormats.ExportTrPackage(dlg.FileName, _theme, _renderer.GetCleanCanvasBitmap(), packageMagic);
            if (ok)
            {
                System.Windows.MessageBox.Show(
                    App.Translate("Pacote .tr exportado com sucesso!"),
                    App.Translate("Exportação .tr"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        }
    }

    private void BtnLoadConfigDc_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = App.Translate("Selecionar config1.dc de uma pasta de tema TRCC"),
            Filter = App.Translate("Configuração de Tema TRCC (config1.dc;*.dc)|config1.dc;*.dc")
        };

        if (dlg.ShowDialog() == true)
        {
            var loaded = TrccBinaryFormats.LoadFromTrccConfigDc(dlg.FileName);
            if (loaded != null)
            {
                RecordUndoSnapshot();
                ApplyThemeInstance(loaded, preserveCurrentRotations: false);
            }
            else
            {
                System.Windows.MessageBox.Show(App.Translate("Não foi possível ler o arquivo config1.dc selecionado."), App.Translate("Aviso"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    private List<TrccBinaryFormats.OfficialThemeEntry> _detectedOfficialThemes = new();

    private void RefreshOfficialThemesList()
    {
        _detectedOfficialThemes = TrccBinaryFormats.ScanOfficialThemes();
        if (CmbOfficialThemes == null) return;

        bool prevSuppress = _suppressUiEvents;
        _suppressUiEvents = true;
        try
        {
            CmbOfficialThemes.Items.Clear();
            foreach (var entry in _detectedOfficialThemes)
            {
                CmbOfficialThemes.Items.Add(entry.Name);
            }

            if (TxtOfficialThemesFoundCount != null)
            {
                TxtOfficialThemesFoundCount.Text = string.Format(App.Translate("{0} encontrados"), _detectedOfficialThemes.Count);
            }

            if (_detectedOfficialThemes.Count > 0)
            {
                CmbOfficialThemes.SelectedIndex = 0;
                if (BtnApplyOfficialTheme != null) BtnApplyOfficialTheme.IsEnabled = true;
            }
            else
            {
                CmbOfficialThemes.Items.Add(App.Translate("Nenhuma pasta legada encontrada automaticamente"));
                CmbOfficialThemes.SelectedIndex = 0;
                if (BtnApplyOfficialTheme != null) BtnApplyOfficialTheme.IsEnabled = false;
            }
        }
        finally
        {
            _suppressUiEvents = prevSuppress;
        }
    }

    private void BtnApplyOfficialTheme_Click(object sender, RoutedEventArgs e)
    {
        int idx = CmbOfficialThemes.SelectedIndex;
        if (idx >= 0 && idx < _detectedOfficialThemes.Count)
        {
            var entry = _detectedOfficialThemes[idx];
            var loaded = TrccBinaryFormats.LoadFromTrccConfigDc(entry.ConfigDcPath);
            if (loaded != null)
            {
                RecordUndoSnapshot();
                loaded.Name = entry.Name;
                ApplyThemeInstance(loaded, preserveCurrentRotations: false);
            }
        }
    }

    private void BtnRefreshOfficialThemes_Click(object sender, RoutedEventArgs e)
    {
        RefreshOfficialThemesList();
    }

    private void CmbOfficialThemes_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
    }

    #endregion

    #region Editor da Tela: Chips Rápidos, Camadas, Tipografia & Cores (Aba 2)

    private void LstWidgets_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        if (LstWidgets.SelectedItem is TelemetryWidgetConfig w)
        {
            _selectedWidget = w;
            _renderer.SelectedWidgetId = w.Id;
            UpdateWidgetControlValues();
            RefreshPreviewImmediate();
        }
    }

    private void CmbWidgetSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        int idx = CmbWidgetSelector.SelectedIndex;
        if (idx >= 0 && idx < _theme.Widgets.Count)
        {
            _selectedWidget = _theme.Widgets[idx];
            _renderer.SelectedWidgetId = _selectedWidget.Id;
            _suppressUiEvents = true;
            LstWidgets.SelectedItem = _selectedWidget;
            _suppressUiEvents = false;
            UpdateWidgetControlValues();
            RefreshPreviewImmediate();
        }
    }

    private void BtnQuickAddWidget_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn) return;
        string kind = btn.Tag?.ToString() ?? "";

        float cx = _renderer.CanvasWidth / 2f;
        float cy = _renderer.CanvasHeight / 2f;
        float stagger = (_theme.Widgets.Count % 5 - 2) * 10f;

        TelemetryWidgetConfig widget = kind switch
        {
            "CpuTemp" => new TelemetryWidgetConfig
            {
                Metric = MetricType.CpuTemperature,
                DisplayType = WidgetDisplayType.CircularGauge,
                Label = "CPU",
                Unit = "°C",
                X = cx + stagger,
                Y = cy + stagger,
                ColorHex = "#00F0FF",
                UseDynamicTempColor = true
            },
            "GpuTemp" => new TelemetryWidgetConfig
            {
                Metric = MetricType.GpuTemperature,
                DisplayType = WidgetDisplayType.CircularGauge,
                Label = "GPU",
                Unit = "°C",
                X = cx + stagger,
                Y = cy + stagger,
                ColorHex = "#FF2E93",
                UseDynamicTempColor = true
            },
            "CpuLoad" => new TelemetryWidgetConfig
            {
                Metric = MetricType.CpuUsage,
                DisplayType = WidgetDisplayType.BarMeter,
                Label = "CPU LOAD",
                Unit = "%",
                X = cx,
                Y = cy + stagger,
                Width = 128f,
                Height = 20f,
                ColorHex = "#38BDF8",
                UseDynamicTempColor = false
            },
            "Ram" => new TelemetryWidgetConfig
            {
                Metric = MetricType.RamUsage,
                DisplayType = WidgetDisplayType.DigitalCard,
                Label = "MEMÓRIA",
                Unit = "%",
                X = cx + stagger,
                Y = cy + stagger,
                Width = 96f,
                Height = 42f,
                ColorHex = "#A855F7",
                UseDynamicTempColor = false
            },
            "Pump" => new TelemetryWidgetConfig
            {
                Metric = MetricType.PumpFanRpm,
                DisplayType = WidgetDisplayType.DigitalCard,
                Label = "BOMBA",
                Unit = "RPM",
                X = cx + stagger,
                Y = cy + stagger,
                Width = 104f,
                Height = 42f,
                ColorHex = "#10B981",
                UseDynamicTempColor = false
            },
            "Sparkline" => new TelemetryWidgetConfig
            {
                Metric = MetricType.CpuTemperature,
                DisplayType = WidgetDisplayType.MiniSparkline,
                Label = "HISTÓRICO CPU",
                Unit = "°C",
                X = cx,
                Y = cy + stagger,
                Width = 140f,
                Height = 52f,
                ColorHex = "#10B981",
                UseDynamicTempColor = false
            },
            "Clock" => new TelemetryWidgetConfig
            {
                Metric = MetricType.Time,
                DisplayType = WidgetDisplayType.TextOnly,
                Label = "",
                Unit = "",
                X = cx,
                Y = Math.Max(26f, _renderer.CanvasHeight * 0.14f),
                FontSize = 22f,
                ColorHex = "#F8FAFC",
                UseDynamicTempColor = false
            },
            _ => new TelemetryWidgetConfig
            {
                Metric = MetricType.CustomText,
                DisplayType = WidgetDisplayType.TextOnly,
                Label = "",
                CustomTextValue = "MEU SETUP",
                X = cx,
                Y = cy + stagger,
                FontSize = 16f,
                ColorHex = "#38BDF8",
                UseDynamicTempColor = false
            }
        };

        RecordUndoSnapshot();
        lock (_renderer.RenderLock)
        {
            _theme.Widgets.Add(widget);
        }
        _selectedWidget = widget;
        RefreshWidgetList();
        RefreshPreviewImmediate();
    }

    private void BtnAddWidget_Click(object sender, RoutedEventArgs e)
    {
        RecordUndoSnapshot();
        var newWidget = new TelemetryWidgetConfig
        {
            Metric = MetricType.CpuUsage,
            DisplayType = WidgetDisplayType.DigitalCard,
            Label = "CPU LOAD",
            Unit = "%",
            X = _renderer.CanvasWidth / 2f,
            Y = _renderer.CanvasHeight / 2f,
            Width = 92f,
            Height = 40f,
            ColorHex = "#38BDF8",
            UseDynamicTempColor = false
        };
        lock (_renderer.RenderLock)
        {
            _theme.Widgets.Add(newWidget);
        }
        _selectedWidget = newWidget;
        RefreshWidgetList();
        RefreshPreviewImmediate();
    }

    private void BtnDuplicateWidget_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedWidget == null) return;
        RecordUndoSnapshot();
        var clone = _selectedWidget.Clone();
        clone.IsLocked = false;
        clone.X = Math.Min(_renderer.CanvasWidth + 20f, clone.X + 15f);
        clone.Y = Math.Min(_renderer.CanvasHeight + 20f, clone.Y + 15f);
        lock (_renderer.RenderLock)
        {
            _theme.Widgets.Add(clone);
        }
        _selectedWidget = clone;
        RefreshWidgetList();
        RefreshPreviewImmediate();
    }

    private void BtnToggleWidgetVisible_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedWidget == null) return;
        RecordUndoSnapshot();
        _selectedWidget.IsVisible = !_selectedWidget.IsVisible;
        UpdateWidgetControlValues();
        LstWidgets.Items.Refresh();
        RefreshPreviewImmediate();
    }

    private void BtnToggleWidgetLock_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedWidget == null) return;
        RecordUndoSnapshot();
        _selectedWidget.IsLocked = !_selectedWidget.IsLocked;
        UpdateWidgetControlValues();
        LstWidgets.Items.Refresh();
        RefreshPreviewImmediate();
    }

    private void BtnMoveWidgetUp_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedWidget == null) return;
        RecordUndoSnapshot();
        lock (_renderer.RenderLock)
        {
            int idx = _theme.Widgets.IndexOf(_selectedWidget);
            if (idx > 0)
            {
                _theme.Widgets.RemoveAt(idx);
                _theme.Widgets.Insert(idx - 1, _selectedWidget);
            }
        }
        RefreshWidgetList();
        RefreshPreviewImmediate();
    }

    private void BtnMoveWidgetDown_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedWidget == null) return;
        RecordUndoSnapshot();
        lock (_renderer.RenderLock)
        {
            int idx = _theme.Widgets.IndexOf(_selectedWidget);
            if (idx >= 0 && idx < _theme.Widgets.Count - 1)
            {
                _theme.Widgets.RemoveAt(idx);
                _theme.Widgets.Insert(idx + 1, _selectedWidget);
            }
        }
        RefreshWidgetList();
        RefreshPreviewImmediate();
    }

    private void BtnDeleteWidget_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedWidget == null) return;
        RecordUndoSnapshot();
        lock (_renderer.RenderLock)
        {
            _theme.Widgets.Remove(_selectedWidget);
            _selectedWidget = _theme.Widgets.Count > 0 ? _theme.Widgets[0] : null;
        }
        RefreshWidgetList();
        RefreshPreviewImmediate();
    }

    private void CmbMetricType_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || _selectedWidget == null) return;
        int idx = CmbMetricType.SelectedIndex;
        if (idx >= 0 && idx < MetricCatalog.Length)
        {
            RecordUndoSnapshot();
            var entry = MetricCatalog[idx];
            _selectedWidget.Metric = entry.Metric;
            _selectedWidget.Label = entry.DefaultLabel;
            _selectedWidget.Unit = entry.DefaultUnit;
            UpdateWidgetControlValues();
            LstWidgets.Items.Refresh();
            RefreshPreviewImmediate();
        }
    }

    private void CmbDisplayType_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || _selectedWidget == null) return;
        RecordUndoSnapshot();
        _selectedWidget.DisplayType = (WidgetDisplayType)Math.Clamp(CmbDisplayType.SelectedIndex, 0, 5);
        UpdateWidgetControlValues();
        LstWidgets.Items.Refresh();
        RefreshPreviewImmediate();
    }

    private void CmbFontFamily_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || _selectedWidget == null || CmbFontFamily == null) return;
        int idx = CmbFontFamily.SelectedIndex;
        if (idx >= 0 && idx < FontFamilyCatalog.Length)
        {
            RecordUndoSnapshot();
            _selectedWidget.FontFamily = FontFamilyCatalog[idx];
            RefreshPreviewImmediate();
        }
    }

    private void ChkWidgetTypography_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _selectedWidget == null) return;
        RecordUndoSnapshot();
        if (ChkWidgetBold != null) _selectedWidget.IsBold = ChkWidgetBold.IsChecked == true;
        if (ChkWidgetShadow != null) _selectedWidget.ShowShadow = ChkWidgetShadow.IsChecked == true;
        RefreshPreviewImmediate();
    }

    private void TxtWidgetProps_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUiEvents || _selectedWidget == null) return;
        _selectedWidget.Label = TxtWidgetLabel.Text;
        _selectedWidget.Unit = TxtWidgetUnit.Text;
        _selectedWidget.CustomTextValue = TxtWidgetCustomText.Text;

        if (!string.IsNullOrWhiteSpace(TxtWidgetColorHex.Text))
        {
            _selectedWidget.ColorHex = TxtWidgetColorHex.Text.Trim();
            UpdateColorSwatch(BdPrimaryColorSwatch, _selectedWidget.ColorHex);
        }
        if (TxtWidgetSecondaryColorHex != null && !string.IsNullOrWhiteSpace(TxtWidgetSecondaryColorHex.Text))
        {
            _selectedWidget.SecondaryColorHex = TxtWidgetSecondaryColorHex.Text.Trim();
            UpdateColorSwatch(BdSecondaryColorSwatch, _selectedWidget.SecondaryColorHex);
        }

        MarkDirty();
        LstWidgets.Items.Refresh();
        RefreshPreviewImmediate();
    }

    private void SliderPosition_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || _selectedWidget == null) return;
        RecordThrottledUndoSnapshot();
        _selectedWidget.X = (float)SliderX.Value;
        _selectedWidget.Y = (float)SliderY.Value;
        if (TxtInputX != null) TxtInputX.Text = $"{_selectedWidget.X:0}";
        if (TxtInputY != null) TxtInputY.Text = $"{_selectedWidget.Y:0}";
        LstWidgets.Items.Refresh();
        RefreshPreviewImmediate();
    }

    private void BtnNudgePos_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedWidget == null || sender is not System.Windows.Controls.Button btn) return;
        RecordUndoSnapshot();
        string tag = btn.Tag?.ToString() ?? "";

        switch (tag)
        {
            case "X:-5": _selectedWidget.X -= 5f; break;
            case "X:-1": _selectedWidget.X -= 1f; break;
            case "X:Center": _selectedWidget.X = _renderer.CanvasWidth / 2f; break;
            case "X:+1": _selectedWidget.X += 1f; break;
            case "X:+5": _selectedWidget.X += 5f; break;
            case "Y:-5": _selectedWidget.Y -= 5f; break;
            case "Y:-1": _selectedWidget.Y -= 1f; break;
            case "Y:Center": _selectedWidget.Y = _renderer.CanvasHeight / 2f; break;
            case "Y:+1": _selectedWidget.Y += 1f; break;
            case "Y:+5": _selectedWidget.Y += 5f; break;
        }

        _selectedWidget.X = Math.Clamp(_selectedWidget.X, -40f, _renderer.CanvasWidth + 40f);
        _selectedWidget.Y = Math.Clamp(_selectedWidget.Y, -40f, _renderer.CanvasHeight + 40f);

        UpdateWidgetControlValues();
        LstWidgets.Items.Refresh();
        RefreshPreviewImmediate();
    }

    private void TxtInputCoords_LostFocus(object sender, RoutedEventArgs e)
    {
        CommitManualCoordinateInputs();
    }

    private void TxtInputCoords_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitManualCoordinateInputs();
        }
    }

    private static bool TryParseFlexibleFloat(string? raw, out float value)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            value = 0f;
            return false;
        }

        string normalized = raw.Trim().Replace(',', '.');
        return float.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private void CommitManualCoordinateInputs()
    {
        if (_suppressUiEvents || _selectedWidget == null) return;
        RecordUndoSnapshot();
        if (TryParseFlexibleFloat(TxtInputX.Text, out float x))
        {
            _selectedWidget.X = Math.Clamp(x, -40f, _renderer.CanvasWidth + 40f);
        }
        if (TryParseFlexibleFloat(TxtInputY.Text, out float y))
        {
            _selectedWidget.Y = Math.Clamp(y, -40f, _renderer.CanvasHeight + 40f);
        }
        UpdateWidgetControlValues();
        LstWidgets.Items.Refresh();
        RefreshPreviewImmediate();
    }

    private void SliderRot_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || _selectedWidget == null) return;
        RecordThrottledUndoSnapshot();
        _selectedWidget.RotationDegrees = (float)SliderRot.Value;
        if (TxtInputRot != null) TxtInputRot.Text = $"{_selectedWidget.RotationDegrees:0}";
        RefreshPreviewImmediate();
    }

    private void BtnQuickAngle_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedWidget == null || sender is not System.Windows.Controls.Button btn) return;
        if (float.TryParse(btn.Tag?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float angle))
        {
            RecordUndoSnapshot();
            _selectedWidget.RotationDegrees = angle;
            UpdateWidgetControlValues();
            RefreshPreviewImmediate();
        }
    }

    private void BtnNudgeAngle_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedWidget == null || sender is not System.Windows.Controls.Button btn) return;
        if (float.TryParse(btn.Tag?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float delta))
        {
            RecordUndoSnapshot();
            float newAngle = (_selectedWidget.RotationDegrees + delta + 360f) % 360f;
            _selectedWidget.RotationDegrees = newAngle;
            UpdateWidgetControlValues();
            RefreshPreviewImmediate();
        }
    }

    private void TxtInputRot_LostFocus(object sender, RoutedEventArgs e)
    {
        CommitManualRotationInput();
    }

    private void TxtInputRot_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitManualRotationInput();
        }
    }

    private void CommitManualRotationInput()
    {
        if (_suppressUiEvents || _selectedWidget == null) return;
        if (TryParseFlexibleFloat(TxtInputRot.Text, out float angle))
        {
            RecordUndoSnapshot();
            _selectedWidget.RotationDegrees = (angle % 360f + 360f) % 360f;
            UpdateWidgetControlValues();
            RefreshPreviewImmediate();
        }
    }

    private void SliderScale_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || _selectedWidget == null) return;
        RecordThrottledUndoSnapshot();
        _selectedWidget.Scale = (float)SliderScale.Value;
        if (TxtValScale != null) TxtValScale.Text = $"{_selectedWidget.Scale:0.00}x";
        RefreshPreviewImmediate();
    }

    private void BtnPresetScale_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedWidget == null || sender is not System.Windows.Controls.Button btn) return;
        if (float.TryParse(btn.Tag?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float scale))
        {
            RecordUndoSnapshot();
            _selectedWidget.Scale = scale;
            UpdateWidgetControlValues();
            RefreshPreviewImmediate();
        }
    }

    private void SliderSizeProps_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || _selectedWidget == null) return;
        RecordThrottledUndoSnapshot();
        _selectedWidget.FontSize = (float)SliderFontSize.Value;
        if (TxtValFontSize != null) TxtValFontSize.Text = $"{_selectedWidget.FontSize:0} pt";

        bool isGauge = _selectedWidget.DisplayType == WidgetDisplayType.CircularGauge ||
                       _selectedWidget.DisplayType == WidgetDisplayType.DualRingGauge;
        if (isGauge)
        {
            _selectedWidget.GaugeRadius = (float)SliderRadius.Value;
            _selectedWidget.GaugeThickness = (float)SliderThickness.Value;
        }
        else
        {
            _selectedWidget.Width = (float)SliderRadius.Value;
            _selectedWidget.Height = (float)SliderThickness.Value;
        }

        if (TxtValRadius != null) TxtValRadius.Text = $"{SliderRadius.Value:0} px";
        if (TxtValThickness != null) TxtValThickness.Text = $"{SliderThickness.Value:0} px";

        MarkDirty();
        RefreshPreviewImmediate();
    }

    private void BtnQuickColor_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedWidget == null || sender is not System.Windows.Controls.Button btn) return;
        RecordUndoSnapshot();
        string hex = btn.Tag?.ToString() ?? "#00F0FF";
        _selectedWidget.ColorHex = hex;
        _selectedWidget.UseDynamicTempColor = false;
        UpdateWidgetControlValues();
        RefreshPreviewImmediate();
    }

    private void ChkDynamicColor_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _selectedWidget == null) return;
        RecordUndoSnapshot();
        _selectedWidget.UseDynamicTempColor = ChkDynamicColor.IsChecked == true;
        RefreshPreviewImmediate();
    }

    #endregion

    #region Fundo, Mídia, Molduras e Recorte FFmpeg (Aba 3)

    private void CmbBackgroundStyle_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || _theme == null) return;
        RecordUndoSnapshot();
        _theme.BackgroundStyle = (BackgroundStylePreset)Math.Clamp(CmbBackgroundStyle.SelectedIndex, 0, 5);
        if (_theme.BackgroundStyle != BackgroundStylePreset.CustomMediaOrSolid)
        {
            _renderer.ClearBackgroundMedia();
        }
        RefreshPreviewImmediate();
    }

    private void CmbMediaFitMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || _theme == null || CmbMediaFitMode == null) return;
        RecordUndoSnapshot();
        _theme.BackgroundFitMode = (MediaFitMode)Math.Clamp(CmbMediaFitMode.SelectedIndex, 0, 4);
        RefreshPreviewImmediate();
    }

    private void BtnQuickFitMode_Click(object sender, RoutedEventArgs e)
    {
        if (_theme == null || sender is not System.Windows.Controls.Button btn) return;
        if (int.TryParse(btn.Tag?.ToString(), out int idx))
        {
            RecordUndoSnapshot();
            _theme.BackgroundFitMode = (MediaFitMode)Math.Clamp(idx, 0, 4);
            bool prev = _suppressUiEvents;
            _suppressUiEvents = true;
            if (CmbMediaFitMode != null) CmbMediaFitMode.SelectedIndex = Math.Clamp(idx, 0, 4);
            _suppressUiEvents = prev;
            RefreshPreviewImmediate();
        }
    }

    private void SliderMediaOffset_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || _theme == null) return;
        RecordThrottledUndoSnapshot();
        if (SliderMediaOffsetX != null) _theme.BackgroundOffsetX = (float)Math.Round(SliderMediaOffsetX.Value);
        if (SliderMediaOffsetY != null) _theme.BackgroundOffsetY = (float)Math.Round(SliderMediaOffsetY.Value);
        if (TxtMediaOffsetXVal != null) TxtMediaOffsetXVal.Text = $"{_theme.BackgroundOffsetX:0}%";
        if (TxtMediaOffsetYVal != null) TxtMediaOffsetYVal.Text = $"{_theme.BackgroundOffsetY:0}%";
        RefreshPreviewImmediate();
    }

    private void BtnResetMediaOffset_Click(object sender, RoutedEventArgs e)
    {
        if (_theme == null) return;
        RecordUndoSnapshot();
        _theme.BackgroundOffsetX = 0f;
        _theme.BackgroundOffsetY = 0f;
        bool prev = _suppressUiEvents;
        _suppressUiEvents = true;
        if (SliderMediaOffsetX != null) SliderMediaOffsetX.Value = 0;
        if (SliderMediaOffsetY != null) SliderMediaOffsetY.Value = 0;
        if (TxtMediaOffsetXVal != null) TxtMediaOffsetXVal.Text = "0%";
        if (TxtMediaOffsetYVal != null) TxtMediaOffsetYVal.Text = "0%";
        _suppressUiEvents = prev;
        RefreshPreviewImmediate();
    }

    private async void BtnBrowseMedia_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = App.Translate("Escolher Vídeo, GIF, Animação .zt ou Imagem de Fundo"),
            Filter = App.Translate("Todas as Mídias (*.mp4;*.gif;*.zt;*.mkv;*.avi;*.mov;*.webm;*.png;*.jpg;*.webp)|*.mp4;*.gif;*.zt;*.mkv;*.avi;*.mov;*.webm;*.png;*.jpg;*.jpeg;*.webp|Animação Thermalright (*.zt)|*.zt|Vídeos (*.mp4;*.mkv;*.avi;*.mov;*.webm)|*.mp4;*.mkv;*.avi;*.mov;*.webm|GIF Animado (*.gif)|*.gif|Imagens (*.png;*.jpg;*.webp)|*.png;*.jpg;*.jpeg;*.webp")
        };

        if (dlg.ShowDialog() == true)
        {
            RecordUndoSnapshot();
            string file = dlg.FileName;
            TxtMediaFilePath.Text = file;
            _theme.BackgroundMediaFile = file;
            _theme.BackgroundStyle = BackgroundStylePreset.CustomMediaOrSolid;
            _suppressUiEvents = true;
            CmbBackgroundStyle.SelectedIndex = 0;
            _suppressUiEvents = false;

            await ReloadVideoOrMediaAsync();
            RefreshPreviewImmediate();
        }
    }

    private void BtnClearMedia_Click(object sender, RoutedEventArgs e)
    {
        RecordUndoSnapshot();
        _renderer.ClearBackgroundMedia();
        TxtMediaFilePath.Text = "";
        RefreshPreviewImmediate();
    }

    private async void BtnApplyVideoTrim_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_theme.BackgroundMediaFile) || !File.Exists(_theme.BackgroundMediaFile))
        {
            System.Windows.MessageBox.Show(App.Translate("Escolha primeiro um arquivo de vídeo ou GIF."), App.Translate("Aviso"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        RecordUndoSnapshot();
        if (TryParseFlexibleFloat(TxtVideoTrimStart.Text, out float start))
            _theme.VideoTrimStartSeconds = Math.Max(0f, start);
        if (TryParseFlexibleFloat(TxtVideoTrimDuration.Text, out float dur))
            _theme.VideoTrimDurationSeconds = Math.Clamp(dur, 0.5f, 60f);

        _theme.BackgroundStyle = BackgroundStylePreset.CustomMediaOrSolid;
        _suppressUiEvents = true;
        CmbBackgroundStyle.SelectedIndex = 0;
        _suppressUiEvents = false;
        await ReloadVideoOrMediaAsync();
        RefreshPreviewImmediate();
    }

    private async Task ReloadVideoOrMediaAsync()
    {
        if (string.IsNullOrWhiteSpace(_theme.BackgroundMediaFile)) return;
        string file = _theme.BackgroundMediaFile;
        float start = _theme.VideoTrimStartSeconds;
        float dur = _theme.VideoTrimDurationSeconds;

        Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait;
        float? probedDur = null;
        try
        {
            await Task.Run(() =>
            {
                _renderer.LoadBackgroundMedia(file, start, dur);
                string? ffmpeg = LcdRenderer.FindFfmpegPath();
                if (ffmpeg != null)
                {
                    probedDur = LcdRenderer.ProbeVideoDurationSecondsWithFFmpeg(ffmpeg, file);
                }
            });

            if (probedDur is { } totalSec && TxtVideoDurationInfo != null)
            {
                TxtVideoDurationInfo.Text = $"{App.Translate("Duração detectada:")} {totalSec:0.1} s";
                bool prev = _suppressUiEvents;
                _suppressUiEvents = true;
                if (SliderVideoTrimStart != null)
                {
                    SliderVideoTrimStart.Maximum = Math.Max(5, totalSec);
                    SliderVideoTrimStart.Value = Math.Clamp(start, 0, SliderVideoTrimStart.Maximum);
                }
                if (SliderVideoTrimDuration != null)
                {
                    SliderVideoTrimDuration.Maximum = Math.Clamp(totalSec, 1, 60);
                    SliderVideoTrimDuration.Value = Math.Clamp(dur, 1, SliderVideoTrimDuration.Maximum);
                }
                _suppressUiEvents = prev;
            }
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
    }

    private void BtnExportThemeZt_Click(object sender, RoutedEventArgs e)
    {
        if (_renderer.LoadedFrameCount == 0)
        {
            System.Windows.MessageBox.Show(
                App.Translate("Carregue primeiro um vídeo MP4, GIF ou foto no plano de fundo para exportá-lo como Theme.zt."),
                App.Translate("Sem Mídia Carregada"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = App.Translate("Exportar Animação como Theme.zt"),
            Filter = App.Translate("Animação Thermalright (Theme.zt;*.zt)|Theme.zt;*.zt"),
            FileName = "Theme.zt"
        };

        if (dlg.ShowDialog() == true)
        {
            bool ok = _renderer.ExportCurrentFramesToThemeZt(dlg.FileName);
            if (ok)
            {
                System.Windows.MessageBox.Show(
                    string.Format(App.Translate("Arquivo '{0}' exportado com sucesso ({1} frames)!"), dlg.FileName, _renderer.LoadedFrameCount),
                    App.Translate("Exportação Concluída"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        }
    }

    private void ChkLoopMedia_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _theme == null) return;
        _theme.IsLoop = ChkLoopMedia.IsChecked == true;
        MarkDirty();
    }

    private void TxtBgColor_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUiEvents || _theme == null) return;
        if (!string.IsNullOrWhiteSpace(TxtBgColor.Text))
        {
            _theme.BackgroundColorHex = TxtBgColor.Text.Trim();
            UpdateColorSwatch(BdBgColorSwatch, _theme.BackgroundColorHex);
            MarkDirty();
            RefreshPreviewImmediate();
        }
    }

    private void TxtAccentColor_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUiEvents || _theme == null) return;
        if (!string.IsNullOrWhiteSpace(TxtAccentColor.Text))
        {
            _theme.AccentColorHex = TxtAccentColor.Text.Trim();
            UpdateColorSwatch(BdAccentColorSwatch, _theme.AccentColorHex);
            MarkDirty();
            RefreshPreviewImmediate();
        }
    }

    private void CmbHudMask_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || _theme == null) return;
        RecordUndoSnapshot();
        _theme.HudMask = (HudMaskPreset)Math.Clamp(CmbHudMask.SelectedIndex, 0, 6);
        if (_theme.HudMask == HudMaskPreset.None)
        {
            _renderer.ClearMaskImage();
        }
        RefreshPreviewImmediate();
    }

    private void BtnBrowseMask_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = App.Translate("Escolher Máscara PNG Transparente"),
            Filter = App.Translate("Imagem PNG Transparente (*.png)|*.png")
        };

        if (dlg.ShowDialog() == true)
        {
            RecordUndoSnapshot();
            _theme.MaskPngFile = dlg.FileName;
            _theme.HudMask = HudMaskPreset.CustomPngFile;
            TxtMaskFilePath.Text = dlg.FileName;
            _suppressUiEvents = true;
            CmbHudMask.SelectedIndex = (int)HudMaskPreset.CustomPngFile;
            _suppressUiEvents = false;
            _renderer.LoadMaskImage(dlg.FileName);
            RefreshPreviewImmediate();
        }
    }

    private void BtnClearMask_Click(object sender, RoutedEventArgs e)
    {
        RecordUndoSnapshot();
        _renderer.ClearMaskImage();
        _theme.HudMask = HudMaskPreset.None;
        TxtMaskFilePath.Text = "";
        _suppressUiEvents = true;
        CmbHudMask.SelectedIndex = 0;
        _suppressUiEvents = false;
        RefreshPreviewImmediate();
    }

    private void SliderMaskOpacity_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || _theme == null) return;
        _theme.MaskOpacity = (int)Math.Round(SliderMaskOpacity.Value);
        if (TxtMaskOpacityVal != null) TxtMaskOpacityVal.Text = $"{_theme.MaskOpacity}%";
        MarkDirty();
        RefreshPreviewImmediate();
    }

    private void CmbBezelMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || _theme == null) return;
        RecordUndoSnapshot();
        _theme.BezelMode = Math.Clamp(CmbBezelMode.SelectedIndex, 0, 2);
        RefreshPreviewImmediate();
    }

    #endregion

    #region Captura de Tela & Catálogo Online Acionável (Aba 4)

    private void ChkScreenCaptureMode_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _theme == null) return;
        RecordUndoSnapshot();
        _theme.IsScreenCaptureMode = ChkScreenCaptureMode.IsChecked == true;
        RefreshPreviewImmediate();
    }

    private void TxtCaptureRegion_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUiEvents || _theme == null) return;
        if (int.TryParse(TxtCapX.Text, out int x)) _theme.ScreenCaptureX = x;
        if (int.TryParse(TxtCapY.Text, out int y)) _theme.ScreenCaptureY = y;
        if (int.TryParse(TxtCapW.Text, out int w)) _theme.ScreenCaptureWidth = Math.Max(64, w);
        if (int.TryParse(TxtCapH.Text, out int h)) _theme.ScreenCaptureHeight = Math.Max(64, h);
        MarkDirty();
    }

    private void BtnCaptureFullScreen_Click(object sender, RoutedEventArgs e)
    {
        RecordUndoSnapshot();
        int sw = (int)SystemParameters.PrimaryScreenWidth;
        int sh = (int)SystemParameters.PrimaryScreenHeight;
        TxtCapX.Text = "0";
        TxtCapY.Text = "0";
        TxtCapW.Text = sw.ToString();
        TxtCapH.Text = sh.ToString();
        ChkScreenCaptureMode.IsChecked = true;
    }

    private void BtnCaptureCenterScreen_Click(object sender, RoutedEventArgs e)
    {
        RecordUndoSnapshot();
        int sw = (int)SystemParameters.PrimaryScreenWidth;
        int sh = (int)SystemParameters.PrimaryScreenHeight;
        int cw = 640, ch = 480;
        TxtCapX.Text = Math.Max(0, (sw - cw) / 2).ToString();
        TxtCapY.Text = Math.Max(0, (sh - ch) / 2).ToString();
        TxtCapW.Text = cw.ToString();
        TxtCapH.Text = ch.ToString();
        ChkScreenCaptureMode.IsChecked = true;
    }

    private void BtnCloudPresetId_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag != null)
        {
            TxtCloudAssetId.Text = btn.Tag.ToString() ?? "0001a";
        }
    }

    private async void BtnDownloadCloudMp4_Click(object sender, RoutedEventArgs e)
    {
        string assetId = TxtCloudAssetId.Text.Trim();
        if (string.IsNullOrEmpty(assetId)) return;

        if (CmbCloudResolution.SelectedItem is not TrccBinaryFormats.ThermalrightCloudResolution resolution) return;
        string cacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Open-TRCC",
            "CloudCache");
        TxtCloudStatus.Foreground = BrushTextNeutral;
        TxtCloudStatus.Text = string.Format(App.Translate("Baixando vídeo '{0}.mp4' ({1})..."), assetId, resolution.Label);
        BtnDownloadCloudMp4.IsEnabled = false;

        try
        {
            var res = await TrccBinaryFormats.DownloadCloudAssetDetailedAsync(assetId, resolution, isFullThemeTr: false, cacheDir);
            TxtCloudStatus.Text = res.Message;
            TxtCloudStatus.Foreground = res.Status == TrccBinaryFormats.CloudDownloadStatus.Success ? BrushStateReady : BrushTempWarn;

            if (res.Status == TrccBinaryFormats.CloudDownloadStatus.Success && res.LocalFilePath != null)
            {
                RecordUndoSnapshot();
                _theme.BackgroundMediaFile = res.LocalFilePath;
                _theme.BackgroundStyle = BackgroundStylePreset.CustomMediaOrSolid;
                TxtMediaFilePath.Text = res.LocalFilePath;
                _suppressUiEvents = true;
                CmbBackgroundStyle.SelectedIndex = 0;
                _suppressUiEvents = false;
                await ReloadVideoOrMediaAsync();
                RefreshPreviewImmediate();
            }
        }
        finally
        {
            BtnDownloadCloudMp4.IsEnabled = true;
        }
    }

    private async void BtnDownloadCloudTr_Click(object sender, RoutedEventArgs e)
    {
        string assetId = TxtCloudAssetId.Text.Trim();
        if (string.IsNullOrEmpty(assetId)) return;

        if (CmbCloudResolution.SelectedItem is not TrccBinaryFormats.ThermalrightCloudResolution resolution) return;
        string cacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Open-TRCC",
            "CloudCache");
        TxtCloudStatus.Foreground = BrushTextNeutral;
        TxtCloudStatus.Text = string.Format(App.Translate("Baixando tema '{0}.tr' ({1})..."), assetId, resolution.Label);
        BtnDownloadCloudTr.IsEnabled = false;

        try
        {
            var res = await TrccBinaryFormats.DownloadCloudAssetDetailedAsync(assetId, resolution, isFullThemeTr: true, cacheDir);
            TxtCloudStatus.Text = res.Message;
            TxtCloudStatus.Foreground = res.Status == TrccBinaryFormats.CloudDownloadStatus.Success ? BrushStateReady : BrushTempWarn;

            if (res.Status == TrccBinaryFormats.CloudDownloadStatus.Success && res.LocalFilePath != null)
            {
                string extractDir = Path.Combine(cacheDir, "Extracted_" + assetId + "_" + resolution.DirectoryCode);
                var imported = TrccBinaryFormats.ImportTrPackage(res.LocalFilePath, extractDir);
                if (imported != null)
                {
                    RecordUndoSnapshot();
                    ApplyThemeInstance(imported, preserveCurrentRotations: false);
                }
                else
                {
                    TxtCloudStatus.Text = App.Translate("O pacote .tr foi baixado, mas possui estrutura não reconhecida.");
                    TxtCloudStatus.Foreground = BrushTempWarn;
                }
            }
        }
        finally
        {
            BtnDownloadCloudTr.IsEnabled = true;
        }
    }

    #endregion

    #region Dispositivo, Calibração, Diagnóstico & Bandeja (Aba 5)

    private void CmbDriverMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || _driver == null) return;

        if (CmbDriverMode.SelectedIndex == 1 && !LcdDriver.IsRunningAsAdmin())
        {
            System.Windows.MessageBox.Show(
                App.Translate("O modo SCSI Pass-Through Direto exige abrir o Open-TRCC como Administrador para acessar volumes físicos (\\\\.\\X:).\n\nMantendo o modo Automático recomendado."),
                App.Translate("Permissão de Administrador Necessária"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);

            _suppressUiEvents = true;
            CmbDriverMode.SelectedIndex = 0;
            _suppressUiEvents = false;
            return;
        }

        var targetMode = CmbDriverMode.SelectedIndex switch
        {
            1 => LcdDriverMode.DirectScsiPassThrough,
            2 => LcdDriverMode.HighResolutionHid,
            3 => LcdDriverMode.UltrawideMonitor,
            _ => LcdDriverMode.SharedMemoryUsbLcd
        };

        try
        {
            _driver.SetMode(targetMode);
            ApplyDetectedDriverProfile();
            UpdateHeaderBadges();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"{App.Translate("Erro ao alternar modo de comunicação:")}\n{App.Translate(ex.Message)}", App.Translate("Dispositivo"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void BtnToggleCalibration_Click(object sender, RoutedEventArgs e)
    {
        _renderer.IsCalibrationMode = !_renderer.IsCalibrationMode;
        if (BtnToggleCalibration != null)
        {
            BtnToggleCalibration.Content = _renderer.IsCalibrationMode
                ? App.Translate("Desativar Padrão de Calibração")
                : App.Translate("Ativar Padrão de Calibração");
        }
        if (BtnOverviewCalibration != null)
        {
            BtnOverviewCalibration.Content = _renderer.IsCalibrationMode
                ? App.Translate("Calibração: ON")
                : App.Translate("Calibração");
        }
        RefreshPreviewImmediate();
    }

    private void BtnToggleUsbPause_Click(object sender, RoutedEventArgs e)
    {
        _driver.IsTransmissionPaused = !_driver.IsTransmissionPaused;
        UpdateHeaderBadges();
    }

    private void BtnOpenUsbLog_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            UsbDiagnosticLogger.EnsureInitialized();
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = UsbDiagnosticLogger.LogFilePath,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"{App.Translate("Erro ao abrir log:")}\n{ex.Message}", "Open-TRCC", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void BtnExportDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        var snapshot = _driver.GetDiagnostics();
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = App.Translate("Exportar Diagnóstico Técnico (.json)"),
            Filter = App.Translate("Relatório JSON (*.json)|*.json"),
            FileName = $"Open-TRCC_Diagnostico_{DateTime.Now:yyyyMMdd_HHmmss}.json"
        };

        if (dlg.ShowDialog() == true)
        {
            try
            {
                string json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(dlg.FileName, json);
                ShowToast(App.Translate("Diagnóstico exportado com sucesso!"));
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"{App.Translate("Erro ao salvar diagnóstico:")}\n{App.Translate(ex.Message)}", App.Translate("Erro"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void SliderFps_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || _theme == null) return;
        _theme.Fps = (int)Math.Round(SliderFps.Value);
        if (TxtFpsTargetVal != null) TxtFpsTargetVal.Text = $"{_theme.Fps} FPS";
        MarkDirty();
        UpdateHeaderBadges();
    }

    private void ChkBigEndianRgb565_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || _theme == null) return;
        _theme.IsBigEndianRgb565 = ChkBigEndianRgb565.IsChecked == true;
        MarkDirty();
    }

    private void BtnRestartDriver_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            CloseUltrawideWindowOnUiThread();
            _driver.Stop();
            _driver.Start();
            _driver.RefreshHandshakeStatus();
            _startupDriverError = null;
            ApplyDetectedDriverProfile();
            UpdateHeaderBadges();
        }
        catch (Exception ex)
        {
            if (ex is FileNotFoundException && !LcdDriver.IsRunningAsAdmin())
            {
                var elevate = System.Windows.MessageBox.Show(
                    App.Translate("O auxiliar USBLCD.exe não foi encontrado ao lado do Open-TRCC.\n\nDeseja tentar o transporte SCSI integrado? O Windows pedirá elevação e o Open-TRCC será reaberto como administrador."),
                    App.Translate("Auxiliar USB legado não encontrado"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information);
                if (elevate == MessageBoxResult.Yes)
                {
                    try
                    {
                        var startInfo = new System.Diagnostics.ProcessStartInfo
                        {
                            FileName = Environment.ProcessPath ?? throw new InvalidOperationException(App.Translate("Não foi possível localizar o executável do Open-TRCC.")),
                            Arguments = "--direct-scsi",
                            UseShellExecute = true,
                            Verb = "runas"
                        };
                        App.ReleaseInstanceMutexForElevatedRestart();
                        System.Diagnostics.Process.Start(startInfo);
                        _isClosingExplicit = true;
                        Close();
                        return;
                    }
                    catch (System.ComponentModel.Win32Exception startError) when (startError.NativeErrorCode == 1223)
                    {
                        // O usuário cancelou a solicitação do UAC.
                        App.ReacquireInstanceMutexAfterFailedRestart();
                    }
                    catch (Exception startError)
                    {
                        App.ReacquireInstanceMutexAfterFailedRestart();
                        System.Windows.MessageBox.Show($"{App.Translate("Não foi possível reabrir o Open-TRCC com elevação:")}\n{startError.Message}", "Open-TRCC", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
            }
            _startupDriverError = ex.Message;
            TxtOverviewDeviceStatus.Text = App.Translate("Display não conectado");
            TxtOverviewDeviceDetail.Text = App.Translate("O modo legado precisa de USBLCD.exe. Clique em Reconectar para tentar o transporte SCSI integrado.");
            TxtHeaderDriverBadge.Text = App.Translate("Display não conectado");
            HeaderStatusDot.Fill = BrushTempWarn;
            OverviewStatusDot.Fill = BrushTempWarn;
            System.Windows.MessageBox.Show($"{App.Translate("Falha ao reconectar o display:")}\n{App.Translate(ex.Message)}", App.Translate("Dispositivo"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void CmbLanguage_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || CmbLanguage.SelectedItem is not ComboBoxItem item || item.Tag is not string language)
            return;

        App.SetLanguage(language);
        App.ApplyLocalization(this);
        RefreshLocalizedMetricOptions();
        RefreshWidgetList();
        UpdateCanvasCoordinateBounds();
        PopulateUltrawideMonitorChoices();
        UpdateHeaderBadges();
        UpdateTrayMenu();
        SaveUserPreferences();
    }

    private void RefreshLocalizedMetricOptions()
    {
        int selectedIndex = CmbMetricType.SelectedIndex;
        bool previousSuppress = _suppressUiEvents;
        _suppressUiEvents = true;
        try
        {
            CmbMetricType.Items.Clear();
            foreach (var item in MetricCatalog)
                CmbMetricType.Items.Add(App.Translate(item.DisplayName));
            CmbMetricType.SelectedIndex = Math.Clamp(selectedIndex, 0, CmbMetricType.Items.Count - 1);
        }
        finally
        {
            _suppressUiEvents = previousSuppress;
        }
    }

    private void BtnResetTheme_Click(object sender, RoutedEventArgs e)
    {
        if (_hasUnsavedChanges)
        {
            var confirm = System.Windows.MessageBox.Show(
                App.Translate("Existem edições não salvas no tema atual. Deseja restaurar o tema padrão mesmo assim? (Você ainda poderá clicar em Desfazer.)"),
                App.Translate("Restaurar Tema Padrão"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;
        }

        RecordUndoSnapshot();
        ApplyThemeInstance(ThemeConfig.CreateUniversalDashboard(), preserveCurrentRotations: false);
    }

    private void ChkStartWithWindows_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        bool enable = ChkStartWithWindows.IsChecked == true;
        bool isAdmin = LcdDriver.IsRunningAsAdmin();

        if (enable && !isAdmin)
        {
            var res = System.Windows.MessageBox.Show(
                App.Translate("Deseja registrar a inicialização automática com privilégio elevado (Tarefa Agendada sem popup de UAC) para exibir CPU °C e CPU W desde o boot?\n\nSim = Reabrir como Administrador e registrar\nNão = Iniciar sem Administrador (CPU °C/W exigiriam elevação manual)"),
                App.Translate("Inicialização com o Windows"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (res == MessageBoxResult.Yes)
            {
                StartupTaskService.SetStartupEnabled(true, Environment.ProcessPath, isAdmin: false);
                BtnRelaunchAsAdmin_Click(sender, e);
                return;
            }
        }

        StartupTaskService.SetStartupEnabled(enable, Environment.ProcessPath, isAdmin);
    }

    private void ColorSwatch_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        System.Windows.Controls.TextBox? target = sender == BdPrimaryColorSwatch ? TxtWidgetColorHex
            : sender == BdSecondaryColorSwatch ? TxtWidgetSecondaryColorHex
            : sender == BdBgColorSwatch ? TxtBgColor
            : sender == BdAccentColorSwatch ? TxtAccentColor
            : null;
        if (target == null) return;

        var themeColors = new List<string>();
        void AddColorIfNew(string? hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return;
            string norm = hex.Trim().ToUpperInvariant();
            if (!themeColors.Contains(norm)) themeColors.Add(norm);
        }
        AddColorIfNew(_theme.BackgroundColorHex);
        AddColorIfNew(_theme.AccentColorHex);
        foreach (var w in _theme.Widgets)
        {
            AddColorIfNew(w.ColorHex);
            AddColorIfNew(w.SecondaryColorHex);
        }

        var picker = new StudioColorPickerPopup(
            target.Text ?? "#00F0FF",
            themeColors,
            () => _renderer.ExtractDominantBackgroundColors(5))
        {
            Owner = this
        };

        if (picker.ShowDialog() == true)
        {
            target.Text = picker.SelectedHex;
        }
    }

    private void ShowToast(string message, bool isWarning = false)
    {
        if (BdToastNotification == null || TxtToastNotification == null) return;
        TxtToastNotification.Text = message;
        BdToastNotification.BorderBrush = isWarning ? BrushTempWarn : CreateFrozenBrush(0x38, 0xBD, 0xF8);
        BdToastNotification.Visibility = Visibility.Visible;

        _toastTimer ??= new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(3)
        };
        _toastTimer.Stop();
        _toastTimer.Tick -= ToastTimer_Tick;
        _toastTimer.Tick += ToastTimer_Tick;
        _toastTimer.Start();
    }

    private void ToastTimer_Tick(object? sender, EventArgs e)
    {
        _toastTimer?.Stop();
        if (BdToastNotification != null)
        {
            BdToastNotification.Visibility = Visibility.Collapsed;
        }
    }

    private void ChkSleepOnSessionLock_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _sleepOnSessionLock = ChkSleepOnSessionLock?.IsChecked ?? true;
        _powerService.SleepOnSessionLock = _sleepOnSessionLock;
        _powerService.EvaluateSleepState();
        SaveUserPreferences();
    }

    private void ChkSleepWhenMonitorOff_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _sleepWhenMonitorOff = ChkSleepWhenMonitorOff?.IsChecked ?? true;
        _powerService.SleepWhenMonitorOff = _sleepWhenMonitorOff;
        _powerService.EvaluateSleepState();
        SaveUserPreferences();
    }

    private void SliderVideoTrim_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents) return;
        if (SliderVideoTrimStart != null && TxtVideoTrimStart != null)
            TxtVideoTrimStart.Text = SliderVideoTrimStart.Value.ToString("0.#", CultureInfo.InvariantCulture);
        if (SliderVideoTrimDuration != null && TxtVideoTrimDuration != null)
            TxtVideoTrimDuration.Text = SliderVideoTrimDuration.Value.ToString("0.#", CultureInfo.InvariantCulture);
    }

    private void BtnQuickAlign_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedWidget == null || sender is not System.Windows.Controls.Button btn) return;
        string tag = btn.Tag?.ToString() ?? "";
        RecordUndoSnapshot();

        float margin = 20f;
        switch (tag)
        {
            case "Align:Left": _selectedWidget.X = margin; break;
            case "Align:Right": _selectedWidget.X = Math.Max(margin, _renderer.CanvasWidth - margin); break;
            case "Align:Top": _selectedWidget.Y = margin; break;
            case "Align:Bottom": _selectedWidget.Y = Math.Max(margin, _renderer.CanvasHeight - margin); break;
        }
        UpdateWidgetControlValues();
        LstWidgets.Items.Refresh();
        RefreshPreviewImmediate();
    }

    private void RefreshSensorCatalogDropdowns()
    {
        if (_telemetry == null || CmbPrefGpu == null) return;
        var catalog = _telemetry.GetSensorCatalog();
        bool prev = _suppressUiEvents;
        _suppressUiEvents = true;
        try
        {
            FillSensorCombo(CmbPrefGpu, catalog.Gpus, _sensorPreferences.PreferredGpuId);
            FillSensorCombo(CmbPrefPumpFan, catalog.Fans, _sensorPreferences.PreferredPumpFanId);
            FillSensorCombo(CmbPrefCpuFan, catalog.Fans, _sensorPreferences.PreferredCpuFanId);
            FillSensorCombo(CmbPrefDisk, catalog.Disks, _sensorPreferences.PreferredDiskId);
        }
        finally
        {
            _suppressUiEvents = prev;
        }
    }

    private static void FillSensorCombo(System.Windows.Controls.ComboBox combo, IReadOnlyList<SensorOption> options, string? selectedId)
    {
        combo.Items.Clear();
        combo.Items.Add(new ComboBoxItem { Content = App.Translate("Automático"), Tag = null });
        int selectIdx = 0;
        for (int i = 0; i < options.Count; i++)
        {
            combo.Items.Add(new ComboBoxItem { Content = options[i].Label, Tag = options[i].Id });
            if (!string.IsNullOrEmpty(selectedId) && string.Equals(options[i].Id, selectedId, StringComparison.OrdinalIgnoreCase))
            {
                selectIdx = i + 1;
            }
        }
        combo.SelectedIndex = selectIdx;
    }

    private void CmbSensorMapping_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _sensorPreferences = new SensorSelectionPreferences(
            (CmbPrefGpu?.SelectedItem as ComboBoxItem)?.Tag as string,
            (CmbPrefPumpFan?.SelectedItem as ComboBoxItem)?.Tag as string,
            (CmbPrefCpuFan?.SelectedItem as ComboBoxItem)?.Tag as string,
            (CmbPrefDisk?.SelectedItem as ComboBoxItem)?.Tag as string);
        _telemetry.SelectionPreferences = _sensorPreferences;
        SaveUserPreferences();
    }

    private void BtnRefreshSensorCatalog_Click(object sender, RoutedEventArgs e) => RefreshSensorCatalogDropdowns();

    private void ChkThermalAlert_Changed(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _thermalAlertEnabled = ChkThermalAlert?.IsChecked == true;
        _renderer.ThermalAlertEnabled = _thermalAlertEnabled;
        SaveUserPreferences();
    }

    private void SliderThermalAlert_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents) return;
        if (SliderThermalAlertCpu != null) _thermalAlertCpu = (float)Math.Round(SliderThermalAlertCpu.Value);
        if (SliderThermalAlertGpu != null) _thermalAlertGpu = (float)Math.Round(SliderThermalAlertGpu.Value);
        if (TxtThermalAlertCpuVal != null) TxtThermalAlertCpuVal.Text = $"{_thermalAlertCpu:0} °C";
        if (TxtThermalAlertGpuVal != null) TxtThermalAlertGpuVal.Text = $"{_thermalAlertGpu:0} °C";
        _renderer.ThermalAlertCpuThreshold = _thermalAlertCpu;
        _renderer.ThermalAlertGpuThreshold = _thermalAlertGpu;
        SaveUserPreferences();
    }

    private void RefreshAutoProfileList()
    {
        if (LstAutoProfiles == null) return;
        LstAutoProfiles.Items.Clear();
        foreach (var rule in _autoProfileRules)
        {
            LstAutoProfiles.Items.Add($"{rule.ProcessName} → {rule.TargetTheme}");
        }
    }

    private void BtnAddAutoProfileCurrent_Click(object sender, RoutedEventArgs e)
    {
        string procName = AutoProfileService.NormalizeProcessName(TxtAutoProfileProcess?.Text);
        if (string.IsNullOrEmpty(procName))
        {
            ShowToast(App.Translate("Informe o nome do processo (ex: cs2)."), isWarning: true);
            return;
        }

        string targetName = string.IsNullOrWhiteSpace(_theme.Name) ? "0" : _theme.Name;
        _autoProfileRules.RemoveAll(r => string.Equals(r.ProcessName, procName, StringComparison.OrdinalIgnoreCase));
        _autoProfileRules.Add(new AutoProfileRule(procName, targetName));
        _autoProfileService.UpdateRules(_autoProfileRules);
        RefreshAutoProfileList();
        SaveUserPreferences();
        if (TxtAutoProfileProcess != null) TxtAutoProfileProcess.Text = "";
        ShowToast(App.Translate("Regra automática salva!"));
    }

    private void BtnRemoveAutoProfile_Click(object sender, RoutedEventArgs e)
    {
        int idx = LstAutoProfiles?.SelectedIndex ?? -1;
        if (idx < 0 || idx >= _autoProfileRules.Count) return;
        _autoProfileRules.RemoveAt(idx);
        _autoProfileService.UpdateRules(_autoProfileRules);
        RefreshAutoProfileList();
        SaveUserPreferences();
    }

    private void HandleAutoProfileChanged(AutoProfileRule? rule)
    {
        if (rule == null)
        {
            if (_preAutoProfileThemeBackup != null)
            {
                var restore = _preAutoProfileThemeBackup;
                _preAutoProfileThemeBackup = null;
                ApplyThemeInstance(restore, preserveCurrentRotations: true);
            }
            return;
        }

        _preAutoProfileThemeBackup ??= _theme.Clone();
        var presetMatch = _builtInPresets.Find(p =>
            string.Equals(p.Name, rule.TargetTheme, StringComparison.OrdinalIgnoreCase));
        if (presetMatch != null)
        {
            ApplyThemeInstance(presetMatch, preserveCurrentRotations: true);
        }
    }

    private async void LoadPresetThumbnailsAsync()
    {
        try
        {
            var thumbs = await ThemeThumbnailService.RenderPresetThumbnailsAsync(_builtInPresets);
            await Dispatcher.BeginInvoke(new Action(() =>
            {
                System.Windows.Controls.Image?[] targets =
                {
                    ImgPresetThumb0, ImgPresetThumb1, ImgPresetThumb2, ImgPresetThumb3,
                    ImgPresetThumb4, ImgPresetThumb5, ImgPresetThumb6
                };
                for (int i = 0; i < targets.Length && i < thumbs.Length; i++)
                {
                    if (targets[i] != null && thumbs[i] != null)
                    {
                        targets[i]!.Source = thumbs[i];
                    }
                }
            }));
        }
        catch { }
    }

    private void BtnOnboardingSkip_Click(object sender, RoutedEventArgs e)
    {
        _hasCompletedOnboarding = true;
        if (OnboardingOverlay != null) OnboardingOverlay.Visibility = Visibility.Collapsed;
        SaveUserPreferences();
    }

    private void BtnOnboardingApply_Click(object sender, RoutedEventArgs e)
    {
        _hasCompletedOnboarding = true;
        if (OnboardingOverlay != null) OnboardingOverlay.Visibility = Visibility.Collapsed;

        if (CmbOnboardLanguage?.SelectedItem is ComboBoxItem langItem && langItem.Tag is string lang && lang != App.CurrentLanguage)
        {
            CmbLanguage.SelectedIndex = lang == "en-US" ? 1 : 0;
        }

        if (CmbOnboardOrientation?.SelectedItem is ComboBoxItem orientItem &&
            TryParseFlexibleFloat(orientItem.Tag?.ToString(), out float angle))
        {
            ApplyDisplayChassisRotation(angle, recordUndo: false);
        }

        bool wantStartup = ChkOnboardStartupAdmin?.IsChecked == true;
        SaveUserPreferences();

        if (wantStartup)
        {
            if (LcdDriver.IsRunningAsAdmin())
            {
                StartupTaskService.SetStartupEnabled(true, Environment.ProcessPath, isAdmin: true);
                _suppressUiEvents = true;
                ChkStartWithWindows.IsChecked = true;
                _suppressUiEvents = false;
            }
            else
            {
                StartupTaskService.SetStartupEnabled(true, Environment.ProcessPath, isAdmin: false);
                BtnRelaunchAsAdmin_Click(sender, e);
            }
        }
    }

    private void BdCpuLiveCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_telemetry.RequiresElevationForThermalSensors && !LcdDriver.IsRunningAsAdmin())
        {
            BtnRelaunchAsAdmin_Click(sender, e);
        }
    }

    private void BtnRelaunchAsAdmin_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var startInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = Environment.ProcessPath ?? throw new InvalidOperationException(App.Translate("Não foi possível localizar o executável do Open-TRCC.")),
                UseShellExecute = true,
                Verb = "runas"
            };
            App.ReleaseInstanceMutexForElevatedRestart();
            System.Diagnostics.Process.Start(startInfo);
            _isClosingExplicit = true;
            Close();
        }
        catch (System.ComponentModel.Win32Exception startError) when (startError.NativeErrorCode == 1223)
        {
            App.ReacquireInstanceMutexAfterFailedRestart();
        }
        catch (Exception startError)
        {
            App.ReacquireInstanceMutexAfterFailedRestart();
            System.Windows.MessageBox.Show($"{App.Translate("Não foi possível reabrir o Open-TRCC com elevação:")}\n{startError.Message}", "Open-TRCC", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static void CleanupStaleImportedThemes(params string?[] activeMediaPaths)
    {
        try
        {
            string importedDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Open-TRCC",
                "ImportedThemes");
            if (!Directory.Exists(importedDir)) return;

            var activeDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string? mediaPath in activeMediaPaths)
            {
                if (!string.IsNullOrWhiteSpace(mediaPath))
                {
                    string? parent = Path.GetDirectoryName(Path.GetFullPath(mediaPath));
                    if (!string.IsNullOrEmpty(parent)) activeDirs.Add(parent.TrimEnd('\\'));
                }
            }

            DateTime cutoffUtc = DateTime.UtcNow.AddDays(-1);
            foreach (string dir in Directory.EnumerateDirectories(importedDir))
            {
                try
                {
                    string fullDir = Path.GetFullPath(dir).TrimEnd('\\');
                    if (activeDirs.Contains(fullDir)) continue;

                    var info = new DirectoryInfo(fullDir);
                    if ((info.Name.StartsWith("Package_", StringComparison.OrdinalIgnoreCase) || Guid.TryParse(info.Name, out _)) &&
                        info.LastWriteTimeUtc < cutoffUtc)
                    {
                        info.Delete(recursive: true);
                    }
                }
                catch { }
            }
        }
        catch { }
    }

    private void BtnMinimizeToTray_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _notifyIcon?.ShowBalloonTip(1500, "Open-TRCC", App.Translate("Rodando na bandeja do sistema."), System.Windows.Forms.ToolTipIcon.Info);
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        FlushLastSessionThemeSave();
        if (!_isClosingExplicit)
        {
            e.Cancel = true;
            Hide();
            _notifyIcon?.ShowBalloonTip(1500, "Open-TRCC", App.Translate("O aplicativo continua ativo na bandeja do sistema."), System.Windows.Forms.ToolTipIcon.Info);
        }
        else
        {
            base.OnClosing(e);
        }
    }

    private void ExitApplication()
    {
        FlushLastSessionThemeSave();
        _isClosingExplicit = true;
        _renderCts.Cancel();
        try { _renderLoopTask?.Wait(400); } catch { }
        _autoProfileService.Dispose();
        _powerService.Dispose();
        CloseUltrawideWindowOnUiThread();
        _notifyIcon?.Dispose();
        _driver.Dispose();
        _telemetry.Dispose();
        _renderer.Dispose();

        System.Windows.Application.Current.Shutdown();
    }

    #endregion
}
