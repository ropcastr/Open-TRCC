using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using LibreHardwareMonitor.Hardware;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("WatercoolerLcd.Core.Tests")]

namespace WatercoolerLcd.Telemetry;

public sealed record SensorOption(string Id, string Label);

public sealed record SensorCatalogSnapshot(
    IReadOnlyList<SensorOption> Gpus,
    IReadOnlyList<SensorOption> Fans,
    IReadOnlyList<SensorOption> Disks);

public sealed record SensorSelectionPreferences(
    string? PreferredGpuId = null,
    string? PreferredPumpFanId = null,
    string? PreferredCpuFanId = null,
    string? PreferredDiskId = null);

public class TelemetryMonitor : IDisposable
{
    private readonly Computer _computer;
    private readonly Timer _updateTimer;
    private HardwareMetrics _latestMetrics = new();
    private bool _isDisposed;
    private int _isPolling;
    private int _pollCount;

    // Network throughput tracking
    private long _lastBytesReceived;
    private long _lastBytesSent;
    private DateTime _lastNetSampleTime = DateTime.UtcNow;

    // Win32 GetSystemTimes fallback for CPU usage without elevation
    private ulong _lastIdleTime;
    private ulong _lastKernelTime;
    private ulong _lastUserTime;
    private bool _hasPrevCpuTimes;

    // Optional official TRCC shareMemory_SysInfo bridge (2 MB)
    private MemoryMappedFile? _sysInfoMmf;
    private byte[]? _sysInfoScratchBuffer;
    private long _nextSysInfoProbeTickMs;
    private readonly object _catalogSync = new();
    private SensorCatalogSnapshot _sensorCatalog = new(
        Array.Empty<SensorOption>(),
        Array.Empty<SensorOption>(),
        Array.Empty<SensorOption>());

    public HardwareMetrics CurrentMetrics => _latestMetrics;
    public bool RequiresElevationForThermalSensors { get; private set; }
    public SensorSelectionPreferences SelectionPreferences { get; set; } = new();
    public event Action<HardwareMetrics>? MetricsUpdated;

