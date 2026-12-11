using System.Windows;

namespace Screenshot;

public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\SnipByJin.SingleInstance";

    private Mutex? _singleInstance;
    private TrayIcon? _tray;
    private MainWindow? _main;
    private PrintScreenHook? _printScreenHook;
    private bool _isExiting;
    private bool _trayHintShown;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        bool silentStart = StartupManager.IsLaunchedAtStartup(e.Args);

        // Only one instance (one tray icon) at a time.
        _singleInstance = new Mutex(true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            _singleInstance.Dispose();
            _singleInstance = null;
            if (!silentStart)
            {
                MessageBox.Show(L10n.AlreadyRunningMessage, "Capture Everything",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            Shutdown();
            return;
        }

        _tray = new TrayIcon();
        _main = new MainWindow();

        using (var windowIcon = IconFactory.CreateAppIcon(32))
            _main.Icon = IconFactory.ToImageSource(windowIcon);

        _tray.CaptureRequested += async (_, _) => await _main.CaptureAsync();
        _tray.VideoToggleRequested += async (_, _) => await _main.ToggleVideoRecordingAsync();
        _tray.RecordToggleRequested += async (_, _) => await _main.ToggleRecordingAsync();
        _tray.OpenRequested += (_, _) => _main.ShowFromTray();
        _tray.SettingsRequested += (_, _) => _main.OpenSettings();
        _tray.ExitRequested += (_, _) => ExitApp();
        _main.RecordingStateChanged += (_, recording) => _tray.SetRecording(recording);
        _main.VideoRecordingStateChanged += (_, recording) => _tray.SetVideoRecording(recording);

        _printScreenHook = new PrintScreenHook();
        _printScreenHook.PrintScreenPressed += (_, _) =>
        {
            Dispatcher.InvokeAsync(async () =>
            {
                if (_main != null)
                    await _main.CaptureAsync();
            });
        };
        _printScreenHook.SetEnabled(L10n.UsePrintScreenKey);
        L10n.PrintScreenKeyChanged += (_, _) => _printScreenHook?.SetEnabled(L10n.UsePrintScreenKey);

        // Closing the window hides it to the tray instead of quitting.
        _main.Closing += (_, args) =>
        {
            if (_isExiting) return;
            args.Cancel = true;
            _main.Hide();
            if (!_trayHintShown)
            {
                _trayHintShown = true;
                _tray.ShowBalloon(L10n.TrayStillRunningTitle, L10n.TrayStillRunningText);
            }
        };

        // When launched at Windows sign-in, stay quietly in the system tray
        // so Print Screen and tray capture are immediately ready without a popup window.
        if (!silentStart)
            _main.Show();

        // Silently check for updates in the background and show a subtle dot on Settings if an update is available.
        _ = CheckForUpdatesSilentlyAsync();
    }

    private async Task CheckForUpdatesSilentlyAsync()
    {
        try
        {
            await Task.Delay(2500);
            IntPtr hwnd = _main != null ? new System.Windows.Interop.WindowInteropHelper(_main).Handle : IntPtr.Zero;
            var result = await UpdateManager.CheckForUpdatesAsync(hwnd);
            if (result.State == UpdateState.UpdateAvailable)
            {
                await Dispatcher.InvokeAsync(() => _main?.SetUpdateAvailable(true));
            }
        }
        catch
        {
            // Ignore transient background update check errors.
        }
    }

    private async void ExitApp()
    {
        if (_main != null && !await _main.ConfirmExitWhileRecordingAsync()) return;
        _isExiting = true;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _printScreenHook?.Dispose();
        _main?.DisposeRecorder();
        _tray?.Dispose();
        if (_singleInstance != null)
        {
            _singleInstance.ReleaseMutex();
            _singleInstance.Dispose();
        }
        base.OnExit(e);
    }
}
