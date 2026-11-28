using System;
using System.Collections.Generic;
using WatercoolerLcd.Core;

namespace WatercoolerLcd.Renderer;

public enum MetricType
{
    CpuTemperature,
    GpuTemperature,
    CpuUsage,
    GpuUsage,
    RamUsage,
    Time,
    CustomText,
    // Novos sensores desbloqueados via Engenharia Reversa (UCSystemInfo)
    CpuClockMhz,
    CpuPowerWatts,
    CpuVoltage,
    GpuHotSpotTemperature,
    GpuMemoryUsage,
    GpuClockMhz,
    GpuPowerWatts,
    GpuFanRpm,
    RamUsedGb,
    RamClockMhz,
    CpuFanRpm,
    PumpFanRpm,
    DiskTemperature,
    DiskUsage,
    DiskReadRate,
    DiskWriteRate,
    NetDownload,
    NetUpload,
    TimeWithSeconds,
    Date
}

public enum WidgetDisplayType
{
    CircularGauge,
    BarMeter,
    TextOnly,
    DualRingGauge,
    MiniSparkline,
    DigitalCard
}

public enum BackgroundStylePreset
{
    CustomMediaOrSolid = 0,
    WarframeMechaCore = 1,
    CyberpunkGrid = 2,
    SynthwaveHorizon = 3,
    MatrixDigitalRain = 4,
    MinimalistCarbon = 5
}

public enum MediaFitMode
{
    FillProportional = 0,     // Proporcional automático (preencher toda a tela sem distorcer)
    ContainProportional = 1,  // Proporcional automático (caber inteiro na tela sem cortar)
    FitWidthOnly = 2,         // Baseado somente na largura
    FitHeightOnly = 3,        // Baseado somente na altura
    StretchToFill = 4         // Esticar largura e altura
}

public enum HudMaskPreset
{
    None = 0,
    CustomPngFile = 1,
    WarframeMechaFrame = 2,
    CyberpunkHudBrackets = 3,
    DualReactorRings = 4,
    GlassDashboardCards = 5,
    RogTacticalGrid = 6
}

public enum WidgetGizmoHandle
{
    None = 0,
    BodyMove = 1,
    RotateKnob = 2,
    TopLeft = 3,
    TopRight = 4,
    BottomLeft = 5,
    BottomRight = 6,
    Left = 7,
    Right = 8,
    Top = 9,
    Bottom = 10
}