    public SensorCatalogSnapshot GetSensorCatalog()
    {
        lock (_catalogSync)
        {
            return _sensorCatalog;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
        public ulong ToUInt64() => ((ulong)dwHighDateTime << 32) | dwLowDateTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FILETIME lpIdleTime, out FILETIME lpKernelTime, out FILETIME lpUserTime);

    private static bool IsRunningAsAdmin()
    {
        if (!OperatingSystem.IsWindows()) return false;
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

    private float PollFallbackCpuUsagePercent()
    {
        try
        {
            if (!GetSystemTimes(out var idle, out var kernel, out var user)) return 0f;
            ulong idle64 = idle.ToUInt64();
            ulong kernel64 = kernel.ToUInt64();
            ulong user64 = user.ToUInt64();

            if (!_hasPrevCpuTimes)
            {
                _lastIdleTime = idle64;
                _lastKernelTime = kernel64;
                _lastUserTime = user64;
                _hasPrevCpuTimes = true;
                return 0f;
            }

            ulong idleDiff = idle64 - _lastIdleTime;
            ulong totalDiff = (kernel64 - _lastKernelTime) + (user64 - _lastUserTime);
            _lastIdleTime = idle64;
            _lastKernelTime = kernel64;
            _lastUserTime = user64;

            if (totalDiff == 0) return 0f;
            float busy = (float)((totalDiff - idleDiff) * 100.0 / totalDiff);
            return Math.Clamp(busy, 0f, 100f);
        }
        catch
        {
            return 0f;
        }
    }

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

    private static int GetCpuTempRank(string sensorName)
    {
        if (sensorName.Contains("Tctl", StringComparison.OrdinalIgnoreCase) ||
            sensorName.Contains("Tdie", StringComparison.OrdinalIgnoreCase))
            return 4;
        if (sensorName.Contains("Package", StringComparison.OrdinalIgnoreCase))
            return 3;
        if (sensorName.Contains("Core Max", StringComparison.OrdinalIgnoreCase) ||
            sensorName.Contains("CPU", StringComparison.OrdinalIgnoreCase))
            return 2;
        return 1;
    }

    private static int GetCpuPowerRank(string sensorName)
    {
        if (sensorName.Contains("Package", StringComparison.OrdinalIgnoreCase) ||
            sensorName.Contains("PPT", StringComparison.OrdinalIgnoreCase))
            return 3;
        if (sensorName.Contains("Total", StringComparison.OrdinalIgnoreCase) ||
            sensorName.Contains("CPU", StringComparison.OrdinalIgnoreCase))
            return 2;
        if (sensorName.Contains("Core", StringComparison.OrdinalIgnoreCase))
            return 1;
        return 0;
    }

    private sealed class GpuSample
    {
        public string Id = "";
        public HardwareType Type;
        public string Name = "";
        public float Temp;
        public float HotSpot;
        public float Usage;
        public float MemUsage;
        public float Clock;
        public float Power;
        public float Fan;

        public int Score
        {
            get
            {
                int score = 0;
                bool isIntegrated =
                    Name.Contains("UHD Graphics", StringComparison.OrdinalIgnoreCase) ||
                    Name.Contains("Iris", StringComparison.OrdinalIgnoreCase) ||
                    Name.Contains("Radeon(TM) Graphics", StringComparison.OrdinalIgnoreCase) ||
                    Name.Contains("Intel(R) Graphics", StringComparison.OrdinalIgnoreCase);
                if (!isIntegrated) score += 100;
                if (Type == HardwareType.GpuNvidia) score += 50;
                else if (Type == HardwareType.GpuAmd && !isIntegrated) score += 40;
                if (Power > 5f || Temp > 0f) score += 20;
                if (Usage > 0f) score += 10;
                return score;
            }
        }
    }

    private void PollSensors(object? state)
    {
        if (_isDisposed) return;
        if (Interlocked.CompareExchange(ref _isPolling, 1, 0) != 0) return;

        float cpuTemp = 0, cpuUsage = 0, cpuClock = 0, cpuPower = 0, cpuVolt = 0;
        int bestCpuTempRank = 0;
        int bestCpuPowerRank = -1;
        float gpuTemp = 0, gpuHotSpot = 0, gpuUsage = 0, gpuMemUsage = 0, gpuClock = 0, gpuPower = 0, gpuFan = 0;
        float ramPercent = 0, ramUsed = 0, ramAvail = 0, ramTotal = 0, ramClock = 0;
        float cpuFan = 0, pumpFan = 0;
        float diskTemp = 0, diskUsage = 0, diskReadMb = 0, diskWriteMb = 0;

        try
        {
            _computer.Accept(new UpdateVisitor());

            var gpuSamples = new List<GpuSample>();
            var boardFans = new List<(string Id, string Name, float Rpm)>();
            var diskSamples = new List<(string Id, string Name, float Temp, float Usage, float ReadMb, float WriteMb)>();
            var prefs = SelectionPreferences ?? new SensorSelectionPreferences();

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
                            int rank = GetCpuTempRank(sensor.Name);
                            if (rank > bestCpuTempRank || (rank == bestCpuTempRank && val > cpuTemp))
                            {
                                bestCpuTempRank = rank;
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
                        else if (sensor.SensorType == SensorType.Power && val > 0)
                        {
                            int pRank = GetCpuPowerRank(sensor.Name);
                            if (pRank > bestCpuPowerRank || (pRank == bestCpuPowerRank && val > cpuPower))
                            {
                                bestCpuPowerRank = pRank;
                                cpuPower = val;
                            }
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
                    var sample = new GpuSample { Id = hardware.Identifier.ToString(), Type = hardware.HardwareType, Name = hardware.Name ?? "" };
                    foreach (var sensor in hardware.Sensors)
                    {
                        if (!sensor.Value.HasValue) continue;
                        float val = sensor.Value.Value;

                        if (sensor.SensorType == SensorType.Temperature && val > 0)
                        {
                            if (sensor.Name.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase))
                            {
                                sample.HotSpot = val;
                            }
                            else if (sensor.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) ||
                                     sensor.Name.Contains("GPU", StringComparison.OrdinalIgnoreCase) ||
                                     sample.Temp == 0)
                            {
                                sample.Temp = val;
                            }
                        }
                        else if (sensor.SensorType == SensorType.Load)
                        {
                            if (sensor.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) ||
                                sensor.Name.Contains("D3D 3D", StringComparison.OrdinalIgnoreCase) ||
                                (sample.Usage == 0 && !sensor.Name.Contains("Memory", StringComparison.OrdinalIgnoreCase)))
                            {
                                if (val > sample.Usage) sample.Usage = val;
                            }
                            else if (sensor.Name.Contains("Memory", StringComparison.OrdinalIgnoreCase))
                            {
                                sample.MemUsage = val;
                            }
                        }
                        else if (sensor.SensorType == SensorType.Clock &&
                                 (sensor.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) || sample.Clock == 0))
                        {
                            if (val > sample.Clock) sample.Clock = val;
                        }
                        else if (sensor.SensorType == SensorType.Power && val > 0)
                        {
                            if (val > sample.Power) sample.Power = val;
                        }
                        else if (sensor.SensorType == SensorType.Fan && val > 0)
                        {
                            if (sample.Fan == 0) sample.Fan = val;
                        }
                    }
                    gpuSamples.Add(sample);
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
                else if (hardware.HardwareType is HardwareType.Motherboard or HardwareType.Cooler or HardwareType.SuperIO)
                {
                    foreach (var sensor in hardware.Sensors)
                    {
                        if (sensor.Value.HasValue && sensor.SensorType == SensorType.Fan && sensor.Value.Value > 0)
                        {
                            boardFans.Add((sensor.Identifier.ToString(), sensor.Name ?? "", sensor.Value.Value));
                        }
                    }
                    foreach (var sub in hardware.SubHardware)
                    {
                        foreach (var sensor in sub.Sensors)
                        {
                            if (!sensor.Value.HasValue) continue;
                            float val = sensor.Value.Value;

                            if (sensor.SensorType == SensorType.Fan && val > 0)
                            {
                                boardFans.Add((sensor.Identifier.ToString(), sensor.Name ?? "", val));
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
                    if (IsVirtualLcdStorage(hardware))
                    {
                        continue;
                    }
                    float sTemp = 0, sUsage = 0, sRead = 0, sWrite = 0;
                    foreach (var sensor in hardware.Sensors)
                    {
                        if (!sensor.Value.HasValue) continue;
                        float val = sensor.Value.Value;

                        if (sensor.SensorType == SensorType.Temperature && val > 0 && sTemp == 0)
                        {
                            sTemp = val;
                        }
                        else if (sensor.SensorType == SensorType.Load && sensor.Name.Contains("Total", StringComparison.OrdinalIgnoreCase))
                        {
                            if (val > sUsage) sUsage = val;
                        }
                        else if (sensor.SensorType == SensorType.Throughput)
                        {
                            float mb = val / (1024f * 1024f);
                            if (sensor.Name.Contains("Read", StringComparison.OrdinalIgnoreCase)) sRead += mb;
                            else if (sensor.Name.Contains("Write", StringComparison.OrdinalIgnoreCase)) sWrite += mb;
                        }
                    }
                    diskSamples.Add((hardware.Identifier.ToString(), hardware.Name ?? "SSD/NVMe", sTemp, sUsage, sRead, sWrite));
                }
            }

            if (gpuSamples.Count > 0)
            {
                gpuSamples.Sort((a, b) => b.Score.CompareTo(a.Score));
                var primary = (!string.IsNullOrEmpty(prefs.PreferredGpuId)
                    ? gpuSamples.Find(g => string.Equals(g.Id, prefs.PreferredGpuId, StringComparison.OrdinalIgnoreCase))
                    : null) ?? gpuSamples[0];
                gpuTemp = primary.Temp;
                gpuHotSpot = primary.HotSpot;
                gpuUsage = primary.Usage;
                gpuMemUsage = primary.MemUsage;
                gpuClock = primary.Clock;
                gpuPower = primary.Power;
                gpuFan = primary.Fan;

                if (string.IsNullOrEmpty(prefs.PreferredGpuId))
                {
                    for (int i = 0; i < gpuSamples.Count; i++)
                    {
                        var sec = gpuSamples[i];
                        if (sec == primary) continue;
                        if (gpuTemp == 0 && sec.Temp > 0) gpuTemp = sec.Temp;
                        if (gpuHotSpot == 0 && sec.HotSpot > 0) gpuHotSpot = sec.HotSpot;
                        if (gpuUsage == 0 && sec.Usage > 0) gpuUsage = sec.Usage;
                        if (gpuClock == 0 && sec.Clock > 0) gpuClock = sec.Clock;
                        if (gpuPower == 0 && sec.Power > 0) gpuPower = sec.Power;
                    }
                }

                if (cpuTemp == 0)
                {
                    var amdSocFallback = gpuSamples.Find(g => g.Type == HardwareType.GpuAmd && g.Temp > 0);
                    if (amdSocFallback != null)
                    {
                        cpuTemp = amdSocFallback.Temp;
                    }
                }
            }

            if (boardFans.Count > 0)
            {
                if (!string.IsNullOrEmpty(prefs.PreferredPumpFanId))
                {
                    var matchPump = boardFans.Find(f => string.Equals(f.Id, prefs.PreferredPumpFanId, StringComparison.OrdinalIgnoreCase));
                    if (!string.IsNullOrEmpty(matchPump.Id)) pumpFan = matchPump.Rpm;
                }
                if (!string.IsNullOrEmpty(prefs.PreferredCpuFanId))
                {
                    var matchCpu = boardFans.Find(f => string.Equals(f.Id, prefs.PreferredCpuFanId, StringComparison.OrdinalIgnoreCase));
                    if (!string.IsNullOrEmpty(matchCpu.Id)) cpuFan = matchCpu.Rpm;
                }

                foreach (var (_, name, rpm) in boardFans)
                {
                    if (pumpFan == 0 &&
                        (name.Contains("Pump", StringComparison.OrdinalIgnoreCase) ||
                         name.Contains("AIO", StringComparison.OrdinalIgnoreCase) ||
                         name.Contains("Water", StringComparison.OrdinalIgnoreCase)))
                    {
                        pumpFan = rpm;
                    }
                    else if (cpuFan == 0 && name.Contains("CPU", StringComparison.OrdinalIgnoreCase))
                    {
                        cpuFan = rpm;
                    }
                }

                foreach (var (_, _, rpm) in boardFans)
                {
                    if (cpuFan == 0) cpuFan = rpm;
                    else if (pumpFan == 0 && Math.Abs(rpm - cpuFan) > 1f) pumpFan = rpm;
                }
            }

            if (diskSamples.Count > 0)
            {
                var chosenDisk = !string.IsNullOrEmpty(prefs.PreferredDiskId)
                    ? diskSamples.Find(d => string.Equals(d.Id, prefs.PreferredDiskId, StringComparison.OrdinalIgnoreCase))
                    : default;
                if (!string.IsNullOrEmpty(chosenDisk.Id))
                {
                    diskTemp = chosenDisk.Temp;
                    diskUsage = chosenDisk.Usage;
                    diskReadMb = chosenDisk.ReadMb;
                    diskWriteMb = chosenDisk.WriteMb;
                }
                else
                {
                    foreach (var d in diskSamples)
                    {
                        if (diskTemp == 0 && d.Temp > 0) diskTemp = d.Temp;
                        if (d.Usage > diskUsage) diskUsage = d.Usage;
                        diskReadMb += d.ReadMb;
                        diskWriteMb += d.WriteMb;
                    }
                }
            }

            var gpuOpts = new List<SensorOption>(gpuSamples.Count);
            foreach (var g in gpuSamples) gpuOpts.Add(new SensorOption(g.Id, g.Name));
            var fanOpts = new List<SensorOption>(boardFans.Count);
            foreach (var f in boardFans) fanOpts.Add(new SensorOption(f.Id, $"{f.Name} ({f.Rpm:0} RPM)"));
            var diskOpts = new List<SensorOption>(diskSamples.Count);
            foreach (var d in diskSamples) diskOpts.Add(new SensorOption(d.Id, $"{d.Name} ({d.Temp:0.#}°C)"));
            lock (_catalogSync)
            {
                _sensorCatalog = new SensorCatalogSnapshot(gpuOpts, fanOpts, diskOpts);
            }

            // Sincronização e enriquecimento via shareMemory_SysInfo (HWINFO.exe / TRCC) se ativo
            if (OperatingSystem.IsWindows())
            {
                TryReadTrccSharedSysInfo(ref cpuTemp, ref cpuUsage, ref cpuClock, ref cpuPower,
                    ref gpuTemp, ref gpuUsage, ref gpuClock, ref gpuPower, ref cpuFan, ref diskTemp, ref ramClock);
            }

            if (cpuUsage <= 0f)
            {
                float fallbackUsage = PollFallbackCpuUsagePercent();
                if (fallbackUsage > 0f) cpuUsage = fallbackUsage;
            }
            else
            {
                PollFallbackCpuUsagePercent();
            }

            _pollCount++;
            RequiresElevationForThermalSensors = _pollCount >= 2 && (cpuTemp <= 0f || cpuPower <= 0f) && !IsRunningAsAdmin();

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
        finally
        {
            Volatile.Write(ref _isPolling, 0);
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
            if (_sysInfoMmf == null)
            {
                long nowTick = Environment.TickCount64;
                if (nowTick < _nextSysInfoProbeTickMs) return;
                _nextSysInfoProbeTickMs = nowTick + 15000;
                _sysInfoMmf = MemoryMappedFile.OpenExisting("shareMemory_SysInfo", MemoryMappedFileRights.Read);
            }

            using var stream = _sysInfoMmf.CreateViewStream(0, 262144, MemoryMappedFileAccess.Read);
            _sysInfoScratchBuffer ??= new byte[262144];
            byte[] buf = _sysInfoScratchBuffer;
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
                        if ((name.Contains("CPU Package Power", StringComparison.OrdinalIgnoreCase) || (isCpu && cpuPower == 0)) && val > 0) cpuPower = val;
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

    internal static bool IsVirtualLcdStorage(string? name, string? identifier)
    {
        if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(identifier)) return false;
        return ContainsLcdVendorToken(name) || ContainsLcdVendorToken(identifier);
    }

    private static bool IsVirtualLcdStorage(IHardware hardware) =>
        hardware.HardwareType == HardwareType.Storage &&
        IsVirtualLcdStorage(hardware.Name, hardware.Identifier.ToString());

    private static bool ContainsLcdVendorToken(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        return text.Contains("USBLCD", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("USB PRC", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("USB_PRC", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("Xsail", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("Thermalright", StringComparison.OrdinalIgnoreCase);
    }

    public IReadOnlyList<string> GetProtectedVirtualStorageDevices()
    {
        var list = new List<string>();
        try
        {
            foreach (var hw in _computer.Hardware)
            {
                if (IsVirtualLcdStorage(hw))
                {
                    list.Add($"{hw.Name} ({hw.Identifier})");
                }
            }
        }
        catch { }
        return list;
    }

    private class UpdateVisitor : IVisitor
    {
        public void VisitComputer(IComputer computer) => computer.Traverse(this);
        public void VisitHardware(IHardware hardware)
        {
            if (IsVirtualLcdStorage(hardware))
            {
                return;
            }
            hardware.Update();
            foreach (IHardware subHardware in hardware.SubHardware) subHardware.Accept(this);
        }
        public void VisitSensor(ISensor sensor) { }
        public void VisitParameter(IParameter parameter) { }
    }
}
