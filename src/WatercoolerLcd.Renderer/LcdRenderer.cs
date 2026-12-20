using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using SkiaSharp;
using WatercoolerLcd.Core;
using WatercoolerLcd.Telemetry;

namespace WatercoolerLcd.Renderer;

public class LcdRenderer : IDisposable
{
    public const int DefaultCanvasWidth = 320;
    public const int DefaultCanvasHeight = 240;
    public int CanvasWidth { get; private set; }
    public int CanvasHeight { get; private set; }
    public int OutputWidth { get; private set; }
    public int OutputHeight { get; private set; }
    public int WireWidth => _wireWidth;
    public int WireHeight => _wireHeight;
    public int WirePreRotationDegrees => _wirePreRotationDegrees;

    private int _wireWidth;
    private int _wireHeight;
    private int _wirePreRotationDegrees;
    private SKBitmap _canvasBitmap;
    private SKCanvas _canvas;
    private SKBitmap _previewBitmap;
    private SKCanvas _previewCanvas;
    private SKBitmap _physicalBitmap;
    private SKCanvas _physicalCanvas;
    private SKBitmap _screenCaptureBitmap;
    private byte[] _rgb565Buffer;
    private byte[] _previewBgraBuffer;
    private byte[] _physicalBgraBuffer;
    private readonly object _renderLock = new();
    private LcdDeviceProfile _deviceProfile;

    // Camada 1: Mídia de fundo e animações
    private List<SKBitmap>? _cachedFrames;
    private int _currentFrameIndex;
    private SKBitmap? _staticBackgroundBitmap;
    private string? _loadedMediaKey;

    // Camada 2: Máscara PNG transparente (01.png)
    private SKBitmap? _maskBitmap;
    private string? _loadedMaskPath;

    // Histórico para MiniSparkline (últimos 40 pontos por sensor)
    private readonly Dictionary<MetricType, List<float>> _metricHistory = new();
    private readonly Dictionary<(string Family, bool Bold), SKTypeface> _typefaceCache = new();
    private DateTime _lastHistorySample = DateTime.MinValue;
    private long _tickCounter;
    private bool _isDisposed;

    public ThemeConfig CurrentTheme { get; set; }
    public string? SelectedWidgetId { get; set; }
    public bool ShowEditorGrid { get; set; }
    public bool IsCalibrationMode { get; set; }
    public bool ThermalAlertEnabled { get; set; }
    public float ThermalAlertCpuThreshold { get; set; } = 85f;
    public float ThermalAlertGpuThreshold { get; set; } = 85f;
    public float? SnapGuideVerticalCanvasX { get; set; }
    public float? SnapGuideHorizontalCanvasY { get; set; }
    public object RenderLock => _renderLock;
    public int LoadedFrameCount => _cachedFrames?.Count ?? (_staticBackgroundBitmap != null ? 1 : 0);

    private static readonly SKSamplingOptions LinearSampling = new(SKFilterMode.Linear, SKMipmapMode.None);

    private static void DrawBitmapRect(SKCanvas canvas, SKBitmap bitmap, SKRect dest, SKPaint? paint = null)
    {
        using var img = SKImage.FromBitmap(bitmap);
        canvas.DrawImage(img, dest, LinearSampling, paint);
    }

    private static void DrawBitmapAt(SKCanvas canvas, SKBitmap bitmap, float x, float y, SKPaint? paint = null)
    {
        using var img = SKImage.FromBitmap(bitmap);
        canvas.DrawImage(img, x, y, LinearSampling, paint);
    }

