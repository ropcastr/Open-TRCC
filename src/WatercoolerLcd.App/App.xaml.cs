using System;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Windows;

namespace WatercoolerLcd.App;

public partial class App : System.Windows.Application
{
    private static readonly string LogFile = ResolveWritableLogPath();
    private const string InstanceMutexName = "Local\\OpenTRCC-9F82C10E-6F3C-4E7B-8A4D-3D19EF4A7B82";
    private const string ActivateEventName = "Local\\OpenTRCC_ActivateWindow_9F82C10E";
    private static Mutex? _instanceMutex;
    private static EventWaitHandle? _activateEvent;
    private static RegisteredWaitHandle? _activateWaitRegistration;
    private static bool _ownsInstanceMutex;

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

    private static Mutex CreateSharedSessionMutex()
    {
        try
        {
            var security = new MutexSecurity();
            security.AddAccessRule(new MutexAccessRule(
                new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
                MutexRights.Modify | MutexRights.Synchronize,
                AccessControlType.Allow));
            return MutexAcl.Create(initiallyOwned: false, InstanceMutexName, out _, security);
        }
        catch
        {
            return new Mutex(initiallyOwned: false, InstanceMutexName);
        }
    }

    private static EventWaitHandle CreateSharedSessionActivateEvent()
    {
        try
        {
            var security = new EventWaitHandleSecurity();
            security.AddAccessRule(new EventWaitHandleAccessRule(
                new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
                EventWaitHandleRights.Modify | EventWaitHandleRights.Synchronize,
                AccessControlType.Allow));
            return EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, ActivateEventName, out _, security);
        }
        catch
        {
            return new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        bool offlinePreview = e.Args.Any(arg =>
            string.Equals(arg, "--offline-preview", StringComparison.OrdinalIgnoreCase));
        bool directScsi = e.Args.Any(arg =>
            string.Equals(arg, "--direct-scsi", StringComparison.OrdinalIgnoreCase));
        bool startMinimized = e.Args.Any(arg =>
            string.Equals(arg, "--minimized", StringComparison.OrdinalIgnoreCase));

        _activateEvent = CreateSharedSessionActivateEvent();
        _instanceMutex = CreateSharedSessionMutex();

        try
        {
            _ownsInstanceMutex = _instanceMutex.WaitOne(
                directScsi ? TimeSpan.FromMilliseconds(3500) : TimeSpan.Zero,
                exitContext: false);
        }
        catch (AbandonedMutexException)
        {
            _ownsInstanceMutex = true;
        }

        if (!_ownsInstanceMutex)
        {
            SafeLog("Another Open-TRCC instance is already running; signaling existing window and exiting.");
            if (!startMinimized)
            {
                try { _activateEvent?.Set(); } catch { }
            }
            _activateEvent?.Dispose();
            _activateEvent = null;
            _instanceMutex?.Dispose();
            _instanceMutex = null;
            Shutdown(0);
            return;
        }

        _activateWaitRegistration = ThreadPool.RegisterWaitForSingleObject(
            _activateEvent,
            static (state, timedOut) =>
            {
                if (state is App app)
                {
                    _ = app.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (app.MainWindow is MainWindow mainWin)
                        {
                            mainWin.ShowAndRestore();
                        }
                    }));
                }
            },
            this,
            Timeout.Infinite,
            executeOnlyOnce: false);

        SessionEnding += (_, _) =>
        {
            if (MainWindow is MainWindow mainWin)
            {
                mainWin.PrepareForWindowsSessionEnding();
            }
        };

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
            var win = new MainWindow(offlinePreview, directScsi, startMinimized);
            MainWindow = win;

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

    internal static void ReleaseInstanceMutexForElevatedRestart()
    {
        if (!_ownsInstanceMutex || _instanceMutex == null) return;
        try { _instanceMutex.ReleaseMutex(); } catch { }
        _ownsInstanceMutex = false;
    }

    internal static void ReacquireInstanceMutexAfterFailedRestart()
    {
        if (_instanceMutex == null || _ownsInstanceMutex) return;
        try { _ownsInstanceMutex = _instanceMutex.WaitOne(0); } catch { }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _activateWaitRegistration?.Unregister(null); } catch { }
        _activateWaitRegistration = null;
        _activateEvent?.Dispose();
        _activateEvent = null;

        if (_ownsInstanceMutex)
        {
            try { _instanceMutex?.ReleaseMutex(); } catch { }
            _ownsInstanceMutex = false;
        }
        _instanceMutex?.Dispose();
        _instanceMutex = null;
        base.OnExit(e);
    }
}
