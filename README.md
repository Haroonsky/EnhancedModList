# Enhanced Mod List

A client-side Barotrauma plugin that overhauls the game's mod list to make mod conflicts easy to spot before you press Apply. It's inspired by Mod Organizer 2.

**[Get it on the Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=WORKSHOP_ID)**

## Features

- **Conflict symbols** next to every enabled mod: `ok`, `+` (overrides others), `-` (overridden by others), `!` (removes content or blocks another mod) and `X` (the game will refuse to load it).
- **Tooltips** that list what a mod adds, overrides, extends or removes, and which mods it wins or loses against.
- **Hover highlights** that outline every mod the hovered or selected mod interacts with, colored by how they interact.
- **Load error warnings** for mods the game will refuse to load: duplicate definitions without `<Override>`, missing dependencies or missing files.
- **What-if previews** when you hover over a disabled mod.
- **Separators** to group your mods into categories.
- **Lua For Barotrauma support**: shows how many Lua and C# scripts a mod runs, and warns when a mod needs Lua For Barotrauma but it isn't enabled.

The plugin only reads mods and decorates the menu. It never changes your enabled mods, load order or saves. If it hits an error, or the game updates to a version it hasn't been tested on, it turns itself off and leaves the vanilla mod list working. You can change this in **Settings > Mod Settings**.

## How it works

Each mod's XML files are scanned and the game's loading rules are replayed against your current load order. These are the rules it follows:

- regular mods load from the bottom of the list up;
- the highest `<Override>` wins;
- `<clear/>`;
- file groups and conditionals;
- dependency auto-ordering;
- mods are refused when they hit a load error.

The rules were checked against the game source for version 1.15.34.1.

Known limitations:

- Changes that Lua or C# scripts make at runtime can't be predicted.
- Submarines and other `.sub` files are only counted, not compared.
- Content types added by other plugins are treated as unknown.

## Building
 
You'll need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) and [VS Code](https://code.visualstudio.com/). The game's reference assemblies come from NuGet, so you don't need a copy of the game to compile.
 
1. Open the folder in VS Code and install the recommended extensions.
2. Set `barotrauma.gameDir` in `.vscode/settings.json` to your Barotrauma install folder.
3. Press **Ctrl+Shift+B** to build a Debug copy for Windows into `<gameDir>/LocalMods/EnhancedModList`, or **F5** to also launch the game with the debugger attached.
4. Enable **Enhanced Mod List** in the game's mod list and press Apply.
 
To build the Release versions for Windows, Linux and macOS, run **Tasks: Run Task > build: release (all platforms)**.

## Project layout

```
SharedProject/SharedSource/
  ModAnalyzer/     scans mod files and simulates how the game loads them (no game UI code)
  Separators/      separator placement and saving
ClientProject/ClientSource/
  ModList/         Harmony patch, symbols, tooltips, highlights and separator rows
  Safety/          settings, game version checks and the error guard
ContentPackageBuilder/   filelist.xml and PluginInfo.xml for the packaged mod
PluginToolbox/           release build helper
```

## Bug reports and contributing

Please open an issue that includes the names (or Workshop links) of the mods involved and what the mod list showed. Pull requests are welcome.