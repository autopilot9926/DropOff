using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.DropOff.Compat;
using Jellyfin.Plugin.DropOff.Configuration;
using Jellyfin.Plugin.DropOff.Services;
using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.DropOff.Tasks;

/// <summary>Cleans once a day, or only simulates until automatic cleanup is turned on.</summary>
public sealed class DropOffScheduledTask : IScheduledTask
{
    private readonly DropOffService _service;
    private readonly Func<PluginConfiguration> _configuration;

    /// <summary>Initializes a new instance of the <see cref="DropOffScheduledTask"/> class.</summary>
    /// <param name="service">The cleanup service.</param>
    /// <param name="configuration">Gets the current settings.</param>
    public DropOffScheduledTask(DropOffService service, Func<PluginConfiguration> configuration)
    {
        _service = service;
        _configuration = configuration;
    }

    /// <inheritdoc />
    public string Name => "Clean up Continue Watching and Next Up";

    /// <inheritdoc />
    public string Key => "DropOffCleanup";

    /// <inheritdoc />
    public string Description => "Removes abandoned titles according to the rules of DropOff. Only simulates until automatic cleanup is turned on.";

    /// <inheritdoc />
    public string Category => "DropOff";

    /// <inheritdoc />
    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
        => _service.RunAsync(!_configuration().AutomaticCleanup, progress, cancellationToken);

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() => [JellyfinCompat.DailyTrigger(TimeSpan.FromHours(4))];
}
