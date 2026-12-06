using System.Text;
using Barotrauma;
using Barotrauma.Steam;
using EnhancedModList.ModAnalyzer;
using EnhancedModList.Safety;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace EnhancedModList.ModList;

internal sealed class ModListDecorator
{
    private static ModListDecorator? current;

    private static readonly GameModPackages Packages = new();

    private static AnalysisService? analysisService;

    private readonly WeakReference<MutableWorkshopMenu> menuReference;

    private readonly GUIListBox enabledList;

    private readonly GUIListBox disabledList;

    /// <summary>Our per-frame hook. Row components live on the rows, so rows the game discards take them along.</summary>
    private readonly GUICustomComponent controller;

    private string orderKey = "";

    private ModPackage[] order = [];

    private ModPackage[] knownLoaded = [];

    /// <summary>Solver for the visible load order. May briefly be the previous order's while a new one is computed.</summary>
    private ModInteractionSolver? solver;

    private bool solverIsCurrent;

    private int appliedVersion = -1;

    private string appliedKey = "";

    private int updateCount;

    /// <summary>The mod whose relations are highlighted (hovered, dragged or selected).</summary>
    private RowState? focus;

    /// <summary>Solver used for the highlight: the visible one, or a what-if one for a disabled mod.</summary>
    private ModInteractionSolver? focusSolver;

    private sealed class RowState(ContentPackage gamePackage, ModPackage package, string baseTooltip)
    {
        public ContentPackage GamePackage { get; } = gamePackage;

        public ModPackage Package { get; } = package;

        /// <summary>What the game put in the tooltip (load errors, dependency warnings). We keep it on top.</summary>
        public string BaseTooltip { get; } = baseTooltip;

        public GUITextBlock? Badge { get; set; }

        public GUICustomComponent? Overlay { get; set; }

        public GUIComponent? Row { get; set; }

        /// <summary>The what-if report the tooltip of a disabled row was last built from.</summary>
        public ModReport? WhatIfShown { get; set; }

        /// <summary>True while the row shows our what-if tooltip instead of the game's own.</summary>
        public bool HasWhatIfTooltip { get; set; }
    }

    private ModListDecorator(MutableWorkshopMenu menu)
    {
        menuReference = new WeakReference<MutableWorkshopMenu>(menu);
        enabledList = MenuAccess.GetEnabledList(menu);
        disabledList = MenuAccess.GetDisabledList(menu);

        // An invisible component next to the enabled list that gives us a per-frame update while the tab is open
        // (the same trick the game uses for UpdateSubscribedModInstalls). Not inside the list box, because list boxes only update their rows.
        var host = enabledList.Parent ?? enabledList;
        controller = new GUICustomComponent(new RectTransform(Vector2.Zero, host.RectTransform), onUpdate: (_, _) => PluginGuard.Run("updating the mod list", Update))
        {
            CanBeFocused = false,
            IgnoreLayoutGroups = true
        };

        analysisService ??= new AnalysisService(new ScanCache(new ScanOptions { TextLanguage = GameSettings.CurrentConfig.Language.Value.Value }));
    }

    // ENTRY POINTS //

    /// <summary>Called after the game rebuilds the mod rows (opening the tab, Apply, filters, updates...).</summary>
    public static void OnListsPopulated(MutableWorkshopMenu menu)
    {
        if (current is null || !current.IsForMenu(menu))
        {
            current?.Detach();
            current = new ModListDecorator(menu);

            // Running again, so an error that turned the plugin off earlier has been dealt with
            PluginGuard.ClearLastError();
        }
        current.DecorateRows();
    }

    /// <summary>Removes everything we added. Called when the plugin unloads.</summary>
    public static void DetachAll()
    {
        current?.Detach();
        current = null;
        analysisService?.Clear();
        analysisService = null;
        Packages.Clear();
    }

    /// <summary>Forgets every scan, so edited mods are read again.</summary>
    public static void Rescan()
    {
        analysisService?.Clear();
        Packages.Clear();
        if (current is not null) { current.orderKey = ""; }
    }

