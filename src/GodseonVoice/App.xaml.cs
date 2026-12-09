using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using GodseonVoice.Models;
using GodseonVoice.Services;
using GodseonVoice.ViewModels;

using GodseonVoice.Infrastructure;

namespace GodseonVoice;

public partial class App : Application
{
    private static Mutex? _singleInstance;

    public static new App Current => (App)Application.Current;

    public SettingsService SettingsService { get; } = new();
    public ThemeService Theme { get; } = new();
    public AppSettings Settings { get; private set; } = AppSettings.CreateDefault();

    private AudioDeviceService? _devices;
    private AudioSessionService? _sessions;
    private AudioEngine? _engine;
    private VbCableService? _vbCable;
    private HotkeyService? _hotkeys;
    private TrayService? _tray;
    private MainViewModel? _viewModel;
    private Views.MainWindow? _mainWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 두 인스턴스가 같은 장치를 잡으면 오디오가 깨지므로 하나만 실행한다.
        _singleInstance = new Mutex(true, @"Local\GodseonVoiceSingleInstance", out var isFirst);
        if (!isFirst)
        {
            MessageBox.Show(Loc.T("Str.App.AlreadyRunning"),
                Loc.T("Str.App.Title"), MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        DispatcherUnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            LogError("처리되지 않은 예외", args.ExceptionObject as Exception);

        Settings = SettingsService.Load();
        LocalizationService.Instance.Initialize(Settings.Culture);
        Settings.Culture = LocalizationService.Instance.CurrentCulture;
        Theme.Initialize(Settings);

        _devices = new AudioDeviceService();
        _sessions = new AudioSessionService(_devices);
        _engine = new AudioEngine(_devices);
        _vbCable = new VbCableService(_devices);
        _hotkeys = new HotkeyService();
        _tray = new TrayService();

        _mainWindow = new Views.MainWindow();
        MainWindow = _mainWindow;

        _viewModel = new MainViewModel(Settings, Theme, _devices, _sessions, _engine, _vbCable, _hotkeys, _tray);
        _mainWindow.Bind(_viewModel);

        _viewModel.ExitRequested += (_, _) => ShutdownApp();

        _tray.Initialize();
        _tray.OpenRequested += (_, _) => _mainWindow.RestoreFromTray();
        _tray.MuteToggleRequested += (_, _) => _viewModel.ToggleMuteCommand.Execute(null);
        _tray.PresetRequested += (_, id) => _viewModel.ApplyPresetById(id);
        _tray.ExitRequested += (_, _) => ShutdownApp();

        Theme.Changed += (_, _) => _viewModel.Settings.NotifyThemeChanged();

        var launchedAtStartup = e.Args.Contains(StartupService.MinimizedArgument, StringComparer.OrdinalIgnoreCase)
                                || PackageIdentity.WasLaunchedByStartupTask;
        var startMinimized = Settings.StartMinimized && launchedAtStartup;
        if (!startMinimized) _mainWindow.Show();
        else _mainWindow.HideToTray();

        _viewModel.Startup();
    }

    private void ShutdownApp()
    {
        if (_mainWindow is not null) _mainWindow.AllowClose = true;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _viewModel?.Dispose();
            _hotkeys?.Dispose();
            _engine?.Dispose();
            _devices?.Dispose();
            _tray?.Dispose();
            Theme.Shutdown();
            SettingsService.Save(Settings);
        }
        catch (Exception ex)
        {
            LogError("종료 처리 중 예외", ex);
        }
        finally
        {
            _singleInstance?.Dispose();
        }
        base.OnExit(e);
    }

    public void SaveSettings() => SettingsService.Save(Settings);

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogError("UI 스레드 예외", e.Exception);
        MessageBox.Show(
            Loc.T("Str.App.UnexpectedError", e.Exception.Message),
            Loc.T("Str.App.Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }

    /// <summary>%APPDATA%\GodseonVoice\log.txt 에 한 줄 추가한다. 실패해도 앱 동작을 막지 않는다.</summary>
    public static void LogError(string message, Exception? ex = null)
    {
        var line = new StringBuilder()
            .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"))
            .Append("  ")
            .Append(message);
        if (ex is not null) line.Append("  |  ").Append(ex.GetType().Name).Append(": ").Append(ex.Message);

        System.Diagnostics.Debug.WriteLine(line.ToString());
        try
        {
            Directory.CreateDirectory(SettingsService.Folder);
            File.AppendAllText(Path.Combine(SettingsService.Folder, "log.txt"), line.AppendLine().ToString());
        }
        catch { /* 로깅 실패는 무시 */ }
    }
}
