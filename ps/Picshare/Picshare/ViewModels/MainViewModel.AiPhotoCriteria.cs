using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Picshare.Services;

namespace Picshare.ViewModels;

public partial class MainViewModel
{
    [ObservableProperty] private string _aiResolutionCriterionPrompt = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAiResolutionCriterionError))]
    private string _aiResolutionCriterionError = "";
    [ObservableProperty] private bool _isAiResolutionCriterionGenerating;
    private CancellationTokenSource? _aiCriterionGenerationCancellation;

    public bool HasAiResolutionCriterionError => !string.IsNullOrWhiteSpace(AiResolutionCriterionError);
    public bool CanGenerateAiResolutionCriterion => IsAiDuplicateResolutionDialogVisible &&
        !IsBusy && !IsAiPhotoProgressVisible && !IsAiResolutionCriterionGenerating &&
        !string.IsNullOrWhiteSpace(AiResolutionCriterionPrompt);

    partial void OnAiResolutionCriterionPromptChanged(string value) => GenerateAiResolutionCriterionCommand.NotifyCanExecuteChanged();
    partial void OnIsAiResolutionCriterionGeneratingChanged(bool value) => NotifyAiDuplicateAvailability();

    [RelayCommand(CanExecute = nameof(CanGenerateAiResolutionCriterion))]
    private Task GenerateAiResolutionCriterionAsync()
    {
        var settings = _settingsProvider.Ai;
        var diagnostics = new AiDuplicateDiagnostics(DiagnosticLogging.Current, "AI.ResolveDuplicates");
        return GenerateAiResolutionCriterionCoreAsync(new OpenAiPhotoCriterionGenerator(AiHttpClient,
            settings.ApiKey ?? "", settings.Model ?? "gpt-6-luna", diagnostics));
    }

    private async Task GenerateAiResolutionCriterionCoreAsync(IAiPhotoCriterionGenerator generator)
    {
        if (!CanGenerateAiResolutionCriterion) return;
        var prompt = AiResolutionCriterionPrompt;
        using var cancellation = new CancellationTokenSource();
        _aiCriterionGenerationCancellation = cancellation;
        AiResolutionCriterionError = "";
        IsAiResolutionCriterionGenerating = true;
        try
        {
            var generated = (await generator.GenerateAsync(prompt, cancellation.Token)).Normalize();
            if (!ReferenceEquals(_aiCriterionGenerationCancellation, cancellation) ||
                cancellation.IsCancellationRequested || !IsAiDuplicateResolutionDialogVisible) return;
            var criterion = new AiPhotoSelectionCriterion(AiPhotoSelectionCriterion.CustomIdPrefix + Guid.NewGuid().ToString("N"),
                generated.Name, generated.Description);
            var item = new AiPhotoSelectionCriterionViewModel(criterion, isCustom: true, remove: RemoveAiResolutionCriterion);
            item.PropertyChanged += AiResolutionCriterionChanged;
            AiDuplicateResolutionCriteria.Add(item);
            try { PersistAiResolutionPreferences(); }
            catch
            {
                AiDuplicateResolutionCriteria.Remove(item);
                item.PropertyChanged -= AiResolutionCriterionChanged;
                throw;
            }
            if (AiResolutionCriterionPrompt == prompt) AiResolutionCriterionPrompt = "";
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            DiagnosticLogging.LogException(ex);
            if (ReferenceEquals(_aiCriterionGenerationCancellation, cancellation))
                AiResolutionCriterionError = $"Could not generate checklist item: {ex.Message}";
        }
        finally
        {
            if (ReferenceEquals(_aiCriterionGenerationCancellation, cancellation))
            {
                _aiCriterionGenerationCancellation = null;
                IsAiResolutionCriterionGenerating = false;
            }
        }
    }

    private void RemoveAiResolutionCriterion(AiPhotoSelectionCriterionViewModel item)
    {
        if (!item.IsCustom) return;
        var index = AiDuplicateResolutionCriteria.IndexOf(item);
        if (index < 0) return;
        AiDuplicateResolutionCriteria.RemoveAt(index);
        item.PropertyChanged -= AiResolutionCriterionChanged;
        try { PersistAiResolutionPreferences(); }
        catch (Exception ex)
        {
            item.PropertyChanged += AiResolutionCriterionChanged;
            AiDuplicateResolutionCriteria.Insert(index, item);
            AiResolutionCriterionError = "Could not remove checklist item. Try again.";
            DiagnosticLogging.LogException(ex);
        }
    }

    [RelayCommand]
    private void CancelAiCriterionGeneration()
    {
        var cancellation = _aiCriterionGenerationCancellation;
        _aiCriterionGenerationCancellation = null;
        cancellation?.Cancel();
        IsAiResolutionCriterionGenerating = false;
    }
}
