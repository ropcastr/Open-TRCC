using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace WatercoolerLcd.Core;

public static class UsbDiagnosticLogger
{
    private const long MaxLogBytes = 4L * 1024L * 1024L;
    private static readonly object Sync = new();

    public static string LogDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Open-TRCC");

    public static string LogFilePath => Path.Combine(LogDirectory, "usb_diagnostics.log");

    public static void EnsureInitialized()
    {
        lock (Sync)
        {
            try
            {
                Directory.CreateDirectory(LogDirectory);
                if (!File.Exists(LogFilePath))
                {
                    File.WriteAllText(
                        LogFilePath,
                        $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [INIT] Open-TRCC USB Diagnostic Log initialized.{Environment.NewLine}",
                        Encoding.UTF8);
                }
            }
            catch { }
        }
    }

    public static void Log(string category, string message)
    {
        string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{category}] {message}{Environment.NewLine}";
        lock (Sync)
        {
            try
            {
                Directory.CreateDirectory(LogDirectory);
                if (File.Exists(LogFilePath))
                {
                    var info = new FileInfo(LogFilePath);
                    if (info.Length >= MaxLogBytes)
                    {
                        string prevPath = Path.Combine(LogDirectory, "usb_diagnostics.prev.log");
                        File.Move(LogFilePath, prevPath, overwrite: true);
                    }
                }
                File.AppendAllText(LogFilePath, line, Encoding.UTF8);
            }
            catch { }
        }
    }

    public static string[] ReadRecentLines(int maxLines = 80)
    {
        lock (Sync)
        {
            try
            {
                if (!File.Exists(LogFilePath)) return Array.Empty<string>();
                var all = File.ReadAllLines(LogFilePath, Encoding.UTF8);
                if (all.Length <= maxLines) return all;
                var slice = new string[maxLines];
                Array.Copy(all, all.Length - maxLines, slice, 0, maxLines);
                return slice;
            }
            catch
            {
                return Array.Empty<string>();
            }
        }
    }
}
