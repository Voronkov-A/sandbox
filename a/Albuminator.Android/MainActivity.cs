using Android.App;
using Android.Content.PM;
using Avalonia;
using Avalonia.Android;
using Android.OS;

namespace Albuminator.Android;

[Activity(
    Label = "Albuminator",
    Theme = "@style/AlbuminatorTheme",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public sealed class MainActivity : AvaloniaMainActivity<App>
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        App.PauseExitRequested += ExitAfterPause;
    }
    private void ExitAfterPause() => RunOnUiThread(FinishAndRemoveTask);
    protected override void OnDestroy()
    {
        App.PauseExitRequested -= ExitAfterPause;
        base.OnDestroy();
    }
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) =>
        base.CustomizeAppBuilder(builder).WithInterFont().LogToTrace();
}
