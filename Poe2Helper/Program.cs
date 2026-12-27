using System.Windows;
using Velopack;

namespace Poe2Helper;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // Vor Velopack, sonst installiert der Server ein geladenes Update und beendet dabei die laufende App
        if (args is [Assistant.AssistantServer.Argument, .. var files])
        {
            Assistant.AssistantServer.Run(files.FirstOrDefault());
            return;
        }

        // Muss vor dem Rest laufen, bei Installation und Update endet die App hier.
        // Geladene Updates installiert UpdateOverlay, Velopack würde dabei ein eigenes Fenster zeigen.
        var isFirstRun = false;
        VelopackApp.Build().SetAutoApplyOnStartup(false).OnFirstRun(_ => isFirstRun = true).OnBeforeUninstallFastCallback(_ => Autostart.IsEnabled = false).Run();

        using var mutex = new Mutex(true, @"Local\Poe2Helper", out var isFirstInstance);
        using var secondStart = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Poe2Helper.SecondStart");
        if (!isFirstInstance)
        {
            secondStart.Set();
            return;
        }

        System.Windows.Forms.Application.EnableVisualStyles();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true;
            Survive(e.Exception);
        };
        System.Windows.Forms.Application.ThreadException += (_, e) => Survive(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ErrorLog.Write(e.ExceptionObject);

        app.Resources.MergedDictionaries.Add(
            new ResourceDictionary { Source = new Uri("pack://application:,,,/Poe2Helper;component/Theme.xaml") });
        var updates = new AppUpdates(app.Shutdown);
        TrayApplication? tray = null;
        // Die Version, für deren Installation die App gerade neu gestartet ist
        var installed = args is [AppUpdates.InstalledArgument, var version] ? version : null;
        app.Dispatcher.BeginInvoke(Start);
        app.Run();
        tray?.Dispose();

        async void Start()
        {
            UpdateOverlay? overlay = null;
            try
            {
                overlay = isFirstRun ? null : new UpdateOverlay(updates);
                // Ein gefundenes Update kommt immer vor der App
                if (overlay is not null && await overlay.UpdateAsync(installed))
                    return;
            }
            // An der Anzeige darf der Start nicht scheitern
            catch (Exception e)
            {
                ErrorLog.Write(e);
            }

            try
            {
                tray = new TrayApplication(updates, app.Shutdown);
            }
            catch (Exception e)
            {
                ErrorLog.Write(e);
                app.Shutdown();
                return;
            }
            // Die App hat nur ein Tray-Symbol, ohne Fenster sieht ein Start wie ein Fehler aus
            ThreadPool.RegisterWaitForSingleObject(
                secondStart, (_, _) => app.Dispatcher.BeginInvoke(tray.ShowSettings), null, Timeout.Infinite, executeOnlyOnce: false);
            if (isFirstRun)
                tray.ShowSettings();
            tray.PrepareWindows();
            if (overlay is not null)
                await overlay.FinishAsync();
            tray.AllowStartHint();
            if (isFirstRun && updates.IsAvailable)
                await updates.CheckAsync();
        }

        // Ein einzelner Fehler beendet die App nicht, ein ständig wiederkehrender schon
        void Survive(Exception error)
        {
            ErrorLog.Write(error);
            if (ErrorLog.IsRepeating())
                app.Shutdown();
        }
    }
}
