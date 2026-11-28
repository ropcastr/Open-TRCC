using System;
using System.IO;
using SkiaSharp;

namespace WatercoolerLcd.App;

public static class AssetInitializer
{
    public static void EnsureAssets()
    {
        try
        {
            string baseDir = AppContext.BaseDirectory;
            string runtimeAssetsDir = Path.Combine(baseDir, "Assets");
            string runtimeIco = Path.Combine(runtimeAssetsDir, "app_icon.ico");
            string runtimeLogo = Path.Combine(runtimeAssetsDir, "app_logo.png");

            // Se os ícones já estão presentes no diretório de execução (copiados no build/publish), nada a fazer.
            if (File.Exists(runtimeIco) && File.Exists(runtimeLogo))
            {
                return;
            }

            Directory.CreateDirectory(runtimeAssetsDir);

            string sourceJpg = Path.Combine(runtimeAssetsDir, "opentrcc_source.jpg");
            if (!File.Exists(sourceJpg))
            {
                return;
            }

            byte[] sourceBytes = File.ReadAllBytes(sourceJpg);
            if (sourceBytes.Length == 0)
            {
                return;
            }

            using var sourceBitmap = SKBitmap.Decode(sourceBytes);
            if (sourceBitmap == null)
            {
                return;
            }

            if (!File.Exists(runtimeLogo))
            {
                using var image = SKImage.FromBitmap(sourceBitmap);
                using var pngData = image.Encode(SKEncodedImageFormat.Png, 100);
                File.WriteAllBytes(runtimeLogo, pngData.ToArray());
            }

            if (!File.Exists(runtimeIco))
            {
                byte[] icoBytes = BuildMultiResolutionIco(sourceBitmap, new[] { 256, 128, 64, 48, 32, 16 });
                File.WriteAllBytes(runtimeIco, icoBytes);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[AssetInitializer] Warning: {ex.Message}");
        }
    }

    private static byte[] BuildMultiResolutionIco(SKBitmap source, int[] sizes)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);

        // ICO Header
        bw.Write((ushort)0); // Reserved
        bw.Write((ushort)1); // Type: 1 = Icon
        bw.Write((ushort)sizes.Length); // Image count

        var encodedFrames = new byte[sizes.Length][];
        for (int i = 0; i < sizes.Length; i++)
        {
            int sz = sizes[i];
            if (sz == 256)
            {
                using var resized = new SKBitmap(sz, sz, source.ColorType, source.AlphaType);
                source.ScalePixels(resized, SKSamplingOptions.Default);
                using var img = SKImage.FromBitmap(resized);
                using var data = img.Encode(SKEncodedImageFormat.Png, 100);
                encodedFrames[i] = data.ToArray();
            }
            else
            {
                encodedFrames[i] = EncodeDibFrame(source, sz);
            }
        }

        int offset = 6 + (16 * sizes.Length);
        for (int i = 0; i < sizes.Length; i++)
        {
            int sz = sizes[i];
            byte[] frame = encodedFrames[i];

            bw.Write((byte)(sz == 256 ? 0 : sz)); // Width
            bw.Write((byte)(sz == 256 ? 0 : sz)); // Height
            bw.Write((byte)0); // Color count
            bw.Write((byte)0); // Reserved
            bw.Write((ushort)1); // Color planes
            bw.Write((ushort)32); // Bits per pixel
            bw.Write((uint)frame.Length); // Image size in bytes
            bw.Write((uint)offset); // Image data offset

            offset += frame.Length;
        }

        for (int i = 0; i < sizes.Length; i++)
        {
            bw.Write(encodedFrames[i]);
        }

        return ms.ToArray();
    }

    private static byte[] EncodeDibFrame(SKBitmap source, int sz)
    {
        using var resized = new SKBitmap(sz, sz, SKColorType.Bgra8888, SKAlphaType.Premul);
        source.ScalePixels(resized, SKSamplingOptions.Default);

        int maskRowBytes = ((sz + 31) / 32) * 4;
        int maskSize = maskRowBytes * sz;
        int imageSize = (sz * sz * 4) + maskSize;
        int totalSize = 40 + imageSize;

        using var ms = new MemoryStream(totalSize);
        using var bw = new BinaryWriter(ms);

        // BITMAPINFOHEADER (40 bytes)
        bw.Write((uint)40); // biSize
        bw.Write((int)sz);  // biWidth
        bw.Write((int)(sz * 2)); // biHeight (doubled for XOR + AND masks)
        bw.Write((ushort)1); // biPlanes
        bw.Write((ushort)32); // biBitCount
        bw.Write((uint)0); // biCompression = BI_RGB
        bw.Write((uint)imageSize); // biSizeImage
        bw.Write((int)0); // biXPelsPerMeter
        bw.Write((int)0); // biYPelsPerMeter
        bw.Write((uint)0); // biClrUsed
        bw.Write((uint)0); // biClrImportant

        // Pixel data (bottom-up BGRA)
        var pixels = resized.Pixels;
        for (int y = sz - 1; y >= 0; y--)
        {
            for (int x = 0; x < sz; x++)
            {
                var color = pixels[y * sz + x];
                bw.Write(color.Blue);
                bw.Write(color.Green);
                bw.Write(color.Red);
                bw.Write(color.Alpha);
            }
        }

        // 1-bit AND mask (all zeroes for 32-bit ARGB)
        var maskBytes = new byte[maskSize];
        bw.Write(maskBytes);

        return ms.ToArray();
    }
}
