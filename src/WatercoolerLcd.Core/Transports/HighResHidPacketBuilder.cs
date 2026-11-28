using System;

namespace WatercoolerLcd.Core.Transports;

/// <summary>
/// Construtor e analisador puro (zero I/O de hardware) para os pacotes USB HID de 512/513 bytes
/// do controlador Thermalright 0416:5302, baseado na auditoria estática de TRCC.exe v2.1.8.2
/// (UCDevice.DeviceDataReceived2, UCDevice.SendHidData2, Form1.DelegateFormCZTVHid e FormCZTV.ImageToJpg / ImageTo565).
/// </summary>
public static class HighResHidPacketBuilder
{
    public const ushort VendorId = 0x0416;
    public const ushort ProductId = 0x5302;

    /// <summary>Comprimento total do relatório HidSharp (1 byte Report ID 0x00 + 512 bytes de payload).</summary>
    public const int HidReportLength = 513;

    /// <summary>Comprimento útil de cada fatia de payload HID (SendReceivedCount = 512 em UCDevice).</summary>
    public const int HidPayloadSliceLength = 512;

    /// <summary>
    /// Teto rígido de JPEG imposto por TRCC.exe v2.1.8.2 (FormCZTV.ImageToJpg IL_4393: if (jpgBytes.Length &gt;= 450000) return;).
    /// </summary>
    public const int FirmwareMaxJpegExclusive = 450_000;

    public const int Padded640x172RowBytes = 176 * 2; // 352 bytes por coluna/linha conforme ImageTo565 (is640x172)
    public const int Padded640x172TotalBytes = 640 * Padded640x172RowBytes; // 225.280 bytes

