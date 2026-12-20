using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.DropOff.Compat;
using Jellyfin.Plugin.DropOff.Configuration;
using Jellyfin.Plugin.DropOff.Core;
using Jellyfin.Plugin.DropOff.Storage;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DropOff.Services;

/// <summary>Simulates, cleans and restores. One operation at a time.</summary>
public sealed partial class DropOffService : IDisposable
{
    private readonly IJellyfinGateway _jellyfin;
    private readonly HistoryStore _history;
    private readonly Func<PluginConfiguration> _configuration;
    private readonly TimeProvider _time;
    private readonly ILogger<DropOffService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Initializes a new instance of the <see cref="DropOffService"/> class.</summary>
    /// <param name="jellyfin">The server.</param>
    /// <param name="history">The history.</param>
    /// <param name="configuration">Gets the current settings.</param>
    /// <param name="time">The clock.</param>
    /// <param name="logger">The logger.</param>
    public DropOffService(
        IJellyfinGateway jellyfin,
        HistoryStore history,
        Func<PluginConfiguration> configuration,
        TimeProvider time,
        ILogger<DropOffService> logger)
    {
        _jellyfin = jellyfin;
        _history = history;
        _configuration = configuration;
        _time = time;
        _logger = logger;
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    /// <summary>Applies the rules to every user.</summary>
    /// <param name="simulate">True to change nothing.</param>
    /// <param name="progress">Receives the progress, in percent.</param>
    /// <param name="cancellationToken">Stops between two titles; what is done stays done, and can be restored.</param>
    /// <returns>The report.</returns>
    public async Task<CleanupReport> RunAsync(bool simulate, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return Run(simulate, progress, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Puts cleaned titles back as they were.</summary>
    /// <param name="entryIds">The entries of the history.</param>
    /// <param name="cancellationToken">Stops waiting for the current operation.</param>
    /// <returns>How many titles are back.</returns>
    public async Task<RestoreResult> RestoreAsync(IReadOnlySet<Guid> entryIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entryIds);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var restored = _history.GetEntries()
                .Where(entry => entryIds.Contains(entry.Id) && entry.Status == HistoryStatus.Cleaned && TryRestore(entry))
                .Select(entry => entry.Id)
                .ToHashSet();

            if (restored.Count > 0)
            {
                _history.SetStatus(restored, HistoryStatus.Restored, Now);
                LogRestored(restored.Count);
            }

            return new RestoreResult(restored.Count, entryIds.Count - restored.Count);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _gate.Dispose();

    /// <summary>Gets the state of a file once cleaned. The date is kept: it is what tells, later, whether the user came back.</summary>
    private static PlayState Clean(PlayState state, bool markWatched)
        => markWatched
            ? state with { PositionTicks = 0, Played = true, PlayCount = Math.Max(1, state.PlayCount) }
            : state with { PositionTicks = 0 };

    private CleanupReport Run(bool simulate, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var configuration = _configuration();
        var runId = Guid.NewGuid();
        var done = new List<CleanupItem>();
        var excluded = 0;
        var failed = 0;

        var excludedItems = _jellyfin.ExpandCollections(configuration.ExcludedItems.Select(Guid.Parse));
        var restored = _history.GetEntries()
            .Where(entry => entry.Status == HistoryStatus.Restored)
            .ToLookup(entry => entry.Item.UserId);
        var users = _jellyfin.GetUsers();

        for (var i = 0; i < users.Count && !cancellationToken.IsCancellationRequested; i++)
        {
            var user = users[i];
            if (ConfigurationRules.For(configuration, user.Id) is { } rules)
            {
                var (plan, userExcluded) = CleanupPlanner.Plan(new PlanRequest
                {
                    User = user,
                    Rules = rules,
                    Now = Now,
                    Resumable = _jellyfin.GetResumable(user.Id),
                    NextUp = rules.NextUpDays > 0 ? _jellyfin.GetNextUp(user.Id) : [],
                    FindSeries = seriesId => _jellyfin.FindSeries(user.Id, seriesId),
                    ExcludedItems = excludedItems,
                    ExcludedTags = configuration.ExcludedTags,
                    Restored = restored[user.Id].ToList()
                });

                excluded += userExcluded;
                var applied = simulate ? plan : Apply(runId, plan, configuration.HistoryLimit, ref failed, cancellationToken);
                done.AddRange(applied);
                foreach (var item in applied)
                {
                    LogItem(simulate ? "Would clean" : "Cleaned", item.Title, item.Action, item.ReasonText, item.UserId);
                }
            }

            progress?.Report(100d * (i + 1) / users.Count);
        }

        // Also when it was stopped: what is already cleaned must be reported.
        var report = new CleanupReport
        {
            Id = runId,
            Date = Now,
            Simulated = simulate,
            Items = done,
            Excluded = excluded,
            Failed = failed
        };
        _history.SaveReport(report);
        LogDone(simulate ? "Simulation" : "Cleanup", done.Count, excluded, failed);
        cancellationToken.ThrowIfCancellationRequested();
        return report;
    }

    /// <summary>Cleans for one user. The history is written first: whatever happens next, everything can be restored.</summary>
    private List<CleanupItem> Apply(
        Guid runId,
        IReadOnlyList<CleanupItem> plan,
        int historyLimit,
        ref int failed,
        CancellationToken cancellationToken)
    {
        var applied = new List<CleanupItem>();
        if (plan.Count == 0)
        {
            return applied;
        }

        var entries = plan.Select(item => new HistoryEntry { Id = Guid.NewGuid(), RunId = runId, Date = Now, Item = item }).ToList();
        _history.Add(entries, historyLimit);

        var notApplied = new HashSet<Guid>();
        foreach (var entry in entries)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                notApplied.Add(entry.Id);
            }
            else if (TryClean(entry.Item))
            {
                applied.Add(entry.Item);
            }
            else
            {
                failed++;
                notApplied.Add(entry.Id);
            }
        }

        if (notApplied.Count > 0)
        {
            _history.Remove(notApplied);
        }

        return applied;
    }

    /// <summary>Changes the play data of a title. A hidden series has none: its entry in the history is enough.</summary>
    private bool TryClean(CleanupItem item)
    {
        for (var i = 0; i < item.Before.Count; i++)
        {
            if (!TrySave(item, Clean(item.Before[i], item.Action == CleanupAction.MarkWatched && i == 0)))
            {
                // All the versions of a title, or none.
                foreach (var before in item.Before.Take(i))
                {
                    TrySave(item, before);
                }

                return false;
            }
        }

        return true;
    }

    private bool TryRestore(HistoryEntry entry)
    {
        var item = entry.Item;
        for (var i = 0; i < item.Before.Count; i++)
        {
            // Played again since, or changed by hand: what the user did last wins over what was saved.
            var expected = Clean(item.Before[i], item.Action == CleanupAction.MarkWatched && i == 0);
            if (_jellyfin.GetPlayState(item.UserId, expected.ItemId) is not { } current
                || current.PositionTicks != 0
                || current.Played != expected.Played
                || !CleanupPlanner.SameDate(current.LastPlayed, expected.LastPlayed))
            {
                return false;
            }
        }

        return item.Before.All(before => TrySave(item, before));
    }

    private bool TrySave(CleanupItem item, PlayState state)
    {
        try
        {
            _jellyfin.SavePlayState(item.UserId, state);
            return true;
        }
#pragma warning disable CA1031 // One faulty title must not prevent the others from being handled. It is counted and logged.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogFailure(ex, item.Title);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Verb} \"{Title}\" ({Action}): {Reason}. User {UserId}")]
    private partial void LogItem(string verb, string title, CleanupAction action, string reason, Guid userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Operation} finished: {Count} title(s), {Excluded} excluded, {Failed} failed")]
    private partial void LogDone(string operation, int count, int excluded, int failed);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} title(s) restored")]
    private partial void LogRestored(int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "The play data of \"{Title}\" could not be saved")]
    private partial void LogFailure(Exception exception, string title);
}