    public LcdRenderer(ThemeConfig? theme = null)
    {
        CurrentTheme = theme ?? ThemeConfig.CreateDefaultDualGauge();
        _deviceProfile = LcdDeviceCatalog.VirtualCanvasProfile;
        OutputWidth = _deviceProfile.Width;
        OutputHeight = _deviceProfile.Height;
        _wireWidth = _deviceProfile.EffectiveWireWidth;
        _wireHeight = _deviceProfile.EffectiveWireHeight;
        _wirePreRotationDegrees = _deviceProfile.WirePreRotationDegrees;
        var (initCw, initCh) = ComputeLogicalCanvasSize(OutputWidth, OutputHeight, CurrentTheme.GetEffectiveImageRotationDegrees());
        CanvasWidth = initCw;
        CanvasHeight = initCh;
        MigrateThemeToCanvas(CurrentTheme, CanvasWidth, CanvasHeight);

        _canvasBitmap = new SKBitmap(CanvasWidth, CanvasHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        _canvas = new SKCanvas(_canvasBitmap);

        _previewBitmap = new SKBitmap(OutputWidth, OutputHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        _previewCanvas = new SKCanvas(_previewBitmap);

        _physicalBitmap = new SKBitmap(_wireWidth, _wireHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        _physicalCanvas = new SKCanvas(_physicalBitmap);
        _rgb565Buffer = new byte[_deviceProfile.FrameByteCount];
        _physicalBgraBuffer = new byte[_wireWidth * _wireHeight * 4];

        _screenCaptureBitmap = new SKBitmap(CanvasWidth, CanvasHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        _previewBgraBuffer = new byte[OutputWidth * OutputHeight * 4];

        if (!string.IsNullOrEmpty(CurrentTheme.BackgroundMediaFile))
        {
            LoadBackgroundMedia(CurrentTheme.BackgroundMediaFile, CurrentTheme.VideoTrimStartSeconds, CurrentTheme.VideoTrimDurationSeconds);
        }
        if (!string.IsNullOrEmpty(CurrentTheme.MaskPngFile))
        {
            LoadMaskImage(CurrentTheme.MaskPngFile);
        }
    }

    private static bool IsQuarterTurnAngle(float degrees)
    {
        float norm = (degrees % 360f + 360f) % 360f;
        return (norm >= 45f && norm < 135f) || (norm >= 225f && norm < 315f);
    }

    private static (int CanvasW, int CanvasH) ComputeLogicalCanvasSize(int outputW, int outputH, float imageAngleDeg)
        => IsQuarterTurnAngle(imageAngleDeg) ? (outputH, outputW) : (outputW, outputH);

    private void EnsureLogicalCanvasForCurrentRotation()
    {
        var (desiredCw, desiredCh) = ComputeLogicalCanvasSize(
            OutputWidth,
            OutputHeight,
            CurrentTheme.GetEffectiveImageRotationDegrees());

        if (CanvasWidth == desiredCw && CanvasHeight == desiredCh)
        {
            return;
        }

        MigrateThemeToCanvas(CurrentTheme, desiredCw, desiredCh);
        CanvasWidth = desiredCw;
        CanvasHeight = desiredCh;

        _canvas.Dispose();
        _canvasBitmap.Dispose();
        _canvasBitmap = new SKBitmap(CanvasWidth, CanvasHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        _canvas = new SKCanvas(_canvasBitmap);

        _screenCaptureBitmap.Dispose();
        _screenCaptureBitmap = new SKBitmap(CanvasWidth, CanvasHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
    }

    private static string BuildMediaKey(string filePath, float startSeconds, float durationSeconds)
        => $"{filePath.Trim()}|{startSeconds:0.##}|{durationSeconds:0.##}";

    public void SetDeviceProfile(LcdDeviceProfile? profile)
    {
        if (profile == null || profile.Width <= 0 || profile.Height <= 0) return;

        string? mediaFile;
        float trimStart;
        float trimDur;
        string? maskFile;
        bool needMediaReload;

        lock (_renderLock)
        {
            if (_deviceProfile.Id == profile.Id) return;

            _deviceProfile = profile;
            OutputWidth = profile.Width;
            OutputHeight = profile.Height;
            _wireWidth = profile.EffectiveWireWidth;
            _wireHeight = profile.EffectiveWireHeight;
            _wirePreRotationDegrees = profile.WirePreRotationDegrees;
            var (targetCw, targetCh) = ComputeLogicalCanvasSize(
                OutputWidth,
                OutputHeight,
                CurrentTheme.GetEffectiveImageRotationDegrees());
            MigrateThemeToCanvas(CurrentTheme, targetCw, targetCh);
            CanvasWidth = targetCw;
            CanvasHeight = targetCh;
            _canvas.Dispose();
            _canvasBitmap.Dispose();
            _canvasBitmap = new SKBitmap(CanvasWidth, CanvasHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
            _canvas = new SKCanvas(_canvasBitmap);
            _previewCanvas.Dispose();
            _previewBitmap.Dispose();
            _previewBitmap = new SKBitmap(OutputWidth, OutputHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
            _previewCanvas = new SKCanvas(_previewBitmap);
            _screenCaptureBitmap.Dispose();
            _screenCaptureBitmap = new SKBitmap(CanvasWidth, CanvasHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
            _previewBgraBuffer = new byte[OutputWidth * OutputHeight * 4];
            _physicalCanvas.Dispose();
            _physicalBitmap.Dispose();
            _physicalBitmap = new SKBitmap(_wireWidth, _wireHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
            _physicalCanvas = new SKCanvas(_physicalBitmap);
            _rgb565Buffer = new byte[profile.FrameByteCount];
            _physicalBgraBuffer = new byte[_wireWidth * _wireHeight * 4];
            CurrentTheme.IsBigEndianRgb565 = profile.IsBigEndianRgb565;

            mediaFile = CurrentTheme.BackgroundMediaFile;
            trimStart = CurrentTheme.VideoTrimStartSeconds;
            trimDur = CurrentTheme.VideoTrimDurationSeconds;
            maskFile = CurrentTheme.MaskPngFile;
            bool hasLoaded = (_cachedFrames != null && _cachedFrames.Count > 0) || _staticBackgroundBitmap != null;
            needMediaReload = !string.IsNullOrWhiteSpace(mediaFile) &&
                              (!hasLoaded || !string.Equals(_loadedMediaKey, BuildMediaKey(mediaFile, trimStart, trimDur), StringComparison.OrdinalIgnoreCase));
        }

        if (needMediaReload && !string.IsNullOrWhiteSpace(mediaFile))
            LoadBackgroundMedia(mediaFile, trimStart, trimDur);
        if (!string.IsNullOrWhiteSpace(maskFile))
            LoadMaskImage(maskFile);
    }

    public void SetTheme(ThemeConfig theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        string? mediaFile;
        float trimStart;
        float trimDur;
        string? maskFile;
        bool needMediaReload = false;
        bool needMaskReload = false;

        lock (_renderLock)
        {
            CurrentTheme = theme;
            EnsureLogicalCanvasForCurrentRotation();
            MigrateThemeToCanvas(CurrentTheme, CanvasWidth, CanvasHeight);
            if (_deviceProfile.IsBigEndianRgb565)
            {
                CurrentTheme.IsBigEndianRgb565 = true;
            }

            mediaFile = CurrentTheme.BackgroundMediaFile;
            trimStart = CurrentTheme.VideoTrimStartSeconds;
            trimDur = CurrentTheme.VideoTrimDurationSeconds;
            maskFile = CurrentTheme.MaskPngFile;

            if (!string.IsNullOrWhiteSpace(mediaFile))
            {
                string desiredKey = BuildMediaKey(mediaFile, trimStart, trimDur);
                bool hasLoaded = (_cachedFrames != null && _cachedFrames.Count > 0) || _staticBackgroundBitmap != null;
                needMediaReload = !hasLoaded || !string.Equals(_loadedMediaKey, desiredKey, StringComparison.OrdinalIgnoreCase);
            }
            else
            {
                ClearBackgroundMedia();
            }

            if (!string.IsNullOrWhiteSpace(maskFile))
            {
                needMaskReload = _maskBitmap == null || !string.Equals(_loadedMaskPath, maskFile, StringComparison.OrdinalIgnoreCase);
            }
            else
            {
                ClearMaskImage();
            }
        }

        if (needMediaReload && !string.IsNullOrWhiteSpace(mediaFile))
            LoadBackgroundMedia(mediaFile, trimStart, trimDur);
        if (needMaskReload && !string.IsNullOrWhiteSpace(maskFile))
            LoadMaskImage(maskFile);
    }

    private static void MigrateThemeToCanvas(ThemeConfig theme, int targetWidth, int targetHeight)
    {
        int sourceWidth = Math.Max(1, theme.CanvasWidth);
        int sourceHeight = Math.Max(1, theme.CanvasHeight);
        if (sourceWidth == targetWidth && sourceHeight == targetHeight) return;

        float scaleX = (float)targetWidth / sourceWidth;
        float scaleY = (float)targetHeight / sourceHeight;
        // Média geométrica preserva escala exata e reversível (ex: 320x240 <-> 240x320 = 1.0)
        float scaleUniform = MathF.Sqrt(scaleX * scaleY);

        foreach (var widget in theme.Widgets)
        {
            widget.X *= scaleX;
            widget.Y *= scaleY;
            widget.Scale *= scaleUniform;
            widget.Width *= scaleX;
            widget.Height *= scaleY;
            widget.FontSize *= scaleUniform;
            widget.GaugeRadius *= scaleUniform;
            widget.GaugeThickness *= scaleUniform;
        }
        theme.MaskOffsetX *= scaleX;
        theme.MaskOffsetY *= scaleY;
        theme.CanvasWidth = targetWidth;
        theme.CanvasHeight = targetHeight;
    }

    public void ClearMaskImage()
    {
        lock (_renderLock)
        {
            _maskBitmap?.Dispose();
            _maskBitmap = null;
            _loadedMaskPath = null;
            if (CurrentTheme != null)
            {
                CurrentTheme.MaskPngFile = null;
            }
        }
    }

    public void LoadMaskImage(string? maskFilePath)
    {
        lock (_renderLock)
        {
            _maskBitmap?.Dispose();
            _maskBitmap = null;
            _loadedMaskPath = null;

            if (string.IsNullOrWhiteSpace(maskFilePath) || !File.Exists(maskFilePath)) return;

            try
            {
                using var stream = File.OpenRead(maskFilePath);
                using var decoded = SKBitmap.Decode(stream);
                if (decoded != null)
                {
                    _maskBitmap = decoded.Copy();
                    _loadedMaskPath = maskFilePath;
                }
            }
            catch { }
        }
    }

    public void LoadBackgroundMedia(string filePath, float startSeconds = 0f, float durationSeconds = 10f)
    {
        List<SKBitmap>? newFrames = null;
        SKBitmap? newStatic = null;
        int maxOutput = Math.Max(OutputWidth, OutputHeight);
        int maxDecodeSide = maxOutput <= 640
            ? Math.Clamp(maxOutput * 2, 320, 640)
            : Math.Clamp(maxOutput, 640, 960);

        if (File.Exists(filePath))
        {
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            if (ext == ".zt")
            {
                // Preserva a proporção nativa dos quadros JPEG do arquivo .zt
                newFrames = TrccBinaryFormats.LoadThemeZtFrames(filePath, 0, 0, out int ztFps);
                if (newFrames != null && ztFps > 0)
                {
                    CurrentTheme.Fps = ztFps;
                }
            }
            else if (ext == ".gif" || ext == ".mp4" || ext == ".mkv" || ext == ".avi" || ext == ".mov" || ext == ".webm")
            {
                string? ffmpeg = FindFfmpegPath();
                if (ffmpeg != null)
                {
                    newFrames = LoadMediaWithFFmpeg(ffmpeg, filePath, CanvasWidth, CanvasHeight, maxDecodeSide, startSeconds, durationSeconds);
                }

                if ((newFrames == null || newFrames.Count == 0) && ext == ".gif")
                {
                    newFrames = LoadGifWithSkia(filePath, maxDecodeSide);
                }
            }
            else if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".webp")
            {
                try
                {
                    using var stream = File.OpenRead(filePath);
                    using var original = SKBitmap.Decode(stream);
                    if (original != null)
                    {
                        float scale = Math.Min(1f, (float)maxDecodeSide / Math.Max(1, Math.Max(original.Width, original.Height)));
                        int targetW = Math.Max(2, (int)MathF.Round(original.Width * scale));
                        int targetH = Math.Max(2, (int)MathF.Round(original.Height * scale));
                        var targetInfo = new SKImageInfo(targetW, targetH, SKColorType.Bgra8888, SKAlphaType.Premul);
                        var resized = new SKBitmap(targetInfo);
                        using (var c = new SKCanvas(resized))
                        {
                            c.Clear(SKColors.Transparent);
                            DrawBitmapRect(c, original, new SKRect(0, 0, targetW, targetH));
                        }
                        newStatic = resized;
                    }
                }
                catch { }
            }
        }

        lock (_renderLock)
        {
            _cachedFrames?.ForEach(b => b.Dispose());
            _cachedFrames = newFrames;
            _staticBackgroundBitmap?.Dispose();
            _staticBackgroundBitmap = newStatic;
            _currentFrameIndex = 0;
            _loadedMediaKey = (newFrames != null || newStatic != null)
                ? BuildMediaKey(filePath, startSeconds, durationSeconds)
                : null;
            CurrentTheme.BackgroundStyle = BackgroundStylePreset.CustomMediaOrSolid;
            CurrentTheme.BackgroundMediaFile = filePath;
        }
    }

    public void ClearBackgroundMedia()
    {
        lock (_renderLock)
        {
            _cachedFrames?.ForEach(b => b.Dispose());
            _cachedFrames = null;
            _staticBackgroundBitmap?.Dispose();
            _staticBackgroundBitmap = null;
            _currentFrameIndex = 0;
            _loadedMediaKey = null;
            if (CurrentTheme != null)
            {
                CurrentTheme.BackgroundMediaFile = null;
            }
        }
    }

    public bool ExportCurrentFramesToThemeZt(string outputZtPath)
    {
        lock (_renderLock)
        {
            SKColor bgCol = SKColor.TryParse(CurrentTheme.BackgroundColorHex, out var parsedBg) ? parsedBg : SKColors.Black;
            IReadOnlyList<SKBitmap>? sourceList = _cachedFrames != null && _cachedFrames.Count > 0
                ? _cachedFrames
                : (_staticBackgroundBitmap != null ? new[] { _staticBackgroundBitmap } : null);

            if (sourceList == null || sourceList.Count == 0)
            {
                return false;
            }

            var fittedFrames = new List<SKBitmap>(sourceList.Count);
            try
            {
                for (int i = 0; i < sourceList.Count; i++)
                {
                    var dst = new SKBitmap(CanvasWidth, CanvasHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
                    using var c = new SKCanvas(dst);
                    c.Clear(bgCol);
                    DrawFittedBitmap(c, sourceList[i], CanvasWidth, CanvasHeight, CurrentTheme.BackgroundFitMode, CurrentTheme.BackgroundOffsetX, CurrentTheme.BackgroundOffsetY);
                    fittedFrames.Add(dst);
                }
                return TrccBinaryFormats.SaveThemeZtFile(outputZtPath, fittedFrames, CurrentTheme.Fps);
            }
            finally
            {
                fittedFrames.ForEach(b => b.Dispose());
            }
        }
    }

    public static SKRect ComputeContentFitRect(
        int sourceWidth,
        int sourceHeight,
        int targetWidth,
        int targetHeight,
        MediaFitMode fitMode,
        float offsetXPercent = 0f,
        float offsetYPercent = 0f)
    {
        float sw = Math.Max(1, sourceWidth);
        float sh = Math.Max(1, sourceHeight);
        float tw = Math.Max(1, targetWidth);
        float th = Math.Max(1, targetHeight);

        float drawW;
        float drawH;

        switch (fitMode)
        {
            case MediaFitMode.ContainProportional:
            {
                float s = MathF.Min(tw / sw, th / sh);
                drawW = sw * s;
                drawH = sh * s;
                break;
            }
            case MediaFitMode.FitWidthOnly:
            {
                float s = tw / sw;
                drawW = tw;
                drawH = sh * s;
                break;
            }
            case MediaFitMode.FitHeightOnly:
            {
                float s = th / sh;
                drawW = sw * s;
                drawH = th;
                break;
            }
            case MediaFitMode.StretchToFill:
            {
                drawW = tw;
                drawH = th;
                break;
            }
            case MediaFitMode.FillProportional:
            default:
            {
                float s = MathF.Max(tw / sw, th / sh);
                drawW = sw * s;
                drawH = sh * s;
                break;
            }
        }

        float baseX = (tw - drawW) / 2f;
        float baseY = (th - drawH) / 2f;
        float rangeX = MathF.Max(MathF.Abs(tw - drawW) / 2f, tw * 0.5f);
        float rangeY = MathF.Max(MathF.Abs(th - drawH) / 2f, th * 0.5f);

        float drawX = baseX + Math.Clamp(offsetXPercent, -100f, 100f) / 100f * rangeX;
        float drawY = baseY + Math.Clamp(offsetYPercent, -100f, 100f) / 100f * rangeY;

        return new SKRect(drawX, drawY, drawX + drawW, drawY + drawH);
    }

    private static void DrawFittedBitmap(
        SKCanvas canvas,
        SKBitmap bitmap,
        int targetWidth,
        int targetHeight,
        MediaFitMode fitMode,
        float offsetXPercent,
        float offsetYPercent)
    {
        var destRect = ComputeContentFitRect(
            bitmap.Width,
            bitmap.Height,
            targetWidth,
            targetHeight,
            fitMode,
            offsetXPercent,
            offsetYPercent);

        using var paint = new SKPaint { IsAntialias = true };
        DrawBitmapRect(canvas, bitmap, destRect, paint);
    }

    private static readonly Regex VideoDurationRegex = new(
        @"Duration:\s*(\d{2}):(\d{2}):(\d{2}(?:\.\d+)?)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static float? ParseFfmpegDurationSeconds(string? stderr)
    {
        if (string.IsNullOrWhiteSpace(stderr)) return null;
        var m = VideoDurationRegex.Match(stderr);
        if (!m.Success) return null;
        if (int.TryParse(m.Groups[1].Value, out int hh) &&
            int.TryParse(m.Groups[2].Value, out int mm) &&
            float.TryParse(m.Groups[3].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float ss))
        {
            float total = hh * 3600f + mm * 60f + ss;
            return total > 0.1f ? total : null;
        }
        return null;
    }

    public static float? ProbeVideoDurationSecondsWithFFmpeg(string ffmpegPath, string mediaPath)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                Arguments = $"-hide_banner -i \"{mediaPath}\"",
                UseShellExecute = false,
                RedirectStandardOutput = false,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc == null) return null;
            var stderrTask = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(2000))
            {
                try { proc.Kill(); } catch { }
                return null;
            }
            string stderr = stderrTask.Wait(500) ? stderrTask.Result : string.Empty;
            return ParseFfmpegDurationSeconds(stderr);
        }
        catch
        {
            return null;
        }
    }

    public List<string> ExtractDominantBackgroundColors(int maxColors = 5)
    {
        lock (_renderLock)
        {
            SKBitmap? source = (_cachedFrames != null && _cachedFrames.Count > 0)
                ? _cachedFrames[_currentFrameIndex % _cachedFrames.Count]
                : (_staticBackgroundBitmap ?? _canvasBitmap);
            return ExtractDominantColorsFromBitmap(source, maxColors);
        }
    }

    public static List<string> ExtractDominantColorsFromBitmap(SKBitmap? bitmap, int maxColors = 5)
    {
        var result = new List<string>();
        if (bitmap == null || bitmap.Width <= 0 || bitmap.Height <= 0 || maxColors <= 0)
        {
            return result;
        }

        const int sampleSize = 32;
        using var small = new SKBitmap(sampleSize, sampleSize, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var c = new SKCanvas(small))
        {
            DrawBitmapRect(c, bitmap, new SKRect(0, 0, sampleSize, sampleSize));
        }

        var buckets = new Dictionary<int, (long Count, long SumR, long SumG, long SumB, float ScoreSum)>();
        for (int y = 0; y < sampleSize; y++)
        {
            for (int x = 0; x < sampleSize; x++)
            {
                SKColor col = small.GetPixel(x, y);
                if (col.Alpha < 128) continue;

                int qr = col.Red / 24;
                int qg = col.Green / 24;
                int qb = col.Blue / 24;
                int key = (qr << 10) | (qg << 5) | qb;

                byte maxC = Math.Max(col.Red, Math.Max(col.Green, col.Blue));
                byte minC = Math.Min(col.Red, Math.Min(col.Green, col.Blue));
                float sat = maxC > 0 ? (maxC - minC) / (float)maxC : 0f;
                float lum = (0.2126f * col.Red + 0.7152f * col.Green + 0.0722f * col.Blue) / 255f;
                // Valoriza cores vibrantes e legíveis (evita preto absoluto/branco estourado)
                float lumBonus = (lum > 0.12f && lum < 0.92f) ? 1.0f : 0.25f;
                float weight = (0.4f + sat * 2.2f) * lumBonus;

                if (buckets.TryGetValue(key, out var cur))
                {
                    buckets[key] = (cur.Count + 1, cur.SumR + col.Red, cur.SumG + col.Green, cur.SumB + col.Blue, cur.ScoreSum + weight);
                }
                else
                {
                    buckets[key] = (1, col.Red, col.Green, col.Blue, weight);
                }
            }
        }

        var ordered = new List<(byte R, byte G, byte B, float Score)>(buckets.Count);
        foreach (var b in buckets.Values)
        {
            ordered.Add(((byte)(b.SumR / b.Count), (byte)(b.SumG / b.Count), (byte)(b.SumB / b.Count), b.ScoreSum));
        }
        ordered.Sort((a, b) => b.Score.CompareTo(a.Score));

        var selectedRgb = new List<(byte R, byte G, byte B)>();
        foreach (var item in ordered)
        {
            bool tooClose = false;
            foreach (var prev in selectedRgb)
            {
                int dr = item.R - prev.R;
                int dg = item.G - prev.G;
                int db = item.B - prev.B;
                if (dr * dr + dg * dg + db * db < 1800)
                {
                    tooClose = true;
                    break;
                }
            }
            if (tooClose) continue;

            selectedRgb.Add((item.R, item.G, item.B));
            result.Add($"#{item.R:X2}{item.G:X2}{item.B:X2}");
            if (result.Count >= maxColors) break;
        }
        return result;
    }

    public static string? FindFfmpegPath()
    {
        string baseDir = AppContext.BaseDirectory;
        var candidates = new List<string>
        {
            Path.Combine(baseDir, "ffmpeg.exe"),
            Path.Combine(baseDir, "thirdparty", "ffmpeg.exe"),
            Path.Combine(baseDir, "_backup_original", "ffmpeg.exe")
        };

        string? current = baseDir;
        for (int i = 0; i < 4 && current != null; i++)
        {
            candidates.Add(Path.Combine(current, "ffmpeg.exe"));
            candidates.Add(Path.Combine(current, "thirdparty", "ffmpeg.exe"));
            candidates.Add(Path.Combine(current, "_backup_original", "ffmpeg.exe"));
            current = Directory.GetParent(current)?.FullName;
        }

        foreach (var c in candidates)
        {
            if (File.Exists(c)) return c;
        }
        return null;
    }

    private static readonly Regex VideoDimRegex = new(
        @"Stream\s+#[^\r\n]*Video:[^\r\n]*?\b([1-9]\d{1,4})x([1-9]\d{1,4})\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static (int Width, int Height)? ProbeVideoDimensionsWithFFmpeg(string ffmpegPath, string mediaPath)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                Arguments = $"-hide_banner -i \"{mediaPath}\"",
                UseShellExecute = false,
                RedirectStandardOutput = false,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc == null) return null;

            var stderrTask = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(2000))
            {
                try { proc.Kill(); } catch { }
                return null;
            }

            string stderr = stderrTask.Wait(500) ? stderrTask.Result : string.Empty;

            var m = VideoDimRegex.Match(stderr);
            if (m.Success &&
                int.TryParse(m.Groups[1].Value, out int vw) &&
                int.TryParse(m.Groups[2].Value, out int vh) &&
                vw > 0 && vh > 0)
            {
                return (vw, vh);
            }
        }
        catch { }

        return null;
    }

    private static List<SKBitmap>? LoadMediaWithFFmpeg(
        string ffmpegPath,
        string mediaPath,
        int fallbackWidth,
        int fallbackHeight,
        int maxDecodeSide,
        float startSeconds = 0f,
        float durationSeconds = 10f,
        int maxFrames = 450)
    {
        try
        {
            int decW = fallbackWidth;
            int decH = fallbackHeight;

            if (ProbeVideoDimensionsWithFFmpeg(ffmpegPath, mediaPath) is { } probed)
            {
                float scale = Math.Min(1f, (float)maxDecodeSide / Math.Max(1, Math.Max(probed.Width, probed.Height)));
                decW = Math.Max(2, ((int)MathF.Round(probed.Width * scale) / 2) * 2);
                decH = Math.Max(2, ((int)MathF.Round(probed.Height * scale) / 2) * 2);
            }

            long bytesPerFrame = Math.Max(1L, (long)decW * decH * 4L);
            int maxFramesByRam = (int)Math.Clamp((160L * 1024L * 1024L) / bytesPerFrame, 30L, maxFrames);
            int effectiveMaxFrames = Math.Min(maxFrames, maxFramesByRam);

            var list = new List<SKBitmap>();
            string ssArg = startSeconds > 0.05f
                ? $"-ss {startSeconds.ToString("0.##", CultureInfo.InvariantCulture)} "
                : "";
            string tArg = durationSeconds > 0.2f
                ? $"-t {durationSeconds.ToString("0.##", CultureInfo.InvariantCulture)} "
                : "";
            string vf = $"scale={decW}:{decH},fps=25";

            var psi = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                Arguments = $"-nostats -loglevel error {ssArg}{tArg}-i \"{mediaPath}\" -vf \"{vf}\" -vframes {effectiveMaxFrames} -f rawvideo -pix_fmt bgra -",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = false,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc == null) return null;

            using var timeoutTimer = new System.Threading.Timer(_ =>
            {
                try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            }, null, TimeSpan.FromSeconds(25), Timeout.InfiniteTimeSpan);

            int frameBytesCount = decW * decH * 4;
            byte[] buffer = new byte[frameBytesCount];
            var stream = proc.StandardOutput.BaseStream;

            while (list.Count < effectiveMaxFrames)
            {
                int bytesRead = 0;
                while (bytesRead < frameBytesCount)
                {
                    int read = stream.Read(buffer, bytesRead, frameBytesCount - bytesRead);
                    if (read <= 0) break;
                    bytesRead += read;
                }

                if (bytesRead < frameBytesCount) break;

                var bmp = new SKBitmap(decW, decH, SKColorType.Bgra8888, SKAlphaType.Premul);
                Marshal.Copy(buffer, 0, bmp.GetPixels(), frameBytesCount);
                list.Add(bmp);
            }

            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            return list.Count > 0 ? list : null;
        }
        catch
        {
            return null;
        }
    }

    private static List<SKBitmap>? LoadGifWithSkia(string filePath, int maxDecodeSide)
    {
        try
        {
            using var stream = File.OpenRead(filePath);
            using var codec = SKCodec.Create(stream);
            if (codec == null) return null;

            var list = new List<SKBitmap>();
            int nativeW = Math.Max(1, codec.Info.Width);
            int nativeH = Math.Max(1, codec.Info.Height);
            float scale = Math.Min(1f, (float)maxDecodeSide / Math.Max(nativeW, nativeH));
            int targetW = Math.Max(2, (int)MathF.Round(nativeW * scale));
            int targetH = Math.Max(2, (int)MathF.Round(nativeH * scale));
            int frameCount = Math.Min(codec.FrameCount, 300);

            for (int i = 0; i < frameCount; i++)
            {
                using var rawBmp = new SKBitmap(nativeW, nativeH, SKColorType.Bgra8888, SKAlphaType.Premul);
                var opts = new SKCodecOptions(i);
                codec.GetPixels(rawBmp.Info, rawBmp.GetPixels(), opts);

                var targetBmp = new SKBitmap(targetW, targetH, SKColorType.Bgra8888, SKAlphaType.Premul);
                using (var c = new SKCanvas(targetBmp))
                {
                    c.Clear(SKColors.Transparent);
                    DrawBitmapRect(c, rawBmp, new SKRect(0, 0, targetW, targetH));
                }
                list.Add(targetBmp);
            }
            return list.Count > 0 ? list : null;
        }
        catch
        {
            return null;
        }
    }

    public byte[] RenderFrame(HardwareMetrics metrics, bool includePreview = true, bool advanceAnimation = true)
    {
        lock (_renderLock)
        {
            EnsureLogicalCanvasForCurrentRotation();
            if (advanceAnimation)
            {
                _tickCounter++;
            }
            UpdateMetricHistory(metrics);

            // Auto-reload mask if path changed
            if (CurrentTheme.HudMask == HudMaskPreset.CustomPngFile &&
                CurrentTheme.MaskPngFile != _loadedMaskPath)
            {
                LoadMaskImage(CurrentTheme.MaskPngFile);
            }

            SKColor bgCol = SKColor.TryParse(CurrentTheme.BackgroundColorHex, out var parsedBg) ? parsedBg : new SKColor(9, 13, 22);
            SKColor accentCol = SKColor.TryParse(CurrentTheme.AccentColorHex, out var parsedAcc) ? parsedAcc : new SKColor(0, 240, 255);

            if (IsCalibrationMode)
            {
                DrawCalibrationTestPattern(_canvas);
            }
            else
            {
                // =========================================================================
                // CAMADA 1: FUNDO (Screen Capture / Mídia / Theme.zt / Shader Procedural)
                // =========================================================================
                _canvas.Clear(bgCol);

                if (CurrentTheme.IsScreenCaptureMode && CaptureDesktopRegionToBitmap(
                        CurrentTheme.ScreenCaptureX,
                        CurrentTheme.ScreenCaptureY,
                        Math.Max(64, CurrentTheme.ScreenCaptureWidth),
                        Math.Max(64, CurrentTheme.ScreenCaptureHeight)))
                {
                    DrawFittedBitmap(
                        _canvas,
                        _screenCaptureBitmap,
                        CanvasWidth,
                        CanvasHeight,
                        CurrentTheme.BackgroundFitMode,
                        CurrentTheme.BackgroundOffsetX,
                        CurrentTheme.BackgroundOffsetY);
                }
                else if (CurrentTheme.BackgroundStyle == BackgroundStylePreset.CustomMediaOrSolid &&
                         _cachedFrames != null && _cachedFrames.Count > 0)
                {
                    var frame = _cachedFrames[_currentFrameIndex % _cachedFrames.Count];
                    DrawFittedBitmap(
                        _canvas,
                        frame,
                        CanvasWidth,
                        CanvasHeight,
                        CurrentTheme.BackgroundFitMode,
                        CurrentTheme.BackgroundOffsetX,
                        CurrentTheme.BackgroundOffsetY);

                    if (advanceAnimation)
                    {
                        _currentFrameIndex++;
                        if (_currentFrameIndex >= _cachedFrames.Count)
                        {
                            _currentFrameIndex = CurrentTheme.IsLoop ? 0 : _cachedFrames.Count - 1;
                        }
                    }
                }
                else if (CurrentTheme.BackgroundStyle == BackgroundStylePreset.CustomMediaOrSolid &&
                         _staticBackgroundBitmap != null)
                {
                    DrawFittedBitmap(
                        _canvas,
                        _staticBackgroundBitmap,
                        CanvasWidth,
                        CanvasHeight,
                        CurrentTheme.BackgroundFitMode,
                        CurrentTheme.BackgroundOffsetX,
                        CurrentTheme.BackgroundOffsetY);
                }
                else
                {
                    DrawProceduralBackground(_canvas, CurrentTheme.BackgroundStyle, bgCol, accentCol, _tickCounter);
                }

                // =========================================================================
                // CAMADA 2: MÁSCARA / HUD TRANSPARENTE (01.png ou Preset Vetorial)
                // =========================================================================
                byte maskAlpha = (byte)Math.Clamp(CurrentTheme.MaskOpacity * 255 / 100, 0, 255);
                if (maskAlpha > 0)
                {
                    if (CurrentTheme.HudMask == HudMaskPreset.CustomPngFile && _maskBitmap != null)
                    {
                        using var maskPaint = new SKPaint { Color = new SKColor(255, 255, 255, maskAlpha), IsAntialias = true };
                        var maskDest = new SKRect(
                            CurrentTheme.MaskOffsetX,
                            CurrentTheme.MaskOffsetY,
                            CurrentTheme.MaskOffsetX + CanvasWidth,
                            CurrentTheme.MaskOffsetY + CanvasHeight);
                        DrawBitmapRect(_canvas, _maskBitmap, maskDest, maskPaint);
                    }
                    else if (CurrentTheme.HudMask != HudMaskPreset.None)
                    {
                        DrawVectorHudMask(_canvas, CurrentTheme.HudMask, accentCol, maskAlpha);
                    }
                }

                // =========================================================================
                // CAMADA 3: WIDGETS DE TELEMETRIA (arrayXianshi + Gauges / Sparklines / Cards)
                // =========================================================================
                for (int i = 0; i < CurrentTheme.Widgets.Count; i++)
                {
                    RenderWidget(_canvas, CurrentTheme.Widgets[i], metrics);
                }
            }

            // =========================================================================
            // CAMADA 4: BEZEL & CONTROLE DE BRILHO POR SOFTWARE (UCScreenImage.myBrightness)
            // =========================================================================
            if (CurrentTheme.BezelMode > 0)
            {
                DrawBezelOverlay(_canvas, CurrentTheme.BezelMode, accentCol);
            }

            if (ThermalAlertEnabled &&
                (metrics.CpuTemperature >= ThermalAlertCpuThreshold ||
                 metrics.GpuTemperature >= ThermalAlertGpuThreshold))
            {
                float pulse = 0.5f + 0.5f * MathF.Sin(_tickCounter * 0.25f);
                byte alertAlpha = (byte)(95 + pulse * 145);
                using var alertPaint = new SKPaint
                {
                    Color = new SKColor(239, 68, 68, alertAlpha),
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = 4f,
                    IsAntialias = true
                };
                _canvas.DrawRect(2f, 2f, CanvasWidth - 4f, CanvasHeight - 4f, alertPaint);
            }

            int brightness = Math.Clamp(CurrentTheme.Brightness, 0, 100);
            if (brightness < 100)
            {
                byte darkAlpha = (byte)((100 - brightness) * 255 / 100);
                using var dimPaint = new SKPaint
                {
                    Color = new SKColor(0, 0, 0, darkAlpha),
                    Style = SKPaintStyle.Fill
                };
                _canvas.DrawRect(0, 0, CanvasWidth, CanvasHeight, dimPaint);
            }

            _canvas.Flush();

            float imageAngleDeg = CurrentTheme.GetEffectiveImageRotationDegrees();
            using var bitmapSamplingPaint = new SKPaint
            {
                IsAntialias = true
            };

            // =========================================================================
            // GERAÇÃO DO PREVIEW DE ESTÚDIO (Aplica Girar Imagem + Grade + Alças Gizmo)
            // Quando minimizado na bandeja (includePreview == false), pula completamente.
            // =========================================================================
            if (includePreview)
            {
                _previewCanvas.Clear(SKColors.Black);
                _previewCanvas.Save();
                _previewCanvas.Translate(OutputWidth / 2f, OutputHeight / 2f);
                if (MathF.Abs(imageAngleDeg) > 0.01f)
                {
                    _previewCanvas.RotateDegrees(imageAngleDeg);
                }
                _previewCanvas.Translate(-CanvasWidth / 2f, -CanvasHeight / 2f);
                DrawBitmapAt(_previewCanvas, _canvasBitmap, 0, 0, bitmapSamplingPaint);
                if (ShowEditorGrid)
                {
                    DrawEditorGridOverlay(_previewCanvas);
                }
                if (SnapGuideVerticalCanvasX.HasValue || SnapGuideHorizontalCanvasY.HasValue)
                {
                    using var guidePaint = new SKPaint
                    {
                        Color = new SKColor(56, 189, 248, 210),
                        StrokeWidth = 1.2f,
                        IsAntialias = true,
                        PathEffect = SKPathEffect.CreateDash(new[] { 4f, 3f }, 0)
                    };
                    if (SnapGuideVerticalCanvasX is { } gx)
                    {
                        _previewCanvas.DrawLine(gx, 0, gx, CanvasHeight, guidePaint);
                    }
                    if (SnapGuideHorizontalCanvasY is { } gy)
                    {
                        _previewCanvas.DrawLine(0, gy, CanvasWidth, gy, guidePaint);
                    }
                }
                if (!string.IsNullOrEmpty(SelectedWidgetId))
                {
                    var sel = CurrentTheme.Widgets.Find(w => w.Id == SelectedWidgetId);
                    if (sel != null)
                    {
                        DrawSelectionHighlight(_previewCanvas, sel);
                    }
                }
                _previewCanvas.Restore();
                _previewCanvas.Flush();
            }

            // =========================================================================
            // SAÍDA FÍSICA DO HARDWARE (Aplica Girar Imagem + Pré-rotação nativa SPI/HID)
            // =========================================================================
            float wireAngleDeg = (imageAngleDeg + _wirePreRotationDegrees) % 360f;
            if (wireAngleDeg < 0f) wireAngleDeg += 360f;

            _physicalCanvas.Clear(SKColors.Black);
            _physicalCanvas.Save();
            _physicalCanvas.Translate(_wireWidth / 2f, _wireHeight / 2f);
            if (MathF.Abs(wireAngleDeg) > 0.01f)
            {
                _physicalCanvas.RotateDegrees(wireAngleDeg);
            }
            _physicalCanvas.Translate(-CanvasWidth / 2f, -CanvasHeight / 2f);
            DrawBitmapAt(_physicalCanvas, _canvasBitmap, 0, 0, bitmapSamplingPaint);
            _physicalCanvas.Restore();
            _physicalCanvas.Flush();

            ConvertBgraToRgb565(_physicalBitmap, _rgb565Buffer, CurrentTheme.IsBigEndianRgb565);
            return _rgb565Buffer;
        }
    }

    public byte[] GetPreviewBgraBytes()
    {
        lock (_renderLock)
        {
            int byteCount = OutputWidth * OutputHeight * 4;
            var snapshot = new byte[byteCount];
            Marshal.Copy(_previewBitmap.GetPixels(), snapshot, 0, byteCount);
            return snapshot;
        }
    }

    /// <summary>
    /// Converte uma coordenada física no bitmap de prévia (0..OutputWidth, 0..OutputHeight)
    /// para o espaço lógico do canvas de composição (0..CanvasWidth, 0..CanvasHeight),
    /// desfazendo exatamente a rotação de 'Girar Imagem'.
    /// </summary>
    public (float CanvasX, float CanvasY) MapPhysicalToCanvas(float physicalX, float physicalY)
    {
        lock (_renderLock)
        {
            float angleDeg = CurrentTheme.GetEffectiveImageRotationDegrees();
            float rx = physicalX - OutputWidth / 2f;
            float ry = physicalY - OutputHeight / 2f;

            if (MathF.Abs(angleDeg) > 0.01f)
            {
                float rad = angleDeg * MathF.PI / 180f;
                float cosA = MathF.Cos(rad);
                float sinA = MathF.Sin(rad);
                float ux = rx * cosA + ry * sinA;
                float uy = -rx * sinA + ry * cosA;
                rx = ux;
                ry = uy;
            }

            return (rx + CanvasWidth / 2f, ry + CanvasHeight / 2f);
        }
    }

    public static (float LocalX, float LocalY) MapCanvasToWidgetLocal(TelemetryWidgetConfig w, float canvasX, float canvasY)
    {
        float dx = canvasX - w.X;
        float dy = canvasY - w.Y;
        if (MathF.Abs(w.RotationDegrees) > 0.01f)
        {
            float rad = -w.RotationDegrees * MathF.PI / 180f;
            float cos = MathF.Cos(rad);
            float sin = MathF.Sin(rad);
            float lx = dx * cos - dy * sin;
            float ly = dx * sin + dy * cos;
            return (lx, ly);
        }
        return (dx, dy);
    }

    /// <summary>
    /// Testa se o clique/cursor atingiu uma das 8 alças de redimensionamento, a manopla de rotação
    /// ou o corpo do widget atualmente selecionado.
    /// </summary>
    public WidgetGizmoHandle HitTestSelectedGizmo(float canvasX, float canvasY)
    {
        lock (_renderLock)
        {
            if (string.IsNullOrEmpty(SelectedWidgetId)) return WidgetGizmoHandle.None;
            var sel = CurrentTheme.Widgets.Find(w => w.Id == SelectedWidgetId);
            if (sel == null || !sel.IsVisible || sel.IsLocked) return WidgetGizmoHandle.None;

            var (lx, ly) = MapCanvasToWidgetLocal(sel, canvasX, canvasY);
            var (halfW, halfH) = GetWidgetHitBox(sel);

            // 1. Bolinha superior de rotação (centro em 0, -halfH - 18)
            float rotKnobY = -halfH - 18f;
            float distRot = MathF.Sqrt(lx * lx + (ly - rotKnobY) * (ly - rotKnobY));
            if (distRot <= 12f)
            {
                return WidgetGizmoHandle.RotateKnob;
            }

            // 2. 4 Cantos (redimensionamento proporcional)
            const float handleTol = 9.5f;
            if (MathF.Abs(lx + halfW) <= handleTol && MathF.Abs(ly + halfH) <= handleTol) return WidgetGizmoHandle.TopLeft;
            if (MathF.Abs(lx - halfW) <= handleTol && MathF.Abs(ly + halfH) <= handleTol) return WidgetGizmoHandle.TopRight;
            if (MathF.Abs(lx + halfW) <= handleTol && MathF.Abs(ly - halfH) <= handleTol) return WidgetGizmoHandle.BottomLeft;
            if (MathF.Abs(lx - halfW) <= handleTol && MathF.Abs(ly - halfH) <= handleTol) return WidgetGizmoHandle.BottomRight;

            // 3. 4 Laterais (largura / altura / raio)
            if (MathF.Abs(lx + halfW) <= handleTol && MathF.Abs(ly) <= handleTol) return WidgetGizmoHandle.Left;
            if (MathF.Abs(lx - halfW) <= handleTol && MathF.Abs(ly) <= handleTol) return WidgetGizmoHandle.Right;
            if (MathF.Abs(lx) <= handleTol && MathF.Abs(ly + halfH) <= handleTol) return WidgetGizmoHandle.Top;
            if (MathF.Abs(lx) <= handleTol && MathF.Abs(ly - halfH) <= handleTol) return WidgetGizmoHandle.Bottom;

            // 4. Corpo interno (mover X/Y)
            if (MathF.Abs(lx) <= halfW && MathF.Abs(ly) <= halfH)
            {
                return WidgetGizmoHandle.BodyMove;
            }

            return WidgetGizmoHandle.None;
        }
    }

    public byte[] GetPhysicalBgraBytes()
    {
        lock (_renderLock)
        {
            int byteCount = _wireWidth * _wireHeight * 4;
            if (_physicalBgraBuffer.Length != byteCount)
            {
                _physicalBgraBuffer = new byte[byteCount];
            }
            Marshal.Copy(_physicalBitmap.GetPixels(), _physicalBgraBuffer, 0, byteCount);
            return _physicalBgraBuffer;
        }
    }

    public byte[] RenderJpegFrame(int maxBytes, int initialQuality = 95)
    {
        lock (_renderLock)
        {
            if (maxBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maxBytes));
            int effectiveMax = Math.Min(maxBytes, LcdDeviceCatalog.GlobalMaxJpegBytes);
            using var image = SKImage.FromBitmap(_physicalBitmap);
            for (int quality = Math.Clamp(initialQuality, 10, 100); quality >= 10; quality -= 5)
            {
                using var encoded = image.Encode(SKEncodedImageFormat.Jpeg, quality);
                if (encoded != null && encoded.Size <= effectiveMax) return encoded.ToArray();
            }
            throw new InvalidOperationException($"Não foi possível comprimir o quadro para o limite JPEG de {effectiveMax} bytes.");
        }
    }

    public SKBitmap GetCurrentBitmap() => _previewBitmap;
    public SKBitmap GetCleanCanvasBitmap() => _canvasBitmap;

    /// <summary>
    /// Encontra o widget sob a coordenada (x, y) no canvas de 320x240 para permitir Drag &amp; Drop no preview.
    /// Inverte a rotação para testar no espaço local de cada widget.
    /// </summary>
    public TelemetryWidgetConfig? HitTestWidget(float canvasX, float canvasY)
    {
        lock (_renderLock)
        {
            for (int i = CurrentTheme.Widgets.Count - 1; i >= 0; i--)
            {
                var w = CurrentTheme.Widgets[i];
                if (!w.IsVisible || w.IsLocked)
                {
                    continue;
                }
                float dx = canvasX - w.X;
                float dy = canvasY - w.Y;

                if (w.RotationDegrees != 0f)
                {
                    float rad = -w.RotationDegrees * (float)Math.PI / 180f;
                    float cos = (float)Math.Cos(rad);
                    float sin = (float)Math.Sin(rad);
                    float localX = dx * cos - dy * sin;
                    float localY = dx * sin + dy * cos;
                    dx = localX;
                    dy = localY;
                }

                var (halfW, halfH) = GetWidgetHitBox(w);
                if (Math.Abs(dx) <= halfW && Math.Abs(dy) <= halfH)
                {
                    return w;
                }
            }
            return null;
        }
    }

    private static (float halfW, float halfH) GetWidgetHitBox(TelemetryWidgetConfig w)
    {
        float scale = w.Scale > 0 ? w.Scale : 1f;
        switch (w.DisplayType)
        {
            case WidgetDisplayType.CircularGauge:
            case WidgetDisplayType.DualRingGauge:
                return (w.GaugeRadius * scale + 6f, w.GaugeRadius * scale + 6f);

            case WidgetDisplayType.BarMeter:
            case WidgetDisplayType.MiniSparkline:
            case WidgetDisplayType.DigitalCard:
                return ((w.Width / 2f) * scale + 4f, (w.Height / 2f) * scale + 4f);

            default:
            {
                int labelChars = string.IsNullOrEmpty(w.Label) ? 0 : w.Label.Length + 1;
                int valChars = w.Metric == MetricType.CustomText
                    ? Math.Max(3, w.CustomTextValue?.Length ?? 5)
                    : 5;
                int totalChars = Math.Clamp(labelChars + valChars, 4, 28);
                float fSize = Math.Max(10f, w.FontSize);
                float estHalfW = Math.Max(26f, totalChars * fSize * 0.30f) * scale + 6f;
                float estHalfH = Math.Max(12f, fSize * 0.68f) * scale + 5f;
                return (estHalfW, estHalfH);
            }
        }
    }

    #region Camada 1: Shaders Procedurais & Captura de Tela GDI32

    private void DrawCalibrationTestPattern(SKCanvas canvas)
    {
        float w = CanvasWidth;
        float h = CanvasHeight;
        float minDim = MathF.Min(w, h);
        float scale = Math.Clamp(minDim / 240f, 0.75f, 3.0f);

        canvas.Clear(new SKColor(11, 16, 29));

        // Grade técnica proporcional
        using var gridPaint = new SKPaint
        {
            Color = new SKColor(56, 189, 248, 35),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1f
        };
        int step = Math.Max(20, (int)(minDim / 8f));
        for (int x = step; x < CanvasWidth; x += step) canvas.DrawLine(x, 0, x, h, gridPaint);
        for (int y = step; y < CanvasHeight; y += step) canvas.DrawLine(0, y, w, y, gridPaint);

        // Mira central pontilhada
        using var centerPaint = new SKPaint
        {
            Color = new SKColor(148, 163, 184, 140),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1f,
            PathEffect = SKPathEffect.CreateDash(new[] { 5f, 4f }, 0)
        };
        canvas.DrawLine(w / 2f, 0, w / 2f, h, centerPaint);
        canvas.DrawLine(0, h / 2f, w, h / 2f, centerPaint);

        // Borda externa exata de 1px para detecção de overscan / crop / padding 640x172
        using var borderPaint = new SKPaint
        {
            Color = SKColors.White,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2f
        };
        canvas.DrawRect(new SKRect(1f, 1f, w - 1f, h - 1f), borderPaint);

        // Marcadores de canto codificados por cor (TL=Ciano, TR=Magenta, BL=Âmbar, BR=Esmeralda)
        float marker = MathF.Max(14f, 20f * scale);
        DrawCornerMarker(canvas, 3f, 3f, marker, marker, new SKColor(0, 240, 255));
        DrawCornerMarker(canvas, w - 3f, 3f, -marker, marker, new SKColor(255, 46, 147));
        DrawCornerMarker(canvas, 3f, h - 3f, marker, -marker, new SKColor(245, 158, 11));
        DrawCornerMarker(canvas, w - 3f, h - 3f, -marker, -marker, new SKColor(16, 185, 129));

        // Barras puras R / G / B / W para validação imediata de endianness RGB565 (LE vs BE) e fidelidade JPEG
        float barAreaWidth = MathF.Min(w * 0.72f, 360f * scale);
        float barHeight = MathF.Max(14f, 18f * scale);
        float barStartX = (w - barAreaWidth) / 2f;
        float barY = h * 0.64f;
        float segW = barAreaWidth / 4f;

        SKColor[] refColors =
        {
            new SKColor(255, 0, 0),
            new SKColor(0, 255, 0),
            new SKColor(0, 0, 255),
            new SKColor(255, 255, 255)
        };
        string[] refLabels = { "R", "G", "B", "W" };

        using var boldTypeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold);
        using var normalTypeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Normal);
        using var barFont = new SKFont(boldTypeface, MathF.Max(9f, 10.5f * scale));
        for (int i = 0; i < 4; i++)
        {
            var rect = new SKRect(barStartX + i * segW + 1f, barY, barStartX + (i + 1) * segW - 1f, barY + barHeight);
            using var fill = new SKPaint { Color = refColors[i], Style = SKPaintStyle.Fill };
            canvas.DrawRect(rect, fill);

            using var lblPaint = new SKPaint
            {
                Color = i == 3 ? SKColors.Black : SKColors.White,
                IsAntialias = true
            };
            float tw = barFont.MeasureText(refLabels[i]);
            canvas.DrawText(refLabels[i], rect.MidX - tw / 2f, rect.MidY + barFont.Size * 0.36f, SKTextAlign.Left, barFont, lblPaint);
        }

        // Indicador de orientação (TOPO 0°) e telemetria do perfil ativo
        using var titleFont = new SKFont(boldTypeface, MathF.Max(11f, 13f * scale));
        using var subFont = new SKFont(normalTypeface, MathF.Max(9.5f, 10.5f * scale));
        using var cyanPaint = new SKPaint { Color = new SKColor(56, 189, 248), IsAntialias = true };
        using var whitePaint = new SKPaint { Color = new SKColor(248, 250, 252), IsAntialias = true };
        using var mutedPaint = new SKPaint { Color = new SKColor(148, 163, 184), IsAntialias = true };

        string topText = "▲ TOPO 0° • CALIBRAÇÃO";
        canvas.DrawText(topText, (w - subFont.MeasureText(topText)) / 2f, MathF.Max(18f, 22f * scale), SKTextAlign.Left, subFont, cyanPaint);

        string resText = $"{CanvasWidth} × {CanvasHeight}  •  Img {CurrentTheme.GetEffectiveImageRotationDegrees():0}°";
        canvas.DrawText(resText, (w - titleFont.MeasureText(resText)) / 2f, h * 0.42f, SKTextAlign.Left, titleFont, whitePaint);

        string profText = $"{_deviceProfile.DisplayName} ({(CurrentTheme.IsBigEndianRgb565 ? "BE" : "LE")})";
        canvas.DrawText(profText, (w - subFont.MeasureText(profText)) / 2f, h * 0.53f, SKTextAlign.Left, subFont, mutedPaint);
    }