public class TelemetryWidgetConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public MetricType Metric { get; set; } = MetricType.CpuTemperature;
    public WidgetDisplayType DisplayType { get; set; } = WidgetDisplayType.CircularGauge;

    // Posicionamento livre em pixels (0 a 320 na horizontal, 0 a 240 na vertical)
    public float X { get; set; } = 80f;
    public float Y { get; set; } = 120f;

    // Rotação individual da telemetria em graus (0..360)
    public float RotationDegrees { get; set; } = 0f;

    public float Scale { get; set; } = 1.0f;
    public string ColorHex { get; set; } = "#00F0FF";
    public string SecondaryColorHex { get; set; } = "#1E293B";
    public bool UseDynamicTempColor { get; set; } = true;
    public string Label { get; set; } = "CPU";
    public string Unit { get; set; } = "°C";
    public string FontFamily { get; set; } = "Segoe UI";
    public bool IsBold { get; set; } = true;
    public float FontSize { get; set; } = 15f;
    public float GaugeRadius { get; set; } = 42f;
    public float GaugeThickness { get; set; } = 6f;
    public float Width { get; set; } = 96f;
    public float Height { get; set; } = 36f;
    public string CustomTextValue { get; set; } = "";
    public bool ShowShadow { get; set; } = true;
    public bool IsVisible { get; set; } = true;
    public bool IsLocked { get; set; } = false;

    public TelemetryWidgetConfig Clone()
    {
        return new TelemetryWidgetConfig
        {
            Id = Guid.NewGuid().ToString("N")[..8],
            Metric = Metric,
            DisplayType = DisplayType,
            X = X,
            Y = Y,
            RotationDegrees = RotationDegrees,
            Scale = Scale,
            ColorHex = ColorHex,
            SecondaryColorHex = SecondaryColorHex,
            UseDynamicTempColor = UseDynamicTempColor,
            Label = Label,
            Unit = Unit,
            FontFamily = FontFamily,
            IsBold = IsBold,
            FontSize = FontSize,
            GaugeRadius = GaugeRadius,
            GaugeThickness = GaugeThickness,
            Width = Width,
            Height = Height,
            CustomTextValue = CustomTextValue,
            ShowShadow = ShowShadow,
            IsVisible = IsVisible,
            IsLocked = IsLocked
        };
    }

    public static string FormatDisplayTypeLabel(WidgetDisplayType type) => type switch
    {
        WidgetDisplayType.CircularGauge => "Arco",
        WidgetDisplayType.DualRingGauge => "Anel Duplo",
        WidgetDisplayType.BarMeter => "Barra",
        WidgetDisplayType.MiniSparkline => "Gráfico",
        WidgetDisplayType.DigitalCard => "Card",
        _ => "Texto"
    };

    public string FriendlyTitle =>
        Metric == MetricType.CustomText
            ? $"Texto: \"{(string.IsNullOrWhiteSpace(CustomTextValue) ? Label : CustomTextValue)}\""
            : string.IsNullOrWhiteSpace(Label)
                ? Metric switch
                {
                    MetricType.Time or MetricType.TimeWithSeconds => "Relógio",
                    MetricType.Date => "Data",
                    _ => Metric.ToString()
                }
                : Label;

    public string DisplaySummary
    {
        get
        {
            string statePrefix = !IsVisible ? "[Oculto] " : (IsLocked ? "[Fixo] " : "");
            return $"{statePrefix}{FriendlyTitle} • {FormatDisplayTypeLabel(DisplayType)} ({X:0}, {Y:0})";
        }
    }
}

public class ThemeConfig
{
    public string Name { get; set; } = "Frozen Warframe Mecha Pro";
    // Native canvas dimensions used when this theme was last edited. Older JSON/.dc themes
    // omit these fields and therefore migrate from the historical 320x240 coordinate space.
    public int CanvasWidth { get; set; } = 320;
    public int CanvasHeight { get; set; } = 240;
    public LcdRotation ScreenRotation { get; set; } = LcdRotation.Deg0;

    /// <summary>
    /// Ângulo físico de montagem do chassi/display na prévia do estúdio (0..360°).
    /// Gira o display inteiro na prévia (a imagem acompanha junto), sem alterar os bytes enviados ao USB.
    /// </summary>
    public float DisplayChassisRotationDegrees { get; set; } = 0f;

    /// <summary>
    /// Rotação do conteúdo renderizado dentro do display (0..360°), aplicada na prévia e no envio USB.
    /// </summary>
    public float ImageRotationDegrees { get; set; } = 0f;

    public float GetEffectiveImageRotationDegrees()
    {
        if (MathF.Abs(ImageRotationDegrees) > 0.01f)
        {
            return (ImageRotationDegrees % 360f + 360f) % 360f;
        }

        return ScreenRotation != LcdRotation.Deg0
            ? (float)ScreenRotation
            : 0f;
    }

    public void SetEffectiveImageRotationDegrees(float degrees)
    {
        float normalized = (degrees % 360f + 360f) % 360f;
        if (MathF.Abs(normalized - 360f) < 0.05f) normalized = 0f;
        ImageRotationDegrees = normalized;
        ScreenRotation = normalized switch
        {
            >= 89.5f and <= 90.5f => LcdRotation.Deg90,
            >= 179.5f and <= 180.5f => LcdRotation.Deg180,
            >= 269.5f and <= 270.5f => LcdRotation.Deg270,
            _ => LcdRotation.Deg0
        };
    }

