using System;
using Jellyfin.Plugin.DropOff.Compat;
using Jellyfin.Plugin.DropOff.Configuration;
using Jellyfin.Plugin.DropOff.NextUp;
using Jellyfin.Plugin.DropOff.Services;
using Jellyfin.Plugin.DropOff.Storage;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Jellyfin.Plugin.DropOff;

/// <summary>Composition root of the plugin. Jellyfin finds the scheduled task by itself.</summary>
public sealed class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.TryAddSingleton(TimeProvider.System);
        serviceCollection.AddSingleton<Func<PluginConfiguration>>(() => Plugin.Instance?.Configuration ?? new PluginConfiguration());
        serviceCollection.AddSingleton<HistoryStore>();
        serviceCollection.AddSingleton<IJellyfinGateway, JellyfinGateway>();
        serviceCollection.AddSingleton<DropOffService>();

        NextUpFilter.Register(serviceCollection);
        serviceCollection.AddHostedService<SeriesResumedWatcher>();
    }
}