    private static void DrawCornerMarker(SKCanvas canvas, float x, float y, float dx, float dy, SKColor color)
    {
        using var paint = new SKPaint
        {
            Color = color,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 3f,
            IsAntialias = true
        };
        canvas.DrawLine(x, y, x + dx, y, paint);
        canvas.DrawLine(x, y, x, y + dy, paint);
    }

    private void DrawProceduralBackground(SKCanvas canvas, BackgroundStylePreset style, SKColor bgCol, SKColor accentCol, long tick)
    {
        float cx = CanvasWidth / 2f;
        float cy = CanvasHeight / 2f;
        float maxDim = MathF.Max(CanvasWidth, CanvasHeight);
        float minDim = MathF.Min(CanvasWidth, CanvasHeight);

        switch (style)
        {
            case BackgroundStylePreset.WarframeMechaCore:
            {
                using var gradPaint = new SKPaint
                {
                    Shader = SKShader.CreateRadialGradient(
                        new SKPoint(cx, cy),
                        maxDim * 0.6f,
                        new[] { new SKColor((byte)(accentCol.Red / 6), (byte)(accentCol.Green / 5), (byte)(accentCol.Blue / 4)), bgCol },
                        null,
                        SKShaderTileMode.Clamp)
                };
                canvas.DrawRect(0, 0, CanvasWidth, CanvasHeight, gradPaint);

                int gridStep = Math.Max(24, (int)(minDim / 7.5f));
                using var gridPaint = new SKPaint
                {
                    Color = new SKColor(accentCol.Red, accentCol.Green, accentCol.Blue, 18),
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = 1f,
                    IsAntialias = true
                };
                for (int x = 0; x <= CanvasWidth; x += gridStep) canvas.DrawLine(x, 0, x, CanvasHeight, gridPaint);
                for (int y = 0; y <= CanvasHeight; y += gridStep) canvas.DrawLine(0, y, CanvasWidth, y, gridPaint);

                canvas.Save();
                canvas.Translate(cx, cy);
                canvas.RotateDegrees((tick * 1.2f) % 360f);
                using var ringPaint = new SKPaint
                {
                    Color = new SKColor(accentCol.Red, accentCol.Green, accentCol.Blue, 38),
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = MathF.Max(1.5f, minDim / 160f),
                    IsAntialias = true,
                    PathEffect = SKPathEffect.CreateDash(new[] { 12f, 8f }, 0)
                };
                canvas.DrawCircle(0, 0, minDim * 0.36f, ringPaint);
                canvas.Restore();
                break;
            }

            case BackgroundStylePreset.CyberpunkGrid:
            {
                using var skyPaint = new SKPaint
                {
                    Shader = SKShader.CreateLinearGradient(
                        new SKPoint(0, 0),
                        new SKPoint(0, CanvasHeight),
                        new[] { new SKColor(12, 6, 24), new SKColor(28, 10, 42), new SKColor(8, 10, 18) },
                        new[] { 0f, 0.55f, 1f },
                        SKShaderTileMode.Clamp)
                };
                canvas.DrawRect(0, 0, CanvasWidth, CanvasHeight, skyPaint);

                float horizonY = CanvasHeight * 0.53f;
                float topSpread = CanvasWidth / 26f;
                float bottomSpread = CanvasWidth / 5.8f;
                using var linePaint = new SKPaint
                {
                    Color = new SKColor(0, 240, 255, 48),
                    StrokeWidth = 1f,
                    IsAntialias = true
                };
                for (int i = -6; i <= 6; i++)
                {
                    canvas.DrawLine(cx + i * topSpread, horizonY, cx + i * bottomSpread, CanvasHeight, linePaint);
                }

                float rowGap = MathF.Max(16f, CanvasHeight / 12f);
                float offset = (tick * 1.5f) % rowGap;
                for (float y = horizonY + offset; y < CanvasHeight; y += rowGap)
                {
                    canvas.DrawLine(0, y, CanvasWidth, y, linePaint);
                }
                break;
            }

            case BackgroundStylePreset.SynthwaveHorizon:
            {
                using var skyPaint = new SKPaint
                {
                    Shader = SKShader.CreateLinearGradient(
                        new SKPoint(0, 0),
                        new SKPoint(0, CanvasHeight),
                        new[] { new SKColor(16, 4, 38), new SKColor(72, 12, 82), new SKColor(18, 6, 32) },
                        new[] { 0f, 0.58f, 1f },
                        SKShaderTileMode.Clamp)
                };
                canvas.DrawRect(0, 0, CanvasWidth, CanvasHeight, skyPaint);

                float horizonY = CanvasHeight * 0.58f;
                float sunY = CanvasHeight * 0.40f;
                float sunR = minDim * 0.18f;
                using var sunPaint = new SKPaint
                {
                    Shader = SKShader.CreateLinearGradient(
                        new SKPoint(cx, sunY - sunR),
                        new SKPoint(cx, sunY + sunR),
                        new[] { new SKColor(255, 210, 0, 150), new SKColor(255, 0, 128, 130) },
                        null,
                        SKShaderTileMode.Clamp),
                    IsAntialias = true
                };
                canvas.DrawCircle(cx, sunY, sunR, sunPaint);

                using var gridPaint = new SKPaint
                {
                    Color = new SKColor(255, 0, 127, 65),
                    StrokeWidth = 1f,
                    IsAntialias = true
                };
                float topSpread = CanvasWidth / 21f;
                float bottomSpread = CanvasWidth / 5f;
                for (int i = -5; i <= 5; i++)
                {
                    canvas.DrawLine(cx + i * topSpread, horizonY, cx + i * bottomSpread, CanvasHeight, gridPaint);
                }
                float rowGap = MathF.Max(14f, CanvasHeight / 15f);
                float yOff = (tick * 1.2f) % rowGap;
                for (float y = horizonY + yOff; y < CanvasHeight; y += rowGap)
                {
                    canvas.DrawLine(0, y, CanvasWidth, y, gridPaint);
                }
                break;
            }

            case BackgroundStylePreset.MatrixDigitalRain:
            {
                canvas.Clear(new SKColor(4, 12, 10));
                using var dotPaint = new SKPaint
                {
                    Color = new SKColor(16, 185, 129, 32),
                    Style = SKPaintStyle.Fill
                };
                int cell = Math.Max(14, (int)(minDim / 15f));
                int cols = Math.Max(8, CanvasWidth / cell);
                int rows = Math.Max(8, CanvasHeight / cell);
                int cycle = rows + 4;
                for (int col = 0; col < cols; col++)
                {
                    int x = col * cell + cell / 3;
                    int headRow = (int)((tick + col * 7) % cycle);
                    for (int row = 0; row < rows; row++)
                    {
                        int dist = (headRow - row + cycle) % cycle;
                        if (dist < 6)
                        {
                            dotPaint.Color = new SKColor(16, 185, 129, (byte)(90 - dist * 14));
                            canvas.DrawRect(x, row * cell + 4, Math.Max(6, cell / 2), 3, dotPaint);
                        }
                    }
                }
                break;
            }

            case BackgroundStylePreset.MinimalistCarbon:
            default:
            {
                using var paint = new SKPaint
                {
                    Shader = SKShader.CreateRadialGradient(
                        new SKPoint(cx, cy),
                        maxDim * 0.62f,
                        new[] { new SKColor(24, 30, 44), bgCol },
                        null,
                        SKShaderTileMode.Clamp)
                };
                canvas.DrawRect(0, 0, CanvasWidth, CanvasHeight, paint);
                break;
            }
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetDesktopWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindowDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int nWidth, int nHeight);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool StretchBlt(
        IntPtr hdcDest, int nXOriginDest, int nYOriginDest, int nWidthDest, int nHeightDest,
        IntPtr hdcSrc, int nXOriginSrc, int nYOriginSrc, int nWidthSrc, int nHeightSrc, uint dwRop);

    [DllImport("gdi32.dll")]
    private static extern int SetStretchBltMode(IntPtr hdc, int iStretchMode);

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(
        IntPtr hdc, IntPtr hbmp, uint uStartScan, uint cScanLines,
        IntPtr lpvBits, ref BITMAPINFOHEADER lpbi, uint uUsage);

    private bool CaptureDesktopRegionToBitmap(int srcX, int srcY, int srcW, int srcH)
    {
        int maxCapSide = Math.Clamp(Math.Max(CanvasWidth, CanvasHeight) * 2, 480, 1280);
        float scale = Math.Min(1f, (float)maxCapSide / Math.Max(1, Math.Max(srcW, srcH)));
        int capW = Math.Max(16, (int)MathF.Round(srcW * scale));
        int capH = Math.Max(16, (int)MathF.Round(srcH * scale));

        if (_screenCaptureBitmap.Width != capW || _screenCaptureBitmap.Height != capH)
        {
            _screenCaptureBitmap.Dispose();
            _screenCaptureBitmap = new SKBitmap(capW, capH, SKColorType.Bgra8888, SKAlphaType.Premul);
        }

        IntPtr hDesktop = GetDesktopWindow();
        IntPtr hdcScreen = GetWindowDC(hDesktop);
        if (hdcScreen == IntPtr.Zero) return false;

        IntPtr hdcMem = CreateCompatibleDC(hdcScreen);
        IntPtr hBitmap = CreateCompatibleBitmap(hdcScreen, capW, capH);
        IntPtr hOld = SelectObject(hdcMem, hBitmap);

        try
        {
            SetStretchBltMode(hdcMem, 4); // HALFTONE
            const uint SRCCOPY = 0x00CC0020;
            if (!StretchBlt(hdcMem, 0, 0, capW, capH, hdcScreen, srcX, srcY, srcW, srcH, SRCCOPY))
                return false;

            var bi = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = capW,
                biHeight = -capH, // Top-down DIB
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0
            };

            int lines = GetDIBits(hdcMem, hBitmap, 0, (uint)capH, _screenCaptureBitmap.GetPixels(), ref bi, 0);
            return lines > 0;
        }
        finally
        {
            SelectObject(hdcMem, hOld);
            DeleteObject(hBitmap);
            DeleteDC(hdcMem);
            ReleaseDC(hDesktop, hdcScreen);
        }
    }

