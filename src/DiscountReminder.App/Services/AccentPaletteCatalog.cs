using DiscountReminder.Core.Models;

namespace DiscountReminder.App.Services;

public sealed record AccentPaletteInfo(
    AccentPalette Palette,
    string Name,
    string AssetKey,
    string PrimaryHex,
    string SecondaryHex,
    string SoftHex,
    string ButtonForegroundHex)
{
    public string IconPackUri => $"pack://application:,,,/Assets/Themes/{AssetKey}.png";
    public string IcoPackUri => $"pack://application:,,,/Assets/Themes/{AssetKey}.ico";
}

public static class AccentPaletteCatalog
{
    public static IReadOnlyList<AccentPaletteInfo> All { get; } =
    [
        new(AccentPalette.EmeraldTeal, "Emerald Teal", "emerald_teal", "#10B981", "#0EA5E9", "#2410B981", "#FFFFFF"),
        new(AccentPalette.ObsidianEmerald, "Obsidian Emerald", "obsidian_emerald", "#16C987", "#0BA86E", "#2416C987", "#0C1218"),
        new(AccentPalette.SunsetCoral, "Sunset Coral", "sunset_coral", "#FF764E", "#FF9F43", "#26FF764E", "#FFFFFF"),
        new(AccentPalette.RoyalBlue, "Royal Blue", "royal_blue", "#3898FF", "#06B6D4", "#263898FF", "#FFFFFF"),
        new(AccentPalette.ElectricViolet, "Electric Violet", "electric_violet", "#A855F7", "#EC4899", "#26A855F7", "#FFFFFF"),
        new(AccentPalette.AmberGold, "Amber Gold", "amber_gold", "#F59E0B", "#EF4444", "#26F59E0B", "#140E08"),
        new(AccentPalette.MonoDark, "Mono Black", "mono_dark", "#F0F0F4", "#A1A1AA", "#26FFFFFF", "#0F0F12"),
        new(AccentPalette.MonoLight, "Mono White", "mono_light", "#E4E4EA", "#A1A1AA", "#24FFFFFF", "#0F0F12")
    ];

    public static AccentPaletteInfo Get(AccentPalette palette) =>
        All.FirstOrDefault(p => p.Palette == palette) ?? All[0];
}