    private bool IsForMenu(MutableWorkshopMenu menu) => menuReference.TryGetTarget(out var target) && ReferenceEquals(target, menu);

    /// <summary>
    /// Removes all our components from the mod list. Called when the plugin unloads or when a new menu is opened.
    /// </summary>
    private void Detach()
    {
        foreach (var row in GetAllRows())
        {
            if (GetRowState(row) is not { } state) { continue; }
            row.ToolTip = state.BaseTooltip;
            state.Badge?.Parent?.RemoveChild(state.Badge);
            if (state.Overlay is { } overlay) { row.RemoveChild(overlay); }
        }
        controller.Parent?.RemoveChild(controller);

        focus = null;
        focusSolver = null;
        solver = null;
    }

    // ROWS //

    private IEnumerable<GUIComponent> GetAllRows() => enabledList.Content.Children.Concat(disabledList.Content.Children);

    private static RowState? GetRowState(GUIComponent row) => row.Children.FirstOrDefault(child => child.UserData is RowState)?.UserData as RowState;

    private bool IsEnabledRow(GUIComponent row) => row.RectTransform.Parent == enabledList.Content.RectTransform;

    private void DecorateRows()
    {
        foreach (var row in GetAllRows())
        {
            if (row.UserData is not ContentPackage gamePackage || GetRowState(row) is not null) { continue; }

            var state = new RowState(gamePackage, Packages.GetOrCreate(gamePackage), row.ToolTip?.NestedStr?.Value ?? "") { Row = row };

            state.Overlay = new GUICustomComponent(new RectTransform(Vector2.One, row.RectTransform), onDraw: (spriteBatch, component) => PluginGuard.Run("drawing component highlights", () => DrawHighlight(spriteBatch, component, state), isDrawing: true))
            {
                CanBeFocused = false,
                UserData = state
            };

            if (MenuAccess.GetRowContent(row) is { } content)
            {
                state.Badge = new GUITextBlock(new RectTransform(new Vector2(0.1f, 1.0f), content.RectTransform), "", font: GUIStyle.SmallFont, textAlignment: Alignment.Center)
                {
                    CanBeFocused = true
                };

                // Makes the text badge appear before the games normal download/update buttons even though it's added after 
                state.Badge.RectTransform.RepositionChildInHierarchy(content.CountChildren - 2);
            }
        }

        // refresh badges and tooltips on the next update
        appliedKey = "";
    }

    // PER-FRAME UPDATE //

    private void Update()
    {
        // Unload the new mod list if the plugin is disabled
        if (!PluginGuard.IsActive)
        {
            DetachAll();
            return;
        }

        updateCount++;
        if (!menuReference.TryGetTarget(out var menu) || analysisService is null) { return; }
        analysisService.Poll();

        var core = MenuAccess.GetSelectedCore(menu);
        var states = enabledList.Content.Children.Select(GetRowState).OfType<RowState>().ToList();

        // Live means the game's enabled list is the same as the applied one, so we can compare our predictions with what the game loaded
        bool live = !menu.HasUnsavedModListChanges();
        string key = (live ? "live\n" : "") + (core?.Path ?? "") + "\n" + string.Join("\n", states.Select(state => state.Package.FileKey));
        if (key != orderKey)
        {
            orderKey = key;
            order = (core is null ? [] : new[] { Packages.GetOrCreate(core) }).Concat(states.Select(state => state.Package)).ToArray();
            knownLoaded = live ? ContentPackageManager.EnabledPackages.Regular.Where(package => !package.EnableError.IsSome()).Select(Packages.GetOrCreate).ToArray() : [];

            // Only keep results for this order and its what ifs
            analysisService.Retain(resultKey => resultKey.StartsWith(orderKey, StringComparison.Ordinal));
        }

        bool autoOrder = GameSettings.CurrentConfig.AutoOrderModList;
        var latest = analysisService.GetOrQueue(orderKey, order, urgent: true, knownLoaded, autoOrder);
        solverIsCurrent = latest is not null;
        if (latest is not null) { solver = latest; }

        // 2. Refresh badges and tooltips whenever a new result arrives or the order changes
        if (appliedVersion != analysisService.Version || appliedKey != orderKey)
        {
            RefreshRows();
            appliedVersion = analysisService.Version;
            appliedKey = orderKey;
        }

        // 3. What to highlight: the row being dragged, else the hovered row, else the selected row
        focus = FindFocus();
        focusSolver = null;
        if (focus is null) { return; }

        if (focus.Row is { } row && IsEnabledRow(row))
        {
            focusSolver = solverIsCurrent ? solver : null;
            return;
        }

        // A disabled mod: show what would happen if it were enabled at the bottom of the list
        focusSolver = analysisService.GetOrQueue(orderKey + "\n+" + focus.Package.FileKey, order.Append(focus.Package).ToArray(), urgent: false, autoOrder: autoOrder);
        if (focusSolver?.GetReportForPackage(focus.Package) is { } whatIf && focus.Row is { } disabledRow && !ReferenceEquals(focus.WhatIfShown, whatIf))
        {
            disabledRow.ToolTip = BuildTooltip(focus, whatIf, "If enabled at the bottom of the list:");
            focus.HasWhatIfTooltip = true;
            focus.WhatIfShown = whatIf;
        }
    }

