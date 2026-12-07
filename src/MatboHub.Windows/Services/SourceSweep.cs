using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;

namespace MatboHub.Services;

/// <summary>
/// The Builder's channel: a branch lands, the app is built, and he never opens the Builder.
///
/// It runs when the Hub opens and every five minutes after that. A branch whose head commit
/// has not moved costs one request and nothing else; a branch that has moved is unpacked and
/// built with the same runner the Builder page uses, so the result is the same app with a new
/// version rather than a second copy beside it.
/// </summary>
public static class SourceSweep
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static bool _started;

    public static void Start(DispatcherQueue queue)
    {
        if (_started) return;
        _started = true;

        var timer = queue.CreateTimer();
        timer.Interval = TimeSpan.FromMinutes(5);
        timer.Tick += (_, _) => _ = RunAsync();
        timer.Start();

        _ = RunAsync();
    }

    public static async Task RunAsync()
    {
        // The Builder is his own tool. On any other machine there is nothing to watch.
        if (!BuilderGate.IsUnlocked()) return;
        if (!await Gate.WaitAsync(0)) return;

        try
        {
            foreach (var source in BuildSources.All)
            {
                var head = await SourceIntake.HeadAsync(source);
                if (string.IsNullOrEmpty(head)) continue;

                var known = BuildStore.Projects()
                    .FirstOrDefault(p => string.Equals(p.Id, source.Id, StringComparison.OrdinalIgnoreCase));
                if (known is not null && string.Equals(known.LastCommit, head, StringComparison.OrdinalIgnoreCase)) continue;

                var (folder, error) = await SourceIntake.FetchAsync(source, head!);
                if (folder.Length == 0)
                {
                    Log.Warn($"Builder: {source.Id} was not fetched ({error})");
                    continue;
                }

                var (project, readError) = BuildManifest.Read(folder);
                if (project is null)
                {
                    Log.Warn($"Builder: {source.Id} could not be read ({readError})");
                    continue;
                }

                // The id is the app's, not the folder's: that is what makes this a new version
                // of Transfer instead of an app called Transfer.Native next to it.
                project.Id = source.Id;
                if (string.IsNullOrWhiteSpace(project.Name)) project.Name = source.Id;
                project.LastCommit = head;
                BuildStore.AddOrUpdate(project);

                Log.Info($"Builder: {source.Id} {project.Version} from {source.Branch} at {head}");

                var result = await new BuildRunner(project).RunAsync(CancellationToken.None);
                Log.Info(result.Ok
                    ? $"Builder: {source.Id} {result.Version} is built and installed"
                    : $"Builder: {source.Id} did not build ({result.Message})");
            }
        }
        finally
        {
            Gate.Release();
        }
    }
}
