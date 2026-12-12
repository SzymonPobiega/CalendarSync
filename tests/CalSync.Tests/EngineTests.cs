using CalSync.Domain;
using CalSync.Engine;
using CalSync.Rules;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CalSync.Tests;

public class EngineTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);
    private static readonly CalendarRef Work = new("work", "primary");
    private static readonly CalendarRef Home = new("icloud", "Home");
    private static readonly CalendarRef Family = new("icloud", "Family");

    private readonly FakeSource _source = new();
    private readonly FakeTarget _target = new();
    private readonly FakeClock _clock = new(Now);

    private static ReplicationRule WorkToHome(Func<SourceEvent, bool>? filter = null) =>
        new("work-to-home", Work, Home, "Szymon's meeting", filter ?? EventFilters.Standard("private"));

    private SyncEngine Engine(RuleSet rules, bool dryRun = false) =>
        new(rules, _source, _target, Options.Create(new CalSyncOptions { DryRun = dryRun }), _clock, NullLogger<SyncEngine>.Instance);

    private static SourceEvent Ev(string id, string title, double startHours, double lengthHours = 1, bool allDay = false,
        SourceEventType type = SourceEventType.Default, bool declined = false, bool cancelled = false, bool unanswered = false) =>
        new(id, title, Now.AddHours(startHours), Now.AddHours(startHours + lengthHours), allDay, type, cancelled, declined, unanswered);

    private static RuleSet Replicate(ReplicationRule r) => new([r], []);

    private IReadOnlyList<TargetEvent> HomeEvents() =>
        _target.GetEventsAsync(Home, Now.AddYears(-1), Now.AddYears(1), default).Result;

    [Fact]
    public async Task Creates_one_off_copies_with_hardcoded_title_and_no_source_details()
    {
        _source.Events.Add(Ev("a", "Budget review with Bob", 2));
        await Engine(Replicate(WorkToHome())).RunOnceAsync(default);

        var copy = Assert.Single(HomeEvents());
        Assert.Equal("Szymon's meeting", copy.Title);
        Assert.Equal(Now.AddHours(2), copy.Start);
        Assert.Equal(Now.AddHours(3), copy.End);
        Assert.False(copy.IsRecurring);
        Assert.Equal("work-to-home", copy.SyncRule);
        Assert.DoesNotContain("Budget", copy.RawIcs);
    }

    [Fact]
    public async Task Filters_allday_ooo_declined_cancelled_and_title_matches()
    {
        _source.Events.AddRange([
            Ev("keep", "Standup", 1),
            Ev("allday", "Holiday", 1, allDay: true),
            Ev("ooo", "Away", 1, type: SourceEventType.OutOfOffice),
            Ev("focus", "Focus", 1, type: SourceEventType.FocusTime),
            Ev("declined", "Meh", 1, declined: true),
            Ev("cancelled", "Gone", 1, cancelled: true),
            Ev("private", "Dentist (PRIVATE)", 1),
            Ev("unanswered", "Not yet answered", 1, unanswered: true),
        ]);
        await Engine(Replicate(WorkToHome())).RunOnceAsync(default);
        Assert.Single(HomeEvents());
    }

    [Fact]
    public async Task Accepting_an_invitation_creates_the_copy_and_unanswering_removes_it()
    {
        _source.Events.Add(Ev("a", "Invite", 2, unanswered: true));
        var engine = Engine(Replicate(WorkToHome()));
        await engine.RunOnceAsync(default);
        Assert.Empty(HomeEvents());

        _source.Events[0] = Ev("a", "Invite", 2);          // accepted
        await engine.RunOnceAsync(default);
        Assert.Single(HomeEvents());

        _source.Events[0] = Ev("a", "Invite", 2, declined: true);
        await engine.RunOnceAsync(default);
        Assert.Empty(HomeEvents());
    }

    [Fact]
    public async Task Does_not_replicate_beyond_the_window()
    {
        _source.Events.AddRange([Ev("in", "In", 24 * 6), Ev("out", "Out", 24 * 8)]);
        await Engine(Replicate(WorkToHome())).RunOnceAsync(default);
        Assert.Single(HomeEvents());
    }

    [Fact]
    public async Task Is_idempotent()
    {
        _source.Events.Add(Ev("a", "Standup", 2));
        var engine = Engine(Replicate(WorkToHome()));
        await engine.RunOnceAsync(default);
        var before = _target.Calendars["icloud/Home"].ToDictionary(kv => kv.Key, kv => kv.Value);
        await engine.RunOnceAsync(default);
        Assert.Equal(before, _target.Calendars["icloud/Home"]);
    }

    [Fact]
    public async Task Reschedule_updates_and_cancel_deletes_the_copy()
    {
        _source.Events.Add(Ev("a", "Standup", 2));
        var engine = Engine(Replicate(WorkToHome()));
        await engine.RunOnceAsync(default);

        _source.Events[0] = Ev("a", "Standup", 5);
        await engine.RunOnceAsync(default);
        Assert.Equal(Now.AddHours(5), Assert.Single(HomeEvents()).Start);

        _source.Events.Clear();
        await engine.RunOnceAsync(default);
        Assert.Empty(HomeEvents());
    }

    [Fact]
    public async Task Never_touches_events_it_did_not_create()
    {
        var mine = Ics.Build(new DesiredEvent("manual@x", "Dentist", Now.AddHours(1), Now.AddHours(2)), "someone-else", Now).Replace("X-CALSYNC-RULE:someone-else\r\n", "");
        _target.Seed(Home, "manual@x", mine);
        var otherRule = Ics.Build(new DesiredEvent("other@x", "Other rule", Now.AddHours(1), Now.AddHours(2)), "other-rule", Now);
        _target.Seed(Home, "other@x", otherRule);

        await Engine(Replicate(WorkToHome())).RunOnceAsync(default);
        Assert.Equal(2, HomeEvents().Count);
    }

    [Fact]
    public async Task Source_outage_deletes_nothing()
    {
        _source.Events.Add(Ev("a", "Standup", 2));
        var engine = Engine(Replicate(WorkToHome()));
        await engine.RunOnceAsync(default);

        _source.Fail = true;
        var failures = await engine.RunOnceAsync(default);
        Assert.Equal(1, failures);
        Assert.Single(HomeEvents());
    }

    [Fact]
    public async Task Dry_run_writes_nothing()
    {
        _source.Events.Add(Ev("a", "Standup", 2));
        await Engine(Replicate(WorkToHome()), dryRun: true).RunOnceAsync(default);
        Assert.Empty(HomeEvents());
    }

    [Fact]
    public async Task SkipIfSameTimeExists_ignores_foreign_events_with_identical_time_but_still_copies_others()
    {
        // an entry created by another tool (no CalSync marker), exactly matching the first source event
        _target.Seed(Home, "onecal-1", Plain("onecal-1", "szymon's MEETING ", Now.AddHours(2)));
        _target.Seed(Home, "onecal-2", Plain("onecal-2", "Szymon's meeting", Now.AddHours(30)));   // different time than any source event
        _target.Seed(Home, "partner", Plain("partner", "Monika's meeting", Now.AddHours(5)));     // same time as "b", but another title
        _source.Events.AddRange([Ev("a", "Standup", 2), Ev("b", "Review", 5)]);

        var rule = WorkToHome() with { SkipIfSameTimeExists = true };
        var engine = Engine(Replicate(rule));
        await engine.RunOnceAsync(default);
        await engine.RunOnceAsync(default);

        var events = HomeEvents();
        Assert.Equal(4, events.Count);                                     // 3 foreign + 1 copy ("b"): the partner's same-time event has another title
        Assert.Single(events, e => e.SyncRule == "work-to-home" && e.Start == Now.AddHours(5));
        Assert.Contains("onecal-1", _target.Calendars["icloud/Home"].Keys);   // foreign events untouched

        // OneCal entry disappears -> CalSync fills the gap on the next run
        _target.Calendars["icloud/Home"].Remove("onecal-1");
        await engine.RunOnceAsync(default);
        Assert.Contains(HomeEvents(), e => e.SyncRule == "work-to-home" && e.Start == Now.AddHours(2));
    }

    [Fact]
    public async Task Without_the_option_foreign_events_do_not_prevent_copies()
    {
        _target.Seed(Home, "onecal-1", Plain("onecal-1", "Szymon's meeting", Now.AddHours(2)));
        _source.Events.Add(Ev("a", "Standup", 2));
        await Engine(Replicate(WorkToHome())).RunOnceAsync(default);
        Assert.Equal(2, HomeEvents().Count);
    }

    [Fact]
    public async Task Purge_deletes_only_events_created_by_that_rule()
    {
        _target.Seed(Home, "foreign", Plain("foreign", "Spotkanie", Now.AddHours(2)));
        _source.Events.AddRange([Ev("a", "Standup", 2), Ev("b", "Review", 5)]);
        var engine = Engine(Replicate(WorkToHome()));
        await engine.RunOnceAsync(default);
        Assert.Equal(3, HomeEvents().Count);

        Assert.Equal(2, await engine.PurgeAsync("work-to-home", default));
        Assert.Equal(["foreign"], _target.Calendars["icloud/Home"].Keys);
    }

    [Fact]
    public async Task SkipIfSameTimeExists_recognises_occurrences_of_a_recurring_foreign_event()
    {
        // OneCal-style recurring copy: daily at 09:00-09:45 UTC since long ago. Its DTSTART is far in the past.
        const string series = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:x\r\nBEGIN:VEVENT\r\nUID:series\r\nDTSTAMP:20260101T000000Z\r\n" +
            "DTSTART:20260105T090000Z\r\nDTEND:20260105T094500Z\r\nRRULE:FREQ=DAILY\r\nSUMMARY:Szymon's meeting\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        _target.Seed(Home, "series", series);
        _source.Events.AddRange([
            new SourceEvent("a", "Standup", Now.AddDays(1), Now.AddDays(1).AddMinutes(45), false, SourceEventType.Default, false, false),   // 15 Dec 09:00 matches an occurrence
            new SourceEvent("b", "Other", Now.AddDays(1).AddHours(2), Now.AddDays(1).AddHours(3), false, SourceEventType.Default, false, false),
        ]);

        await Engine(Replicate(WorkToHome() with { SkipIfSameTimeExists = true })).RunOnceAsync(default);

        var copies = HomeEvents().Where(e => e.SyncRule == "work-to-home").ToList();
        Assert.Equal(Now.AddDays(1).AddHours(2), Assert.Single(copies).Start);
    }

    [Fact]
    public async Task Recurring_event_matching_a_move_rule_is_moved_once_as_a_whole()
    {
        const string series = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:x\r\nBEGIN:VEVENT\r\nUID:series\r\nDTSTAMP:20260101T000000Z\r\n" +
            "DTSTART:20260105T180000Z\r\nDTEND:20260105T190000Z\r\nRRULE:FREQ=DAILY\r\nSUMMARY:Piotr training\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        _target.Seed(Home, "series", series);

        await Engine(new([], [Move()])).RunOnceAsync(default);

        Assert.Empty(_target.Calendars["icloud/Home"]);
        var moved = Assert.Single(_target.Calendars["icloud/Family"]).Value;
        Assert.Contains("RRULE:FREQ=DAILY", moved);
        Assert.Contains("ATTENDEE", moved);
        Assert.DoesNotContain("UID:series", moved);
    }

    // ---- move rules --------------------------------------------------------------------------------------------

    private static MoveRule Move() => new("family", Home, Family, e => EventFilters.TitleContainsAny(e.Title, ["Piotr", "Pawel", "Ala"]), ["partner@example.com"]);

    private static string Plain(string uid, string title, DateTimeOffset start) =>
        Ics.Build(new DesiredEvent(uid, title, start, start.AddHours(1)), "x", Now).Replace("X-CALSYNC-RULE:x\r\n", "");

    [Fact]
    public async Task Move_rule_moves_matching_events_and_invites()
    {
        _target.Seed(Home, "1", Plain("1", "Dentist for Piotr", Now.AddDays(3)));
        _target.Seed(Home, "2", Plain("2", "Groceries", Now.AddDays(3)));

        await Engine(new([], [Move()])).RunOnceAsync(default);

        Assert.Equal(["2"], _target.Calendars["icloud/Home"].Keys);
        var moved = Assert.Single(_target.Calendars["icloud/Family"]).Value;
        Assert.Contains("mailto:partner@example.com", moved.Replace("\r\n ", ""));
        Assert.Contains("ORGANIZER", moved);
        Assert.Contains("Dentist for Piotr", moved);
        Assert.Equal(Ics.MovedUid("1", "icloud/Family"), Assert.Single(_target.Calendars["icloud/Family"]).Key);   // new UID, original deleted
    }

    [Fact]
    public async Task Move_rule_skips_replicated_copies_and_is_idempotent()
    {
        var copy = Ics.Build(new DesiredEvent("c", "Piotr", Now.AddDays(1), Now.AddDays(1).AddHours(1)), "work-to-home", Now);
        _target.Seed(Home, "c", copy);
        _target.Seed(Home, "1", Plain("1", "Ala's recital", Now.AddDays(2)));

        var engine = Engine(new([], [Move()]));
        await engine.RunOnceAsync(default);
        await engine.RunOnceAsync(default);

        Assert.Equal(["c"], _target.Calendars["icloud/Home"].Keys);
        Assert.Single(_target.Calendars["icloud/Family"]);
    }

    [Fact]
    public async Task Move_without_organizer_email_still_moves_but_does_not_invite()
    {
        _target.Organizer = null;
        _target.Seed(Home, "1", Plain("1", "Piotr", Now.AddDays(2)));
        await Engine(new([], [Move()])).RunOnceAsync(default);
        Assert.DoesNotContain("ATTENDEE", Assert.Single(_target.Calendars["icloud/Family"]).Value);
    }
}
