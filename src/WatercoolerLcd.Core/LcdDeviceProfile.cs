using System.Collections.Generic;
using System.Linq;

namespace WatercoolerLcd.Core;

public enum LcdProtocolFamily
{
    VirtualCanvas,
    SharedMemorySpi,
    DirectScsi,
    HighResolutionUsbHid,
    UltrawideUsbHid,
    AuxiliaryUsbHid,
    RgbControllerHid,
    BulkWinUsb
}

public enum LcdPixelByteOrder
{
    LittleEndian,
    BigEndian
}

public enum LcdHidFrameEncoding
{
    None = 0,
    Jpeg = 1,
    Rgb565BigEndian = 2,
    SecondaryMonitorBgra = 3
}

public sealed record LcdDeviceProfile(
    string Id,
    string DisplayName,
    int Width,
    int Height,
    LcdProtocolFamily Protocol,
    LcdPixelByteOrder PixelByteOrder,
    byte? SpiModelCode = null,
    ushort? VendorId = null,
    ushort? ProductId = null,
    int CommandReportBytes = 0,
    int BulkReportBytes = 0,
    byte? TrccPackageMagic = null,
    int HidPayloadHeaderBytes = 0,
    int MaxJpegBytes = 0,
    byte? HidPanelType = null,
    byte? HidPanelSubtype = null,
    LcdHidFrameEncoding HidFrameEncoding = LcdHidFrameEncoding.None,
    int WireWidth = 0,
    int WireHeight = 0,
    int WirePreRotationDegrees = 0)
{
    public int EffectiveWireWidth => WireWidth > 0 ? WireWidth : Width;
    public int EffectiveWireHeight => WireHeight > 0 ? WireHeight : Height;
    public int FrameByteCount => checked(EffectiveWireWidth * EffectiveWireHeight * 2);
    public bool IsBigEndianRgb565 => PixelByteOrder == LcdPixelByteOrder.BigEndian;
}

public static class LcdDeviceCatalog
{
    /// <summary>
    /// Teto global de bytes JPEG comprovado em TRCC.exe v2.1.8.2 (FormCZTV.ImageToJpg IL_4393: jpgBytes.Length &gt;= 450000).
    /// </summary>
    public const int GlobalMaxJpegBytes = 449_999;

    private static readonly IReadOnlyDictionary<byte, LcdDeviceProfile> SpiProfiles =
        new Dictionary<byte, LcdDeviceProfile>
        {
            [0x24] = new("spi-240-square", "LCD SPI 240 × 240", 240, 240,
                LcdProtocolFamily.SharedMemorySpi, LcdPixelByteOrder.LittleEndian, 0x24, TrccPackageMagic: 0xDD),
            [0x32] = new("frozen-warframe", "Frozen Warframe / Elite Vision 320 × 240", 320, 240,
                LcdProtocolFamily.SharedMemorySpi, LcdPixelByteOrder.LittleEndian, 0x32, TrccPackageMagic: 0xDC,
                WireWidth: 240, WireHeight: 320, WirePreRotationDegrees: 90),
            [0x33] = new("frozen-warframe-rev-b", "Frozen Warframe 320 × 240 (variante)", 320, 240,
                LcdProtocolFamily.SharedMemorySpi, LcdPixelByteOrder.LittleEndian, 0x33, TrccPackageMagic: 0xDC,
                WireWidth: 240, WireHeight: 320, WirePreRotationDegrees: 90),
            [0x64] = new("vision-320-square", "Frozen Warframe Pro / Core Vision 320 × 320", 320, 320,
                LcdProtocolFamily.SharedMemorySpi, LcdPixelByteOrder.BigEndian, 0x64, TrccPackageMagic: 0xDE),
            [0x65] = new("vision-mjolnir-320-square", "Frozen Vision / Mjolnir Vision 320 × 320", 320, 320,
                LcdProtocolFamily.SharedMemorySpi, LcdPixelByteOrder.BigEndian, 0x65, TrccPackageMagic: 0xDE)
        };

    public static IReadOnlyCollection<LcdDeviceProfile> KnownSpiProfiles => SpiProfiles.Values.ToArray();
    public static LcdDeviceProfile DefaultSpiProfile => SpiProfiles[0x32];

    public static LcdDeviceProfile VirtualCanvasProfile { get; } =
        new("virtual-320x240", "Canvas virtual 320 × 240", 320, 240,
            LcdProtocolFamily.VirtualCanvas, LcdPixelByteOrder.LittleEndian);

    public static LcdDeviceProfile Ultrawide2560x720Profile { get; } =
        new("ultrawide-2560x720", "Thermalright Ultrawide 2560 × 720 (0418:5304)", 2560, 720,
            LcdProtocolFamily.UltrawideUsbHid, LcdPixelByteOrder.LittleEndian,
            VendorId: 0x0418, ProductId: 0x5304, CommandReportBytes: 65, BulkReportBytes: 0,
            HidPanelSubtype: 1, HidFrameEncoding: LcdHidFrameEncoding.SecondaryMonitorBgra);

