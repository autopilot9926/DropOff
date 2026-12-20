using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jellyfin.Plugin.DropOff.Core;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DropOff.Storage;

/// <summary>Keeps what was cleaned, and the last report, in a JSON file of the plugin configuration folder.</summary>
public sealed partial class HistoryStore
{
    private static readonly JsonSerializerOptions _json = new()
    {
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = true
    };

    private static readonly HashSet<string> _nothingHidden = [];

    private readonly string _path;
    private readonly ILogger<HistoryStore> _logger;
    private readonly object _gate = new();

    private Content? _content;

    // Read on every request for Next Up, without waiting for a file to be written.
    private volatile Dictionary<Guid, HashSet<string>>? _hidden;

    /// <summary>Initializes a new instance of the <see cref="HistoryStore"/> class.</summary>
    /// <param name="paths">The server paths.</param>
    /// <param name="logger">The logger.</param>
    public HistoryStore(IApplicationPaths paths, ILogger<HistoryStore> logger)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _path = Path.Combine(paths.PluginConfigurationsPath, "DropOff", "history.json");
        _logger = logger;
    }

    /// <summary>Gets the entries, most recent first.</summary>
    /// <returns>The entries.</returns>
    public IReadOnlyList<HistoryEntry> GetEntries()
    {
        lock (_gate)
        {
            return Load().Entries;
        }
    }

    /// <summary>Gets the last report.</summary>
    /// <returns>The report, or null before the first run.</returns>
    public CleanupReport? GetReport()
    {
        lock (_gate)
        {
            return Load().Report;
        }
    }

    /// <summary>Gets the keys of the series hidden from a user's Next Up.</summary>
    /// <param name="userId">The user.</param>
    /// <returns>The keys.</returns>
    public IReadOnlySet<string> GetHiddenSeries(Guid userId)
    {
        if (_hidden is null)
        {
            lock (_gate)
            {
                Load();
            }
        }

        return _hidden!.TryGetValue(userId, out var keys) ? keys : _nothingHidden;
    }

    /// <summary>Saves the last report.</summary>
    /// <param name="report">The report.</param>
    public void SaveReport(CleanupReport report) => Change(content => content with { Report = report });

    /// <summary>Adds entries, and forgets the oldest of the previous ones beyond the limit.</summary>
    /// <param name="entries">The entries. All are kept, even beyond the limit: they must be restorable.</param>
    /// <param name="limit">How many to keep.</param>
    public void Add(IReadOnlyCollection<HistoryEntry> entries, int limit)
        => Change(content =>
        {
            var room = limit - entries.Count;
            return content with { Entries = [.. entries, .. content.Entries.Where(entry => IsActive(entry) || room-- > 0)] };
        });

    /// <summary>Removes entries.</summary>
    /// <param name="ids">The entries.</param>
    public void Remove(IReadOnlySet<Guid> ids)
        => Change(content => content with { Entries = content.Entries.Where(entry => !ids.Contains(entry.Id)).ToList() });

    /// <summary>Changes the status of entries. A title restored several times only keeps its last entry: one is enough to protect it.</summary>
    /// <param name="ids">The entries.</param>
    /// <param name="status">The new status.</param>
    /// <param name="date">The date of the change, in UTC.</param>
    public void SetStatus(IReadOnlySet<Guid> ids, HistoryStatus status, DateTime date)
        => Change(content =>
        {
            var titles = content.Entries.Where(entry => ids.Contains(entry.Id)).Select(entry => (entry.Item.UserId, entry.Item.ItemId)).ToHashSet();
            return content with
            {
                Entries = content.Entries
                    .Where(entry => ids.Contains(entry.Id) || entry.Status != HistoryStatus.Restored || !titles.Contains((entry.Item.UserId, entry.Item.ItemId)))
                    .Select(entry => ids.Contains(entry.Id) ? entry with { Status = status, StatusDate = date } : entry)
                    .ToList()
            };
        });

    /// <summary>Forgets everything that no longer has an effect: hidden series and restored titles are kept.</summary>
    public void Clear() => Change(content => content with { Entries = content.Entries.Where(IsActive).ToList() });

    /// <summary>Returns a series to Next Up because the user went back to it.</summary>
    /// <param name="userId">The user.</param>
    /// <param name="seriesKey">The key of the series.</param>
    /// <param name="date">The date, in UTC.</param>
    /// <returns>True when the series was hidden.</returns>
    public bool Resume(Guid userId, string seriesKey, DateTime date)
    {
        if (!GetHiddenSeries(userId).Contains(seriesKey))
        {
            return false;
        }

        var ids = GetEntries()
            .Where(entry => IsHidden(entry) && entry.Item.UserId == userId && entry.Item.SeriesKey == seriesKey)
            .Select(entry => entry.Id)
            .ToHashSet();
        SetStatus(ids, HistoryStatus.Resumed, date);
        return true;
    }

    private static bool IsHidden(HistoryEntry entry)
        => entry.Status == HistoryStatus.Cleaned && entry.Item is { Action: CleanupAction.HideFromNextUp, SeriesKey: not null };

    private static bool IsActive(HistoryEntry entry) => IsHidden(entry) || entry.Status == HistoryStatus.Restored;

    private void Change(Func<Content, Content> change)
    {
        lock (_gate)
        {
            var content = change(Load());
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

            // A crash while writing must not damage the only copy of what can be restored.
            var temporary = _path + ".tmp";
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(content, _json));
            File.Move(temporary, _path, overwrite: true);
            Use(content);
        }
    }

    private Content Load()
    {
        if (_content is not null)
        {
            return _content;
        }

        var content = new Content();
        if (File.Exists(_path))
        {
            try
            {
                content = JsonSerializer.Deserialize<Content>(File.ReadAllBytes(_path), _json) ?? content;
            }
            catch (JsonException ex)
            {
                File.Move(_path, _path + ".damaged", overwrite: true);
                LogDamaged(ex);
            }
        }

        Use(content);
        return content;
    }

    private void Use(Content content)
    {
        _content = content;
        _hidden = content.Entries.Where(IsHidden)
            .GroupBy(entry => entry.Item.UserId)
            .ToDictionary(group => group.Key, group => group.Select(entry => entry.Item.SeriesKey!).ToHashSet(StringComparer.Ordinal));
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The history could not be read. It was set aside as history.json.damaged and a new one was started")]
    private partial void LogDamaged(Exception exception);

    private sealed record Content
    {
        public IReadOnlyList<HistoryEntry> Entries { get; init; } = [];

        public CleanupReport? Report { get; init; }
    }
}
