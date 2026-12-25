using Steamworks.Data;

namespace EnhancedModList.Utils;

/// <summary>
/// Helpers for rich text in tooltips and text blocks
/// </summary>

internal static class RichText
{
    public static string Colorize(string text, string hex) => $"‖color:{hex}‖{Escape(text)}‖color:end‖";

    /// <summary>Makes sure mod and list names cant contain rich text tags of their own </summary>
    public static string Escape(string text) => text.Replace("‖", "|");
    
    /// <summary> Formats the given text to a fixed length and appends ... when necessary </summary>
    public static string TruncateText(string text, int maxTextLength = 20)
    {
        if (text.Length <= maxTextLength)
        {
            return text;
        }

        string shortened = text[..maxTextLength];

        if (char.IsHighSurrogate(shortened[^1]))
        {
            shortened = shortened[..^1];
        }

        return shortened.TrimEnd() + "...";
    }
}
