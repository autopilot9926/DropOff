using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.DropOff.Configuration;

namespace Jellyfin.Plugin.DropOff.Core;

/// <summary>Everything needed to decide for one user.</summary>
public sealed record PlanRequest
{
    /// <summary>Gets the user.</summary>
    public required UserRef User { get; init; }

    /// <summary>Gets the rules of the user.</summary>
    public required CleanupRules Rules { get; init; }

    /// <summary>Gets the current date, in UTC.</summary>
    public required DateTime Now { get; init; }

    /// <summary>Gets the content of Continue Watching.</summary>
    public required IReadOnlyList<ResumableItem> Resumable { get; init; }

    /// <summary>Gets the series in Next Up.</summary>
    public required IReadOnlyList<SeriesProgress> NextUp { get; init; }

    /// <summary>Gets the progress in the series of an episode that is not in Next Up.</summary>
    public required Func<Guid, SeriesProgress?> FindSeries { get; init; }

    /// <summary>Gets the excluded items, with the content of the excluded collections.</summary>
    public IReadOnlySet<Guid> ExcludedItems { get; init; } = new HashSet<Guid>();

    /// <summary>Gets the tags that protect a title.</summary>
    public IReadOnlyCollection<string> ExcludedTags { get; init; } = [];

    /// <summary>Gets the titles restored by hand for this user.</summary>
    public IReadOnlyList<HistoryEntry> Restored { get; init; } = [];
}

/// <summary>Applies the rules. Pure: it reads nothing and changes nothing.</summary>
public static class CleanupPlanner
{
    /// <summary>Dates lose their last digits when they are stored.</summary>
    private static readonly TimeSpan _datePrecision = TimeSpan.FromSeconds(1);

    /// <summary>Lists what must be cleaned for a user.</summary>
    /// <param name="request">The state of the user and their rules.</param>
    /// <returns>What to clean, and how many titles an exclusion protected.</returns>
    public static (IReadOnlyList<CleanupItem> Items, int Excluded) Plan(PlanRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var plan = new List<CleanupItem>();
        var excluded = 0;
        var keptSeries = new HashSet<Guid>();
        var removedSeries = new List<Guid>();

        foreach (var item in request.Resumable)
        {
            var decision = Evaluate(item, request);
            if (decision is not null && IsExcluded(request, item.Lineage, item.Tags))
            {
                excluded++;
                decision = null;
            }
            else if (decision is not null && IsRestored(request, item))
            {
                decision = null;
            }

            if (decision is null)
            {
                if (item.SeriesId is { } kept)
                {
                    keptSeries.Add(kept);
                }

                continue;
            }

            plan.Add(decision);
            if (item.SeriesId is { } removed && decision.Action == CleanupAction.RemoveFromResume)
            {
                removedSeries.Add(removed);
            }
        }

        if (request.Rules.NextUpDays <= 0)
        {
            return (plan, excluded);
        }

        // An episode in progress keeps its series out of Next Up. Once it is removed, the series would come
        // up there, even when the user only tried the first minutes of the first episode.
        var seriesToCheck = request.NextUp.Concat(removedSeries
            .Distinct()
            .Where(id => !keptSeries.Contains(id) && request.NextUp.All(series => series.Id != id))
            .Select(request.FindSeries)
            .OfType<SeriesProgress>());

        foreach (var series in seriesToCheck.DistinctBy(series => series.Key))
        {
            var decision = Evaluate(series, request, removedSeries.Contains(series.Id) && !keptSeries.Contains(series.Id));
            if (decision is null || IsRestored(request, series))
            {
                continue;
            }

            if (IsExcluded(request, [series.Id], series.Tags))
            {
                excluded++;
                continue;
            }

            plan.Add(decision);
        }

        return (plan, excluded);
    }

    /// <summary>Tells whether two dates are the same once stored.</summary>
    /// <param name="left">A date.</param>
    /// <param name="right">Another date.</param>
    /// <returns>True when they are.</returns>
    public static bool SameDate(DateTime? left, DateTime? right)
        => left.HasValue == right.HasValue && (left is null || (left.Value - right!.Value).Duration() <= _datePrecision);

