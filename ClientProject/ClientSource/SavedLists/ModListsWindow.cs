using System.Diagnostics.CodeAnalysis;
using Barotrauma;
using Barotrauma.Steam;
using EnhancedModList.ModList;
using EnhancedModList.Safety;
using EnhancedModList.Separators;
using EnhancedModList.Utils;
using Microsoft.Xna.Framework;

namespace EnhancedModList.SavedLists;

/// <summary>
/// Implementation for the mod lists editor used to add, rename, delete and manage saved mod lists
/// </summary>

public enum PreviewSortMode // This is **technically** more of a format than a sort 
{
    /// <summary>Grouped into added, unchanged, removed, and missing, then sorted alphabetically</summary>
    Category,

    /// <summary>The lists own load order</summary>
    LoadOrder
}

internal sealed class ModListsWindow
{
    // CONSTANTS //

    private const string AddedStatus = "Would be enabled.";
    private const string UnchangedStatus = "Already enabled.";

    private WeakReference<MutableWorkshopMenu>? menuReference;

    private GUIButton? gameLoadButton;
    private GUIButton? gameSaveButton;
    private GUIButton? modListsButton;
    
    private readonly List<GUIMessageBox> openBoxes = [];

    private GUIListBox? listBox;
    private GUITextBox? searchBox;
    private GUILayoutGroup? previewLayout;
    private GUITextBlock? previewTitle;
    private GUITextBlock? containsText;
    private GUIListBox? previewList;
    private GUITextBox? nameBox;
    private GUIButton? importButton;
    private GUIButton? exportButton;

    private static PreviewSortMode previewSortMode = PreviewSortMode.Category;

    private GUIContextMenu? contextMenu;

    private readonly List<(GUITextBlock Row, ContentPackage Package, string Status)> rowsAwaitingDescription = [];

    private GUIComponent? hiddenSettingsMenu;
    private GUICustomComponent? settingsMenuWatcher;
    private StoredList? selected;

    // ATTACH //

    public void Attach(MutableWorkshopMenu menu)
    {
        if (modListsButton is not null)
        {
            return;
        }

        if (menu.modsListFilter.Parent?.Parent is not GUILayoutGroup filterRow || FindButton(filterRow, "OpenButton") is not { } foundLoadButton || FindButton(filterRow, "SaveButton") is not { } foundSaveButton)
        {
            return;
        }

        menuReference = new(menu);
        gameLoadButton = foundLoadButton;
        gameSaveButton = foundSaveButton;

        int index = filterRow.GetChildIndex(gameLoadButton);
        SetGameButtonsShown(false);

        modListsButton = new GUIButton(new RectTransform(new Vector2(0.225f, 1.0f), filterRow.RectTransform), "MOD LISTS")
        {
            ToolTip = "Save, load, import and export mod lists.",
            OnClicked = (GUIButton button, object userData) =>
            {
                PluginGuard.Run("opening the mod lists window", () => Open(focusNameBox: false));
                return true;
            }
        };
        modListsButton.RectTransform.RepositionChildInHierarchy(index);
        filterRow.Recalculate();

        SavedListStore.RemoveOrphans();
    }

    private void SetGameButtonsShown(bool shown)
    {
        foreach (GUIButton? button in new[] { gameLoadButton, gameSaveButton })
        {
            if (button is not null)
            {
                button.Visible = shown;
                button.IgnoreLayoutGroups = !shown;
            }
        }
    }

    private static GUIButton? FindButton(GUILayoutGroup filterRow, string style) => filterRow.Children.OfType<GUIButton>().FirstOrDefault(button => button.Style?.Identifier == style);

    private bool TryGetMenu([NotNullWhen(true)] out MutableWorkshopMenu? menu)
    {
        menu = null;
        return menuReference is not null && menuReference.TryGetTarget(out menu);
    }

    // WINDOW //

