using EnhancedModList.ModAnalyzer;

namespace EnhancedModList.Utils;

/// <summary>
/// Barotraumas text colors as hex values for rich text
/// </summary>
internal static class TextColors
{
    // GUIStyle.Green / Red / Orange / Blue / TextColorDim / TextColorNormal
    public const string White = "#FFFFFF";
    public const string Green = "#9AD5A3";
    public const string Red = "#F56969";
    public const string Orange = "#F3A232";
    public const string Blue = "#7ED3E0";
    public const string Muted = "#999999";
    public const string Normal = "#E4D9A7";
    public const string Purple = "#BE8CFF";

    public static string ForTone(Tone tone) => tone switch
    {
        Tone.Good => Green,
        Tone.Bad => Red,
        Tone.Warning => Orange,
        Tone.Info => Blue,
        Tone.Muted => Muted,
        Tone.Heading => White,
        Tone.Order => Purple,
        _ => Normal
    };
}
