using Microsoft.UI.Xaml;
using Microsoft.Windows.ApplicationModel.WindowsAppRuntime;

namespace DUMB;

public partial class App : Application
{
    private Window? _window;

    static App()
    {
        // Initialize Windows App SDK bootstrapper for unpackaged apps
        // This must happen before any Windows App SDK APIs are called
        try
        {
            var initResult = DeploymentManager.Initialize();
            if (initResult.Status != DeploymentStatus.Ok)
            {
                System.Diagnostics.Debug.WriteLine($"Windows App SDK initialization failed: {initResult.Status}");
            }
        }
        catch (System.Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Exception during Windows App SDK initialization: {ex.Message}");
            System.Diagnostics.Debug.WriteLine($"Stack trace: {ex.StackTrace}");
        }
    }

    public App()
    {
        this.InitializeComponent();
    }

    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        try
        {
            _window = new MainWindow();
            _window.Activate();
        }
        catch (System.Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Exception creating window: {ex.Message}");
            System.Diagnostics.Debug.WriteLine($"Stack trace: {ex.StackTrace}");
        }
    }
}