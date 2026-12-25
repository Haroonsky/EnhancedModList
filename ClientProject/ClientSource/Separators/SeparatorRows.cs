using Barotrauma;
using Barotrauma.Steam;
using EnhancedModList.Safety;
using EnhancedModList.Separators;
using Microsoft.Xna.Framework;

namespace EnhancedModList.ModList;

/// <summary>
/// Handles seperator support in the mod list.
/// Since the game doesn't support this natively, the current separators are saved in EML's own Separators.xml.
/// Saved mod lists keep their own copy in their sidecar file, which replaces the current separators when the list is loaded (see ModListsWindow).
/// </summary>

internal sealed class SeparatorRows
{
    //In the plugins own save folder to prevent updates from deleting them 
    private static string SavePath => Path.Combine(ModListSettings.SaveFolder, "Separators.xml");

    private static readonly Color TitleColor = new(255, 214, 140);

    private static readonly Color RowTint = new(70, 110, 130, 110);

    private static SeparatorLayout? layout;

    private static SeparatorRows? current;

    private readonly WeakReference<MutableWorkshopMenu> menuReference;

    private readonly GUIListBox enabledList;

    private readonly GUIListBox disabledList;

    private readonly GUICustomComponent controller;

    private readonly GUIButton? addButton;

    /// <summary>The lists the last time we saved</summary>
    private string lastSignature = "";

    /// <summary>What a separator row stores in its UserData.</summary>
    internal sealed class SeparatorMarker(Separator separator)
    {
        public Separator Separator { get; } = separator;
    }

    private SeparatorRows(MutableWorkshopMenu menu)
    {
        menuReference = new WeakReference<MutableWorkshopMenu>(menu);
        enabledList = MenuAccess.GetEnabledList(menu);
        disabledList = MenuAccess.GetDisabledList(menu);

        var host = enabledList.Parent ?? enabledList;
        controller = new GUICustomComponent(new RectTransform(Vector2.Zero, host.RectTransform), onUpdate: (_, _) => PluginGuard.Run("updating the separators", Update))
        {
            CanBeFocused = false,
            IgnoreLayoutGroups = true
        };

        // "+ Separator" button on the right end of the "Enabled mods" heading, left of the game's info icon
        if (MenuAccess.GetEnabledListHeading(menu) is { } heading)
        {
            int iconSpace = heading.Rect.Height + GUI.IntScale(8);
            addButton = new GUIButton(new RectTransform(new Vector2(0.3f, 0.9f), heading.RectTransform, Anchor.CenterRight) { AbsoluteOffset = new Point(iconSpace, 0) }, "+ Separator", style: "GUIButtonSmall")
            {
                ToolTip = "Add a separator above the selected mod (or at the top). Right-click a separator to rename or delete it.",
                OnClicked = (_, _) =>
                {
                    PluginGuard.Run("adding a separator", () => AddSeparator());
                    return true;
                }
            };
        }
    }

    // ENTRY POINTS //

    /// <summary>Called from the Harmony postfix</summary>
    public static void OnListsPopulated(MutableWorkshopMenu menu)
    {
        layout ??= LoadLayout();
        if (current is null || !current.IsForMenu(menu))
        {
            current?.Detach();
            current = new SeparatorRows(menu);
        }
        current.Rebuild();
    }

    /// <summary>Removes our rows and button to let the pluging unload.</summary>
    public static void DetachAll()
    {
        current?.Detach();
        current = null;
        layout = null;
    }

    private bool IsForMenu(MutableWorkshopMenu menu) => menuReference.TryGetTarget(out var target) && ReferenceEquals(target, menu);

    private void Detach()
    {
        foreach (var list in new[] { enabledList, disabledList })
        {
            foreach (var row in list.Content.Children.Where(IsSeparatorRow).ToList()) { list.RemoveChild(row); }
            list.RecalculateChildren();
        }
        controller.Parent?.RemoveChild(controller);
        addButton?.Parent?.RemoveChild(addButton);
    }

    // BUILDING AND RECORDING THE LIST //

    private static bool IsSeparatorRow(GUIComponent row) => row.UserData is SeparatorMarker;

    private static string? GetModKey(GUIComponent row) => (row.UserData as ContentPackage)?.Path;

