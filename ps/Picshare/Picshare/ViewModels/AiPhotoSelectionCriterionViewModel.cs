using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Picshare.Services;

namespace Picshare.ViewModels;

public partial class AiPhotoSelectionCriterionViewModel(AiPhotoSelectionCriterion criterion, bool selected = true,
    bool isCustom = false, Action<AiPhotoSelectionCriterionViewModel>? remove = null) : ObservableObject
{
    public AiPhotoSelectionCriterion Criterion => criterion;
    public bool IsCustom => isCustom;
    public string Id => criterion.Id;
    public string Name => criterion.Name;
    public string Description => criterion.Description;
    [ObservableProperty] private bool _isSelected = selected;
    [RelayCommand] private void Remove() { if (IsCustom) remove?.Invoke(this); }
}
