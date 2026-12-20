using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.DropOff.Core;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.TV;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;
#if NET9_0_OR_GREATER
using Jellyfin.Database.Implementations.Entities;
#else
using Jellyfin.Data.Entities;
#endif

namespace Jellyfin.Plugin.DropOff.Compat;

/// <summary>Talks to Jellyfin.</summary>
public sealed class JellyfinGateway : IJellyfinGateway
{
    [ThreadStatic]
    private static bool _isWriting;

    private readonly IUserManager _users;
    private readonly IUserDataManager _userData;
    private readonly ILibraryManager _library;
    private readonly ITVSeriesManager _tv;
    private readonly IServerConfigurationManager _server;

    /// <summary>Initializes a new instance of the <see cref="JellyfinGateway"/> class.</summary>
    /// <param name="users">The users.</param>
    /// <param name="userData">The play data.</param>
    /// <param name="library">The library.</param>
    /// <param name="tv">The Next Up list.</param>
    /// <param name="server">The server configuration.</param>
    public JellyfinGateway(
        IUserManager users,
        IUserDataManager userData,
        ILibraryManager library,
        ITVSeriesManager tv,
        IServerConfigurationManager server)
    {
        _users = users;
        _userData = userData;
        _library = library;
        _tv = tv;
        _server = server;
    }

    /// <summary>Gets a value indicating whether the plugin is saving play data on the current thread, where the resulting events are raised.</summary>
    internal static bool IsWriting => _isWriting;

    /// <inheritdoc />
    public IReadOnlyList<UserRef> GetUsers()
        => _users.ListUsers().Select(user => new UserRef(user.Id, user.Username)).ToList();

    /// <inheritdoc />
    public IReadOnlyList<ResumableItem> GetResumable(Guid userId)
    {
        if (_users.GetUserById(userId) is not { } user)
        {
            return [];
        }

        // The same query as the endpoint behind Continue Watching.
        var query = JellyfinCompat.CreateQuery(user);
        query.IsResumable = true;
        query.IsVirtualItem = false;
        query.CollapseBoxSetItems = false;

        return _library.GetItemList(query)
            .Where(item => !item.IsFolder)
            .Select(item => ToResumable(user, item))
            .OfType<ResumableItem>()
            .ToList();
    }

    /// <inheritdoc />
    public IReadOnlyList<SeriesProgress> GetNextUp(Guid userId)
    {
        if (_users.GetUserById(userId) is not { } user)
        {
            return [];
        }

        return _tv.GetNextUp(new NextUpQuery { User = user }, new DtoOptions(true)).Items
            .OfType<Episode>()
            .DistinctBy(JellyfinCompat.GetSeriesKey)
            .Select(episode => ToProgress(user, episode.Series, episode))
            .OfType<SeriesProgress>()
            .ToList();
    }

    /// <inheritdoc />
    public SeriesProgress? FindSeries(Guid userId, Guid seriesId)
        => _users.GetUserById(userId) is { } user ? ToProgress(user, _library.GetItemById(seriesId) as Series, null) : null;

    /// <inheritdoc />
    public PlayState? GetPlayState(Guid userId, Guid itemId)
        => _users.GetUserById(userId) is { } user && ReadItem(itemId) is { } item ? ToState(user, item) : null;

    /// <inheritdoc />
    public void SavePlayState(Guid userId, PlayState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (_users.GetUserById(userId) is not { } user
            || ReadItem(state.ItemId) is not { } current
            || _userData.GetUserData(user, current) is not { } data)
        {
            throw new InvalidOperationException("The user or the item no longer exists.");
        }

        // Plugins that send watched titles to an online service listen for TogglePlayed.
        var reason = data.Played == state.Played ? UserDataSaveReason.UpdateUserData : UserDataSaveReason.TogglePlayed;
        data.PlaybackPositionTicks = state.PositionTicks;
        data.Played = state.Played;
        data.PlayCount = state.PlayCount;
        data.LastPlayedDate = state.LastPlayed;

        _isWriting = true;
        try
        {
            // Saved through the instance the server keeps in memory: since 10.11 it holds a copy of the play
            // data, which would stay out of date if another instance were used.
            _userData.SaveUserData(user, _library.GetItemById(state.ItemId) ?? current, data, reason, CancellationToken.None);
        }
        finally
        {
            _isWriting = false;
        }
    }