    // Camada 4: Brilho por Software (0 a 100%, descoberto em UCScreenImage.GenerateImage) e Bezel
    public int Brightness { get; set; } = 100;
    public int BezelMode { get; set; } = 0; // 0 = Sem Borda, 1 = Cantos Arredondados, 2 = Chanfro Mecha
    public bool IsBigEndianRgb565 { get; set; } = false;

    // Camada 1: Fundo (Shader Animado, Vídeo MP4, GIF, Theme.zt, Imagem ou Captura de Tela)
    public BackgroundStylePreset BackgroundStyle { get; set; } = BackgroundStylePreset.WarframeMechaCore;
    public string? BackgroundMediaFile { get; set; } = null;
    public MediaFitMode BackgroundFitMode { get; set; } = MediaFitMode.FillProportional;
    public float BackgroundOffsetX { get; set; } = 0f; // -100..+100%
    public float BackgroundOffsetY { get; set; } = 0f; // -100..+100%
    public float VideoTrimStartSeconds { get; set; } = 0f;
    public float VideoTrimDurationSeconds { get; set; } = 10f;
    public bool IsLoop { get; set; } = true;
    public int Fps { get; set; } = 30;
    public string BackgroundColorHex { get; set; } = "#090D16";
    public string AccentColorHex { get; set; } = "#00F0FF";

    // Modo Espelhamento de Tela ("Push Flow" / UCTouPingXianShi)
    public bool IsScreenCaptureMode { get; set; } = false;
    public int ScreenCaptureX { get; set; } = 0;
    public int ScreenCaptureY { get; set; } = 0;
    public int ScreenCaptureWidth { get; set; } = 640;
    public int ScreenCaptureHeight { get; set; } = 480;

    // Camada 2: Máscara PNG Transparente (01.png) ou Preset HUD Vetorial
    public HudMaskPreset HudMask { get; set; } = HudMaskPreset.WarframeMechaFrame;
    public string? MaskPngFile { get; set; } = null;
    public int MaskOpacity { get; set; } = 100;
    public float MaskOffsetX { get; set; } = 0f;
    public float MaskOffsetY { get; set; } = 0f;

    // Camada 3: Lista de Widgets de Telemetria
    public List<TelemetryWidgetConfig> Widgets { get; set; } = new();

    public ThemeConfig Clone() => new()
    {
        Name = Name,
        CanvasWidth = CanvasWidth,
        CanvasHeight = CanvasHeight,
        ScreenRotation = ScreenRotation,
        DisplayChassisRotationDegrees = DisplayChassisRotationDegrees,
        ImageRotationDegrees = ImageRotationDegrees,
        Brightness = Brightness,
        BezelMode = BezelMode,
        IsBigEndianRgb565 = IsBigEndianRgb565,
        BackgroundStyle = BackgroundStyle,
        BackgroundMediaFile = BackgroundMediaFile,
        BackgroundFitMode = BackgroundFitMode,
        BackgroundOffsetX = BackgroundOffsetX,
        BackgroundOffsetY = BackgroundOffsetY,
        VideoTrimStartSeconds = VideoTrimStartSeconds,
        VideoTrimDurationSeconds = VideoTrimDurationSeconds,
        IsLoop = IsLoop,
        Fps = Fps,
        BackgroundColorHex = BackgroundColorHex,
        AccentColorHex = AccentColorHex,
        IsScreenCaptureMode = IsScreenCaptureMode,
        ScreenCaptureX = ScreenCaptureX,
        ScreenCaptureY = ScreenCaptureY,
        ScreenCaptureWidth = ScreenCaptureWidth,
        ScreenCaptureHeight = ScreenCaptureHeight,
        HudMask = HudMask,
        MaskPngFile = MaskPngFile,
        MaskOpacity = MaskOpacity,
        MaskOffsetX = MaskOffsetX,
        MaskOffsetY = MaskOffsetY,
        Widgets = Widgets.Select(widget => widget.Clone()).ToList()
    };