    #endregion

    #region Camada 2: Máscaras HUD Vetoriais (Built-in 01.png Equivalents)

    private void DrawVectorHudMask(SKCanvas canvas, HudMaskPreset preset, SKColor accent, byte alpha)
    {
        var primary = new SKColor(accent.Red, accent.Green, accent.Blue, alpha);
        var subtle = new SKColor(accent.Red, accent.Green, accent.Blue, (byte)(alpha / 3));

        switch (preset)
        {
            case HudMaskPreset.WarframeMechaFrame:
            {
                // Barra superior e cantoneiras táticas Frozen Warframe
                using var fillPaint = new SKPaint
                {
                    Color = new SKColor(8, 14, 26, (byte)(alpha * 180 / 255)),
                    Style = SKPaintStyle.Fill,
                    IsAntialias = true
                };
                canvas.DrawRoundRect(new SKRect(8, 6, CanvasWidth - 8, 34), 6, 6, fillPaint);

                using var strokePaint = new SKPaint
                {
                    Color = primary,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = 1.6f,
                    IsAntialias = true
                };
                // Cantoneiras superiores e inferiores
                canvas.DrawLine(6, 24, 6, 6, strokePaint);
                canvas.DrawLine(6, 6, 36, 6, strokePaint);
                canvas.DrawLine(CanvasWidth - 6, 24, CanvasWidth - 6, 6, strokePaint);
                canvas.DrawLine(CanvasWidth - 6, 6, CanvasWidth - 36, 6, strokePaint);

                canvas.DrawLine(6, CanvasHeight - 24, 6, CanvasHeight - 6, strokePaint);
                canvas.DrawLine(6, CanvasHeight - 6, 36, CanvasHeight - 6, strokePaint);
                canvas.DrawLine(CanvasWidth - 6, CanvasHeight - 24, CanvasWidth - 6, CanvasHeight - 6, strokePaint);
                canvas.DrawLine(CanvasWidth - 6, CanvasHeight - 6, CanvasWidth - 36, CanvasHeight - 6, strokePaint);

                // Divisor central vertical sutil proporcional
                using var divPaint = new SKPaint { Color = subtle, StrokeWidth = 1f, IsAntialias = true };
                canvas.DrawLine(CanvasWidth / 2f, CanvasHeight * 0.18f, CanvasWidth / 2f, CanvasHeight * 0.71f, divPaint);
                canvas.DrawLine(16, CanvasHeight * 0.74f, CanvasWidth - 16, CanvasHeight * 0.74f, divPaint);
                break;
            }

            case HudMaskPreset.CyberpunkHudBrackets:
            {
                using var stroke = new SKPaint
                {
                    Color = new SKColor(252, 238, 9, alpha),
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = 2f,
                    IsAntialias = true
                };
                using var outerPaint = new SKPaint
                {
                    Color = new SKColor(0, 240, 255, (byte)(alpha / 3)),
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = 1f
                };
                using var dividerPaint = new SKPaint
                {
                    Color = subtle,
                    StrokeWidth = 1f
                };
                canvas.DrawRect(new SKRect(6, 6, CanvasWidth - 6, CanvasHeight - 6), outerPaint);
                float headerY = MathF.Max(28f, CanvasHeight * 0.15f);
                canvas.DrawLine(6, headerY, CanvasWidth - 6, headerY, stroke);
                canvas.DrawLine(CanvasWidth / 2f, headerY, CanvasWidth / 2f, CanvasHeight * 0.68f, dividerPaint);
                break;
            }

            case HudMaskPreset.DualReactorRings:
            {
                using var ringPaint = new SKPaint
                {
                    Color = subtle,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = 1.5f,
                    IsAntialias = true,
                    PathEffect = SKPathEffect.CreateDash(new[] { 4f, 4f }, 0)
                };
                float ringRadius = MathF.Min(CanvasWidth * 0.18f, CanvasHeight * 0.24f);
                canvas.DrawCircle(CanvasWidth * 0.26f, CanvasHeight * 0.51f, ringRadius, ringPaint);
                canvas.DrawCircle(CanvasWidth * 0.74f, CanvasHeight * 0.51f, ringRadius, ringPaint);
                break;
            }

            case HudMaskPreset.GlassDashboardCards:
            {
                using var cardFill = new SKPaint
                {
                    Color = new SKColor(15, 23, 42, (byte)(alpha * 150 / 255)),
                    Style = SKPaintStyle.Fill,
                    IsAntialias = true
                };
                using var cardBorder = new SKPaint
                {
                    Color = subtle,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = 1f,
                    IsAntialias = true
                };
                var headerRect = new SKRect(12, 8, CanvasWidth - 12, MathF.Max(42f, CanvasHeight * 0.20f));
                canvas.DrawRoundRect(headerRect, 8, 8, cardFill);
                canvas.DrawRoundRect(headerRect, 8, 8, cardBorder);
                break;
            }

            case HudMaskPreset.RogTacticalGrid:
            {
                using var linePaint = new SKPaint
                {
                    Color = subtle,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = 1f,
                    IsAntialias = true
                };
                canvas.DrawRect(new SKRect(8, 8, CanvasWidth - 8, CanvasHeight - 8), linePaint);
                canvas.DrawLine(CanvasWidth / 2f, 8, CanvasWidth / 2f, CanvasHeight - 8, linePaint);
                canvas.DrawLine(8, CanvasHeight * 0.42f, CanvasWidth - 8, CanvasHeight * 0.42f, linePaint);
                canvas.DrawLine(8, CanvasHeight * 0.725f, CanvasWidth - 8, CanvasHeight * 0.725f, linePaint);
                break;
            }
        }
    }

