using System.Reflection;
using Avalonia.Controls;
using Picshare.Services;
using Picshare.ViewModels;
using Picshare.Views;

namespace Picshare.Tests;

public sealed partial class AiDuplicateResolutionDialogTests
{
    [Fact]
    public void ArtifactCriterion_IsEnabledForExistingPreferences_AndPreservesIntentionalEffects()
    {
        var model = Model();
        LoadPreferences(model, new()
        {
            AiDuplicateResolutionDisabledCriteria = AiPhotoSelectionCriterion.All.Where(item => item.Id != "artifacts").Select(item => item.Id).ToList()
        }, 50);
        var artifact = Assert.Single(model.AiDuplicateResolutionCriteria, item => item.IsSelected);
        Assert.Equal("artifacts", artifact.Id);
        foreach (var term in new[] { "red-eye", "flare", "ghosting", "fringing", "moiré", "banding", "compression", "noise", "halos", "dust", "vignetting", "intentional", "aesthetically helpful" })
            Assert.Contains(term, artifact.Description, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GeneratedItems_AreCheckedRemovableAndPersisted_WithTheirSelectionAcrossRestarts()
    {
        var root = Path.Combine(Path.GetTempPath(), "picshare-custom-criteria", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LocalUserSettingsStore(root);
            store.Save(new() { NumberOfPicturesPerRow = 7, AiDuplicateResolutionBatchSize = 8 });
            var model = Model();
            Field("_localUserSettingsStore").SetValue(model, store);
            LoadPreferences(model, store.Load(), 50);
            model.Photos[0].IsSelectedForBulk = true;
            model.OpenAiDuplicateResolutionDialogCommand.Execute(null);
            var view = new AiDuplicateResolutionDialogView { DataContext = model };
            var prompt = view.FindControl<TextBox>("CriterionPromptTextBox")!;
            prompt.Text = "private request about nice reflections";
            Assert.Equal(prompt.Text, model.AiResolutionCriterionPrompt);
            Assert.True(view.FindControl<Button>("GenerateCriterionButton")!.IsEnabled);
            var fake = new CriterionGenerator((_, _) => Task.FromResult(new AiGeneratedPhotoCriterion(" Reflections ", " Compare balanced reflections in the water. ")));
            await GenerateCriterion(model, fake);
            Assert.Equal("private request about nice reflections", fake.Prompt);
            Assert.False(model.IsAiResolutionCriterionGenerating);
            Assert.False(model.HasAiResolutionCriterionError);
            Assert.Equal("", prompt.Text);
            var custom = Assert.Single(model.AiDuplicateResolutionCriteria, item => item.IsCustom);
            Assert.True(custom.IsSelected);
            Assert.Equal("Reflections", custom.Name);
            Assert.Equal("Compare balanced reflections in the water.", custom.Description);
            Assert.True(AiPhotoSelectionCriterion.IsValidCustom(custom.Criterion));
            var list = view.FindControl<ItemsControl>("CriteriaItems")!;
            Assert.Equal(14, list.ItemCount);
            var row = Assert.IsType<Grid>(list.ItemTemplate!.Build(custom));
            row.DataContext = custom;
            var remove = Assert.Single(row.Children.OfType<Button>(), button => button is not CheckBox);
            Assert.True(remove.IsVisible);
            Assert.Same(custom.RemoveCommand, remove.Command);
            var check = Assert.Single(row.Children.OfType<CheckBox>());
            check.IsChecked = false;
            Assert.False(custom.IsSelected);
            var persisted = store.Load();
            Assert.Equal(custom.Criterion, Assert.Single(persisted.AiDuplicateResolutionCustomCriteria));
            Assert.Contains(custom.Id, persisted.AiDuplicateResolutionDisabledCriteria);
            Assert.Equal(7, persisted.NumberOfPicturesPerRow);
            Assert.Equal(8, persisted.AiDuplicateResolutionBatchSize);
            Assert.DoesNotContain("private request", await File.ReadAllTextAsync(Path.Combine(root, "Picshare", "user-settings.json")));
            var restarted = Model();
            Field("_localUserSettingsStore").SetValue(restarted, store);
            LoadPreferences(restarted, persisted, 50);
            var restored = Assert.Single(restarted.AiDuplicateResolutionCriteria, item => item.IsCustom);
            Assert.Equal(custom.Criterion, restored.Criterion);
            Assert.False(restored.IsSelected);
            restored.RemoveCommand.Execute(null);
            Assert.DoesNotContain(restarted.AiDuplicateResolutionCriteria, item => item.IsCustom);
            Assert.Empty(store.Load().AiDuplicateResolutionCustomCriteria);
            Assert.DoesNotContain(custom.Id, store.Load().AiDuplicateResolutionDisabledCriteria);
            LoadPreferences(model, store.Load(), 50);
            Assert.Equal(13, model.AiDuplicateResolutionCriteria.Count);
            model.AiDuplicateResolutionCriteria[0].RemoveCommand.Execute(null);
            Assert.Equal(13, model.AiDuplicateResolutionCriteria.Count);
            view.DataContext = null;
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("close")]
    [InlineData("album")]
    public async Task Generation_IsCancellable_BlocksPhotoActions_AndRejectsLateResults(string action)
    {
        var model = Model();
        model.Photos[0].IsSelectedForBulk = true;
        model.OpenAiDuplicateResolutionDialogCommand.Execute(null);
        model.AiResolutionCriterionPrompt = "Reflections";
        var completion = new TaskCompletionSource<AiGeneratedPhotoCriterion>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fake = new CriterionGenerator((_, _) => completion.Task); // Deliberately ignores cancellation.
        var task = GenerateCriterion(model, fake);
        Assert.True(model.IsAiResolutionCriterionGenerating);
        Assert.False(model.ResolveAiDuplicatesCommand.CanExecute(null));
        Assert.False(model.OpenAiRotationDialogCommand.CanExecute(null));
        Assert.False(model.GenerateAiResolutionCriterionCommand.CanExecute(null));
        switch (action)
        {
            case "cancel": model.CancelAiCriterionGenerationCommand.Execute(null); break;
            case "close": model.CancelAiDuplicateResolutionDialogCommand.Execute(null); break;
            case "album": Call(model, "ClearAiPhotoOperationState"); break;
        }
        Assert.True(fake.Token.IsCancellationRequested);
        completion.SetResult(new("Too late", "This item must not be added."));
        await task;
        Assert.False(model.IsAiResolutionCriterionGenerating);
        Assert.DoesNotContain(model.AiDuplicateResolutionCriteria, item => item.IsCustom);
        Assert.False(model.HasAiResolutionCriterionError);
    }

    [Fact]
    public async Task CancelledGeneration_CannotOverwriteANewerRequestOrItsState()
    {
        var model = Model();
        model.Photos[0].IsSelectedForBulk = true;
        model.OpenAiDuplicateResolutionDialogCommand.Execute(null);
        model.AiResolutionCriterionPrompt = "First";
        var oldResult = new TaskCompletionSource<AiGeneratedPhotoCriterion>(TaskCreationOptions.RunContinuationsAsynchronously);
        var old = GenerateCriterion(model, new CriterionGenerator((_, _) => oldResult.Task));
        model.CancelAiCriterionGenerationCommand.Execute(null);
        model.AiResolutionCriterionPrompt = "Second";
        var newResult = new TaskCompletionSource<AiGeneratedPhotoCriterion>(TaskCreationOptions.RunContinuationsAsynchronously);
        var latest = GenerateCriterion(model, new CriterionGenerator((_, _) => newResult.Task));
        oldResult.SetResult(new("Obsolete", "Ignore this old item."));
        await old;
        Assert.True(model.IsAiResolutionCriterionGenerating);
        Assert.DoesNotContain(model.AiDuplicateResolutionCriteria, item => item.IsCustom);
        newResult.SetResult(new("New", "Use the new criterion."));
        await latest;
        Assert.Equal("New", Assert.Single(model.AiDuplicateResolutionCriteria, item => item.IsCustom).Name);
        Assert.False(model.IsAiResolutionCriterionGenerating);
    }

    [Fact]
    public async Task InvalidGeneratedItem_ShowsAnErrorWithoutAddingOrClearingThePrompt()
    {
        var model = Model();
        model.Photos[0].IsSelectedForBulk = true;
        model.OpenAiDuplicateResolutionDialogCommand.Execute(null);
        model.AiResolutionCriterionPrompt = "Reflections";
        await GenerateCriterion(model, new CriterionGenerator((_, _) => Task.FromResult(new AiGeneratedPhotoCriterion(" ", "Invalid item"))));
        Assert.True(model.HasAiResolutionCriterionError);
        Assert.False(model.IsAiResolutionCriterionGenerating);
        Assert.Equal("Reflections", model.AiResolutionCriterionPrompt);
        Assert.DoesNotContain(model.AiDuplicateResolutionCriteria, item => item.IsCustom);
        Assert.True(model.GenerateAiResolutionCriterionCommand.CanExecute(null));
    }

    [Fact]
    public void LoadingCustomState_FiltersInvalidAndDuplicateItemsWithoutReplacingBuiltins()
    {
        var criterion = new AiPhotoSelectionCriterion("custom-" + Guid.NewGuid().ToString("N"), "Reflections", "Compare reflections.");
        var model = Model();
        LoadPreferences(model, new()
        {
            AiDuplicateResolutionCustomCriteria = [criterion, criterion, new("focus", "Replacement", "Replace focus"),
                new("custom-invalid", "Bad ID", "Bad"), new("custom-" + Guid.NewGuid().ToString("N"), "", "Bad"), null!],
            AiDuplicateResolutionDisabledCriteria = [criterion.Id]
        }, 50);
        Assert.Equal(14, model.AiDuplicateResolutionCriteria.Count);
        Assert.Equal(criterion, Assert.Single(model.AiDuplicateResolutionCriteria, item => item.IsCustom).Criterion);
        Assert.False(model.AiDuplicateResolutionCriteria.Single(item => item.IsCustom).IsSelected);
        Assert.Equal("Focus and depth of field", model.AiDuplicateResolutionCriteria.Single(item => item.Id == "focus").Name);
        Assert.True(model.AiDuplicateResolutionCriteria.Single(item => item.Id == "artifacts").IsSelected);
    }

    private static Task GenerateCriterion(MainViewModel model, IAiPhotoCriterionGenerator generator) =>
        (Task)typeof(MainViewModel).GetMethod("GenerateAiResolutionCriterionCoreAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(model, [generator])!;

    private sealed class CriterionGenerator(Func<string, CancellationToken, Task<AiGeneratedPhotoCriterion>> generate) : IAiPhotoCriterionGenerator
    {
        public string? Prompt;
        public CancellationToken Token;
        public Task<AiGeneratedPhotoCriterion> GenerateAsync(string prompt, CancellationToken cancellationToken)
        {
            Prompt = prompt;
            Token = cancellationToken;
            return generate(prompt, cancellationToken);
        }
    }
}
