using System;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.DropOff.Compat;
using Jellyfin.Plugin.DropOff.Storage;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DropOff.NextUp;

/// <summary>Returns a hidden series to Next Up as soon as its user plays an episode, or marks one as watched.</summary>
public sealed partial class SeriesResumedWatcher : IHostedService
{
    private readonly IUserDataManager _userData;
    private readonly HistoryStore _history;
    private readonly TimeProvider _time;
    private readonly ILogger<SeriesResumedWatcher> _logger;

    /// <summary>Initializes a new instance of the <see cref="SeriesResumedWatcher"/> class.</summary>
    /// <param name="userData">The play data.</param>
    /// <param name="history">The history.</param>
    /// <param name="time">The clock.</param>
    /// <param name="logger">The logger.</param>
    public SeriesResumedWatcher(IUserDataManager userData, HistoryStore history, TimeProvider time, ILogger<SeriesResumedWatcher> logger)
    {
        _userData = userData;
        _history = history;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _userData.UserDataSaved += OnSaved;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _userData.UserDataSaved -= OnSaved;
        return Task.CompletedTask;
    }

    private void OnSaved(object? sender, UserDataSaveEventArgs e)
    {
        var isPlayback = e.SaveReason is UserDataSaveReason.PlaybackStart or UserDataSaveReason.PlaybackProgress or UserDataSaveReason.PlaybackFinished
            || (e.SaveReason == UserDataSaveReason.TogglePlayed && e.UserData?.Played == true);
        if (!isPlayback || JellyfinGateway.IsWriting || e.Item is not Episode episode
            || JellyfinCompat.GetSeriesKey(episode) is not { } key)
        {
            return;
        }

        try
        {
            if (_history.Resume(e.UserId, key, _time.GetUtcNow().UtcDateTime))
            {
                LogResumed(key, e.UserId);
            }
        }
#pragma warning disable CA1031 // Runs inside the playback report of a client, which must not fail.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogFailure(ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Series {SeriesKey} is back in Next Up for user {UserId}, who is watching it again")]
    private partial void LogResumed(string seriesKey, Guid userId);

    [LoggerMessage(Level = LogLevel.Error, Message = "A series could not be returned to Next Up")]
    private partial void LogFailure(Exception exception);
}