    private RowState? FindFocus()
    {
        foreach (var list in new[] { enabledList, disabledList })
        {
            if (list.DraggedElement is { } dragged && GetRowState(dragged) is { } draggedState) { return draggedState; }
        }

        for (var component = GUI.MouseOn; component is not null; component = component.Parent)
        {
            if (GetRowState(component) is { } hoveredState) { return hoveredState; }
        }

        foreach (var list in new[] { enabledList, disabledList })
        {
            if (list.SelectedComponent is { } selected && GetRowState(selected) is { } selectedState) { return selectedState; }
        }
        return null;
    }

    private void RefreshRows()
    {
        foreach (var row in GetAllRows())
        {
            if (GetRowState(row) is not { } state) { continue; }

            bool enabled = IsEnabledRow(row);
            var report = enabled && solverIsCurrent ? solver?.GetReportForPackage(state.Package) : null;

            if (state.Badge is { } badge)
            {
                (string text, Color color) = !enabled ? ("", Color.Transparent) : report is null ? ("...", GUIStyle.TextColorDim) : GetBadge(report);
                badge.Text = text;
                badge.TextColor = color;

                // Makes it so empty badges don't prevent you from dragging the row 
                badge.CanBeFocused = text.Length > 0;
            }

            state.WhatIfShown = null;

            if (!enabled)
            {
                // Disabled rows have no symbol to hover so the what if text stays on the row
                row.ToolTip = Compose(state.BaseTooltip, "Hover to see what this mod would change if enabled.");
                state.HasWhatIfTooltip = true;
                if (state.Badge is not null) { state.Badge.ToolTip = ""; }
                continue;
            }

            // Put the game's tooltip back if we replaced it so fetched workshop descriptions are visible in the meantime
            if (state.HasWhatIfTooltip)
            {
                row.ToolTip = state.BaseTooltip;
                state.HasWhatIfTooltip = false;
            }
            if (state.Badge is { } symbol)
            {
                symbol.ToolTip = report is null ? Compose("", "Enhanced Mod List: analysing load order...") : BuildTooltip(state, report, null, includeBaseTooltip: false);
            }
        }
    }

