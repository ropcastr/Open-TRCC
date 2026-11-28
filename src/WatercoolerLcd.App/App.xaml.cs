using System;
using System.IO;
using System.Linq;
using System.Windows;

namespace WatercoolerLcd.App;

public partial class App : System.Windows.Application
{
    private static readonly string LogFile = ResolveWritableLogPath();

    private static string GetUserDataDirectory() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Open-TRCC");

    private static void MigrateLegacyUserData(string targetDirectory)
    {
        string legacyDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OpenTRCC");

        if (!Directory.Exists(legacyDirectory)) return;

        try
        {
            if (!Directory.Exists(targetDirectory))
            {
                Directory.Move(legacyDirectory, targetDirectory);
                return;
            }

            foreach (string sourcePath in Directory.EnumerateFiles(legacyDirectory, "*", SearchOption.AllDirectories))
            {
                try
                {
                    string relativePath = Path.GetRelativePath(legacyDirectory, sourcePath);
                    string destinationPath = Path.Combine(targetDirectory, relativePath);
                    if (File.Exists(destinationPath)) continue;

                    Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
                    File.Copy(sourcePath, destinationPath);
                }
                catch
                {
                    // Um arquivo legado ocupado não deve impedir a inicialização do aplicativo.
                }
            }
        }
        catch
        {
            // A migração é best-effort; o caminho novo continua sendo a origem dos dados daqui em diante.
        }
    }

    private static string ResolveWritableLogPath()
    {
        try
        {
            string localAppData = GetUserDataDirectory();
            MigrateLegacyUserData(localAppData);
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
        SetLanguage(LoadSavedLanguage());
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
            bool offlinePreview = e.Args.Any(arg =>
                string.Equals(arg, "--offline-preview", StringComparison.OrdinalIgnoreCase));
            bool directScsi = e.Args.Any(arg =>
                string.Equals(arg, "--direct-scsi", StringComparison.OrdinalIgnoreCase));
            var win = new MainWindow(offlinePreview, directScsi);
            MainWindow = win;

            bool startMinimized = e.Args.Any(arg =>
                string.Equals(arg, "--minimized", StringComparison.OrdinalIgnoreCase));

            if (!startMinimized)
            {
                SafeLog(offlinePreview
                    ? "Showing MainWindow in offline preview mode; USB driver will not start."
                    : "Showing MainWindow...");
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
                $"{Translate("Não foi possível iniciar o Open-TRCC:")}\n\n{ex.Message}\n\n{Translate("Detalhes gravados em:")}\n{LogFile}",
                Translate("Open-TRCC — Erro na Inicialização"),
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        base.OnStartup(e);
    }
}
