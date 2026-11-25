using System.Collections.ObjectModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Picshare.Services;
using Picshare.ViewModels;
using Picshare.Views;

namespace Picshare.Tests;

public sealed class AiDuplicateDialogTests
{
    [Fact]
    public void DuplicateDialog_RequiresTwoSelectedEditableGroups()
    {
        var model = CreateModel();
        model.CanModifyFeedback = true;
        Assert.False(model.OpenAiDuplicateDialogCommand.CanExecute(null));
        model.Photos[0].IsSelectedForBulk = true;
        Assert.False(model.OpenAiDuplicateDialogCommand.CanExecute(null));
        model.Photos[1].IsSelectedForBulk = true;
        Assert.True(model.OpenAiDuplicateDialogCommand.CanExecute(null));
        model.OpenAiDuplicateDialogCommand.Execute(null);
        Assert.True(model.IsAiDuplicateDialogVisible);
        Assert.True(model.IsAlbumModalDialogsVisible);
        Assert.True(model.FindAiDuplicatesCommand.CanExecute(null));
        model.CanModifyFeedback = false;
        Assert.False(model.FindAiDuplicatesCommand.CanExecute(null));
    }

    [Fact]
    public void Dialog_BindsEditablePromptAndButtons_AndEscapeDismissesIt()
    {
        var model = CreateModel();
        model.CanModifyFeedback = true;
        model.Photos[0].IsSelectedForBulk = true;
        model.Photos[1].IsSelectedForBulk = true;
        model.OpenAiDuplicateDialogCommand.Execute(null);
        var dialog = new AiDuplicateDialogView { DataContext = model };
        var prompt = dialog.FindControl<TextBox>("PromptTextBox")!;
        model.AiDuplicatePrompt = "Only the same moment";
        Assert.Equal(model.AiDuplicatePrompt, prompt.Text);
        prompt.Text = "Different poses are different photos";
        Assert.Equal(prompt.Text, model.AiDuplicatePrompt);
        var args = new KeyEventArgs { Key = Key.Escape };
        typeof(AiDuplicateDialogView).GetMethod("Dialog_KeyDown", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(dialog, [dialog, args]);
        Assert.True(args.Handled);
        Assert.False(model.IsAiDuplicateDialogVisible);
    }

    [Fact]
    public void Progress_IsModalAndCancellable_AndDisablesAnotherRun()
    {
        var model = CreateModel();
        model.CanModifyFeedback = true;
        foreach (var photo in model.Photos) photo.IsSelectedForBulk = true;
        Assert.True(model.OpenAiDuplicateDialogCommand.CanExecute(null));
        Assert.True(model.OpenAiRotationDialogCommand.CanExecute(null));
        using var cancellation = new CancellationTokenSource();
        Field("_aiPhotoCancellation").SetValue(model, cancellation);
        model.IsAiPhotoProgressVisible = true;
        Assert.True(model.IsAlbumProgressDialogsVisible);
        Assert.True(model.IsAlbumModalDialogsVisible);
        Assert.False(model.OpenAiDuplicateDialogCommand.CanExecute(null));
        Assert.False(model.OpenAiRotationDialogCommand.CanExecute(null));
        model.CancelAiPhotoOperationCommand.Execute(null);
        Assert.True(cancellation.IsCancellationRequested);
    }

    [Fact]
    public void FrozenPhotosAndBusyState_PreventStartingAnalysis()
    {
        var model = CreateModel();
        model.CanModifyFeedback = true;
        model.Photos[0].IsSelectedForBulk = true;
        model.Photos[1].IsSelectedForBulk = true;
        model.Photos[0].IsFrozen = true;
        Assert.False(model.OpenAiDuplicateDialogCommand.CanExecute(null));
        model.Photos[0].IsFrozen = false;
        model.IsBusy = true;
        Assert.False(model.OpenAiDuplicateDialogCommand.CanExecute(null));
    }

    [Fact]
    public void PartialAiSettingsOverride_PreservesOtherConfiguredValues()
    {
        var current = new PicshareSettings { Ai = new() { ApiKey = "test-key", Model = "gpt-6-luna", BatchSize = 50, MaxImageDimension = 512 } };
        var next = new PicshareSettings { Ai = new() { Model = "different-model", BatchSize = 20 } };
        var merged = (PicshareSettings)typeof(PicshareSettingsProvider).GetMethod("MergeSettings", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [current, next])!;
        Assert.Equal("test-key", merged.Ai!.ApiKey);
        Assert.Equal("different-model", merged.Ai.Model);
        Assert.Equal(20, merged.Ai.BatchSize);
        Assert.Equal(512, merged.Ai.MaxImageDimension);
    }

    [Fact]
    public void RotationDialog_BindsItsOwnPrompt_AndStaysEnabledForKnownOrientationsIncludingZero()
    {
        var model = CreateModel();
        model.Photos[0].IsSelectedForBulk = true;
        Assert.True(model.OpenAiRotationDialogCommand.CanExecute(null));
        model.OpenAiRotationDialogCommand.Execute(null);
        Assert.True(model.IsAiRotationDialogVisible);
        Assert.True(model.IsAlbumModalDialogsVisible);
        var view = new AiRotationDialogView { DataContext = model };
        var prompt = view.FindControl<TextBox>("PromptTextBox")!;
        prompt.Text = "Keep labels upright";
        Assert.Equal(prompt.Text, model.AiRotationPrompt);
        Assert.True(string.IsNullOrEmpty(model.AiDuplicatePrompt));
        model.Photos[0].HasKnownOrientation = true;
        model.Photos[0].RotationDegrees = 0;
        Assert.True(model.RotateWithAiCommand.CanExecute(null));
        // An unselected unknown photo is irrelevant to availability for the selected known photo.
        Assert.False(model.Photos[1].HasKnownOrientation);
        Assert.True(model.OpenAiRotationDialogCommand.CanExecute(null));
        var args = new KeyEventArgs { Key = Key.Escape };
        typeof(AiRotationDialogView).GetMethod("Dialog_KeyDown", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(view, [view, args]);
        Assert.True(args.Handled);
        Assert.False(model.IsAiRotationDialogVisible);
        model.Photos[0].IsSelectedForBulk = false;
        Assert.False(model.OpenAiRotationDialogCommand.CanExecute(null));
    }

    [Fact]
    public async Task ManualRotationMarksOnlySelectedImagesKnown_EvenAfterReturningToZero()
    {
        var model = CreateModel();
        model.Photos[0].IsSelectedForBulk = true;
        for (var index = 0; index < 4; index++) await model.RotateSelectedPhotosRightCommand.ExecuteAsync(null);
        Assert.True(model.Photos[0].HasKnownOrientation);
        Assert.Equal(0, model.Photos[0].RotationDegrees);
        Assert.False(model.Photos[1].HasKnownOrientation);
        Assert.True(model.RotateWithAiCommand.CanExecute(null));
    }

    [Fact]
    public void DuplicatePlan_ContainsOnlySelectedGroups_AndUsesTheExistingBestRepresentative()
    {
        var model = CreateModel();
        model.Photos.Add(new("album", "c", "c.jpg", "", ""));
        model.Photos.Add(new("album", "unselected", "unselected.jpg", "", ""));
        model.Photos[0].DuplicateGroupId = "group";
        model.Photos[1].DuplicateGroupId = "group";
        model.Photos[1].IsDuplicateGroupMain = true;
        model.Photos[1].IsBestInDuplicateGroup = true;
        model.Photos[1].IsSelectedForBulk = true;
        model.Photos[2].IsSelectedForBulk = true;
        Field("_duplicateGroupsById").SetValue(model, new Dictionary<string, IReadOnlyList<AlbumPhotoViewModel>>
        { ["group"] = [model.Photos[1], model.Photos[0]] });
        var plan = (IReadOnlyList<AiDuplicateCandidate>)typeof(MainViewModel).GetMethod("GetAiDuplicateCandidates", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(model, null)!;
        Assert.Equal(2, plan.Count);
        Assert.Equal("b", plan[0].BestPhotoId);
        Assert.Equal(new[] { "a", "b" }, plan[0].PhotoIds.Order());
        Assert.Equal(new[] { "c" }, plan[1].PhotoIds);
    }

    [Fact]
    public void AiActions_AreInTheSelectionMoreMenu_AndAbsentFromTheAlbumMenu()
    {
        TestRenderingPlatform.EnsureInitialized();
        var model = CreateModel();
        model.CanModifyFeedback = true;
        foreach (var photo in model.Photos) photo.IsSelectedForBulk = true;
        var footer = new ImageListFooterView();
        var items = footer.GetLogicalDescendants().OfType<Button>().Select(button => button.Flyout).OfType<MenuFlyout>()
            .SelectMany(flyout => flyout.Items.OfType<MenuItem>()).ToList();
        var duplicate = Assert.Single(items, item => Equals(item.Header, "Find duplicates with AI..."));
        var rotate = Assert.Single(items, item => Equals(item.Header, "Rotate with AI..."));
        duplicate.DataContext = model;
        rotate.DataContext = model;
        Assert.Same(model.OpenAiDuplicateDialogCommand, duplicate.Command);
        Assert.Same(model.OpenAiRotationDialogCommand, rotate.Command);
        Assert.True(duplicate.IsEnabled);
        Assert.True(rotate.IsEnabled);
        var header = new MainHeaderView();
        var albumItems = header.GetLogicalDescendants().OfType<Button>().Select(button => button.Flyout).OfType<MenuFlyout>()
            .SelectMany(flyout => flyout.Items.OfType<MenuItem>());
        Assert.DoesNotContain(albumItems, item => Equals(item.Header, "Find duplicates with AI..."));
    }

    private static MainViewModel CreateModel()
    {
        var model = (MainViewModel)RuntimeHelpers.GetUninitializedObject(typeof(MainViewModel));
        Field("<Photos>k__BackingField").SetValue(model, new ObservableCollection<AlbumPhotoViewModel>
        {
            new("album", "a", "a.jpg", "", ""), new("album", "b", "b.jpg", "", "")
        });
        return model;
    }

    private static FieldInfo Field(string name) => typeof(MainViewModel).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!;
}
