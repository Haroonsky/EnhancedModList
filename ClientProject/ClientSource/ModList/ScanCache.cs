using System.Collections.Concurrent;
using EnhancedModList.ModAnalyzer;

namespace EnhancedModList.ModList;
 
 
/// <summary>
/// Caches results of mod scans so that they don't need to be repeated unless the mods list has changed
/// </summary>
/// 

public sealed class ScanCache(ScanOptions? options = null)
{
    private readonly ConcurrentDictionary<string, (string Stamp, PackageScan Scan)> scans = new();

    public ScanOptions Options { get; } = options ?? ScanOptions.Default;

    public PackageScan GetOrScan(ModPackage mod)
    {
        if (scans.TryGetValue(mod.FileKey, out var cached) && cached.Stamp == mod.ContentHash)
        {
            // Same files, but the ModSource object may be new
            if (ReferenceEquals(cached.Scan.Package, mod)) {
                return cached.Scan;
            }
        }

        var scan = ModScanner.ScanModPackage(mod, Options);
        scans[mod.FileKey] = (mod.ContentHash, scan);

        return scan;
    }

    public bool IsCached(ModPackage mod) => scans.TryGetValue(mod.FileKey, out var cached) && cached.Stamp == mod.ContentHash && ReferenceEquals(cached.Scan.Package, mod);

    public void Clear() => scans.Clear();
}
