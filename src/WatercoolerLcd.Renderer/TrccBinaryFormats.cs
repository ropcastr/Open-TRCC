using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using SkiaSharp;
using WatercoolerLcd.Core;

namespace WatercoolerLcd.Renderer;

/// <summary>
/// Implementa a leitura, escrita e conversão exata dos formatos binários proprietários da Thermalright
/// descobertos via engenharia reversa de TRCC.CZTV.FormCZTV e TRCC.DCUserControl.UCVideoCut:
/// - config1.dc (Configuração de tema e widgets UCXiTongXianShiSub)
/// - Theme.zt (Sequência animada de quadros JPEG com tempos individuais em ms)
/// - .tr / .lzt (Pacote completo de exportação/importação de tema)
/// - Download em nuvem de http://www.czhorde.cc/tr/ (bj320240 / zt320240)
/// </summary>
public static class TrccBinaryFormats
{
    public const byte MagicByte320x240 = 0xDC; // 220

    public sealed record ThermalrightCloudResolution(string Label, string DirectoryCode, int Width, int Height);

    public static IReadOnlyList<ThermalrightCloudResolution> SupportedCloudResolutions { get; } =
    [
        new("240 × 240", "240240", 240, 240),
        new("240 × 320", "240320", 240, 320),
        new("320 × 240", "320240", 320, 240),
        new("320 × 320", "320320", 320, 320),
        new("360 × 360", "360360", 360, 360),
        new("480 × 480", "480480", 480, 480),
        new("640 × 480", "640480", 640, 480),
        new("480 × 640", "480640", 480, 640),
        new("640 × 172", "640172", 640, 172),
        new("172 × 640", "172640", 172, 640),
        new("800 × 480", "800480", 800, 480),
        new("480 × 800", "480800", 480, 800),
        new("854 × 480", "854480", 854, 480),
        new("480 × 854", "480854", 480, 854),
        new("960 × 540", "960540", 960, 540),
        new("540 × 960", "540960", 540, 960),
        new("960 × 320", "960320", 960, 320),
        new("320 × 960", "320960", 320, 960),
        new("1280 × 480", "1280480", 1280, 480),
        new("480 × 1280", "4801280", 480, 1280),
        new("1600 × 720", "1600720", 1600, 720),
        new("1600 × 720 (variante U)", "1600720u", 1600, 720),
        new("1600 × 720 (variante L)", "1600720l", 1600, 720),
        new("1920 × 462", "1920462", 1920, 462),
        new("462 × 1920", "4621920", 462, 1920),
        new("1920 × 480", "1920480", 1920, 480),
        new("480 × 1920", "4801920", 480, 1920)
    ];

    #region Theme.zt (Animated JPEG Sequence Format)