    /// <summary>
    /// Verifica se o caminho HID pertence à interface composta secundária de teclado ("mi_01" + "kbd")
    /// que deve ser ignorada conforme UsbHid.dll.
    /// </summary>
    public static bool IsCompositeKeyboardInterface(string? devicePath)
    {
        if (string.IsNullOrWhiteSpace(devicePath))
        {
            return false;
        }

        return devicePath.Contains("mi_01", StringComparison.OrdinalIgnoreCase) &&
               devicePath.Contains("kbd", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Constrói o relatório HID de 513 bytes de handshake inicial (array estático token 0x04000896 em TRCC.exe):
    /// Report[0] = 0x00 (Report ID), Report[1..4] = DA DB DC DD, Report[13] = 0x01.
    /// </summary>
    public static byte[] CreateInitReport()
    {
        byte[] report = new byte[HidReportLength];
        report[0] = 0x00;
        report[1] = 0xDA;
        report[2] = 0xDB;
        report[3] = 0xDC;
        report[4] = 0xDD;
        report[13] = 0x01;
        return report;
    }

    /// <summary>
    /// Analisa o relatório HID de resposta de 513 bytes do 0416:5302 conforme UCDevice.DeviceDataReceived2 (0x0600009c):
    /// - Report[1..4] == DA DB DC DD e Report[13] == 0x01
    /// - sub = Report[5], pm = Report[6]
    /// - Se Report[17] == 16 (0x10), extrai o número de série hexadecimal de 16 bytes em Report[21..37].
    /// - Inclui fallback seguro caso Report[6] == 0 e Report[17] != 0 e Report[17] != 16 (revisões antigas sem serial).
    /// </summary>
    public static bool TryParseHandshakeResponse(
        ReadOnlySpan<byte> report,
        out byte panelType,
        out byte subtype,
        out string? serialNumber)
    {
        panelType = 0;
        subtype = 0;
        serialNumber = null;

        if (report.Length < 22)
        {
            return false;
        }

        if (report[1] != 0xDA || report[2] != 0xDB || report[3] != 0xDC || report[4] != 0xDD)
        {
            return false;
        }

        if (report[13] != 0x01)
        {
            return false;
        }

        if (report[6] != 0)
        {
            subtype = report[5];
            panelType = report[6];
        }
        else if (report[17] != 0 && report[17] != 16)
        {
            panelType = report[17];
            subtype = report[21];
        }
        else
        {
            subtype = report[5];
            panelType = report[6];
        }

        if (report[17] == 16 && report.Length >= 37)
        {
            serialNumber = Convert.ToHexString(report.Slice(21, 16));
        }

        return true;
    }

    /// <summary>
    /// Monta o payload completo de frame JPEG (cabeçalho de 20 ou 64 bytes + bytes JPEG),
    /// exatamente como recebido por Form1.DelegateFormCZTVHid no canal ímpar (canais pares de sincronismo são descartados).
    /// </summary>
    public static byte[] BuildJpegFramePayload(LcdDeviceProfile profile, ReadOnlySpan<byte> jpegBytes)
    {
        ArgumentNullException.ThrowIfNull(profile);

        if (jpegBytes.IsEmpty)
        {
            throw new ArgumentException("O buffer JPEG não pode estar vazio.", nameof(jpegBytes));
        }

        if (jpegBytes.Length >= FirmwareMaxJpegExclusive)
        {
            throw new ArgumentOutOfRangeException(
                nameof(jpegBytes),
                $"O frame JPEG ({jpegBytes.Length} bytes) atinge ou excede o limite de firmware de {FirmwareMaxJpegExclusive} bytes.");
        }

        if (profile.MaxJpegBytes > 0 && jpegBytes.Length > profile.MaxJpegBytes)
        {
            throw new ArgumentOutOfRangeException(
                nameof(jpegBytes),
                $"O frame JPEG ({jpegBytes.Length} bytes) excede o orçamento seguro do perfil ({profile.MaxJpegBytes} bytes).");
        }

        int headerLength = profile.HidPayloadHeaderBytes;
        if (headerLength is not (20 or 64))
        {
            throw new InvalidOperationException(
                $"Comprimento de cabeçalho HID inválido ({headerLength}) para o perfil '{profile.Id}'. Esperado 20 ou 64 bytes.");
        }

        int wireWidth = profile.EffectiveWireWidth;
        int wireHeight = profile.EffectiveWireHeight;

        byte[] payload = new byte[headerLength + jpegBytes.Length];
        if (headerLength == 20)
        {
            payload[0] = 0xDA;
            payload[1] = 0xDB;
            payload[2] = 0xDC;
            payload[3] = 0xDD;
            payload[4] = 0x02; // Modo JPEG
            BitConverter.TryWriteBytes(payload.AsSpan(8, 4), wireWidth);
            BitConverter.TryWriteBytes(payload.AsSpan(12, 4), wireHeight);
            BitConverter.TryWriteBytes(payload.AsSpan(16, 4), jpegBytes.Length);
        }
        else
        {
            payload[0] = 0x12;
            payload[1] = 0x34;
            payload[2] = 0x56;
            payload[3] = 0x78;
            payload[4] = 0x02; // Modo JPEG
            BitConverter.TryWriteBytes(payload.AsSpan(8, 4), wireWidth);
            BitConverter.TryWriteBytes(payload.AsSpan(12, 4), wireHeight);
            payload[56] = 0x02;
            BitConverter.TryWriteBytes(payload.AsSpan(60, 4), jpegBytes.Length);
        }

        jpegBytes.CopyTo(payload.AsSpan(headerLength));
        return payload;
    }

    /// <summary>
    /// Realiza o padding de linha exigido pelo painel 640x172 (pm == 59 em FormCZTV.ImageTo565:
    /// cada linha de 172 pixels / 344 bytes recebe 4 bytes de offset inicial e 4 bytes finais -> 352 bytes, total 225.280 bytes).
    /// </summary>
    public static byte[] Pad640x172Rgb565Rows(ReadOnlySpan<byte> raw640x172Rgb565)
    {
        const int srcRowBytes = 172 * 2; // 344
        const int rowCount = 640;
        const int expectedSrcBytes = rowCount * srcRowBytes; // 220.160

        if (raw640x172Rgb565.Length != expectedSrcBytes)
        {
            throw new ArgumentException(
                $"Buffer 640x172 inválido ({raw640x172Rgb565.Length} bytes; esperado {expectedSrcBytes} bytes).",
                nameof(raw640x172Rgb565));
        }

        byte[] padded = new byte[Padded640x172TotalBytes];
        for (int row = 0; row < rowCount; row++)
        {
            raw640x172Rgb565
                .Slice(row * srcRowBytes, srcRowBytes)
                .CopyTo(padded.AsSpan(row * Padded640x172RowBytes + 4, srcRowBytes));
        }

        return padded;
    }

    /// <summary>
    /// Monta o payload completo de frame RGB565 sobre HID (pm == 49 240x320 ou pm == 59 640x172 em FormCZTV.ImageTo565):
    /// cabeçalho de 20 bytes (DA DB DC DD, byte[4] = 0x01, Width LE, Height LE, PayloadLen LE) + dados RGB565.
    /// </summary>
    public static byte[] BuildRgb565FramePayload(LcdDeviceProfile profile, ReadOnlySpan<byte> rgb565BigEndian)
    {
        ArgumentNullException.ThrowIfNull(profile);

        ReadOnlySpan<byte> effectivePixels = rgb565BigEndian;
        byte[]? paddedBuffer = null;

        int wireWidth = profile.EffectiveWireWidth;
        int wireHeight = profile.EffectiveWireHeight;

        if (wireWidth == 640 && wireHeight == 172 && rgb565BigEndian.Length == 640 * 172 * 2)
        {
            paddedBuffer = Pad640x172Rgb565Rows(rgb565BigEndian);
            effectivePixels = paddedBuffer;
        }
        else if (effectivePixels.IsEmpty)
        {
            throw new ArgumentException("O buffer RGB565 não pode estar vazio.", nameof(rgb565BigEndian));
        }

        const int headerLength = 20;
        byte[] payload = new byte[headerLength + effectivePixels.Length];
        payload[0] = 0xDA;
        payload[1] = 0xDB;
        payload[2] = 0xDC;
        payload[3] = 0xDD;
        payload[4] = 0x01; // Modo RGB565
        BitConverter.TryWriteBytes(payload.AsSpan(8, 4), wireWidth);
        BitConverter.TryWriteBytes(payload.AsSpan(12, 4), wireHeight);
        BitConverter.TryWriteBytes(payload.AsSpan(16, 4), effectivePixels.Length);
        effectivePixels.CopyTo(payload.AsSpan(headerLength));
        return payload;
    }

    /// <summary>
    /// Fatia um payload contínuo (cabeçalho + frame) em relatórios HID de 513 bytes
    /// (Report[0] = 0x00, Report[1..512] = fatia de até 512 bytes, cauda preenchida com zeros),
    /// reproduzindo fielmente UCDevice.SendHidData2.
    /// </summary>
    public static byte[][] SliceIntoHidReports(ReadOnlySpan<byte> payload)
    {
        if (payload.IsEmpty)
        {
            return Array.Empty<byte[]>();
        }

        int reportCount = (payload.Length + HidPayloadSliceLength - 1) / HidPayloadSliceLength;
        byte[][] reports = new byte[reportCount][];

        for (int i = 0; i < reportCount; i++)
        {
            int offset = i * HidPayloadSliceLength;
            int count = Math.Min(HidPayloadSliceLength, payload.Length - offset);
            byte[] report = new byte[HidReportLength];
            report[0] = 0x00; // HID Report ID
            payload.Slice(offset, count).CopyTo(report.AsSpan(1, count));
            reports[i] = report;
        }

        return reports;
    }
}
