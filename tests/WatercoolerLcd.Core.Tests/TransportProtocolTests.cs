using System;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using WatercoolerLcd.Core;
using WatercoolerLcd.Core.Transports;
using WatercoolerLcd.Renderer;
using WatercoolerLcd.Telemetry;
using Xunit;

namespace WatercoolerLcd.Core.Tests;

public sealed class TransportProtocolTests
{
    [Fact]
    public void CreateInitReport_MatchesProven5302HandshakeTemplate()
    {
        byte[] init = HighResHidPacketBuilder.CreateInitReport();

        Assert.Equal(513, init.Length);
        Assert.Equal(0x00, init[0]); // Report ID
        Assert.Equal(new byte[] { 0xDA, 0xDB, 0xDC, 0xDD }, init[1..5]);
        Assert.Equal(0x01, init[13]);

        for (int i = 5; i < init.Length; i++)
        {
            if (i == 13) continue;
            Assert.Equal(0x00, init[i]);
        }
    }

    [Fact]
    public void TryParseHandshakeResponse_ExtractsTrccV2182SubPmAndSerialWithoutConfusingLengthMarker()
    {
        byte[] resp = new byte[513];
        resp[0] = 0x00;
        resp[1] = 0xDA;
        resp[2] = 0xDB;
        resp[3] = 0xDC;
        resp[4] = 0xDD;
        resp[5] = 0x04; // sub = 4
        resp[6] = 54;   // pm = 54 (360x360 quando sub == 4)
        resp[13] = 0x01;
        resp[17] = 16;  // marcador de comprimento do serial (16 bytes em [21..37]), NÃO é pm!

        byte[] serialBytes =
        {
            0x10, 0x20, 0x30, 0x40, 0x50, 0x60, 0x70, 0x80,
            0x90, 0xA0, 0xB0, 0xC0, 0xD0, 0xE0, 0xF0, 0x01
        };
        Buffer.BlockCopy(serialBytes, 0, resp, 21, serialBytes.Length);

        bool ok = HighResHidPacketBuilder.TryParseHandshakeResponse(resp, out byte pm, out byte sub, out string? serial);

        Assert.True(ok);
        Assert.Equal(54, pm);
        Assert.Equal(4, sub);
        Assert.Equal("102030405060708090A0B0C0D0E0F001", serial);

        // Fallback legado (quando byte[6] == 0 e byte[17] != 16)
        byte[] legacyResp = new byte[64];
        legacyResp[1] = 0xDA;
        legacyResp[2] = 0xDB;
        legacyResp[3] = 0xDC;
        legacyResp[4] = 0xDD;
        legacyResp[13] = 0x01;
        legacyResp[17] = 63;
        legacyResp[21] = 2;

        Assert.True(HighResHidPacketBuilder.TryParseHandshakeResponse(legacyResp, out byte legPm, out byte legSub, out string? legSerial));
        Assert.Equal(63, legPm);
        Assert.Equal(2, legSub);
        Assert.Null(legSerial);
    }

    [Fact]
    public void TryParseHandshakeResponse_RejectsInvalidMagicOrShortBuffer()
    {
        byte[] shortResp = new byte[18];
        Assert.False(HighResHidPacketBuilder.TryParseHandshakeResponse(shortResp, out _, out _, out _));

        byte[] badMagic = HighResHidPacketBuilder.CreateInitReport();
        badMagic[2] = 0x00;
        Assert.False(HighResHidPacketBuilder.TryParseHandshakeResponse(badMagic, out _, out _, out _));

        byte[] badMarker = HighResHidPacketBuilder.CreateInitReport();
        badMarker[13] = 0x02;
        Assert.False(HighResHidPacketBuilder.TryParseHandshakeResponse(badMarker, out _, out _, out _));
    }

