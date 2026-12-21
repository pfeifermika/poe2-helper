using System.Windows;
using Velopack;

namespace Poe2Helper;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // Muss zuerst laufen, bei Installation und Update endet die App hier
        VelopackApp.Build().OnBeforeUninstallFastCallback(_ => Autostart.IsEnabled = false).Run();

        if (args is [Assistant.AssistantServer.Argument, .. var files])
        {
            Assistant.AssistantServer.Run(files.FirstOrDefault());
            return;
        }

        using var mutex = new Mutex(true, @"Local\Poe2Helper", out var isFirstInstance);
        if (!isFirstInstance)
            return;

        System.Windows.Forms.Application.EnableVisualStyles();
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(
            new ResourceDictionary { Source = new Uri("pack://application:,,,/Poe2Helper;component/Theme.xaml") });
        using var tray = new TrayApplication(app.Shutdown);
        if (args is [AppUpdates.InstalledArgument, var version])
            tray.ShowInstalled(version);
        app.Run();
    }
}