    /// <summary>Puts the saved separators into the freshly built enabled list.</summary>
    private void Rebuild()
    {
        if (layout is null) { return; }

        foreach (var row in enabledList.Content.Children.Where(IsSeparatorRow).ToList()) { enabledList.RemoveChild(row); }

        var modKeys = enabledList.Content.Children.Select(GetModKey).OfType<string>().ToList();
        var arranged = layout.Arrange(modKeys);
        for (int index = 0; index < arranged.Count; index++)
        {
            if (arranged[index].Separator is { } separator) { CreateRow(separator).RectTransform.RepositionChildInHierarchy(index); }
        }
        enabledList.RecalculateChildren();
        lastSignature = GetSignature();
    }

    private void Update()
    {
        // Unload if the plugin is disabled
        if (!PluginGuard.IsActive)
        {
            DetachAll();
            return;
        }

        if (layout is null) { return; }

        // Prevents separators from being dragged into the disabled list by simply moving them back to the bottom of the enabled list
        var strays = disabledList.Content.Children.Where(IsSeparatorRow).ToList();
        if (strays.Count > 0)
        {
            foreach (var row in strays)
            {
                // The same two steps the game uses to move rows between the lists
                disabledList.Content.RemoveChild(row);
                row.RectTransform.Parent = enabledList.Content.RectTransform;
            }
            disabledList.Deselect();
            disabledList.RecalculateChildren();
            enabledList.RecalculateChildren();
        }

        // Wait until a drag has finished before checking if the order changed
        if (enabledList.DraggedElement is not null || disabledList.DraggedElement is not null) { return; }

        string signature = GetSignature();
        if (signature == lastSignature) { return; }

        layout.Capture(GetCurrentRows());
        SaveLayout();
        lastSignature = signature;
    }

    private List<LayoutRow> GetCurrentRows()
    {
        var rows = new List<LayoutRow>();
        foreach (var row in enabledList.Content.Children)
        {
            if (row.UserData is SeparatorMarker marker) { rows.Add(LayoutRow.ForSeparator(marker.Separator)); }
            else if (GetModKey(row) is { } key) { rows.Add(LayoutRow.ForMod(key)); }
        }
        return rows;
    }

    private string GetSignature() => string.Join("|", enabledList.Content.Children.Select(row => row.UserData is SeparatorMarker marker ? $"#{marker.Separator.Id}:{marker.Separator.Title}" : GetModKey(row) ?? ""));

    // ROWS //

    private GUIFrame CreateRow(Separator separator)
    {
        // Same height and base style as a mod row so selecting and dragging looks the same
        var row = new GUIFrame(new RectTransform(new Vector2(1.0f, 0.08f), enabledList.Content.RectTransform), style: "ListBoxElement")
        {
            UserData = new SeparatorMarker(separator),
            Color = SeparatorColors.Get(separator.ColorIndex).RowTint,
            ToolTip = "Separator. Drag it like a mod; double-click to rename, right-click for more options."
        };

        new GUITextBlock(new RectTransform(new Vector2(0.95f, 1.0f), row.RectTransform, Anchor.Center), separator.Title, textColor: SeparatorColors.Get(separator.ColorIndex).TitleColor, font: GUIStyle.SubHeadingFont, textAlignment: Alignment.CenterLeft)
        {
            CanBeFocused = false
        };

        // Mouse handling the same way the game handles right-clicks on mod rows
        new GUICustomComponent(new RectTransform(Vector2.Zero, row.RectTransform), onUpdate: (_, _) => PluginGuard.Run("handling a click on a separator", () =>
        {
            if (GUI.MouseOn != row || enabledList.DraggedElement is not null) { return; }
            if (PlayerInput.SecondaryMouseButtonClicked()) { OpenContextMenu(separator); }
            else if (PlayerInput.DoubleClicked()) { AskToRename(separator); }
        }))
        {
            CanBeFocused = false
        };

        return row;
    }

    private void OpenContextMenu(Separator separator)
    {
        GUIContextMenu.CreateContextMenu(PlayerInput.MousePosition, separator.Title, null,
            new ContextMenuOption("Rename", isEnabled: true, () => PluginGuard.Run("renaming a separator", () => AskToRename(separator))),
            new ContextMenuOption("Add separator below", isEnabled: true, () => PluginGuard.Run("adding a separator", () => AddSeparator(below: separator))),
            new ContextMenuOption("Color", isEnabled: true, SeparatorColors.Presets
                .Select((preset, index) => new ContextMenuOption(preset.Name, isEnabled: index != separator.ColorIndex, () => PluginGuard.Run("coloring a separator", () => SetColor(separator, (byte)index))))
                .ToArray()),
            new ContextMenuOption("Delete separator", isEnabled: true, () => PluginGuard.Run("deleting a separator", () => DeleteSeparator(separator))));
    }

