using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent2;

namespace Daemonic.App.Services;

public sealed record AccentPreset(string Id, string Name, Color Color);

/// <summary>Built-in accent colours and applying the chosen one to the Fluent theme.</summary>
public static class AccentPresets
{
    public const string SystemId = "system";
    public const string CustomId = "custom";

    public static IReadOnlyList<AccentPreset> All { get; } =
    [
        new("blue", "Blue", Color.Parse("#2F6FDE")),
        new("teal", "Teal", Color.Parse("#0E9AA7")),
        new("green", "Green", Color.Parse("#2E9E5B")),
        new("orange", "Orange", Color.Parse("#E07A1F")),
        new("red", "Red", Color.Parse("#D64545")),
        new("pink", "Pink", Color.Parse("#D6457E")),
        new("purple", "Purple", Color.Parse("#7B5CD6")),
        new("graphite", "Graphite", Color.Parse("#5F6B7A")),
    ];

    /// <summary>The accent colour reported by the desktop, or a neutral blue if there is none.</summary>
    public static Color SystemColor
    {
        get
        {
            IPlatformSettings? platform = Application.Current?.PlatformSettings;
            return platform?.GetColorValues().AccentColor1 ?? Color.Parse("#0078D4");
        }
    }

    /// <summary>Resolves the settings to a colour; <c>null</c> means "follow the system".</summary>
    public static Color? Resolve(AppSettings settings)
    {
        if (settings.Accent == CustomId)
        {
            return Color.TryParse(settings.CustomAccent, out Color custom) ? custom : null;
        }
        return All.FirstOrDefault(p => p.Id == settings.Accent)?.Color;
    }

    /// <summary>Overrides (or resets) the accent colour of the running application.</summary>
    public static void Apply(AppSettings settings)
    {
        if (Application.Current?.Styles.OfType<Fluent2Theme>().FirstOrDefault() is not { } theme)
        {
            return;
        }

        // default(Color) clears the override so the theme follows the system accent again.
        Color accent = Resolve(settings) ?? default;
        foreach (ThemeVariant variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            if (!theme.Palettes.TryGetValue(variant, out ColorPaletteResources? palette))
            {
                palette = new ColorPaletteResources();
                theme.Palettes[variant] = palette;
            }
            palette.Accent = accent;
        }
    }
}
