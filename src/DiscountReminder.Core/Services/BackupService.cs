using System.Globalization;
using System.Text;
using System.Text.Json;
using DiscountReminder.Core.Models;
using DiscountReminder.Core.Storage;

namespace DiscountReminder.Core.Services;

public sealed record BackupImportResult(int ImportedItems, int UpdatedExisting, int ImportedGroups);

public sealed class BackupService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private sealed class BackupGroupDetail
    {
        public string Name { get; set; } = string.Empty;
        public string ColorHex { get; set; } = "#60A5FA";
        public bool ExcludeFromTotal { get; set; }
        public int SortOrder { get; set; }
    }

    private sealed class BackupDocument
    {
        public int FormatVersion { get; set; } = 1;
        public DateTimeOffset ExportedUtc { get; set; } = DateTimeOffset.UtcNow;
        public List<string> Groups { get; set; } = [];
        public List<BackupGroupDetail>? GroupDetails { get; set; }
        public List<BackupItem> Items { get; set; } = [];
    }

    private sealed class BackupItem
    {
        public string ShopId { get; set; } = string.Empty;
        public string ExternalId { get; set; } = string.Empty;
        public string Url { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string? ImageUrl { get; set; }
        public string Currency { get; set; } = "EUR";
        public int? CurrentPriceCents { get; set; }
        public int? OriginalPriceCents { get; set; }
        public int? DiscountPercent { get; set; }
        public int? LowestPriceCents { get; set; }
        public int? TargetPriceCents { get; set; }
        public int Priority { get; set; }
        public string? Notes { get; set; }
        public string Category { get; set; } = "All";
        public bool IsFavorite { get; set; }
        public int SortOrder { get; set; }
        public List<string> Groups { get; set; } = [];
        public List<BackupPricePoint> History { get; set; } = [];
        public List<BackupSource> ExtraSources { get; set; } = [];
    }

    private sealed class BackupPricePoint
    {
        public string Date { get; set; } = string.Empty;
        public int PriceCents { get; set; }
        public int? OriginalPriceCents { get; set; }
    }

    private sealed class BackupSource
    {
        public string SourceName { get; set; } = string.Empty;
        public string Url { get; set; } = string.Empty;
        public string ColorHex { get; set; } = "#3B82F6";
        public string Currency { get; set; } = "EUR";
        public int? CurrentPriceCents { get; set; }
        public List<BackupPricePoint> History { get; set; } = [];
    }

    public static async Task<string> ExportJsonAsync(
        DiscountRepository repo,
        long? onlyGroupId = null,
        CancellationToken ct = default)
    {
        var allItems = await repo.GetAllItemsAsync(ct);
        var allGroups = await repo.GetAllGroupsAsync(ct);
        var memberships = await repo.GetAllGroupMembershipsAsync(ct);
        var groupNameById = allGroups.ToDictionary(g => g.Id, g => g.Name);

        var itemsToExport = onlyGroupId.HasValue
            ? allItems.Where(i => memberships.TryGetValue(i.Id, out var set) && set.Contains(onlyGroupId.Value)).ToList()
            : allItems.ToList();

        var groupsToExport = onlyGroupId.HasValue
            ? allGroups.Where(g => g.Id == onlyGroupId.Value).ToList()
            : allGroups.ToList();

        var doc = new BackupDocument
        {
            ExportedUtc = DateTimeOffset.UtcNow,
            Groups = groupsToExport.Select(g => g.Name).ToList(),
            GroupDetails = groupsToExport.Select(g => new BackupGroupDetail
            {
                Name = g.Name,
                ColorHex = g.ColorHex,
                ExcludeFromTotal = g.ExcludeFromTotal,
                SortOrder = g.SortOrder
            }).ToList()
        };

        foreach (var item in itemsToExport)
        {
            var history = await repo.GetPriceHistoryAsync(item.Id, ct);
            var sources = await repo.GetItemSourcesAsync(item.Id, ct);

            var itemGroupNames = memberships.TryGetValue(item.Id, out var gids)
                ? gids.Where(groupNameById.ContainsKey).Select(id => groupNameById[id]).ToList()
                : [];

            var backupItem = new BackupItem
            {
                ShopId = item.ShopId,
                ExternalId = item.ExternalId,
                Url = item.Url,
                Title = item.Title,
                ImageUrl = item.ImageUrl,
                Currency = item.Currency,
                CurrentPriceCents = item.CurrentPriceCents,
                OriginalPriceCents = item.OriginalPriceCents,
                DiscountPercent = item.DiscountPercent,
                LowestPriceCents = item.LowestPriceCents,
                TargetPriceCents = item.TargetPriceCents,
                Priority = item.Priority,
                Notes = item.Notes,
                Category = item.Category.ToString(),
                IsFavorite = item.IsFavorite,
                SortOrder = item.SortOrder,
                Groups = itemGroupNames,
                History = history.Select(h => new BackupPricePoint
                {
                    Date = h.RecordedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    PriceCents = h.PriceCents,
                    OriginalPriceCents = h.OriginalPriceCents
                }).ToList()
            };

            foreach (var src in sources)
            {
                var srcHist = await repo.GetSourcePriceHistoryAsync(src.Id, ct);
                backupItem.ExtraSources.Add(new BackupSource
                {
                    SourceName = src.SourceName,
                    Url = src.Url,
                    ColorHex = src.ColorHex,
                    Currency = src.Currency,
                    CurrentPriceCents = src.CurrentPriceCents,
                    History = srcHist.Select(h => new BackupPricePoint
                    {
                        Date = h.RecordedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        PriceCents = h.PriceCents
                    }).ToList()
                });
            }

            doc.Items.Add(backupItem);
        }

        return JsonSerializer.Serialize(doc, JsonOptions);
    }

    public static async Task<string> ExportCsvAsync(DiscountRepository repo, CancellationToken ct = default)
    {
        var items = await repo.GetAllItemsAsync(ct);
        var groups = await repo.GetAllGroupsAsync(ct);
        var memberships = await repo.GetAllGroupMembershipsAsync(ct);
        var groupNameById = groups.ToDictionary(g => g.Id, g => g.Name);

        var sb = new StringBuilder();
        sb.AppendLine("Title,Shop,Category,Priority,CurrentPrice,OriginalPrice,DiscountPercent,LowestPrice,TargetPrice,Currency,Favorite,Groups,Notes,Url");

        foreach (var item in items)
        {
            var gNames = memberships.TryGetValue(item.Id, out var gids)
                ? string.Join("; ", gids.Where(groupNameById.ContainsKey).Select(id => groupNameById[id]))
                : string.Empty;

            sb.AppendLine(string.Join(',',
                CsvEscape(item.Title),
                CsvEscape(item.ShopId),
                CsvEscape(item.Category.ToString()),
                item.Priority.ToString(CultureInfo.InvariantCulture),
                FormatCentsDecimal(item.CurrentPriceCents),
                FormatCentsDecimal(item.OriginalPriceCents),
                item.DiscountPercent?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                FormatCentsDecimal(item.LowestPriceCents),
                FormatCentsDecimal(item.TargetPriceCents),
                CsvEscape(item.Currency),
                item.IsFavorite ? "true" : "false",
                CsvEscape(gNames),
                CsvEscape(item.Notes),
                CsvEscape(item.Url)));
        }

        return sb.ToString();
    }

    public static async Task<BackupImportResult> ImportJsonAsync(
        DiscountRepository repo,
        string json,
        CancellationToken ct = default)
    {
        var doc = JsonSerializer.Deserialize<BackupDocument>(json, JsonOptions)
            ?? throw new InvalidDataException("Backup file is empty or invalid JSON.");

        var now = DateTimeOffset.UtcNow;
        var existingGroups = (await repo.GetAllGroupsAsync(ct))
            .ToDictionary(g => g.Name, g => g.Id, StringComparer.OrdinalIgnoreCase);

        var importedGroups = 0;
        if (doc.GroupDetails is { Count: > 0 })
        {
            var orderedGroupIds = new List<long>();
            foreach (var gd in doc.GroupDetails.OrderBy(g => g.SortOrder))
            {
                if (string.IsNullOrWhiteSpace(gd.Name)) continue;
                var trimmed = gd.Name.Trim();
                if (!existingGroups.TryGetValue(trimmed, out var gid))
                {
                    var created = await repo.CreateGroupAsync(trimmed, ct);
                    gid = created.Id;
                    existingGroups[created.Name] = gid;
                    importedGroups++;
                }

                if (!string.IsNullOrWhiteSpace(gd.ColorHex))
                {
                    await repo.SetGroupColorAsync(gid, gd.ColorHex.Trim(), ct);
                }

                await repo.SetGroupExcludeFromTotalAsync(gid, gd.ExcludeFromTotal, ct);
                orderedGroupIds.Add(gid);
            }

            if (orderedGroupIds.Count > 0)
            {
                await repo.SaveGroupsOrderAsync(orderedGroupIds, ct);
            }
        }

        foreach (var gName in doc.Groups.Where(n => !string.IsNullOrWhiteSpace(n)))
        {
            var trimmed = gName.Trim();
            if (!existingGroups.ContainsKey(trimmed))
            {
                var created = await repo.CreateGroupAsync(trimmed, ct);
                existingGroups[created.Name] = created.Id;
                importedGroups++;
            }
        }

        var importedItems = 0;
        var updatedExisting = 0;
        var importedItemOrder = new List<(long ItemId, int SortOrder, int Index)>();
        var itemIndex = 0;

        foreach (var bi in doc.Items)
        {
            if (string.IsNullOrWhiteSpace(bi.Url) || string.IsNullOrWhiteSpace(bi.ShopId) || string.IsNullOrWhiteSpace(bi.ExternalId))
            {
                continue;
            }

            var category = Enum.TryParse<ProductCategory>(bi.Category, true, out var cat) ? cat : ProductCategory.All;
            var existing = await repo.GetItemByExternalIdAsync(bi.ShopId, bi.ExternalId, ct);
            long itemId;

            if (existing is null)
            {
                itemId = await repo.InsertItemAsync(new TrackedItem(
                    Id: 0,
                    ShopId: bi.ShopId,
                    ExternalId: bi.ExternalId,
                    Url: bi.Url,
                    Title: string.IsNullOrWhiteSpace(bi.Title) ? bi.Url : bi.Title,
                    ImageUrl: bi.ImageUrl,
                    Currency: string.IsNullOrWhiteSpace(bi.Currency) ? "EUR" : bi.Currency,
                    CurrentPriceCents: bi.CurrentPriceCents,
                    OriginalPriceCents: bi.OriginalPriceCents,
                    DiscountPercent: bi.DiscountPercent,
                    LowestPriceCents: bi.LowestPriceCents ?? bi.CurrentPriceCents,
                    LastNotifiedPriceCents: null,
                    LastCheckedUtc: now,
                    LastError: null,
                    CreatedUtc: now,
                    Category: category,
                    IsFavorite: bi.IsFavorite,
                    GroupId: null,
                    TargetPriceCents: bi.TargetPriceCents), ct);

                if (bi.IsFavorite)
                {
                    await repo.SetItemFavoriteAsync(itemId, true, ct);
                }

                if (bi.TargetPriceCents.HasValue && bi.TargetPriceCents.Value > 0)
                {
                    await repo.SetItemTargetPriceAsync(itemId, bi.TargetPriceCents.Value, ct);
                }

                if (bi.Priority is >= 1 and <= 5)
                {
                    await repo.SetItemPriorityAsync(itemId, bi.Priority, ct);
                }

                if (!string.IsNullOrWhiteSpace(bi.Notes))
                {
                    await repo.SetItemNotesAsync(itemId, bi.Notes, ct);
                }

                importedItems++;
            }
            else
            {
                itemId = existing.Id;
                if (bi.TargetPriceCents.HasValue && !existing.TargetPriceCents.HasValue)
                {
                    await repo.SetItemTargetPriceAsync(itemId, bi.TargetPriceCents.Value, ct);
                }
                updatedExisting++;
            }

            importedItemOrder.Add((itemId, bi.SortOrder, itemIndex++));

            foreach (var gName in bi.Groups.Where(n => !string.IsNullOrWhiteSpace(n)))
            {
                var trimmed = gName.Trim();
                if (!existingGroups.TryGetValue(trimmed, out var gid))
                {
                    var created = await repo.CreateGroupAsync(trimmed, ct);
                    gid = created.Id;
                    existingGroups[created.Name] = gid;
                    importedGroups++;
                }
                await repo.SetItemGroupMembershipAsync(itemId, gid, true, ct);
            }

            foreach (var h in bi.History)
            {
                if (DateOnly.TryParseExact(h.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && h.PriceCents > 0)
                {
                    await repo.UpsertDailyPriceAsync(itemId, d, h.PriceCents, h.OriginalPriceCents, now, ct);
                }
            }

            foreach (var src in bi.ExtraSources)
            {
                if (string.IsNullOrWhiteSpace(src.Url)) continue;
                var savedSrc = await repo.AddOrUpdateItemSourceAsync(
                    itemId,
                    string.IsNullOrWhiteSpace(src.SourceName) ? src.Url : src.SourceName,
                    src.Url,
                    string.IsNullOrWhiteSpace(src.ColorHex) ? "#3B82F6" : src.ColorHex,
                    string.IsNullOrWhiteSpace(src.Currency) ? "EUR" : src.Currency,
                    src.CurrentPriceCents,
                    now,
                    ct);

                foreach (var sh in src.History)
                {
                    if (DateOnly.TryParseExact(sh.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && sh.PriceCents > 0)
                    {
                        await repo.UpsertSourceDailyPriceAsync(savedSrc.Id, d, sh.PriceCents, now, ct);
                    }
                }
            }
        }

        if (importedItemOrder.Any(x => x.SortOrder != 0))
        {
            var orderedIds = importedItemOrder
                .OrderBy(x => x.SortOrder)
                .ThenBy(x => x.Index)
                .Select(x => x.ItemId)
                .ToList();
            await repo.SaveItemsOrderAsync(orderedIds, ct);
        }

        return new BackupImportResult(importedItems, updatedExisting, importedGroups);
    }

    private static string FormatCentsDecimal(int? cents) =>
        cents.HasValue ? (cents.Value / 100.0m).ToString("0.00", CultureInfo.InvariantCulture) : string.Empty;

    private static string CsvEscape(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
        {
            return $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        }
        return value;
    }
}
