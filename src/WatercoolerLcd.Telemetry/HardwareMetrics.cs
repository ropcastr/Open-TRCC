using System;

namespace WatercoolerLcd.Telemetry;

public record HardwareMetrics
{
    // CPU
    public float CpuTemperature { get; init; } = 0f;
    public float CpuUsage { get; init; } = 0f;
    public float CpuClockMhz { get; init; } = 0f;
    public float CpuPowerWatts { get; init; } = 0f;
    public float CpuVoltage { get; init; } = 0f;

    // GPU
    public float GpuTemperature { get; init; } = 0f;
    public float GpuHotSpotTemperature { get; init; } = 0f;
    public float GpuUsage { get; init; } = 0f;
    public float GpuMemoryUsage { get; init; } = 0f;
    public float GpuClockMhz { get; init; } = 0f;
    public float GpuPowerWatts { get; init; } = 0f;
    public float GpuFanRpm { get; init; } = 0f;

    // Memory (RAM)
    public float RamUsagePercent { get; init; } = 0f;
    public float RamUsedGb { get; init; } = 0f;
    public float RamAvailableGb { get; init; } = 0f;
    public float RamTotalGb { get; init; } = 0f;
    public float RamClockMhz { get; init; } = 0f;

    // Cooling / Fans / Pump
    public float CpuFanRpm { get; init; } = 0f;
    public float PumpFanRpm { get; init; } = 0f;

    // Storage (NVMe / SSD)
    public float DiskTemperature { get; init; } = 0f;
    public float DiskUsagePercent { get; init; } = 0f;
    public float DiskReadMbPerSec { get; init; } = 0f;
    public float DiskWriteMbPerSec { get; init; } = 0f;

    // Network
    public float NetDownloadKbPerSec { get; init; } = 0f;
    public float NetUploadKbPerSec { get; init; } = 0f;

    public DateTime Timestamp { get; init; } = DateTime.Now;
}
