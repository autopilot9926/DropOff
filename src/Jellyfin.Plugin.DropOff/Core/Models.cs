using System;
using System.Collections.Generic;
using System.Globalization;

namespace Jellyfin.Plugin.DropOff.Core;

/// <summary>The families of media that have their own delay.</summary>
public enum MediaKind
{
    /// <summary>A movie.</summary>
    Movie,

    /// <summary>An episode of a series.</summary>
    Episode,

    /// <summary>Anything else that can be resumed: home video, music video, audiobook...</summary>
    Other,

    /// <summary>A whole series, in Next Up.</summary>
    Series
}

/// <summary>What is done to a title.</summary>
public enum CleanupAction
{
    /// <summary>Its position is reset, so it leaves Continue Watching.</summary>
    RemoveFromResume,

    /// <summary>It is marked as watched.</summary>
    MarkWatched,

    /// <summary>The series no longer appears in Next Up. No play data changes.</summary>
    HideFromNextUp
}

/// <summary>Why a title is cleaned.</summary>
public enum CleanupReason
{
    /// <summary>Not played for too long.</summary>
    Inactive,

    /// <summary>Barely started.</summary>
    FalseStart,

    /// <summary>Only the end is missing.</summary>
    AlmostFinished,

    /// <summary>The series was left halfway.</summary>
    AbandonedSeries,

    /// <summary>The only started episode is being removed: without this, Jellyfin would suggest the series in Next Up.</summary>
    NeverStartedSeries
}

/// <summary>A user of the server.</summary>
/// <param name="Id">The identifier.</param>
/// <param name="Name">The name.</param>
public sealed record UserRef(Guid Id, string Name);

/// <summary>The play data of one file for one user.</summary>
/// <param name="ItemId">The item.</param>
/// <param name="PositionTicks">The resume position.</param>
/// <param name="Played">Whether it is marked as watched.</param>
/// <param name="PlayCount">The number of plays.</param>
/// <param name="LastPlayed">The date of the last playback, in UTC.</param>
public sealed record PlayState(Guid ItemId, long PositionTicks, bool Played, int PlayCount, DateTime? LastPlayed);

/// <summary>A title in Continue Watching.</summary>
public sealed record ResumableItem
{
    /// <summary>Gets the identifier.</summary>
    public required Guid Id { get; init; }

    /// <summary>Gets the title to display.</summary>
    public required string Title { get; init; }

    /// <summary>Gets the family of media.</summary>
    public required MediaKind Kind { get; init; }

    /// <summary>Gets the running time, when known.</summary>
    public long? RuntimeTicks { get; init; }

    /// <summary>Gets the state of the version in progress, then of the other versions also in progress.</summary>
    public required IReadOnlyList<PlayState> States { get; init; }

    /// <summary>Gets the series of an episode.</summary>
    public Guid? SeriesId { get; init; }

    /// <summary>Gets the identifiers that can exclude this title: its own, its season's and its series'.</summary>
    public IReadOnlyCollection<Guid> Lineage { get; init; } = [];

    /// <summary>Gets the tags, inherited ones included.</summary>
    public IReadOnlyCollection<string> Tags { get; init; } = [];
}

/// <summary>Where a user is in a series.</summary>
public sealed record SeriesProgress
{
    /// <summary>Gets the identifier.</summary>
    public required Guid Id { get; init; }

    /// <summary>Gets the key Jellyfin groups the episodes of a series by.</summary>
    public required string Key { get; init; }

    /// <summary>Gets the title.</summary>
    public required string Title { get; init; }

    /// <summary>Gets the date of the last playback of any episode.</summary>
    public DateTime? LastPlayed { get; init; }

    /// <summary>Gets the date the next episode was added to the library.</summary>
    public DateTime? NextEpisodeAdded { get; init; }

    /// <summary>Gets a value indicating whether at least one episode was watched to the end.</summary>
    public bool HasWatchedEpisode { get; init; }

    /// <summary>Gets the tags, inherited ones included.</summary>
    public IReadOnlyCollection<string> Tags { get; init; } = [];
}

/// <summary>One thing to clean, and why.</summary>
public sealed record CleanupItem
{
    /// <summary>Gets the user.</summary>
    public required Guid UserId { get; init; }

