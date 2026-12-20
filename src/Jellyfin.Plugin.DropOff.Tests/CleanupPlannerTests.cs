using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.DropOff.Configuration;
using Jellyfin.Plugin.DropOff.Core;
using Xunit;

namespace Jellyfin.Plugin.DropOff.Tests;

public sealed class CleanupPlannerTests
{
    private static readonly DateTime _now = new(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);
    private static readonly UserRef _user = new(Guid.NewGuid(), "Sam");

    [Theory]
    [InlineData(MediaKind.Movie, 89, false)]
    [InlineData(MediaKind.Movie, 90, true)]
    [InlineData(MediaKind.Episode, 59, false)]
    [InlineData(MediaKind.Episode, 60, true)]
    [InlineData(MediaKind.Other, 89, false)]
    [InlineData(MediaKind.Other, 90, true)]
    public void EachKindHasItsOwnDelay(MediaKind kind, int days, bool removed)
        => Assert.Equal(removed, Plan([Item(50, days, kind)]).Any(x => x.Reason == CleanupReason.Inactive));

    [Theory]
    [InlineData(5, 14, true)]
    [InlineData(5, 13, false)]
    [InlineData(10, 14, false)]
    public void AFalseStartIsRemovedSooner(int percent, int days, bool removed)
        => Assert.Equal(removed, Plan([Item(percent, days)]).Any(x => x.Reason == CleanupReason.FalseStart));

    [Theory]
    [InlineData(AlmostFinishedAction.MarkWatched, CleanupAction.MarkWatched)]
    [InlineData(AlmostFinishedAction.Remove, CleanupAction.RemoveFromResume)]
    public void TheActionForAlmostFinishedTitlesIsChosen(AlmostFinishedAction choice, CleanupAction expected)
    {
        var item = Assert.Single(Plan([Item(88, 8)], rules: new CleanupRules { AlmostFinishedAction = choice }));
        Assert.Equal(expected, item.Action);
        Assert.Equal("Progress 88% (>= 85%), inactive for 8 days", item.ReasonText);
    }

    [Fact]
    public void AlmostFinishedWinsOverInactivity()
        => Assert.Equal(CleanupReason.AlmostFinished, Assert.Single(Plan([Item(88, 400)])).Reason);

    [Fact]
    public void ZeroTurnsEveryRuleOff()
    {
        var rules = new CleanupRules { MovieDays = 0, EpisodeDays = 0, OtherDays = 0, FalseStartPercent = 0, AlmostFinishedPercent = 0, NextUpDays = 0 };
        Assert.Empty(Plan([Item(1, 900), Item(50, 900), Item(99, 900)], [Series(900)], rules));
    }

    [Fact]
    public void ATitleWithoutADateIsLeftAlone()
    {
        var item = Item(50, 900);
        Assert.Empty(Plan([item with { States = [item.States[0] with { LastPlayed = null }] }]));
    }

    [Fact]
    public void WithoutARunningTimeOnlyInactivityApplies()
    {
        var item = Item(1, 30) with { RuntimeTicks = null };
        Assert.Empty(Plan([item]));
        Assert.Null(Assert.Single(Plan([Item(1, 90) with { RuntimeTicks = null }])).Percent);
    }

    [Fact]
    public void TheMostRecentVersionCounts()
    {
        var item = Item(50, 200);
        var recent = new PlayState(Guid.NewGuid(), 10, false, 0, _now.AddDays(-1));
        Assert.Empty(Plan([item with { States = [.. item.States, recent] }]));
    }

    [Fact]
    public void ExclusionsByTagTitleSeriesOrCollectionProtect()
    {
        var series = Guid.NewGuid();
        var (items, excluded) = CleanupPlanner.Plan(Request(
            [Item(50, 200) with { Tags = ["Keep-Watching"] }, Item(50, 200, MediaKind.Episode) with { Lineage = [Guid.NewGuid(), series] }, Item(50, 2)],
            [Series(400) with { Id = series }, Series(400) with { Tags = ["no-cleanup"] }]) with
        {
            ExcludedItems = new HashSet<Guid> { series }
        });
        Assert.Empty(items);
        Assert.Equal(4, excluded);
    }

    [Theory]
    [InlineData(179, false)]
    [InlineData(180, true)]
    public void AnAbandonedSeriesIsHidden(int days, bool hidden)
        => Assert.Equal(hidden, Plan([], [Series(days)]).Any(x => x.Action == CleanupAction.HideFromNextUp));

    [Fact]
    public void ASeriesWaitingForItsNextSeasonIsNotAbandoned()
    {
        Assert.Empty(Plan([], [Series(400) with { NextEpisodeAdded = _now.AddDays(-3) }]));
        Assert.Single(Plan([], [Series(400) with { NextEpisodeAdded = _now.AddDays(-181) }]));
    }

    [Fact]
    public void RemovingTheOnlyStartedEpisodeHidesTheSeries()
    {
        var series = Series(20) with { HasWatchedEpisode = false };
        var pilot = Item(6, 20, MediaKind.Episode) with { SeriesId = series.Id };

        Assert.Equal([CleanupReason.FalseStart, CleanupReason.NeverStartedSeries], Plan([pilot], found: series).Select(x => x.Reason));

        // An episode was watched, or another one is in progress: the series is still being followed.
        Assert.Single(Plan([pilot], found: series with { HasWatchedEpisode = true }));
        Assert.Single(Plan([pilot, Item(50, 1, MediaKind.Episode) with { SeriesId = series.Id }], found: series));
    }

    [Fact]
    public void ARestoredTitleIsLeftAloneUntilItIsPlayedAgain()
    {
        var item = Item(50, 200);
        var restored = new HistoryEntry
        {
            Id = Guid.NewGuid(), RunId = Guid.NewGuid(), Date = _now, Item = Assert.Single(Plan([item])), Status = HistoryStatus.Restored, StatusDate = _now
        };
        Assert.Empty(CleanupPlanner.Plan(Request([item], []) with { Restored = [restored] }).Items);

        var playedAgain = item with { States = [item.States[0] with { LastPlayed = _now.AddDays(-100) }] };
        Assert.Single(CleanupPlanner.Plan(Request([playedAgain], []) with { Restored = [restored] }).Items);
    }

    internal static ResumableItem Item(int percent, int days, MediaKind kind = MediaKind.Movie)
    {
        var id = Guid.NewGuid();
        return new ResumableItem
        {
            Id = id, Title = "Title", Kind = kind, RuntimeTicks = 100_000, Lineage = [id],
            States = [new PlayState(id, percent * 1000, false, 0, _now.AddDays(-days))]
        };
    }

    private static SeriesProgress Series(int days) => new()
    {
        Id = Guid.NewGuid(), Key = Guid.NewGuid().ToString(), Title = "Series", LastPlayed = _now.AddDays(-days), HasWatchedEpisode = true
    };

    private static IReadOnlyList<CleanupItem> Plan(
        IReadOnlyList<ResumableItem> items, IReadOnlyList<SeriesProgress>? nextUp = null, CleanupRules? rules = null, SeriesProgress? found = null)
        => CleanupPlanner.Plan(Request(items, nextUp ?? [], rules, found)).Items;

    private static PlanRequest Request(
        IReadOnlyList<ResumableItem> items, IReadOnlyList<SeriesProgress> nextUp, CleanupRules? rules = null, SeriesProgress? found = null) => new()
    {
        User = _user, Rules = rules ?? new CleanupRules(), Now = _now, Resumable = items, NextUp = nextUp,
        FindSeries = _ => found, ExcludedTags = new PluginConfiguration().ExcludedTags
    };
}