    // ACTIONS //

    /// <summary>Adds a separator above (or below) the selected row and then asks for a name.</summary>
    private void AddSeparator(Separator? below = null)
    {
        if (layout is null) { return; }

        int index = 0;
        if (below is not null && FindRow(below) is { } belowRow) { index = enabledList.Content.GetChildIndex(belowRow) + 1; }
        else if (enabledList.SelectedComponent is { } selected) { index = enabledList.Content.GetChildIndex(selected); }

        var separator = new Separator("New separator");
        layout.Separators.Add(separator);
        CreateRow(separator).RectTransform.RepositionChildInHierarchy(Math.Max(0, index));
        enabledList.RecalculateChildren();
        // Update() notices the new row next frame, records its position and saves

        AskToRename(separator);
    }

    private void SetColor(Separator separator, byte colorIndex)
    {
        separator.ColorIndex = colorIndex;
        SeparatorColors.Preset preset = SeparatorColors.Get(colorIndex);
        if (FindRow(separator) is { } row)
        {
            row.Color = preset.RowTint;
            if (row.GetChild<GUITextBlock>() is { } title)
            {
                title.TextColor = preset.TitleColor;
            }
        }
        // The color isn't part of the signature Update() watches, so save right away
        SaveLayout();
    }

    private void DeleteSeparator(Separator separator)
    {
        if (layout is null) { return; }

        layout.Separators.Remove(separator);
        if (FindRow(separator) is { } row)
        {
            enabledList.RemoveChild(row);
            enabledList.RecalculateChildren();
        }
    }

    /// <summary>The same dialog the game uses to rename local mods.</summary>
    private void AskToRename(Separator separator)
    {
        var messageBox = new GUIMessageBox("Rename separator", "", [TextManager.Get("Confirm"), TextManager.Get("Cancel")], minSize: new Point(0, GUI.IntScale(195)));
        var textBox = new GUITextBox(new RectTransform(Vector2.One, messageBox.Content.RectTransform), separator.Title);
        textBox.Select();

        bool Confirm()
        {
            string title = textBox.Text.Trim();
            if (title.Length == 0)
            {
                textBox.Flash();
                return false;
            }

            separator.Title = title;
            if (FindRow(separator)?.GetChild<GUITextBlock>() is { } text) { text.Text = title; }
            // The title is part of the signature so Update() saves the change next frame
            messageBox.Close();
            return true;
        }

        bool GuardedConfirm()
        {
            bool confirmed = false;
            PluginGuard.Run("renaming a separator", () => confirmed = Confirm());
            return confirmed;
        }

        textBox.OnEnterPressed = (_, _) => GuardedConfirm();
        messageBox.Buttons[0].OnClicked += (_, _) => GuardedConfirm();
        messageBox.Buttons[1].OnClicked += messageBox.Close;
    }

    private GUIComponent? FindRow(Separator separator) => enabledList.Content.Children.FirstOrDefault(row => row.UserData is SeparatorMarker marker && marker.Separator == separator);

    // SAVED MOD LISTS //

    /// <summary>A copy of the current separators, placed as they are in the enabled list right now. Mod keys are the packages' paths</summary>
    public static SeparatorLayout CaptureLayout()
    {
        layout ??= LoadLayout();

        // Records the rows as they are now, in case the per-frame update hasn't noticed a change yet
        if (current is not null)
        {
            layout.Capture(current.GetCurrentRows());
        }
        return SeparatorLayout.FromXml(layout.ToXml());
    }

    /// <summary>
    /// Replaces the current separators, e.g. with a loaded mod list's, and saves them. They're put into the list by the next OnListsPopulated
    /// </summary>
    public static void ReplaceLayout(SeparatorLayout newLayout)
    {
        layout = newLayout;
        SaveLayout();
    }

    // SAVING //

    private static SeparatorLayout LoadLayout()
    {
        try
        {
            return SeparatorLayout.Load(SavePath);
        }
        catch (Exception exception)
        {
            Plugin.DebugConsole.ThrowError($"Enhanced Mod List: couldn't read {SavePath}, starting without separators.", exception);
            return new SeparatorLayout();
        }
    }

    private static void SaveLayout()
    {
        try
        {
            layout?.Save(SavePath);
        }
        catch (Exception exception)
        {
            Plugin.DebugConsole.ThrowError($"Enhanced Mod List: couldn't save {SavePath}.", exception);
        }
    }
}
