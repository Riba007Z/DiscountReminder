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

public sealed record HistoryTableRow(
    string DateText,
    string PriceText,
    string ChangeText,
    string ChangeColorHex);

public sealed partial class SidebarGroupViewModel : ObservableObject
{
    public SidebarGroupViewModel(
        long groupId,
        string name,
        IEnumerable<TrackedItem> items,
        bool isExpanded = true,
        string displayCurrency = "EUR",
        bool excludeFromTotal = false,
        string colorHex = "#60A5FA")
    {
        GroupId = groupId;
        Name = name;
        IsExpanded = isExpanded;
        DisplayCurrency = string.IsNullOrWhiteSpace(displayCurrency) ? "EUR" : displayCurrency;
        ExcludeFromTotal = excludeFromTotal;
        ColorHex = string.IsNullOrWhiteSpace(colorHex) ? "#60A5FA" : colorHex;
        var sumCents = 0;
        foreach (var item in items)
        {
            Items.Add(item);
            if (item.CurrentPriceCents.HasValue && item.CurrentPriceCents.Value > 0)
            {
                sumCents += CurrencyFormatter.ConvertCents(item.CurrentPriceCents.Value, item.Currency, DisplayCurrency);
            }
        }
        TotalPriceCents = sumCents;
    }

    public long GroupId { get; }
    public string Name { get; }
    public string DisplayCurrency { get; }
    public bool ExcludeFromTotal { get; }
    public string ColorHex { get; }
    public ObservableCollection<TrackedItem> Items { get; } = [];
    public int ItemCount => Items.Count;
    public int TotalPriceCents { get; }
    public bool HasTotalPrice => TotalPriceCents > 0;
    public string FormattedTotalPrice => CurrencyFormatter.FormatCents(TotalPriceCents, DisplayCurrency);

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