    public static ThemeConfig CreateDefaultDualGauge() => CreateUniversalDashboard();

    public static ThemeConfig CreateUniversalDashboard()
    {
        var theme = CreateMinimalistGlassStudio();
        theme.Name = "Painel universal Thermalright";
        theme.BezelMode = 0;
        theme.HudMask = HudMaskPreset.None;
        theme.BackgroundColorHex = "#0B1018";
        theme.AccentColorHex = "#38BDF8";
        return theme;
    }

    public static List<ThemeConfig> GetBuiltInPresets()
    {
        return new List<ThemeConfig>
        {
            CreateUniversalDashboard(),
            CreateWarframeMechaPro(),
            CreateCyberpunkNightCity(),
            CreateMinimalistGlassStudio(),
            CreateReactorSparklineDashboard(),
            CreateSynthwaveOutrun(),
            CreateClassicDualGauge()
        };
    }

    public static ThemeConfig CreateWarframeMechaPro()
    {
        return new ThemeConfig
        {
            Name = "Frozen Warframe Mecha Pro",
            ScreenRotation = LcdRotation.Deg0,
            Brightness = 100,
            BezelMode = 2,
            BackgroundStyle = BackgroundStylePreset.WarframeMechaCore,
            HudMask = HudMaskPreset.WarframeMechaFrame,
            BackgroundColorHex = "#070B14",
            AccentColorHex = "#00F0FF",
            Fps = 30,
            Widgets = new List<TelemetryWidgetConfig>
            {
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.Time,
                    DisplayType = WidgetDisplayType.TextOnly,
                    Label = "FROZEN WARFRAME",
                    X = 160f,
                    Y = 22f,
                    ColorHex = "#E2E8F0",
                    FontSize = 11f
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.CpuTemperature,
                    DisplayType = WidgetDisplayType.DualRingGauge,
                    Label = "CPU CORE",
                    Unit = "°C",
                    X = 76f,
                    Y = 112f,
                    ColorHex = "#00F0FF",
                    SecondaryColorHex = "#38BDF8",
                    UseDynamicTempColor = true,
                    GaugeRadius = 46f,
                    GaugeThickness = 6f,
                    FontSize = 16f
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.GpuTemperature,
                    DisplayType = WidgetDisplayType.DualRingGauge,
                    Label = "GPU CORE",
                    Unit = "°C",
                    X = 244f,
                    Y = 112f,
                    ColorHex = "#FF2E93",
                    SecondaryColorHex = "#F43F5E",
                    UseDynamicTempColor = true,
                    GaugeRadius = 46f,
                    GaugeThickness = 6f,
                    FontSize = 16f
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.CpuPowerWatts,
                    DisplayType = WidgetDisplayType.DigitalCard,
                    Label = "CPU W",
                    Unit = "W",
                    X = 62f,
                    Y = 202f,
                    Width = 86f,
                    Height = 32f,
                    ColorHex = "#00F0FF",
                    UseDynamicTempColor = false,
                    FontSize = 13f
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.RamUsage,
                    DisplayType = WidgetDisplayType.DigitalCard,
                    Label = "DDR RAM",
                    Unit = "%",
                    X = 160f,
                    Y = 202f,
                    Width = 86f,
                    Height = 32f,
                    ColorHex = "#A855F7",
                    UseDynamicTempColor = false,
                    FontSize = 13f
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.GpuPowerWatts,
                    DisplayType = WidgetDisplayType.DigitalCard,
                    Label = "GPU W",
                    Unit = "W",
                    X = 258f,
                    Y = 202f,
                    Width = 86f,
                    Height = 32f,
                    ColorHex = "#FF2E93",
                    UseDynamicTempColor = false,
                    FontSize = 13f
                }
            }
        };
    }

    public static ThemeConfig CreateCyberpunkNightCity()
    {
        return new ThemeConfig
        {
            Name = "Cyberpunk 2077 Night City",
            ScreenRotation = LcdRotation.Deg0,
            Brightness = 100,
            BezelMode = 2,
            BackgroundStyle = BackgroundStylePreset.CyberpunkGrid,
            HudMask = HudMaskPreset.CyberpunkHudBrackets,
            BackgroundColorHex = "#0D0914",
            AccentColorHex = "#FCEE09",
            Fps = 30,
            Widgets = new List<TelemetryWidgetConfig>
            {
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.TimeWithSeconds,
                    DisplayType = WidgetDisplayType.TextOnly,
                    Label = "NC-SYS //",
                    X = 160f,
                    Y = 24f,
                    ColorHex = "#FCEE09",
                    UseDynamicTempColor = false,
                    FontSize = 13f
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.CpuTemperature,
                    DisplayType = WidgetDisplayType.CircularGauge,
                    Label = "CPU TEMP",
                    Unit = "°C",
                    X = 82f,
                    Y = 104f,
                    ColorHex = "#00F0FF",
                    UseDynamicTempColor = false,
                    GaugeRadius = 42f,
                    GaugeThickness = 6f,
                    FontSize = 15f
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.GpuTemperature,
                    DisplayType = WidgetDisplayType.CircularGauge,
                    Label = "GPU TEMP",
                    Unit = "°C",
                    X = 238f,
                    Y = 104f,
                    ColorHex = "#FCEE09",
                    UseDynamicTempColor = false,
                    GaugeRadius = 42f,
                    GaugeThickness = 6f,
                    FontSize = 15f
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.CpuUsage,
                    DisplayType = WidgetDisplayType.BarMeter,
                    Label = "CPU LOAD",
                    Unit = "%",
                    X = 88f,
                    Y = 182f,
                    Width = 128f,
                    Height = 20f,
                    ColorHex = "#00F0FF",
                    UseDynamicTempColor = false
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.GpuUsage,
                    DisplayType = WidgetDisplayType.BarMeter,
                    Label = "GPU LOAD",
                    Unit = "%",
                    X = 232f,
                    Y = 182f,
                    Width = 128f,
                    Height = 20f,
                    ColorHex = "#FF0055",
                    UseDynamicTempColor = false
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.CpuClockMhz,
                    DisplayType = WidgetDisplayType.TextOnly,
                    Label = "CLK:",
                    Unit = "MHz",
                    X = 160f,
                    Y = 216f,
                    ColorHex = "#FCEE09",
                    UseDynamicTempColor = false,
                    FontSize = 12f
                }
            }
        };
    }

    public static ThemeConfig CreateMinimalistGlassStudio()
    {
        return new ThemeConfig
        {
            Name = "Minimalist Glass Dashboard",
            ScreenRotation = LcdRotation.Deg0,
            Brightness = 100,
            BezelMode = 1,
            BackgroundStyle = BackgroundStylePreset.MinimalistCarbon,
            HudMask = HudMaskPreset.GlassDashboardCards,
            BackgroundColorHex = "#0B0F17",
            AccentColorHex = "#38BDF8",
            Fps = 30,
            Widgets = new List<TelemetryWidgetConfig>
            {
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.Time,
                    DisplayType = WidgetDisplayType.TextOnly,
                    Label = "",
                    X = 160f,
                    Y = 30f,
                    ColorHex = "#F8FAFC",
                    UseDynamicTempColor = false,
                    FontSize = 22f
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.CpuTemperature,
                    DisplayType = WidgetDisplayType.DigitalCard,
                    Label = "CPU TEMP",
                    Unit = "°C",
                    X = 64f,
                    Y = 98f,
                    Width = 92f,
                    Height = 46f,
                    ColorHex = "#38BDF8",
                    UseDynamicTempColor = true,
                    FontSize = 16f
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.GpuTemperature,
                    DisplayType = WidgetDisplayType.DigitalCard,
                    Label = "GPU TEMP",
                    Unit = "°C",
                    X = 160f,
                    Y = 98f,
                    Width = 92f,
                    Height = 46f,
                    ColorHex = "#F43F5E",
                    UseDynamicTempColor = true,
                    FontSize = 16f
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.RamUsedGb,
                    DisplayType = WidgetDisplayType.DigitalCard,
                    Label = "RAM USED",
                    Unit = "GB",
                    X = 256f,
                    Y = 98f,
                    Width = 92f,
                    Height = 46f,
                    ColorHex = "#A855F7",
                    UseDynamicTempColor = false,
                    FontSize = 16f
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.CpuUsage,
                    DisplayType = WidgetDisplayType.DigitalCard,
                    Label = "CPU LOAD",
                    Unit = "%",
                    X = 64f,
                    Y = 158f,
                    Width = 92f,
                    Height = 46f,
                    ColorHex = "#34D399",
                    UseDynamicTempColor = false,
                    FontSize = 15f
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.GpuUsage,
                    DisplayType = WidgetDisplayType.DigitalCard,
                    Label = "GPU LOAD",
                    Unit = "%",
                    X = 160f,
                    Y = 158f,
                    Width = 92f,
                    Height = 46f,
                    ColorHex = "#FB923C",
                    UseDynamicTempColor = false,
                    FontSize = 15f
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.NetDownload,
                    DisplayType = WidgetDisplayType.DigitalCard,
                    Label = "NET DOWN",
                    Unit = "KB/s",
                    X = 256f,
                    Y = 158f,
                    Width = 92f,
                    Height = 46f,
                    ColorHex = "#2DD4BF",
                    UseDynamicTempColor = false,
                    FontSize = 13f
                }
            }
        };
    }

    public static ThemeConfig CreateReactorSparklineDashboard()
    {
        return new ThemeConfig
        {
            Name = "Reactor Sparkline Monitor",
            ScreenRotation = LcdRotation.Deg0,
            Brightness = 100,
            BezelMode = 2,
            BackgroundStyle = BackgroundStylePreset.MatrixDigitalRain,
            HudMask = HudMaskPreset.RogTacticalGrid,
            BackgroundColorHex = "#06100E",
            AccentColorHex = "#10B981",
            Fps = 30,
            Widgets = new List<TelemetryWidgetConfig>
            {
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.CpuTemperature,
                    DisplayType = WidgetDisplayType.MiniSparkline,
                    Label = "CPU TEMP",
                    Unit = "°C",
                    X = 88f,
                    Y = 66f,
                    Width = 136f,
                    Height = 52f,
                    ColorHex = "#10B981",
                    UseDynamicTempColor = false,
                    FontSize = 15f
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.GpuTemperature,
                    DisplayType = WidgetDisplayType.MiniSparkline,
                    Label = "GPU TEMP",
                    Unit = "°C",
                    X = 232f,
                    Y = 66f,
                    Width = 136f,
                    Height = 52f,
                    ColorHex = "#06B6D4",
                    UseDynamicTempColor = false,
                    FontSize = 15f
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.CpuUsage,
                    DisplayType = WidgetDisplayType.MiniSparkline,
                    Label = "CPU LOAD",
                    Unit = "%",
                    X = 88f,
                    Y = 134f,
                    Width = 136f,
                    Height = 52f,
                    ColorHex = "#34D399",
                    UseDynamicTempColor = false,
                    FontSize = 15f
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.GpuUsage,
                    DisplayType = WidgetDisplayType.MiniSparkline,
                    Label = "GPU LOAD",
                    Unit = "%",
                    X = 232f,
                    Y = 134f,
                    Width = 136f,
                    Height = 52f,
                    ColorHex = "#38BDF8",
                    UseDynamicTempColor = false,
                    FontSize = 15f
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.RamUsage,
                    DisplayType = WidgetDisplayType.BarMeter,
                    Label = "RAM",
                    Unit = "%",
                    X = 88f,
                    Y = 200f,
                    Width = 132f,
                    Height = 20f,
                    ColorHex = "#10B981",
                    UseDynamicTempColor = false
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.TimeWithSeconds,
                    DisplayType = WidgetDisplayType.DigitalCard,
                    Label = "SYS CLOCK",
                    X = 232f,
                    Y = 200f,
                    Width = 132f,
                    Height = 28f,
                    ColorHex = "#10B981",
                    UseDynamicTempColor = false,
                    FontSize = 13f
                }
            }
        };
    }

    public static ThemeConfig CreateSynthwaveOutrun()
    {
        return new ThemeConfig
        {
            Name = "Synthwave Outrun 1984",
            ScreenRotation = LcdRotation.Deg0,
            Brightness = 100,
            BezelMode = 1,
            BackgroundStyle = BackgroundStylePreset.SynthwaveHorizon,
            HudMask = HudMaskPreset.DualReactorRings,
            BackgroundColorHex = "#120428",
            AccentColorHex = "#FF007F",
            Fps = 30,
            Widgets = new List<TelemetryWidgetConfig>
            {
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.Time,
                    DisplayType = WidgetDisplayType.TextOnly,
                    Label = "",
                    X = 160f,
                    Y = 30f,
                    ColorHex = "#00F0FF",
                    UseDynamicTempColor = false,
                    FontSize = 20f
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.CpuTemperature,
                    DisplayType = WidgetDisplayType.CircularGauge,
                    Label = "CPU",
                    Unit = "°C",
                    X = 82f,
                    Y = 122f,
                    ColorHex = "#00F0FF",
                    UseDynamicTempColor = false,
                    GaugeRadius = 46f,
                    GaugeThickness = 6f
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.GpuTemperature,
                    DisplayType = WidgetDisplayType.CircularGauge,
                    Label = "GPU",
                    Unit = "°C",
                    X = 238f,
                    Y = 122f,
                    ColorHex = "#FF007F",
                    UseDynamicTempColor = false,
                    GaugeRadius = 46f,
                    GaugeThickness = 6f
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.RamUsage,
                    DisplayType = WidgetDisplayType.BarMeter,
                    Label = "MEMORY",
                    Unit = "%",
                    X = 160f,
                    Y = 208f,
                    Width = 180f,
                    Height = 18f,
                    ColorHex = "#FF9E00",
                    UseDynamicTempColor = false
                }
            }
        };
    }

    public static ThemeConfig CreateClassicDualGauge()
    {
        return new ThemeConfig
        {
            Name = "Cyber Dual Gauges (Clássico)",
            ScreenRotation = LcdRotation.Deg0,
            Brightness = 100,
            BackgroundStyle = BackgroundStylePreset.CustomMediaOrSolid,
            HudMask = HudMaskPreset.None,
            BackgroundColorHex = "#0D0D12",
            AccentColorHex = "#00F0FF",
            IsLoop = true,
            Fps = 30,
            Widgets = new List<TelemetryWidgetConfig>
            {
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.CpuTemperature,
                    DisplayType = WidgetDisplayType.CircularGauge,
                    Label = "CPU",
                    Unit = "°C",
                    X = 90f,
                    Y = 124f,
                    ColorHex = "#00F0FF",
                    UseDynamicTempColor = true,
                    GaugeRadius = 46f,
                    GaugeThickness = 6f
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.GpuTemperature,
                    DisplayType = WidgetDisplayType.CircularGauge,
                    Label = "GPU",
                    Unit = "°C",
                    X = 230f,
                    Y = 124f,
                    ColorHex = "#FF0077",
                    UseDynamicTempColor = true,
                    GaugeRadius = 46f,
                    GaugeThickness = 6f
                },
                new TelemetryWidgetConfig
                {
                    Metric = MetricType.Time,
                    DisplayType = WidgetDisplayType.TextOnly,
                    Label = "",
                    X = 160f,
                    Y = 38f,
                    ColorHex = "#FFFFFF",
                    FontSize = 18f
                }
            }
        };
    }
}