    /// <summary>Gets the name of the user.</summary>
    public required string UserName { get; init; }

    /// <summary>Gets the item, or the series.</summary>
    public required Guid ItemId { get; init; }

    /// <summary>Gets the title to display.</summary>
    public required string Title { get; init; }

    /// <summary>Gets the family of media.</summary>
    public required MediaKind Kind { get; init; }

    /// <summary>Gets what is done.</summary>
    public required CleanupAction Action { get; init; }

    /// <summary>Gets why it is done.</summary>
    public required CleanupReason Reason { get; init; }

    /// <summary>Gets the days since the last playback.</summary>
    public int Days { get; init; }

    /// <summary>Gets the progress in percent, when known.</summary>
    public double? Percent { get; init; }

    /// <summary>Gets the limit of the rule that applied, in days or in percent.</summary>
    public int Threshold { get; init; }

    /// <summary>Gets the key of the series, for <see cref="CleanupAction.HideFromNextUp"/>.</summary>
    public string? SeriesKey { get; init; }

    /// <summary>Gets the play data before the cleanup.</summary>
    public IReadOnlyList<PlayState> Before { get; init; } = [];

    /// <summary>Gets the reason in plain English, for the log and for API clients. The dashboard writes its own, translated.</summary>
    public string ReasonText => Reason switch
    {
        CleanupReason.FalseStart => string.Create(CultureInfo.InvariantCulture, $"Progress {Percent:0.#}% (< {Threshold}%), inactive for {Days} days"),
        CleanupReason.AlmostFinished => string.Create(CultureInfo.InvariantCulture, $"Progress {Percent:0.#}% (>= {Threshold}%), inactive for {Days} days"),
        CleanupReason.NeverStartedSeries => "No episode watched, and the only one started is removed",
        _ => string.Create(CultureInfo.InvariantCulture, $"Inactive for {Days} days (limit: {Threshold})")
    };
}

/// <summary>The outcome of a simulation or of a cleanup.</summary>
public sealed record CleanupReport
{
    /// <summary>Gets the identifier of the run.</summary>
    public required Guid Id { get; init; }

    /// <summary>Gets the date, in UTC.</summary>
    public required DateTime Date { get; init; }

    /// <summary>Gets a value indicating whether nothing was changed.</summary>
    public required bool Simulated { get; init; }

    /// <summary>Gets what was, or would be, cleaned.</summary>
    public required IReadOnlyList<CleanupItem> Items { get; init; }

    /// <summary>Gets how many titles an exclusion protected.</summary>
    public int Excluded { get; init; }

    /// <summary>Gets how many titles could not be cleaned; the server log has the details.</summary>
    public int Failed { get; init; }
}

/// <summary>What became of a cleaned title.</summary>
public enum HistoryStatus
{
    /// <summary>It is cleaned, and can be restored.</summary>
    Cleaned,

    /// <summary>It was restored. It is left alone until it is played again.</summary>
    Restored,

    /// <summary>The user went back to the series, which returned to Next Up by itself.</summary>
    Resumed
}

/// <summary>A cleaned title, with what is needed to restore it.</summary>
public sealed record HistoryEntry
{
    /// <summary>Gets the identifier.</summary>
    public required Guid Id { get; init; }

    /// <summary>Gets the run it belongs to.</summary>
    public required Guid RunId { get; init; }

    /// <summary>Gets the date, in UTC.</summary>
    public required DateTime Date { get; init; }

    /// <summary>Gets what was cleaned.</summary>
    public required CleanupItem Item { get; init; }

    /// <summary>Gets what became of it.</summary>
    public HistoryStatus Status { get; init; }

    /// <summary>Gets the date of the last change of <see cref="Status"/>.</summary>
    public DateTime? StatusDate { get; init; }
}

/// <summary>The outcome of a restoration.</summary>
/// <param name="Restored">How many titles are back.</param>
/// <param name="Skipped">How many were left as they are: played again since, or deleted.</param>
public sealed record RestoreResult(int Restored, int Skipped);

/// <summary>The limits Jellyfin itself applies while playing.</summary>
/// <param name="MinPercent">Under this progress, the position is not kept.</param>
/// <param name="MaxPercent">Above this progress, the title is marked as watched.</param>
public sealed record ServerLimits(int MinPercent, int MaxPercent);