    private void DrawBezelOverlay(SKCanvas canvas, int bezelMode, SKColor accent)
    {
        using var borderPaint = new SKPaint
        {
            Color = new SKColor(accent.Red, accent.Green, accent.Blue, 90),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 2f,
            IsAntialias = true
        };
        if (bezelMode == 1)
        {
            canvas.DrawRoundRect(new SKRect(1, 1, CanvasWidth - 1, CanvasHeight - 1), 10, 10, borderPaint);
        }
        else if (bezelMode == 2)
        {
            using var builder = new SKPathBuilder();
            int c = 12;
            builder.MoveTo(c, 1);
            builder.LineTo(CanvasWidth - c, 1);
            builder.LineTo(CanvasWidth - 1, c);
            builder.LineTo(CanvasWidth - 1, CanvasHeight - c);
            builder.LineTo(CanvasWidth - c, CanvasHeight - 1);
            builder.LineTo(c, CanvasHeight - 1);
            builder.LineTo(1, CanvasHeight - c);
            builder.LineTo(1, c);
            builder.Close();
            using var path = builder.Detach();
            canvas.DrawPath(path, borderPaint);
        }
    }

    #endregion

    #region Camada 3: Renderização de Widgets & Histórico

    private void UpdateMetricHistory(HardwareMetrics m)
    {
        var now = DateTime.UtcNow;
        if ((now - _lastHistorySample).TotalMilliseconds < 250) return;
        _lastHistorySample = now;

        RecordMetricPoint(MetricType.CpuTemperature, m.CpuTemperature);
        RecordMetricPoint(MetricType.GpuTemperature, m.GpuTemperature);
        RecordMetricPoint(MetricType.CpuUsage, m.CpuUsage);
        RecordMetricPoint(MetricType.GpuUsage, m.GpuUsage);
        RecordMetricPoint(MetricType.RamUsage, m.RamUsagePercent);
        RecordMetricPoint(MetricType.CpuPowerWatts, m.CpuPowerWatts);
        RecordMetricPoint(MetricType.GpuPowerWatts, m.GpuPowerWatts);
        RecordMetricPoint(MetricType.NetDownload, m.NetDownloadKbPerSec);
    }

