using System;
using System.IO;
using System.Linq;
using System.Windows;

namespace WatercoolerLcd.App;

public partial class App : System.Windows.Application
{
    private static readonly string LogFile = ResolveWritableLogPath();

    private static string ResolveWritableLogPath()
    {
        try
        {
            string localAppData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "OpenTRCC");
            Directory.CreateDirectory(localAppData);
            return Path.Combine(localAppData, "app_debug.log");
        }
        catch
        {
            return Path.Combine(AppContext.BaseDirectory, "app_debug.log");
        }
    }

    private static void SafeLog(string message, bool overwrite = false)
    {
        try
        {
            string line = $"[{DateTime.Now:O}] {message}{Environment.NewLine}";
            if (overwrite)
            {
                File.WriteAllText(LogFile, line);
            }
            else
            {
                File.AppendAllText(LogFile, line);
            }
        }
        catch
        {
            // Nunca permitir que falha de permissão de log impeça a abertura do app (ex.: Program Files).
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        SafeLog("App OnStartup called.", overwrite: true);

        AssetInitializer.EnsureAssets();

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            SafeLog($"AppDomain Exception: {args.ExceptionObject}");
        };

        DispatcherUnhandledException += (_, args) =>
        {
            SafeLog($"Dispatcher Exception: {args.Exception}");
            args.Handled = true;
        };

        try
        {
            SafeLog("Creating MainWindow...");
            var win = new MainWindow();
            MainWindow = win;

            bool startMinimized = e.Args.Any(arg =>
                string.Equals(arg, "--minimized", StringComparison.OrdinalIgnoreCase));

            if (!startMinimized)
            {
                SafeLog("Showing MainWindow...");
                win.Show();
                win.Activate();
                SafeLog("MainWindow.Show() completed.");
            }
            else
            {
                SafeLog("Started minimized to system tray (--minimized).");
            }
        }
        catch (Exception ex)
        {
            SafeLog($"Fatal exception in MainWindow creation: {ex}");
            System.Windows.MessageBox.Show(
                $"Não foi possível iniciar o OpenTRCC:\n\n{ex.Message}\n\nDetalhes gravados em:\n{LogFile}",
                "OpenTRCC — Erro na Inicialização",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        base.OnStartup(e);
    }
}
