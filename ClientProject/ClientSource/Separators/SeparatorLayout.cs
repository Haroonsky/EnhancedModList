using System.Xml.Linq;

namespace EnhancedModList.Separators;

/// <summary>
/// Handles added and loading titled seperators into Barotrauma's default mod list
/// </summary>

public sealed class Separator(string title, string? id = null)
{
    public string Id { get; } = id ?? Guid.NewGuid().ToString("N");

    public string Title { get; set; } = title;

    /// <summary>
    /// The mods (by key) listed under this separator the last time the list was saved.
    /// </summary>
    public List<string> Members { get; } = [];

    /// <summary>The mod directly above the separator, or null if it was at the top</summary>
    public string? AfterKey { get; set; }

    /// <summary>Which of SeparatorColors.Presets the separator uses. 0 is the default</summary>
    public byte ColorIndex { get; set; }
}

public readonly record struct LayoutRow(Separator? Separator, string? ModKey)
{
    public static LayoutRow ForSeparator(Separator separator) => new(separator, null);

    public static LayoutRow ForMod(string key) => new(null, key);
}

public sealed class SeparatorLayout
{
    public List<Separator> Separators { get; } = [];

    /// <summary>
    /// Works out where each separator goes in a list of enabled mods from top to bottom
    /// </summary>
    public List<LayoutRow> Arrange(IReadOnlyList<string> modKeys)
    {
        var positions = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < modKeys.Count; i++) { positions.TryAdd(modKeys[i], i); }

        int GetAnchor(Separator separator)
        {
            int first = separator.Members.Select(member => positions.TryGetValue(member, out int position) ? position : int.MaxValue).DefaultIfEmpty(int.MaxValue).Min();
            if (first != int.MaxValue) { return first; }
            if (separator.AfterKey is null) { return 0; }
            return positions.TryGetValue(separator.AfterKey, out int after) ? after + 1 : modKeys.Count;
        }

        // Separators grouped by the index of the mod they go above
        var separatorsByAnchor = Separators
            .Select((separator, savedOrder) => (Separator: separator, SavedOrder: savedOrder, Anchor: GetAnchor(separator)))
            .OrderBy(entry => entry.Anchor).ThenBy(entry => entry.SavedOrder)
            .ToLookup(entry => entry.Anchor, entry => entry.Separator);

        var rows = new List<LayoutRow>(modKeys.Count + Separators.Count);
        for (int i = 0; i <= modKeys.Count; i++)
        {
            rows.AddRange(separatorsByAnchor[i].Select(LayoutRow.ForSeparator));
            if (i < modKeys.Count) { rows.Add(LayoutRow.ForMod(modKeys[i])); }
        }
        return rows;
    }

    public void Capture(IReadOnlyList<LayoutRow> rows)
    {
        var shown = new List<Separator>();
        Separator? currentSeparator = null;
        string? lastModKey = null;

        foreach (var row in rows)
        {
            if (row.Separator is { } separator)
            {
                shown.Add(separator);
                separator.Members.Clear();
                separator.AfterKey = lastModKey;
                currentSeparator = separator;
            }
            else if (row.ModKey is { } key)
            {
                currentSeparator?.Members.Add(key);
                lastModKey = key;
            }
        }

        var hidden = Separators.Where(separator => !shown.Contains(separator)).ToList();
        Separators.Clear();
        Separators.AddRange(shown);
        Separators.AddRange(hidden);
    }

    // SAVING AND LOADING //

    public XDocument ToXml() => new(new XElement("ModListSeparators", Separators.Select(separator => new XElement("Separator",
        new XAttribute("id", separator.Id),
        new XAttribute("title", separator.Title),
        // Left out for the default, so files from before colors existed look the same
        separator.ColorIndex == 0 ? null : new XAttribute("color", separator.ColorIndex),
        separator.AfterKey is null ? null : new XAttribute("after", separator.AfterKey),
        separator.Members.Select(member => new XElement("Mod", new XAttribute("key", member)))))));

    public static SeparatorLayout FromXml(XDocument doc)
    {
        var layout = new SeparatorLayout();
        foreach (var element in doc.Root?.Elements("Separator") ?? [])
        {
            var separator = new Separator(element.Attribute("title")?.Value ?? "Separator", element.Attribute("id")?.Value)
            {
                AfterKey = element.Attribute("after")?.Value,
                ColorIndex = byte.TryParse(element.Attribute("color")?.Value, out byte colorIndex) ? colorIndex : (byte)0
            };
            separator.Members.AddRange(element.Elements("Mod").Select(member => member.Attribute("key")?.Value).OfType<string>());
            layout.Separators.Add(separator);
        }
        return layout;
    }

    /// <summary>Loads the layout, or returns an empty one if the file doesn't exist yet.</summary>
    public static SeparatorLayout Load(string path) => File.Exists(path) ? FromXml(XDocument.Load(path)) : new SeparatorLayout();

    public void Save(string path)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) { Directory.CreateDirectory(directory); }
        ToXml().Save(path);
    }
}