    /// <summary>
    /// Lê um arquivo oficial Theme.zt (Magic 0xDC + Int32 FrameCount + Int32[FrameCount] DelaysMs + [Int32 Size + JPEG Bytes]*).
    /// </summary>
    public static List<SKBitmap>? LoadThemeZtFrames(string ztFilePath, int targetWidth, int targetHeight, out int avgFps)
    {
        avgFps = 25;
        if (!File.Exists(ztFilePath)) return null;

        try
        {
            using var fs = new FileStream(ztFilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var br = new BinaryReader(fs);

            byte magic = br.ReadByte();
            if (magic != MagicByte320x240) return null;

            int frameCount = br.ReadInt32();
            if (frameCount <= 0 || frameCount > 5000) return null;

            int totalDelayMs = 0;
            for (int i = 0; i < frameCount; i++)
            {
                int delay = br.ReadInt32();
                totalDelayMs += delay > 0 ? delay : 40;
            }

            int avgDelay = Math.Max(16, totalDelayMs / frameCount);
            avgFps = Math.Clamp(1000 / avgDelay, 5, 60);

            var frames = new List<SKBitmap>(frameCount);
            for (int i = 0; i < frameCount; i++)
            {
                if (fs.Position >= fs.Length) break;
                int byteLen = br.ReadInt32();
                if (byteLen <= 0 || byteLen > 5_000_000) break;

                byte[] jpgBytes = br.ReadBytes(byteLen);
                using var decoded = SKBitmap.Decode(jpgBytes);
                if (decoded != null)
                {
                    if (targetWidth <= 0 || targetHeight <= 0 ||
                        (decoded.Width == targetWidth && decoded.Height == targetHeight))
                    {
                        frames.Add(decoded.Copy());
                    }
                    else
                    {
                        var resized = new SKBitmap(targetWidth, targetHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
                        using (var c = new SKCanvas(resized))
                        {
                            c.Clear(SKColors.Black);
                            c.DrawBitmap(decoded, new SKRect(0, 0, targetWidth, targetHeight));
                        }
                        frames.Add(resized);
                    }
                }
            }

            return frames.Count > 0 ? frames : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Exporta uma lista de quadros SKBitmap para o formato binário oficial Theme.zt (JPEG qualidade 95).
    /// </summary>
    public static bool SaveThemeZtFile(string outputZtPath, IReadOnlyList<SKBitmap> frames, int fps = 25)
    {
        if (frames == null || frames.Count == 0) return false;
        try
        {
            int delayMs = Math.Max(16, 1000 / Math.Max(1, fps));
            using var fs = new FileStream(outputZtPath, FileMode.Create, FileAccess.Write);
            using var bw = new BinaryWriter(fs);

            bw.Write(MagicByte320x240); // 0xDC
            bw.Write(frames.Count);
            for (int i = 0; i < frames.Count; i++)
            {
                bw.Write(delayMs);
            }

            for (int i = 0; i < frames.Count; i++)
            {
                using var img = SKImage.FromBitmap(frames[i]);
                using var encoded = img.Encode(SKEncodedImageFormat.Jpeg, 95);
                byte[] jpgBytes = encoded.ToArray();
                bw.Write(jpgBytes.Length);
                bw.Write(jpgBytes);
            }

            bw.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    #endregion

    #region config1.dc (Official Theme Configuration File)

    /// <summary>
    /// Carrega um diretório de tema oficial do TRCC contendo config1.dc, 00.png (fundo), 01.png (máscara) e Theme.zt.
    /// </summary>
    public static ThemeConfig? LoadFromTrccConfigDc(string configDcFilePath)
    {
        if (!File.Exists(configDcFilePath)) return null;
        string dir = Path.GetDirectoryName(configDcFilePath) ?? "";
        string themeName = new DirectoryInfo(dir).Name;

        try
        {
            using var fs = new FileStream(configDcFilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var br = new BinaryReader(fs);

            byte magic = br.ReadByte();
            if (magic != MagicByte320x240) return null;

            int myMode = br.ReadInt32();
            int mySubMode = br.ReadInt32();
            bool isDrawXianshi = br.ReadBoolean();
            bool isDrawMB = br.ReadBoolean();
            string filePathMB = br.ReadString();
            bool isDrawBGK = br.ReadBoolean();
            int myJianju = br.ReadInt32();
            int xianshiMode = br.ReadInt32();
            int widgetCount = br.ReadInt32();

            var theme = new ThemeConfig
            {
                Name = $"TRCC: {themeName}",
                BackgroundStyle = BackgroundStylePreset.CustomMediaOrSolid,
                HudMask = HudMaskPreset.None,
                BackgroundColorHex = "#000000",
                Fps = 25
            };

            for (int i = 0; i < widgetCount; i++)
            {
                int wMode = br.ReadInt32();
                int wSubMode = br.ReadInt32();
                int wX = br.ReadInt32();
                int wY = br.ReadInt32();
                int wFontIdx = br.ReadInt32();
                string fontName = br.ReadString();
                float fontSize = br.ReadSingle();
                byte fontStyle = br.ReadByte();
                byte fontUnit = br.ReadByte();
                byte fontCharSet = br.ReadByte();
                byte colA = br.ReadByte();
                byte colR = br.ReadByte();
                byte colG = br.ReadByte();
                byte colB = br.ReadByte();
                string myText = br.ReadString();
                string myTitle = br.ReadString();

                if (isDrawXianshi)
                {
                    var (metric, unit) = MapTrccSensorMode(wMode, wSubMode);
                    theme.Widgets.Add(new TelemetryWidgetConfig
                    {
                        Metric = metric,
                        DisplayType = WidgetDisplayType.TextOnly,
                        X = wX,
                        Y = wY,
                        FontFamily = string.IsNullOrWhiteSpace(fontName) ? "Segoe UI" : fontName,
                        FontSize = Math.Clamp(fontSize, 8f, 48f),
                        IsBold = (fontStyle & 1) != 0,
                        ColorHex = $"#{colR:X2}{colG:X2}{colB:X2}",
                        UseDynamicTempColor = false,
                        Label = myTitle ?? "",
                        Unit = unit,
                        CustomTextValue = metric == MetricType.CustomText ? myText : ""
                    });
                }
            }

            int directionB = 0;
            bool isGifMode = false;
            if (fs.Position + 5 <= fs.Length)
            {
                directionB = br.ReadInt32();
                isGifMode = br.ReadBoolean();
            }

            int normDirB = ((directionB % 360) + 360) % 360;
            theme.SetEffectiveImageRotationDegrees(normDirB);

            string ztPath = Path.Combine(dir, "Theme.zt");
            string bgPath = Path.Combine(dir, "00.png");
            string maskPath = Path.Combine(dir, "01.png");

            if (isGifMode && File.Exists(ztPath))
            {
                theme.BackgroundMediaFile = ztPath;
            }
            else if (isDrawBGK && File.Exists(bgPath))
            {
                theme.BackgroundMediaFile = bgPath;
            }

            if (isDrawMB && File.Exists(maskPath))
            {
                theme.HudMask = HudMaskPreset.CustomPngFile;
                theme.MaskPngFile = maskPath;
            }

            return theme;
        }
        catch
        {
            return null;
        }
    }

    public record OfficialThemeEntry(string Name, string FolderPath, string ConfigDcPath, string? PreviewImagePath);

    /// <summary>
    /// Faz uma varredura automática por pastas de temas oficiais da Thermalright contendo config1.dc.
    /// Procura em _backup_original/Data/USBLCD/Theme320240/, Data/USBLCD/Theme320240/ e diretórios locais.
    /// </summary>
    public static List<OfficialThemeEntry> ScanOfficialThemes()
    {
        var results = new List<OfficialThemeEntry>();
        var candidates = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "_backup_original", "Data", "USBLCD", "Theme320240"),
            Path.Combine(AppContext.BaseDirectory, "Data", "USBLCD", "Theme320240")
        };

        string? current = AppContext.BaseDirectory;
        for (int i = 0; i < 4 && current != null; i++)
        {
            candidates.Add(Path.Combine(current, "_backup_original", "Data", "USBLCD", "Theme320240"));
            candidates.Add(Path.Combine(current, "Data", "USBLCD", "Theme320240"));
            current = Directory.GetParent(current)?.FullName;
        }

        var scannedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in candidates)
        {
            if (!Directory.Exists(dir) || !scannedPaths.Add(dir)) continue;

            try
            {
                var subDirs = Directory.GetDirectories(dir);
                foreach (var sub in subDirs)
                {
                    string dc = Path.Combine(sub, "config1.dc");
                    if (File.Exists(dc))
                    {
                        string name = Path.GetFileName(sub);
                        string preview = Path.Combine(sub, "Theme.png");
                        if (!File.Exists(preview)) preview = Path.Combine(sub, "00.png");
                        results.Add(new OfficialThemeEntry(name, sub, dc, File.Exists(preview) ? preview : null));
                    }
                }
            }
            catch { }
        }

        return results;
    }

    /// <summary>
    /// Salva um ThemeConfig no formato binário oficial config1.dc do TRCC.
    /// </summary>
    public static void SaveToTrccConfigDc(string configDcFilePath, ThemeConfig theme)
    {
        using var fs = new FileStream(configDcFilePath, FileMode.Create, FileAccess.Write);
        using var bw = new BinaryWriter(fs);

        bool hasZt = !string.IsNullOrEmpty(theme.BackgroundMediaFile) &&
                     theme.BackgroundMediaFile.EndsWith(".zt", StringComparison.OrdinalIgnoreCase);

        bw.Write(MagicByte320x240); // 0xDC
        bw.Write(theme.IsScreenCaptureMode ? 16 : 0); // myMode
        bw.Write(0); // mySubMode
        bw.Write(theme.Widgets.Count > 0); // isDrawXianshi
        bw.Write(theme.HudMask != HudMaskPreset.None); // isDrawMB
        bw.Write(theme.MaskPngFile ?? ""); // filePathMB
        bw.Write(true); // isDrawBGK
        bw.Write(0); // myJianju
        bw.Write(0); // xianshiMode
        bw.Write(theme.Widgets.Count);

        foreach (var w in theme.Widgets)
        {
            var (mode, subMode) = ReverseMapTrccSensorMode(w.Metric);
            SKColor col = SKColor.TryParse(w.ColorHex, out var parsed) ? parsed : SKColors.Cyan;

            bw.Write(mode);
            bw.Write(subMode);
            bw.Write((int)MathF.Round(w.X));
            bw.Write((int)MathF.Round(w.Y));
            bw.Write(0); // myFontIndex
            bw.Write(w.FontFamily ?? "Segoe UI");
            bw.Write(w.FontSize);
            bw.Write((byte)(w.IsBold ? 1 : 0));
            bw.Write((byte)3); // GraphicsUnit.Point
            bw.Write((byte)1); // GdiCharSet
            bw.Write(col.Alpha);
            bw.Write(col.Red);
            bw.Write(col.Green);
            bw.Write(col.Blue);
            bw.Write(w.CustomTextValue ?? "");
            bw.Write(w.Label ?? "");
        }

        int dirB = (((int)MathF.Round(theme.GetEffectiveImageRotationDegrees() / 90f) * 90) % 360 + 360) % 360;
        bw.Write(dirB);
        bw.Write(hasZt);
        bw.Write(""); // wmpFileName
        bw.Write(theme.ScreenCaptureX);
        bw.Write(theme.ScreenCaptureY);
        bw.Write(theme.ScreenCaptureWidth);
        bw.Write(theme.ScreenCaptureHeight);
        bw.Write(1.0); // sfblJP
        bw.Flush();
    }

    private static (MetricType metric, string unit) MapTrccSensorMode(int myMode, int mySubMode)
    {
        return (myMode, mySubMode) switch
        {
            (0, 1) => (MetricType.CpuTemperature, "°C"),
            (0, 2) => (MetricType.CpuUsage, "%"),
            (0, 3) => (MetricType.CpuClockMhz, "MHz"),
            (0, 4) => (MetricType.CpuPowerWatts, "W"),
            (1, 1) => (MetricType.GpuTemperature, "°C"),
            (1, 2) => (MetricType.GpuUsage, "%"),
            (1, 3) => (MetricType.GpuClockMhz, "MHz"),
            (1, 4) => (MetricType.GpuPowerWatts, "W"),
            (2, 1) => (MetricType.DiskTemperature, "°C"),
            (2, 2) => (MetricType.RamUsage, "%"),
            (2, 3) => (MetricType.RamClockMhz, "MHz"),
            (2, 4) => (MetricType.RamUsedGb, "GB"),
            (3, 1) => (MetricType.DiskTemperature, "°C"),
            (3, 2) => (MetricType.DiskUsage, "%"),
            (3, 3) => (MetricType.DiskReadRate, "MB/s"),
            (3, 4) => (MetricType.DiskWriteRate, "MB/s"),
            (4, 1) => (MetricType.NetUpload, "KB/s"),
            (4, 2) => (MetricType.NetDownload, "KB/s"),
            (5, _) => (MetricType.CpuFanRpm, "RPM"),
            (6, 1) => (MetricType.Date, ""),
            (6, 2) => (MetricType.Time, ""),
            (6, _) => (MetricType.Time, ""),
            (7, _) => (MetricType.CustomText, ""),
            _ => (MetricType.CpuTemperature, "°C")
        };
    }

    private static (int mode, int subMode) ReverseMapTrccSensorMode(MetricType metric)
    {
        return metric switch
        {
            MetricType.CpuTemperature => (0, 1),
            MetricType.CpuUsage => (0, 2),
            MetricType.CpuClockMhz => (0, 3),
            MetricType.CpuPowerWatts => (0, 4),
            MetricType.GpuTemperature => (1, 1),
            MetricType.GpuUsage => (1, 2),
            MetricType.GpuClockMhz => (1, 3),
            MetricType.GpuPowerWatts => (1, 4),
            MetricType.RamUsage => (2, 2),
            MetricType.RamClockMhz => (2, 3),
            MetricType.RamUsedGb => (2, 4),
            MetricType.DiskTemperature => (3, 1),
            MetricType.DiskUsage => (3, 2),
            MetricType.DiskReadRate => (3, 3),
            MetricType.DiskWriteRate => (3, 4),
            MetricType.NetUpload => (4, 1),
            MetricType.NetDownload => (4, 2),
            MetricType.CpuFanRpm => (5, 1),
            MetricType.Date => (6, 1),
            MetricType.Time or MetricType.TimeWithSeconds => (6, 2),
            MetricType.CustomText => (7, 1),
            _ => (0, 1)
        };
    }

    #endregion

    #region .tr / .lzt Theme Archive Import & Export (buttonDRZT_Click / buttonDCZT_Click)

    /// <summary>
    /// Importa um arquivo .tr / .lzt oficial da Thermalright, extraindo config1.dc, Theme.png, 00.png, 01.png e Theme.zt.
    /// </summary>
    public static ThemeConfig? ImportTrPackage(string trFilePath, string extractDirectory)
    {
        if (!File.Exists(trFilePath)) return null;
        try
        {
            Directory.CreateDirectory(extractDirectory);
            using var fs = new FileStream(trFilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var br = new BinaryReader(fs);

            byte magic = br.ReadByte();
            // 0xDC = 320x240, 0xDD = 240x240, 0xDE = 320x320, etc.
            if (magic < 0xDC) return null;

            string configPath = Path.Combine(extractDirectory, "config1.dc");
            string previewPath = Path.Combine(extractDirectory, "Theme.png");
            string bgPath = Path.Combine(extractDirectory, "00.png");
            string maskPath = Path.Combine(extractDirectory, "01.png");
            string ztPath = Path.Combine(extractDirectory, "Theme.zt");

            ReadLengthPrefixedFile(br, configPath);
            ReadLengthPrefixedFile(br, previewPath);
            ReadLengthPrefixedFile(br, bgPath);
            ReadLengthPrefixedFile(br, maskPath);
            ReadLengthPrefixedFile(br, ztPath);

            var theme = LoadFromTrccConfigDc(configPath);
            if (theme != null)
            {
                theme.Name = Path.GetFileNameWithoutExtension(trFilePath);
                if (TryGetTrccPackageResolution(magic, out int sourceWidth, out int sourceHeight))
                {
                    theme.CanvasWidth = sourceWidth;
                    theme.CanvasHeight = sourceHeight;
                }
            }
            return theme;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Exporta o tema atual e seu preview para um pacote binário oficial .tr compatível com o TRCC original.
    /// </summary>
    public static bool ExportTrPackage(
        string trOutputPath,
        ThemeConfig theme,
        SKBitmap currentPreviewBitmap,
        byte packageMagic = MagicByte320x240)
    {
        string? tempDir = null;
        SKBitmap? resizedPreview = null;
        try
        {
            if (packageMagic < MagicByte320x240) packageMagic = MagicByte320x240;
            ThemeConfig exportTheme = theme;
            if (TryGetTrccPackageResolution(packageMagic, out int targetWidth, out int targetHeight))
            {
                exportTheme = TransformThemeGeometry(theme, theme.CanvasWidth, theme.CanvasHeight, targetWidth, targetHeight);
                resizedPreview = ResizeBitmap(currentPreviewBitmap, targetWidth, targetHeight);
            }

            tempDir = Path.Combine(Path.GetTempPath(), "TRCC_Export_" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(tempDir);

            string configPath = Path.Combine(tempDir, "config1.dc");
            SaveToTrccConfigDc(configPath, exportTheme);

            byte[] configBytes = File.ReadAllBytes(configPath);
            byte[] pngPreviewBytes;
            using (var img = SKImage.FromBitmap(resizedPreview ?? currentPreviewBitmap))
            using (var data = img.Encode(SKEncodedImageFormat.Png, 100))
            {
                pngPreviewBytes = data.ToArray();
            }

            byte[] bgBytes = pngPreviewBytes;
            if (!string.IsNullOrEmpty(exportTheme.BackgroundMediaFile) &&
                File.Exists(exportTheme.BackgroundMediaFile) &&
                exportTheme.BackgroundMediaFile.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                bgBytes = File.ReadAllBytes(exportTheme.BackgroundMediaFile);
            }

            byte[] maskBytes = Array.Empty<byte>();
            if (!string.IsNullOrEmpty(exportTheme.MaskPngFile) && File.Exists(exportTheme.MaskPngFile))
            {
                maskBytes = File.ReadAllBytes(exportTheme.MaskPngFile);
            }

            byte[] ztBytes = Array.Empty<byte>();
            if (!string.IsNullOrEmpty(exportTheme.BackgroundMediaFile) &&
                File.Exists(exportTheme.BackgroundMediaFile) &&
                exportTheme.BackgroundMediaFile.EndsWith(".zt", StringComparison.OrdinalIgnoreCase))
            {
                ztBytes = File.ReadAllBytes(exportTheme.BackgroundMediaFile);
            }

            using var fs = new FileStream(trOutputPath, FileMode.Create, FileAccess.Write);
            using var bw = new BinaryWriter(fs);

            bw.Write(packageMagic);
            bw.Write(configBytes.Length);
            bw.Write(configBytes);

            bw.Write(pngPreviewBytes.Length);
            bw.Write(pngPreviewBytes);

            bw.Write(bgBytes.Length);
            bw.Write(bgBytes);

            bw.Write(maskBytes.Length);
            if (maskBytes.Length > 0) bw.Write(maskBytes);

            bw.Write(ztBytes.Length);
            if (ztBytes.Length > 0) bw.Write(ztBytes);

            bw.Flush();
            try { Directory.Delete(tempDir, true); } catch { }
            return true;
        }
        catch
        {
            if (tempDir != null)
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
            return false;
        }
        finally
        {
            resizedPreview?.Dispose();
        }
    }

    private static bool TryGetTrccPackageResolution(byte magic, out int width, out int height)
    {
        (width, height) = magic switch
        {
            0xDC => (320, 240),
            0xDD => (240, 240),
            0xDE => (320, 320),
            0xDF => (1600, 720),
            _ => (0, 0)
        };
        return width > 0 && height > 0;
    }

    private static ThemeConfig TransformThemeGeometry(
        ThemeConfig source,
        int sourceWidth,
        int sourceHeight,
        int targetWidth,
        int targetHeight)
    {
        var transformed = source.Clone();
        if (sourceWidth <= 0 || sourceHeight <= 0) return transformed;

        float scaleX = targetWidth / (float)sourceWidth;
        float scaleY = targetHeight / (float)sourceHeight;
        float controlScale = MathF.Min(scaleX, scaleY);

        foreach (var widget in transformed.Widgets)
        {
            widget.X *= scaleX;
            widget.Y *= scaleY;
            widget.Width *= scaleX;
            widget.Height *= scaleY;
            widget.FontSize *= controlScale;
            widget.GaugeRadius *= controlScale;
            widget.GaugeThickness *= controlScale;
        }

        transformed.MaskOffsetX *= scaleX;
        transformed.MaskOffsetY *= scaleY;
        transformed.CanvasWidth = targetWidth;
        transformed.CanvasHeight = targetHeight;
        return transformed;
    }

    private static SKBitmap ResizeBitmap(SKBitmap source, int width, int height)
    {
        var resized = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(resized);
        canvas.Clear(SKColors.Black);
        canvas.DrawBitmap(source, new SKRect(0, 0, width, height), SKSamplingOptions.Default);
        return resized;
    }

    private static void ReadLengthPrefixedFile(BinaryReader br, string outPath)
    {
        if (br.BaseStream.Position + 4 > br.BaseStream.Length) return;
        int len = br.ReadInt32();
        if (len > 0 && br.BaseStream.Position + len <= br.BaseStream.Length)
        {
            byte[] data = br.ReadBytes(len);
            File.WriteAllBytes(outPath, data);
        }
    }

    #endregion

    #region Thermalright Cloud Downloader (http://www.czhorde.cc/tr/ & www.czhorde.com/tr/)

    public enum CloudDownloadStatus
    {
        Success = 0,
        AssetNotFound404 = 1,
        InvalidServerPayload = 2,
        NetworkError = 3
    }

    public sealed record CloudDownloadResult(
        CloudDownloadStatus Status,
        string? LocalFilePath,
        string Message);

    public static bool TryFindCloudResolution(int width, int height, out ThermalrightCloudResolution? match)
    {
        for (int i = 0; i < SupportedCloudResolutions.Count; i++)
        {
            var item = SupportedCloudResolutions[i];
            if (item.Width == width && item.Height == height &&
                !item.DirectoryCode.EndsWith('u') && !item.DirectoryCode.EndsWith('l'))
            {
                match = item;
                return true;
            }
        }

        match = null;
        return false;
    }

    private static readonly HttpClient SharedHttp = new()
    {
        Timeout = TimeSpan.FromSeconds(25)
    };

    /// <summary>
    /// Faz o download detalhado distinguindo código ausente (404), payload inválido/HTML e falha de rede
    /// conforme seção 6 de COMPATIBILITY_AND_UX_HANDOFF.md.
    /// </summary>
    public static async Task<CloudDownloadResult> DownloadCloudAssetDetailedAsync(
        string assetId,
        ThermalrightCloudResolution resolution,
        bool isFullThemeTr,
        string localCacheDir,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(localCacheDir);
        string cleanId = Path.GetFileNameWithoutExtension(assetId.Trim());
        string ext = isFullThemeTr ? ".tr" : ".mp4";
        string folderPrefix = $"{(isFullThemeTr ? "zt" : "bj")}{resolution.DirectoryCode}";

        string localFile = Path.Combine(localCacheDir, $"{cleanId}_{folderPrefix}{ext}");
        if (File.Exists(localFile) && new FileInfo(localFile).Length > 512)
        {
            return new CloudDownloadResult(
                CloudDownloadStatus.Success,
                localFile,
                $"Carregado do cache local: {Path.GetFileName(localFile)}");
        }

        bool sawNotFound = false;
        bool sawInvalidPayload = false;
        string? lastNetworkErr = null;

        string[] hosts = { "http://www.czhorde.cc", "http://www.czhorde.com" };
        foreach (var host in hosts)
        {
            try
            {
                string url = $"{host}/tr/{folderPrefix}/{cleanId}{ext}";
                using var response = await SharedHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    sawNotFound = true;
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    lastNetworkErr = $"HTTP {(int)response.StatusCode}";
                    continue;
                }

                string? mediaType = response.Content.Headers.ContentType?.MediaType;
                if (mediaType != null && mediaType.Contains("html", StringComparison.OrdinalIgnoreCase))
                {
                    sawInvalidPayload = true;
                    continue;
                }

                await using (var netStream = await response.Content.ReadAsStreamAsync(ct))
                await using (var fileStream = new FileStream(localFile, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    await netStream.CopyToAsync(fileStream, 65536, ct);
                    await fileStream.FlushAsync(ct);
                }

                var fi = new FileInfo(localFile);
                if (fi.Length <= 256 || LooksLikeHtmlFallback(localFile))
                {
                    sawInvalidPayload = true;
                    try { File.Delete(localFile); } catch { }
                    continue;
                }

                return new CloudDownloadResult(
                    CloudDownloadStatus.Success,
                    localFile,
                    $"Download concluído: {cleanId}{ext} ({resolution.Label})");
            }
            catch (Exception ex)
            {
                lastNetworkErr = ex.Message;
                try { if (File.Exists(localFile)) File.Delete(localFile); } catch { }
            }
        }

        if (sawNotFound)
        {
            return new CloudDownloadResult(
                CloudDownloadStatus.AssetNotFound404,
                null,
                $"O código '{cleanId}{ext}' não existe na pasta '{folderPrefix}' ({resolution.Label}). Tente outro ID (ex: 0001a..0005a) ou outra resolução.");
        }

        if (sawInvalidPayload)
        {
            return new CloudDownloadResult(
                CloudDownloadStatus.InvalidServerPayload,
                null,
                $"O servidor retornou conteúdo inválido para '{folderPrefix}/{cleanId}{ext}' (pasta ou recurso indisponível).");
        }

        return new CloudDownloadResult(
            CloudDownloadStatus.NetworkError,
            null,
            $"Falha de rede ao consultar os servidores da galeria ({lastNetworkErr ?? "sem resposta"}).");
    }

    private static bool LooksLikeHtmlFallback(string filePath)
    {
        try
        {
            Span<byte> head = stackalloc byte[32];
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            int read = fs.Read(head);
            if (read < 5) return true;
            string ascii = System.Text.Encoding.ASCII.GetString(head[..read]).TrimStart();
            return ascii.StartsWith("<!DOC", StringComparison.OrdinalIgnoreCase) ||
                   ascii.StartsWith("<html", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return true;
        }
    }

    /// <summary>
    /// Faz o download de um fundo animado (.mp4) ou tema (.tr) diretamente dos servidores oficiais da Thermalright
    /// descobertos em FormCZTV.DownLoadFile (www.czhorde.cc / www.czhorde.com).
    /// </summary>
    public static async Task<string?> DownloadCloudAssetAsync(
        string assetId,
        ThermalrightCloudResolution resolution,
        bool isFullThemeTr,
        string localCacheDir,
        CancellationToken ct = default)
    {
        var result = await DownloadCloudAssetDetailedAsync(assetId, resolution, isFullThemeTr, localCacheDir, ct);
        return result.LocalFilePath;
    }

    #endregion
}

