using System;
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.DropOff.Configuration;

#pragma warning disable CA1819 // The XML serializer of Jellyfin works with arrays.

/// <summary>What to do with a title that is almost finished.</summary>
public enum AlmostFinishedAction
{
    /// <summary>Mark it as watched.</summary>
    MarkWatched,

    /// <summary>Only remove it from Continue Watching.</summary>
    Remove
}

/// <summary>How a user departs from the global rules.</summary>
public enum UserMode
{
    /// <summary>Nothing is ever cleaned for this user.</summary>
    Disabled,

    /// <summary>The user has their own rules.</summary>
    Custom
}

/// <summary>Settings as stored by Jellyfin.</summary>
public sealed class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>Gets or sets a value indicating whether the scheduled task really cleans. When false, it only simulates.</summary>
    public bool AutomaticCleanup { get; set; }

    /// <summary>Gets or sets how many cleaned titles are kept in the history.</summary>
    public int HistoryLimit { get; set; } = 500;

    /// <summary>Gets or sets the rules of everyone without their own.</summary>
    public CleanupRules Rules { get; set; } = new();

    /// <summary>Gets or sets the users who depart from the global rules.</summary>
    public UserRules[] Users { get; set; } = [];

    /// <summary>Gets or sets the identifiers of the movies, series or collections that are never cleaned.</summary>
    public string[] ExcludedItems { get; set; } = [];

    /// <summary>Gets or sets the tags that protect a title.</summary>
    public string[] ExcludedTags { get; set; } = ["keep-watching", "no-cleanup"];
}

/// <summary>The cleanup rules. A value of 0 turns off the rule it belongs to.</summary>
public sealed class CleanupRules
{
    /// <summary>Gets or sets the days without playback after which a movie is removed.</summary>
    public int MovieDays { get; set; } = 90;

    /// <summary>Gets or sets the days without playback after which an episode is removed.</summary>
    public int EpisodeDays { get; set; } = 60;

    /// <summary>Gets or sets the days without playback after which any other media is removed.</summary>
    public int OtherDays { get; set; } = 90;

    /// <summary>Gets or sets the progress, in percent, under which a title is a false start.</summary>
    public int FalseStartPercent { get; set; } = 10;

    /// <summary>Gets or sets the days to wait before removing a false start.</summary>
    public int FalseStartDays { get; set; } = 14;

    /// <summary>Gets or sets the progress, in percent, above which a title is almost finished.</summary>
    public int AlmostFinishedPercent { get; set; } = 85;

    /// <summary>Gets or sets the days to wait before handling an almost finished title.</summary>
    public int AlmostFinishedDays { get; set; } = 7;

    /// <summary>Gets or sets what to do with an almost finished title.</summary>
    public AlmostFinishedAction AlmostFinishedAction { get; set; }

    /// <summary>Gets or sets the days without playback after which a series leaves Next Up.</summary>
    public int NextUpDays { get; set; } = 180;
}

/// <summary>The choice made for one user.</summary>
public sealed class UserRules
{
    /// <summary>Gets or sets the user.</summary>
    public Guid UserId { get; set; }

    /// <summary>Gets or sets how the user departs from the global rules.</summary>
    public UserMode Mode { get; set; }

    /// <summary>Gets or sets the rules, used when <see cref="Mode"/> is <see cref="UserMode.Custom"/>.</summary>
    public CleanupRules Rules { get; set; } = new();
}
