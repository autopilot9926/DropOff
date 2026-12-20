using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.DropOff.Compat;
using Jellyfin.Plugin.DropOff.Configuration;
using Jellyfin.Plugin.DropOff.Core;
using Jellyfin.Plugin.DropOff.Services;
using Jellyfin.Plugin.DropOff.Storage;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;

namespace Jellyfin.Plugin.DropOff.Tests;

public sealed class DropOffServiceTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("dropoff").FullName;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeServer _server = new();
    private readonly PluginConfiguration _configuration = new();

    private string HistoryFile => Path.Combine(_folder, "DropOff", "history.json");

    [Fact]
    public async Task ASimulationChangesNothing()
    {
        _server.Add(CleanupPlannerTests.Item(50, 200));
        var report = await Service().RunAsync(true, null, default);

        Assert.True(report.Simulated);
        Assert.Single(report.Items);
        Assert.Equal(0, _server.Writes);
        Assert.Empty(Store().GetEntries());
        Assert.Equal(report.Id, Store().GetReport()!.Id);
    }

    [Fact]
    public async Task RestoringPutsEverythingBackThenProtects()
    {
        var item = CleanupPlannerTests.Item(88, 200);
        _server.Add(item);
        var service = Service();
        await service.RunAsync(false, null, default);

        var cleaned = _server.States[item.Id];
        Assert.Equal((0, true, 1), (cleaned.PositionTicks, cleaned.Played, cleaned.PlayCount));

        // From the file, as after a restart.
        service = Service();
        var entry = Assert.Single(Store().GetEntries());
        Assert.Equal(new RestoreResult(1, 0), await service.RestoreAsync(new HashSet<Guid> { entry.Id }, default));
        Assert.Equal(item.States[0], _server.States[item.Id]);

        Assert.Empty((await service.RunAsync(false, null, default)).Items);
        Assert.Single(Store().GetEntries());
        Assert.Equal(new RestoreResult(0, 1), await service.RestoreAsync(new HashSet<Guid> { entry.Id }, default));
    }

    [Fact]
    public async Task RestoringTwiceKeepsOneEntry()
    {
        var item = CleanupPlannerTests.Item(50, 200);
        _server.Add(item);
        var service = Service();
        for (var i = 0; i < 2; i++)
        {
            // Played again between the two, long ago enough to be cleaned again.
            _server.States[item.Id] = item.States[0];
            await service.RunAsync(false, null, default);
            await service.RestoreAsync(Store().GetEntries().Where(entry => entry.Status == HistoryStatus.Cleaned).Select(entry => entry.Id).ToHashSet(), default);
            item = item with { States = [item.States[0] with { LastPlayed = item.States[0].LastPlayed!.Value.AddDays(5) }] };
            _server.Replace(item);
        }

        Assert.Equal(HistoryStatus.Restored, Assert.Single(Store().GetEntries()).Status);
    }

    [Fact]
    public async Task ATitlePlayedAgainIsNotOverwritten()
    {
        var item = CleanupPlannerTests.Item(50, 200);
        _server.Add(item);
        var service = Service();
        await service.RunAsync(false, null, default);

        var newer = _server.States[item.Id] with { PositionTicks = 7, LastPlayed = _time.GetUtcNow().UtcDateTime };
        _server.States[item.Id] = newer;
        var ids = Store().GetEntries().Select(entry => entry.Id).ToHashSet();
        Assert.Equal(new RestoreResult(0, 1), await service.RestoreAsync(ids, default));
        Assert.Equal(newer, _server.States[item.Id]);
    }

    [Fact]
    public async Task AFailureIsCountedAndDoesNotStopTheOthers()
    {
        var (bad, good) = (CleanupPlannerTests.Item(50, 200), CleanupPlannerTests.Item(50, 200));
        _server.Add(bad);
        _server.Add(good);
        _server.Broken = bad.Id;

        var report = await Service().RunAsync(false, null, default);
        Assert.Equal(1, report.Failed);
        Assert.Equal(good.Id, Assert.Single(report.Items).ItemId);
        Assert.Equal(good.Id, Assert.Single(Store().GetEntries()).Item.ItemId);
    }

    [Fact]
    public async Task EveryVersionInProgressIsClearedAndRestored()
    {
        var item = CleanupPlannerTests.Item(50, 200);
        var other = new PlayState(Guid.NewGuid(), 99, false, 0, item.States[0].LastPlayed);
        item = item with { States = [item.States[0], other] };
        _server.Add(item);
        var service = Service();
        await service.RunAsync(false, null, default);
        Assert.All(_server.States.Values, state => Assert.Equal(0, state.PositionTicks));

        await service.RestoreAsync(Store().GetEntries().Select(entry => entry.Id).ToHashSet(), default);
        Assert.Equal(item.States, item.States.Select(state => _server.States[state.ItemId]));
    }

    [Fact]
    public async Task AUserCanBeLeftAloneOrHaveTheirOwnRules()
    {
        _server.Add(CleanupPlannerTests.Item(50, 40));
        _configuration.Users = [new UserRules { UserId = _server.User.Id, Mode = UserMode.Custom, Rules = new CleanupRules { MovieDays = 30 } }];
        Assert.Single((await Service().RunAsync(true, null, default)).Items);

        _configuration.Rules.MovieDays = 10;
        _configuration.Users[0].Mode = UserMode.Disabled;
        Assert.Empty((await Service().RunAsync(true, null, default)).Items);
    }

    [Fact]
    public void AHiddenSeriesSurvivesTheLimitAndAClearedHistory()
    {
        var store = Store();
        var hidden = Entry(CleanupAction.HideFromNextUp, "key");
        store.Add([hidden], 50);
        store.Add(Enumerable.Range(0, 60).Select(_ => Entry(CleanupAction.RemoveFromResume, null)).ToList(), 50);
        store.Add([Entry(CleanupAction.RemoveFromResume, null)], 50);
        Assert.Equal(51, store.GetEntries().Count);
        store.Clear();
        Assert.Equal(hidden.Id, Assert.Single(store.GetEntries()).Id);
        Assert.Contains("key", Store().GetHiddenSeries(_server.User.Id));

        Assert.True(store.Resume(_server.User.Id, "key", DateTime.UtcNow));
        Assert.False(store.Resume(_server.User.Id, "key", DateTime.UtcNow));
        Assert.Empty(store.GetHiddenSeries(_server.User.Id));
    }

    [Fact]
    public void ADamagedFileIsSetAside()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(HistoryFile)!);
        File.WriteAllText(HistoryFile, "{ oops");
        Assert.Empty(Store().GetEntries());
        Assert.True(File.Exists(HistoryFile + ".damaged"));
    }

    [Fact]
    public void BadSettingsAreRefused()
    {
        Assert.Empty(ConfigurationRules.Validate(_configuration));
        _configuration.Rules.FalseStartPercent = 90;
        _configuration.Rules.MovieDays = -1;
        _configuration.ExcludedItems = ["nope"];
        _configuration.HistoryLimit = 1;
        Assert.Equal(4, ConfigurationRules.Validate(_configuration).Count);
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private HistoryEntry Entry(CleanupAction action, string? key) => new()
    {
        Id = Guid.NewGuid(), RunId = Guid.NewGuid(), Date = DateTime.UtcNow,
        Item = new CleanupItem
        {
            UserId = _server.User.Id, UserName = "Sam", ItemId = Guid.NewGuid(), Title = "T", Kind = MediaKind.Movie,
            Action = action, Reason = CleanupReason.Inactive, SeriesKey = key
        }
    };

    private HistoryStore Store()
    {
        var paths = Substitute.For<IApplicationPaths>();
        paths.PluginConfigurationsPath.Returns(_folder);
        return new HistoryStore(paths, NullLogger<HistoryStore>.Instance);
    }

    private DropOffService Service()
        => new(_server, Store(), () => _configuration, _time, NullLogger<DropOffService>.Instance);

    private sealed class FakeServer : IJellyfinGateway
    {
        private readonly List<ResumableItem> _items = [];

        public UserRef User { get; } = new(Guid.NewGuid(), "Sam");

        public Dictionary<Guid, PlayState> States { get; } = [];

        public Guid Broken { get; set; }

        public int Writes { get; private set; }

        public void Add(ResumableItem item)
        {
            _items.Add(item);
            foreach (var state in item.States)
            {
                States[state.ItemId] = state;
            }
        }

        public void Replace(ResumableItem item)
        {
            _items.RemoveAll(other => other.Id == item.Id);
            Add(item);
        }

        public IReadOnlyList<UserRef> GetUsers() => [User];

        public IReadOnlyList<ResumableItem> GetResumable(Guid userId) => _items.Where(item => States[item.Id].PositionTicks > 0).ToList();

        public IReadOnlyList<SeriesProgress> GetNextUp(Guid userId) => [];

        public SeriesProgress? FindSeries(Guid userId, Guid seriesId) => null;

        public PlayState? GetPlayState(Guid userId, Guid itemId) => States.GetValueOrDefault(itemId);

        public void SavePlayState(Guid userId, PlayState state)
        {
            if (state.ItemId == Broken)
            {
                throw new InvalidOperationException();
            }

            Writes++;
            States[state.ItemId] = state;
        }

        public IReadOnlySet<Guid> ExpandCollections(IEnumerable<Guid> itemIds) => itemIds.ToHashSet();

        public ServerLimits GetLimits() => new(5, 90);
    }
}
