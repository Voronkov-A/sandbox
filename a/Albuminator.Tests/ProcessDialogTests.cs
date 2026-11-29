using System.Text.Json;
using Albuminator.Controls;
using Albuminator.Models;
using Albuminator.Services;
using Albuminator.Services.Processes;
using Albuminator.ViewModels;
using Albuminator.Views;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;

namespace Albuminator.Tests;

public sealed class ProcessDialogTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelRequiresConfirmationAndKeepsSourcePictures(bool desktop)
    {
        using var directory = new TestDirectory();
        var source = directory.CreateImage();
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var analyzer = new FakePhotoAnalyzer(async (_, _, token) =>
        { waiting.TrySetResult(); await Task.Delay(Timeout.InfiniteTimeSpan, token); });
        var model = Model(analyzer);
        model.AlbumName = "Trip"; model.ParentDirectory = directory.Path; model.AddPictures([source]);
        using var view = new MainView(model);
        var window = desktop ? new MainWindow(view) : new Window { Content = view, Width = 940, Height = 820 };
        try
        {
            window.Show(); window.UpdateLayout();
            Click(view, "CreateButton"); await waiting.Task;
            Assert.True(view.FindControl<ProgressBar>("CreationProgress")!.IsVisible);
            Click(view, "CancelButton");
            Assert.True(view.FindControl<Border>("ProcessDialogOverlay")!.IsVisible);
            Assert.Contains("Cancel album", view.FindControl<TextBlock>("ProcessDialogTitle")!.Text);
            Click(view, "ProcessDialogStop"); // Keep working.
            await Until(() => !view.FindControl<Border>("ProcessDialogOverlay")!.IsVisible);
            Assert.True(model.IsBusy);
            Assert.True(Directory.Exists(Path.Combine(directory.Path, "Trip", "process")));
            Click(view, "CancelButton"); Click(view, "ProcessDialogContinue");
            await Until(() => !model.IsBusy);
            Assert.False(Directory.Exists(Path.Combine(directory.Path, "Trip")));
            Assert.True(File.Exists(source));
            Assert.True(window.IsVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task PauseSavesProgressClosesTheWindowAndRestoresTheProjectAfterRestart()
    {
        using var directory = new TestDirectory();
        var source = directory.CreateImage();
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var registry = new ProcessRegistry(Path.Combine(directory.Path, "recent.json"));
        var creator = new AlbumCreator(new FakePhotoAnalyzer(async (_, _, token) =>
        { waiting.TrySetResult(); await Task.Delay(Timeout.InfiniteTimeSpan, token); }), new FakeDuplicateCandidateFinder(), new FakeDuplicateGroupVerifier());
        var model = new NewAlbumViewModel(creator, registry) { AlbumName = "Trip", ParentDirectory = directory.Path };
        model.AddPictures([source]);
        using var view = new MainView(model);
        var window = new MainWindow(view);
        try
        {
            window.Show(); window.UpdateLayout(); Click(view, "CreateButton"); await waiting.Task;
            Click(view, "PauseButton");
            await Until(() => !window.IsVisible && !model.IsBusy);
            var album = Path.Combine(directory.Path, "Trip");
            Assert.True(File.Exists(Path.Combine(album, "process", "operation.json")));
            using (var checkpoint = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(album, "process", "operation.json"))))
                Assert.Equal("paused", checkpoint.RootElement.GetProperty("status").GetString());
            var restarted = new NewAlbumViewModel(new AlbumCreator(new FakePhotoAnalyzer(), new FakeDuplicateCandidateFinder(), new FakeDuplicateGroupVerifier()), registry);
            await restarted.RestoreMostRecentAsync();
            Assert.True(restarted.CanResume);
            Assert.Equal(album, restarted.ResumeDirectory);
            Assert.StartsWith(Path.Combine(album, "img"), Assert.Single(restarted.Pictures).Path);
            await restarted.CreateAsync();
            AlbumAssertions.Completed(album);
            Assert.Null(await registry.ReadAsync());
            Assert.False(restarted.HasError, restarted.Error);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ClosingTheWindowPausesRatherThanDiscardingTheProcess()
    {
        using var directory = new TestDirectory();
        var source = directory.CreateImage();
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var model = Model(new FakePhotoAnalyzer(async (_, _, token) =>
        { waiting.TrySetResult(); await Task.Delay(Timeout.InfiniteTimeSpan, token); }));
        model.AlbumName = "Trip"; model.ParentDirectory = directory.Path; model.AddPictures([source]);
        using var view = new MainView(model);
        var window = new MainWindow(view);
        window.Show(); window.UpdateLayout(); Click(view, "CreateButton"); await waiting.Task;
        window.Close();
        await Until(() => !window.IsVisible && !model.IsBusy);
        Assert.True(File.Exists(Path.Combine(directory.Path, "Trip", "process", "operation.json")));
        Assert.True(File.Exists(source));
    }

    [AvaloniaFact]
    public async Task SpendingAndCreditDialogsReturnTheUsersChoiceAndConfirmCreditCancellation()
    {
        using var view = new MainView(Model(new FakePhotoAnalyzer()));
        var window = new Window { Content = view, Width = 940, Height = 820 };
        try
        {
            window.Show(); window.UpdateLayout();
            var spending = view.AskAsync(new ProcessPrompt(ProcessPromptKind.Spending, "Spending $3", "Estimated spend reached $3."), default);
            Click(view, "ProcessDialogContinue"); Assert.Equal(ProcessDecision.Continue, await spending);
            spending = view.AskAsync(new ProcessPrompt(ProcessPromptKind.Spending, "Spending $4", "Continue?"), default);
            Click(view, "ProcessDialogStop"); Assert.Equal(ProcessDecision.Pause, await spending);
            var credit = view.AskAsync(new ProcessPrompt(ProcessPromptKind.Credits, "Add credits", "Top up, then retry."), default);
            Assert.True(view.FindControl<Button>("ProcessDialogCancel")!.IsVisible);
            Click(view, "ProcessDialogStop");
            Assert.Equal(ProcessDecision.Pause, await credit);
            credit = view.AskAsync(new ProcessPrompt(ProcessPromptKind.Credits, "Add credits", "Top up, then retry."), default);
            Click(view, "ProcessDialogCancel");
            await Until(() => view.FindControl<TextBlock>("ProcessDialogTitle")!.Text == "Cancel album creation?");
            Click(view, "ProcessDialogStop"); // Reject cancellation: return to credit dialog.
            await Until(() => view.FindControl<TextBlock>("ProcessDialogTitle")!.Text == "Add credits");
            Click(view, "ProcessDialogContinue"); Assert.Equal(ProcessDecision.Continue, await credit);
            credit = view.AskAsync(new ProcessPrompt(ProcessPromptKind.Credits, "Add credits", "Top up, then retry."), default);
            Click(view, "ProcessDialogCancel");
            await Until(() => view.FindControl<TextBlock>("ProcessDialogTitle")!.Text == "Cancel album creation?");
            Click(view, "ProcessDialogContinue"); Assert.Equal(ProcessDecision.Cancel, await credit);
        }
        finally { window.Close(); }
    }

    private static NewAlbumViewModel Model(FakePhotoAnalyzer analyzer) => new(new AlbumCreator(analyzer,
        new FakeDuplicateCandidateFinder(), new FakeDuplicateGroupVerifier()));
    private static void Click(MainView view, string name) => view.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static async Task Until(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(10);
        Assert.True(condition(), "The expected process UI state was not reached.");
    }
}
