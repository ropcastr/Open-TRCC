using System;
using System.Collections.Generic;
using System.Threading;
using HidSharp;

namespace WatercoolerLcd.Core.Transports;

/// <summary>
/// Transporte USB HID de alta resolução (VID 0x0416, PID 0x5302) com fila de envio assíncrona limitada
/// (capacidade máxima de 2 quadros pendentes, idêntica a UCDevice.SendDeviceData2 em TRCC.exe) para
/// impedir travamentos na thread de renderização/UI e garantir descarte seguro de variantes desconhecidas.
/// </summary>
public sealed class HighResHidTransport : ILcdTransport
{
    private const int MaxQueuedPayloads = 2;
    private const int DefaultIoTimeoutMs = 1200;

    private readonly object _sync = new();
    private readonly Queue<byte[]> _sendQueue = new(MaxQueuedPayloads);
    private AutoResetEvent? _queueSignal;
    private Thread? _senderThread;
    private int _workerGeneration;

    private HidStream? _stream;
    private string? _devicePath;
    private int _inputReportBytes;
    private int _outputReportBytes;
    private byte? _observedPm;
    private byte? _observedSub;
    private string? _serialNumber;
    private int _lastPayloadBytes;
    private long _framesSent;
    private long _droppedFrames;
    private string? _lastError;
    private bool _isDisposed;

    public string Name => "USB HID Alta Resolução (0416:5302)";

    public LcdProtocolFamily ProtocolFamily => LcdProtocolFamily.HighResolutionUsbHid;

    public LcdConnectionState ConnectionState { get; private set; } = LcdConnectionState.Disconnected;

    public bool IsActive =>
        ConnectionState is LcdConnectionState.TransportReady or LcdConnectionState.Streaming &&
        _stream != null;

    public LcdDeviceProfile? DetectedProfile { get; private set; }

    public byte? ObservedPanelType => _observedPm;

    public byte? ObservedSubtype => _observedSub;

    public string? SerialNumber => _serialNumber;

    public long FramesSentCount => Interlocked.Read(ref _framesSent);

    public long DroppedFramesCount => Interlocked.Read(ref _droppedFrames);

    public bool TryStart()
    {
        Stop();

        lock (_sync)
        {
            IEnumerable<HidDevice> candidates;
            try
            {
                candidates = DeviceList.Local.GetHidDevices(
                    HighResHidPacketBuilder.VendorId,
                    HighResHidPacketBuilder.ProductId);
            }
            catch (Exception ex)
            {
                _lastError = $"Falha ao enumerar HID 0416:5302: {ex.Message}";
                ConnectionState = LcdConnectionState.Faulted;
                return false;
            }

            bool sawUnsupportedVariant = false;

            foreach (var device in candidates)
            {
                if (HighResHidPacketBuilder.IsCompositeKeyboardInterface(device.DevicePath))
                {
                    continue;
                }

                int maxOut;
                int maxIn;
                try
                {
                    maxOut = device.GetMaxOutputReportLength();
                    maxIn = device.GetMaxInputReportLength();
                }
                catch
                {
                    continue;
                }

                if (maxOut < HighResHidPacketBuilder.HidReportLength)
                {
                    continue;
                }

                HidStream? stream = null;
                try
                {
                    if (!device.TryOpen(out stream))
                    {
                        continue;
                    }

                    ConnectionState = LcdConnectionState.DeviceDetected;
                    _devicePath = device.DevicePath;
                    _inputReportBytes = maxIn;
                    _outputReportBytes = maxOut;

                    stream.ReadTimeout = DefaultIoTimeoutMs;
                    stream.WriteTimeout = DefaultIoTimeoutMs;

                    byte[] initReport = HighResHidPacketBuilder.CreateInitReport();
                    stream.Write(initReport, 0, initReport.Length);

                    byte[] response = new byte[Math.Max(HighResHidPacketBuilder.HidReportLength, maxIn)];
                    int bytesRead = stream.Read(response, 0, response.Length);
                    if (!HighResHidPacketBuilder.TryParseHandshakeResponse(
                            response.AsSpan(0, bytesRead),
                            out byte pm,
                            out byte sub,
                            out string? serial))
                    {
                        _lastError = $"Resposta de handshake inválida ({bytesRead} bytes lidos).";
                        continue;
                    }

                    _observedPm = pm;
                    _observedSub = sub;
                    _serialNumber = serial;
                    ConnectionState = LcdConnectionState.HandshakeVerified;

                    if (!LcdDeviceCatalog.TryGetHighResolutionHidProfile(pm, sub, out var profile))
                    {
                        // Hard Evidence Gate: jamais enviar pacotes de imagem para variantes pm/sub não catalogadas.
                        sawUnsupportedVariant = true;
                        _lastError = $"Variante HID 0416:5302 não catalogada (pm={pm} / 0x{pm:X2}, sub={sub} / 0x{sub:X2}). Envio bloqueado por segurança.";
                        ConnectionState = LcdConnectionState.UnsupportedVariant;
                        continue;
                    }

                    _stream = stream;
                    stream = null;
                    DetectedProfile = profile;
                    _lastError = null;
                    ConnectionState = LcdConnectionState.TransportReady;
                    StartSenderWorkerUnsafe();
                    return true;
                }
                catch (Exception ex)
                {
                    _lastError = ex.Message;
                }
                finally
                {
                    stream?.Dispose();
                }
            }

            if (!sawUnsupportedVariant && ConnectionState != LcdConnectionState.UnsupportedVariant)
            {
                ConnectionState = LcdConnectionState.Disconnected;
            }

            return false;
        }
    }

