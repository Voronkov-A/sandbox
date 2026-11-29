using Albuminator.Collections;
using Albuminator.Models;
using Albuminator.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using System.Globalization;

namespace Albuminator.ViewModels;

public partial class AlbumGalleryViewModel : ObservableObject
{
    private readonly AlbumGalleryStore _store;
    private int _columns = 3;
    public AlbumGalleryViewModel() : this(AlbumGalleryStore.Empty()) { }
    public AlbumGalleryViewModel(AlbumGalleryStore store) { _store = store; Refresh(); }
    public string AlbumName => Path.GetFileName(_store.DirectoryPath);
    public BatchObservableCollection<GalleryItem[]> Rows { get; } = [];
    public GalleryItem[] VisibleItems { get; private set; } = [];
    public IReadOnlyList<NormalizedCategory> Categories => _store.Categories;
    public Dictionary<string, string?> Filters { get; } = [];
    [ObservableProperty] private GallerySort _sort = GallerySort.Variety;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private string _error = "";
    public string CountText => $"{VisibleItems.Length:N0} / {_store.Items.Length:N0}";
    public GalleryPhoto? CurrentPhoto { get; private set; }
    public GalleryItem? CurrentItem => CurrentPhoto is null ? null : _store.Items.FirstOrDefault(item => item.Photos.Any(photo => photo.Id == CurrentPhoto.Id));
    public event EventHandler? ViewerChanged;

    partial void OnSortChanged(GallerySort value) => Refresh();
    public void SetColumns(int columns)
    { columns = Math.Max(1, columns); if (columns == _columns) return; _columns = columns; RebuildRows(); }
    public void SetFilter(string dimension, string? category)
    { Filters[dimension] = category; Refresh(); }
    public void ClearFilters() { Filters.Clear(); Refresh(); }
    public void Refresh()
    {
        var items = _store.Items.Where(item => Filters.All(filter => filter.Value is null ||
            item.Best.Categories.TryGetValue(filter.Key, out var ids) && ids.Contains(filter.Value)));
        VisibleItems = (Sort switch
        {
            GallerySort.Quality => items.OrderBy(item => item.TournamentRank),
            GallerySort.ImageId => items.OrderBy(item => item.Best.ImageId, StringComparer.Ordinal),
            GallerySort.CaptureTime => items.OrderBy(item => CaptureOrder(item.Best.Analysis.Timestamp)),
            _ => items.OrderBy(item => item.VarietyRank)
        }).ThenBy(item => item.Best.ImageId, StringComparer.Ordinal).ToArray();
        RebuildRows(); OnPropertyChanged(nameof(CountText));
    }
    private void RebuildRows() { Rows.Clear(); Rows.AddRange(VisibleItems.Chunk(_columns)); }
    private static (int Kind, long Ticks) CaptureOrder(string? timestamp)
    {
        if (string.IsNullOrWhiteSpace(timestamp)) return (2, 0);
        var hasOffset = timestamp.EndsWith('Z') || timestamp.LastIndexOf('+') > 9 || timestamp.LastIndexOf('-') > 9;
        if (hasOffset && DateTimeOffset.TryParse(timestamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out var instant)) return (0, instant.UtcTicks);
        if (DateTime.TryParse(timestamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)) return (1, local.Ticks);
        return (2, 0);
    }
    public void Open(GalleryPhoto photo) { CurrentPhoto = photo; ViewerChanged?.Invoke(this, EventArgs.Empty); }
    public void CloseViewer() { CurrentPhoto = null; ViewerChanged?.Invoke(this, EventArgs.Empty); }
    public void Navigate(int direction)
    {
        var item = CurrentItem;
        var index = Array.FindIndex(VisibleItems, value => value.Id == item?.Id);
        if (index < 0 || index + direction < 0 || index + direction >= VisibleItems.Length) return;
        Open(VisibleItems[index + direction].Best);
    }
    public async Task EditCurrentGroupAsync(bool makeBest)
    {
        if (IsSaving || CurrentPhoto is null) return;
        IsSaving = true; Error = "";
        var id = CurrentPhoto.Id;
        try
        {
            await _store.EditGroupAsync(id, makeBest);
            Refresh();
            if (CurrentPhoto is { } current)
                CurrentPhoto = _store.Items.SelectMany(item => item.Photos).Single(photo => photo.Id == current.Id);
            ViewerChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException or InvalidOperationException)
        { Error = ex.Message; }
        finally { IsSaving = false; }
    }
}
