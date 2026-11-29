using Albuminator.Views;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Albuminator.Services;
using Albuminator.Services.Processes;
using Albuminator.ViewModels;

namespace Albuminator;

public partial class App : Application
{
    public static event Action? PauseExitRequested;
    public void RequestPauseExit()
    {
        if (ApplicationLifetime is IControlledApplicationLifetime controlled) controlled.Shutdown();
        else PauseExitRequested?.Invoke();
    }
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        var view = new MainView(new NewAlbumViewModel(new AlbumCreator(), ProcessRegistry.ForCurrentUser()));
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow(view);
        else if (ApplicationLifetime is ISingleViewApplicationLifetime singleView)
            singleView.MainView = view;
        base.OnFrameworkInitializationCompleted();
    }
}