    public static LcdDeviceProfile Ultrawide720x2560Profile { get; } =
        new("ultrawide-720x2560", "Thermalright Ultrawide 720 × 2560 (0418:5304)", 720, 2560,
            LcdProtocolFamily.UltrawideUsbHid, LcdPixelByteOrder.LittleEndian,
            VendorId: 0x0418, ProductId: 0x5304, CommandReportBytes: 65, BulkReportBytes: 0,
            HidPanelSubtype: 1, HidFrameEncoding: LcdHidFrameEncoding.SecondaryMonitorBgra);

    public static LcdDeviceProfile UltrawidePresenceOnlyProfile { get; } =
        new("hid-ultrawide-presence", "Dongle Ultrawide Thermalright 0418:5304 (aguardando monitor 2560 × 720)", 0, 0,
            LcdProtocolFamily.UltrawideUsbHid, LcdPixelByteOrder.LittleEndian,
            VendorId: 0x0418, ProductId: 0x5304, CommandReportBytes: 65, BulkReportBytes: 0);

    public static IReadOnlyCollection<LcdDeviceProfile> KnownHidProfiles { get; } =
    [
        new("hid-rgb-controller", "Controlador RGB Thermalright", 0, 0,
            LcdProtocolFamily.RgbControllerHid, LcdPixelByteOrder.LittleEndian,
            VendorId: 0x0416, ProductId: 0x8001, CommandReportBytes: 65),
        new("hid-high-resolution", "Display LCD USB HID de alta resolução", 0, 0,
            LcdProtocolFamily.HighResolutionUsbHid, LcdPixelByteOrder.LittleEndian,
            VendorId: 0x0416, ProductId: 0x5302, CommandReportBytes: 513),
        new("hid-auxiliary", "Display auxiliar Thermalright (stub não implementado no TRCC)", 0, 0,
            LcdProtocolFamily.AuxiliaryUsbHid, LcdPixelByteOrder.LittleEndian,
            VendorId: 0x0418, ProductId: 0x5303, CommandReportBytes: 65),
        Ultrawide2560x720Profile
    ];

    public static bool TryGetSpiProfile(byte modelCode, out LcdDeviceProfile profile) =>
        SpiProfiles.TryGetValue(modelCode, out profile!);

    public static LcdDeviceProfile? FindHidProfile(ushort vendorId, ushort productId) =>
        KnownHidProfiles.FirstOrDefault(profile =>
            profile.VendorId == vendorId && profile.ProductId == productId);

