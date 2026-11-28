using System.Collections.ObjectModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Picshare.Models;
using Picshare.Services;
using Picshare.ViewModels;
using Picshare.Views;

namespace Picshare.Tests;

[Collection("Album row UI")]
public sealed partial class AiDuplicateResolutionDialogTests
{
    static AiDuplicateResolutionDialogTests() => TestRenderingPlatform.EnsureInitialized();

    [Fact]
    public void Availability_RequiresSelectedUnresolvedEditableGroups_AndExpandsASelectedMember()
    {
        var model = Model();
        Assert.False(model.CanResolveAiDuplicates);
        model.Photos[2].IsSelectedForBulk = true; // A singleton does not qualify.
        Assert.False(model.CanResolveAiDuplicates);
        model.Photos[1].IsSelectedForBulk = true;
        Assert.True(model.CanResolveAiDuplicates);
        var groups = (IReadOnlyList<AiDuplicateResolutionGroup>)Call(model, "GetAiResolutionGroups")!;
        Assert.Equal(new[] { "a", "b" }, Assert.Single(groups).PhotoIds);
        model.Photos[0].IsBestInDuplicateGroup = true;
        Assert.False(model.CanResolveAiDuplicates);
        model.Photos[0].IsBestInDuplicateGroup = false;
        model.Photos[0].IsFrozen = true;
        Assert.False(model.CanResolveAiDuplicates);
        model.Photos[0].IsFrozen = false;
        model.CanModifyFeedback = false;
        Assert.False(model.CanResolveAiDuplicates);
        model.CanModifyFeedback = true;
        model.IsBusy = true;
        Assert.False(model.CanResolveAiDuplicates);
        model.IsBusy = false;
        model.IsAiPhotoProgressVisible = true;
        Assert.False(model.CanResolveAiDuplicates);
    }

