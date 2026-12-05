using EnhancedModList.ModAnalyzer;

namespace EnhancedModList.ModList;

/// <summary>
/// Handles running background scans and analysis in a separate thread to prevent barotrauma from freezing in the meantime
/// Results are cached until the mod list changes
/// </summary>

internal sealed class AnalysisService(ScanCache cache)
{
    private readonly ScanCache cache = cache;

    private readonly Dictionary<(string Key, bool AutoOrder), ModInteractionSolver> finished = [];

    private readonly LinkedList<AnalysisJob> queue = new();

    private (AnalysisJob Job, Task<ModInteractionSolver> Task)? running;

    private sealed record AnalysisJob(string Key, ModPackage[] Order, ModPackage[] KnownLoaded, bool AutoOrder);

    public int Version { get; private set; }

    public bool IsBusy => running is not null || queue.Count > 0;

    public string Status => $"{finished.Count} result(s) cached, {(running is null ? "idle" : "running")}, {queue.Count} queued";

    /// <summary>
    /// Returns the solver for this load order if it's ready or queues it and returns null if it's not 
    /// </summary>
    public ModInteractionSolver? GetOrQueue(string key, IReadOnlyList<ModPackage> order, bool urgent, IReadOnlyCollection<ModPackage>? knownLoaded = null, bool autoOrder = true)
    {
        if (finished.TryGetValue((key, autoOrder), out var solver)) { return solver; }

        bool isPending = running?.Job is { } runningJob && runningJob.Key == key && runningJob.AutoOrder == autoOrder || queue.Any(job => job.Key == key && job.AutoOrder == autoOrder);
        if (isPending) { return null; }

        var newJob = new AnalysisJob(key, order.ToArray(), knownLoaded?.ToArray() ?? [], autoOrder);
        
        if (urgent) {
            queue.AddFirst(newJob);
        }
        else {
            queue.AddLast(newJob);
        }

        return null;
    }

    /// <summary>Call once per frame from the UI thread.</summary>
    public void Poll()
    {
        if (running is { } current && current.Task.IsCompleted)
        {
            if (current.Task.Status == TaskStatus.RanToCompletion)
            {
                finished[(current.Job.Key, current.Job.AutoOrder)] = current.Task.Result;
                Version++;
            }
            else
            {
                Plugin.DebugConsole.ThrowError("Enhanced Mod List: analysis failed.", current.Task.Exception?.GetBaseException());
            }
            running = null;
        }

        if (running is null && queue.First is { } next)
        {
            queue.RemoveFirst();
            var job = next.Value;
            running = (job, Task.Run(() => Solve(job)));
        }
    }

    public void Retain(Func<string, bool> keep)
    {
        foreach (var entry in finished.Keys.Where(entry => !keep(entry.Key)).ToList()) { finished.Remove(entry); }

        for (var node = queue.First; node is not null;)
        {
            var nextNode = node.Next;
            if (!keep(node.Value.Key)) { queue.Remove(node); }
            node = nextNode;
        }
    }

    public void Clear()
    {
        finished.Clear();
        queue.Clear();
        cache.Clear();
    }

    private ModInteractionSolver Solve(AnalysisJob job) => new(job.Order.Select(cache.GetOrScan).ToList(), job.KnownLoaded, job.AutoOrder);
}
