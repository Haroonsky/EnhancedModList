using System.Text;

namespace EnhancedModList.ModAnalyzer;

/// <summary>
/// Formats the results of a mod scan into short lines for players. Rendering (colours, rich text) is up to the caller.
/// </summary>

public enum Tone
{
    Normal,
    Heading,
    Good,
    Bad,
    Warning,
    Info,
    Muted,
    /// <summary>Auto ordering rules, so they stand out from the content lines</summary>
    Order
}

public readonly record struct SummaryLine(Tone Tone, string Text);

public static class ReportFormatter
{
    /// <summary>How many example identifiers to list per line before "+N more".</summary>
    public const int ExamplesPerLine = 3;

    /// <summary>How many other mods to list per section before collapsing the rest.</summary>
    public const int ModsPerSection = 5;

    /// <summary>Which of two colliding mods gets refused depends on how they're loaded.</summary>
    public const string OrderNote = "At startup mods load from the bottom of the list up, so the one higher in the list is refused. When you enable a mod in this menu, the newly enabled one is refused.";

    public const string Legend = "Highlights: green = This mod loads instead of the other mods, red = Other mods load instead of this mod, orange = This mod conflicts with the other mods, blue = This mod builds on the other mods, gray = This mod is blocked by the other mods";

    // SUMMARIES //

    /// <summary>
    /// The tooltip for one mod.
    /// </summary>
    public static List<SummaryLine> SummarizeReport(ModReport report, bool includeLegend = false)
    {
        var lines = new List<SummaryLine>();

        // Shown even for refused mods, since the loop affects the whole list
        if (report.OrderCycle.Count > 0)
        {
            lines.Add(new(Tone.Warning, $"This mods order rules form a loop with {Names(report.OrderCycle)} preventing auto ordering from working. Disable one of the two mods or turn off auto ordering."));
        }

        if (report.IsRefused)
        {
            AddRefusalLines(lines, report);
            return lines;
        }

        if (report.UnexpectedlyLoaded is { } mismatch)
        {
            lines.Add(new(Tone.Warning, $"Enhanced Mod List expected the game to refuse this mod ({mismatch}), but the game loaded it fine. Please report this issue with this mods name."));
        }

        Section(lines, report.Blocks, Tone.Bad, (mod, definitions) => $"Blocks {mod.Name}: both define {Describe(definitions)} without <Override>, so the game refuses to enable {mod.Name}");

        if (report.Adds.Count > 0)
        {
            lines.Add(new(Tone.Normal, "Adds: " + string.Join(", ", report.Adds.OrderByDescending(entry => entry.Value.Count).Select(entry => PluralizeText(entry.Value.Count, entry.Key)))));
        }

        if (report.WholeFileOverrides.Count > 0)
        {
            lines.Add(new(Tone.Normal, "Replaces whole file: " + string.Join(", ", report.WholeFileOverrides.Distinct())));
        }

        foreach (var (core, definitions) in report.WinsOver.Where(entry => entry.Key.IsCorePackage))
        {
            lines.Add(new(Tone.Normal, $"Overrides {core.Name}: {Describe(definitions)}"));
        }

        foreach (var (core, definitions) in report.Removes.Where(entry => entry.Key.IsCorePackage))
        {
            lines.Add(new(Tone.Warning, $"Removes from {core.Name} (<clear/>): {Describe(definitions)}"));
        }

        Section(lines, report.WinsOver.Where(entry => !entry.Key.IsCorePackage), Tone.Good, (mod, definitions) => $"Loads instead of {mod.Name}: {Describe(definitions)}");
        Section(lines, report.LosesTo, report.Package.IsCorePackage ? Tone.Normal : Tone.Bad, (mod, definitions) => $"Overridden by {mod.Name}: {Describe(definitions)}");
        Section(lines, report.Removes.Where(entry => !entry.Key.IsCorePackage), Tone.Warning, (mod, definitions) => $"Removes from {mod.Name} (<clear/>): {Describe(definitions)}");
        Section(lines, report.RemovedBy, Tone.Bad, (mod, definitions) => $"Removed by {mod.Name}'s <clear/>: {Describe(definitions)}");
        Section(lines, report.Extends, Tone.Info, (mod, identifiers) => $"Extends {PluralizeText(identifiers.Count, "item")} from {mod.Name}: {Examples(identifiers)}");
        Section(lines, report.VariantsOf, Tone.Info, (mod, identifiers) => $"Builds variants on {mod.Name}: {Examples(identifiers)}");
        //Section(lines, report.ExtendedBy, Tone.Info, (mod, identifiers) => $"Extended by {mod.Name}: {PluralizeText(identifiers.Count, "item")} ({Examples(identifiers)})");
        //Section(lines, report.VariantsMadeBy, Tone.Info, (mod, identifiers) => $"Variants made by {mod.Name}: {Examples(identifiers)}");

        AddOrderRuleLines(lines, report);

        AddScriptLines(lines, report);

        if (report.MissingReferences.Count > 0)
        {
            lines.Add(new(Tone.Warning, $"Refers to missing content: {Examples(report.MissingReferences)}"));
        }

        AddFootnotes(lines, report);

        if (lines.Count == 0)
        {
            lines.Add(new(Tone.Muted, "No content Enhanced Mod List recognises."));
        }

        if (report.Blocks.Count > 0) { lines.Add(new(Tone.Muted, OrderNote)); }

        if (includeLegend && report.HasAnyOverlapWithMods) { lines.Add(new(Tone.Muted, Legend)); }

        return lines;
    }

