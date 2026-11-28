using System;
using System.Collections.Generic;
using System.Text;

namespace WatercoolerLcd.Core.Transports;

/// <summary>
/// Utilitário puro (sem I/O de hardware) para regras de detecção de interface HID 0418:5304,
/// seleção determinística de monitor secundário Windows 2560x720 / 720x2560 (TRCC.LCD.FormLCD)
/// e enquadramento de memória compartilhada TRCCLCDAPP (3 x 1 MiB).
/// </summary>
public static class UltrawidePacketBuilder
{
    public const ushort VendorId = 0x0418;
    public const ushort ProductId = 0x5304;

    /// <summary>
    /// Report length observado em UCDevice.Timer_event (SendReceivedCount = 64 payload + 1 byte Report ID 0x00).
    /// Nenhum byte de saída deve ser transmitido ao endpoint HID 0418:5304 (SendDeviceData4 = nop em TRCC.exe).
    /// </summary>
    public const int PresenceHidReportLength = 65;
    public const int PresenceHidPayloadLength = 64;

    public const int LandscapeWidth = 2560;
    public const int LandscapeHeight = 720;
    public const int PortraitWidth = 720;
    public const int PortraitHeight = 2560;

    /// <summary>
    /// Layout de memória compartilhada IPC observada em TRCC.LCD.FormLCD.InitMemorySize ("TRCCLCDAPP" + pm + count):
    /// 3 slots de 1.048.576 bytes (total 3.145.728 bytes).
    /// </summary>
    public const int TrccLcdAppSlotBytes = 1024 * 1024;
    public const int TrccLcdAppTotalBytes = 3 * TrccLcdAppSlotBytes;
    public const int TrccLcdAppSlot0Offset = 0;
    public const int TrccLcdAppSlot1Offset = TrccLcdAppSlotBytes;
    public const int TrccLcdAppSlot2Offset = 2 * TrccLcdAppSlotBytes;

    public const int DefaultPanelType = 257;
    public const int DefaultSubType = 1;

    /// <summary>
    /// Reproduz o filtro exato de UsbHid.dll / UCDevice: descarta interfaces compostas de teclado ("mi_01" + "kbd").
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
    /// Verifica se as dimensões físicas correspondem ao painel ultrawide 2560x720 ou 720x2560
    /// conforme TRCC.LCD.FormLCD.FormCZTVInit (IL_0048..0140).
    /// </summary>
    public static bool IsUltrawideDisplayBounds(LcdMonitorRect bounds) =>
        (bounds.Width == LandscapeWidth && bounds.Height == LandscapeHeight) ||
        (bounds.Width == PortraitWidth && bounds.Height == PortraitHeight);

    /// <summary>
    /// Seleciona a N-ésima tela Windows (deviceIndex base 0) cujas dimensões correspondam a 2560x720 ou 720x2560,
    /// retornando o perfil de display correspondente (paisagem ou retrato).
    /// </summary>
    public static bool TrySelectUltrawideMonitor(
        IReadOnlyList<LcdMonitorRect> monitors,
        int deviceIndex,
        out LcdMonitorRect selectedMonitor,
        out LcdDeviceProfile profile)
    {
        ArgumentNullException.ThrowIfNull(monitors);

        if (deviceIndex >= 0)
        {
            int matchCount = 0;
            for (int i = 0; i < monitors.Count; i++)
            {
                var candidate = monitors[i];
                if (!IsUltrawideDisplayBounds(candidate))
                {
                    continue;
                }

                if (matchCount == deviceIndex)
                {
                    selectedMonitor = candidate;
                    profile = candidate.Width == PortraitWidth && candidate.Height == PortraitHeight
                        ? LcdDeviceCatalog.Ultrawide720x2560Profile
                        : LcdDeviceCatalog.Ultrawide2560x720Profile;
                    return true;
                }

                matchCount++;
            }
        }

        selectedMonitor = default;
        profile = null!;
        return false;
    }

    /// <summary>
    /// Constrói o nome canônico da MemoryMappedFile usada pelo TRCC original ("TRCCLCDAPP" + pm + count).
    /// </summary>
    public static string GetTrccLcdAppSharedMemoryName(int pm = DefaultPanelType, int deviceIndex = 0)
    {
        if (deviceIndex < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(deviceIndex));
        }

        return $"TRCCLCDAPP{pm}{deviceIndex}";
    }

    /// <summary>
    /// Codifica o cabeçalho de configuração do Slot 0 do protocolo IPC TRCCLCDAPP (FormLCD.SendConfigurationToMemory):
    /// [0] = modeFlag, [1..4] = screenX (LE), [5..8] = screenY (LE), [9..12] = screenWidth (LE),
    /// [13..16] = screenHeight (LE), [17] = rotationDegrees / 90, [18..21] = pathByteCount (LE), [22..] = UTF-8 path.
    /// </summary>
    public static byte[] BuildTrccLcdAppSlot0Payload(
        byte modeFlag,
        LcdMonitorRect targetScreen,
        int rotationDegrees,
        string? mediaPath = null)
    {
        byte[] pathBytes = string.IsNullOrEmpty(mediaPath)
            ? Array.Empty<byte>()
            : Encoding.UTF8.GetBytes(mediaPath);

        if (22 + pathBytes.Length > TrccLcdAppSlotBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(mediaPath), "O caminho de mídia excede a capacidade do slot IPC de 1 MiB.");
        }

        byte[] buffer = new byte[22 + pathBytes.Length];
        buffer[0] = modeFlag;
        BitConverter.TryWriteBytes(buffer.AsSpan(1, 4), targetScreen.X);
        BitConverter.TryWriteBytes(buffer.AsSpan(5, 4), targetScreen.Y);
        BitConverter.TryWriteBytes(buffer.AsSpan(9, 4), targetScreen.Width);
        BitConverter.TryWriteBytes(buffer.AsSpan(13, 4), targetScreen.Height);
        buffer[17] = (byte)(((rotationDegrees % 360) + 360) % 360 / 90);
        BitConverter.TryWriteBytes(buffer.AsSpan(18, 4), pathBytes.Length);
        if (pathBytes.Length > 0)
        {
            Buffer.BlockCopy(pathBytes, 0, buffer, 22, pathBytes.Length);
        }

        return buffer;
    }

    /// <summary>
    /// Valida o buffer BGRA32 de saída para apresentação em janela fullscreen sem bordas no monitor secundário ultrawide.
    /// </summary>
    public static void ValidateBgraFrame(ReadOnlySpan<byte> bgraPixels, int width, int height)
    {
        bool validDimensions =
            (width == LandscapeWidth && height == LandscapeHeight) ||
            (width == PortraitWidth && height == PortraitHeight);

        if (!validDimensions)
        {
            throw new ArgumentOutOfRangeException(
                nameof(width),
                $"Dimensões inválidas ({width}x{height}) para o display ultrawide 0418:5304; esperado 2560x720 ou 720x2560.");
        }

        int expectedBytes = checked(width * height * 4);
        if (bgraPixels.Length < expectedBytes)
        {
            throw new ArgumentException(
                $"Buffer BGRA32 insuficiente ({bgraPixels.Length} bytes; esperado pelo menos {expectedBytes} bytes).",
                nameof(bgraPixels));
        }
    }
}