    private static (string, Color) GetBadge(ModReport report)
    {
        if (report.IsRefused) { return ("X", GUIStyle.Red); }
        if (report.UnexpectedlyLoaded is not null) { return ("?", GUIStyle.Orange); }

        bool broken = report.Blocks.Count > 0 || report.RemovedBy.Count > 0;
        bool missingScriptRuntime = report.Scan.Scripts is { HasScriptFiles: true } && !report.ScriptRuntimeEnabled && !report.IsScriptRuntime;
        bool wins = report.WinsOver.Keys.Any(mod => !mod.IsCorePackage);
        bool loses = report.LosesTo.Count > 0;
        bool clears = report.Removes.Count > 0;

        if (broken) { return ("!", GUIStyle.Red); }
        if (missingScriptRuntime) { return ("lua", GUIStyle.Orange); }
        if (wins && loses) { return ("+/-", GUIStyle.Orange); }
        if (clears) { return ("!", GUIStyle.Orange); }
        if (wins) { return ("+", GUIStyle.Green); }
        if (loses) { return ("-", GUIStyle.Red); }

        return ("ok", Color.White);
    }

    // HIGHLIGHTING //

    private void DrawHighlight(SpriteBatch spriteBatch, GUICustomComponent component, RowState state)
    {
        if (focus is null || focusSolver is null) { return; }

        Color? color = state == focus ? GUIStyle.TextColorNormal : GetHighlightColor(focusSolver, focus.Package, state.Package);
        if (color is not { } highlightColor) { return; }

        GUI.DrawRectangle(spriteBatch, component.Rect, highlightColor * 0.12f, isFilled: true);
        GUI.DrawRectangle(spriteBatch, component.Rect, highlightColor, isFilled: false, thickness: 2);
    }

    private static Color? GetHighlightColor(ModInteractionSolver focusSolver, ModPackage focused, ModPackage other)
    {
        var relation = focusSolver.GetRelationBetween(focused, other);
        bool overwrites = relation.HasFlag(ModRelation.Overwrites);
        bool overwritten = relation.HasFlag(ModRelation.OverwrittenBy);

        if (relation.HasFlag(ModRelation.HardConflict) && focusSolver.GetReportForPackage(focused)?.RefusedBecause?.Existing.Package == other) { return GUIStyle.TextColorDim; }
        if ((relation & (ModRelation.HardConflict | ModRelation.Removes | ModRelation.RemovedBy)) != 0 || overwrites && overwritten) { return GUIStyle.Orange; }
        if (overwrites) { return GUIStyle.Green; }
        if (overwritten) { return GUIStyle.Red; }
        if ((relation & (ModRelation.BuildsOn | ModRelation.BuiltOnBy)) != 0) { return GUIStyle.Blue; }
        
        return null;
    }

    // TOOLTIPS //

    private static RichString BuildTooltip(RowState state, ModReport report, string? heading, bool includeBaseTooltip = true)
    {
        var builder = new StringBuilder();
        if (heading is not null) { builder.Append(Colorize(heading, "#E4D9A7")).Append('\n'); }

        foreach (var line in ReportFormatter.SummarizeReport(report, includeLegend: true))
        {
            builder.Append(Colorize(line.Text, GetToneColor(line.Tone))).Append('\n');
        }
        return Compose(includeBaseTooltip ? state.BaseTooltip : "", builder.ToString().TrimEnd(), alreadyRich: true);
    }

    private static RichString Compose(string baseTooltip, string text, bool alreadyRich = false)
    {
        string body = alreadyRich ? text : Escape(text);
        return RichString.Rich(string.IsNullOrWhiteSpace(baseTooltip) ? body : baseTooltip + "\n\n" + body);
    }

    private static string Colorize(string text, string hex) => $"‖color:{hex}‖{Escape(text)}‖color:end‖";

    /// <summary>Makes sure mod names don't include their own rich text tags</summary>
    private static string Escape(string text) => text.Replace("‖", "|");

    // Hex values of GUIStyle.Green / Red / Orange / Blue / TextColorDim / TextColorNormal
    private static string GetToneColor(Tone tone) => tone switch
    {
        Tone.Good => "#9AD5A3",
        Tone.Bad => "#F56969",
        Tone.Warning => "#F3A232",
        Tone.Info => "#7ED3E0",
        Tone.Muted => "#999999",
        Tone.Heading => "#FFFFFF",
        _ => "#E4D9A7"
    };
}
