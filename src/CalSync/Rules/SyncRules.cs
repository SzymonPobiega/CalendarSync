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
            Name: "particular-to-work",
            Source: new CalendarRef("particular", "szymon.pobiega@particular.net"),
            Target: new CalendarRef("icloud", "Work"),
            TargetTitle: "Spotkanie Szymon",
            Filter: EventFilters.Standard(),
            // While migrating from another sync tool (e.g. OneCal): don't duplicate entries it already created at the same time.
            SkipIfSameTimeExists: true),
    ];

    private static readonly IReadOnlyList<MoveRule> Moves =
    [
        new MoveRule(
            Name: "family-appointments-pawel",
            From: new CalendarRef("icloud", "Home"),
            To: new CalendarRef("icloud", "Family"),
            Match: e => EventFilters.TitleContainsAny(e.Title, ["Pawel", "Paweł"]),
            Invite: ["pawel.pobiega@icloud.com"]),
        new MoveRule(
            Name: "family-appointments-piotr",
            From: new CalendarRef("icloud", "Home"),
            To: new CalendarRef("icloud", "Family"),
            Match: e => EventFilters.TitleContainsAny(e.Title, ["Piotr"]), []),
        new MoveRule(
            Name: "family-appointments-ala",
            From: new CalendarRef("icloud", "Home"),
            To: new CalendarRef("icloud", "Family"),
            Match: e => EventFilters.TitleContainsAny(e.Title, ["Ala", "Alicja"]), [])
    ];
}
