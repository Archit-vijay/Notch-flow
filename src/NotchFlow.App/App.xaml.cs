using System.IO;
using System.Windows;
using NotchFlow.App.ViewModels;
using NotchFlow.App.Views;
using NotchFlow.Services.AI;
using NotchFlow.Services.Audio;
using NotchFlow.Services.Media;
using Wpf.Ui.Appearance;

namespace NotchFlow.App;

public partial class App : Application
{
    private static readonly string LogDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NotchFlow", "Logs");

    private NotchWindow? _notchWindow;
    private NotchViewModel? _notchVm;
    private SystemMediaBridge? _gsmtc;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Directory.CreateDirectory(LogDir);

        AppDomain.CurrentDomain.UnhandledException += (s, args) =>
        {
            try { File.WriteAllText(Path.Combine(LogDir, "startup_error.log"), args.ExceptionObject?.ToString()); } catch { }
        };

        DispatcherUnhandledException += (s, args) =>
        {
            try { File.WriteAllText(Path.Combine(LogDir, "dispatcher_error.log"), args.Exception.ToString()); } catch { }
            args.Handled = true;
        };

        try
        {
            ApplicationThemeManager.Apply(ApplicationTheme.Dark);

            _gsmtc = new SystemMediaBridge();
            var launcher     = new PlatformLauncherService();
            var audioService = new SystemAudioService();
            var aiService    = new AiAssistantService();
            var mediaVm      = new MediaViewModel(_gsmtc, launcher);
            _notchVm         = new NotchViewModel(mediaVm, audioService, aiService);

            _notchWindow = new NotchWindow(_notchVm);
            _notchWindow.Show();

            // Start event-driven OS GSMTC detection for Spotify Desktop / YouTube / YT Music
            _ = _gsmtc.InitializeAsync();

            File.WriteAllText(Path.Combine(LogDir, "startup_success.log"), $"Window shown at {DateTime.Now}\n");
        }
        catch (Exception ex)
        {
            try { File.WriteAllText(Path.Combine(LogDir, "startup_catch.log"), ex.ToString()); } catch { }
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _gsmtc?.Dispose();
        _notchVm?.Dispose();
        base.OnExit(e);
    }
}
