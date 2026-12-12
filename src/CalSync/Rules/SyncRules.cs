using CalSync.Domain;

namespace CalSync.Rules;

/// <summary>
/// *** Edit this file to define your own rules. ***
/// Account names ("personal", "work", "icloud") must match the keys under CalSync:Google / CalSync:CalDav in the configuration.
/// Run <c>CalSync calendars</c> to list the calendar ids / names available in each account.
/// </summary>
public static class SyncRules
{
    public static RuleSet Build() => new(Replication, Moves);

    private static readonly IReadOnlyList<ReplicationRule> Replication =
    [
        // Company calendar -> iCloud "Home": show up as "Spotkanie Szymon", hide anything private.
        new ReplicationRule(
            Name: "work-to-home",
            Source: new CalendarRef("work", "primary"),
            Target: new CalendarRef("icloud", "Home"),
            TargetTitle: "Spotkanie Szymon",
            Filter: EventFilters.Standard("private", "lunch"),
            // While migrating from another sync tool (e.g. OneCal): don't duplicate entries it already created at the same time.
            SkipIfSameTimeExists: true),

        // Personal Google calendar -> iCloud "Home".
        new ReplicationRule(
            Name: "personal-to-home",
            Source: new CalendarRef("personal", "primary"),
            Target: new CalendarRef("icloud", "Home"),
            TargetTitle: "Szymon busy",
            // Any lambda works, so you can express arbitrary logic:
            Filter: e => EventFilters.Standard()(e) && e.End - e.Start >= TimeSpan.FromMinutes(15)),
    ];

    private static readonly IReadOnlyList<MoveRule> Moves =
    [
        new MoveRule(
            Name: "family-appointments",
            From: new CalendarRef("icloud", "Home"),
            To: new CalendarRef("icloud", "Family"),
            Match: e => EventFilters.TitleContainsAny(e.Title, ["Piotr", "Pawel", "Ala"]),
            Invite: ["partner@example.com"]),
    ];
}
