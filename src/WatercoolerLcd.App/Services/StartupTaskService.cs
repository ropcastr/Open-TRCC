using System;
using System.Diagnostics;
using Microsoft.Win32;

namespace WatercoolerLcd.App.Services;

internal static class StartupTaskService
{
    public const string TaskName = "Open-TRCC";
    private const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";

    public static bool IsElevatedStartupTaskEnabled()
    {
        try
        {
            return RunSchtasks($"/Query /TN \"{TaskName}\"") == 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsStartupEnabled()
    {
        if (IsElevatedStartupTaskEnabled())
        {
            return true;
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
            return key?.GetValue("Open-TRCC") != null || key?.GetValue("OpenTRCC") != null;
        }
        catch
        {
            return false;
        }
    }

    public static void MigrateLegacyRunEntry(string? processPath)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
            if (key == null) return;
            if (key.GetValue("Open-TRCC") == null &&
                key.GetValue("OpenTRCC") != null &&
                !string.IsNullOrWhiteSpace(processPath))
            {
                key.SetValue("Open-TRCC", $"\"{processPath}\" --minimized");
                key.DeleteValue("OpenTRCC", false);
            }
        }
        catch { }
    }

    public static bool SetStartupEnabled(bool enabled, string? processPath, bool isAdmin)
    {
        if (!enabled)
        {
            try { RunSchtasks($"/Delete /TN \"{TaskName}\" /F"); } catch { }
            RemoveRunRegistryValues();
            return true;
        }

        if (string.IsNullOrWhiteSpace(processPath)) return false;

        if (isAdmin)
        {
            string taskRun = $"\\\"{processPath}\\\" --minimized";
            int code = RunSchtasks($"/Create /TN \"{TaskName}\" /TR \"{taskRun}\" /SC ONLOGON /RL HIGHEST /F");
            if (code == 0)
            {
                RemoveRunRegistryValues();
                return true;
            }
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
            key?.SetValue("Open-TRCC", $"\"{processPath}\" --minimized");
            key?.DeleteValue("OpenTRCC", false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void RemoveRunRegistryValues()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
            key?.DeleteValue("Open-TRCC", false);
            key?.DeleteValue("OpenTRCC", false);
        }
        catch { }
    }

    private static int RunSchtasks(string arguments)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "schtasks.exe",
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        using var proc = Process.Start(psi);
        if (proc == null) return -1;
        if (!proc.WaitForExit(4000))
        {
            try { proc.Kill(); } catch { }
            return -1;
        }
        return proc.ExitCode;
    }
}