    /// <inheritdoc />
    public IReadOnlySet<Guid> ExpandCollections(IEnumerable<Guid> itemIds)
    {
        ArgumentNullException.ThrowIfNull(itemIds);
        var all = new HashSet<Guid>();
        foreach (var id in itemIds)
        {
            all.Add(id);
            if (_library.GetItemById(id) is BoxSet collection)
            {
                all.UnionWith(collection.GetLinkedChildren().Select(child => child.Id));
            }
        }

        return all;
    }

    /// <inheritdoc />
    public ServerLimits GetLimits()
        => new(_server.Configuration.MinResumePct, _server.Configuration.MaxResumePct);

    private static string TitleOf(BaseItem item)
    {
        if (item is not Episode episode)
        {
            return item.ProductionYear is { } year && !item.Name.EndsWith(')')
                ? string.Create(CultureInfo.InvariantCulture, $"{item.Name} ({year})")
                : item.Name;
        }

        var number = episode.ParentIndexNumber is { } season && episode.IndexNumber is { } index
            ? string.Create(CultureInfo.InvariantCulture, $" S{season:00}E{index:00}")
            : string.Empty;
        return $"{episode.SeriesName}{number} – {episode.Name}";
    }

    private ResumableItem? ToResumable(User user, BaseItem item)
    {
        if (ToState(user, item) is not { PositionTicks: > 0 } state)
        {
            return null;
        }

        // Only the version played last is listed. If the others kept their position, they would take its place.
        var states = JellyfinCompat.GetOtherVersions(item)
            .Select(id => GetPlayState(user.Id, id))
            .OfType<PlayState>()
            .Where(version => version.PositionTicks > 0)
            .Prepend(state)
            .ToList();

        var lineage = states.Select(version => version.ItemId).ToList();
#if NET10_0_OR_GREATER
        if (item is Video { PrimaryVersionId: { } primary })
        {
            lineage.Add(primary);
        }
#endif
        var episode = item as Episode;
        if (episode is not null)
        {
            lineage.Add(episode.SeasonId);
            lineage.Add(episode.SeriesId);
        }

        return new ResumableItem
        {
            Id = item.Id,
            Title = TitleOf(item),
            Kind = item is Movie ? MediaKind.Movie : episode is not null ? MediaKind.Episode : MediaKind.Other,
            RuntimeTicks = item.RunTimeTicks,
            States = states,
            SeriesId = episode is null || episode.SeriesId == Guid.Empty ? null : episode.SeriesId,
            Lineage = lineage,
            Tags = item.GetInheritedTags()
        };
    }

    private SeriesProgress? ToProgress(User user, Series? series, Episode? next)
    {
        if (series is null)
        {
            return null;
        }

        var key = (next is null ? null : JellyfinCompat.GetSeriesKey(next)) ?? series.GetPresentationUniqueKey();
        var query = JellyfinCompat.CreateQuery(user);
        query.IncludeItemTypes = [BaseItemKind.Episode];
        query.SeriesPresentationUniqueKey = key;

        var states = _library.GetItemList(query).Select(episode => ToState(user, episode)).OfType<PlayState>().ToList();
        return new SeriesProgress
        {
            Id = series.Id,
            Key = key,
            Title = series.Name,
            LastPlayed = states.Max(state => state.LastPlayed),
            NextEpisodeAdded = next?.DateCreated,
            HasWatchedEpisode = states.Any(state => state.Played),
            Tags = series.GetInheritedTags()
        };
    }

    /// <summary>Reads an item with its play data from the database rather than from memory.</summary>
    private BaseItem? ReadItem(Guid itemId)
    {
        var query = JellyfinCompat.CreateQuery(null);
        query.ItemIds = [itemId];
        return _library.GetItemList(query).FirstOrDefault(item => item.Id == itemId) ?? _library.GetItemById(itemId);
    }

    private PlayState? ToState(User user, BaseItem item)
        => _userData.GetUserData(user, item) is { } data
            ? new PlayState(item.Id, data.PlaybackPositionTicks, data.Played, data.PlayCount, data.LastPlayedDate)
            : null;
}
