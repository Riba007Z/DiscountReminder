using System.Collections.Concurrent;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media.Imaging;

namespace DiscountReminder.App.Converters;

/// <summary>
/// Decodes remote product thumbnails to a small pixel width (default 96px) and caches them
/// in memory so sidebar scrolling stays smooth at 60fps with minimal RAM usage.
/// </summary>
public sealed class ThumbnailImageConverter : IValueConverter
{
    private static readonly ConcurrentDictionary<string, BitmapImage> Cache = new(StringComparer.Ordinal);
    private const int MaxCacheEntries = 250;

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var url = value as string;
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return null;
        }

        var decodeWidth = 96;
        if (parameter is string p && int.TryParse(p, CultureInfo.InvariantCulture, out var parsed) && parsed is >= 32 and <= 512)
        {
            decodeWidth = parsed;
        }

        var key = $"{decodeWidth}|{uri.AbsoluteUri}";
        if (Cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        try
        {
            if (Cache.Count >= MaxCacheEntries)
            {
                foreach (var oldKey in Cache.Keys.Take(50))
                {
                    Cache.TryRemove(oldKey, out _);
                }
            }

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = uri;
            bmp.DecodePixelWidth = decodeWidth;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.EndInit();

            Cache[key] = bmp;
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