    [Fact]
    public void BuildJpegFramePayload_Builds20ByteAnd64ByteHeadersAccurately()
    {
        byte[] sampleJpeg = { 0xFF, 0xD8, 0xFF, 0xE0, 0x11, 0x22, 0xFF, 0xD9 };

        // 480x480 HID (pm == 72, myDeviceMode == 3 -> cabeçalho de 20 bytes DA DB DC DD)
        Assert.True(LcdDeviceCatalog.TryGetHighResolutionHidProfile(72, 0, out var profile20));
        Assert.Equal(20, profile20.HidPayloadHeaderBytes);

        byte[] payload20 = HighResHidPacketBuilder.BuildJpegFramePayload(profile20, sampleJpeg);
        Assert.Equal(20 + sampleJpeg.Length, payload20.Length);
        Assert.Equal(new byte[] { 0xDA, 0xDB, 0xDC, 0xDD }, payload20[0..4]);
        Assert.Equal(0x02, payload20[4]);
        Assert.Equal(480, BitConverter.ToInt32(payload20, 8));
        Assert.Equal(480, BitConverter.ToInt32(payload20, 12));
        Assert.Equal(sampleJpeg.Length, BitConverter.ToInt32(payload20, 16));
        Assert.Equal(sampleJpeg, payload20[20..]);

        // 1600x720 HID (pm == 63 -> cabeçalho de 64 bytes 12 34 56 78)
        Assert.True(LcdDeviceCatalog.TryGetHighResolutionHidProfile(63, 0, out var profile64));
        Assert.Equal(64, profile64.HidPayloadHeaderBytes);

        byte[] payload64 = HighResHidPacketBuilder.BuildJpegFramePayload(profile64, sampleJpeg);
        Assert.Equal(64 + sampleJpeg.Length, payload64.Length);
        Assert.Equal(new byte[] { 0x12, 0x34, 0x56, 0x78 }, payload64[0..4]);
        Assert.Equal(0x02, payload64[4]);
        Assert.Equal(1600, BitConverter.ToInt32(payload64, 8));
        Assert.Equal(720, BitConverter.ToInt32(payload64, 12));
        Assert.Equal(0x02, payload64[56]);
        Assert.Equal(sampleJpeg.Length, BitConverter.ToInt32(payload64, 60));
        Assert.Equal(sampleJpeg, payload64[64..]);
    }

    [Fact]
    public void BuildJpegFramePayload_Enforces450kFirmwareCeilingAndProfileCap()
    {
        var customProfile = new LcdDeviceProfile(
            "test-high-cap", "Test", 1920, 462,
            LcdProtocolFamily.HighResolutionUsbHid, LcdPixelByteOrder.LittleEndian,
            HidPayloadHeaderBytes: 64, MaxJpegBytes: 449_999);

        byte[] oversizedFirmware = new byte[450_000];
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            HighResHidPacketBuilder.BuildJpegFramePayload(customProfile, oversizedFirmware));

