using System.Windows;

namespace KOpt.Desktop;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (HagsElevationHelper.IsInvocation(e.Args))
        {
            Shutdown(HagsElevationHelper.Run(e.Args));
            return;
        }
        if (DiagTrackElevationHelper.IsInvocation(e.Args))
        {
            Shutdown(DiagTrackElevationHelper.Run(e.Args));
            return;
        }
        if (RegistryTweakElevationHelper.IsInvocation(e.Args))
        {
            Shutdown(RegistryTweakElevationHelper.Run(e.Args));
            return;
        }

        var mainWindow = new MainWindow();
        MainWindow = mainWindow;
        mainWindow.Show();
    }
}
