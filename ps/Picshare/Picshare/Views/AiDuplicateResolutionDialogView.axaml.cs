using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Picshare.ViewModels;

namespace Picshare.Views;

public partial class AiDuplicateResolutionDialogView : UserControl, ILazyActivated
{
    public AiDuplicateResolutionDialogView() => InitializeComponent();
    public void OnLazyActivated() => Dispatcher.UIThread.Post(() => BatchSizeInput.Focus(), DispatcherPriority.Loaded);
    private void Dialog_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Escape or Key.BrowserBack)) return;
        if (DataContext is MainViewModel model) model.CancelAiDuplicateResolutionDialogCommand.Execute(null);
        e.Handled = true;
    }
}
