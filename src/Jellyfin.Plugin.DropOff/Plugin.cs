using System;
using System.Collections.Generic;
using Jellyfin.Plugin.DropOff.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.DropOff;

/// <summary>Entry point of the plugin.</summary>
public sealed class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    /// <summary>Initializes a new instance of the <see cref="Plugin"/> class.</summary>
    /// <param name="applicationPaths">The server paths.</param>
    /// <param name="xmlSerializer">The serializer.</param>
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    /// <summary>Gets the instance created by the server.</summary>
    public static Plugin? Instance { get; private set; }

    /// <inheritdoc />
    public override string Name => "DropOff";

    /// <inheritdoc />
    public override string Description => "Keeps Continue Watching and Next Up free of what you gave up on.";

    /// <inheritdoc />
    public override Guid Id => Guid.Parse("3c9e5b1a-7d42-4f86-b0e3-9a61c27f58d4");

    /// <inheritdoc />
    public override void UpdateConfiguration(BasePluginConfiguration configuration)
    {
        // Called by the server's configuration endpoint, which is restricted to administrators
        // and turns ArgumentException into "400 Bad Request".
        if (configuration is PluginConfiguration typed && ConfigurationRules.Validate(typed) is { Count: > 0 } errors)
        {
            throw new ArgumentException(string.Join(' ', errors), nameof(configuration));
        }

        base.UpdateConfiguration(configuration);
    }

    /// <inheritdoc />
    public IEnumerable<PluginPageInfo> GetPages() =>
    [
        new PluginPageInfo
        {
            Name = Name,
            DisplayName = Name,
            EmbeddedResourcePath = $"{GetType().Namespace}.Web.configPage.html",
            EnableInMainMenu = true,
            MenuSection = "server",
            MenuIcon = "auto_delete"
        }
    ];
}