    public bool EnqueueJpegFrame(ReadOnlySpan<byte> jpegBytes)
    {
        var profile = DetectedProfile;
        if (!IsActive || profile == null)
        {
            throw new InvalidOperationException("O transporte HID 0416:5302 não está ativo.");
        }

        byte[] payload = HighResHidPacketBuilder.BuildJpegFramePayload(profile, jpegBytes);
        return EnqueueRawPayload(payload);
    }

    public bool EnqueueRgb565Frame(ReadOnlySpan<byte> rgb565BigEndian)
    {
        var profile = DetectedProfile;
        if (!IsActive || profile == null)
        {
            throw new InvalidOperationException("O transporte HID 0416:5302 não está ativo.");
        }

        byte[] payload = HighResHidPacketBuilder.BuildRgb565FramePayload(profile, rgb565BigEndian);
        return EnqueueRawPayload(payload);
    }

    private bool EnqueueRawPayload(byte[] payload)
    {
        lock (_sync)
        {
            if (!IsActive || _queueSignal == null)
            {
                Interlocked.Increment(ref _droppedFrames);
                return false;
            }

            // Igual a UCDevice.SendDeviceData2: se já houver >= 2 frames aguardando escrita USB, descarta o novo frame
            // para nunca acumular latência nem travar a UI.
            if (_sendQueue.Count >= MaxQueuedPayloads)
            {
                Interlocked.Increment(ref _droppedFrames);
                return false;
            }

            _sendQueue.Enqueue(payload);
            _lastPayloadBytes = payload.Length;
            _queueSignal.Set();
            return true;
        }
    }

    private void StartSenderWorkerUnsafe()
    {
        _sendQueue.Clear();
        _queueSignal = new AutoResetEvent(false);
        int generation = ++_workerGeneration;
        HidStream stream = _stream ?? throw new InvalidOperationException("O stream HID não foi inicializado.");
        AutoResetEvent signal = _queueSignal;
        _senderThread = new Thread(() => SenderWorkerLoop(generation, stream, signal))
        {
            IsBackground = true,
            Name = "Open-TRCC-Hid5302-Sender"
        };
        _senderThread.Start();
    }

    private void SenderWorkerLoop(int generation, HidStream activeStream, AutoResetEvent queueSignal)
    {
        while (true)
        {
            byte[]? nextPayload = null;

            lock (_sync)
            {
                if (generation != _workerGeneration || !ReferenceEquals(_stream, activeStream))
                {
                    return;
                }

                if (_sendQueue.Count > 0)
                {
                    nextPayload = _sendQueue.Dequeue();
                }
            }

            if (nextPayload == null)
            {
                try { queueSignal.WaitOne(100); } catch (ObjectDisposedException) { return; }
                continue;
            }

            try
            {
                for (int offset = 0; offset < nextPayload.Length; offset += HighResHidPacketBuilder.HidPayloadSliceLength)
                {
                    lock (_sync)
                    {
                        if (generation != _workerGeneration || !ReferenceEquals(_stream, activeStream))
                        {
                            return;
                        }
                    }

                    int count = Math.Min(HighResHidPacketBuilder.HidPayloadSliceLength, nextPayload.Length - offset);
                    byte[] report = new byte[HighResHidPacketBuilder.HidReportLength];
                    report[0] = 0x00;
                    Buffer.BlockCopy(nextPayload, offset, report, 1, count);
                    activeStream.Write(report, 0, report.Length);
                }

                Interlocked.Increment(ref _framesSent);
                lock (_sync)
                {
                    if (generation != _workerGeneration || !ReferenceEquals(_stream, activeStream))
                    {
                        return;
                    }

                    if (ConnectionState == LcdConnectionState.TransportReady)
                    {
                        ConnectionState = LcdConnectionState.Streaming;
                    }
                }
            }
            catch (Exception ex)
            {
                lock (_sync)
                {
                    if (generation == _workerGeneration && ReferenceEquals(_stream, activeStream))
                    {
                        _lastError = $"Erro de escrita USB HID 0416:5302: {ex.Message}";
                        ConnectionState = LcdConnectionState.Faulted;
                        _sendQueue.Clear();
                        _stream = null;
                    }
                }
                try { activeStream.Dispose(); } catch { }
                return;
            }
        }
    }

