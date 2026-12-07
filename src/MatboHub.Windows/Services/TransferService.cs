using System;
using System.Threading;
using System.Threading.Tasks;
using MatboHub.Models;

namespace MatboHub.Services;

/// <summary>The steps an update goes through, in the order a person sees them.</summary>
public enum TransferStage
{
    Downloading,
    Checking,
    VerifyingPublisher,
    Unpacking,
    Installing,
    Done,
    Failed,
    Cancelled
}

/// <summary>
/// One update in flight, in a shape any page can show: what it is, how far along, how fast,
/// how long is left, which step it is on, and whether it can still be stopped.
/// </summary>
public sealed class TransferState
{
    public string AppId { get; init; } = "";
    public string AppName { get; init; } = "";
    public string Version { get; init; } = "";
    public string AssetName { get; init; } = "";

    public long BytesDone { get; internal set; }
    public long Total { get; internal set; }
    public double BytesPerSecond { get; internal set; }
    public TimeSpan? TimeLeft { get; internal set; }

    public TransferStage Stage { get; internal set; } = TransferStage.Downloading;
    public bool Running { get; internal set; } = true;
    public bool CancelRequested { get; internal set; }
    public string Message { get; internal set; } = "";

    public double Fraction => Total <= 0 ? 0 : Math.Clamp((double)BytesDone / Total, 0, 1);

    /// <summary>
    /// Whether the transfer can still be stopped. Once the file is complete the install is
    /// being done by the elevated helper, and stopping the Hub does not stop it: the button
    /// has to say that instead of offering a cancel that would be a lie.
    /// </summary>
    public bool Cancellable => Running && Stage is TransferStage.Downloading or TransferStage.Checking;
}

/// <summary>
/// Owns the update that is running.
///
/// The transfer used to belong to the page that started it, which meant leaving the page left
/// nothing on screen, a returning page could start a second transfer over the same files, and
/// there was no way to stop one. It belongs here instead: one at a time, owned by the app,
/// visible from any page, and cancellable for as long as cancelling is honest.
/// </summary>
public static class TransferService
{
    private static readonly object Gate = new();

    private static CancellationTokenSource? _cts;
    private static Task<DownloadResult>? _running;
    private static TransferState? _current;

    /// <summary>The update that is running, or the one that finished last.</summary>
    public static TransferState? Current
    {
        get { lock (Gate) return _current; }
    }

    /// <summary>True while an update is actually moving.</summary>
    public static bool Busy
    {
        get { lock (Gate) return _current is { Running: true }; }
    }

    /// <summary>Raised when anything about the running update changes, from any thread.</summary>
    public static event Action? Changed;

    /// <summary>
    /// Starts the download for one app, or hands back the one already running. A second request
    /// for the same app joins the transfer in flight; a request for a different app is refused
    /// with a reason, because two transfers at once means two writers on one set of part files.
    /// </summary>
    public static Task<DownloadResult> StartAsync(
        string appId,
        string appName,
        string version,
        ReleaseInfo release,
        ReleaseAsset asset,
        string tempDir)
    {
        lock (Gate)
        {
            if (_current is { Running: true } && _running is not null)
            {
                if (string.Equals(_current.AppId, appId, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(_current.Version, version, StringComparison.OrdinalIgnoreCase))
                {
                    Log.Info($"Transfer: {appId} {version} is already coming down, joining it");
                    return _running;
                }

                Log.Info($"Transfer: refusing {appId} {version}, {_current.AppId} {_current.Version} is running");
                return Task.FromResult(new DownloadResult { Message = Localization.T("transfer.busy") });
            }

            _cts = new CancellationTokenSource();
            _current = new TransferState
            {
                AppId = appId,
                AppName = appName,
                Version = version,
                AssetName = asset.Name
            };

            _running = RunAsync(_current, _cts, release, asset, tempDir);
            return _running;
        }
    }

    private static async Task<DownloadResult> RunAsync(
        TransferState state,
        CancellationTokenSource cts,
        ReleaseInfo release,
        ReleaseAsset asset,
        string tempDir)
    {
        var progress = new Progress<DownloadProgress>(report => Apply(state, report));
        Raise();

        try
        {
            var result = await DownloadService.DownloadAndVerifyAsync(release, asset, tempDir, progress, cts.Token);

            if (result.Ok)
            {
                state.Stage = TransferStage.VerifyingPublisher;
                state.Message = "";
            }
            else
            {
                state.Stage = TransferStage.Failed;
                state.Message = result.Message;
            }

            return result;
        }
        catch (OperationCanceledException)
        {
            state.Stage = TransferStage.Cancelled;
            state.Message = Localization.T("transfer.cancelled");
            Log.Info($"Transfer: {state.AppId} {state.Version} was cancelled");

            return new DownloadResult { Cancelled = true, Message = state.Message };
        }
        catch (Exception ex)
        {
            state.Stage = TransferStage.Failed;
            state.Message = ex.Message;
            Log.Error($"Transfer: {state.AppId} {state.Version} stopped", ex);
            return new DownloadResult { Message = ex.Message };
        }
        finally
        {
            state.Running = false;
            cts.Dispose();

            lock (Gate)
            {
                _running = null;
                _cts = null;
            }

            Raise();
        }
    }

    private static void Apply(TransferState state, DownloadProgress report)
    {
        state.BytesDone = report.BytesDone;
        state.Total = report.Total;
        state.BytesPerSecond = report.BytesPerSecond;
        state.TimeLeft = report.TimeLeft;
        state.Stage = report.Stage switch
        {
            DownloadStage.Joining => TransferStage.Checking,
            DownloadStage.Checking => TransferStage.Checking,
            _ => TransferStage.Downloading
        };

        Raise();
    }

    /// <summary>Names the step the update has reached, for the pages that show it.</summary>
    public static void Mark(TransferStage stage, string message = "")
    {
        TransferState? state;
        lock (Gate) state = _current;
        if (state is null) return;

        state.Stage = stage;
        state.Message = message;
        Raise();
    }

    /// <summary>
    /// Stops the transfer. Returns false when there is nothing left to stop, which is the
    /// caller's cue to say what can happen instead of pretending it cancelled something.
    /// </summary>
    public static bool Cancel()
    {
        CancellationTokenSource? cts;
        TransferState? state;

        lock (Gate)
        {
            cts = _cts;
            state = _current;
        }

        if (cts is null || state is not { Running: true }) return false;
        if (!state.Cancellable) return false;

        state.CancelRequested = true;
        Raise();

        try
        {
            cts.Cancel();
        }
        catch (Exception ex)
        {
            Log.Warn($"Transfer: the cancel did not go through ({ex.Message})");
            return false;
        }

        return true;
    }

    /// <summary>Forgets the finished update so the pages stop showing it.</summary>
    public static void Clear()
    {
        lock (Gate)
        {
            if (_current is { Running: true }) return;
            _current = null;
        }

        Raise();
    }

    private static void Raise()
    {
        try
        {
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Warn($"Transfer: a listener failed ({ex.Message})");
        }
    }
}