    private static CleanupItem? Evaluate(ResumableItem item, PlanRequest request)
    {
        // Without a date, nothing tells how long the title has been waiting: it is left alone.
        var state = item.States[0];
        if (item.States.Max(version => version.LastPlayed) is not { } lastPlayed)
        {
            return null;
        }

        var rules = request.Rules;
        var days = DaysBetween(lastPlayed, request.Now);
        double? percent = item.RuntimeTicks > 0
            ? Math.Min(100, 100d * state.PositionTicks / item.RuntimeTicks.Value)
            : null;

        CleanupItem Decide(CleanupAction action, CleanupReason reason, int threshold) => new()
        {
            UserId = request.User.Id,
            UserName = request.User.Name,
            ItemId = item.Id,
            Title = item.Title,
            Kind = item.Kind,
            Action = action,
            Reason = reason,
            Days = days,
            Percent = percent is { } value ? Math.Round(value, 1) : null,
            Threshold = threshold,
            Before = item.States
        };

        if (rules.AlmostFinishedPercent > 0 && percent >= rules.AlmostFinishedPercent && days >= rules.AlmostFinishedDays)
        {
            return Decide(
                rules.AlmostFinishedAction == AlmostFinishedAction.MarkWatched ? CleanupAction.MarkWatched : CleanupAction.RemoveFromResume,
                CleanupReason.AlmostFinished,
                rules.AlmostFinishedPercent);
        }

        if (percent < rules.FalseStartPercent && days >= rules.FalseStartDays)
        {
            return Decide(CleanupAction.RemoveFromResume, CleanupReason.FalseStart, rules.FalseStartPercent);
        }

        var limit = item.Kind switch
        {
            MediaKind.Movie => rules.MovieDays,
            MediaKind.Episode => rules.EpisodeDays,
            _ => rules.OtherDays
        };
        return limit > 0 && days >= limit
            ? Decide(CleanupAction.RemoveFromResume, CleanupReason.Inactive, limit)
            : null;
    }

    private static CleanupItem? Evaluate(SeriesProgress series, PlanRequest request, bool lastEpisodeRemoved)
    {
        if (series.LastPlayed is not { } lastPlayed)
        {
            return null;
        }

        // A user who is up to date is waiting for the next season, not giving up:
        // the delay only starts once there is something left to watch.
        var since = series.NextEpisodeAdded > lastPlayed ? series.NextEpisodeAdded.Value : lastPlayed;
        var limit = request.Rules.NextUpDays;
        CleanupReason reason;
        if (DaysBetween(since, request.Now) >= limit)
        {
            reason = CleanupReason.AbandonedSeries;
        }
        else if (lastEpisodeRemoved && !series.HasWatchedEpisode)
        {
            reason = CleanupReason.NeverStartedSeries;
        }
        else
        {
            return null;
        }

        return new CleanupItem
        {
            UserId = request.User.Id,
            UserName = request.User.Name,
            ItemId = series.Id,
            Title = series.Title,
            Kind = MediaKind.Series,
            Action = CleanupAction.HideFromNextUp,
            Reason = reason,
            Days = DaysBetween(lastPlayed, request.Now),
            Threshold = limit,
            SeriesKey = series.Key
        };
    }

    private static int DaysBetween(DateTime from, DateTime to) => Math.Max(0, (int)(to - from).TotalDays);

    private static bool IsExcluded(PlanRequest request, IReadOnlyCollection<Guid> lineage, IReadOnlyCollection<string> tags)
        => lineage.Any(request.ExcludedItems.Contains)
            || tags.Any(tag => request.ExcludedTags.Contains(tag, StringComparer.OrdinalIgnoreCase));

    /// <summary>A title restored by hand must not be cleaned again the next day: only a new playback ends this.</summary>
    private static bool IsRestored(PlanRequest request, ResumableItem item)
        => request.Restored.Any(entry => entry.Item.ItemId == item.Id
            && entry.Item.Before.Count > 0
            && SameDate(entry.Item.Before[0].LastPlayed, item.States[0].LastPlayed));

    private static bool IsRestored(PlanRequest request, SeriesProgress series)
        => request.Restored.Any(entry => entry.Item.SeriesKey == series.Key && series.LastPlayed <= entry.StatusDate);
}