    private void Open(bool focusNameBox)
    {
        const float ColumnWidth = 0.5f;
        const string InfoTooltip = "Save your current mod list or select a saved one to see its contents. Right click a list to rename or delete it. Loading a list will download any missing mods available on the workshop. Mods will not be applied automatically.";
        const string DefaultNameTooltip = "The name to save the current mod list under.";

        if (!TryGetMenu(out MutableWorkshopMenu? menu))
        {
            return;
        }
        CloseAll();

        GUIMessageBox window = new("Mod lists", "", Array.Empty<LocalizedString>(), relativeSize: new Vector2(0.55f, 0.7f));
        openBoxes.Add(window);

        int spacing = GUI.IntScale(5);
        int bottomRowGap = GUI.IntScale(10);
        int padding = (int)(window.InnerFrame.Rect.Width * 0.025f);
        int bottomPadding = bottomRowGap + spacing;
        window.Content.AbsoluteSpacing = spacing;
        window.Content.RectTransform.SetPosition(Anchor.TopCenter);
        window.Content.RectTransform.AbsoluteOffset = new Point(0, padding);
        window.Content.RectTransform.NonScaledSize = new Point(window.InnerFrame.Rect.Width - padding * 2, window.InnerFrame.Rect.Height - padding - bottomPadding);

        HideSettingsMenu(menu, window);

        new GUICustomComponent(new RectTransform(Vector2.Zero, window.Content.RectTransform), onUpdate: (deltaTime, component) => PluginGuard.Run("updating the mod lists window", UpdatePreviewTooltips))
        {
            CanBeFocused = false,
            IgnoreLayoutGroups = true
        };

        window.Header.Font = GUIStyle.LargeFont;
        window.Header.TextAlignment = Alignment.CenterLeft;
        window.Header.CalculateHeightFromText();
        window.Header.RectTransform.MinSize = new Point(0, window.Header.Rect.Height);

        // ROW SIZES //

        int rowHeight = GUIStyle.GetComponentStyle("GUIButton")?.Height ?? GUI.IntScale(35);
        int bottomRowHeight = (int)(rowHeight * 1.25f);
        int contentHeight = window.Content.Rect.Height;
        // Header, columns, save row, gap and bottom row, with the layout's spacing between each of them
        int columnsHeight = contentHeight - window.Header.Rect.Height - rowHeight - bottomRowGap - bottomRowHeight - spacing * 4;
        float RelativeHeight(int pixels) => (float)pixels / contentHeight;

        // LIST AND PREVIEW //

        GUILayoutGroup columns = new(new RectTransform((1.0f, RelativeHeight(columnsHeight)), window.Content.RectTransform), isHorizontal: true)
        {
            Stretch = true,
            AbsoluteSpacing = spacing
        };

        GUILayoutGroup listLayout = new(new RectTransform((ColumnWidth, 1.0f), columns.RectTransform))
        {
            Stretch = true,
            AbsoluteSpacing = spacing
        };
        float searchHeight = (float)rowHeight / columnsHeight;
        searchBox = CreateSearchBox(listLayout, searchHeight, InfoTooltip);
        searchBox.ToolTip = "Search for mod lists by their name.";
        searchBox.OnTextChanged += (GUITextBox textBox, string text) =>
        {
            PluginGuard.Run("searching the mod lists", ApplySearch);
            return true;
        };

        listBox = new GUIListBox(new RectTransform((1.0f, 1.0f - searchHeight), listLayout.RectTransform))
        {
            OnSelected = (GUIComponent component, object userData) =>
            {
                PluginGuard.Run("previewing a mod list", () => Select(userData as StoredList));
                return true;
            }
        };

        previewLayout = new GUILayoutGroup(new RectTransform((ColumnWidth, 1.0f), columns.RectTransform))
        {
            Stretch = true,
            AbsoluteSpacing = spacing
        };
        GUILayoutGroup titleRow = new(new RectTransform((1.0f, searchHeight), previewLayout.RectTransform), isHorizontal: true, childAnchor: Anchor.CenterLeft)
        {
            Stretch = true,
            RelativeSpacing = 0.02f
        };
        previewTitle = new GUITextBlock(new RectTransform((0.6f, 1.0f), titleRow.RectTransform), "", textAlignment: Alignment.CenterLeft)
        {
            OverflowClip = true
        };

        new GUITextBlock(new RectTransform((0.15f, 1.0f), titleRow.RectTransform), "Format by", font: GUIStyle.SmallFont, textAlignment: Alignment.CenterRight);
        GUIDropDown sortDropDown = new(new RectTransform((0.25f, 1.0f), titleRow.RectTransform), elementCount: 2);
        sortDropDown.AddItem("Category", PreviewSortMode.Category, "Groups the mods into added, unchanged, removed, and missing then sorts by name.");
        sortDropDown.AddItem("Load order", PreviewSortMode.LoadOrder, "Shows the mods in the lists own load order.");
        sortDropDown.SelectItem(previewSortMode);
        sortDropDown.OnSelected = (GUIComponent component, object userData) =>
        {
            previewSortMode = (PreviewSortMode)userData;
            PluginGuard.Run("sorting the mod list preview", () => ShowPreview(selected, ModListSnapshot.FromMenu(menu)));
            return true;
        };

        previewList = new GUIListBox(new RectTransform((1.0f, 1.0f - searchHeight), previewLayout.RectTransform));

        // SAVING //

        GUILayoutGroup saveRow = new(new RectTransform((1.0f, RelativeHeight(rowHeight)), window.Content.RectTransform), isHorizontal: true)
        {
            Stretch = true,
            AbsoluteSpacing = spacing
        };
        GUILayoutGroup saveCell = new(new RectTransform((ColumnWidth, 1.0f), saveRow.RectTransform), isHorizontal: true)
        {
            Stretch = true,
            RelativeSpacing = 0.02f
        };
        GUILayoutGroup previewOptionsCell = new(new RectTransform((ColumnWidth, 1.0f), saveRow.RectTransform), isHorizontal: true, childAnchor: Anchor.CenterLeft)
        {
            Stretch = true,
            RelativeSpacing = 0.02f
        };

        nameBox = new GUITextBox(new RectTransform((0.75f, 1.0f), saveCell.RectTransform), "")
        {
            ToolTip = DefaultNameTooltip
        };

        GUITextBlock namePlaceholder = new(new RectTransform(Vector2.One, nameBox.RectTransform), "Name...", textColor: Color.DarkGray * 0.6f, textAlignment: Alignment.CenterLeft)
        {
            CanBeFocused = false
        };
        nameBox.OnSelected += (sender, userData) => { namePlaceholder.Visible = false; };
        nameBox.OnDeselected += (sender, userData) => { namePlaceholder.Visible = string.IsNullOrEmpty(nameBox.Text); };

        nameBox.OnTextChanged += (GUITextBox textBox, string text) =>
        {
            namePlaceholder.Visible = text.Length == 0 && !textBox.Selected;
            string? problem = text.Length == 0 ? null : GetNameProblem(text);
            textBox.TextColor = problem is null ? GUIStyle.TextColorNormal : GUIStyle.Red;
            textBox.ToolTip = problem ?? DefaultNameTooltip;
            return true;
        };
        AddButton(saveCell, 0.25f, "Save", "Save the current mod list under the given name.", SaveCurrent);

        // MOD COUNT, IMPORT AND EXPORT //

        containsText = new GUITextBlock(new RectTransform((0.5f, 1.0f), previewOptionsCell.RectTransform), "", textAlignment: Alignment.CenterLeft);

        importButton = AddButton(previewOptionsCell, 0.25f, "Import", "Paste a mod list code to see its mods and load it.", OpenImportPrompt);
        exportButton = AddButton(previewOptionsCell, 0.25f, "Export", "Copy a code for the selected list to your clipboard, to share it with others.", ExportSelected);
        exportButton.Enabled = false;

        // CLOSE AND LOAD //

        new GUIFrame(new RectTransform((1.0f, RelativeHeight(bottomRowGap)), window.Content.RectTransform), style: null);
        GUILayoutGroup bottomRow = new(new RectTransform((1.0f, RelativeHeight(bottomRowHeight)), window.Content.RectTransform), isHorizontal: true)
        {
            Stretch = true,
            RelativeSpacing = 0.01f
        };
        AddButton(bottomRow, 1.0f, "Close", "Close without loading a list.", CloseAll);
        AddButton(bottomRow, 1.0f, "Load", "Load the selected list into the mod list without applying.", LoadSelected);

        selected = null;
        RebuildList(menu);

        if (focusNameBox)
        {
            nameBox.Select();
        }
    }

    private GUIButton AddButton(GUILayoutGroup row, float width, string text, string tooltip, Action action)
    {
        return new GUIButton(new RectTransform((width, 1.0f), row.RectTransform), text)
        {
            ToolTip = tooltip,
            OnClicked = (GUIButton button, object userData) =>
            {
                PluginGuard.Run($"using \"{text}\" in the mod lists window", action);
                return true;
            }
        };
    }

    private void CloseAll()
    {
        ShowSettingsMenu();

        foreach (GUIMessageBox box in openBoxes.Where(box => !box.Closed))
        {
            box.Close();
        }
        openBoxes.Clear();
        rowsAwaitingDescription.Clear();

        if (contextMenu is not null && GUIContextMenu.CurrentContextMenu == contextMenu)
        {
            GUIContextMenu.CurrentContextMenu = null;
        }
        contextMenu = null;
    }

    // UI METHODS //

    private void HideSettingsMenu(MutableWorkshopMenu menu, GUIMessageBox window)
    {
        ShowSettingsMenu();

        if (SettingsMenu.Instance?.mainFrame is not { Parent: { } settingsParent } mainFrame)
        {
            return;
        }

        GUIComponent settingsFrame = settingsParent.Parent is { } container && container == GUI.SettingsMenuContainer ? settingsParent : mainFrame;
        if (settingsFrame.Parent is not { } watcherParent)
        {
            return;
        }
        hiddenSettingsMenu = settingsFrame;
        hiddenSettingsMenu.Visible = false;

        settingsMenuWatcher = new GUICustomComponent(new RectTransform(Vector2.Zero, watcherParent.RectTransform), onUpdate: (deltaTime, component) =>
        {
            if (window.Closed)
            {
                PluginGuard.Run("showing the settings menu again", ShowSettingsMenu);
            }
        })
        {
            CanBeFocused = false
        };
    }

    private void ShowSettingsMenu()
    {
        if (hiddenSettingsMenu is not null)
        {
            hiddenSettingsMenu.Visible = true;
        }
        hiddenSettingsMenu = null;

        settingsMenuWatcher?.Parent?.RemoveChild(settingsMenuWatcher);
        settingsMenuWatcher = null;
    }

    // SEARCH //

    private static GUITextBox CreateSearchBox(GUILayoutGroup parent, float relativeHeight, string infoTooltip)
    {
        GUIFrame holder = new(new RectTransform((1.0f, relativeHeight), parent.RectTransform), style: null);

        int iconSize = holder.Rect.Height;
        new GUIImage(new RectTransform(new Point(iconSize), holder.RectTransform, Anchor.CenterRight), style: "GUIButtonInfo")
        {
            ToolTip = infoTooltip
        };

        // The search box and its placeholder leave room for the icon
        Point boxSize = new(holder.Rect.Width - iconSize - GUI.IntScale(5), holder.Rect.Height);
        GUITextBox box = new(new RectTransform(boxSize, holder.RectTransform, Anchor.CenterLeft), "", createClearButton: true);
        GUITextBlock placeholder = new(new RectTransform(boxSize, holder.RectTransform, Anchor.CenterLeft), TextManager.Get("Search") + TextManager.Get("ellipsis"), textColor: Color.DarkGray * 0.6f, textAlignment: Alignment.CenterLeft)
        {
            CanBeFocused = false
        };
        box.OnSelected += (sender, userData) => { placeholder.Visible = false; };
        box.OnDeselected += (sender, userData) => { placeholder.Visible = string.IsNullOrWhiteSpace(box.Text); };
        return box;
    }

    private string SearchText => searchBox?.Text.Trim() ?? "";

    private static bool ContainsText(string text, string search) => text.Contains(search, StringComparison.OrdinalIgnoreCase);

    private static bool MatchesSearch(StoredList stored, string search) => search.Length == 0 || ContainsText(stored.List.Name, search);

