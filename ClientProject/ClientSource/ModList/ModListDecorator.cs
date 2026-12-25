using System.Text;
using Barotrauma;
using Barotrauma.Steam;
using EnhancedModList.ModAnalyzer;
using EnhancedModList.Safety;
using EnhancedModList.SavedLists;
using EnhancedModList.Utils;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace EnhancedModList.ModList;

internal sealed class ModListDecorator
{
    private static ModListDecorator? current;
    private readonly ModListSorter disabledListSorter = new();
    private readonly ModListVisibility modListVisibility = new();
    private readonly ModListsWindow modListsWindow = new();


    //Used to update the extra content menu after a change
    private HashSet<ContentPackage> enabledDlcs = [];
    private HashSet<ContentPackage> GetEnabledDlcs() => [.. enabledList.Content.Children.Select(row => row.UserData).OfType<ContentPackage>().Where(package => package.SteamDlcAppId.IsSome())];


    private int appliedSubscriptionVersion = -1;

    // Warning about the whole list, right of the core package dropdown
    private GUIButton? listWarning;
    private GUITextBlock? listWarningSymbol;
    private GUITextBlock? listWarningLabel;
    /// <summary>What clicking the warning does, or null if it's only information</summary>
    private Action? listWarningAction;
    private int appliedDisabledModsVersion = -1;
    /// <summary>The game's refresh button, where the warning has to end</summary>
    private GUIButton? listWarningEnd;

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
    private ModInteractionSolver? appliedSolver;

    private bool appliedSolverIsCurrent;

    private int appliedVersion = -1;

    private string appliedKey = "";

    /// <summary>The mod whose relations are highlighted (hovered, dragged or selected).</summary>
    private RowState? focus;

    /// <summary>Solver used for the highlight: the visible one, or a what-if one for a disabled mod.</summary>
    private ModInteractionSolver? focusSolver;

    private sealed class RowState(ContentPackage gamePackage, ModPackage package, string baseTooltip)
    {
        /// <summary>Whether the tooltips were last built with fetched workshop data</summary>
        public bool HasWorkshopInfo { get; set; }

        public ContentPackage GamePackage { get; } = gamePackage;

        public ModPackage Package { get; } = package;

        /// <summary>What the game put in the tooltip (load errors, dependency warnings). We keep it on top.</summary>
        public string BaseTooltip { get; } = baseTooltip;

        public GUITextBlock? Badge { get; set; }

        public GUICustomComponent? Overlay { get; set; }

        public GUIComponent? Row { get; set; }

        /// <summary>The what-if report the tooltip of a disabled row was last built from.</summary>
        public ModReport? WhatIfShown { get; set; }

        // If the mod is a DLC such as Home&Harbor
        public bool IsDlc { get; set; }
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

        current.DecorateRows(menu);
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
            row.CanBeFocused = true;
            state.Badge?.Parent?.RemoveChild(state.Badge);
            if (state.Overlay is { } overlay) { row.RemoveChild(overlay); }
        }
        controller.Parent?.RemoveChild(controller);
        listWarning?.Parent?.RemoveChild(listWarning);
        listWarning = null;
        listWarningSymbol = null;
        listWarningLabel = null;
        listWarningEnd = null;
        listWarningAction = null;

        // Detach other UI patches
        disabledListSorter.Detach();
        modListVisibility.Detach();
        modListsWindow.Detach();

        if (menuReference.TryGetTarget(out var menu)) {
            menu.UpdateModListItemVisibility();
        }

