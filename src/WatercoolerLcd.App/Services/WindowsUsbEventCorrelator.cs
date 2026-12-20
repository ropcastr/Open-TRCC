using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using WatercoolerLcd.Core;

namespace WatercoolerLcd.App.Services;

internal static class WindowsUsbEventCorrelator
{
    private static readonly string[] WatchedMonitorProcesses =
    {
        "TRCC", "USBLCD", "HWiNFO64", "HWiNFO32", "MSI.CentralServer", "MSICenter",
        "MysticLight", "LEDKeeper2", "AIDA64", "aida64", "iCUE", "L-Connect",
        "NZXT CAM", "HWMonitor", "CrystalDiskInfo", "FanControl", "ArmouryCrate"
    };

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    private static long _lastCaptureTickMs;

    public static void CaptureDisconnectContextAsync(
        string triggerReason,
        float cpuTemp,
        float cpuWatts,
        float gpuTemp,
        float gpuWatts)
    {
        long now = Environment.TickCount64;
        long prev = Interlocked.Read(ref _lastCaptureTickMs);
        if (now - prev < 6000) return;
        if (Interlocked.CompareExchange(ref _lastCaptureTickMs, now, prev) != prev) return;

        _ = Task.Run(async () =>
        {
            try
            {
                string fgName = GetForegroundProcessName();
                string conflicts = GetRunningWatchedProcesses();
                UsbDiagnosticLogger.Log(
                    "CONTEXT",
                    $"Trigger={triggerReason} | CPU={cpuTemp:0.#}C/{cpuWatts:0.#}W | GPU={gpuTemp:0.#}C/{gpuWatts:0.#}W | FG={fgName} | WatchedProcs=[{conflicts}]");

                // Aguarda o Windows gravar os eventos PnP/USB no Log de Sistema
                await Task.Delay(1500);

                string sysEvents = QueryRecentWindowsUsbSystemEvents();
                if (!string.IsNullOrWhiteSpace(sysEvents))
                {
                    UsbDiagnosticLogger.Log("WIN_EVTLOG", Environment.NewLine + sysEvents);
                }
                else
                {
                    UsbDiagnosticLogger.Log("WIN_EVTLOG", "(Nenhum evento Kernel-PnP/USBXHCI/USBSTOR recente encontrado nos ultimos 25s)");
                }
            }
            catch (Exception ex)
            {
                UsbDiagnosticLogger.Log("WIN_EVTLOG", $"Falha ao consultar wevtutil: {ex.Message}");
            }
        });
    }

    private static string GetForegroundProcessName()
    {
        try
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return "none";
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0) return "none";
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch
        {
            return "unknown";
        }
    }

    private static string GetRunningWatchedProcesses()
    {
        var found = new List<string>();
        foreach (string procName in WatchedMonitorProcesses)
        {
            try
            {
                var list = Process.GetProcessesByName(procName);
                if (list.Length > 0)
                {
                    found.Add(list.Length > 1 ? $"{procName}x{list.Length}" : procName);
                }
            }
            catch { }
        }
        return found.Count > 0 ? string.Join(", ", found) : "none";
    }

    private static string QueryRecentWindowsUsbSystemEvents()
    {
        const string query =
            "*[System[(Provider[@Name='Microsoft-Windows-Kernel-PnP' or @Name='USBXHCI' or @Name='USBHUB3' or @Name='USBSTOR' or @Name='disk' or @Name='Microsoft-Windows-DriverFrameworks-UserMode']) and TimeCreated[timediff(@SystemTime) <= 25000]]]";

        var psi = new ProcessStartInfo
        {
            FileName = "wevtutil.exe",
            Arguments = $"qe System /q:\"{query}\" /f:text /c:8 /rd:true",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8
        };

        using var proc = Process.Start(psi);
        if (proc == null) return string.Empty;

        string output = proc.StandardOutput.ReadToEnd();
        if (!proc.WaitForExit(4000))
        {
            try { proc.Kill(); } catch { }
        }

        if (string.IsNullOrWhiteSpace(output)) return string.Empty;

        // Compacta linhas vazias extras para manter o log legível
        var sb = new StringBuilder();
        foreach (string rawLine in output.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
        {
            string trimmed = rawLine.Trim();
            if (trimmed.Length == 0) continue;
            sb.Append("    ").AppendLine(trimmed);
            if (sb.Length > 6000)
            {
                sb.AppendLine("    ...(truncado)");
                break;
            }
        }
        return sb.ToString().TrimEnd();
    }
}