    private void RecordMetricPoint(MetricType metric, float value)
    {
        if (!_metricHistory.TryGetValue(metric, out var list))
        {
            list = new List<float>(45);
            _metricHistory[metric] = list;
        }
        if (list.Count >= 40) list.RemoveAt(0);
        list.Add(value);
    }

    public static (float numericValue, float maxScale, string formattedText) EvaluateMetric(TelemetryWidgetConfig widget, HardwareMetrics metrics)
    {
        float value = 0f;
        float maxScale = 100f;
        string unit = widget.Unit ?? "";

        switch (widget.Metric)
        {
            case MetricType.CpuTemperature:
                value = metrics.CpuTemperature;
                return (value, 100f, $"{value:0}{(string.IsNullOrEmpty(unit) ? "°C" : unit)}");
            case MetricType.GpuTemperature:
                value = metrics.GpuTemperature;
                return (value, 100f, $"{value:0}{(string.IsNullOrEmpty(unit) ? "°C" : unit)}");
            case MetricType.GpuHotSpotTemperature:
                value = metrics.GpuHotSpotTemperature;
                return (value, 105f, $"{value:0}{(string.IsNullOrEmpty(unit) ? "°C" : unit)}");
            case MetricType.CpuUsage:
                value = metrics.CpuUsage;
                return (value, 100f, $"{value:0}{(string.IsNullOrEmpty(unit) ? "%" : unit)}");
            case MetricType.GpuUsage:
                value = metrics.GpuUsage;
                return (value, 100f, $"{value:0}{(string.IsNullOrEmpty(unit) ? "%" : unit)}");
            case MetricType.GpuMemoryUsage:
                value = metrics.GpuMemoryUsage;
                return (value, 100f, $"{value:0}{(string.IsNullOrEmpty(unit) ? "%" : unit)}");
            case MetricType.RamUsage:
                value = metrics.RamUsagePercent;
                return (value, 100f, $"{value:0}{(string.IsNullOrEmpty(unit) ? "%" : unit)}");
            case MetricType.RamUsedGb:
                value = metrics.RamUsedGb;
                maxScale = Math.Max(16f, metrics.RamTotalGb);
                return (value, maxScale, $"{value:0.0}{(string.IsNullOrEmpty(unit) ? "GB" : unit)}");
            case MetricType.RamClockMhz:
                value = metrics.RamClockMhz;
                return (value, 6400f, $"{value:0}{(string.IsNullOrEmpty(unit) ? "MHz" : unit)}");
            case MetricType.CpuClockMhz:
                value = metrics.CpuClockMhz;
                return (value, 6000f, $"{value:0}{(string.IsNullOrEmpty(unit) ? "MHz" : unit)}");
            case MetricType.GpuClockMhz:
                value = metrics.GpuClockMhz;
                return (value, 3200f, $"{value:0}{(string.IsNullOrEmpty(unit) ? "MHz" : unit)}");
            case MetricType.CpuPowerWatts:
                value = metrics.CpuPowerWatts;
                return (value, 250f, $"{value:0}{(string.IsNullOrEmpty(unit) ? "W" : unit)}");
            case MetricType.GpuPowerWatts:
                value = metrics.GpuPowerWatts;
                return (value, 450f, $"{value:0}{(string.IsNullOrEmpty(unit) ? "W" : unit)}");
            case MetricType.CpuVoltage:
                value = metrics.CpuVoltage;
                return (value, 1.6f, $"{value:0.00}V");
            case MetricType.CpuFanRpm:
                value = metrics.CpuFanRpm;
                return (value, 3000f, $"{value:0} RPM");
            case MetricType.PumpFanRpm:
                value = metrics.PumpFanRpm;
                return (value, 3500f, $"{value:0} RPM");
            case MetricType.GpuFanRpm:
                value = metrics.GpuFanRpm;
                return (value, 3500f, $"{value:0} RPM");
            case MetricType.DiskTemperature:
                value = metrics.DiskTemperature;
                return (value, 85f, $"{value:0}°C");
            case MetricType.DiskUsage:
                value = metrics.DiskUsagePercent;
                return (value, 100f, $"{value:0}%");
            case MetricType.DiskReadRate:
                value = metrics.DiskReadMbPerSec;
                return (value, 3500f, $"{value:0.0} MB/s");
            case MetricType.DiskWriteRate:
                value = metrics.DiskWriteMbPerSec;
                return (value, 3500f, $"{value:0.0} MB/s");
            case MetricType.NetDownload:
                value = metrics.NetDownloadKbPerSec;
                string netDownStr = value >= 1024f ? $"{value / 1024f:0.1} MB/s" : $"{value:0} KB/s";
                return (value, 10240f, netDownStr);
            case MetricType.NetUpload:
                value = metrics.NetUploadKbPerSec;
                string netUpStr = value >= 1024f ? $"{value / 1024f:0.1} MB/s" : $"{value:0} KB/s";
                return (value, 5120f, netUpStr);
            case MetricType.Time:
                return (0f, 100f, DateTime.Now.ToString("HH:mm"));
            case MetricType.TimeWithSeconds:
                return (0f, 100f, DateTime.Now.ToString("HH:mm:ss"));
            case MetricType.Date:
            {
                string fmt = CultureInfo.CurrentUICulture.Name.StartsWith("en", StringComparison.OrdinalIgnoreCase)
                    ? "MM/dd/yyyy"
                    : "dd/MM/yyyy";
                return (0f, 100f, DateTime.Now.ToString(fmt));
            }
            case MetricType.CustomText:
            default:
                return (0f, 100f, widget.CustomTextValue ?? "");
        }
    }