    // SECTIONS //

    private static void AddRefusalLines(List<SummaryLine> lines, ModReport report)
    {
        foreach (var dependency in report.MissingDependencies)
        {
            lines.Add(new(Tone.Bad, $"Won't load: needs {dependency.DisplayName}, which isn't enabled"));
        }

        foreach (string error in report.Scan.LoadErrors.Take(ExamplesPerLine))
        {
            lines.Add(new(Tone.Bad, $"Won't load: {error}"));
        }
        if (report.Scan.LoadErrors.Count > ExamplesPerLine)
        {
            lines.Add(new(Tone.Bad, $"  ...and {PluralizeText(report.Scan.LoadErrors.Count - ExamplesPerLine, "more problem")}"));
        }

        if (report.RefusedBecause is { } collision)
        {
            string what = Describe([collision.Definition]);
            lines.Add(new(Tone.Bad, collision.Existing.Package == report.Package
                ? $"Won't load: defines {what} twice without <Override>"
                : $"Won't load: {what} is already defined by {collision.Existing.Package.Name} without <Override>"));
        }

        lines.Add(new(Tone.Muted, "The game refuses to enable this mod, so none of its content applies."));
        if (report.RefusedBecause is not null) { lines.Add(new(Tone.Muted, OrderNote)); }
    }

    /// <summary>
    /// Written for players, not script authors: what the mod runs, and whether it will work.
    /// </summary>
    private static void AddScriptLines(List<SummaryLine> lines, ModReport report)
    {
        if (report.Scan.Scripts is not { } scripts || report.IsScriptRuntime) { return; }

        var parts = new List<string>();
        if (scripts.LuaFiles > 0) { parts.Add(CountWithNoun(scripts.LuaFiles, "Lua script", "Lua scripts")); }
        if (scripts.CSharpFiles > 0) { parts.Add(CountWithNoun(scripts.CSharpFiles, "C# file", "C# files")); }
        if (parts.Count > 0) { lines.Add(new(Tone.Info, "Uses Lua For Barotrauma: " + string.Join(", ", parts))); }

        if (scripts.HasScriptFiles && !report.ScriptRuntimeEnabled)
        {
            lines.Add(new(Tone.Warning, "Needs Lua For Barotrauma to work, but it isn't enabled"));
        }

        if (scripts.MissingFiles > 0)
        {
            lines.Add(new(Tone.Warning, "Some of its script files are missing, so it may not work properly"));
        }

        if (scripts.UnrestrictedLuaFiles > 0)
        {
            lines.Add(new(Tone.Muted, scripts.UnrestrictedLuaFiles == 1 ? "1 Lua script runs outside Lua For Barotrauma's sandbox" : $"{scripts.UnrestrictedLuaFiles} Lua scripts run outside Lua For Barotrauma's sandbox"));
        }
    }

    /// <summary>The mod's order rules for other mods in the list. The solver only fills them when auto ordering is on</summary>
    private static void AddOrderRuleLines(List<SummaryLine> lines, ModReport report)
    {
        var below = report.OrderRules.Where(rule => rule.Order == DependencyOrder.Below).Select(rule => rule.Other).ToList();
        var above = report.OrderRules.Where(rule => rule.Order == DependencyOrder.Above).Select(rule => rule.Other).ToList();

        if (below.Count > 0) { lines.Add(new(Tone.Order, $"Will be auto ordered below {Names(below)}")); }
        if (above.Count > 0) { lines.Add(new(Tone.Order, $"Will be auto ordered above {Names(above)}")); }
    }