    /// <summary>
    /// Resolve perfis comprovados para o transporte USB HID 0416:5302 (myDeviceMode == 3 em TRCC.exe v2.1.8.2
    /// + códigos de alta resolução sem colisão documentados em revisões anteriores).
    /// Variantes não reconhecidas retornam false para impedir envio especulativo de pacotes.
    /// </summary>
    public static bool TryGetHighResolutionHidProfile(byte panelType, byte subtype, out LcdDeviceProfile profile)
    {
        (int width, int height, int headerBytes, int maxJpegBytes, LcdHidFrameEncoding encoding, LcdPixelByteOrder byteOrder, string name)? panel =
            panelType switch
            {
                // Mapeamentos comprovados em TRCC.exe v2.1.8.2 FormCZTVInit (myDeviceMode == 3 / PingMu == 100, UsbHid 0416:5302)
                36 or 37 => (240, 240, 64, 46_000, LcdHidFrameEncoding.Jpeg, LcdPixelByteOrder.LittleEndian, "240 × 240"),
                49 => (240, 320, 20, 0, LcdHidFrameEncoding.Rgb565BigEndian, LcdPixelByteOrder.BigEndian, "240 × 320 (RGB565)"),
                54 when subtype == 4 => (360, 360, 20, 65_000, LcdHidFrameEncoding.Jpeg, LcdPixelByteOrder.LittleEndian, "360 × 360"),
                58 or 100 or 101 or 102 => (320, 320, 64, 65_000, LcdHidFrameEncoding.Jpeg, LcdPixelByteOrder.LittleEndian, "320 × 320"),
                59 => (640, 172, 20, 0, LcdHidFrameEncoding.Rgb565BigEndian, LcdPixelByteOrder.BigEndian, "640 × 172 (RGB565)"),
                60 => (320, 176, 20, 50_000, LcdHidFrameEncoding.Jpeg, LcdPixelByteOrder.LittleEndian, "320 × 176"),
                64 => (640, 480, 64, 120_000, LcdHidFrameEncoding.Jpeg, LcdPixelByteOrder.LittleEndian, "640 × 480"),
                72 or 129 => (480, 480, 20, 95_000, LcdHidFrameEncoding.Jpeg, LcdPixelByteOrder.LittleEndian, "480 × 480"),

                // Códigos de alta resolução não conflitantes (revisões TRCC 1.5.x / painéis widescreen)
                63 => (1600, 720, 64, 230_000, LcdHidFrameEncoding.Jpeg, LcdPixelByteOrder.LittleEndian, "1600 × 720"),
                1 when subtype == 48 => (1600, 720, 64, 230_000, LcdHidFrameEncoding.Jpeg, LcdPixelByteOrder.LittleEndian, "1600 × 720"),
                65 or 66 => (1920, 462, 64, 230_000, LcdHidFrameEncoding.Jpeg, LcdPixelByteOrder.LittleEndian, "1920 × 462"),
                1 when subtype == 49 => (1920, 462, 64, 230_000, LcdHidFrameEncoding.Jpeg, LcdPixelByteOrder.LittleEndian, "1920 × 462"),
                69 => (1920, 440, 64, 230_000, LcdHidFrameEncoding.Jpeg, LcdPixelByteOrder.LittleEndian, "1920 × 440"),
                68 => (1280, 480, subtype <= 2 ? 20 : 64, 230_000, LcdHidFrameEncoding.Jpeg, LcdPixelByteOrder.LittleEndian, "1280 × 480"),
                9 or 11 or 20 => (854, 480, 64, 114_600, LcdHidFrameEncoding.Jpeg, LcdPixelByteOrder.LittleEndian, "854 × 480"),
                10 or 16 => (960, 540, 64, 150_000, LcdHidFrameEncoding.Jpeg, LcdPixelByteOrder.LittleEndian, "960 × 540"),
                12 => (800, 480, 64, 140_000, LcdHidFrameEncoding.Jpeg, LcdPixelByteOrder.LittleEndian, "800 × 480"),
                13 or 17 or 18 => (960, 320, 64, 115_000, LcdHidFrameEncoding.Jpeg, LcdPixelByteOrder.LittleEndian, "960 × 320"),
                7 or 14 => (640, 480, 64, 100_000, LcdHidFrameEncoding.Jpeg, LcdPixelByteOrder.LittleEndian, "640 × 480"),
                5 => (240, 320, 20, 46_000, LcdHidFrameEncoding.Jpeg, LcdPixelByteOrder.LittleEndian, "240 × 320"),
                32 => (320, 320, 64, 46_000, LcdHidFrameEncoding.Jpeg, LcdPixelByteOrder.LittleEndian, "320 × 320"),
                _ => null
            };

        if (panel is { } p)
        {
            // Telas retangulares cujo controlador físico varre 240×320 iniciam em Paisagem 320×240 por padrão (igual ao TRCC oficial)
            bool isPortraitWiredRect = p.width < p.height;
            int uiWidth = isPortraitWiredRect ? p.height : p.width;
            int uiHeight = isPortraitWiredRect ? p.width : p.height;
            int preRot = isPortraitWiredRect ? 90 : 0;

            profile = new LcdDeviceProfile(
                $"hid-{p.width}x{p.height}-{panelType}-{subtype}",
                $"Thermalright HID {uiWidth} × {uiHeight}",
                uiWidth,
                uiHeight,
                LcdProtocolFamily.HighResolutionUsbHid,
                p.byteOrder,
                VendorId: 0x0416,
                ProductId: 0x5302,
                CommandReportBytes: 513,
                HidPayloadHeaderBytes: p.headerBytes,
                MaxJpegBytes: p.maxJpegBytes,
                HidPanelType: panelType,
                HidPanelSubtype: subtype,
                HidFrameEncoding: p.encoding,
                WireWidth: p.width,
                WireHeight: p.height,
                WirePreRotationDegrees: preRot);
            return true;
        }

        profile = null!;
        return false;
    }

    /// <summary>
    /// Catálogo de referência documentado para dispositivos WinUSB/LibUsb Bulk gerenciados por USBLCDNEW.dll v2.3.0.0
    /// (myDeviceMode == 2: 87AD:70DB, 0416:5302 Bulk, 0416:5406, 0416:5408, 0416:5409).
    /// </summary>
    public static bool TryGetBulkUsbProfile(byte panelType, byte subtype, out LcdDeviceProfile profile)
    {
        (int width, int height, int headerBytes, int maxJpegBytes, string name)? panel = panelType switch
        {
            63 or 64 => (1600, 720, 64, 230_000, "1600 × 720"),
            1 when subtype == 48 => (1600, 720, 64, 230_000, "1600 × 720"),
            65 or 66 => (1920, 462, 64, 230_000, "1920 × 462"),
            1 when subtype == 49 => (1920, 462, 64, 230_000, "1920 × 462"),
            69 => (1920, 440, 64, 230_000, "1920 × 440"),
            68 => (1280, 480, subtype <= 2 ? 20 : 64, 230_000, "1280 × 480"),
            72 => (480, 480, 64, 95_000, "480 × 480"),
            _ => null
        };

        if (panel is { } p)
        {
            profile = new LcdDeviceProfile(
                $"bulk-{p.width}x{p.height}-{panelType}-{subtype}",
                $"Thermalright Bulk {p.name}",
                p.width,
                p.height,
                LcdProtocolFamily.BulkWinUsb,
                LcdPixelByteOrder.LittleEndian,
                BulkReportBytes: 512,
                HidPayloadHeaderBytes: p.headerBytes,
                MaxJpegBytes: p.maxJpegBytes,
                HidPanelType: panelType,
                HidPanelSubtype: subtype,
                HidFrameEncoding: LcdHidFrameEncoding.Jpeg);
            return true;
        }

        profile = null!;
        return false;
    }
}
