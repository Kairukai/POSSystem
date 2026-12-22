using System.Windows;
using System.Windows.Media;

namespace SnackPOS.App.Infrastructure;

/// <summary>One look for the whole app: a ResourceDictionary in Theme/Themes/ with the same keys as the others.</summary>
public sealed class ThemeInfo(string key, ResourceDictionary resources)
{
    public string Key { get; } = key;
    public ResourceDictionary Resources { get; } = resources;
    public string Name => Resources["ThemeName"] as string ?? Key;
    public string Description => Resources["ThemeDescription"] as string ?? "";
    public Brush Brush(string key) => Resources[key] as Brush ?? Brushes.Transparent;
}

/// <summary>
/// Swaps the active theme at runtime. All colours, the font and corner roundness are looked up with
/// DynamicResource, so changing the merged theme dictionary restyles every open screen immediately.
/// </summary>
public static class ThemeManager
{
    public const string SettingKey = "theme";
    public const string DefaultKey = "Classic";
    public const int TileColourCount = 6;

    // Order shown in Settings.
    private static readonly string[] Keys = ["Classic", "Cafe", "Blue", "Mango", "Ube", "Midnight"];

    private static IReadOnlyList<ThemeInfo>? _all;

    public static IReadOnlyList<ThemeInfo> All => _all ??= Keys
        .Select(k => new ThemeInfo(k, new ResourceDictionary { Source = UriFor(k) }))
        .ToList();

    public static string CurrentKey { get; private set; } = DefaultKey;

    public static event Action? ThemeChanged;

    /// <summary>Applies a theme by key. Unknown keys (e.g. from a newer version) fall back to the default.</summary>
    public static void Apply(string? key)
    {
        var theme = All.FirstOrDefault(t => t.Key == key) ?? All.First(t => t.Key == DefaultKey);
        var merged = Application.Current.Resources.MergedDictionaries;
        var index = -1;
        for (var i = 0; i < merged.Count; i++)
            if (merged[i].Source?.OriginalString.Contains("/Themes/", StringComparison.OrdinalIgnoreCase) == true)
                index = i;
        if (index >= 0) merged[index] = theme.Resources;
        else merged.Add(theme.Resources);
        CurrentKey = theme.Key;
        ThemeChanged?.Invoke();
    }

    /// <summary>Tile colour for the n-th category (cycles through the theme's tile colours).</summary>
    public static Brush TileBrush(int categoryIndex) =>
        Application.Current.TryFindResource($"Tile{categoryIndex % TileColourCount + 1}") as Brush ?? Brushes.White;

    public static Brush PlainTileBrush() =>
        Application.Current.TryFindResource("Subtle") as Brush ?? Brushes.White;

    private static Uri UriFor(string key) => new($"pack://application:,,,/SnackPOS;component/Theme/Themes/{key}.xaml");
}