    private void RenderWidget(SKCanvas canvas, TelemetryWidgetConfig widget, HardwareMetrics metrics)
    {
        if (!widget.IsVisible)
        {
            return;
        }

        canvas.Save();
        canvas.Translate(widget.X, widget.Y);

        if (widget.RotationDegrees != 0f)
        {
            canvas.RotateDegrees(widget.RotationDegrees);
        }

        if (widget.Scale != 1.0f && widget.Scale > 0.1f)
        {
            canvas.Scale(widget.Scale);
        }

        var (value, maxScale, displayText) = EvaluateMetric(widget, metrics);

        SKColor widgetColor = SKColor.TryParse(widget.ColorHex, out var parsedCol) ? parsedCol : new SKColor(0, 240, 255);
        if (widget.UseDynamicTempColor &&
            (widget.Metric == MetricType.CpuTemperature ||
             widget.Metric == MetricType.GpuTemperature ||
             widget.Metric == MetricType.GpuHotSpotTemperature ||
             widget.Metric == MetricType.DiskTemperature))
        {
            if (value >= 78f) widgetColor = new SKColor(255, 59, 48);      // Vermelho Alerta
            else if (value >= 65f) widgetColor = new SKColor(255, 149, 0); // Laranja
            else if (value >= 50f) widgetColor = new SKColor(250, 204, 21);// Amarelo
            else widgetColor = new SKColor(52, 211, 153);                  // Verde Esmeralda
        }

        switch (widget.DisplayType)
        {
            case WidgetDisplayType.CircularGauge:
                DrawCircularGauge(canvas, widget, value, maxScale, displayText, widgetColor);
                break;
            case WidgetDisplayType.DualRingGauge:
                DrawDualRingGauge(canvas, widget, value, maxScale, displayText, widgetColor, metrics);
                break;
            case WidgetDisplayType.BarMeter:
                DrawBarMeter(canvas, widget, value, maxScale, displayText, widgetColor);
                break;
            case WidgetDisplayType.MiniSparkline:
                DrawMiniSparkline(canvas, widget, value, maxScale, displayText, widgetColor);
                break;
            case WidgetDisplayType.DigitalCard:
                DrawDigitalCard(canvas, widget, displayText, widgetColor);
                break;
            case WidgetDisplayType.TextOnly:
            default:
                DrawTextOnly(canvas, widget, displayText, widgetColor);
                break;
        }

        canvas.Restore();
    }

    private SKTypeface GetTypeface(string? family, bool isBold)
    {
        string normalized = string.IsNullOrWhiteSpace(family) ? "Segoe UI" : family.Trim();
        var key = (normalized, isBold);
        if (_typefaceCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var created = SKTypeface.FromFamilyName(
            normalized,
            isBold ? SKFontStyle.Bold : SKFontStyle.Normal) ?? SKTypeface.Default;
        _typefaceCache[key] = created;
        return created;
    }

    private void DrawCircularGauge(
        SKCanvas canvas, TelemetryWidgetConfig widget, float value, float maxScale, string displayText, SKColor color)
    {
        float r = Math.Max(20f, widget.GaugeRadius);
        float thickness = Math.Max(2f, widget.GaugeThickness);
        var rect = new SKRect(-r, -r, r, r);

        // Fundo sutil do medidor
        using (var fillPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = new SKColor(10, 15, 28, 175),
            IsAntialias = true
        })
        {
            canvas.DrawCircle(0, 0, r - thickness / 2f, fillPaint);
        }

        // Trilha de fundo
        using (var trackPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = thickness,
            StrokeCap = SKStrokeCap.Round,
            Color = new SKColor(255, 255, 255, 32),
            IsAntialias = true
        })
        {
            using var builder = new SKPathBuilder();
            builder.ArcTo(rect, 145f, 250f, false);
            using var path = builder.Detach();
            canvas.DrawPath(path, trackPaint);
        }

