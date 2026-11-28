using System;

namespace WatercoolerLcd.Core.Transports;

/// <summary>
/// Contrato modular para transportes físicos ou pontes de vídeo de displays LCD Thermalright.
/// </summary>
public interface ILcdTransport : IDisposable
{
    string Name { get; }

    LcdProtocolFamily ProtocolFamily { get; }

    LcdConnectionState ConnectionState { get; }

    bool IsActive { get; }

    LcdDeviceProfile? DetectedProfile { get; }

    long FramesSentCount { get; }

    long DroppedFramesCount { get; }

    bool TryStart();

    void Stop();

    LcdTransportDiagnostics GetDiagnostics(bool isTransmissionPaused);
}
