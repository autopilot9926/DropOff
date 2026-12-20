using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.DropOff.Core;
using Jellyfin.Plugin.DropOff.NextUp;
using Jellyfin.Plugin.DropOff.Storage;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.TV;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Jellyfin.Plugin.DropOff.Tests;

public sealed class NextUpTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("dropoff").FullName;
    private readonly User _user = new("Sam", "Default", "Default");
    private readonly HistoryStore _history;
    private readonly ITVSeriesManager _inner = Substitute.For<ITVSeriesManager>();

    public NextUpTests()
    {
        var paths = Substitute.For<IApplicationPaths>();
        paths.PluginConfigurationsPath.Returns(_folder);
        _history = new HistoryStore(paths, NullLogger<HistoryStore>.Instance);

        // Like Jellyfin: every series, then the requested page.
        _inner.GetNextUp(Arg.Any<NextUpQuery>(), Arg.Any<DtoOptions>()).Returns(call =>
        {
            var query = call.Arg<NextUpQuery>();
            var all = "abcde".Select(key => (BaseItem)new Episode { Name = key.ToString(), SeriesPresentationUniqueKey = key.ToString() }).ToArray();
            return new QueryResult<BaseItem>(
                query.StartIndex,
                query.EnableTotalRecordCount ? all.Length : 0,
                all.Skip(query.StartIndex ?? 0).Take(query.Limit ?? int.MaxValue).ToArray());
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HiddenSeriesLeaveNoGapInThePages(bool count)
    {
        Hide("b");
        var query = new NextUpQuery { User = _user, StartIndex = 1, Limit = 2, EnableTotalRecordCount = count };
        var result = Filtered().GetNextUp(query, new DtoOptions());

        Assert.Equal(["c", "d"], result.Items.Select(item => item.Name));
        Assert.Equal(count ? 4 : 0, result.TotalRecordCount);
        Assert.Equal((1, 2), (query.StartIndex, query.Limit));
    }

    [Fact]
    public void ThePageOfASeriesAndOtherUsersAreNotFiltered()
    {
        Hide("b");
        Assert.Equal(5, Filtered().GetNextUp(new NextUpQuery { User = _user, SeriesId = Guid.NewGuid() }, new DtoOptions()).Items.Count);
        Assert.Equal(5, Filtered().GetNextUp(new NextUpQuery { User = new User("Alex", "Default", "Default") }, new DtoOptions()).Items.Count);
    }

    [Fact]
    public void AnEpisodeLoadedWithoutItsSeriesKeyIsStillFiltered()
    {
        // As Jellyfin 10.10 does when the client did not ask for this field.
        var partial = new Episode { Id = Guid.NewGuid() };
        BaseItem.LibraryManager = Substitute.For<ILibraryManager>();
        BaseItem.LibraryManager.GetItemById(partial.Id).Returns(new Episode { Id = partial.Id, SeriesPresentationUniqueKey = "b" });
        _inner.GetNextUp(Arg.Any<NextUpQuery>(), Arg.Any<DtoOptions>()).Returns(new QueryResult<BaseItem>([partial]));
        Hide("b");
        Assert.Empty(Filtered().GetNextUp(new NextUpQuery { User = _user }, new DtoOptions()).Items);
    }

    [Fact]
    public void ErrorsOfJellyfinKeepTheirType()
    {
        _inner.GetNextUp(Arg.Any<NextUpQuery>(), Arg.Any<DtoOptions>()).Returns(_ => throw new FormatException());
        Assert.Throws<FormatException>(() => Filtered().GetNextUp(new NextUpQuery { User = _user }, new DtoOptions()));
    }

    [Fact]
    public async Task PlayingAnEpisodeReturnsItsSeries()
    {
        Hide("b");
        var userData = Substitute.For<IUserDataManager>();
        var watcher = new SeriesResumedWatcher(userData, _history, TimeProvider.System, NullLogger<SeriesResumedWatcher>.Instance);
        await watcher.StartAsync(default);

        void Save(UserDataSaveReason reason) => userData.UserDataSaved += Raise.EventWith(new UserDataSaveEventArgs
        {
            UserId = _user.Id, Item = new Episode { SeriesPresentationUniqueKey = "b" }, SaveReason = reason, UserData = new UserItemData { Key = "k" }
        });

        Save(UserDataSaveReason.UpdateUserRating);
        Assert.Contains("b", _history.GetHiddenSeries(_user.Id));
        Save(UserDataSaveReason.PlaybackStart);
        Assert.Empty(_history.GetHiddenSeries(_user.Id));
        Assert.Equal(HistoryStatus.Resumed, Assert.Single(_history.GetEntries()).Status);
    }

    [Fact]
    public void TheRegisteredServiceIsWrapped()
    {
        var services = new ServiceCollection().AddSingleton(_history).AddSingleton(_inner);
        NextUpFilter.Register(services);
        Hide("a");
        var resolved = services.BuildServiceProvider().GetRequiredService<ITVSeriesManager>();
        Assert.Equal(4, resolved.GetNextUp(new NextUpQuery { User = _user }, new DtoOptions()).Items.Count);
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private ITVSeriesManager Filtered() => NextUpFilter.Wrap(_inner, _history);

    private void Hide(string key) => _history.Add(
        [
            new HistoryEntry
            {
                Id = Guid.NewGuid(), RunId = Guid.NewGuid(), Date = DateTime.UtcNow,
                Item = new CleanupItem
                {
                    UserId = _user.Id, UserName = "Sam", ItemId = Guid.NewGuid(), Title = key, Kind = MediaKind.Series,
                    Action = CleanupAction.HideFromNextUp, Reason = CleanupReason.AbandonedSeries, SeriesKey = key
                }
            }
        ],
        500);
}
