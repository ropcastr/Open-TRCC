using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using WatercoolerLcd.Core;
using WatercoolerLcd.Renderer;
using WatercoolerLcd.Telemetry;

namespace WatercoolerLcd.App.Services;

internal static class ThemeThumbnailService
{
    public static Task<BitmapSource?[]> RenderPresetThumbnailsAsync(IReadOnlyList<ThemeConfig> presets)
    {
        return Task.Run(() =>
        {
            var results = new BitmapSource?[presets.Count];
            var sampleMetrics = new HardwareMetrics
            {
                CpuTemperature = 48f,
                CpuUsage = 26f,
                CpuPowerWatts = 38f,
                GpuTemperature = 64f,
                GpuUsage = 54f,
                GpuPowerWatts = 115f,
                RamUsagePercent = 58f,
                PumpFanRpm = 2450f,
                Timestamp = DateTime.Now
            };

            for (int i = 0; i < presets.Count; i++)
            {
                try
                {
                    using var renderer = new LcdRenderer(presets[i].Clone());
                    _ = renderer.RenderFrame(sampleMetrics, includePreview: true, advanceAnimation: false);
                    byte[] bgra = renderer.GetPreviewBgraBytes();

                    var bmp = BitmapSource.Create(
                        renderer.OutputWidth,
                        renderer.OutputHeight,
                        96,
                        96,
                        System.Windows.Media.PixelFormats.Bgra32,
                        null,
                        bgra,
                        renderer.OutputWidth * 4);
                    bmp.Freeze();
                    results[i] = bmp;
                }
                catch
                {
                    results[i] = null;
                }
            }
            return results;
        });
    }
}
