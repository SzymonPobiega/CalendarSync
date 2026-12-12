using CalSync.Domain;
using CalSync.Engine;
using CalSync.Google;
using CalSync.Rules;
using Google.Apis.Calendar.v3.Data;

namespace CalSync.Tests;

public class MiscTests
{
    [Fact]
    public void Uid_is_stable_and_differs_per_rule_and_event()
    {
        var rule = new ReplicationRule("r", new("a", "b"), new("c", "d"), "t", _ => true);
        var other = rule with { Name = "r2" };
        var ev = new SourceEvent("id1", "x", default, default, false, SourceEventType.Default, false, false);
        Assert.Equal(ReplicationPlanner.UidFor(rule, ev), ReplicationPlanner.UidFor(rule, ev with { Title = "changed", Start = DateTimeOffset.Now }));
        Assert.NotEqual(ReplicationPlanner.UidFor(rule, ev), ReplicationPlanner.UidFor(other, ev));
        Assert.NotEqual(ReplicationPlanner.UidFor(rule, ev), ReplicationPlanner.UidFor(rule, ev with { Id = "id2" }));
    }

    [Fact]
    public void Ics_roundtrip_escapes_special_characters()
    {
        var now = DateTimeOffset.UtcNow;
        var ics = Ics.Build(new DesiredEvent("u@x", "A, B; C\\D", now, now.AddHours(1)), "rule;1", now);
        var parsed = Ics.ParseOccurrences(new Uri("http://x/u.ics"), null, ics, now.AddDays(-1), now.AddDays(1)).Single();
        Assert.Equal("A, B; C\\D", parsed.Title);
        Assert.Equal("rule;1", parsed.SyncRule);
        Assert.Equal(now.AddHours(1) - now, parsed.End - parsed.Start);
    }

    private const string WeeklySeries = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:x\r\n" +
        // weekly on Tuesdays 10:00-11:00 UTC, started long before the window; the 22 Dec instance was moved to 12:00; 29 Dec is cancelled
        "BEGIN:VEVENT\r\nUID:s1\r\nDTSTAMP:20261201T000000Z\r\nDTSTART:20260106T100000Z\r\nDTEND:20260106T110000Z\r\nRRULE:FREQ=WEEKLY\r\nEXDATE:20261229T100000Z\r\nSUMMARY:Weekly Piotr\r\nEND:VEVENT\r\n" +
        "BEGIN:VEVENT\r\nUID:s1\r\nRECURRENCE-ID:20261222T100000Z\r\nDTSTAMP:20261201T000000Z\r\nDTSTART:20261222T120000Z\r\nDTEND:20261222T130000Z\r\nSUMMARY:Weekly Piotr (moved)\r\nEND:VEVENT\r\n" +
        "END:VCALENDAR\r\n";

