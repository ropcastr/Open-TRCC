using System;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using LibreHardwareMonitor.Hardware;

namespace WatercoolerLcd.Telemetry;

public class TelemetryMonitor : IDisposable
{
    private readonly Computer _computer;
    private readonly Timer _updateTimer;
    private HardwareMetrics _latestMetrics = new();
    private bool _isDisposed;

    // Network throughput tracking
    private long _lastBytesReceived;
    private long _lastBytesSent;
    private DateTime _lastNetSampleTime = DateTime.UtcNow;

    // Optional official TRCC shareMemory_SysInfo bridge (2 MB)
    private MemoryMappedFile? _sysInfoMmf;

    public HardwareMetrics CurrentMetrics => _latestMetrics;
    public event Action<HardwareMetrics>? MetricsUpdated;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private class MEMORYSTATUSEX
    {
        public uint dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>();
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

    public TelemetryMonitor(int updateIntervalMs = 800)
    {
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsMotherboardEnabled = true,
            IsControllerEnabled = true,
            IsNetworkEnabled = false, // Calculated with zero-overhead via NetworkInterface
            IsStorageEnabled = true
        };

        try
        {
            _computer.Open();
            _computer.Accept(new UpdateVisitor());
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"LibreHardwareMonitor open error: {ex.Message}");
        }

