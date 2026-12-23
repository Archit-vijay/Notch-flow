using System.IO;
using System.Windows;
using NotchFlow.App.ViewModels;
using NotchFlow.App.Views;
using NotchFlow.Services.AI;
using NotchFlow.Services.Audio;
using NotchFlow.Services.Media;
using NotchFlow.Services.Notifications;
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
    private SystemNotificationService? _notifications;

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
            _notifications = new SystemNotificationService();
            var launcher     = new PlatformLauncherService();
            var audioService = new SystemAudioService();
            var aiService    = new AiAssistantService();
            var mediaVm      = new MediaViewModel(_gsmtc, launcher);
            var notifVm      = new NotificationViewModel(_notifications);
            var callCheckVm  = new CallCheckViewModel(audioService);
            _notchVm         = new NotchViewModel(mediaVm, notifVm, callCheckVm, audioService, aiService);

            _notchWindow = new NotchWindow(_notchVm);
            _notchWindow.Show();

            // Start event-driven OS GSMTC detection & Windows notification listener
            _ = _gsmtc.InitializeAsync();
            _ = _notifications.InitializeAsync();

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
        _notifications?.Dispose();
        _notchVm?.Dispose();
        base.OnExit(e);
    }
}
