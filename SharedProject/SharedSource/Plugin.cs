using Barotrauma;
using Barotrauma.Plugins;
using Microsoft.Xna.Framework;

namespace EnhancedModList;

public partial class Plugin : IBarotraumaPlugin
{
    public static readonly IDebugConsole DebugConsole = PluginServiceProvider.GetService<IDebugConsole>();

    public void Init()
    {
        DebugConsole.NewMessage("Plugin loaded", Color.Lime);

        InitProjectSpecific();
    }

    public partial void InitProjectSpecific();

    public partial void DisposeProjectSpecific();

    public void Dispose() 
    { 
        DisposeProjectSpecific();
        DebugConsole.NewMessage("Plugin unloaded", Color.Red); 
    }

    public void OnContentLoaded()
    {
        
    }
}