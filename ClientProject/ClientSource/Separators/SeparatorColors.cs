using Barotrauma;
using Microsoft.Xna.Framework;

namespace EnhancedModList.Separators;

/// <summary>
/// The colors a separator can have, picked from its right-click menu.
/// Saved separators and share codes store a preset's index as a single byte, so only ever add new presets to the end of the list:
/// moving or removing one would change the color of every separator already using it. Unknown indexes, e.g. from a newer version, use the default
/// </summary>
public static class SeparatorColors
{
    /// <summary>A preset's row background, tinted and see-through like the default, and its title color</summary>
    public readonly record struct Preset(string Name, Color RowTint, Color TitleColor);

    public static readonly IReadOnlyList<Preset> Presets =
    [
        new("Default", new Color(70, 110, 130, 110), new Color(255, 214, 140)),
        Tinted("Red", GUIStyle.Red),
        Tinted("Orange", GUIStyle.Orange),
        Tinted("Yellow", GUIStyle.Yellow),
        Tinted("Green", GUIStyle.Green),
        Tinted("Blue", GUIStyle.Blue),
        Tinted("Purple", new Color(190, 140, 255)),
        Tinted("Grey", GUIStyle.TextColorDim)
    ];

    public static Preset Get(byte index) => index < Presets.Count ? Presets[index] : Presets[0];

    // The title in the full color, the row in a darker, see-through version of it, so the text stays readable
    private static Preset Tinted(string name, Color color) => new(name, new Color((int)(color.R * 0.5f), (int)(color.G * 0.5f), (int)(color.B * 0.5f), 110), color);
}