        Assert.True(LcdDeviceCatalog.TryGetHighResolutionHidProfile(36, 0, out var square240));
        byte[] oversizedForSquare = new byte[square240.MaxJpegBytes + 1];
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            HighResHidPacketBuilder.BuildJpegFramePayload(square240, oversizedForSquare));
    }

    [Fact]
    public void BuildRgb565FramePayload_Pads640x172RowsTo225280BytesWith20ByteHeader()
    {
        Assert.True(LcdDeviceCatalog.TryGetHighResolutionHidProfile(59, 0, out var profile640x172));
        Assert.Equal(LcdHidFrameEncoding.Rgb565BigEndian, profile640x172.HidFrameEncoding);

        byte[] raw = new byte[640 * 172 * 2]; // 220.160 bytes
        raw[0] = 0xAA;
        raw[343] = 0xBB; // fim da linha 0

        byte[] payload = HighResHidPacketBuilder.BuildRgb565FramePayload(profile640x172, raw);

        Assert.Equal(20 + 225_280, payload.Length);
        Assert.Equal(new byte[] { 0xDA, 0xDB, 0xDC, 0xDD }, payload[0..4]);
        Assert.Equal(0x01, payload[4]); // Modo RGB565
        Assert.Equal(640, BitConverter.ToInt32(payload, 8));
        Assert.Equal(172, BitConverter.ToInt32(payload, 12));
        Assert.Equal(225_280, BitConverter.ToInt32(payload, 16));

        // 4 bytes de padding zero antes da linha 0 + 4 bytes finais
        Assert.Equal(0x00, payload[20 + 3]);
        Assert.Equal(0xAA, payload[20 + 4]);
        Assert.Equal(0xBB, payload[20 + 4 + 343]);
        Assert.Equal(0x00, payload[20 + 4 + 344]);
    }

    [Fact]
    public void SliceIntoHidReports_Slices512ByteChunksWithReportIdZeroAndZeroPadding()
    {
        byte[] payload = new byte[1050];
        for (int i = 0; i < payload.Length; i++)
        {
            payload[i] = (byte)((i % 251) + 1);
        }

        byte[][] reports = HighResHidPacketBuilder.SliceIntoHidReports(payload);

        Assert.Equal(3, reports.Length);
        foreach (var r in reports)
        {
            Assert.Equal(513, r.Length);
            Assert.Equal(0x00, r[0]);
        }

        Assert.Equal(payload[0..512], reports[0][1..513]);
        Assert.Equal(payload[512..1024], reports[1][1..513]);
        Assert.Equal(payload[1024..1050], reports[2][1..27]);

        // Restante do último relatório preenchido com zeros
        for (int i = 27; i < 513; i++)
        {
            Assert.Equal(0x00, reports[2][i]);
        }
    }

    [Fact]
    public void UltrawidePacketBuilder_FiltersKeyboardInterfaceAndSelectsSecondary2560x720Monitor()
    {
        Assert.True(UltrawidePacketBuilder.IsCompositeKeyboardInterface(
            @"\\?\hid#vid_0418&pid_5304&mi_01#8&1234&0&0000#{884b96c3-56ef-11d1-bc8c-00a0c91405dd}\kbd"));
        Assert.False(UltrawidePacketBuilder.IsCompositeKeyboardInterface(
            @"\\?\hid#vid_0418&pid_5304&mi_00#8&1234&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}"));

        var monitorsNoUltrawide = new[]
        {
            new LcdMonitorRect(0, 0, 1920, 1080),
            new LcdMonitorRect(1920, 0, 2560, 1440)
        };
        Assert.False(UltrawidePacketBuilder.TrySelectUltrawideMonitor(monitorsNoUltrawide, 0, out _, out _));

        var monitorsWithLandscapeAndPortrait = new[]
        {
            new LcdMonitorRect(0, 0, 2560, 1440),
            new LcdMonitorRect(2560, 0, 2560, 720),
            new LcdMonitorRect(5120, 0, 720, 2560)
        };

        Assert.True(UltrawidePacketBuilder.TrySelectUltrawideMonitor(
            monitorsWithLandscapeAndPortrait, 0, out var firstRect, out var firstProfile));
        Assert.Equal(new LcdMonitorRect(2560, 0, 2560, 720), firstRect);
        Assert.Equal(2560, firstProfile.Width);
        Assert.Equal(720, firstProfile.Height);

        Assert.True(UltrawidePacketBuilder.TrySelectUltrawideMonitor(
            monitorsWithLandscapeAndPortrait, 1, out var secondRect, out var secondProfile));
        Assert.Equal(new LcdMonitorRect(5120, 0, 720, 2560), secondRect);
        Assert.Equal(720, secondProfile.Width);
        Assert.Equal(2560, secondProfile.Height);
    }

    [Fact]
    public void UltrawidePacketBuilder_EncodesTrccLcdAppSlot0HeaderAccurately()
    {
        Assert.Equal("TRCCLCDAPP2570", UltrawidePacketBuilder.GetTrccLcdAppSharedMemoryName());

        var screen = new LcdMonitorRect(1920, -120, 2560, 720);
        string media = @"C:\Themes\warframe.mp4";
        byte[] slot0 = UltrawidePacketBuilder.BuildTrccLcdAppSlot0Payload(1, screen, 270, media);

        Assert.Equal(1, slot0[0]);
        Assert.Equal(1920, BitConverter.ToInt32(slot0, 1));
        Assert.Equal(-120, BitConverter.ToInt32(slot0, 5));
        Assert.Equal(2560, BitConverter.ToInt32(slot0, 9));
        Assert.Equal(720, BitConverter.ToInt32(slot0, 13));
        Assert.Equal(3, slot0[17]); // 270 / 90 == 3
        int pathLen = BitConverter.ToInt32(slot0, 18);
        Assert.Equal(Encoding.UTF8.GetByteCount(media), pathLen);
        Assert.Equal(media, Encoding.UTF8.GetString(slot0, 22, pathLen));

        // Validação de dimensões e tamanho do buffer BGRA32
        byte[] validBgra = new byte[2560 * 720 * 4];
        UltrawidePacketBuilder.ValidateBgraFrame(validBgra, 2560, 720);
        Assert.Throws<ArgumentOutOfRangeException>(() => UltrawidePacketBuilder.ValidateBgraFrame(validBgra, 1920, 1080));
        Assert.Throws<ArgumentException>(() => UltrawidePacketBuilder.ValidateBgraFrame(new byte[1024], 2560, 720));
    }

    [Fact]
    public void LcdDeviceCatalog_PreservesFrozenWarframeSpiAndBlocksUnknownHidVariants()
    {
        Assert.True(LcdDeviceCatalog.TryGetSpiProfile(0x32, out var warframe));
        Assert.Equal(320, warframe.Width);
        Assert.Equal(240, warframe.Height);
        Assert.Equal(240, warframe.EffectiveWireWidth);
        Assert.Equal(320, warframe.EffectiveWireHeight);
        Assert.Equal(90, warframe.WirePreRotationDegrees);
        Assert.Equal(153_600, warframe.FrameByteCount);
        Assert.False(warframe.IsBigEndianRgb565);
        Assert.Equal((byte)0xDC, warframe.TrccPackageMagic);

        // Display HID 240x320 na fiação (pm == 49): inicia em Paisagem 320x240 na UI, mas envia 240x320 no protocolo USB
        Assert.True(LcdDeviceCatalog.TryGetHighResolutionHidProfile(49, 0, out var hid49));
        Assert.Equal(320, hid49.Width);
        Assert.Equal(240, hid49.Height);
        Assert.Equal(240, hid49.EffectiveWireWidth);
        Assert.Equal(320, hid49.EffectiveWireHeight);
        Assert.Equal(90, hid49.WirePreRotationDegrees);
        byte[] hid49Payload = HighResHidPacketBuilder.BuildRgb565FramePayload(hid49, new byte[240 * 320 * 2]);
        Assert.Equal(240, BitConverter.ToInt32(hid49Payload, 8));
        Assert.Equal(320, BitConverter.ToInt32(hid49Payload, 12));

        // Hard Evidence Gate: variantes desconhecidas devem retornar false
        Assert.False(LcdDeviceCatalog.TryGetHighResolutionHidProfile(0xFE, 0xFF, out _));
    }

    [Fact]
    public void OriginalBinary_InitArrayAndUltrawideNopStubs_MatchStaticAuditWhenPresent()
    {
        // Localiza opcionalmente _backup_original/TRCC.exe subindo a árvore do repositório (somente leitura estática PE)
        string? dir = AppContext.BaseDirectory;
        string? trccPath = null;
        for (int i = 0; i < 7 && dir != null; i++)
        {
            string candidate = Path.Combine(dir, "_backup_original", "TRCC.exe");
            if (File.Exists(candidate))
            {
                trccPath = candidate;
                break;
            }
            dir = Directory.GetParent(dir)?.FullName;
        }

        if (trccPath == null)
        {
            return; // Em ambientes de CI sem a pasta de backup proprietária, ignora sem falhar.
        }

        using var fs = File.OpenRead(trccPath);
        using var peReader = new PEReader(fs);
        var mdReader = peReader.GetMetadataReader();

        // 1. Verifica FieldRVA de 0x04000896 (ECC65F5C... = array de 20 bytes de handshake 0416:5302)
        var initField = mdReader.GetFieldDefinition(MetadataTokens.FieldDefinitionHandle(0x896));
        int rva = initField.GetRelativeVirtualAddress();
        Assert.True(rva > 0);
        byte[] initTemplate = peReader.GetSectionData(rva).GetReader(0, 20).ReadBytes(20);
        byte[] expectedInitReport = HighResHidPacketBuilder.CreateInitReport();
        Assert.Equal(expectedInitReport[1..21], initTemplate);

        // 2. Verifica que UCDevice.DeviceDataReceived4 (0x060000A2) e SendDeviceData4 (0x060000A3) são stubs nop; ret
        foreach (int rowId in new[] { 0xA2, 0xA3 })
        {
            var methodDef = mdReader.GetMethodDefinition(MetadataTokens.MethodDefinitionHandle(rowId));
            string name = mdReader.GetString(methodDef.Name);
            Assert.Contains("4", name);
            var body = peReader.GetMethodBody(methodDef.RelativeVirtualAddress);
            byte[] il = body.GetILBytes()!;
            // Em compilação Debug/Release C#, um método vazio tem apenas [0x2A] (ret) ou [0x00, 0x2A] (nop, ret)
            Assert.True(il is [0x2A] or [0x00, 0x2A], $"Esperado stub vazio em {name}, mas encontrado IL de {il.Length} bytes.");
        }
    }

    [Fact]
    public void DirectScsiStructLayout_MatchesWindowsKernelSizeOnCurrentArchitecture()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        ushort expectedHeaderSize = (ushort)(IntPtr.Size == 8 ? 56 : 44);
        Assert.Equal(expectedHeaderSize, LcdDriver.NativeScsiHeaderSize);
        Assert.True(LcdDriver.NativeScsiSenseOffset >= LcdDriver.NativeScsiHeaderSize);
    }

    [Fact]
    public void ComputeContentFitRect_HonorsProportionalWidthHeightAndStretchModes()
    {
        // Fonte 16:9 (160x90) em destino 4:3 (320x240)
        var fill = LcdRenderer.ComputeContentFitRect(160, 90, 320, 240, MediaFitMode.FillProportional);
        Assert.True(fill.Width > 320f);
        Assert.Equal(240f, fill.Height, 1);

        var contain = LcdRenderer.ComputeContentFitRect(160, 90, 320, 240, MediaFitMode.ContainProportional);
        Assert.Equal(320f, contain.Width, 1);
        Assert.Equal(180f, contain.Height, 1);

        var fitW = LcdRenderer.ComputeContentFitRect(160, 90, 320, 240, MediaFitMode.FitWidthOnly);
        Assert.Equal(320f, fitW.Width, 1);
        Assert.Equal(180f, fitW.Height, 1);

        var fitH = LcdRenderer.ComputeContentFitRect(160, 90, 320, 240, MediaFitMode.FitHeightOnly);
        Assert.Equal(240f, fitH.Height, 1);
        Assert.True(fitH.Width > 320f);

        var stretch = LcdRenderer.ComputeContentFitRect(160, 90, 320, 240, MediaFitMode.StretchToFill);
        Assert.Equal(320f, stretch.Width, 1);
        Assert.Equal(240f, stretch.Height, 1);
    }

    [Fact]
    public void MapPhysicalToCanvas_RoundTripsCoordinatesAcrossImageRotations()
    {
        using var renderer = new LcdRenderer(ThemeConfig.CreateUniversalDashboard());
        var metrics = new HardwareMetrics();

        foreach (float angle in new[] { 0f, 90f, 180f, 270f })
        {
            renderer.CurrentTheme.SetEffectiveImageRotationDegrees(angle);
            _ = renderer.RenderFrame(metrics, includePreview: false, advanceAnimation: false);

            var (cx, cy) = renderer.MapPhysicalToCanvas(renderer.OutputWidth / 2f, renderer.OutputHeight / 2f);
            Assert.Equal(renderer.CanvasWidth / 2f, cx, 1);
            Assert.Equal(renderer.CanvasHeight / 2f, cy, 1);
        }
    }

    [Fact]
    public void OpenTrccThemePackage_SaveAndLoad_RoundTripsThemeAndMediaIntegrity()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "OpenTrccTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            string mediaPath = Path.Combine(tempRoot, "sample_bg.png");
            File.WriteAllBytes(mediaPath, new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4 });

            var theme = ThemeConfig.CreateUniversalDashboard();
            theme.Name = "RoundTripAudit";
            theme.BackgroundStyle = BackgroundStylePreset.CustomMediaOrSolid;
            theme.BackgroundMediaFile = mediaPath;

            string pkgPath = Path.Combine(tempRoot, "audit.otrcc");
            OpenTrccThemePackage.Save(pkgPath, theme);

            string extractDir = Path.Combine(tempRoot, "extracted");
            var loaded = OpenTrccThemePackage.Load(pkgPath, extractDir);

            Assert.Equal("RoundTripAudit", loaded.Name);
            Assert.Equal(theme.Widgets.Count, loaded.Widgets.Count);
            Assert.NotNull(loaded.BackgroundMediaFile);
            Assert.True(File.Exists(loaded.BackgroundMediaFile));
            Assert.Equal(File.ReadAllBytes(mediaPath), File.ReadAllBytes(loaded.BackgroundMediaFile!));
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public void ParseFfmpegDurationSeconds_ExtractsDurationFromStderr()
    {
        string stderr = "  Duration: 00:01:23.50, start: 0.000000, bitrate: 4123 kb/s";
        float? duration = LcdRenderer.ParseFfmpegDurationSeconds(stderr);
        Assert.NotNull(duration);
        Assert.Equal(83.5f, duration!.Value, 2);

        Assert.Null(LcdRenderer.ParseFfmpegDurationSeconds("no duration here"));
    }

    [Fact]
    public void ExtractDominantColorsFromBitmap_ReturnsDistinctHexColors()
    {
        using var bmp = new SkiaSharp.SKBitmap(64, 64, SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Premul);
        using (var canvas = new SkiaSharp.SKCanvas(bmp))
        {
            canvas.Clear(new SkiaSharp.SKColor(0, 220, 255));
            using var paint = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(255, 45, 145) };
            canvas.DrawRect(0, 0, 32, 64, paint);
        }

        var colors = LcdRenderer.ExtractDominantColorsFromBitmap(bmp, 4);
        Assert.True(colors.Count >= 2);
        Assert.All(colors, c => Assert.StartsWith("#", c));
    }

    [Fact]
    public void SensorSelectionPreferences_DefaultsToAutomaticNulls()
    {
        var prefs = new SensorSelectionPreferences();
        Assert.Null(prefs.PreferredGpuId);
        Assert.Null(prefs.PreferredPumpFanId);
        Assert.Null(prefs.PreferredCpuFanId);
        Assert.Null(prefs.PreferredDiskId);
    }

    [Fact]
    public void ThermalAlert_DrawsRedPulseWithoutThrowing()
    {
        using var renderer = new LcdRenderer(ThemeConfig.CreateUniversalDashboard())
        {
            ThermalAlertEnabled = true,
            ThermalAlertCpuThreshold = 80f,
            ThermalAlertGpuThreshold = 80f
        };

        byte[] frame = renderer.RenderFrame(new HardwareMetrics { CpuTemperature = 90f }, includePreview: false);
        Assert.Equal(320 * 240 * 2, frame.Length);
    }

    [Fact]
    public void TelemetryMonitor_IdentifiesVirtualLcdStorageDevicesForExclusion()
    {
        Assert.True(TelemetryMonitor.IsVirtualLcdStorage("USBLCD USB PRC System", "/hdd/2"));
        Assert.True(TelemetryMonitor.IsVirtualLcdStorage("Xsail USB PRC System", "/scsi/0"));
        Assert.False(TelemetryMonitor.IsVirtualLcdStorage("Samsung SSD 990 PRO 2TB", "/nvme/0"));
    }
}