    [Fact]
    public void DefaultCriteria_AllChecked_ConfiguredBatchDefault_AndPersistedChoicesSurviveRestart()
    {
        var root = Path.Combine(Path.GetTempPath(), "picshare-ai-resolution-prefs", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LocalUserSettingsStore(root);
            store.Save(new() { NumberOfPicturesPerRow = 7, DiagnosticLogLevel = "Trace" });
            var model = Model();
            Field("_localUserSettingsStore").SetValue(model, store);
            LoadPreferences(model, store.Load(), 17);
            Assert.Equal(17, model.AiDuplicateResolutionBatchSize);
            Assert.Equal(13, model.AiDuplicateResolutionCriteria.Count);
            Assert.All(model.AiDuplicateResolutionCriteria, item => Assert.True(item.IsSelected));
            Assert.Null(store.Load().AiDuplicateResolutionBatchSize);
            model.AiDuplicateResolutionCriteria.Single(item => item.Id == "people").IsSelected = false;
            model.AiDuplicateResolutionCriteria.Single(item => item.Id == "motion").IsSelected = false;
            model.AiDuplicateResolutionBatchSize = 5;
            var persisted = store.Load();
            Assert.Equal(5, persisted.AiDuplicateResolutionBatchSize);
            Assert.Equal(new[] { "motion", "people" }, persisted.AiDuplicateResolutionDisabledCriteria.Order());
            Assert.Equal(7, persisted.NumberOfPicturesPerRow);
            Assert.Equal("Trace", persisted.DiagnosticLogLevel);
            var restarted = Model();
            LoadPreferences(restarted, persisted, 50);
            Assert.Equal(5, restarted.AiDuplicateResolutionBatchSize);
            Assert.Equal(new[] { "motion", "people" }, restarted.AiDuplicateResolutionCriteria.Where(item => !item.IsSelected).Select(item => item.Id).Order());
            foreach (var criterion in model.AiDuplicateResolutionCriteria) criterion.IsSelected = false;
            LoadPreferences(restarted, store.Load(), 50);
            Assert.All(restarted.AiDuplicateResolutionCriteria, item => Assert.False(item.IsSelected));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void InvalidSavedBatchFallsBackToConfiguredDefault_AndUnknownCriteriaDoNotDisableNewDefaults()
    {
        var model = Model();
        LoadPreferences(model, new() { AiDuplicateResolutionBatchSize = 1, AiDuplicateResolutionDisabledCriteria = ["unknown", "focus"] }, 8);
        Assert.Equal(8, model.AiDuplicateResolutionBatchSize);
        Assert.False(model.AiDuplicateResolutionCriteria.Single(item => item.Id == "focus").IsSelected);
        Assert.Equal(12, model.AiDuplicateResolutionCriteria.Count(item => item.IsSelected));
        model.Photos[0].IsSelectedForBulk = true;
        model.AiDuplicateResolutionBatchSize = 1;
        Assert.False(model.ResolveAiDuplicatesCommand.CanExecute(null));
        model.AiDuplicateResolutionBatchSize = 100;
        Assert.True(model.ResolveAiDuplicatesCommand.CanExecute(null));
    }

    [Fact]
    public void Dialog_CompilesChecklistBindings_BatchSizePromptAndDismissal()
    {
        var model = Model();
        model.Photos[0].IsSelectedForBulk = true;
        model.OpenAiDuplicateResolutionDialogCommand.Execute(null);
        Assert.True(model.IsAlbumModalDialogsVisible);
        var view = new AiDuplicateResolutionDialogView { DataContext = model };
        var items = view.FindControl<ItemsControl>("CriteriaItems")!;
        Assert.Equal(13, items.ItemCount);
        var first = model.AiDuplicateResolutionCriteria[0];
        var row = Assert.IsType<Grid>(items.ItemTemplate!.Build(first));
        row.DataContext = first;
        var checkbox = Assert.Single(row.Children.OfType<CheckBox>());
        Assert.False(Assert.Single(row.Children.OfType<Button>(), button => button is not CheckBox).IsVisible);
        Assert.True(checkbox.IsChecked);
        checkbox.IsChecked = false;
        Assert.False(first.IsSelected);
        first.IsSelected = true;
        Assert.True(checkbox.IsChecked);
        var batch = view.FindControl<NumericUpDown>("BatchSizeInput")!;
        batch.Value = 7;
        Assert.Equal(7, model.AiDuplicateResolutionBatchSize);
        var prompt = view.FindControl<TextBox>("PromptTextBox")!;
        prompt.Text = "Prefer clearer reflections";
        Assert.Equal(prompt.Text, model.AiDuplicateResolutionPrompt);
        foreach (var size in new[] { new Size(360, 640), new Size(640, 360) })
        {
            var root = Assert.IsType<Grid>(view.Content);
            root.Measure(size);
            root.Arrange(new Rect(size));
            Assert.InRange(root.DesiredSize.Width, 0, size.Width);
            Assert.InRange(root.DesiredSize.Height, 0, size.Height);
        }
        var args = new KeyEventArgs { Key = Key.Escape };
        typeof(AiDuplicateResolutionDialogView).GetMethod("Dialog_KeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(view, [view, args]);
        Assert.True(args.Handled);
        Assert.False(model.IsAiDuplicateResolutionDialogVisible);
        Assert.False(model.IsAlbumModalDialogsVisible);
    }

    [Fact]
    public void Action_IsInSelectionMoreMenu_AndAlbumSwitchCancelsItsOperationAndDialog()
    {
        var model = Model();
        model.Photos[0].IsSelectedForBulk = true;
        var footer = new ImageListFooterView();
        var item = Assert.Single(footer.GetLogicalDescendants().OfType<Button>().Select(button => button.Flyout).OfType<MenuFlyout>()
            .SelectMany(flyout => flyout.Items.OfType<MenuItem>()), item => Equals(item.Header, "Resolve duplicates with AI..."));
        item.DataContext = model;
        Assert.Same(model.OpenAiDuplicateResolutionDialogCommand, item.Command);
        Assert.True(item.IsEnabled);
        model.OpenAiDuplicateResolutionDialogCommand.Execute(null);
        using var cancellation = new CancellationTokenSource();
        Field("_aiPhotoCancellation").SetValue(model, cancellation);
        model.IsAiPhotoProgressVisible = true;
        Call(model, "ClearAiPhotoOperationState");
        Assert.True(cancellation.IsCancellationRequested);
        Assert.False(model.IsAiDuplicateResolutionDialogVisible);
        Assert.False(model.IsAiPhotoProgressVisible);
        var header = new MainHeaderView();
        Assert.DoesNotContain(header.GetLogicalDescendants().OfType<Button>().Select(button => button.Flyout).OfType<MenuFlyout>()
            .SelectMany(flyout => flyout.Items.OfType<MenuItem>()), item => Equals(item.Header, "Resolve duplicates with AI..."));
    }

    private static MainViewModel Model()
    {
        var model = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        var a = new AlbumPhotoViewModel("album", "a", "a.jpg", "", "") { DuplicateGroupId = "group", IsDuplicateGroupMain = true };
        var b = new AlbumPhotoViewModel("album", "b", "b.jpg", "", "") { DuplicateGroupId = "group" };
        Field("<Photos>k__BackingField").SetValue(model, new ObservableCollection<AlbumPhotoViewModel> { a, b, new("album", "c", "c.jpg", "", "") });
        Field("_duplicateGroupsById").SetValue(model, new Dictionary<string, IReadOnlyList<AlbumPhotoViewModel>> { ["group"] = [a, b] });
        LoadPreferences(model, new(), 50);
        model.CanModifyFeedback = true;
        return model;
    }

    private static void LoadPreferences(MainViewModel model, LocalUserSettings settings, int configured) =>
        typeof(MainViewModel).GetMethod("LoadAiResolutionPreferences", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(model, [settings, configured]);
    private static object? Call(MainViewModel model, string name) => typeof(MainViewModel).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(model, null);
    private static FieldInfo Field(string name) => typeof(MainViewModel).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;
}
