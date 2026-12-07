using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MatboHub.Models;
using Microsoft.UI.Dispatching;

namespace MatboHub.Services;

public enum CheckState
{
    Idle,
    Checking,
    Ok,
    NoSource,
    Failed
}

public sealed class UpdateService
{
    private readonly DispatcherQueue? _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly List<AppRow> _rows = new();
    private Timer? _timer;
    private CancellationTokenSource? _cts;
    private bool _busy;

    /// <summary>How far the catalog in hand can be trusted. Shown on the page, never assumed.</summary>
    public CatalogTrust Trust { get; private set; } = CatalogTrust.None;

    public string TrustText => CatalogTrustText.Title(Trust);
    private int _failures;
    private DateTimeOffset? _offlineUntil;

    public event EventHandler? StateChanged;

    public CheckState State { get; private set; } = CheckState.Idle;
    public string StatusText { get; private set; } = "Not checked yet";
    public DateTimeOffset? LastChecked { get; private set; }

    /// <summary>
    /// When the next automatic attempt is due. Shown to the person when a check fails,
    /// so a failure is never a dead end with no idea what happens next.
    /// </summary>
    public DateTimeOffset? NextCheckAt { get; private set; }
    public int UpdateCount { get; private set; }

    /// <summary>
    /// True when the last answer came from the saved catalog instead of the network, or when
    /// nothing answered at all. The Hub says so plainly and stops hammering a dead connection.
    /// </summary>
    public bool IsOffline { get; private set; }

    /// <summary>The last time an answer came straight from the network, for "checked at HH:mm".</summary>
    public DateTimeOffset? LastGoodCheck { get; private set; }
    public IReadOnlyList<AppRow> Rows => _rows;
    public string Channel { get; private set; } = "stable";

    public void Start()
    {
        var settings = SettingsStore.Load();
        Channel = settings.Channel;

        // The rows are built from the catalog saved on disk before the window exists, so the
        // first frame has the list on it. This is not a refresh on a timer: it is the same
        // BuildRows the check uses, run once with what is already known. The check that
        // follows replaces these with live answers.
        PrimeFromRegistry();

        // A page that painted before this ran has to be told the rows exist. Without this the
        // window kept whatever it drew first and stayed empty until something else moved.
        SetState(State, StatusText);

        _ = FirstCheckAsync();
        // The public build checks once at launch and then only when the person presses the
        // button, so there is no timer to wake it up.
        if (!BuildInfo.IsPublic)
        {
            _timer = new Timer(_ => _ = CheckAsync(), null, Interval, Interval);
            Log.Info($"Background check scheduled every {Interval.TotalMinutes:0} min");
        }
    }

    /// <summary>
    /// Fills the rows from the compiled-in app list plus whatever catalog is on disk, with no
    /// network call. Called before the window exists and again by a page that finds the list
    /// empty, so a cold machine with no cache and no connection still shows its apps.
    /// </summary>
    public void PrimeFromRegistry()
    {
        if (_rows.Count > 0) return;

        try
        {
            var saved = ReleasesClient.CachedMany(AppRegistry.All, Channel);
            BuildRows(AppRegistry.All, InstalledStore.Load(), saved);
            Log.Info($"Updates: {_rows.Count} rows from the compiled-in list and the saved catalog");
        }
        catch (Exception ex)
        {
            Log.Warn($"Updates: the first rows could not be built ({ex.Message})");
        }
    }

    /// <summary>
    /// The cadence in force. Five minutes by default, and the setting only offers 1, 5, 10, 30
    /// and 60, so a wrong number can never turn into a check every second.
    /// </summary>
    public static TimeSpan Interval
    {
        get
        {
            try
            {
                return TimeSpan.FromMinutes(Math.Clamp(SettingsStore.Load().CheckIntervalMinutes, 1, 60));
            }
            catch (Exception)
            {
                return TimeSpan.FromMinutes(5);
            }
        }
    }

    /// <summary>Picks up a new interval without an extra check and without a second timer.</summary>
    public void Restart()
    {
        _timer?.Dispose();
        _timer = BuildInfo.IsPublic ? null : new Timer(_ => _ = CheckAsync(), null, Interval, Interval);
        NextCheckAt = DateTimeOffset.Now.Add(Interval);
        Log.Info($"Background check now every {Interval.TotalMinutes:0} min");
        SetState(State, StatusText);
    }

