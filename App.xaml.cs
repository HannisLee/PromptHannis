using Microsoft.UI.Xaml;

namespace PromptHannis;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        if (!System.Array.Exists(System.Environment.GetCommandLineArgs(), a => a == LoginStartup.Argument)
            || _window.AppWindow.IsShownInSwitchers)
            _window.Activate();
    }
}
