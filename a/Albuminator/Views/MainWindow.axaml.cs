using Avalonia.Controls;
using Avalonia.Threading;
using System.ComponentModel;

namespace Albuminator.Views;

public partial class MainWindow : Window
{
    private bool _closeAfterCreation;
    public MainView View { get; }

    public MainWindow() : this(new MainView()) { }

    public MainWindow(MainView view)
    {
        InitializeComponent();
        View = view;
        Content = View;
        Closing += (_, e) =>
        {
            if (!View.ViewModel.IsBusy) return;
            e.Cancel = true;
            _closeAfterCreation = true;
            View.ViewModel.PauseCreation();
        };
        View.ViewModel.PropertyChanged += ModelStateChanged;
        Closed += (_, _) =>
        {
            View.ViewModel.PropertyChanged -= ModelStateChanged;
            View.Dispose();
        };
    }

    private void ModelStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_closeAfterCreation && e.PropertyName == nameof(View.ViewModel.IsBusy) && !View.ViewModel.IsBusy)
            Dispatcher.UIThread.Post(Close);
    }
}