    public void Stop()
    {
        _timer?.Dispose();
        _timer = null;
        _cts?.Cancel();
    }

    private async Task FirstCheckAsync()
    {
        // The first frame already carries the saved rows, so this no longer has to wait for
        // the window to paint. Two seconds keeps the launch quiet without leaving the list
        // stale; on a machine with nothing saved it is the check that fills the page.
        var delay = TimeSpan.FromSeconds(2);
        Log.Info($"Updates: first check in {delay.TotalSeconds:0} s");
        try
        {
            await Task.Delay(delay);
        }
        catch (Exception)
        {
            // a cancelled delay is not a problem, the check runs anyway
        }

        await CheckAsync();
    }

    /// <summary>
    /// force: what a person pressing "Check now" means. A failed check is not repeated
    /// automatically for fifteen minutes, so a bad connection cannot turn into a burst.
    /// </summary>
    public async Task CheckAsync(bool force = false)
    {
        if (_busy)
        {
            Log.Info("Updates: a check is already running");
            return;
        }

        var settings = SettingsStore.Load();
        Channel = settings.Channel;

        // One gate for every kind of waiting: a failed check backs off, and while it waits
        // nothing goes out. A person pressing the button skips the wait.
        if (!force && _offlineUntil is not null && DateTimeOffset.Now < _offlineUntil.Value)
        {
            Log.Info("Updates: offline, not trying again yet");
            return;
        }

        _busy = true;
        try
        {
            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            var token = _cts.Token;

            LastChecked = DateTimeOffset.Now;
            SetState(CheckState.Checking, Localization.T("update.checking"));

            // The catalog first: it can add apps this build has never heard of, and what it is
            // worth is decided here rather than assumed.
            var fetched = await CatalogClient.FetchAsync(settings.PrimarySource, token);
            Trust = fetched.Trust;
            CatalogEntries.Refresh();

            var entries = AppRegistry.All;
            var installed = InstalledStore.Load();
            var withRepo = entries.Count(e => e.HasRepo);

            if (withRepo == 0)
            {
                BuildRows(entries, installed, null);
                SetState(CheckState.NoSource, Localization.T("update.nosource"));
                return;
            }

            var latest = await ReleasesClient.GetLatestManyAsync(entries, Channel, token);
            if (token.IsCancellationRequested) return;

            BuildRows(entries, installed, latest);

            // Offline is decided by where the answers came from, not by whether they arrived:
            // the saved catalog still lists versions, and saying so is better than an error.
            var answered = latest.Values.Where(r => r.Ok).ToList();
            var anyLive = answered.Any(r => !r.FromCache);
            if (anyLive)
            {
                IsOffline = false;
                _offlineUntil = null;
                _failures = 0;
                LastGoodCheck = DateTimeOffset.Now;
            }
            else if (answered.Count > 0)
            {
                IsOffline = true;
                _offlineUntil = DateTimeOffset.Now.AddMinutes(30);
                Log.Info("Updates: every answer came from the saved catalog, treating this as offline");
            }

            var succeeded = latest.Values.Count(r => r.Ok);
            if (succeeded == 0)
            {
                // Nothing answered. The wait doubles each time, up to half an hour, so a dead
                // connection costs a handful of requests a day and never a dialog.
                _failures++;
                var wait = TimeSpan.FromMinutes(Math.Min(30, Math.Pow(2, Math.Min(_failures, 5))));
                IsOffline = true;
                _offlineUntil = DateTimeOffset.Now.Add(wait);
                NextCheckAt = _offlineUntil;
                Log.Info($"Updates: check failed {_failures} time(s), next try in {wait.TotalMinutes:0} min");
                SetState(CheckState.Failed, Localization.T("update.failed"));
                return;
            }

            _failures = 0;
            _offlineUntil = null;
            NextCheckAt = DateTimeOffset.Now.Add(Interval);

            var summary = UpdateCount == 0
                ? Localization.T("update.uptodate")
                : string.Format(Localization.T(UpdateCount == 1 ? "update.available.one" : "update.available.many"), UpdateCount);

            if (IsOffline)
            {
                summary = LastGoodCheck is null
                    ? Localization.T("update.offline.saved")
                    : string.Format(Localization.T("update.offline.at"), LastGoodCheck.Value.ToString("HH:mm"));
            }

            SetState(CheckState.Ok, summary);

            // An update that is waiting, and a machine that is quiet, is the moment to take it.
            _ = AutoUpdate.RunAsync(this);
        }
        catch (Exception ex)
        {
            // Anything the check itself throws used to leave the page with no answer at all:
            // the method returned through the finally and nothing ever told the list to redraw.
            _failures++;
            var backoff = TimeSpan.FromMinutes(Math.Min(30, Math.Pow(2, Math.Min(_failures, 5))));
            _offlineUntil = DateTimeOffset.Now.Add(backoff);
            NextCheckAt = _offlineUntil;
            IsOffline = true;
            Log.Error("Updates: the check stopped with an error", ex);
            SetState(CheckState.Failed, Localization.T("update.failed"));
        }
        finally
        {
            _busy = false;
        }
    }