    private void ApplySearch()
    {
        if (listBox is null)
        {
            return;
        }

        string search = SearchText;
        foreach (GUIComponent row in listBox.Content.Children)
        {
            row.Visible = row.UserData is StoredList stored && MatchesSearch(stored, search);
        }
    }

    // MOD LISTS LIST //

    private void RebuildList(MutableWorkshopMenu menu)
    {
        const string DlcTagTooltip = "This list enables a DLC. Players who don't own them can still load the other mods in the list.";
        const string LocalTagTooltip = "This list uses local mods that aren't on the Steam Workshop. Sharing this list with a share code will not include local mods.";
        //const string ManualTagTooltip = "This list was saved with auto ordering turned off. Some mods might have additional requirements.";

        Color BackupColor = new(150, 200, 255);

        if (listBox is null)
        {
            return;
        }

        ModListSnapshot current = ModListSnapshot.FromMenu(menu);

        string? selectedPath = selected?.Storage.VanillaPath;
        listBox.ClearChildren();
        selected = null;

        StoredList? backup = PreviousListBackup.Load();
        foreach (StoredList stored in backup is null ? SavedListStore.LoadAll() : SavedListStore.LoadAll().Prepend(backup))
        {
            bool isBackup = stored == backup;
            ModListComparison comparison = ModListComparison.Compare(GetSnapshot(stored), current);

            string shownName = RichText.TruncateText(stored.List.Name);

            GUIFrame row = new(new RectTransform((1.0f, 0.09f), listBox.Content.RectTransform), style: "ListBoxElement")
            {
                UserData = stored,
                ToolTip = BuildListTooltip(stored, comparison, isBackup),
                OnSecondaryClicked = (GUIComponent component, object userData) =>
                {
                    PluginGuard.Run("opening a mod lists right click menu", () => OpenContextMenu(component));
                    return true;
                }
            };

            new GUITextBlock(new RectTransform(Vector2.One, row.RectTransform), shownName, textColor: isBackup ? BackupColor : null)
            {
                CanBeFocused = false
            };

            if (isBackup)
            {
                row.OnSecondaryClicked = null;
            }

            string infoText = comparison.IsIdentical ? "Current" : $"{GetSnapshot(stored).Mods.Count} mods";

            Color infoColor = comparison.IsIdentical || HasSameMods(comparison) ? GUIStyle.Green : comparison.Missing.Count > 0 || comparison.MissingCore is not null ? GUIStyle.Orange : Color.White;
            int rightOffset = AddRowLabel(row, infoText, infoColor, null, 0, fromLeft: false);
            if (GetSavedDate(stored, isBackup) is { } savedDate)
            {
                //rightOffset = AddRowLabel(row, TimeText.DateAndTime(savedDate), GUIStyle.TextColorDim, isBackup ? "When this backup was made." : "When this list was last saved.", rightOffset, fromLeft: false);
                rightOffset = AddRowLabel(row, TimeText.DateAndTime(savedDate), GUIStyle.TextColorDim, null, rightOffset, fromLeft: false);
            }

            (bool requiresDlc, bool hasLocalMods) = GetListFlags(stored);
            if (hasLocalMods)
            {
                rightOffset = AddRowLabel(row, "LOCAL", GUIStyle.Orange, LocalTagTooltip, rightOffset, fromLeft: false);
            }
            if (requiresDlc)
            {
                rightOffset = AddRowLabel(row, "DLC", GUIStyle.Blue, DlcTagTooltip, rightOffset, fromLeft: false);
            }
            if (GetSnapshot(stored).Core is { Source: not ModListEntrySource.Vanilla } listCore)
            {
                rightOffset = AddRowLabel(row, "CORE", Color.White, $"This list uses the core package \"{GetCoreName(listCore)}\" instead of the games own content.", rightOffset, fromLeft: false);
            }

            //if (GetSavedAutoOrder(stored) == false)
            //{
            //    AddRowLabel(row, "MANUAL", new Color(190, 140, 255), ManualTagTooltip, rightOffset, fromLeft: false);
            //}
        }

        string search = SearchText;
        foreach (GUIComponent row in listBox.Content.Children)
        {
            row.Visible = row.UserData is StoredList stored && MatchesSearch(stored, search);
        }

        // Keep the same list selected after saving, renaming and so on
        if (listBox.Content.Children.FirstOrDefault(row => selectedPath is not null && (row.UserData as StoredList)?.Storage.VanillaPath == selectedPath) is { } previousRow)
        {
            listBox.Select(listBox.Content.GetChildIndex(previousRow));
        }
        else
        {
            ShowPreview(null, current);
        }
    }

    // PREVIOUS LIST //

    private static BackupInfoExtra? GetBackupInfo(StoredList stored) => stored.List.Extras.Get<BackupInfoExtra>();

