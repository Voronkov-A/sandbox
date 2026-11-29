using Avalonia;
using Avalonia.iOS;
using Foundation;

namespace Albuminator.IOS;

[Register("AppDelegate")]
public sealed class AppDelegate : AvaloniaAppDelegate<App>
{
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        App.PauseExitRequested += () => Environment.Exit(0); // Explicit user-requested exit, after durable pause completes.
        return base.CustomizeAppBuilder(builder).WithInterFont().LogToTrace();
    }
}