    private void BuildRows(
        IReadOnlyList<RegistryEntry> entries,
        Dictionary<string, InstalledApp> installed,
        Dictionary<string, ReleasesResult>? latest)
    {
        _rows.Clear();
        var updates = 0;

        foreach (var entry in entries)
        {
            installed.TryGetValue(entry.Id, out var local);
            var installedVersion = local?.Version ?? "";
            var row = new AppRow
            {
                Id = entry.Id,
                Title = entry.Name,
                Description = entry.Description,
                DescriptionLong = entry.DescriptionLong,
                DescriptionAr = entry.DescriptionAr,
                DescriptionLongAr = entry.DescriptionLongAr,
                Beta = entry.Beta,
                InstalledVersion = installedVersion,
                HasRepo = entry.HasRepo
            };

            if (!entry.HasRepo)
            {
                row.Status = Localization.T("update.row.norepo");
                _rows.Add(row);
                continue;
            }

            // Look the result up first and only then ask whether it carries a release.
            // Keeping the lookup and the null check in one short-circuited condition left
            // "result" unassigned whenever "latest" was null, which the compiler rejects.
            ReleasesResult? result = null;
            if (latest is not null && latest.TryGetValue(entry.Id, out var found))
            {
                result = found;
            }

            var release = result?.Release;

            if (release is null)
            {
                row.Status = string.IsNullOrEmpty(result?.Message)
                    ? Localization.T("state.notavailable")
                    : result!.Message;
                _rows.Add(row);
                continue;
            }

            row.AvailableVersion = release.Version;
            row.ReleaseTag = release.Tag;
            row.FromCache = result?.FromCache ?? false;

            var asset = release.AppAsset(entry.Id);
            if (asset is null)
            {
                row.Status = Localization.T("state.notavailable");
                _rows.Add(row);
                continue;
            }

            // From here on there is a real build for this app, so a button is allowed.
            row.CanInstall = true;

            if (string.IsNullOrEmpty(installedVersion))
            {
                row.Status = string.Format(Localization.T("update.row.notinstalled"), release.Version);
            }
            else if (VersionUtil.Compare(release.Version, installedVersion) > 0)
            {
                row.Status = string.Format(Localization.T("update.row.update"), installedVersion, release.Version);
                row.HasUpdate = true;
                updates++;
            }
            else
            {
                row.Status = string.Format(Localization.T("update.row.uptodate"), installedVersion);
            }

            // The release text is kept on every row, not only on the ones with an update: the
            // search reads it, and a word from the notes has to find the app either way.
            row.Size = asset.Size;
            row.Notes = (release.Notes ?? "").Trim();
            row.NotesAr = (release.NotesAr ?? "").Trim();
            row.Screenshots = release.Screenshots ?? new List<string>();
            row.IconUrl = release.IconUrl ?? "";
            row.CardUrl = release.CardUrl ?? "";
            row.HeroCardUrl = release.HeroCardUrl ?? "";

            _rows.Add(row);
        }

        UpdateCount = updates;
    }

    private void SetState(CheckState state, string text)
    {
        State = state;
        StatusText = text;
        Log.Info($"Check state: {state} - {text}");
        if (_dispatcher is null)
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            _dispatcher.TryEnqueue(() => StateChanged?.Invoke(this, EventArgs.Empty));
        }
    }
}
