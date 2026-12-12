using CalSync.Domain;

namespace CalSync.Rules;

/// <summary>Copies events from a source calendar to a target calendar as one-off events with a fixed title.</summary>
/// <param name="SkipIfSameTimeExists">Do not create a copy when the target calendar already holds an event that CalSync did not create
/// (typed by hand, or synced by another tool such as OneCal) with exactly the same start, end <b>and title</b> (case-insensitive) as the copy
/// would have. Different titles on the same time slot (e.g. a second source calendar replicated with another title) do not count.
/// Useful while migrating from another sync tool. Existing events are never modified or deleted either way.
/// Recurring events on the target are expanded, so each occurrence in the window is compared.</param>
public sealed record ReplicationRule(
    string Name,
    CalendarRef Source,
    CalendarRef Target,
    string TargetTitle,
    Func<SourceEvent, bool> Filter,
    bool SkipIfSameTimeExists = false);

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
    /// <summary>Skips cancelled, declined, not-yet-answered invitations, all-day, out-of-office and non-"normal" events (focus time, working location, ...),
    /// plus anything whose title contains one of <paramref name="excludedTitleFragments"/> (case-insensitive).</summary>
    public static Func<SourceEvent, bool> Standard(params string[] excludedTitleFragments) => e =>
        !e.IsCancelled
        && !e.IsDeclined
        && !e.IsUnanswered      // invited, but neither accepted nor declined ("maybe" still counts as answered). To include them: Standard()(e with { IsUnanswered = false })
        && !e.IsAllDay
        && e.Type == SourceEventType.Default
        && !TitleContainsAny(e.Title, excludedTitleFragments);

    /// <summary>
    /// Whole-word match (case-insensitive): a fragment only counts when it is not glued to other letters or digits,
    /// so "ala" matches "Ala", "Ala's recital" and "(ala)" but not "Pala" or "Alana".
    /// </summary>
    public static bool TitleContainsWord(string title, IEnumerable<string> fragments)
    {
        title = title.Normalize(System.Text.NormalizationForm.FormC);   // iCloud may send decomposed characters (e.g. "o" + accent)
        foreach (var raw in fragments)
        {
            var fragment = raw.Normalize(System.Text.NormalizationForm.FormC);
            if (fragment.Length == 0) continue;
            for (var i = title.IndexOf(fragment, StringComparison.OrdinalIgnoreCase); i >= 0;
                 i = title.IndexOf(fragment, i + 1, StringComparison.OrdinalIgnoreCase))
            {
                var end = i + fragment.Length;
                var startsAtWordBoundary = !char.IsLetterOrDigit(fragment[0]) || i == 0 || !char.IsLetterOrDigit(title[i - 1]);
                var endsAtWordBoundary = !char.IsLetterOrDigit(fragment[^1]) || end == title.Length || !char.IsLetterOrDigit(title[end]);
                if (startsAtWordBoundary && endsAtWordBoundary) return true;
            }
        }
        return false;
    }

    /// <summary>Substring match (case-insensitive): "ala" also matches "Pala".</summary>
    public static bool TitleContainsAny(string title, IEnumerable<string> fragments) =>
        fragments.Any(f => title.Contains(f, StringComparison.OrdinalIgnoreCase));
}
