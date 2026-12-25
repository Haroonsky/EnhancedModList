using Barotrauma;
using EnhancedModList.ModList;
using EnhancedModList.Separators;

namespace EnhancedModList.Safety;

/// <summary>
/// Makes sure the Enhanced Mod List plugin doesn't break the mod menu and leave the player unable to turn it off
/// Untested game versions and exceptions at runtime will automatically disable the new menu. 
/// The plugins interface with the games menu is also checked every time the plugin is loaded to prevent it from running entirely on an incompatible game version.
/// </summary>

internal static class PluginGuard
{
    private static bool isShuttingDown;

    /// <summary>Set at startup if the entire interface is compatible and the plugin is loaded.</summary>
    public static bool IsCompatible { get; private set; }

    public static bool IsActive => IsCompatible && !isShuttingDown && ModListSettings.Enabled.Value && (GameCompatibility.IsTestedGameVersion || ModListSettings.AllowUntestedGameVersions.Value);

    public static void MarkCompatible() => IsCompatible = true;

    /// <summary>Why the plugin is off right now, or null if it's on.</summary>
    public static string? GetInactiveReason()
    {
        if (!IsCompatible)
        {
            return "This version of the plugin is not compatible with the current game version.";
        }
        if (!ModListSettings.Enabled.Value)
        {
            return string.IsNullOrEmpty(ModListSettings.LastError.Value) ? "Turned off in Settings > Mod Settings."  : $"Disabled due to the following error: ({ModListSettings.LastError.Value}). Tick \"Enable\" in Settings > Mod Settings to try again.";
        }
        if (!GameCompatibility.IsTestedGameVersion && !ModListSettings.AllowUntestedGameVersions.Value)
        {
            return $"This version of the plugin has not been tested on the current game version {GameMain.Version}. The latest tested version is {GameCompatibility.TestedGameVersion}. You can enable the plugin on untested versions in Settings > Mod Settings at your own risk.";
        }
        return null;
    }

    /// <summary>
    /// Runs the given action callable and disables the plugin if it throws an exception. This is to guarantee the plugin never crashes the game or prevents a player from using the mod list.
    /// </summary> 
    public static void Run(string activity, Action action, bool isDrawing = false)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            TurnOffAfterError(activity, exception, detachNow: !isDrawing);
        }
    }

    public static void TurnOffAfterError(string activity, Exception exception, bool detachNow = true)
    {
        if (isShuttingDown) { return; }
        isShuttingDown = true;

        if (detachNow)
        {
            // Each step on its own, so one failing doesn't stop the others
            TryStep(ModListDecorator.DetachAll);
            TryStep(SeparatorRows.DetachAll);
        }

        ModListSettings.Enabled.Value = false;
        ModListSettings.LastError.Value = $"{activity}: {exception.GetType().Name}: {exception.Message} (game version {GameMain.Version})";
        ModListSettings.Save();

        Plugin.DebugConsole.ThrowError($"Enhanced Mod List ran into an error while {activity} and turned itself off. You can turn it back on in Settings > Mod Settings.", exception);
        isShuttingDown = false;
    }

    /// <summary>Called when the player turns the plugin back on. Foorgets any previous error messages.</summary>
    public static void ClearLastError()
    {
        if (string.IsNullOrEmpty(ModListSettings.LastError.Value)) { return; }

        ModListSettings.LastError.Value = "";
        ModListSettings.Save();
    }

    private static void TryStep(Action step)
    {
        try
        {
            step();
        }
        catch
        {
            // We're already shutting down after an error so nothing else to do here
        }
    }
}
