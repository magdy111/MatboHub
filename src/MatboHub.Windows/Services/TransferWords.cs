using System;

namespace MatboHub.Services;

/// <summary>
/// The words for a transfer in flight, in one place, so the Updates page and the tray say the
/// same thing the app page says and a new stage is added once. Nothing here decides anything;
/// it only names what TransferService already reports.
/// </summary>
public static class TransferWords
{
    public static string Stage(TransferStage stage) => stage switch
    {
        TransferStage.Downloading => Localization.T("transfer.stage.downloading"),
        TransferStage.Checking => Localization.T("transfer.stage.checking"),
        TransferStage.VerifyingPublisher => Localization.T("transfer.stage.publisher"),
        TransferStage.Unpacking => Localization.T("transfer.stage.unpacking"),
        TransferStage.Installing => Localization.T("transfer.stage.installing"),
        TransferStage.Done => Localization.T("transfer.stage.done"),
        TransferStage.Cancelled => Localization.T("transfer.stage.cancelled"),
        _ => Localization.T("transfer.stage.failed")
    };

    /// <summary>What is happening to which app: "Downloading MatboHub 0.1.41".</summary>
    public static string Title(TransferState state)
    {
        var what = string.IsNullOrWhiteSpace(state.Version)
            ? state.AppName
            : $"{state.AppName} {state.Version}";

        // A finished transfer is named by what it was, not by the step it stopped on; the line
        // underneath says how it ended.
        return state.Running ? $"{Stage(state.Stage)} {what}".Trim() : what;
    }

    /// <summary>
    /// How far along, in the same words the app page uses. A file whose size the server never
    /// said is shown without a total rather than with a made-up one.
    /// </summary>
    public static string Line(TransferState state)
    {
        if (state.Stage != TransferStage.Downloading && state.Stage != TransferStage.Checking)
        {
            return string.IsNullOrWhiteSpace(state.Message) ? Stage(state.Stage) : state.Message;
        }

        var done = Size(state.BytesDone);
        if (state.Total <= 0) return done;

        var all = Size(state.Total);
        if (state.BytesPerSecond <= 0 || state.TimeLeft is null)
        {
            return string.Format(Localization.T("transfer.rate.unknown"), done, all);
        }

        return string.Format(Localization.T("transfer.rate"), done, all,
            Size((long)state.BytesPerSecond), Clock(state.TimeLeft.Value));
    }

    /// <summary>The one size format in the Hub; this name is kept for the transfer lines.</summary>
    public static string Size(long bytes) => BuildInfo.FormatSize(bytes);

    public static string Clock(TimeSpan left)
    {
        if (left.TotalHours >= 1) return $"{(int)left.TotalHours}h {left.Minutes}m";
        if (left.TotalMinutes >= 1) return $"{(int)left.TotalMinutes}m {left.Seconds}s";
        return $"{Math.Max(0, left.Seconds)}s";
    }
}