    public void Stop()
    {
        Thread? workerToJoin;
        AutoResetEvent? signalToDispose;
        HidStream? streamToDispose;
        lock (_sync)
        {
            _workerGeneration++;
            signalToDispose = _queueSignal;
            streamToDispose = _stream;
            workerToJoin = _senderThread;
            _senderThread = null;
            _queueSignal = null;
            _stream = null;
            _sendQueue.Clear();

            DetectedProfile = null;
            ConnectionState = LcdConnectionState.Disconnected;
            _observedPm = null;
            _observedSub = null;
            _serialNumber = null;
            _devicePath = null;
            _inputReportBytes = 0;
            _outputReportBytes = 0;
            _lastPayloadBytes = 0;
            _lastError = null;
        }

        try { signalToDispose?.Set(); } catch (ObjectDisposedException) { }
        try { streamToDispose?.Dispose(); } catch { }
        if (workerToJoin != null && workerToJoin.IsAlive && Thread.CurrentThread != workerToJoin)
        {
            try { workerToJoin.Join(DefaultIoTimeoutMs + 300); } catch { }
        }

        signalToDispose?.Dispose();
    }

    public LcdTransportDiagnostics GetDiagnostics(bool isTransmissionPaused)
    {
        lock (_sync)
        {
            string profileLabel = DetectedProfile?.DisplayName ?? "0416:5302 (sem perfil ativo)";
            string status = ConnectionState switch
            {
                LcdConnectionState.Streaming =>
                    isTransmissionPaused
                        ? $"USB HID pausado • {profileLabel}"
                        : $"USB HID ativo • {profileLabel}",
                LcdConnectionState.TransportReady =>
                    $"USB HID pronto • {profileLabel}",
                LcdConnectionState.UnsupportedVariant =>
                    $"Variante HID 0416:5302 não suportada (pm={_observedPm}, sub={_observedSub})",
                LcdConnectionState.Faulted =>
                    $"Falha USB HID 0416:5302: {_lastError}",
                _ => "USB HID 0416:5302 desconectado"
            };

            return new LcdTransportDiagnostics(
                ConnectionState: ConnectionState,
                TransportName: Name,
                DriverModeName: nameof(LcdDriverMode.HighResolutionHid),
                ProtocolFamily: ProtocolFamily,
                VendorId: HighResHidPacketBuilder.VendorId,
                ProductId: HighResHidPacketBuilder.ProductId,
                ObservedPanelType: _observedPm,
                ObservedSubtype: _observedSub,
                SerialNumber: _serialNumber,
                DevicePath: _devicePath,
                InputReportBytes: _inputReportBytes,
                OutputReportBytes: _outputReportBytes,
                SecondaryMonitorBounds: null,
                ProfileName: profileLabel,
                ActiveWidth: DetectedProfile?.Width ?? 0,
                ActiveHeight: DetectedProfile?.Height ?? 0,
                LastPayloadBytes: _lastPayloadBytes,
                FramesSent: Interlocked.Read(ref _framesSent),
                DroppedFrames: Interlocked.Read(ref _droppedFrames),
                IsTransmissionPaused: isTransmissionPaused,
                LastError: _lastError,
                StatusSummary: status,
                CapturedAtUtc: DateTimeOffset.UtcNow);
        }
    }

    public void Dispose()
    {
        if (!_isDisposed)
        {
            ConnectionState = LcdConnectionState.Disconnected;
            Stop();
            _isDisposed = true;
        }
    }
}