    [Fact]
    public void Recurring_series_is_expanded_into_the_occurrences_inside_the_window()
    {
        var from = new DateTimeOffset(2026, 12, 14, 0, 0, 0, TimeSpan.Zero);
        var to = new DateTimeOffset(2027, 1, 6, 0, 0, 0, TimeSpan.Zero);
        var items = Ics.ParseOccurrences(new Uri("http://x/s1.ics"), null, WeeklySeries, from, to).OrderBy(e => e.Start).ToList();

        // 15 Dec, 22 Dec (moved instance), [29 Dec excluded by EXDATE], 5 Jan
        Assert.Equal(
            [new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 1, 5, 10, 0, 0, TimeSpan.Zero)],
            items.Select(e => e.Start));
        Assert.All(items, e => Assert.True(e.IsRecurring));
        Assert.Equal("Weekly Piotr (moved)", items[1].Title);
        Assert.Equal(TimeSpan.FromHours(1), items[0].End - items[0].Start);
    }

    [Fact]
    public void Events_outside_the_window_yield_nothing_and_AddAttendees_covers_every_vevent()
    {
        Assert.Empty(Ics.ParseOccurrences(new Uri("http://x/s1.ics"), null, WeeklySeries, new DateTimeOffset(2026, 12, 30, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 1, 2, 0, 0, 0, TimeSpan.Zero)));

        var patched = Ics.AddAttendees(WeeklySeries, "me@icloud.com", ["a@x.com"]);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(patched, "ATTENDEE").Count);
        Assert.Contains("RRULE:FREQ=WEEKLY", patched);
        // Adding again must not duplicate attendees.
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(Ics.AddAttendees(patched, "me@icloud.com", ["a@x.com"]), "ATTENDEE").Count);
    }

    [Fact]
    public void PrepareMove_rewrites_the_uid_of_every_vevent_and_keeps_the_recurrence()
    {
        var moved = Ics.PrepareMove(WeeklySeries, "new-uid@x", null, []).Replace("\r\n ", "");
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(moved, "UID:new-uid@x").Count);
        Assert.DoesNotContain("UID:s1", moved);
        Assert.Contains("RRULE:FREQ=WEEKLY", moved);
        Assert.Contains("RECURRENCE-ID", moved);
        Assert.Contains("EXDATE", moved);
        Assert.DoesNotContain("ATTENDEE", moved);
        Assert.Equal(Ics.MovedUid("s1", "a/b"), Ics.MovedUid("s1", "a/b"));
        Assert.NotEqual(Ics.MovedUid("s1", "a/b"), Ics.MovedUid("s1", "a/c"));
    }

    [Fact]
    public void Google_mapping_handles_timed_allday_and_ooo_events()
    {
        var timed = GoogleCalendars.Map(new Event
        {
            Id = "1", Summary = "Sync", EventType = "default",
            Start = new EventDateTime { DateTimeDateTimeOffset = new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.FromHours(1)) },
            End = new EventDateTime { DateTimeDateTimeOffset = new DateTimeOffset(2026, 12, 14, 11, 0, 0, TimeSpan.FromHours(1)) },
            Attendees = [new EventAttendee { Self = true, ResponseStatus = "declined" }],
        })!;
        Assert.False(timed.IsAllDay);
        Assert.True(timed.IsDeclined);
        Assert.False(timed.IsUnanswered);

        var pending = GoogleCalendars.Map(new Event
        {
            Id = "9", Summary = "Invite", Start = new EventDateTime { DateTimeDateTimeOffset = DateTimeOffset.UtcNow }, End = new EventDateTime { DateTimeDateTimeOffset = DateTimeOffset.UtcNow.AddHours(1) },
            Attendees = [new EventAttendee { Self = true, ResponseStatus = "needsAction" }, new EventAttendee { Email = "other@x.com", ResponseStatus = "accepted" }],
        })!;
        Assert.True(pending.IsUnanswered);

        var tentative = GoogleCalendars.Map(new Event
        {
            Id = "10", Start = new EventDateTime { DateTimeDateTimeOffset = DateTimeOffset.UtcNow }, End = new EventDateTime { DateTimeDateTimeOffset = DateTimeOffset.UtcNow.AddHours(1) },
            Attendees = [new EventAttendee { Self = true, ResponseStatus = "tentative" }],
        })!;
        Assert.False(tentative.IsUnanswered);
        Assert.Equal(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero), timed.Start);

        var allDay = GoogleCalendars.Map(new Event { Id = "2", Start = new EventDateTime { Date = "2026-12-24" }, End = new EventDateTime { Date = "2026-12-25" } })!;
        Assert.True(allDay.IsAllDay);

        var ooo = GoogleCalendars.Map(new Event
        {
            Id = "3", EventType = "outOfOffice",
            Start = new EventDateTime { DateTimeDateTimeOffset = DateTimeOffset.UtcNow }, End = new EventDateTime { DateTimeDateTimeOffset = DateTimeOffset.UtcNow.AddHours(1) },
        })!;
        Assert.Equal(SourceEventType.OutOfOffice, ooo.Type);
    }
}
