using System;
using System.Collections.Generic;
using Jellyfin.Plugin.DropOff.Core;

namespace Jellyfin.Plugin.DropOff.Compat;

/// <summary>
/// Everything the cleanup asks of Jellyfin. The rules and the service know no Jellyfin type, so a change of API
/// between two versions only ever concerns this folder.
/// </summary>
public interface IJellyfinGateway
{
    /// <summary>Lists the users.</summary>
    /// <returns>The users.</returns>
    IReadOnlyList<UserRef> GetUsers();

    /// <summary>Gets the content of Continue Watching, as the user sees it.</summary>
    /// <param name="userId">The user.</param>
    /// <returns>The titles.</returns>
    IReadOnlyList<ResumableItem> GetResumable(Guid userId);

    /// <summary>Gets the series in Next Up, as the user sees them: those already hidden are not included.</summary>
    /// <param name="userId">The user.</param>
    /// <returns>The series.</returns>
    IReadOnlyList<SeriesProgress> GetNextUp(Guid userId);

    /// <summary>Gets where a user is in a series.</summary>
    /// <param name="userId">The user.</param>
    /// <param name="seriesId">The series.</param>
    /// <returns>The progress, or null when the series no longer exists.</returns>
    SeriesProgress? FindSeries(Guid userId, Guid seriesId);

    /// <summary>Reads the play data of an item.</summary>
    /// <param name="userId">The user.</param>
    /// <param name="itemId">The item.</param>
    /// <returns>The data, or null when the user or the item no longer exists.</returns>
    PlayState? GetPlayState(Guid userId, Guid itemId);

    /// <summary>Writes the play data of an item. Favorites, ratings and track choices are kept.</summary>
    /// <param name="userId">The user.</param>
    /// <param name="state">The data.</param>
    void SavePlayState(Guid userId, PlayState state);

    /// <summary>Adds the content of the collections to a list of items.</summary>
    /// <param name="itemIds">The items.</param>
    /// <returns>The items, and the content of those that are collections.</returns>
    IReadOnlySet<Guid> ExpandCollections(IEnumerable<Guid> itemIds);

    /// <summary>Gets the limits Jellyfin applies while playing.</summary>
    /// <returns>The limits.</returns>
    ServerLimits GetLimits();
}
