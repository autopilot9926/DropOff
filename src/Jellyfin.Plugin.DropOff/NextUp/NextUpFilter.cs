using System;
using System.Linq;
using System.Reflection;
using Jellyfin.Plugin.DropOff.Compat;
using Jellyfin.Plugin.DropOff.Storage;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.TV;
using MediaBrowser.Model.Querying;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.DropOff.NextUp;

/// <summary>
/// Stands in front of Jellyfin's Next Up service and leaves out the hidden series, for every client.
/// Nothing is written to the play data, so watched episodes and their dates are intact.
/// </summary>
/// <remarks>
/// A proxy rather than a class implementing the interface: if a later version of Jellyfin adds a member to it,
/// the call goes straight through instead of preventing the plugin from loading.
/// </remarks>
public class NextUpFilter : DispatchProxy
{
    private ITVSeriesManager _inner = null!;
    private HistoryStore _history = null!;

    /// <summary>Wraps the service that is already registered.</summary>
    /// <param name="services">The services of the server.</param>
    public static void Register(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.LastOrDefault(service => service.ServiceType == typeof(ITVSeriesManager)) is not { } original)
        {
            return;
        }

        services.Remove(original);
        services.AddSingleton(provider => Wrap(
            (ITVSeriesManager)(original.ImplementationInstance
                ?? original.ImplementationFactory?.Invoke(provider)
                ?? ActivatorUtilities.CreateInstance(provider, original.ImplementationType!)),
            provider.GetRequiredService<HistoryStore>()));
    }

    /// <summary>Wraps a service.</summary>
    /// <param name="inner">The service.</param>
    /// <param name="history">The history, which knows the hidden series.</param>
    /// <returns>The filtered service.</returns>
    internal static ITVSeriesManager Wrap(ITVSeriesManager inner, HistoryStore history)
    {
        var proxy = Create<ITVSeriesManager, NextUpFilter>();
        var filter = (NextUpFilter)(object)proxy;
        filter._inner = inner;
        filter._history = history;
        return proxy;
    }

    /// <inheritdoc />
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);

        // On the page of a series, the next episode is still shown.
        if (targetMethod.ReturnType != typeof(QueryResult<BaseItem>)
            || args?.OfType<NextUpQuery>().FirstOrDefault() is not { User: { } user } query
            || (query.SeriesId is { } seriesId && seriesId != Guid.Empty)
            || _history.GetHiddenSeries(user.Id) is not { Count: > 0 } hidden)
        {
            return Call(targetMethod, args);
        }

        // Hidden series must not use up places in the page the client asked for. A series gives two episodes
        // at most: the next one, and the next one to watch again.
        var (start, limit) = (query.StartIndex, query.Limit);
        QueryResult<BaseItem> result;
        try
        {
            query.StartIndex = null;
            query.Limit = query.EnableTotalRecordCount ? null : limit + (start ?? 0) + (2 * hidden.Count);
            result = (QueryResult<BaseItem>)Call(targetMethod, args)!;
        }
        finally
        {
            query.StartIndex = start;
            query.Limit = limit;
        }

        var visible = result.Items
            .Where(item => item is not Episode episode || JellyfinCompat.GetSeriesKey(episode) is not { } key || !hidden.Contains(key))
            .ToList();
        return new QueryResult<BaseItem>(
            start,
            query.EnableTotalRecordCount ? visible.Count : result.TotalRecordCount,
            visible.Skip(start ?? 0).Take(limit ?? int.MaxValue).ToArray());
    }

    private object? Call(MethodInfo method, object?[]? args)
        => method.Invoke(_inner, BindingFlags.DoNotWrapExceptions, null, args, null);
}
