using System;
using System.Collections.Generic;
using System.Linq;

namespace Jellyfin.Plugin.DropOff.Configuration;

/// <summary>Checks the settings, and picks the rules of a user.</summary>
public static class ConfigurationRules
{
    /// <summary>The longest delay, in days.</summary>
    public const int MaxDays = 3650;

    /// <summary>Gets the rules of a user.</summary>
    /// <param name="configuration">The settings.</param>
    /// <param name="userId">The user.</param>
    /// <returns>The rules, or null when nothing must be cleaned for this user.</returns>
    public static CleanupRules? For(PluginConfiguration configuration, Guid userId)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var own = configuration.Users.FirstOrDefault(user => user.UserId == userId);
        return own is null ? configuration.Rules : own.Mode == UserMode.Custom ? own.Rules : null;
    }

    /// <summary>Validates the settings.</summary>
    /// <param name="configuration">The settings.</param>
    /// <returns>The errors; empty when the settings are valid.</returns>
    public static IReadOnlyList<string> Validate(PluginConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (configuration.Rules is null || configuration.Users is null
            || configuration.ExcludedItems is null || configuration.ExcludedTags is null)
        {
            return ["A section of the settings is missing."];
        }

        var errors = new List<string>();
        Check(configuration.Rules, "Global rules", errors);
        foreach (var user in configuration.Users)
        {
            if (user?.Rules is null || user.UserId == Guid.Empty || !Enum.IsDefined(user.Mode))
            {
                errors.Add("The rules of a user are incomplete.");
                continue;
            }

            Check(user.Rules, $"User {user.UserId}", errors);
        }

        if (errors.Count == 0 && configuration.Users.DistinctBy(user => user.UserId).Count() != configuration.Users.Length)
        {
            errors.Add("A user appears twice.");
        }

        if (configuration.HistoryLimit is < 50 or > 5000)
        {
            errors.Add("The history must keep between 50 and 5000 titles.");
        }

        if (!configuration.ExcludedItems.All(id => Guid.TryParse(id, out _)))
        {
            errors.Add("An excluded title has an invalid identifier.");
        }

        if (configuration.ExcludedTags.Any(tag => string.IsNullOrWhiteSpace(tag) || tag.Length > 100))
        {
            errors.Add("A tag must have between 1 and 100 characters.");
        }

        return errors;
    }

    private static void Check(CleanupRules rules, string owner, List<string> errors)
    {
        int[] optional = [rules.MovieDays, rules.EpisodeDays, rules.OtherDays, rules.NextUpDays];
        int[] required = [rules.FalseStartDays, rules.AlmostFinishedDays];
        if (optional.Any(days => days is < 0 or > MaxDays) || required.Any(days => days is < 1 or > MaxDays))
        {
            errors.Add($"{owner}: a delay is out of range.");
        }

        if (rules.FalseStartPercent is < 0 or > 100 || rules.AlmostFinishedPercent is < 0 or > 100)
        {
            errors.Add($"{owner}: a percentage must be between 0 and 100.");
        }
        else if (rules.AlmostFinishedPercent > 0 && rules.FalseStartPercent >= rules.AlmostFinishedPercent)
        {
            errors.Add($"{owner}: the false start percentage must be lower than the almost finished one.");
        }

        if (!Enum.IsDefined(rules.AlmostFinishedAction))
        {
            errors.Add($"{owner}: unknown action.");
        }
    }
}
