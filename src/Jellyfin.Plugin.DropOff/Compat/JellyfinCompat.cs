using System;
using System.Collections.Generic;
using System.Linq;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Tasks;
#if NET9_0_OR_GREATER
using Jellyfin.Database.Implementations.Entities;
#else
using Jellyfin.Data.Entities;
#endif

namespace Jellyfin.Plugin.DropOff.Compat;

/// <summary>
/// What depends on the version of Jellyfin.
/// <list type="bullet">
/// <item>10.10 (net8.0): <c>User</c> is in Jellyfin.Data, and the type of a trigger is a string. Queries only load the fields asked for.</item>
/// <item>10.11 (net9.0): <c>User</c> moved to Jellyfin.Database.Implementations, and the type of a trigger is an enum.</item>
/// <item>10.11.9: <c>IUserManager.Users</c> became <c>GetUsers()</c>, in the middle of a generation.</item>
/// <item>12.0 (net10.0): each version of a video (4K, 1080p...) has its own position.</item>
/// </list>
/// </summary>
internal static class JellyfinCompat
{
    // Both names exist within 10.11, so the choice cannot be made when compiling: calling the wrong one
    // would throw MissingMethodException on part of the servers.
    private static readonly Func<IUserManager, IEnumerable<User>> _getUsers =
        (typeof(IUserManager).GetMethod("GetUsers", Type.EmptyTypes)
            ?? typeof(IUserManager).GetProperty("Users")?.GetMethod
            ?? throw new MissingMethodException(nameof(IUserManager), "GetUsers"))
        .CreateDelegate<Func<IUserManager, IEnumerable<User>>>();

    /// <summary>Lists the users.</summary>
    /// <param name="manager">The user manager.</param>
    /// <returns>The users.</returns>
    public static IReadOnlyList<User> ListUsers(this IUserManager manager) => _getUsers(manager).ToList();

    /// <summary>Creates a query that also returns the alternate versions of videos, where they have their own play data.</summary>
    /// <param name="user">The user, or null for the whole library.</param>
    /// <returns>The query.</returns>
    public static InternalItemsQuery CreateQuery(User? user)
    {
        var query = user is null ? new InternalItemsQuery() : new InternalItemsQuery(user);
        query.Recursive = true;

        // Every field: 10.10 leaves out, without a word, those that were not asked for, such as tags and dates.
        query.DtoOptions = new DtoOptions(true) { EnableImages = false, EnableUserData = true };
#if NET10_0_OR_GREATER
        query.IncludeOwnedItems = true;
#endif
        return query;
    }

    /// <summary>Gets the other versions of a video, where they have their own play data.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The identifiers of the versions, without the item itself.</returns>
    public static IReadOnlyList<Guid> GetOtherVersions(BaseItem item)
    {
#if NET10_0_OR_GREATER
        return item is Video video
            ? video.GetAllVersions().Select(version => version.Id).Where(id => id != item.Id).Distinct().ToList()
            : [];
#else
        _ = item;
        return [];
#endif
    }

    /// <summary>Gets the key Jellyfin groups the episodes of a series by.</summary>
    /// <param name="episode">The episode.</param>
    /// <returns>The key, or null for an episode without a series.</returns>
    public static string? GetSeriesKey(Episode episode)
    {
        // 10.10 only loads the key when the client asks for it: the episode kept in memory always has it.
        var key = episode.SeriesPresentationUniqueKey;
        return string.IsNullOrEmpty(key)
            ? (BaseItem.LibraryManager?.GetItemById(episode.Id) as Episode)?.SeriesPresentationUniqueKey
            : key;
    }

    /// <summary>Creates the trigger of a task that runs every day.</summary>
    /// <param name="time">The time of day.</param>
    /// <returns>The trigger.</returns>
    public static TaskTriggerInfo DailyTrigger(TimeSpan time) => new()
    {
#if NET9_0_OR_GREATER
        Type = TaskTriggerInfoType.DailyTrigger,
#else
        Type = TaskTriggerInfo.TriggerDaily,
#endif
        TimeOfDayTicks = time.Ticks
    };
}
