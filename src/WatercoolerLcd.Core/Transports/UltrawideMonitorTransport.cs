using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using HidSharp;

namespace WatercoolerLcd.Core.Transports;

/// <summary>
/// Transporte para o display ultrawide Thermalright 0418:5304.
/// Conforme comprovado na auditoria estática de TRCC.exe v2.1.8.2 (UCDevice.DeviceOnConnected4 / SendDeviceData4 = nop
/// e TRCC.LCD.FormLCD.FormCZTVInit), o endpoint HID 0418:5304 opera exclusivamente como presença USB,
/// jamais recebendo pacotes HID de pixels, enquanto o conteúdo visual é projetado em um monitor secundário
/// Windows de 2560x720 ou 720x2560 pixels conectado ao barramento de vídeo do sistema.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public sealed class UltrawideMonitorTransport : ILcdTransport
{
    private readonly object _sync = new();
    private string? _devicePath;
    private int _inputReportBytes;
    private int _outputReportBytes;
    private LcdMonitorRect? _monitorBounds;
    private LcdMonitorRect? _targetMonitorBounds;
    private int _lastPayloadBytes;
    private long _framesSent;
    private long _droppedFrames;
    private string? _lastError;
    private bool _isDisposed;

    public string Name => "Ultrawide 0418:5304 (Presença HID + Monitor 2560×720)";

    public LcdProtocolFamily ProtocolFamily => LcdProtocolFamily.UltrawideUsbHid;

    public LcdConnectionState ConnectionState { get; private set; } = LcdConnectionState.Disconnected;

    public bool IsActive =>
        ConnectionState is LcdConnectionState.TransportReady or LcdConnectionState.Streaming;

    public LcdDeviceProfile? DetectedProfile { get; private set; }

    public LcdMonitorRect? SecondaryMonitorBounds => _monitorBounds;

    public LcdMonitorRect? TargetMonitorBounds
    {
        get => _targetMonitorBounds;
        set => _targetMonitorBounds = value;
    }

    public long FramesSentCount => Interlocked.Read(ref _framesSent);

    public long DroppedFramesCount => Interlocked.Read(ref _droppedFrames);

    /// <summary>
    /// Delegate opcional registrado pela camada de apresentação (WPF) para projetar frames BGRA32
    /// na janela borderless fullscreen posicionada sobre o monitor secundário 2560x720 / 720x2560.
    /// </summary>
    public Func<byte[], int, int, LcdMonitorRect, bool>? FramePresenter { get; set; }

    public bool TryStart()
    {
        lock (_sync)
        {
            ResetUnsafe();

            HidDevice[] matchingHids;
            try
            {
                matchingHids = DeviceList.Local
                    .GetHidDevices(UltrawidePacketBuilder.VendorId, UltrawidePacketBuilder.ProductId)
                    .Where(d => !UltrawidePacketBuilder.IsCompositeKeyboardInterface(d.DevicePath))
                    .ToArray();
            }
            catch (Exception ex)
            {
                _lastError = $"Falha ao enumerar HID 0418:5304: {ex.Message}";
                ConnectionState = LcdConnectionState.Faulted;
                return false;
            }

            if (matchingHids.Length == 0)
            {
                ConnectionState = LcdConnectionState.Disconnected;
                return false;
            }

            if (matchingHids.Length > 1)
            {
                DetectedProfile = LcdDeviceCatalog.UltrawidePresenceOnlyProfile;
                _lastError = $"Foram detectados {matchingHids.Length} dongles 0418:5304. A seleção explícita do dongle ainda não está disponível; saída bloqueada para evitar associação incorreta.";
                ConnectionState = LcdConnectionState.UnsupportedVariant;
                return false;
            }

            HidDevice matchedHid = matchingHids[0];

            _devicePath = matchedHid.DevicePath;
            try
            {
                _inputReportBytes = matchedHid.GetMaxInputReportLength();
                _outputReportBytes = matchedHid.GetMaxOutputReportLength();
            }
            catch
            {
                _inputReportBytes = UltrawidePacketBuilder.PresenceHidReportLength;
                _outputReportBytes = UltrawidePacketBuilder.PresenceHidReportLength;
            }

            ConnectionState = LcdConnectionState.DeviceDetected;

            // Enumera monitores ativos do Windows sem jamais escrever bytes na interface HID 0418:5304.
            var monitors = EnumerateWindowsMonitors();
            var compatibleMonitors = monitors.Where(UltrawidePacketBuilder.IsUltrawideDisplayBounds).ToArray();
            LcdMonitorRect selectedMonitor;
            if (_targetMonitorBounds is { } requestedBounds)
            {
                int selectedIndex = Array.FindIndex(compatibleMonitors, monitor => monitor == requestedBounds);
                if (selectedIndex < 0)
                {
                    DetectedProfile = LcdDeviceCatalog.UltrawidePresenceOnlyProfile;
                    _monitorBounds = null;
                    _lastError = $"O monitor ultrawide selecionado não está conectado ou mudou de posição ({requestedBounds}). Atualize a lista de monitores.";
                    ConnectionState = LcdConnectionState.UnsupportedVariant;
                    return false;
                }

                selectedMonitor = compatibleMonitors[selectedIndex];
            }
            else if (compatibleMonitors.Length == 1)
            {
                selectedMonitor = compatibleMonitors[0];
            }
            else
            {
                DetectedProfile = LcdDeviceCatalog.UltrawidePresenceOnlyProfile;
                _monitorBounds = null;
                _lastError = compatibleMonitors.Length == 0
                    ? "Dongle USB HID 0418:5304 detectado, mas nenhum monitor Windows 2560×720 ou 720×2560 está ativo na saída de vídeo."
                    : $"Dongle USB HID 0418:5304 detectado, mas há {compatibleMonitors.Length} monitores compatíveis. Escolha o monitor do LCD na aba Display e sistema; envio bloqueado até a associação.";
                ConnectionState = LcdConnectionState.UnsupportedVariant;
                return false;
            }

            var profile = selectedMonitor.Width == UltrawidePacketBuilder.PortraitWidth
                ? LcdDeviceCatalog.Ultrawide720x2560Profile
                : LcdDeviceCatalog.Ultrawide2560x720Profile;
            _monitorBounds = selectedMonitor;
            DetectedProfile = profile;
            _lastError = null;
            ConnectionState = LcdConnectionState.TransportReady;
            return true;
        }
    }

    public bool PresentBgraFrame(byte[] bgraPixels, int width, int height)
    {
        UltrawidePacketBuilder.ValidateBgraFrame(bgraPixels, width, height);

        Func<byte[], int, int, LcdMonitorRect, bool>? presenter;
        LcdMonitorRect bounds;

        lock (_sync)
        {
            if (!IsActive || _monitorBounds is not { } rect)
            {
                Interlocked.Increment(ref _droppedFrames);
                return false;
            }

            // Revalida periodicamente a presença física do dispositivo 0418:5304 a cada ~120 frames
            if (Interlocked.Read(ref _framesSent) % 120 == 119 && !IsPresenceDongleStillConnected())
            {
                _lastError = "Dispositivo USB HID 0418:5304 desconectado.";
                ConnectionState = LcdConnectionState.Faulted;
                return false;
            }

            presenter = FramePresenter;
            bounds = rect;
        }

        if (presenter == null)
        {
            Interlocked.Increment(ref _droppedFrames);
            return false;
        }

        try
        {
            if (!presenter(bgraPixels, width, height, bounds))
            {
                Interlocked.Increment(ref _droppedFrames);
                return false;
            }

            _lastPayloadBytes = width * height * 4;
            Interlocked.Increment(ref _framesSent);
            lock (_sync)
            {
                if (ConnectionState == LcdConnectionState.TransportReady)
                {
                    ConnectionState = LcdConnectionState.Streaming;
                }
            }
            return true;
        }
        catch (Exception ex)
        {
            lock (_sync)
            {
                _lastError = $"Erro ao projetar frame no monitor ultrawide: {ex.Message}";
                ConnectionState = LcdConnectionState.Faulted;
            }
            return false;
        }
    }

    private static bool IsPresenceDongleStillConnected()
    {
        try
        {
            return DeviceList.Local
                .GetHidDevices(UltrawidePacketBuilder.VendorId, UltrawidePacketBuilder.ProductId)
                .Any(d => !UltrawidePacketBuilder.IsCompositeKeyboardInterface(d.DevicePath));
        }
        catch
        {
            return false;
        }
    }

    public void Stop()
    {
        lock (_sync)
        {
            ResetUnsafe();
        }
    }

    private void ResetUnsafe()
    {
        ConnectionState = LcdConnectionState.Disconnected;
        DetectedProfile = null;
        _devicePath = null;
        _inputReportBytes = 0;
        _outputReportBytes = 0;
        _monitorBounds = null;
        _lastPayloadBytes = 0;
        _lastError = null;
    }

    public LcdTransportDiagnostics GetDiagnostics(bool isTransmissionPaused)
    {
        lock (_sync)
        {
            string status = ConnectionState switch
            {
                LcdConnectionState.Streaming =>
                    isTransmissionPaused
                        ? $"Ultrawide 0418:5304 pausado • {_monitorBounds}"
                        : $"Ultrawide 0418:5304 ativo • {_monitorBounds}",
                LcdConnectionState.TransportReady =>
                    $"Ultrawide 0418:5304 pronto • {_monitorBounds}",
                LcdConnectionState.UnsupportedVariant =>
                    "0418:5304 detectado • aguardando monitor Windows 2560×720 / 720×2560",
                LcdConnectionState.Faulted =>
                    $"Falha no transporte 0418:5304: {_lastError}",
                _ => "Ultrawide 0418:5304 desconectado"
            };

            return new LcdTransportDiagnostics(
                ConnectionState: ConnectionState,
                TransportName: Name,
                DriverModeName: nameof(LcdDriverMode.UltrawideMonitor),
                ProtocolFamily: ProtocolFamily,
                VendorId: UltrawidePacketBuilder.VendorId,
                ProductId: UltrawidePacketBuilder.ProductId,
                ObservedPanelType: null,
                ObservedSubtype: UltrawidePacketBuilder.DefaultSubType,
                SerialNumber: null,
                DevicePath: _devicePath,
                InputReportBytes: _inputReportBytes,
                OutputReportBytes: _outputReportBytes,
                SecondaryMonitorBounds: _monitorBounds,
                ProfileName: DetectedProfile?.DisplayName ?? "Ultrawide 0418:5304",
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
            Stop();
            _isDisposed = true;
        }
    }

    public static IReadOnlyList<LcdMonitorRect> EnumerateWindowsMonitors()
    {
        var list = new List<LcdMonitorRect>();
        try
        {
            EnumDisplayMonitors(
                IntPtr.Zero,
                IntPtr.Zero,
                (IntPtr hMonitor, IntPtr _, ref NativeRect _, IntPtr _) =>
                {
                    var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
                    if (GetMonitorInfoW(hMonitor, ref info))
                    {
                        int width = info.Monitor.Right - info.Monitor.Left;
                        int height = info.Monitor.Bottom - info.Monitor.Top;
                        if (width > 0 && height > 0)
                        {
                            list.Add(new LcdMonitorRect(info.Monitor.Left, info.Monitor.Top, width, height));
                        }
                    }
                    return true;
                },
                IntPtr.Zero);
        }
        catch
        {
            // Ignora falhas em ambientes headless/sandbox sem sessão gráfica ativa.
        }

        return list;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref NativeRect lprcMonitor, IntPtr dwData);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect WorkArea;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(
        IntPtr hdc,
        IntPtr lprcClip,
        MonitorEnumProc lpfnEnum,
        IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MonitorInfo lpmi);
}
