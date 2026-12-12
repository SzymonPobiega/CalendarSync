using CalSync.Domain;

namespace CalSync.Rules;

/// <summary>
/// Optional: rules that need real code (arbitrary C# predicates). Most rules do not - define those in the config file
/// (<c>CalSync:Replication</c> / <c>CalSync:Moves</c>, see calsync.example.json), which needs no rebuild.
/// Rules from both places are combined; rule names must be unique across them.
/// Account names must match the keys under CalSync:Google / CalSync:CalDav. <c>CalSync calendars</c> lists calendar ids / names.
/// </summary>
public static class SyncRules
{
    public static RuleSet Build() => new(Replication, Moves);

    private static readonly IReadOnlyList<ReplicationRule> Replication =
    [
        // Example (kept as a comment so that the default is "config file only"):
        //
        // new ReplicationRule(
        //     Name: "personal-long-meetings",
        //     Source: new CalendarRef("personal", "primary"),
        //     Target: new CalendarRef("icloud", "Home"),
        //     TargetTitle: "Szymon busy",
        //     Filter: e => EventFilters.Standard()(e) && e.End - e.Start >= TimeSpan.FromMinutes(15)),
    ];

    private static readonly IReadOnlyList<MoveRule> Moves =
    [
        // new MoveRule(
        //     Name: "family-appointments",
        //     From: new CalendarRef("icloud", "Home"),
        //     To: new CalendarRef("icloud", "Family"),
        //     Match: e => EventFilters.TitleContainsAny(e.Title, ["Piotr"]),
        //     Invite: ["partner@example.com"]),
    ];
}