    private static void AddFootnotes(List<SummaryLine> lines, ModReport report)
    {
        var extras = new List<string>();
        foreach (var (type, count) in report.Scan.ComponentFileCounts)
        {
            extras.Add(PluralizeText(count, ModContentHelper.GetDisplayNameForFile(type)));
        }

        if (report.Scan.HasCode) { extras.Add("contains code (plugin)"); }

        int sharedTexts = report.SharesText.Values.SelectMany(definitions => definitions).Select(definition => definition.Key).Distinct().Count();

        if (sharedTexts > 0) { extras.Add($"{PluralizeText(sharedTexts, "text")} also defined by other mods"); }
        if (extras.Count > 0) { lines.Add(new(Tone.Muted, "Also: " + string.Join(", ", extras))); }

        foreach (string warning in report.Scan.Warnings.Take(ExamplesPerLine))
        {
            lines.Add(new(Tone.Muted, warning));
        }
        if (report.Scan.Warnings.Count > ExamplesPerLine)
        {
            lines.Add(new(Tone.Muted, $"  ...and {PluralizeText(report.Scan.Warnings.Count - ExamplesPerLine, "more warning")}"));
        }
    }

    private static void Section<T>(List<SummaryLine> lines, IEnumerable<KeyValuePair<ModPackage, List<T>>> entries, Tone tone, Func<ModPackage, List<T>, string> describe)
    {
        var ordered = entries.OrderByDescending(entry => entry.Value.Count).ToList();
        foreach (var (mod, values) in ordered.Take(ModsPerSection))
        {
            lines.Add(new(tone, describe(mod, values)));
        }

        if (ordered.Count > ModsPerSection)
        {
            lines.Add(new(tone, $"  ...and {ordered.Count - ModsPerSection} more mods"));
        }
    }

    // TEXT HELPERS //

    /// <summary>"3 items (divingsuit, weldingtool, +1 more), 1 affliction (burn)".</summary>
    public static string Describe(IEnumerable<ModComponentDefinition> definitions)
    {
        var parts = definitions
            .GroupBy(definition => definition.DisplayCollection)
            .OrderByDescending(group => group.Count())
            .Select(group => group.All(definition => definition.DisplayIdentifier == ModScanner.WholeFileIdentifier)
                ? $"{ToMidSentenceNoun(group.Key)} (whole file)"
                : $"{PluralizeText(group.Count(), group.Key)} ({Examples(group.Select(definition => definition.DisplayIdentifier).ToList())})");

        return string.Join(", ", parts);
    }

    /// <summary>"Mod A, Mod B, +2 more"</summary>
    public static string Names(IReadOnlyCollection<ModPackage> mods)
    {
        int more = mods.Count - ModsPerSection;
        return string.Join(", ", mods.Take(ModsPerSection).Select(mod => mod.Name)) + (more > 0 ? $", +{more} more" : "");
    }

    private static string Examples(IReadOnlyCollection<string> identifiers)
    {
        var distinct = identifiers.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        int more = distinct.Count - ExamplesPerLine;
        return string.Join(", ", distinct.Take(ExamplesPerLine)) + (more > 0 ? $", +{more} more" : "");
    }

    /// <summary>Count with an exact singular/plural, for names that must keep their case ("Lua", "C#").</summary>
    private static string CountWithNoun(int count, string singular, string plural) => $"{count} {(count == 1 ? singular : plural)}";

    private static string PluralizeText(int count, string noun)
    {
        noun = ToMidSentenceNoun(noun);
        if (count == 1) { return $"1 {noun}"; }
        if (noun.EndsWith('s')) { return $"{count} {noun}"; }
        if (noun.EndsWith('y') && !noun.EndsWith("ey", StringComparison.Ordinal)) { return $"{count} {noun[..^1]}ies"; }
        return $"{count} {noun}s";
    }

    /// <summary>Lower-cases a type name for use mid-sentence, but keeps acronyms like "NPC", "UI" or "CPR".</summary>
    private static string ToMidSentenceNoun(string name)
    {
        // Display names are sentence case ("Talent tree", "NPC set"), so only the first word needs lowering.
        int space = name.IndexOf(' ');
        string first = space < 0 ? name : name[..space];
        bool acronym = first.Length > 1 && char.IsUpper(first[0]) && char.IsUpper(first[1]);
        return acronym ? name : first.ToLowerInvariant() + (space < 0 ? "" : name[space..]);
    }
}