        focus = null;
        focusSolver = null;
        solver = null;
    }

    // ROWS //

    private IEnumerable<GUIComponent> GetAllRows() => enabledList.Content.Children.Concat(disabledList.Content.Children);

    private static RowState? GetRowState(GUIComponent row) => row.Children.FirstOrDefault(child => child.UserData is RowState)?.UserData as RowState;

    private bool IsEnabledRow(GUIComponent row) => row.RectTransform.Parent == enabledList.Content.RectTransform;

    private void DecorateRows(MutableWorkshopMenu menu)
    {
        SubscriptionInfo.RequestSubscriptionInfo();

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

                // Makes the text badge appear before the games normal download/update buttons even though it's added after, unless it's a dlc
                 if (!gamePackage.SteamDlcAppId.IsSome()) { state.Badge.RectTransform.RepositionChildInHierarchy(content.CountChildren - 2); }
            }

            if (gamePackage.SteamDlcAppId.IsSome())
            {
                state.IsDlc = true;
            }
        }

        AttachListWarning(menu);
        disabledListSorter.Attach(menu);
        modListVisibility.Attach(menu);
        modListsWindow.Attach(menu);
        
        // Loads a list whose missing mods were just downloaded
        modListsWindow.OnListsPopulated(menu);

        // refresh badges and tooltips on the next update
        appliedKey = "";

        //Check if any dlcs were enabled/disabled and update barotraumas native extra content tab
        HashSet<ContentPackage> currentDlcs = GetEnabledDlcs();
        if (!currentDlcs.SetEquals(enabledDlcs))
        {
            enabledDlcs = currentDlcs;
            SettingsMenu.Instance?.RefreshDlcTab();
            menu.UpdateModListItemVisibility();
        }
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

        disabledListSorter.Update(menu);

        bool autoOrder = GameSettings.CurrentConfig.AutoOrderModList;
        var latest = analysisService.GetOrQueue(orderKey, order, urgent: true, knownLoaded, autoOrder);
        solverIsCurrent = latest is not null;
        if (latest is not null) { solver = latest; }

        // 2. Refresh badges and tooltips whenever a new result arrives or the order changes
        if (appliedVersion != analysisService.Version || appliedKey != orderKey || !ReferenceEquals(appliedSolver, solver) || appliedSolverIsCurrent != solverIsCurrent || appliedSubscriptionVersion != SubscriptionInfo.subscriptionInfoVersion || appliedDisabledModsVersion != DisabledModsCheck.Version)
        {
            RefreshRows();
            appliedSubscriptionVersion = SubscriptionInfo.subscriptionInfoVersion;
            appliedDisabledModsVersion = DisabledModsCheck.Version;
            appliedVersion = analysisService.Version;
            appliedKey = orderKey;
            appliedSolver = solver;
            appliedSolverIsCurrent = solverIsCurrent;
        }

        if (FindHoveredRow() is { } hoveredRow)
        {
            WorkshopInfo.RequestIfNeeded(hoveredRow.GamePackage);
            if (WorkshopInfo.HasData(hoveredRow.GamePackage) != hoveredRow.HasWorkshopInfo) { appliedVersion = -1; }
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
        if (focusSolver?.GetReportForPackage(focus.Package) is { } whatIf && focus.Badge is { } previewBadge && !ReferenceEquals(focus.WhatIfShown, whatIf))
        {
            previewBadge.ToolTip = BuildTooltip(focus, whatIf, "If enabled at the bottom of the list:", includeBaseTooltip: false);
            focus.WhatIfShown = whatIf;
        }
    }

    private RowState? FindFocus()
    {
        foreach (var list in new[] { enabledList, disabledList })
        {
            if (list.DraggedElement is { } dragged && GetRowState(dragged) is { } draggedState) { return draggedState; }
        }

        if (FindHoveredRow() is { } hoveredState) { return hoveredState; }

        foreach (var list in new[] { enabledList, disabledList })
        {
            if (list.SelectedComponent is { } selected && GetRowState(selected) is { } selectedState) { return selectedState; }
        }
        return null;
    }

    private void RefreshRows()
    {
        UpdateListInfoLabel();

        foreach (var row in GetAllRows())
        {
            if (GetRowState(row) is not { } state) { continue; }
            state.HasWorkshopInfo = WorkshopInfo.HasData(state.GamePackage);

            bool enabled = IsEnabledRow(row);
            var report = enabled && solverIsCurrent ? solver?.GetReportForPackage(state.Package) : null;
            (string text, Color color) = state.IsDlc ? ("dlc", GUIStyle.Blue) : !enabled ? ("?", Color.White) : report is null ? ("...", GUIStyle.TextColorDim) : GetBadge(report);

            if (state.Badge is { } badge)
            {

                badge.Text = text;
                badge.TextColor = color;

                // Makes it so empty badges don't prevent you from dragging the row 
                badge.CanBeFocused = text.Length > 0;
            }

            DateTime? SubscribedDate = SubscriptionInfo.GetSubscribedDate(state.GamePackage);

            row.ToolTip = BuildRowTooltip(state, state.Badge is null ? null : text, SubscribedDate);
            state.WhatIfShown = null;

            if (!enabled)
            {
                if (state.Badge is { } previewBadge) { previewBadge.ToolTip = Compose("", "Enhanced Mod List: working out what this mod would change if enabled..."); }
                continue;
            }

            if (state.Badge is { } symbol)
            {
                string? heading = state.IsDlc ? "DLCs can also be enabled/disabled using the Extra Content tab on the main menu.\n" : null;
                symbol.ToolTip = report is null ? BuildPendingTooltip(heading) : BuildTooltip(state, report, heading, includeBaseTooltip: false);
            }
        }
    }

    private static (string, Color) GetBadge(ModReport report)
    {
        if (report.IsRefused) { return ("X", GUIStyle.Red); }
        if (report.OrderCycle.Count > 0) { return ("order", GUIStyle.Orange); }
        if (report.UnexpectedlyLoaded is not null) { return ("!?", GUIStyle.Orange); }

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

    // LIST WARNING //

    /// <summary>
    /// A warning symbol and label right of the core package dropdown, on the empty left end of the row with the refresh and update buttons.
    /// It ignores the area's layout, so the game's buttons don't move. It's a button without a style, so a warning can do something when clicked
    /// </summary>
    private void AttachListWarning(MutableWorkshopMenu menu)
    {
        if (listWarning is not null || MenuAccess.GetAreaRightOfCoreDropdown(menu) is not { } area) { return; }

        listWarningEnd = MenuAccess.GetRefreshButton(area);
        // Same height as the game's button row, so it lines up with the dropdown. The width is fitted when it's shown
        listWarning = new GUIButton(new RectTransform(new Vector2(0.6f, 0.5f), area.RectTransform, Anchor.CenterLeft), style: null)
        {
            IgnoreLayoutGroups = true,
            Visible = false,
            OnClicked = (GUIButton button, object userData) =>
            {
                PluginGuard.Run("acting on the mod list warning", () => listWarningAction?.Invoke());
                return true;
            }
        };
        GUILayoutGroup content = new(new RectTransform(Vector2.One, listWarning.RectTransform), isHorizontal: true, childAnchor: Anchor.CenterLeft)
        {
            AbsoluteSpacing = GUI.IntScale(6),
            CanBeFocused = false
        };
        // Not focusable, so hovering and clicking reach the button
        listWarningSymbol = new GUITextBlock(new RectTransform(Vector2.One, content.RectTransform, scaleBasis: ScaleBasis.BothHeight), "!", textColor: GUIStyle.Orange, font: GUIStyle.SubHeadingFont, textAlignment: Alignment.Center)
        {
            CanBeFocused = false
        };
        listWarningLabel = new GUITextBlock(new RectTransform(new Vector2(0.9f, 1.0f), content.RectTransform), "", textColor: GUIStyle.Orange, font: GUIStyle.Font, textAlignment: Alignment.CenterLeft)
        {
            CanBeFocused = false
        };
    }

    /// <summary>Shows the most important problem/info relating to the list or hides when not applicable</summary>
    private void UpdateListInfoLabel()
    {
        if (listWarning is null || listWarningSymbol is null || listWarningLabel is null) { return; }

        IReadOnlyList<IReadOnlyList<ModPackage>> cycles = solverIsCurrent && solver is not null ? solver.OrderCycles : [];

        string? label = null;
        RichString? tooltip = null;
        Action? action = null;
        Color color = GUIStyle.Orange;
        bool showSymbol = true;

        if (DisabledModsCheck.Disabled is { Count: > 0 } disabled)
        {
            label = disabled.Count == 1 ? "1 mod was disabled" : $"{disabled.Count} mods were disabled";
            tooltip = DescribeDisabledMods(disabled);
            action = () =>
            {
                if (menuReference.TryGetTarget(out var menu)) { modListsWindow.RestorePreviousList(menu); }
            };
        }
        else if (cycles.Count > 0)
        {
            label = "Auto order conflict";
            tooltip = DescribeOrderLoops(cycles);
        }   else if (menuReference.TryGetTarget(out var menu) && SavedListStore.FindMatching(ModListSnapshot.FromMenu(menu)) is { } match)
        {
            label = $"Matches mod list: \"{RichText.TruncateText(match.List.Name)}\"";
            tooltip = Compose(match.List.Name, "Your current mods, their order and the core package match this saved list.");
            color = GUIStyle.Green;
            showSymbol = false;
        }

        listWarning.Visible = label is not null;
        listWarningAction = action;
        if (label is null || tooltip is null) { return; }

        if (listWarningEnd is not null && listWarning.Parent is { Rect.Width: > 0 } area)
        {
            float width = (listWarningEnd.Rect.X - GUI.IntScale(8) - area.Rect.X) / (float)area.Rect.Width;
            listWarning.RectTransform.RelativeSize = new Vector2(Math.Clamp(width, 0.1f, 1.0f), 0.5f);
        }

        listWarningLabel.Text = label;
        listWarning.ToolTip = tooltip;
        listWarningLabel.TextColor = color;
        listWarningSymbol.TextColor = color;
        listWarningSymbol.Visible = showSymbol;
    }

    private static RichString DescribeDisabledMods(IReadOnlyList<DisabledModsCheck.DisabledMod> disabled)
        => Compose("", $"The following mods have been disabled since the last time they were applied:\n{DisabledModsCheck.ListMods(disabled)}\n\nClick to revert to your previous mod list. Mods will not be applied again automatically.");

    private static RichString DescribeOrderLoops(IReadOnlyList<IReadOnlyList<ModPackage>> cycles)
    {
        string loops = string.Join("\n", cycles.Select(cycle => "- " + ReportFormatter.Names(cycle)));
        return Compose("", $"The order rules of the following mod pairs are incompatible and will disable auto ordering:\n{loops}\n\nDisable one mod in each or turn off auto ordering.");
    }

    private static RowState? FindHoveredRow()
    {
        for (var component = GUI.MouseOn; component is not null; component = component.Parent)
        {
            if (GetRowState(component) is { } hoveredState) { return hoveredState; }
        }
        return null;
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
        if (heading is not null) { builder.Append(RichText.Colorize(heading, TextColors.White)).Append('\n'); }

        var lines = ReportFormatter.SummarizeReport(report);

        if (report.HasAnyOverlapWithMods) { lines.Add(new(Tone.Muted, ReportFormatter.Legend)); }

        foreach (var line in lines)
        {
            builder.Append(RichText.Colorize(line.Text, TextColors.ForTone(line.Tone))).Append('\n');
        }

        return Compose(includeBaseTooltip ? state.BaseTooltip : "", builder.ToString().TrimEnd(), alreadyRich: true);
    }

    private static RichString BuildRowTooltip(RowState state, string? symbol, DateTime? subscribedDate)
    {
        var builder = new StringBuilder();

        if (symbol is not null)
        {
            builder.Append(RichText.Colorize($"Hover over the '{symbol}' symbol to view the mods interactions",  TextColors.ForTone(Tone.Muted))).Append('\n').Append('\n');
        }
    
        foreach (var line in WorkshopInfo.GetLines(state.GamePackage, state.Package.DefinesGameVersion))
        {
            builder.Append(RichText.Colorize(line.Text, TextColors.ForTone(line.Tone))).Append('\n');
        }
    
        if (WorkshopInfo.GetDescription(state.GamePackage) is { } description) { builder.Append('\n').Append(RichText.Escape(description)); }
    
        if (subscribedDate is not null) {
            builder.Append('\n').Append('\n');
            builder.Append(RichText.Colorize($"Subscribed since: {TimeText.Date(subscribedDate.Value)}", TextColors.ForTone(Tone.Muted)));
        }

        return Compose(state.BaseTooltip, builder.ToString().TrimEnd(), alreadyRich: true);
    }

    /// <summary>The symbol's tooltip while the load order is still being analysed, under the DLC note if there is one</summary>
    private static RichString BuildPendingTooltip(string? heading) => Compose("", (heading is null ? "" : heading + "\n") + "Enhanced Mod List: analysing load order...");

    private static RichString Compose(string baseTooltip, string text, bool alreadyRich = false)
    {
        string body = alreadyRich ? text : RichText.Escape(text);
        return RichString.Rich(string.IsNullOrWhiteSpace(baseTooltip) ? body : baseTooltip + "\n\n" + body);
    }

}
