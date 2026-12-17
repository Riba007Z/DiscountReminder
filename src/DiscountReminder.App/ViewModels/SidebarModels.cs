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
        var sumEurCents = 0;
        foreach (var item in items)
        {
            Items.Add(item);
            if (item.CurrentPriceCents.HasValue && item.CurrentPriceCents.Value > 0)
            {
                sumEurCents += CurrencyFormatter.ToApproxEurCents(item.CurrentPriceCents.Value, item.Currency);
            }
        }
        TotalPriceEurCents = sumEurCents;
    }

    public long GroupId { get; }
    public string Name { get; }
    public ObservableCollection<TrackedItem> Items { get; } = [];
    public int ItemCount => Items.Count;
    public int TotalPriceEurCents { get; }
    public bool HasTotalPrice => TotalPriceEurCents > 0;
    public string FormattedTotalPrice => CurrencyFormatter.FormatCents(TotalPriceEurCents, "EUR");

    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private bool _isEditingName;

    [ObservableProperty]
    private string _editNameText = string.Empty;

    [RelayCommand]
    private void ToggleExpanded()
    {
        IsExpanded = !IsExpanded;
    }

    [RelayCommand]
    private void BeginRename()
    {
        EditNameText = Name;
        IsEditingName = true;
    }

    [RelayCommand]
    private void CancelRename()
    {
        IsEditingName = false;
        EditNameText = string.Empty;
    }
}
