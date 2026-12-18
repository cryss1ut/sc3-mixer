using System.Windows;

namespace Sc3Mixer;

internal static class Program
{
    internal static Application Initialize(string? preference = null)
    {
        var app = new Application();
        Localization.ApplyLanguage(preference ?? LoadPreference(Localization.FilePath));
        Appearance.Options[0].Apply();
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        { Source = new Uri("/Sc3Mixer;component/Theme.xaml", UriKind.Relative) });
        return app;
    }

    [STAThread]
    private static void Main(string[] args)
    {
        // Release the single-instance lock before starting Setup, including for tray launches.
        using var update = Run(args);
        update?.Launch();
    }

    private static StagedUpdate? Run(string[] args)
    {
        bool inTray = args.Contains(LaunchOptions.TrayArgument, StringComparer.OrdinalIgnoreCase);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Sc3Mixer.Fifine.Show.1");
        using var mutex = new Mutex(true, @"Local\Sc3Mixer.Fifine.1", out bool first);
        if (!first)
        {
            if (!inTray) show.Set();
            return null;
        }
        var app = Initialize();
        Appearance.Load(Appearance.FilePath).Apply();
        try
        {
            var library = ProfileStore.Load(ProfileStore.FilePath, out bool firstRun);
            var window = new MainWindow(library, LaunchOptions.Load().CloseToTray, firstRun);
            app.MainWindow = window;
            window.WatchUpdates();
            _ = Task.Run(() => StagedUpdate.CleanOld(StagedUpdate.Root));
            app.SessionEnding += (_, _) => window.AllowExit();
            var listener = ThreadPool.RegisterWaitForSingleObject(show, (_, _) =>
                window.Dispatcher.InvokeAsync(window.Restore), null, Timeout.Infinite, false);
            try
            {
                // Create the HWND for hotkeys and USB startup without showing a window at login.
                if (inTray) new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
                else window.Show();
                app.Run();
                return window.PendingUpdate;
            }
            finally { listener.Unregister(null); }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            MessageBox.Show(Tr("ProfileUnavailable", ex.Message, ProfileStore.FilePath),
                "SC3 Mixer", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
    }
}
