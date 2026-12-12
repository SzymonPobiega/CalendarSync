using CalSync.Domain;

namespace CalSync.Rules;

/// <summary>Copies events from a source calendar to a target calendar as one-off events with a fixed title.</summary>
public sealed record ReplicationRule(
    string Name,
    CalendarRef Source,
    CalendarRef Target,
    string TargetTitle,
    Func<SourceEvent, bool> Filter);

/// <summary>Moves events matching <see cref="Match"/> from one CalDAV calendar to another and optionally invites people.</summary>
public sealed record MoveRule(
    string Name,
    CalendarRef From,
    CalendarRef To,
    Func<TargetEvent, bool> Match,
    IReadOnlyList<string> Invite);

public sealed record RuleSet(IReadOnlyList<ReplicationRule> Replication, IReadOnlyList<MoveRule> Moves);

/// <summary>Building blocks for <see cref="ReplicationRule.Filter"/>.</summary>
public static class EventFilters
{
    /// <summary>Skips cancelled, declined, all-day, out-of-office and non-"normal" events (focus time, working location, ...),
    /// plus anything whose title contains one of <paramref name="excludedTitleFragments"/> (case-insensitive).</summary>
    public static Func<SourceEvent, bool> Standard(params string[] excludedTitleFragments) => e =>
        !e.IsCancelled
        && !e.IsDeclined
        && !e.IsAllDay
        && e.Type == SourceEventType.Default
        && !TitleContainsAny(e.Title, excludedTitleFragments);

    public static bool TitleContainsAny(string title, IEnumerable<string> fragments) =>
        fragments.Any(f => title.Contains(f, StringComparison.OrdinalIgnoreCase));
}