    /// <summary>Returns when the mod list was last edited on disk (Or when the backup was created for the previous list row)</summary>
    private static DateTime? GetSavedDate(StoredList stored, bool isBackup)
    {
        if (isBackup && GetBackupInfo(stored) is { } info && info.SavedAt != DateTime.MinValue)
        {
            return info.SavedAt.ToLocalTime();
        }
        try
        {
            return System.IO.File.Exists(stored.Storage.VanillaPath) ? System.IO.File.GetLastWriteTime(stored.Storage.VanillaPath) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// The first lines of the backups tooltip
    /// </summary>
    
    private static string DescribeBackup(StoredList stored)
    {
        string origin = GetBackupInfo(stored) switch
        {
            { Reason.Length: > 0 } info => $"Your mod list from before {info.Reason}, {TimeText.Ago(info.SavedAt)}.",
            { LoadedListName.Length: > 0 } info => $"Your mod list from before you loaded \"{info.LoadedListName}\", {TimeText.Ago(info.SavedAt)}.",
            _ => "Your mod list from before you last loaded a list."
        };
        return RichText.Colorize(origin, TextColors.White);
    }

    /// <summary>
    /// Returns two booleans, one for the list containing a dlc and another for the list containing local mods
    /// </summary>

    private static (bool RequiresDlc, bool HasLocalMods) GetListFlags(StoredList stored)
    {
        bool requiresDlc = false;
        bool hasLocalMods = false;
        foreach (ModListEntry entry in GetSnapshot(stored).Mods)
        {
            ContentPackage? package = entry.Resolve();
            if (IsDlc(stored, entry, package))
            {
                requiresDlc = true;
            }
            // Local copies of Workshop mods count as Workshop mods since GetSnapshot turns missing barotrauma mods with a known workshop id into workshop entries
            else if (entry.Source == ModListEntrySource.Local && (package is null || !package.TryExtractSteamWorkshopId(out _)))
            {
                hasLocalMods = true;
            }
        }
        return (requiresDlc, hasLocalMods);
    }

    
    private static int AddRowLabel(GUIComponent row, string text, Color color, string? tooltip, int offset, bool fromLeft)
    {
        int width = (int)GUIStyle.SmallFont.MeasureString(text).X + GUI.IntScale(10);
        _ = new GUITextBlock(new RectTransform(new Point(width, row.Rect.Height), row.RectTransform, fromLeft ? Anchor.CenterLeft : Anchor.CenterRight) { AbsoluteOffset = new Point(offset, 0) }, text, textColor: color, font: GUIStyle.SmallFont, textAlignment: fromLeft ? Alignment.CenterLeft : Alignment.CenterRight)
        {
            ToolTip = tooltip ?? string.Empty,
            CanBeFocused = tooltip is not null
        };

        return offset + width + GUI.IntScale(10);
    }

    // SEPARATORS //

    private static string GetPortableKey(ContentPackage package) => package.TryExtractSteamWorkshopId(out SteamWorkshopId? workshopId) ? $"workshop:{workshopId.Value}" : $"local:{package.Name}";

    private static SeparatorLayout ConvertKeys(SeparatorLayout source, Func<string, string?> convert)
    {
        SeparatorLayout converted = SeparatorLayout.FromXml(source.ToXml());
        foreach (Separator separator in converted.Separators)
        {
            List<string> members = separator.Members.Select(member => convert(member) ?? member).ToList();
            separator.Members.Clear();
            separator.Members.AddRange(members);
            if (separator.AfterKey is { } afterKey)
            {
                separator.AfterKey = convert(afterKey) ?? afterKey;
            }
        }
        return converted;
    }

    /// <summary>
    /// Stores the current separators in the lists sidecar file or removes them if there are none
    /// </summary>
    private static ModListExtras WithSeparators(ModListExtras extras)
    {
        SeparatorLayout current = SeparatorRows.CaptureLayout();
        if (current.Separators.Count == 0)
        {
            extras.Remove<SeparatorsExtra>();
            return extras;
        }

        Dictionary<string, string> portableKeysByPath = new(StringComparer.OrdinalIgnoreCase);
        foreach (ContentPackage package in ContentPackageManager.AllPackages)
        {
            portableKeysByPath.TryAdd(package.Path, GetPortableKey(package));
        }
        extras.Set(new SeparatorsExtra { Layout = ConvertKeys(current, key => portableKeysByPath.GetValueOrDefault(key)) });
        return extras;
    }

    // AUTO ORDERING //

    /// <summary>Records whether Barotraumas auto ordering is on or not</summary>
    private static ModListExtras WithAutoOrder(ModListExtras extras)
    {
        extras.Set(new AutoOrderExtra { Enabled = GameSettings.CurrentConfig.AutoOrderModList });
        return extras;
    }

    internal static ModListExtras WithListData(ModListExtras extras, ModListSnapshot snapshot) => WithAutoOrder(WithSeparators(WithModInfo(extras, snapshot)));

    /// <summary>
    /// Whether the list turns auto ordering on or off or null if it was saved without the setting
    /// </summary>
    private static bool? GetSavedAutoOrder(StoredList stored) => stored.List.Extras.Get<AutoOrderExtra>()?.Enabled;

    /// <summary>
    /// Turns auto ordering on or off through Barotraumas own tickbox to keep the UI updated
    /// </summary>
    private static void SetAutoOrder(MutableWorkshopMenu menu, bool enabled)
    {
        if (GameSettings.CurrentConfig.AutoOrderModList == enabled)
        {
            return;
        }

        // The tickbox sits in the same row as the search box and the Load and Save buttons
        if (menu.modsListFilter.Parent?.Parent is GUILayoutGroup filterRow && filterRow.Children.OfType<GUITickBox>().FirstOrDefault() is { } autoOrderBox)
        {
            autoOrderBox.Selected = enabled;
            return;
        }
        GameSettings.SetCurrentConfig(GameSettings.CurrentConfig with { AutoOrderModList = enabled });
        GameSettings.SaveCurrentConfig();
    }

    private static SeparatorLayout? GetSavedSeparators(StoredList stored)
    {
        if (stored.List.Extras.Get<SeparatorsExtra>() is not { } separatorsExtra)
        {
            return null;
        }

        Dictionary<string, string> pathsByPortableKey = new(StringComparer.OrdinalIgnoreCase);
        foreach (ContentPackage package in GetSnapshot(stored).Mods.Select(entry => entry.Resolve()).OfType<ContentPackage>().Concat(ContentPackageManager.AllPackages))
        {
            pathsByPortableKey.TryAdd(GetPortableKey(package), package.Path);
        }
        return ConvertKeys(separatorsExtra.Layout, key => pathsByPortableKey.GetValueOrDefault(key));
    }

    // SAVED MOD INFO //

    /// <summary>
    /// Returns a snapshot of the sotred mod list filtering by added, missing, unchanged mods etc
    /// </summary>
   
    private static ModListSnapshot GetSnapshot(StoredList stored)
    {
        ModListSnapshot snapshot = stored.List.Snapshot;
        ModListEntry core = snapshot.Core;
        List<ModListEntry> mods = [.. snapshot.Mods];

        //Fall back to the games default core package behaviour if the sidecar file doesn't name one
        if (stored.List.Extras.Get<CorePackageExtra>() is { Core: { Source: not ModListEntrySource.Vanilla } } coreExtra && !coreExtra.Matches(core))
        {
            int coreIndex = mods.FindIndex(entry => entry.Resolve() is null && coreExtra.Matches(entry));
            if (coreIndex >= 0)
            {
                core = mods[coreIndex];
                mods.RemoveAt(coreIndex);
            }
        }

        if (stored.List.Extras.Get<LocalWorkshopIdsExtra>() is { } localIds)
        {
            mods = mods
                .Select(entry => entry.Source == ModListEntrySource.Local && entry.Resolve() is null && localIds.IdsByName.TryGetValue(entry.Name, out ulong workshopId)
                    ? new ModListEntry(ModListEntrySource.Workshop, entry.Name, workshopId)
                    : entry)
                .ToList();
        }
        return new ModListSnapshot(snapshot.Name, snapshot.FilePath, core, mods);
    }

    private static bool IsDlc(StoredList stored, ModListEntry entry, ContentPackage? package) => package is not null ? package.SteamDlcAppId.IsSome() : stored.List.Extras.Get<RequiredDlcsExtra>()?.AppIdsByName.ContainsKey(entry.Name) == true;

    /// <summary>
    /// Records which local mods are copies of Workshop mods and which entries are DLCs in the given mod list and returns them
    /// </summary>

    private static ModListExtras WithModInfo(ModListExtras extras, ModListSnapshot snapshot)
    {
        LocalWorkshopIdsExtra? oldIds = extras.Get<LocalWorkshopIdsExtra>();
        RequiredDlcsExtra? oldDlcs = extras.Get<RequiredDlcsExtra>();
        LocalWorkshopIdsExtra ids = new();
        RequiredDlcsExtra dlcs = new();

        foreach (ModListEntry entry in snapshot.Mods.Where(entry => entry.Source == ModListEntrySource.Local))
        {
            ContentPackage? package = entry.Resolve();
            if (package is not null && package.SteamDlcAppId.TryUnwrap(out Steamworks.AppId appId))
            {
                dlcs.AppIdsByName[entry.Name] = appId.Value;
            }
            else if (package is not null && package.TryExtractSteamWorkshopId(out SteamWorkshopId? workshopId))
            {
                ids.IdsByName[entry.Name] = workshopId.Value;
            }
            else if (package is null)
            {
                if (oldDlcs is not null && oldDlcs.AppIdsByName.TryGetValue(entry.Name, out uint oldAppId))
                {
                    dlcs.AppIdsByName[entry.Name] = oldAppId;
                }
                if (oldIds is not null && oldIds.IdsByName.TryGetValue(entry.Name, out ulong oldWorkshopId))
                {
                    ids.IdsByName[entry.Name] = oldWorkshopId;
                }
            }
        }

        if (ids.IdsByName.Count > 0)
        {
            extras.Set(ids);
        }
        else
        {
            extras.Remove<LocalWorkshopIdsExtra>();
        }
        if (dlcs.AppIdsByName.Count > 0)
        {
            extras.Set(dlcs);
        }
        else
        {
            extras.Remove<RequiredDlcsExtra>();
        }

        // Only modded core packages need recording. Without an entry, a vanilla core is what the game assumes anyway
        if (snapshot.Core.Source != ModListEntrySource.Vanilla && snapshot.Core.Resolve() is CorePackage)
        {
            extras.Set(new CorePackageExtra { Core = snapshot.Core });
        }
        else if (snapshot.Core.Source == ModListEntrySource.Vanilla)
        {
            extras.Remove<CorePackageExtra>();
        }
        return extras;
    }

    private void Select(StoredList? stored)
    {
        if (!TryGetMenu(out MutableWorkshopMenu? menu))
        {
            return;
        }

        selected = stored;
        if (exportButton is not null)
        {
            exportButton.Enabled = stored is not null;
        }
        if (stored is not null && nameBox is not null)
        {
            nameBox.Text = stored.List.Name;
        }
        ShowPreview(stored, ModListSnapshot.FromMenu(menu));
    }

    // RIGHT COLUMN //

    private void ShowPreview(StoredList? stored, ModListSnapshot current)
    {
        if (previewTitle is null || previewList is null)
        {
            return;
        }

        previewList.ClearChildren();
        rowsAwaitingDescription.Clear();
        if (stored is null)
        {
            previewTitle.Font = GUIStyle.Font;
            previewTitle.TextColor = GUIStyle.TextColorDim;
            previewTitle.Text = "Select a mod list to inspect its contents.";
            if (containsText is not null)
            {
                containsText.Text = "";
            }
            return;
        }

        ModListComparison comparison = ModListComparison.Compare(GetSnapshot(stored), current);
        previewTitle.Font = GUIStyle.SubHeadingFont;
        previewTitle.TextColor = GUIStyle.TextColorNormal;
        previewTitle.Text = stored.List.Name;

        if (containsText is not null)
        {
            containsText.Text = $"Contains {GetSnapshot(stored).Mods.Count} mods";
        }

        if (previewSortMode == PreviewSortMode.LoadOrder)
        {
            ShowLoadOrder(stored, comparison);
        }
        else
        {
            ShowCategories(stored, comparison);
        }

        previewList.BarScroll = 0.0f;
    }

    private static string GetMissingStatus(StoredList stored, ModListEntry entry) => IsDlc(stored, entry, null)
        ? "You do not own this DLC. Loading the list skips it."
        : entry.Source == ModListEntrySource.Workshop ? $"Not installed (Workshop ID {entry.WorkshopId})." : "Not installed. Loading the list skips it.";

    private static string GetMissingCoreStatus(ModListEntry core) => core.Source == ModListEntrySource.Workshop
        ? "The lists core package isn't installed."
        : "The lists core package isn't installed and isn't on the Steam Workshop. Loading the list keeps your current core package.";


    /// <summary>
    /// Grouped by what loading the list would change, then alphabetically
    /// </summary>

    private void ShowCategories(StoredList stored, ModListComparison comparison)
    {
        const string RemovedStatus = "Would be disabled.";

        HashSet<ContentPackage> toEnable = [.. comparison.ToEnable];
        List<ContentPackage> listed = GetSnapshot(stored).Mods.Select(entry => entry.Resolve()).OfType<ContentPackage>().ToList();
        List<ContentPackage> added = listed.Where(package => toEnable.Contains(package)).OrderBy(package => package.Name, StringComparer.OrdinalIgnoreCase).ToList();
        List<ContentPackage> unchanged = listed.Where(package => !toEnable.Contains(package)).OrderBy(package => package.Name, StringComparer.OrdinalIgnoreCase).ToList();
        List<ContentPackage> removed = comparison.ToDisable.OrderBy(package => package.Name, StringComparer.OrdinalIgnoreCase).ToList();
        List<ModListEntry> missing = comparison.Missing.OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ToList();

        if (added.Count > 0)
        {
            AddPreviewHeading($"{added.Count} ADDED", GUIStyle.Green);
            foreach (ContentPackage package in added)
            {
                AddPreviewRow("+ " + package.Name, GUIStyle.Green, AddedStatus, package);
            }
        }
        if (removed.Count > 0)
        {
            AddPreviewHeading($"{removed.Count} REMOVED", GUIStyle.Red);
            foreach (ContentPackage package in removed)
            {
                AddPreviewRow("- " + package.Name, GUIStyle.Red, RemovedStatus, package);
            }
        }
        if (missing.Count > 0 || comparison.MissingCore is not null)
        {
            AddPreviewHeading($"{missing.Count + (comparison.MissingCore is null ? 0 : 1)} MISSING", GUIStyle.Orange);
            if (comparison.MissingCore is { } missingCore)
            {
                AddPreviewRow(GetMissingCoreLabel(missingCore), GUIStyle.Orange, GetMissingCoreStatus(missingCore), null);
            }
            foreach (ModListEntry entry in missing)
            {
                AddPreviewRow("! " + entry.Name + (IsDlc(stored, entry, null) ? " (DLC not owned)" : ""), GUIStyle.Orange, GetMissingStatus(stored, entry), null);
            }
        }
        if (unchanged.Count > 0)
        {
            AddPreviewHeading($"{unchanged.Count} UNCHANGED", GUIStyle.TextColorNormal);
            foreach (ContentPackage package in unchanged)
            {
                AddPreviewRow("  " + package.Name, GUIStyle.TextColorNormal, UnchangedStatus, package);
            }
        }
    }

    ///<summary>
    /// Displays the mod lists mods in their saved load order
    ///</summary>
    private void ShowLoadOrder(StoredList stored, ModListComparison comparison)
    {
        if (comparison.MissingCore is { } missingCore)
        {
            AddPreviewRow(GetMissingCoreLabel(missingCore), GUIStyle.Orange, GetMissingCoreStatus(missingCore), null);
        }

        HashSet<ContentPackage> toEnable = [.. comparison.ToEnable];

        IReadOnlyList<ModListEntry> mods = GetSnapshot(stored).Mods;
        for (int i = 0; i < mods.Count; i++)
        {
            ModListEntry entry = mods[i];

            if (entry.Resolve() is not ContentPackage package)
            {
                AddPreviewRow($"{i + 1}) " + "! " + entry.Name + (IsDlc(stored, entry, null) ? " (DLC not owned)" : ""), GUIStyle.Orange, GetMissingStatus(stored, entry), null);
            }
            else if (toEnable.Contains(package))
            {
                AddPreviewRow($"{i + 1}) " + "+ " + package.Name, GUIStyle.Green, AddedStatus, package);
            }
            else
            {
                AddPreviewRow($"{i + 1}) " + "  " + package.Name, GUIStyle.TextColorNormal, UnchangedStatus, package);
            }
        }
    }

    private void AddPreviewHeading(string text, Color color)
    {
        if (previewList is null)
        {
            return;
        }
        new GUITextBlock(new RectTransform((1.0f, 0.07f), previewList.Content.RectTransform), text, textColor: color, font: GUIStyle.SubHeadingFont)
        {
            CanBeFocused = false
        };
    }

    private void AddPreviewRow(string text, Color color, string status, ContentPackage? package)
    {
        if (previewList is null)
        {
            return;
        }

        GUITextBlock row = new(new RectTransform((1.0f, 0.06f), previewList.Content.RectTransform), text, textColor: color, font: GUIStyle.SmallFont)
        {
            ToolTip = BuildModTooltip(package, status)
        };

        if (package is not null && package.SteamDlcAppId.IsSome())
        {
            new GUITextBlock(new RectTransform(Vector2.One, row.RectTransform), "dlc", textColor: GUIStyle.Blue, font: GUIStyle.SmallFont, textAlignment: Alignment.CenterRight)
            {
                CanBeFocused = false
            };
        }

        // Request workshop item info from the game if it doesn't exist yet
        if (package is not null && !WorkshopInfo.HasData(package))
        {
            WorkshopInfo.RequestIfNeeded(package);
            rowsAwaitingDescription.Add((row, package, status));
        }
    }

    // TOOLTIPS //

    /// <summary>Returns the appropriate tooltip for a mod in the mod list content list</summary>
    private static RichString BuildModTooltip(ContentPackage? package, string status)
    {
        string statusLine = RichText.Colorize(status, TextColors.Muted);
        if (package is not null && WorkshopInfo.GetDescription(package) is { } description)
        {
            return RichString.Rich(RichText.Escape(description) + "\n\n" + statusLine);
        }
        return RichString.Rich(statusLine);
    }

    private void UpdatePreviewTooltips()
    {
        for (int index = rowsAwaitingDescription.Count - 1; index >= 0; index--)
        {
            (GUITextBlock row, ContentPackage package, string status) = rowsAwaitingDescription[index];
            if (WorkshopInfo.HasData(package) || package.UgcItemStatus == ContentPackage.UgcStatus.Unavailable)
            {
                row.ToolTip = BuildModTooltip(package, status);
                rowsAwaitingDescription.RemoveAt(index);
            }
        }
    }

    /// <summary>Returns the appropriate tooltip for a mod list row</summary>
    private static RichString BuildListTooltip(StoredList stored, ModListComparison comparison, bool isBackup)
    {
        string name = RichText.Colorize(stored.List.Name, TextColors.Normal);
        
        // The separators are part of what the list contains, so they go right under its mod count
        int separatorCount = stored.List.Extras.Get<SeparatorsExtra>()?.Layout.Separators.Count ?? 0;
        string separatorLine = separatorCount == 0 ? "" : "\n" + RichText.Colorize(separatorCount == 1 ? "Also: 1 separator" : $"Also: {separatorCount} separators", TextColors.Muted);

        string changes = RichText.Colorize($"Contains {GetSnapshot(stored).Mods.Count} mods", TextColors.White) + separatorLine + "\n\n"
            + RichText.Colorize($"Adds: {comparison.ToEnable.Count}", TextColors.Green) + "\n"
            + RichText.Colorize($"Removes: {comparison.ToDisable.Count}", TextColors.Red) + "\n"
            + RichText.Colorize($"Missing: {comparison.Missing.Count}", TextColors.Orange)
            + (comparison.MissingCore is { } missingCore ? "\n" + RichText.Colorize($"Missing core package: {GetCoreName(missingCore)}", TextColors.Orange) : "");

        if (GetSavedAutoOrder(stored) == false)
        {
            changes += "\n\n" + RichText.Colorize("This mod list has auto ordering disabled.", TextColors.Purple);
        }

        if (comparison.IsIdentical)
        {
            changes += "\n\n" + RichText.Colorize("Matches your current mod list.", TextColors.Muted);
        }
        else if (HasSameMods(comparison))
        {
            List<string> notes = [];

            if (comparison.OrderChanged)
            {
                notes.Add("Different load order compared to your current mod list.");
            }
            if (comparison.CoreChanged)
            {
                notes.Add("Different core package compared to your current mod list.");
            }

            changes += "\n\n" + RichText.Colorize(string.Join("\n", notes), TextColors.Muted);
        }

        return RichString.Rich(isBackup ? $"{name}\n\n{DescribeBackup(stored)}\n\n{changes}" : $"{name}\n\n{changes}");
    }

    /// <summary>Returns true if a mod lists mods match, excluding their load order and the core package</summary>
    private static bool HasSameMods(ModListComparison comparison) => !comparison.IsIdentical && comparison.ToEnable.Count == 0 && comparison.ToDisable.Count == 0 && comparison.Missing.Count == 0 && comparison.MissingCore is null;

    // CORE PACKAGE //
    private static string GetCoreName(ModListEntry core) => string.IsNullOrEmpty(core.Name) ? "Unknown core package" : core.Name;

    private static string GetMissingCoreLabel(ModListEntry core) => "! " + GetCoreName(core) + " (core package)";

    // ACTIONS //
    private void SaveCurrent()
    {
        if (nameBox is null || !TryGetMenu(out MutableWorkshopMenu? menu))
        {
            return;
        }

        string name = nameBox.Text;
        if (GetNameProblem(name) is { } problem)
        {
            DisplayNameError(problem);
            return;
        }
        if (SavedListStore.FindByName(name) is { } existing)
        {
            Confirm($"A mod list named \"{existing.List.Name}\" already exists. Overwrite it with the current mod list?", "Overwrite", () => WriteCurrent(menu, name, existing.List.Extras));
            return;
        }
        WriteCurrent(menu, name, new ModListExtras());
    }

    private void WriteCurrent(MutableWorkshopMenu menu, string name, ModListExtras extras)
    {
        try
        {
            ModListSnapshot snapshot = ModListSnapshot.FromMenu(menu);
            selected = SavedListStore.Save(name, snapshot, WithAutoOrder(WithSeparators(WithModInfo(extras, snapshot))));
            ShowStatus($"Saved \"{name}\".", GUIStyle.Green);
        }
        catch (InvalidListNameException exception)
        {
            DisplayNameError(exception.Message);
            return;
        }
        catch (Exception exception)
        {
            ShowStatus($"Couldn't save \"{name}\": {exception.Message}", GUIStyle.Red);
            return;
        }
        RebuildList(menu);
    }

    private void LoadSelected()
    {
        if (selected is not { } stored)
        {
            ShowStatus("Select a mod list to load.", GUIStyle.Orange);
            return;
        }
        if (!TryGetMenu(out MutableWorkshopMenu? menu))
        {
            return;
        }
        
        if (OfferDownloads(menu, stored)) { return; }

        LoadIntoMenu(menu, stored);
        CloseAll();
    }

    // SHARE CODES //
    private void ExportSelected()
    {
        if (selected is not { } stored)
        {
            ShowStatus("Select a mod list to export.", GUIStyle.Orange);
            return;
        }

        ShareCode.EncodeResult result = ShareCode.Encode(stored.List);
        Clipboard.SetText(result.Code);

        Notify("Export mod list", DescribeExport(stored, result));
    }

    /// <summary>Returns the appropriate export popup text based on the given encoder result</summary>
    private static string DescribeExport(StoredList stored, ShareCode.EncodeResult result)
    {
        List<string> parts = [$"The code for \"{stored.List.Name}\" was copied to your clipboard."];
        if (result.SkippedMods > 0)
        {
            parts.Add($"{result.SkippedMods} local mods were left out during the export.");
        }
        if (result.SkippedCore)
        {
            parts.Add("The lists core package isn't available on the Steam Workshop and was left out.");
        }
        if (result.SkippedSeparators > 0)
        {
            parts.Add($"{result.SkippedSeparators} separators had none of the shared mods under them, so they were left out.");
        }
        return string.Join("\n\n", parts);
    }

    private void OpenImportPrompt()
    {
        GUIMessageBox box = new("Import mod list", "", new LocalizedString[] { "Import", "Cancel" }, relativeSize: new Vector2(0.4f, 0.2f))
        {
            DrawOnTop = true
        };
        openBoxes.Add(box);

        GUITextBox codeBox = new(new RectTransform((1.0f, 0.3f), box.Content.RectTransform), "")
        {
            ToolTip = $"Paste an export code starting with {ShareCode.Prefix} here"
        };
        GUITextBlock problemText = new(new RectTransform((1.0f, 0.2f), box.Content.RectTransform), "", textColor: GUIStyle.Red, font: GUIStyle.SmallFont, wrap: true);

        // Fill in a valid code that's already in the clipboard
        string clipboard = "";
        try
        {
            clipboard = Clipboard.GetText() ?? "";
        }
        catch (Exception)
        {
            // Some systems refuse clipboard access
        }
        if (ShareCode.IsValid(clipboard))
        {
            codeBox.Text = clipboard.Trim();
        }

        box.Buttons[0].OnClicked = (GUIButton button, object userData) =>
        {
            PluginGuard.Run("importing a mod list", () =>
            {
                if (!ShareCode.TryDecode(codeBox.Text, out SavedList? list, out string? error))
                {
                    codeBox.Flash(GUIStyle.Red);
                    problemText.Text = error;
                    return;
                }
                box.Close();
                ShowImported(list);
            });
            return true;
        };
        box.Buttons[1].OnClicked = box.Close;
        codeBox.Select();
    }

    /// <summary>
    /// Saves a given imported list with the other saved lists and selects it
    /// </summary>
    private void ShowImported(SavedList list)
    {
        if (!TryGetMenu(out MutableWorkshopMenu? menu))
        {
            return;
        }

        string name = GetFreeName(list.Name);
        try
        {
            selected = SavedListStore.Save(name, list.Snapshot, list.Extras);
        }
        catch (Exception exception)
        {
            Notify("Import", $"Couldn't save the imported list \"{name}\": {exception.Message}");
            return;
        }

        RebuildList(menu);
        GUI.AddMessage($"Imported \"{name}\". Press Load to use it.", GUIStyle.Green);
    }

    /// <summary>
    /// Returns an available name for the given target name.
    /// Ie "test (2)" if "test" is already takien
    /// </summary>
    private static string GetFreeName(string wantedName)
    {
        string baseName = ToolBox.RemoveInvalidFileNameChars(wantedName);

        string previous;
        do
        {
            previous = baseName;
            baseName = baseName.Trim().TrimEnd('.');
        }
        while (baseName != previous);

        if (baseName.Length == 0)
        {
            baseName = "Imported mod list";
        }

        string name = baseName;
        for (int number = 2; SavedListStore.FindByName(name) is not null; number++)
        {
            name = $"{baseName} ({number})";
        }
        return name;
    }

    // DOWNLOADING MISSING MODS //

    private static ModListSnapshot? pendingLoad;
    private static SeparatorLayout? pendingSeparators;
    private static bool? pendingAutoOrder;
    private static bool pendingDownloadsFinished;

    /// <summary>Offers to download the lists missing Workshop mods and returns true if the player accepts</summary>
    private bool OfferDownloads(MutableWorkshopMenu menu, StoredList stored)
    {
        ModListComparison loadComparison = ModListComparison.Compare(GetSnapshot(stored), ModListSnapshot.FromMenu(menu));

        List<ulong> missingIds = loadComparison.Missing
            .Concat(loadComparison.MissingCore is { } missingCore ? new[] { missingCore } : Array.Empty<ModListEntry>())
            .Where(entry => entry.Source == ModListEntrySource.Workshop && entry.WorkshopId != 0)
            .Select(entry => entry.WorkshopId)
            .Distinct()
            .ToList();
            
        if (missingIds.Count > 0 && SteamManager.IsInitialized)
        {
            AskToDownload(menu, stored, missingIds);
            return true;
        }
        return false;
    }

    private void AskToDownload(MutableWorkshopMenu menu, StoredList stored, List<ulong> missingIds)
    {
        GUIMessageBox box = new("Missing mods", $"{missingIds.Count} mods in \"{stored.List.Name}\" aren't installed.\n\nSubscribe to them on the Steam Workshop and download them before loading the list? Loading without them skips those mods.",
            new LocalizedString[] { "Download and load", "Load without them", "Cancel" })
        {
            DrawOnTop = true
        };
        openBoxes.Add(box);

        box.Buttons[0].OnClicked = (GUIButton button, object userData) =>
        {
            PluginGuard.Run("downloading missing mods", () => StartDownloads(stored, missingIds));
            return true;
        };
        box.Buttons[1].OnClicked = (GUIButton button, object userData) =>
        {
            PluginGuard.Run("loading a mod list", () =>
            {
                LoadIntoMenu(menu, stored);
                CloseAll();
            });
            return true;
        };
        box.Buttons[2].OnClicked = box.Close;
    }

    /// <summary>
    /// Subscribes to given list of missing mods and downloads them using Barotraumas built in download window for mod updates and server mods.
    /// </summary>

    private void StartDownloads(StoredList stored, List<ulong> missingIds)
    {
        CloseAll();
        pendingLoad = null;
        pendingSeparators = null;
        pendingAutoOrder = null;
        pendingDownloadsFinished = false;

        if (TryGetMenu(out MutableWorkshopMenu? menu) && !PreviousListBackup.IsBackup(stored))
        {
            BackupCurrent(menu, stored);
        }

        GUIMessageBox preparing = new("", TextManager.Get("PreparingWorkshopDownloads"), Array.Empty<LocalizedString>());
        TaskPool.Add("EnhancedModList.DownloadMissingMods", Task.WhenAll(missingIds.Select(id => SteamManager.Workshop.GetItem(id))), task =>
        {
            preparing.Close();
            PluginGuard.Run("downloading missing mods", () =>
            {
                if (!task.TryGetResult(out Option<Steamworks.Ugc.Item>[]? results))
                {
                    Notify("Missing mods", "Couldn't connect to the Steam Workshop. The list has not been loaded.");
                    return;
                }

                List<Steamworks.Ugc.Item> items = [];
                foreach (Option<Steamworks.Ugc.Item> result in results)
                {
                    if (result.TryUnwrap(out Steamworks.Ugc.Item item))
                    {
                        items.Add(item);
                    }
                }
                if (items.Count == 0)
                {
                    Notify("Missing mods", "The missing mods are not available on the Steam Workshop. The list has not been loaded.");
                    return;
                }

                if (!MutableWorkshopMenu.CheckIfCanSafelyUpdateFiles(items))
                {
                    return;
                }

                foreach (Steamworks.Ugc.Item item in items)
                {
                    item.Subscribe();
                }

                pendingLoad = GetSnapshot(stored);
                pendingSeparators = GetSavedSeparators(stored);
                pendingAutoOrder = GetSavedAutoOrder(stored);

                BulkDownloader.InitiateDownloads(items, onComplete: () => pendingDownloadsFinished = true);
            });
        });
    }

    /// <summary>
    /// Called whenever the Barotrauma rebuilds the mod list.
    /// </summary>

    public void OnListsPopulated(MutableWorkshopMenu menu)
    {
        if (pendingLoad is null || !pendingDownloadsFinished)
        {
            return;
        }

        ModListSnapshot snapshot = pendingLoad;
        pendingLoad = null;
        pendingDownloadsFinished = false;

        ApplyToMenu(menu, snapshot, pendingSeparators, pendingAutoOrder);
        pendingSeparators = null;
        pendingAutoOrder = null;
        DisabledModsCheck.Clear();
        ModListComparison result = ModListComparison.Compare(snapshot, ModListSnapshot.FromMenu(menu));
        int stillMissing = result.Missing.Count + (result.MissingCore is null ? 0 : 1);
        GUI.AddMessage(stillMissing == 0 ? $"Downloaded missing mods and loaded \"{snapshot.Name}\"." : $"Loaded \"{snapshot.Name}\". {stillMissing} mods are still missing.", stillMissing == 0 ? GUIStyle.Green : GUIStyle.Orange);
        WarnIfCoreMissing(snapshot);
    }

    /// <summary>
    /// Loads the given list and backs up the existing one to the previous list row 
    /// </summary>
    
    private static void LoadIntoMenu(MutableWorkshopMenu menu, StoredList stored)
    {
        ModListSnapshot snapshot = GetSnapshot(stored);
        SeparatorLayout? separators = GetSavedSeparators(stored);
        bool? autoOrder = GetSavedAutoOrder(stored);
        bool isBackup = PreviousListBackup.IsBackup(stored);

        bool backedUp = !isBackup && BackupCurrent(menu, stored);
        ApplyToMenu(menu, snapshot, separators, autoOrder);

        DisabledModsCheck.Clear();

        if (isBackup || backedUp)
        {
            GUI.AddMessage(isBackup ? "Your mod list has been restored to its previous backup." : $"Loaded \"{stored.List.Name}\". Your previous mod list has been saved as \"{PreviousListBackup.Name}\".", GUIStyle.Green);
        }

        WarnIfCoreMissing(snapshot);
    }

    /// <summary>
    /// Loads the list saved in the previous list row
    /// </summary>

    internal void RestorePreviousList(MutableWorkshopMenu menu)
    {
        if (PreviousListBackup.Load() is not { } backup)
        {
            DisabledModsCheck.Clear();
            return;
        }
        if (!OfferDownloads(menu, backup))
        {
            LoadIntoMenu(menu, backup);
        }
    }

    /// <summary>
    /// Saves the current list as the previous list row in the mod list menu.
    /// Skipped if the current list already matches that list.
    /// </summary>
    /// 
    private static bool BackupCurrent(MutableWorkshopMenu menu, StoredList loading)
    {
        ModListSnapshot current = ModListSnapshot.FromMenu(menu);
        if (ModListComparison.Compare(GetSnapshot(loading), current).IsIdentical)
        {
            return false;
        }

        try
        {
            PreviousListBackup.Save(current, WithAutoOrder(WithSeparators(WithModInfo(new ModListExtras(), current))), loading.List.Name);
            return true;
        }
        catch (Exception exception)
        {
            Plugin.DebugConsole.AddWarning($"Enhanced Mod List: couldn't back up the current mod list before loading \"{loading.List.Name}\": {exception.Message}");
            GUI.AddMessage("Failed to backup your previous mod list.", GUIStyle.Orange);
            return false;
        }
    }

    private static void WarnIfCoreMissing(ModListSnapshot snapshot)
    {
        if (snapshot.Core.Resolve() is null)
        {
            GUI.AddMessage($"\"{snapshot.Name}\" uses the core package \"{GetCoreName(snapshot.Core)}\", which isn't installed. Your current core package was kept.", GUIStyle.Orange);
        }
    }

    // RIGHT-CLICK MENU //
    private void OpenContextMenu(GUIComponent row)
    {
        if (listBox is null || row.UserData is not StoredList stored || PreviousListBackup.IsBackup(stored))
        {
            return;
        }

        // Select the list too, so the preview shows the one the menu is for
        listBox.Select(listBox.Content.GetChildIndex(row));
        contextMenu = GUIContextMenu.CreateContextMenu(
            new ContextMenuOption("Rename", true, () => PluginGuard.Run("renaming a mod list", () => OpenRenamePrompt(stored))),
            new ContextMenuOption("Delete", true, () => PluginGuard.Run("deleting a mod list", () => ConfirmDelete(stored))));
    }

    private void OpenRenamePrompt(StoredList stored)
    {
        GUIMessageBox box = new("Rename mod list", "", new LocalizedString[] { "Rename", "Cancel" }, relativeSize: new Vector2(0.4f, 0.2f))
        {
            // Shown on top of the mod lists window instead of waiting behind it
            DrawOnTop = true
        };
        openBoxes.Add(box);

        GUITextBox renameBox = new(new RectTransform((1.0f, 0.3f), box.Content.RectTransform), stored.List.Name);
        GUITextBlock problemText = new(new RectTransform((1.0f, 0.2f), box.Content.RectTransform), "", textColor: GUIStyle.Red, font: GUIStyle.SmallFont);
        renameBox.OnTextChanged += (GUITextBox textBox, string text) =>
        {
            problemText.Text = GetNameProblem(text) ?? "";
            return true;
        };

        box.Buttons[0].OnClicked = (GUIButton button, object userData) =>
        {
            PluginGuard.Run("renaming a mod list", () =>
            {
                if (TryRename(stored, renameBox.Text, out string? problem))
                {
                    box.Close();
                }
                else
                {
                    renameBox.Flash(GUIStyle.Red);
                    problemText.Text = problem;
                }
            });
            return true;
        };
        box.Buttons[1].OnClicked = box.Close;
        renameBox.Select();
    }

    private bool TryRename(StoredList stored, string newName, [NotNullWhen(false)] out string? problem)
    {
        problem = GetNameProblem(newName);
        if (problem is not null)
        {
            return false;
        }

        try
        {
            if (SavedListStore.Rename(stored, newName) is not { } renamed)
            {
                problem = $"A mod list named \"{newName}\" already exists.";
                return false;
            }
            selected = renamed;
            ShowStatus($"Renamed \"{stored.List.Name}\" to \"{newName}\".", GUIStyle.Green);
        }
        catch (InvalidListNameException exception)
        {
            problem = exception.Message;
            return false;
        }
        catch (Exception exception)
        {
            problem = $"Couldn't rename \"{stored.List.Name}\": {exception.Message}";
            return false;
        }

        if (TryGetMenu(out MutableWorkshopMenu? menu))
        {
            RebuildList(menu);
        }
        return true;
    }

    private void ConfirmDelete(StoredList stored)
    {
        if (!TryGetMenu(out MutableWorkshopMenu? menu))
        {
            return;
        }

        Confirm($"Delete \"{stored.List.Name}\"? This can't be undone.", "Delete", () =>
        {
            try
            {
                SavedListStore.Delete(stored);
                ShowStatus($"Deleted \"{stored.List.Name}\".", GUIStyle.Green);
            }
            catch (Exception exception)
            {
                ShowStatus($"Couldn't delete \"{stored.List.Name}\": {exception.Message}", GUIStyle.Red);
            }
            selected = null;
            RebuildList(menu);
        });
    }

    // LOADING //

    /// <summary>
    /// Puts a list into Barotraumas mod list the same way the game's own load dialog does
    /// </summary>
    private static void ApplyToMenu(MutableWorkshopMenu menu, ModListSnapshot snapshot, SeparatorLayout? separators, bool? autoOrder)
    {
        GUIListBox enabledList = menu.enabledRegularModsList;
        GUIListBox disabledList = menu.disabledRegularModsList;

        // Only mod rows move since separator rows are put back by SeparatorRows below
        Dictionary<RegularPackage, GUIComponent> rowsByPackage = [];
        foreach (GUIComponent row in enabledList.Content.Children.Concat(disabledList.Content.Children).ToList())
        {
            if (row.UserData is RegularPackage package)
            {
                rowsByPackage.TryAdd(package, row);
            }
        }

        enabledList.Deselect();
        disabledList.Deselect();

        HashSet<GUIComponent> enabledRows = [];
        foreach (ModListEntry entry in snapshot.Mods)
        {
            if (entry.Resolve() is RegularPackage package && rowsByPackage.TryGetValue(package, out GUIComponent? row) && enabledRows.Add(row))
            {
                row.RectTransform.Parent = enabledList.Content.RectTransform;
                row.RectTransform.SetAsLastChild();
            }
        }
        foreach (GUIComponent row in rowsByPackage.Values.Where(row => !enabledRows.Contains(row)))
        {
            row.RectTransform.Parent = disabledList.Content.RectTransform;
        }

        if (snapshot.Core.Resolve() is CorePackage core)
        {
            menu.enabledCoreDropdown.SelectItem(core);
        }

        enabledList.RecalculateChildren();
        disabledList.RecalculateChildren();

        // Lists saved without the setting leave it as it is
        if (autoOrder is bool enabled)
        {
            SetAutoOrder(menu, enabled);
        }

        SeparatorRows.ReplaceLayout(separators ?? new SeparatorLayout());
        SeparatorRows.OnListsPopulated(menu);
        SettingsMenu.Instance?.RefreshDlcTab();
        menu.UpdateModListItemVisibility();
    }

    // HELPERS //
    private void Confirm(string text, string confirmText, Action onConfirm)
    {
        GUIMessageBox box = new("Mod lists", text, new LocalizedString[] { confirmText, "Cancel" })
        {
            DrawOnTop = true
        };
        openBoxes.Add(box);
        box.Buttons[0].OnClicked = (GUIButton button, object userData) =>
        {
            PluginGuard.Run("confirming in the mod lists window", onConfirm);
            box.Close();
            return true;
        };
        box.Buttons[1].OnClicked = box.Close;
    }

    private static string? GetNameProblem(string name)
    {
        try
        {
            SavedListStore.VerifyFileName(name);
            return null;
        }
        catch (InvalidListNameException exception)
        {
            return exception.Message;
        }
    }

    /// <summary>Displays a popup error message and flashes the mod list name text box</summary>
    private void DisplayNameError(string problem)
    {
        nameBox?.Flash(GUIStyle.Red);
        Notify("Can't use this name", problem + "\n\nMod list names can't be empty, can't contain \\ / : * ? \" < > | or ;, and can't start or end with a space or end with a dot.");
    }

    private void ShowStatus(string text, Color color)
    {
        if (text.Length == 0)
        {
            return;
        }
        if (color == GUIStyle.Green)
        {
            GUI.AddMessage(text, color);
        }
        else
        {
            Notify("Mod lists", text);
        }
    }

    private void Notify(string header, string text)
    {
        GUIMessageBox box = new(header, text, new LocalizedString[] { "OK" })
        {
            DrawOnTop = true
        };
        openBoxes.Add(box);
        box.Buttons[0].OnClicked = box.Close;
    }

    // DETACH //
    public void Detach()
    {
        CloseAll();
        if (modListsButton?.Parent is GUILayoutGroup filterRow)
        {
            filterRow.RemoveChild(modListsButton);
            SetGameButtonsShown(true);
            filterRow.Recalculate();
        }

        gameLoadButton = null;
        gameSaveButton = null;
        modListsButton = null;
        menuReference = null;
        listBox = null;
        searchBox = null;
        previewLayout = null;
        previewTitle = null;
        containsText = null;
        previewList = null;
        nameBox = null;
        importButton = null;
        exportButton = null;
        selected = null;
    }
}
