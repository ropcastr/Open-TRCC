using System;

namespace WatercoolerLcd.Core;

/// <summary>
/// Retângulo físico de um monitor enumerado no Windows (em pixels físicos).
/// </summary>
public readonly record struct LcdMonitorRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;

    public override string ToString() => $"{Width}x{Height} @ ({X}, {Y})";
}

/// <summary>
/// Snapshot imutável e seguro para exportação (sem imagens/mídia pessoal) do diagnóstico de transporte LCD.
/// </summary>
public sealed record LcdTransportDiagnostics(
    LcdConnectionState ConnectionState,
    string TransportName,
    string DriverModeName,
    LcdProtocolFamily ProtocolFamily,
    ushort? VendorId,
    ushort? ProductId,
    byte? ObservedPanelType,
    byte? ObservedSubtype,
    string? SerialNumber,
    string? DevicePath,
    int InputReportBytes,
    int OutputReportBytes,
    LcdMonitorRect? SecondaryMonitorBounds,
    string ProfileName,
    int ActiveWidth,
    int ActiveHeight,
    int LastPayloadBytes,
    long FramesSent,
    long DroppedFrames,
    bool IsTransmissionPaused,
    string? LastError,
    string StatusSummary,
    DateTimeOffset CapturedAtUtc
)
{
    public string FormattedVidPid =>
        VendorId.HasValue && ProductId.HasValue
            ? $"{VendorId.Value:X4}:{ProductId.Value:X4}"
            : "SPI / SCSI Bridge";

    public string FormattedPmSub =>
        ObservedPanelType.HasValue
            ? ObservedSubtype.HasValue
                ? $"pm={ObservedPanelType.Value} (0x{ObservedPanelType.Value:X2}), sub={ObservedSubtype.Value} (0x{ObservedSubtype.Value:X2})"
                : $"pm={ObservedPanelType.Value} (0x{ObservedPanelType.Value:X2})"
            : "N/A";
}