        SampleNetworkBaseline();
        _updateTimer = new Timer(PollSensors, null, 0, updateIntervalMs);
    }

    private void SampleNetworkBaseline()
    {
        try
        {
            long rx = 0, tx = 0;
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus == OperationalStatus.Up &&
                    ni.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                {
                    var stats = ni.GetIPStatistics();
                    rx += stats.BytesReceived;
                    tx += stats.BytesSent;
                }
            }
            _lastBytesReceived = rx;
            _lastBytesSent = tx;
            _lastNetSampleTime = DateTime.UtcNow;
        }
        catch { }
    }

    private (float downKbPerSec, float upKbPerSec) PollNetworkRates()
    {
        try
        {
            long rx = 0, tx = 0;
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus == OperationalStatus.Up &&
                    ni.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                {
                    var stats = ni.GetIPStatistics();
                    rx += stats.BytesReceived;
                    tx += stats.BytesSent;
                }
            }

            var now = DateTime.UtcNow;
            double elapsedSec = (now - _lastNetSampleTime).TotalSeconds;
            if (elapsedSec <= 0.05) return (_latestMetrics.NetDownloadKbPerSec, _latestMetrics.NetUploadKbPerSec);

            float downKb = (float)Math.Max(0, (rx - _lastBytesReceived) / 1024.0 / elapsedSec);
            float upKb = (float)Math.Max(0, (tx - _lastBytesSent) / 1024.0 / elapsedSec);

            _lastBytesReceived = rx;
            _lastBytesSent = tx;
            _lastNetSampleTime = now;
            return (downKb, upKb);
        }
        catch
        {
            return (0f, 0f);
        }
    }

    private void PollSensors(object? state)
    {
        if (_isDisposed) return;

        float cpuTemp = 0, cpuUsage = 0, cpuClock = 0, cpuPower = 0, cpuVolt = 0;
        float gpuTemp = 0, gpuHotSpot = 0, gpuUsage = 0, gpuMemUsage = 0, gpuClock = 0, gpuPower = 0, gpuFan = 0;
        float ramPercent = 0, ramUsed = 0, ramAvail = 0, ramTotal = 0, ramClock = 0;
        float cpuFan = 0, pumpFan = 0;
        float diskTemp = 0, diskUsage = 0, diskReadMb = 0, diskWriteMb = 0;

        try
        {
            _computer.Accept(new UpdateVisitor());

            float amdSocTemp = 0;
            foreach (var hardware in _computer.Hardware)
            {
                if (hardware.HardwareType == HardwareType.Cpu)
                {
                    foreach (var sensor in hardware.Sensors)
                    {
                        if (!sensor.Value.HasValue) continue;
                        float val = sensor.Value.Value;

                        if (sensor.SensorType == SensorType.Temperature && val > 0)
                        {
                            if (sensor.Name.Contains("Tctl/Tdie", StringComparison.OrdinalIgnoreCase) ||
                                sensor.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) ||
                                sensor.Name.Contains("Core Max", StringComparison.OrdinalIgnoreCase) ||
                                cpuTemp == 0)
                            {
                                cpuTemp = val;
                            }
                        }
                        else if (sensor.SensorType == SensorType.Load && sensor.Name.Contains("Total", StringComparison.OrdinalIgnoreCase))
                        {
                            cpuUsage = val;
                        }
                        else if (sensor.SensorType == SensorType.Clock && !sensor.Name.Contains("Bus", StringComparison.OrdinalIgnoreCase))
                        {
                            if (val > cpuClock) cpuClock = val;
                        }
                        else if (sensor.SensorType == SensorType.Power &&
                                 (sensor.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) ||
                                  sensor.Name.Contains("Cores", StringComparison.OrdinalIgnoreCase) ||
                                  cpuPower == 0))
                        {
                            if (val > 0) cpuPower = val;
                        }
                        else if (sensor.SensorType == SensorType.Voltage && val > 0.3f && val < 2.0f && cpuVolt == 0)
                        {
                            cpuVolt = val;
                        }
                    }
                }
                else if (hardware.HardwareType == HardwareType.GpuNvidia ||
                         hardware.HardwareType == HardwareType.GpuAmd ||
                         hardware.HardwareType == HardwareType.GpuIntel)
                {
                    foreach (var sensor in hardware.Sensors)
                    {
                        if (!sensor.Value.HasValue) continue;
                        float val = sensor.Value.Value;

                        if (sensor.SensorType == SensorType.Temperature && val > 0)
                        {
                            if (sensor.Name.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase))
                            {
                                gpuHotSpot = val;
                            }
                            else if (sensor.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) ||
                                     sensor.Name.Contains("GPU", StringComparison.OrdinalIgnoreCase) ||
                                     gpuTemp == 0)
                            {
                                gpuTemp = val;
                                if (hardware.HardwareType == HardwareType.GpuAmd) amdSocTemp = val;
                            }
                        }
                        else if (sensor.SensorType == SensorType.Load)
                        {
                            if (sensor.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) ||
                                sensor.Name.Contains("D3D 3D", StringComparison.OrdinalIgnoreCase) ||
                                (gpuUsage == 0 && !sensor.Name.Contains("Memory", StringComparison.OrdinalIgnoreCase)))
                            {
                                if (val > gpuUsage) gpuUsage = val;
                            }
                            else if (sensor.Name.Contains("Memory", StringComparison.OrdinalIgnoreCase))
                            {
                                gpuMemUsage = val;
                            }
                        }
                        else if (sensor.SensorType == SensorType.Clock &&
                                 (sensor.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) || gpuClock == 0))
                        {
                            if (val > gpuClock) gpuClock = val;
                        }
                        else if (sensor.SensorType == SensorType.Power && val > 0)
                        {
                            if (val > gpuPower) gpuPower = val;
                        }
                        else if (sensor.SensorType == SensorType.Fan && val > 0)
                        {
                            gpuFan = val;
                        }
                    }
                }
                else if (hardware.HardwareType == HardwareType.Memory)
                {
                    foreach (var sensor in hardware.Sensors)
                    {
                        if (!sensor.Value.HasValue) continue;
                        float val = sensor.Value.Value;

                        if (sensor.SensorType == SensorType.Load && sensor.Name.Contains("Memory", StringComparison.OrdinalIgnoreCase))
                        {
                            ramPercent = val;
                        }
                        else if (sensor.SensorType == SensorType.Data && sensor.Name.Contains("Used", StringComparison.OrdinalIgnoreCase))
                        {
                            ramUsed = val;
                        }
                        else if (sensor.SensorType == SensorType.Data && sensor.Name.Contains("Available", StringComparison.OrdinalIgnoreCase))
                        {
                            ramAvail = val;
                        }
                    }
                }
                else if (hardware.HardwareType == HardwareType.Motherboard)
                {
                    foreach (var sub in hardware.SubHardware)
                    {
                        foreach (var sensor in sub.Sensors)
                        {
                            if (!sensor.Value.HasValue) continue;
                            float val = sensor.Value.Value;

                            if (sensor.SensorType == SensorType.Fan && val > 0)
                            {
                                if (cpuFan == 0) cpuFan = val;
                                else if (pumpFan == 0) pumpFan = val;
                            }
                            else if (sensor.SensorType == SensorType.Temperature && cpuTemp == 0 && val > 20 && val < 110)
                            {
                                cpuTemp = val;
                            }
                        }
                    }
                }
                else if (hardware.HardwareType == HardwareType.Storage)
                {
                    foreach (var sensor in hardware.Sensors)
                    {
                        if (!sensor.Value.HasValue) continue;
                        float val = sensor.Value.Value;

                        if (sensor.SensorType == SensorType.Temperature && val > 0 && diskTemp == 0)
                        {
                            diskTemp = val;
                        }
                        else if (sensor.SensorType == SensorType.Load && sensor.Name.Contains("Total", StringComparison.OrdinalIgnoreCase))
                        {
                            if (val > diskUsage) diskUsage = val;
                        }
                        else if (sensor.SensorType == SensorType.Throughput)
                        {
                            float mb = val / (1024f * 1024f);
                            if (sensor.Name.Contains("Read", StringComparison.OrdinalIgnoreCase)) diskReadMb += mb;
                            else if (sensor.Name.Contains("Write", StringComparison.OrdinalIgnoreCase)) diskWriteMb += mb;
                        }
                    }
                }
            }

            if (cpuTemp == 0 && amdSocTemp > 0)
            {
                cpuTemp = amdSocTemp;
            }

            // Sincronização e enriquecimento via shareMemory_SysInfo (HWINFO.exe / TRCC) se ativo
            if (OperatingSystem.IsWindows())
            {
                TryReadTrccSharedSysInfo(ref cpuTemp, ref cpuUsage, ref cpuClock, ref cpuPower,
                    ref gpuTemp, ref gpuUsage, ref gpuClock, ref gpuPower, ref cpuFan, ref diskTemp, ref ramClock);
            }

            // Win32 GlobalMemoryStatusEx fallback for exact RAM metrics
            if (ramTotal <= 0 || ramPercent <= 0)
            {
                var memStatus = new MEMORYSTATUSEX();
                if (GlobalMemoryStatusEx(memStatus))
                {
                    ramPercent = memStatus.dwMemoryLoad;
                    ramTotal = memStatus.ullTotalPhys / (1024f * 1024f * 1024f);
                    ramAvail = memStatus.ullAvailPhys / (1024f * 1024f * 1024f);
                    ramUsed = Math.Max(0f, ramTotal - ramAvail);
                }
            }
            else
            {
                ramTotal = ramUsed + ramAvail;
            }

            var (netDownKb, netUpKb) = PollNetworkRates();

            var updated = new HardwareMetrics
            {
                CpuTemperature = MathF.Round(cpuTemp, 1),
                CpuUsage = MathF.Round(cpuUsage, 0),
                CpuClockMhz = MathF.Round(cpuClock, 0),
                CpuPowerWatts = MathF.Round(cpuPower, 1),
                CpuVoltage = MathF.Round(cpuVolt, 2),
                GpuTemperature = MathF.Round(gpuTemp, 1),
                GpuHotSpotTemperature = MathF.Round(gpuHotSpot > 0 ? gpuHotSpot : gpuTemp, 1),
                GpuUsage = MathF.Round(gpuUsage, 0),
                GpuMemoryUsage = MathF.Round(gpuMemUsage, 0),
                GpuClockMhz = MathF.Round(gpuClock, 0),
                GpuPowerWatts = MathF.Round(gpuPower, 1),
                GpuFanRpm = MathF.Round(gpuFan, 0),
                RamUsagePercent = MathF.Round(ramPercent, 0),
                RamUsedGb = MathF.Round(ramUsed, 1),
                RamAvailableGb = MathF.Round(ramAvail, 1),
                RamTotalGb = MathF.Round(ramTotal, 1),
                RamClockMhz = MathF.Round(ramClock, 0),
                CpuFanRpm = MathF.Round(cpuFan, 0),
                PumpFanRpm = MathF.Round(pumpFan, 0),
                DiskTemperature = MathF.Round(diskTemp, 1),
                DiskUsagePercent = MathF.Round(diskUsage, 0),
                DiskReadMbPerSec = MathF.Round(diskReadMb, 1),
                DiskWriteMbPerSec = MathF.Round(diskWriteMb, 1),
                NetDownloadKbPerSec = MathF.Round(netDownKb, 1),
                NetUploadKbPerSec = MathF.Round(netUpKb, 1),
                Timestamp = DateTime.Now
            };

            _latestMetrics = updated;
            MetricsUpdated?.Invoke(updated);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error polling hardware sensors: {ex.Message}");
        }
    }

    /// <summary>
    /// Reads the official TRCC HWINFO.exe JSON shared memory ("shareMemory_SysInfo") if available,
    /// discovered via reverse engineering of TRCC.DCUserControl.UCSystemInfo.ReadSystemInfo.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private void TryReadTrccSharedSysInfo(
        ref float cpuTemp, ref float cpuUsage, ref float cpuClock, ref float cpuPower,
        ref float gpuTemp, ref float gpuUsage, ref float gpuClock, ref float gpuPower,
        ref float cpuFan, ref float diskTemp, ref float ramClock)
    {
        try
        {
            _sysInfoMmf ??= MemoryMappedFile.OpenExisting("shareMemory_SysInfo", MemoryMappedFileRights.Read);
            using var stream = _sysInfoMmf.CreateViewStream(0, 262144, MemoryMappedFileAccess.Read);
            byte[] buf = new byte[262144];
            int read = stream.Read(buf, 0, buf.Length);
            if (read <= 0) return;

            int nullIdx = Array.IndexOf(buf, (byte)0);
            if (nullIdx <= 0) nullIdx = read;

            string raw = Encoding.UTF8.GetString(buf, 0, nullIdx);
            int braceIdx = raw.IndexOf('{');
            if (braceIdx < 0) return;

            string json = raw[braceIdx..];
            using var doc = JsonDocument.Parse(json);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Array) continue;
                string sectionName = prop.Name.ToLowerInvariant();
                bool isCpu = sectionName.Contains("cpu") || sectionName.Contains("processor");
                bool isGpu = sectionName.Contains("gpu") || sectionName.Contains("geforce") || sectionName.Contains("radeon") || sectionName.Contains("rtx") || sectionName.Contains("rx ");

                foreach (var item in prop.Value.EnumerateArray())
                {
                    string type = item.TryGetProperty("type", out var tProp) ? (tProp.GetString() ?? "") : "";
                    string name = item.TryGetProperty("name", out var nProp) ? (nProp.GetString() ?? "") : "";
                    if (!item.TryGetProperty("value", out var vProp)) continue;
                    float val = vProp.ValueKind == JsonValueKind.Number ? vProp.GetSingle() :
                                (float.TryParse(vProp.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float parsed) ? parsed : 0f);

                    if (type.Equals("temperature", StringComparison.OrdinalIgnoreCase))
                    {
                        if (isCpu && cpuTemp == 0 && val > 0) cpuTemp = val;
                        else if (isGpu && gpuTemp == 0 && val > 0) gpuTemp = val;
                        else if (name.Contains("Drive Temperature", StringComparison.OrdinalIgnoreCase) && diskTemp == 0) diskTemp = val;
                    }
                    else if (type.Equals("usage", StringComparison.OrdinalIgnoreCase))
                    {
                        if (isCpu && cpuUsage == 0 && val > 0) cpuUsage = val;
                        else if (isGpu && gpuUsage == 0 && val > 0) gpuUsage = val;
                    }
                    else if (type.Equals("clock", StringComparison.OrdinalIgnoreCase))
                    {
                        if (name.Contains("Memory Clock", StringComparison.OrdinalIgnoreCase) && ramClock == 0) ramClock = val;
                        else if (isCpu && cpuClock == 0 && val > 0) cpuClock = val;
                        else if (isGpu && gpuClock == 0 && val > 0) gpuClock = val;
                    }
                    else if (type.Equals("power", StringComparison.OrdinalIgnoreCase))
                    {
                        if (name.Contains("CPU Package Power", StringComparison.OrdinalIgnoreCase) && cpuPower == 0) cpuPower = val;
                        else if ((name.Contains("Total Graphics Power", StringComparison.OrdinalIgnoreCase) || name.Contains("GPU Power", StringComparison.OrdinalIgnoreCase)) && gpuPower == 0) gpuPower = val;
                    }
                    else if (type.Equals("fan", StringComparison.OrdinalIgnoreCase) && cpuFan == 0 && val > 0)
                    {
                        cpuFan = val;
                    }
                }
            }
        }
        catch
        {
            // shareMemory_SysInfo not open — ignore
        }
    }

    public void Dispose()
    {
        if (!_isDisposed)
        {
            _updateTimer.Dispose();
            _sysInfoMmf?.Dispose();
            try { _computer.Close(); } catch { }
            _isDisposed = true;
            GC.SuppressFinalize(this);
        }
    }

    private class UpdateVisitor : IVisitor
    {
        public void VisitComputer(IComputer computer) => computer.Traverse(this);
        public void VisitHardware(IHardware hardware)
        {
            hardware.Update();
            foreach (IHardware subHardware in hardware.SubHardware) subHardware.Accept(this);
        }
        public void VisitSensor(ISensor sensor) { }
        public void VisitParameter(IParameter parameter) { }
    }
}