        // Arco ativo com brilho
        float percent = Math.Clamp(value / Math.Max(1f, maxScale), 0f, 1f);
        float sweepAngle = percent * 250f;
        if (sweepAngle > 0.5f)
        {
            using var progressPaint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                StrokeWidth = thickness,
                StrokeCap = SKStrokeCap.Round,
                Color = color,
                IsAntialias = true
            };
            using var builder = new SKPathBuilder();
            builder.ArcTo(rect, 145f, sweepAngle, false);
            using var progressPath = builder.Detach();
            canvas.DrawPath(progressPath, progressPaint);
        }

        // Valor central
        float valFontSize = widget.FontSize > 0 ? widget.FontSize : 16f;
        var tf = GetTypeface(widget.FontFamily, widget.IsBold);
        using (var font = new SKFont(tf, valFontSize))
        using (var paint = new SKPaint { Color = SKColors.White, IsAntialias = true })
        {
            float w = font.MeasureText(displayText);
            if (widget.ShowShadow)
            {
                using var sh = new SKPaint { Color = new SKColor(0, 0, 0, 165), IsAntialias = true };
                canvas.DrawText(displayText, -w / 2f + 1.2f, valFontSize * 0.25f + 1.2f, SKTextAlign.Left, font, sh);
            }
            canvas.DrawText(displayText, -w / 2f, valFontSize * 0.25f, SKTextAlign.Left, font, paint);
        }

        // Rótulo abaixo
        if (!string.IsNullOrEmpty(widget.Label))
        {
            using var lblFont = new SKFont(tf, Math.Max(8f, valFontSize * 0.62f));
            using var lblPaint = new SKPaint { Color = color, IsAntialias = true };
            float w = lblFont.MeasureText(widget.Label);
            canvas.DrawText(widget.Label, -w / 2f, r * 0.55f, SKTextAlign.Left, lblFont, lblPaint);
        }
    }

    private void DrawDualRingGauge(
        SKCanvas canvas, TelemetryWidgetConfig widget, float value, float maxScale, string displayText, SKColor color, HardwareMetrics metrics)
    {
        float rOuter = Math.Max(24f, widget.GaugeRadius);
        float thickness = Math.Max(2f, widget.GaugeThickness);
        float rInner = rOuter - thickness - 4f;

        // Anel externo (Métrica principal, ex: Temperatura)
        DrawCircularGauge(canvas, widget, value, maxScale, displayText, color);

        // Anel interno (Uso % correspondente de CPU ou GPU)
        float secondaryVal = widget.Metric == MetricType.GpuTemperature ? metrics.GpuUsage : metrics.CpuUsage;
        float secPercent = Math.Clamp(secondaryVal / 100f, 0f, 1f);
        var innerRect = new SKRect(-rInner, -rInner, rInner, rInner);

        using (var innerTrack = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = Math.Max(2f, thickness * 0.55f),
            StrokeCap = SKStrokeCap.Round,
            Color = new SKColor(255, 255, 255, 20),
            IsAntialias = true
        })
        {
            using var builder = new SKPathBuilder();
            builder.ArcTo(innerRect, 145f, 250f, false);
            using var p = builder.Detach();
            canvas.DrawPath(p, innerTrack);
        }

        if (secPercent > 0.01f)
        {
            SKColor secCol = SKColor.TryParse(widget.SecondaryColorHex, out var sc) ? sc : new SKColor(56, 189, 248);
            using var innerProg = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                StrokeWidth = Math.Max(2f, thickness * 0.55f),
                StrokeCap = SKStrokeCap.Round,
                Color = secCol,
                IsAntialias = true
            };
            using var builder = new SKPathBuilder();
            builder.ArcTo(innerRect, 145f, secPercent * 250f, false);
            using var p = builder.Detach();
            canvas.DrawPath(p, innerProg);
        }

        // Exibe % de uso na base do gauge
        string loadSubText = $"{secondaryVal:0}%";
        var tf = GetTypeface(widget.FontFamily, true);
        using var subFont = new SKFont(tf, 8.5f);
        using var subPaint = new SKPaint { Color = new SKColor(148, 163, 184), IsAntialias = true };
        float sw = subFont.MeasureText(loadSubText);
        canvas.DrawText(loadSubText, -sw / 2f, rOuter * 0.85f, SKTextAlign.Left, subFont, subPaint);
    }

    private void DrawBarMeter(
        SKCanvas canvas, TelemetryWidgetConfig widget, float value, float maxScale, string displayText, SKColor color)
    {
        float w = Math.Max(48f, widget.Width);
        float h = Math.Max(14f, widget.Height);
        var bgRect = new SKRect(-w / 2f, -h / 2f, w / 2f, h / 2f);

        SKColor barBgCol = SKColor.TryParse(widget.SecondaryColorHex, out var secBg) &&
                           !string.Equals(widget.SecondaryColorHex, "#1E293B", StringComparison.OrdinalIgnoreCase)
            ? new SKColor(secBg.Red, secBg.Green, secBg.Blue, 200)
            : new SKColor(15, 23, 42, 200);

        using var bgPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            Color = barBgCol,
            IsAntialias = true
        };
        canvas.DrawRoundRect(bgRect, 5f, 5f, bgPaint);

        using var borderPaint = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1f,
            Color = new SKColor(color.Red, color.Green, color.Blue, 90),
            IsAntialias = true
        };
        canvas.DrawRoundRect(bgRect, 5f, 5f, borderPaint);

        float percent = Math.Clamp(value / Math.Max(1f, maxScale), 0f, 1f);
        if (percent > 0.01f)
        {
            var fillRect = new SKRect(-w / 2f + 2f, -h / 2f + 2f, (-w / 2f + 2f) + (w - 4f) * percent, h / 2f - 2f);
            using var fillPaint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                Color = new SKColor(color.Red, color.Green, color.Blue, 185),
                IsAntialias = true
            };
            canvas.DrawRoundRect(fillRect, 3.5f, 3.5f, fillPaint);
        }

        string fullText = string.IsNullOrEmpty(widget.Label) ? displayText : $"{widget.Label}: {displayText}";
        var tf = GetTypeface(widget.FontFamily, widget.IsBold);
        using var font = new SKFont(tf, Math.Min(h * 0.62f, widget.FontSize > 0 ? widget.FontSize : 11f));
        float textW = font.MeasureText(fullText);
        if (widget.ShowShadow)
        {
            using var sh = new SKPaint { Color = new SKColor(0, 0, 0, 165), IsAntialias = true };
            canvas.DrawText(fullText, -textW / 2f + 1f, font.Size * 0.35f + 1f, SKTextAlign.Left, font, sh);
        }
        using var textPaint = new SKPaint { Color = SKColors.White, IsAntialias = true };
        canvas.DrawText(fullText, -textW / 2f, font.Size * 0.35f, SKTextAlign.Left, font, textPaint);
    }

    private void DrawMiniSparkline(
        SKCanvas canvas, TelemetryWidgetConfig widget, float value, float maxScale, string displayText, SKColor color)
    {
        float w = Math.Max(64f, widget.Width);
        float h = Math.Max(32f, widget.Height);
        var rect = new SKRect(-w / 2f, -h / 2f, w / 2f, h / 2f);

        SKColor sparkBgCol = SKColor.TryParse(widget.SecondaryColorHex, out var secBg) &&
                             !string.Equals(widget.SecondaryColorHex, "#1E293B", StringComparison.OrdinalIgnoreCase)
            ? new SKColor(secBg.Red, secBg.Green, secBg.Blue, 200)
            : new SKColor(11, 17, 30, 200);

        using var cardPaint = new SKPaint
        {
            Color = sparkBgCol,
            Style = SKPaintStyle.Fill,
            IsAntialias = true
        };
        canvas.DrawRoundRect(rect, 6f, 6f, cardPaint);

        using var borderPaint = new SKPaint
        {
            Color = new SKColor(color.Red, color.Green, color.Blue, 85),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1f,
            IsAntialias = true
        };
        canvas.DrawRoundRect(rect, 6f, 6f, borderPaint);

        // Curva de histórico
        if (_metricHistory.TryGetValue(widget.Metric, out var points) && points.Count > 1)
        {
            using var lineBuilder = new SKPathBuilder();
            using var areaBuilder = new SKPathBuilder();
            float plotLeft = rect.Left + 4f;
            float plotRight = rect.Right - 4f;
            float plotTop = rect.Top + 18f;
            float plotBottom = rect.Bottom - 4f;
            float plotW = plotRight - plotLeft;
            float plotH = Math.Max(8f, plotBottom - plotTop);

            for (int i = 0; i < points.Count; i++)
            {
                float px = plotLeft + (i / (float)Math.Max(1, points.Count - 1)) * plotW;
                float norm = Math.Clamp(points[i] / Math.Max(1f, maxScale), 0f, 1f);
                float py = plotBottom - norm * plotH;
                if (i == 0)
                {
                    lineBuilder.MoveTo(px, py);
                    areaBuilder.MoveTo(px, plotBottom);
                    areaBuilder.LineTo(px, py);
                }
                else
                {
                    lineBuilder.LineTo(px, py);
                    areaBuilder.LineTo(px, py);
                }
            }
            areaBuilder.LineTo(plotRight, plotBottom);
            areaBuilder.Close();

            using var linePath = lineBuilder.Detach();
            using var areaPath = areaBuilder.Detach();

            using var areaPaint = new SKPaint
            {
                Color = new SKColor(color.Red, color.Green, color.Blue, 45),
                Style = SKPaintStyle.Fill,
                IsAntialias = true
            };
            canvas.DrawPath(areaPath, areaPaint);

            using var strokePaint = new SKPaint
            {
                Color = color,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1.6f,
                IsAntialias = true
            };
            canvas.DrawPath(linePath, strokePaint);
        }

        // Cabeçalho com Label à esquerda e Valor à direita
        var tf = GetTypeface(widget.FontFamily, widget.IsBold);
        using var lblFont = new SKFont(tf, 9f);
        using var valFont = new SKFont(tf, Math.Clamp(widget.FontSize, 10f, 16f));
        using var lblPaint = new SKPaint { Color = new SKColor(148, 163, 184), IsAntialias = true };
        using var valPaint = new SKPaint { Color = SKColors.White, IsAntialias = true };

        if (!string.IsNullOrEmpty(widget.Label))
        {
            canvas.DrawText(widget.Label, rect.Left + 6f, rect.Top + 13f, SKTextAlign.Left, lblFont, lblPaint);
        }
        float vw = valFont.MeasureText(displayText);
        if (widget.ShowShadow)
        {
            using var sh = new SKPaint { Color = new SKColor(0, 0, 0, 165), IsAntialias = true };
            canvas.DrawText(displayText, rect.Right - vw - 5f, rect.Top + 15f, SKTextAlign.Left, valFont, sh);
        }
        canvas.DrawText(displayText, rect.Right - vw - 6f, rect.Top + 14f, SKTextAlign.Left, valFont, valPaint);
    }

    private void DrawDigitalCard(
        SKCanvas canvas, TelemetryWidgetConfig widget, string displayText, SKColor color)
    {
        float w = Math.Max(48f, widget.Width);
        float h = Math.Max(24f, widget.Height);
        var rect = new SKRect(-w / 2f, -h / 2f, w / 2f, h / 2f);

        SKColor cardFillCol = SKColor.TryParse(widget.SecondaryColorHex, out var secBg) &&
                              !string.Equals(widget.SecondaryColorHex, "#1E293B", StringComparison.OrdinalIgnoreCase)
            ? new SKColor(secBg.Red, secBg.Green, secBg.Blue, 205)
            : new SKColor(13, 19, 33, 210);

        using var bgPaint = new SKPaint
        {
            Color = cardFillCol,
            Style = SKPaintStyle.Fill,
            IsAntialias = true
        };
        canvas.DrawRoundRect(rect, 6f, 6f, bgPaint);

        // Barra lateral de destaque neon
        using var accentPaint = new SKPaint
        {
            Color = color,
            Style = SKPaintStyle.Fill,
            IsAntialias = true
        };
        canvas.DrawRoundRect(new SKRect(rect.Left, rect.Top + 4f, rect.Left + 3.5f, rect.Bottom - 4f), 2f, 2f, accentPaint);

        using var borderPaint = new SKPaint
        {
            Color = new SKColor(color.Red, color.Green, color.Blue, 75),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1f,
            IsAntialias = true
        };
        canvas.DrawRoundRect(rect, 6f, 6f, borderPaint);

        var tf = GetTypeface(widget.FontFamily, widget.IsBold);
        if (!string.IsNullOrEmpty(widget.Label))
        {
            using var lblFont = new SKFont(tf, 8.5f);
            using var lblPaint = new SKPaint { Color = color, IsAntialias = true };
            float lw = lblFont.MeasureText(widget.Label);
            canvas.DrawText(widget.Label, -lw / 2f, rect.Top + 11f, SKTextAlign.Left, lblFont, lblPaint);

            float valSize = widget.FontSize > 0 ? widget.FontSize : 14f;
            using var valFont = new SKFont(tf, valSize);
            using var valPaint = new SKPaint { Color = SKColors.White, IsAntialias = true };
            float vw = valFont.MeasureText(displayText);
            canvas.DrawText(displayText, -vw / 2f, rect.Bottom - 6f, SKTextAlign.Left, valFont, valPaint);
        }
        else
        {
            float valSize = widget.FontSize > 0 ? widget.FontSize : 15f;
            using var valFont = new SKFont(tf, valSize);
            using var valPaint = new SKPaint { Color = SKColors.White, IsAntialias = true };
            float vw = valFont.MeasureText(displayText);
            canvas.DrawText(displayText, -vw / 2f, valSize * 0.35f, SKTextAlign.Left, valFont, valPaint);
        }
    }

    private void DrawTextOnly(
        SKCanvas canvas, TelemetryWidgetConfig widget, string displayText, SKColor color)
    {
        string fullText = string.IsNullOrEmpty(widget.Label)
            ? displayText
            : (string.IsNullOrEmpty(displayText) ? widget.Label : $"{widget.Label} {displayText}");

        float fontSize = widget.FontSize > 0 ? widget.FontSize : 16f;
        var tf = GetTypeface(widget.FontFamily, widget.IsBold);
        using var font = new SKFont(tf, fontSize);
        float textW = font.MeasureText(fullText);

        // Sombra suave para garantir legibilidade sobre qualquer vídeo ou máscara
        if (widget.ShowShadow)
        {
            using var shadowPaint = new SKPaint { Color = new SKColor(0, 0, 0, 185), IsAntialias = true };
            canvas.DrawText(fullText, -textW / 2f + 1.5f, fontSize * 0.35f + 1.5f, SKTextAlign.Left, font, shadowPaint);
        }

        using var textPaint = new SKPaint { Color = color, IsAntialias = true };
        canvas.DrawText(fullText, -textW / 2f, fontSize * 0.35f, SKTextAlign.Left, font, textPaint);
    }

    #endregion

    #region Editor Grid & Selection Highlight (Preview Only)

    private void DrawEditorGridOverlay(SKCanvas canvas)
    {
        using var gridPaint = new SKPaint
        {
            Color = new SKColor(255, 255, 255, 22),
            StrokeWidth = 1f
        };
        for (int x = 20; x < CanvasWidth; x += 20) canvas.DrawLine(x, 0, x, CanvasHeight, gridPaint);
        for (int y = 20; y < CanvasHeight; y += 20) canvas.DrawLine(0, y, CanvasWidth, y, gridPaint);

        using var centerPaint = new SKPaint
        {
            Color = new SKColor(0, 240, 255, 65),
            StrokeWidth = 1f,
            PathEffect = SKPathEffect.CreateDash(new[] { 4f, 4f }, 0)
        };
        canvas.DrawLine(CanvasWidth / 2f, 0, CanvasWidth / 2f, CanvasHeight, centerPaint);
        canvas.DrawLine(0, CanvasHeight / 2f, CanvasWidth, CanvasHeight / 2f, centerPaint);
    }

    private static void DrawSelectionHighlight(SKCanvas canvas, TelemetryWidgetConfig w)
    {
        if (!w.IsVisible)
        {
            return;
        }

        var (halfW, halfH) = GetWidgetHitBox(w);
        SKColor highlightCol = w.IsLocked
            ? new SKColor(245, 158, 11, 220) // Âmbar indica camada bloqueada contra arrasto
            : new SKColor(0, 240, 255, 230);

        canvas.Save();
        canvas.Translate(w.X, w.Y);
        if (w.RotationDegrees != 0f)
        {
            canvas.RotateDegrees(w.RotationDegrees);
        }

        var rect = new SKRect(-halfW, -halfH, halfW, halfH);

        using var selPaint = new SKPaint
        {
            Color = highlightCol,
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1.5f,
            IsAntialias = true,
            PathEffect = SKPathEffect.CreateDash(new[] { 5f, 3.5f }, 0)
        };
        canvas.DrawRoundRect(rect, 4f, 4f, selPaint);

        // Centro do widget (âncora X, Y)
        using var centerPaint = new SKPaint
        {
            Color = highlightCol,
            StrokeWidth = 1.2f,
            IsAntialias = true
        };
        canvas.DrawLine(-4f, 0, 4f, 0, centerPaint);
        canvas.DrawLine(0, -4f, 0, 4f, centerPaint);

        if (!w.IsLocked)
        {
            // Haste e manopla circular de rotação no topo (clicável e arrastável)
            float rotKnobY = -halfH - 18f;
            using var handleLinePaint = new SKPaint
            {
                Color = new SKColor(56, 189, 248, 220),
                StrokeWidth = 1.6f,
                IsAntialias = true
            };
            using var handleFillPaint = new SKPaint
            {
                Color = new SKColor(248, 250, 252, 255),
                Style = SKPaintStyle.Fill,
                IsAntialias = true
            };
            using var handleStrokePaint = new SKPaint
            {
                Color = new SKColor(2, 132, 199, 255),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = 1.8f,
                IsAntialias = true
            };
            using var knobCenterPaint = new SKPaint
            {
                Color = new SKColor(2, 132, 199, 255),
                Style = SKPaintStyle.Fill,
                IsAntialias = true
            };

            canvas.DrawLine(0, -halfH, 0, rotKnobY + 5.5f, handleLinePaint);
            canvas.DrawCircle(0, rotKnobY, 5.8f, handleFillPaint);
            canvas.DrawCircle(0, rotKnobY, 5.8f, handleStrokePaint);
            canvas.DrawCircle(0, rotKnobY, 2.0f, knobCenterPaint);

            // 8 alças quadradas de redimensionamento (4 cantos + 4 meios das bordas)
            ReadOnlySpan<(float hx, float hy)> handles = stackalloc (float, float)[]
            {
                (-halfW, -halfH),
                (halfW, -halfH),
                (-halfW, halfH),
                (halfW, halfH),
                (-halfW, 0f),
                (halfW, 0f),
                (0f, -halfH),
                (0f, halfH)
            };

            const float hs = 3.8f;
            for (int i = 0; i < handles.Length; i++)
            {
                var (hx, hy) = handles[i];
                var hRect = new SKRect(hx - hs, hy - hs, hx + hs, hy + hs);
                canvas.DrawRoundRect(hRect, 1.5f, 1.5f, handleFillPaint);
                canvas.DrawRoundRect(hRect, 1.5f, 1.5f, handleStrokePaint);
            }
        }

        canvas.Restore();
    }

    #endregion

    private static unsafe void ConvertBgraToRgb565(SKBitmap bitmap, byte[] outputBuffer, bool isBigEndian)
    {
        byte* src = (byte*)bitmap.GetPixels().ToPointer();
        int totalPixels = bitmap.Width * bitmap.Height;

        fixed (byte* dstBytes = outputBuffer)
        {
            if (!isBigEndian)
            {
                // Little-Endian RGB565 (Frozen Warframe 240x320 / 320x240 padrão)
                ushort* dst = (ushort*)dstBytes;
                for (int i = 0; i < totalPixels; i++)
                {
                    byte b = src[0];
                    byte g = src[1];
                    byte r = src[2];
                    src += 4;
                    dst[i] = (ushort)(((r >> 3) << 11) | ((g >> 2) << 5) | (b >> 3));
                }
            }
            else
            {
                // Big-Endian RGB565 (320x320 Vision / SPI Mode 2)
                int outIdx = 0;
                for (int i = 0; i < totalPixels; i++)
                {
                    byte b = src[0];
                    byte g = src[1];
                    byte r = src[2];
                    src += 4;
                    dstBytes[outIdx] = (byte)((r & 0xF8) + (g >> 5));
                    dstBytes[outIdx + 1] = (byte)(((g << 3) & 0xE0) + (b >> 3));
                    outIdx += 2;
                }
            }
        }
    }

    public void Dispose()
    {
        if (!_isDisposed)
        {
            lock (_renderLock)
            {
                _cachedFrames?.ForEach(b => b.Dispose());
                _cachedFrames?.Clear();
                _staticBackgroundBitmap?.Dispose();
                _maskBitmap?.Dispose();
                foreach (var tf in _typefaceCache.Values)
                {
                    tf.Dispose();
                }
                _typefaceCache.Clear();
                _screenCaptureBitmap.Dispose();
                _previewCanvas.Dispose();
                _previewBitmap.Dispose();
                _canvas.Dispose();
                _canvasBitmap.Dispose();
                _physicalCanvas.Dispose();
                _physicalBitmap.Dispose();
                _isDisposed = true;
            }
            GC.SuppressFinalize(this);
        }
    }
}
