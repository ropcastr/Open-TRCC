using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using WatercoolerLcd.Core.Transports;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("WatercoolerLcd.Core.Tests")]

namespace WatercoolerLcd.Core;

public enum LcdDriverMode
{
    SharedMemoryUsbLcd = 0,
    DirectScsiPassThrough = 1,
    HighResolutionHid = 2,
    UltrawideMonitor = 3
}

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class LcdDriver : IDisposable
{
    public const int ScreenWidth = 240;
    public const int ScreenHeight = 320;
    public const int FrameSizeBytes = ScreenWidth * ScreenHeight * 2; // 153,600 bytes (0x25800)
    public const long FrameSlotOffset = 153600L;                      // Slot 1 (0x25800)
    public const long HandshakeMagicOffset = 153598L;                 // 0x257FE (220 = 0xDC)
    public const long HandshakeModelOffset = 153599L;                 // 0x257FF (0x32=50 / 0x33=51 for Frozen Warframe)
    public const long MemorySizeBytes = 38400000L;                    // 38.4 MB

    private MemoryMappedFile? _mmf;
    private MemoryMappedFile? _mmfRGB;
    private MemoryMappedViewAccessor? _viewAccessor;
    private Process? _driverProcess;
    private readonly string _driverExecutablePath;
    private bool _isDisposed;
    private readonly byte[] _syncFlag = new byte[] { 0, 1, 1, 30 };
    private readonly object _lock = new();

    // Direct SCSI fields (Frozen Warframe / APIX SPI-Bridge)
    private SafeFileHandle? _scsiHandle;
    private string? _scsiDriveLetter;
    private byte _scsiTargetId;
    private bool _scsiInitialized;
    private int _consecutiveScsiFailures;
    private int _consecutiveSharedMemBusyFrames;
    private volatile bool _isSharedMemStalled;
    private static readonly uint[] Crc32Table = BuildCrc32Table();

    // Refactored modular transports for 0416:5302 and 0418:5304
    private readonly HighResHidTransport _highResHidTransport = new();
    private readonly UltrawideMonitorTransport _ultrawideTransport = new();

    private long _spiScsiFramesSent;
    private long _spiScsiDroppedFrames;
    private int _lastSpiScsiPayloadBytes;
    private string? _lastSpiScsiError;
    private volatile bool _isTransmissionPaused;

    public LcdDriverMode Mode { get; private set; } = LcdDriverMode.SharedMemoryUsbLcd;
    public byte DetectedModelCode { get; private set; }
    public LcdDeviceProfile? DetectedProfile { get; private set; }
    public bool IsHandshakeVerified { get; private set; }

    public bool IsTransmissionPaused
    {
        get => _isTransmissionPaused;
        set => _isTransmissionPaused = value;
    }

    /// <summary>
    /// Delegate de apresentação para o modo UltrawideMonitor (0418:5304), invocado com (bgraBytes, width, height, monitorBounds).
    /// </summary>
    public Func<byte[], int, int, LcdMonitorRect, bool>? UltrawideFramePresenter
    {
        get => _ultrawideTransport.FramePresenter;
        set => _ultrawideTransport.FramePresenter = value;
    }

    public LcdMonitorRect? TargetUltrawideMonitorBounds
    {
        get => _ultrawideTransport.TargetMonitorBounds;
        set => _ultrawideTransport.TargetMonitorBounds = value;
    }

    public long FramesSentCount => Mode switch
    {
        LcdDriverMode.HighResolutionHid => _highResHidTransport.FramesSentCount,
        LcdDriverMode.UltrawideMonitor => _ultrawideTransport.FramesSentCount,
        _ => Interlocked.Read(ref _spiScsiFramesSent)
    };

    public long DroppedFramesCount => Mode switch
    {
        LcdDriverMode.HighResolutionHid => _highResHidTransport.DroppedFramesCount,
        LcdDriverMode.UltrawideMonitor => _ultrawideTransport.DroppedFramesCount,
        _ => Interlocked.Read(ref _spiScsiDroppedFrames)
    };

    public LcdConnectionState ConnectionState
    {
        get
        {
            if (Mode == LcdDriverMode.HighResolutionHid)
            {
                return _highResHidTransport.ConnectionState;
            }

            if (Mode == LcdDriverMode.UltrawideMonitor)
            {
                return _ultrawideTransport.ConnectionState;
            }

            if (IsRunning)
            {
                if (!IsHandshakeVerified)
                {
                    return LcdConnectionState.DeviceDetected;
                }

                if (DetectedProfile == null && DetectedModelCode != 0)
                {
                    return LcdConnectionState.UnsupportedVariant;
                }

                return Interlocked.Read(ref _spiScsiFramesSent) > 0
                    ? LcdConnectionState.Streaming
                    : LcdConnectionState.TransportReady;
            }

            if (_highResHidTransport.ConnectionState == LcdConnectionState.UnsupportedVariant)
            {
                return LcdConnectionState.UnsupportedVariant;
            }

            if (_ultrawideTransport.ConnectionState == LcdConnectionState.UnsupportedVariant)
            {
                return LcdConnectionState.UnsupportedVariant;
            }

            return _lastSpiScsiError != null
                ? LcdConnectionState.Faulted
                : LcdConnectionState.Disconnected;
        }
    }

    public bool IsRunning =>
        Mode switch
        {
            LcdDriverMode.HighResolutionHid => _highResHidTransport.IsActive,
            LcdDriverMode.UltrawideMonitor => _ultrawideTransport.IsActive,
            LcdDriverMode.DirectScsiPassThrough => _scsiHandle != null && !_scsiHandle.IsInvalid && !_scsiHandle.IsClosed,
            _ => !_isSharedMemStalled && _viewAccessor != null && ((_driverProcess != null && !_driverProcess.HasExited) || IsUsbLcdProcessRunning())
        };

    public string StatusSummary
    {
        get
        {
            if (!IsRunning)
            {
                if (_highResHidTransport.ConnectionState == LcdConnectionState.UnsupportedVariant)
                {
                    return _highResHidTransport.GetDiagnostics(_isTransmissionPaused).StatusSummary;
                }

                if (_ultrawideTransport.ConnectionState == LcdConnectionState.UnsupportedVariant)
                {
                    return _ultrawideTransport.GetDiagnostics(_isTransmissionPaused).StatusSummary;
                }

                return "Desconectado";
            }

            string pauseBadge = _isTransmissionPaused ? " [Envio Pausado]" : string.Empty;
            string modelStr = DetectedProfile?.DisplayName ??
                (IsHandshakeVerified ? $"SPI LCD não catalogado (0x{DetectedModelCode:X2})" : "LCD USB • modelo não identificado");

            return Mode switch
            {
                LcdDriverMode.HighResolutionHid => $"USB HID • {modelStr}{pauseBadge}",
                LcdDriverMode.UltrawideMonitor => $"Ultrawide 0418:5304 • {modelStr}{pauseBadge}",
                LcdDriverMode.DirectScsiPassThrough => $"SCSI Direto ({_scsiDriveLetter}) • {modelStr}{pauseBadge}",
                _ => $"USBLCD SharedMem • {modelStr}{pauseBadge}"
            };
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static bool IsRunningAsAdmin()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public LcdDriver(string? driverExecutablePath = null, LcdDriverMode initialMode = LcdDriverMode.SharedMemoryUsbLcd)
    {
        Mode = initialMode;
        if (string.IsNullOrEmpty(driverExecutablePath))
        {
            string baseDir = AppContext.BaseDirectory;
            var candidates = new List<string>
            {
                Path.Combine(baseDir, "USBLCD.exe"),
                Path.Combine(baseDir, "thirdparty", "USBLCD.exe"),
                Path.Combine(baseDir, "_backup_original", "USBLCD.exe")
            };

            string? current = baseDir;
            for (int i = 0; i < 4 && current != null; i++)
            {
                candidates.Add(Path.Combine(current, "USBLCD.exe"));
                candidates.Add(Path.Combine(current, "thirdparty", "USBLCD.exe"));
                candidates.Add(Path.Combine(current, "_backup_original", "USBLCD.exe"));
                current = Directory.GetParent(current)?.FullName;
            }

            _driverExecutablePath = candidates[0];
            foreach (var c in candidates)
            {
                if (File.Exists(c))
                {
                    _driverExecutablePath = c;
                    break;
                }
            }
        }
        else
        {
            _driverExecutablePath = driverExecutablePath;
        }
    }

    public void SetMode(LcdDriverMode newMode)
    {
        lock (_lock)
        {
            if (Mode == newMode && IsRunning) return;
            Stop();
            Mode = newMode;
            Start();
        }
    }

    public void Start()
    {
        bool waitSharedMemoryHandshake = false;
        lock (_lock)
        {
            _lastSpiScsiError = null;
            _isSharedMemStalled = false;
            _consecutiveSharedMemBusyFrames = 0;
            _consecutiveScsiFailures = 0;

            if (Mode == LcdDriverMode.DirectScsiPassThrough)
            {
                if (TryStartDirectScsi())
                {
                    return;
                }
                throw new InvalidOperationException(
                    _lastSpiScsiError ?? "Nenhum dispositivo Thermalright compatível respondeu ao handshake SCSI.");
            }
            else if (Mode == LcdDriverMode.HighResolutionHid)
            {
                if (TryStartHighResolutionHid())
                {
                    return;
                }
                if (_highResHidTransport.ConnectionState == LcdConnectionState.UnsupportedVariant)
                {
                    DetectedProfile = _highResHidTransport.DetectedProfile;
                    return;
                }
                Mode = LcdDriverMode.SharedMemoryUsbLcd;
            }
            else if (Mode == LcdDriverMode.UltrawideMonitor)
            {
                if (TryStartUltrawideMonitor())
                {
                    return;
                }
                if (_ultrawideTransport.ConnectionState == LcdConnectionState.UnsupportedVariant)
                {
                    DetectedProfile = _ultrawideTransport.DetectedProfile;
                    return;
                }
                Mode = LcdDriverMode.SharedMemoryUsbLcd;
            }

            waitSharedMemoryHandshake = StartSharedMemoryMode();
        }

        if (waitSharedMemoryHandshake)
        {
            // Aguarda fora de _lock o USBLCD.exe gravar o handshake 0xDC sem travar GetDiagnostics()
            for (int i = 0; i < 30; i++)
            {
                if (_isDisposed) break;
                Thread.Sleep(50);
                RefreshHandshakeStatus();
                if (IsHandshakeVerified)
                {
                    break;
                }
            }
            UsbDiagnosticLogger.Log(
                "DRIVER",
                $"Start() SharedMem concluido: PID={_driverProcess?.Id.ToString() ?? "null"}, Handshake={IsHandshakeVerified}, Model=0x{DetectedModelCode:X2}, Profile={DetectedProfile?.DisplayName ?? "none"}");
        }
        else
        {
            UsbDiagnosticLogger.Log(
                "DRIVER",
                $"Start() concluido: Mode={Mode}, IsRunning={IsRunning}, Handshake={IsHandshakeVerified}, Model=0x{DetectedModelCode:X2}");
        }
    }

    private bool StartSharedMemoryMode()
    {
        if (_mmf != null) return false;

        // Auto-descoberta segura de transportes modernos antes de iniciar USBLCD.exe (SPI)
        if (TryStartHighResolutionHid()) return false;
        if (TryStartUltrawideMonitor()) return false;
        if (_ultrawideTransport.ConnectionState == LcdConnectionState.UnsupportedVariant)
        {
            Mode = LcdDriverMode.UltrawideMonitor;
            DetectedProfile = _ultrawideTransport.DetectedProfile;
            return false;
        }
        if (_highResHidTransport.ConnectionState == LcdConnectionState.UnsupportedVariant)
        {
            Mode = LcdDriverMode.HighResolutionHid;
            DetectedProfile = _highResHidTransport.DetectedProfile;
            return false;
        }

        // Não crie os buffers de memória compartilhada se o USBLCD.exe não estiver presente para consumi-los.
        if (!File.Exists(_driverExecutablePath))
        {
            _lastSpiScsiError = $"Executável auxiliar USBLCD.exe não encontrado: {_driverExecutablePath}";
            throw new FileNotFoundException(_lastSpiScsiError, _driverExecutablePath);
        }

        // Encerra instâncias órfãs do USBLCD para repetir o poll inicial de hardware e gravar o handshake 0xDC
        foreach (var p in Process.GetProcessesByName("USBLCD"))
        {
            try { p.Kill(); p.WaitForExit(300); } catch { }
        }

        _mmf = MemoryMappedFile.CreateOrOpen("shareMemory_Image", MemorySizeBytes);
        _mmfRGB = MemoryMappedFile.CreateOrOpen("shareMemory_ImageRGB", 34560000L);
        _viewAccessor = _mmf.CreateViewAccessor(0, MemorySizeBytes);

        // Inicializa o cabeçalho do Slot 0 e limpa os bytes de handshake antigos (153598..153599)
        byte[] header = new byte[16];
        header[0] = 0;  // Mode 0: Single frame streaming
        header[1] = 1;  // 1 frame
        header[2] = 0;  // Ready flag = 0 initially
        header[3] = 30; // 30ms frame interval
        _viewAccessor.WriteArray(0, header, 0, header.Length);
        _viewAccessor.Write(HandshakeMagicOffset, (byte)0);
        _viewAccessor.Write(HandshakeModelOffset, (byte)0);
        _viewAccessor.Flush();

        if (File.Exists(_driverExecutablePath))
        {
            var psi = new ProcessStartInfo
            {
                FileName = _driverExecutablePath,
                WorkingDirectory = Path.GetDirectoryName(_driverExecutablePath),
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            _driverProcess = Process.Start(psi);
            return _driverProcess != null;
        }

        return false;
    }

    private bool TryStartHighResolutionHid()
    {
        if (_highResHidTransport.TryStart())
        {
            DetectedProfile = _highResHidTransport.DetectedProfile;
            DetectedModelCode = _highResHidTransport.ObservedPanelType ?? 0;
            IsHandshakeVerified = true;
            Mode = LcdDriverMode.HighResolutionHid;
            return true;
        }

        return false;
    }

    private bool TryStartUltrawideMonitor()
    {
        if (_ultrawideTransport.TryStart())
        {
            DetectedProfile = _ultrawideTransport.DetectedProfile;
            DetectedModelCode = 0;
            IsHandshakeVerified = true;
            Mode = LcdDriverMode.UltrawideMonitor;
            return true;
        }

        return false;
    }

    public void SendHighResolutionJpegFrame(byte[] jpegData)
    {
        if (_isTransmissionPaused) return;

        lock (_lock)
        {
            if (Mode != LcdDriverMode.HighResolutionHid || !_highResHidTransport.IsActive || DetectedProfile == null)
            {
                throw new InvalidOperationException("O transporte HID de alta resolução não está conectado.");
            }

            _highResHidTransport.EnqueueJpegFrame(jpegData);
        }
    }

    public void SendHighResolutionRgb565Frame(byte[] rgb565BigEndian)
    {
        if (_isTransmissionPaused) return;

        lock (_lock)
        {
            if (Mode != LcdDriverMode.HighResolutionHid || !_highResHidTransport.IsActive || DetectedProfile == null)
            {
                throw new InvalidOperationException("O transporte HID de alta resolução não está conectado.");
            }

            _highResHidTransport.EnqueueRgb565Frame(rgb565BigEndian);
        }
    }

    public void SendUltrawideBgraFrame(byte[] bgraPixels, int width, int height)
    {
        if (_isTransmissionPaused) return;

        lock (_lock)
        {
            if (Mode != LcdDriverMode.UltrawideMonitor || !_ultrawideTransport.IsActive)
            {
                throw new InvalidOperationException("O transporte Ultrawide 0418:5304 não está ativo.");
            }

            _ultrawideTransport.PresentBgraFrame(bgraPixels, width, height);
        }
    }

    public void RefreshHandshakeStatus()
    {
        if (_viewAccessor == null) return;
        try
        {
            byte magic = _viewAccessor.ReadByte(HandshakeMagicOffset);
            byte model = _viewAccessor.ReadByte(HandshakeModelOffset);
            if (magic == 0xDC)
            {
                bool wasVerified = IsHandshakeVerified;
                IsHandshakeVerified = true;
                DetectedModelCode = model;
                LcdDeviceCatalog.TryGetSpiProfile(model, out var profile);
                DetectedProfile = profile;
                if (!wasVerified)
                {
                    UsbDiagnosticLogger.Log("DRIVER", $"Handshake verificado: magic=0xDC, model=0x{model:X2}, profile={profile?.DisplayName ?? "unknown"}");
                }
            }
        }
        catch { }
    }

    private static bool IsUsbLcdProcessRunning()
    {
        try
        {
            return Process.GetProcessesByName("USBLCD").Length > 0;
        }
        catch
        {
            return false;
        }
    }

    public void SendBlackFrameIfConnected()
    {
        if (!IsRunning) return;
        try
        {
            if (Mode is LcdDriverMode.SharedMemoryUsbLcd or LcdDriverMode.DirectScsiPassThrough)
            {
                int frameBytes = DetectedProfile?.FrameByteCount ?? FrameSizeBytes;
                SendFrame(new byte[frameBytes]);
            }
            else if (Mode == LcdDriverMode.UltrawideMonitor && DetectedProfile != null)
            {
                int w = DetectedProfile.EffectiveWireWidth;
                int h = DetectedProfile.EffectiveWireHeight;
                SendUltrawideBgraFrame(new byte[w * h * 4], w, h);
            }
        }
        catch { }
    }

    public void SendFrame(byte[] pixelDataRgb565)
    {
        if (_isTransmissionPaused) return;

        lock (_lock)
        {
            if (Mode == LcdDriverMode.DirectScsiPassThrough && _scsiHandle != null && !_scsiHandle.IsInvalid)
            {
                if (SendFrameDirectScsi(pixelDataRgb565))
                {
                    _consecutiveScsiFailures = 0;
                    _lastSpiScsiPayloadBytes = pixelDataRgb565.Length;
                    Interlocked.Increment(ref _spiScsiFramesSent);
                    return;
                }

                Interlocked.Increment(ref _spiScsiDroppedFrames);
                if (++_consecutiveScsiFailures >= 5)
                {
                    int win32Err = Marshal.GetLastWin32Error();
                    _lastSpiScsiError = "Falha de comunicação SCSI; reconexão necessária.";
                    UsbDiagnosticLogger.Log("DRIVER", $"DirectScsi falhou 5x seguidas (Win32Error={win32Err}); fechando handle {_scsiDriveLetter}.");
                    try { _scsiHandle.Dispose(); } catch { }
                    _scsiHandle = null;
                    IsHandshakeVerified = false;
                }
                return;
            }

            if (_viewAccessor == null)
            {
                throw new InvalidOperationException("Driver is not running. Call Start() first.");
            }

            long sent = Interlocked.Read(ref _spiScsiFramesSent);
            if (_driverProcess is { HasExited: true } && !IsUsbLcdProcessRunning())
            {
                _isSharedMemStalled = true;
                _lastSpiScsiError = "O processo auxiliar USBLCD.exe foi encerrado inesperadamente.";
                IsHandshakeVerified = false;
                UsbDiagnosticLogger.Log("DRIVER", $"USBLCD.exe encerrou inesperadamente (ExitCode={_driverProcess.ExitCode}, FramesSent={sent}).");
                return;
            }

            // Verifica periodicamente os bytes de handshake gravados pelo USBLCD.exe em 0x257FE..0x257FF
            if (!IsHandshakeVerified || sent % 60 == 0)
            {
                RefreshHandshakeStatus();
            }

            // Aguarda até 8ms para o USBLCD.exe limpar byte[2] (Ready flag == 0) evitando tearing
            bool readyCleared = false;
            for (int spin = 0; spin < 8; spin++)
            {
                if (_viewAccessor.ReadByte(2) == 0)
                {
                    readyCleared = true;
                    break;
                }
                Thread.Sleep(1);
            }

            if (!readyCleared)
            {
                Interlocked.Increment(ref _spiScsiDroppedFrames);
                _consecutiveSharedMemBusyFrames++;
                if (_consecutiveSharedMemBusyFrames == 15 || _consecutiveSharedMemBusyFrames == 45)
                {
                    UsbDiagnosticLogger.Log(
                        "DRIVER",
                        $"esi[2] ocupado por {_consecutiveSharedMemBusyFrames} frames seguidos (FramesSent={sent}, USBLCDAlive={(_driverProcess != null && !_driverProcess.HasExited)}).");
                }
                int stallLimit = IsHandshakeVerified ? 90 : 180;
                if (_consecutiveSharedMemBusyFrames >= stallLimit)
                {
                    _isSharedMemStalled = true;
                    _lastSpiScsiError = "Dispositivo USB desconectado ou ponte SPI sem resposta.";
                    IsHandshakeVerified = false;
                    UsbDiagnosticLogger.Log(
                        "DRIVER",
                        $"STALL detectado apos {_consecutiveSharedMemBusyFrames} frames sem resposta (FramesSent={sent}, USBLCDAlive={(_driverProcess != null && !_driverProcess.HasExited)}).");
                }
                // Backpressure real: não sobrescreve Slot 1 nem regrava _syncFlag enquanto USBLCD.exe ainda está enviando
                return;
            }
            else
            {
                if (_consecutiveSharedMemBusyFrames >= 15)
                {
                    UsbDiagnosticLogger.Log("DRIVER", $"esi[2] recuperou apos {_consecutiveSharedMemBusyFrames} frames ocupados.");
                }
                _consecutiveSharedMemBusyFrames = 0;
                _isSharedMemStalled = false;
            }

            // 1. Grava os pixels RGB565 no Slot 1 (Offset 153,600 = 0x25800)
            int expectedFrameBytes = DetectedProfile?.FrameByteCount ?? FrameSizeBytes;
            int pixelsToWrite = Math.Min(pixelDataRgb565.Length, expectedFrameBytes);
            _viewAccessor.WriteArray(FrameSlotOffset, pixelDataRgb565, 0, pixelsToWrite);

            // 2. Grava a Ready Flag { 0x00, 0x01, 0x01, 0x1E } no Slot 0 (Offset 0) para disparar transferência no USBLCD.exe
            _viewAccessor.WriteArray(0, _syncFlag, 0, _syncFlag.Length);
            _viewAccessor.Flush();
            _lastSpiScsiPayloadBytes = pixelsToWrite;
            Interlocked.Increment(ref _spiScsiFramesSent);
        }
    }

    public LcdTransportDiagnostics GetDiagnostics()
    {
        lock (_lock)
        {
            if (Mode == LcdDriverMode.HighResolutionHid ||
                (!IsRunning && _highResHidTransport.ConnectionState == LcdConnectionState.UnsupportedVariant))
            {
                return _highResHidTransport.GetDiagnostics(_isTransmissionPaused);
            }

            if (Mode == LcdDriverMode.UltrawideMonitor ||
                (!IsRunning && _ultrawideTransport.ConnectionState == LcdConnectionState.UnsupportedVariant))
            {
                return _ultrawideTransport.GetDiagnostics(_isTransmissionPaused);
            }

            bool isScsi = Mode == LcdDriverMode.DirectScsiPassThrough;
            return new LcdTransportDiagnostics(
                ConnectionState: ConnectionState,
                TransportName: isScsi
                    ? $"Direct SCSI Pass-Through ({_scsiDriveLetter ?? "auto"})"
                    : "USBLCD SharedMemory SPI Bridge",
                DriverModeName: Mode.ToString(),
                ProtocolFamily: isScsi ? LcdProtocolFamily.DirectScsi : LcdProtocolFamily.SharedMemorySpi,
                VendorId: null,
                ProductId: null,
                ObservedPanelType: DetectedModelCode != 0 ? DetectedModelCode : null,
                ObservedSubtype: null,
                SerialNumber: null,
                DevicePath: isScsi ? _scsiDriveLetter : _driverExecutablePath,
                InputReportBytes: 0,
                OutputReportBytes: 0,
                SecondaryMonitorBounds: null,
                ProfileName: DetectedProfile?.DisplayName ?? "Canvas / SPI padrão",
                ActiveWidth: DetectedProfile?.Width ?? ScreenWidth,
                ActiveHeight: DetectedProfile?.Height ?? ScreenHeight,
                LastPayloadBytes: _lastSpiScsiPayloadBytes,
                FramesSent: Interlocked.Read(ref _spiScsiFramesSent),
                DroppedFrames: Interlocked.Read(ref _spiScsiDroppedFrames),
                IsTransmissionPaused: _isTransmissionPaused,
                LastError: _lastSpiScsiError,
                StatusSummary: StatusSummary,
                CapturedAtUtc: DateTimeOffset.UtcNow);
        }
    }

    #region Native Direct SCSI Pass-Through Implementation (Disassembled from USBLCD.exe 0x0040C6A0 & 0x00410D00)

    private const uint IOCTL_SCSI_PASS_THROUGH = 0x0004D004;
    private const uint IOCTL_SCSI_PASS_THROUGH_DIRECT = 0x0004D014;
    private const byte SCSI_IOCTL_DATA_OUT = 0;
    private const byte SCSI_IOCTL_DATA_IN = 1;

    [StructLayout(LayoutKind.Sequential)]
    internal struct ScsiPassThroughDirectHeader
    {
        public ushort Length;
        public byte ScsiStatus;
        public byte PathId;
        public byte TargetId;
        public byte Lun;
        public byte CdbLength;
        public byte SenseInfoLength;
        public byte DataIn;
        public uint DataTransferLength;
        public uint TimeOutValue;
        public IntPtr DataBuffer;
        public uint SenseInfoOffset;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
        public byte[] Cdb;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct ScsiPassThroughDirectWithBuffers
    {
        public ScsiPassThroughDirectHeader Header;
        public uint Filler;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] SenseBuffer;
    }

    internal static ushort NativeScsiHeaderSize => (ushort)Marshal.SizeOf<ScsiPassThroughDirectHeader>();
    internal static uint NativeScsiSenseOffset => (uint)Marshal.OffsetOf<ScsiPassThroughDirectWithBuffers>(nameof(ScsiPassThroughDirectWithBuffers.SenseBuffer));

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        ref ScsiPassThroughDirectWithBuffers lpInBuffer,
        uint nInBufferSize,
        ref ScsiPassThroughDirectWithBuffers lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);

    private static uint[] BuildCrc32Table()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
            }
            table[i] = c;
        }
        return table;
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> data, uint initial = 0)
    {
        uint crc = ~initial;
        for (int i = 0; i < data.Length; i++)
        {
            crc = (crc >> 8) ^ Crc32Table[(crc ^ data[i]) & 0xFF];
        }
        return crc;
    }

    private bool TryStartDirectScsi()
    {
        try
        {
            if (!IsRunningAsAdmin())
            {
                return false;
            }

            // Encerra o USBLCD.exe primeiro para não disputar o handle SCSI
            foreach (var p in Process.GetProcessesByName("USBLCD"))
            {
                try { p.Kill(); p.WaitForExit(300); } catch { }
            }

            string? systemRoot = Path.GetPathRoot(Environment.SystemDirectory);

            // Varre unidades removíveis C: .. Z: (nunca envia comandos vendor a discos fixos do sistema)
            for (char drv = 'C'; drv <= 'Z'; drv++)
            {
                string driveRoot = $"{drv}:\\";
                if (!string.IsNullOrEmpty(systemRoot) &&
                    string.Equals(driveRoot, systemRoot, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    var driveInfo = new DriveInfo(driveRoot);
                    if (driveInfo.DriveType is DriveType.Fixed or DriveType.Network or DriveType.Ram)
                    {
                        continue;
                    }
                }
                catch
                {
                    continue;
                }

                string path = $"\\\\.\\{drv}:";
                var handle = CreateFileW(path, 0xC0000000u, 3u, IntPtr.Zero, 3u, 0u, IntPtr.Zero);
                if (handle.IsInvalid) continue;

                foreach (byte targetId in new byte[] { 0, 1 })
                {
                    // Passo 1: INQUIRY padrão (0x12)
                    byte[] inquiry = new byte[36];
                    byte[] inquiryCdb = new byte[16];
                    inquiryCdb[0] = 0x12;
                    inquiryCdb[4] = 0x24;
                    if (!SendScsiCommand(handle, inquiryCdb, inquiry, 36, SCSI_IOCTL_DATA_IN, targetId))
                    {
                        continue;
                    }

                    // Passo 2: Handshake vendor \xF5APIX\xB3\x0C (0x0040C9F2)
                    byte[] resp = new byte[16];
                    byte[] cdb = new byte[16];
                    cdb[0] = 0xF5;
                    cdb[1] = (byte)'A';
                    cdb[2] = (byte)'P';
                    cdb[3] = (byte)'I';
                    cdb[4] = (byte)'X';
                    cdb[5] = 0xB3;
                    cdb[6] = 0x0C;

                    if (SendScsiCommand(handle, cdb, resp, 12, SCSI_IOCTL_DATA_IN, targetId) &&
                        ((resp[2] == 0x01 && resp[3] == 0x39) || (resp[2] == 0x03 && resp[3] == 0x36)))
                    {
                        byte detectedModel = ProbeDirectScsiModelCode(handle, targetId);
                        _scsiHandle = handle;
                        _scsiDriveLetter = $"{drv}:";
                        _scsiTargetId = targetId;
                        _scsiInitialized = false;
                        IsHandshakeVerified = true;
                        DetectedModelCode = detectedModel;
                        LcdDeviceCatalog.TryGetSpiProfile(DetectedModelCode, out var profile);
                        DetectedProfile = profile;
                        return true;
                    }
                }
                handle.Dispose();
            }
        }
        catch (Exception ex)
        {
            _lastSpiScsiError = ex.Message;
        }
        return false;
    }

    private static byte ProbeDirectScsiModelCode(SafeFileHandle handle, byte targetId)
    {
        try
        {
            byte[] pollBuf = new byte[0xE100];
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (!SendScsiFrameChunk(handle, 0x000000F5u, pollBuf, 0, pollBuf.Length, SCSI_IOCTL_DATA_IN, targetId))
                {
                    break;
                }

                bool busy = pollBuf[4] == 0xA1 && pollBuf[5] == 0xA2 && pollBuf[6] == 0xA3 && pollBuf[7] == 0xA4;
                if (busy)
                {
                    Thread.Sleep(250);
                    continue;
                }

                byte model = pollBuf[0];
                if (model is 0x24 or 0x32 or 0x33 or 0x64 or 0x65)
                {
                    return model;
                }
                break;
            }
        }
        catch { }
        return 0x32;
    }

    private bool SendFrameDirectScsi(byte[] rgb565)
    {
        if (_scsiHandle == null || _scsiHandle.IsInvalid) return false;

        if (!_scsiInitialized)
        {
            // Comando de frame inicial 0x000001F5 (0x00410E77)
            if (!SendScsiFrameChunk(_scsiHandle, 0x000001F5u, rgb565, 0, Math.Min(0xE100, rgb565.Length), SCSI_IOCTL_DATA_OUT, _scsiTargetId))
                return false;
            _scsiInitialized = true;
            Thread.Sleep(50);
        }

        if (rgb565.Length <= 115200)
        {
            // 240x240 (115.200 bytes = 57.600 + 57.600)
            if (!SendScsiFrameChunk(_scsiHandle, 0x000101F5u, rgb565, 0, 0xE100, SCSI_IOCTL_DATA_OUT, _scsiTargetId)) return false;
            if (!SendScsiFrameChunk(_scsiHandle, 0x010101F5u, rgb565, 0xE100, 0xE100, SCSI_IOCTL_DATA_OUT, _scsiTargetId)) return false;
            return true;
        }

        if (rgb565.Length >= 204800)
        {
            // 320x320 (204.800 bytes = 65.536 * 3 + 8.192)
            if (!SendScsiFrameChunk(_scsiHandle, 0x000101F5u, rgb565, 0, 0x10000, SCSI_IOCTL_DATA_OUT, _scsiTargetId)) return false;
            if (!SendScsiFrameChunk(_scsiHandle, 0x010101F5u, rgb565, 0x10000, 0x10000, SCSI_IOCTL_DATA_OUT, _scsiTargetId)) return false;
            if (!SendScsiFrameChunk(_scsiHandle, 0x020101F5u, rgb565, 0x20000, 0x10000, SCSI_IOCTL_DATA_OUT, _scsiTargetId)) return false;
            if (!SendScsiFrameChunk(_scsiHandle, 0x030101F5u, rgb565, 0x30000, 0x2000, SCSI_IOCTL_DATA_OUT, _scsiTargetId)) return false;
            return true;
        }

        // 3 chunks para 240x320 (153.600 bytes = 57.600 + 57.600 + 38.400) conforme disassembly em 0x00411014..0x004110E1
        if (!SendScsiFrameChunk(_scsiHandle, 0x000101F5u, rgb565, 0, 0xE100, SCSI_IOCTL_DATA_OUT, _scsiTargetId)) return false;
        if (!SendScsiFrameChunk(_scsiHandle, 0x010101F5u, rgb565, 0xE100, 0xE100, SCSI_IOCTL_DATA_OUT, _scsiTargetId)) return false;
        if (!SendScsiFrameChunk(_scsiHandle, 0x020101F5u, rgb565, 0x1C200, 0x9600, SCSI_IOCTL_DATA_OUT, _scsiTargetId)) return false;
        return true;
    }

    private static bool SendScsiFrameChunk(SafeFileHandle handle, uint cmdWord, byte[] buffer, int offset, int length, byte dataIn, byte targetId)
    {
        Span<byte> hdr = stackalloc byte[20];
        hdr.Clear();
        BitConverter.TryWriteBytes(hdr[0..4], cmdWord);
        BitConverter.TryWriteBytes(hdr[12..16], (uint)length);
        uint crc = ComputeCrc32(hdr[0..16], 0);
        BitConverter.TryWriteBytes(hdr[16..20], crc);

        byte[] cdb = new byte[16];
        hdr[0..16].CopyTo(cdb);
        return SendScsiSlice(handle, cdb, buffer, offset, length, dataIn, targetId);
    }

    private static bool SendScsiCommand(SafeFileHandle handle, byte[] cdb, byte[] buffer, int length, byte dataIn, byte targetId)
    {
        return SendScsiSlice(handle, cdb, buffer, 0, length, dataIn, targetId);
    }

    private static unsafe bool SendScsiSlice(SafeFileHandle handle, byte[] cdb, byte[] buffer, int offset, int length, byte dataIn, byte targetId)
    {
        fixed (byte* ptr = &buffer[offset])
        {
            var sptd = new ScsiPassThroughDirectWithBuffers
            {
                Header = new ScsiPassThroughDirectHeader
                {
                    Length = NativeScsiHeaderSize,
                    PathId = 0,
                    TargetId = targetId,
                    Lun = 0,
                    CdbLength = 16,
                    SenseInfoLength = 24,
                    DataIn = dataIn,
                    DataTransferLength = (uint)length,
                    TimeOutValue = 48,
                    DataBuffer = (IntPtr)ptr,
                    SenseInfoOffset = NativeScsiSenseOffset,
                    Cdb = cdb
                },
                Filler = 0,
                SenseBuffer = new byte[32]
            };

            uint size = (uint)Marshal.SizeOf<ScsiPassThroughDirectWithBuffers>();
            return DeviceIoControl(handle, IOCTL_SCSI_PASS_THROUGH_DIRECT, ref sptd, size, ref sptd, size, out _, IntPtr.Zero);
        }
    }

    #endregion

    public void Stop()
    {
        lock (_lock)
        {
            if (_scsiHandle != null)
            {
                try { _scsiHandle.Dispose(); } catch { }
                _scsiHandle = null;
            }

            _highResHidTransport.Stop();
            _ultrawideTransport.Stop();

            if (_driverProcess != null && !_driverProcess.HasExited)
            {
                try
                {
                    _viewAccessor?.WriteArray(0, new byte[] { 0xAA, 0x01 }, 0, 2);
                    Thread.Sleep(60);
                    _driverProcess.Kill();
                }
                catch { }
                _driverProcess = null;
            }

            _viewAccessor?.Dispose();
            _viewAccessor = null;

            _mmf?.Dispose();
            _mmf = null;

            _mmfRGB?.Dispose();
            _mmfRGB = null;

            IsHandshakeVerified = false;
            DetectedModelCode = 0;
            DetectedProfile = null;
            if (Mode is LcdDriverMode.HighResolutionHid or LcdDriverMode.UltrawideMonitor)
            {
                Mode = LcdDriverMode.SharedMemoryUsbLcd;
            }
        }
    }

    public void Dispose()
    {
        if (!_isDisposed)
        {
            Stop();
            _highResHidTransport.Dispose();
            _ultrawideTransport.Dispose();
            _isDisposed = true;
            GC.SuppressFinalize(this);
        }
    }
}
