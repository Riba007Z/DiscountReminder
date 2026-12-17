using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiscountReminder.Core.Models;

namespace DiscountReminder.App.ViewModels;

public sealed record SortOptionChoice(WishlistSortOption Option, string Label);

public sealed record SearchSortChoice(SearchSortOption Option, string Label);

public sealed record GroupMembershipToggle(long GroupId, string Name, bool IsMember);

public sealed record GraphLegendEntry(
    long? SourceId,
    string Label,
    string ColorHex,
    string LatestPriceText,
    bool IsRemovable);

public sealed partial class SidebarGroupViewModel : ObservableObject
{
    public SidebarGroupViewModel(long groupId, string name, IEnumerable<TrackedItem> items, bool isExpanded = true)
    {
        GroupId = groupId;
        Name = name;
        IsExpanded = isExpanded;
        foreach (var item in items)
        {
            Items.Add(item);
        }
    }

    public long GroupId { get; }
    public string Name { get; }
    public ObservableCollection<TrackedItem> Items { get; } = [];
    public int ItemCount => Items.Count;

    [ObservableProperty]
    private bool _isExpanded;

    [RelayCommand]
    private void ToggleExpanded()
    {
        IsExpanded = !IsExpanded;
    }
}
