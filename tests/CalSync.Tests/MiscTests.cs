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
        var parsed = Ics.Parse(new Uri("http://x/u.ics"), null, ics)!;
        Assert.Equal("A, B; C\\D", parsed.Title);
        Assert.Equal("rule;1", parsed.SyncRule);
        Assert.Equal(now.AddHours(1) - now, parsed.End - parsed.Start);
    }

    [Fact]
    public void Ics_parse_detects_recurrence_and_AddAttendees_covers_every_vevent()
    {
        const string ics = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:x\r\n" +
            "BEGIN:VEVENT\r\nUID:s1\r\nDTSTAMP:20261201T000000Z\r\nDTSTART:20261215T100000Z\r\nDTEND:20261215T110000Z\r\nRRULE:FREQ=WEEKLY\r\nSUMMARY:Weekly Piotr\r\nEND:VEVENT\r\n" +
            "BEGIN:VEVENT\r\nUID:s1\r\nRECURRENCE-ID:20261222T100000Z\r\nDTSTAMP:20261201T000000Z\r\nDTSTART:20261222T120000Z\r\nDTEND:20261222T130000Z\r\nSUMMARY:Weekly Piotr\r\nEND:VEVENT\r\n" +
            "END:VCALENDAR\r\n";
        var parsed = Ics.Parse(new Uri("http://x/s1.ics"), null, ics)!;
        Assert.True(parsed.IsRecurring);
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero), parsed.Start);

        var patched = Ics.AddAttendees(ics, "me@icloud.com", ["a@x.com"]);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(patched, "ATTENDEE").Count);
        Assert.Contains("RRULE:FREQ=WEEKLY", patched);
        // Adding again must not duplicate attendees.
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(Ics.AddAttendees(patched, "me@icloud.com", ["a@x.com"]), "ATTENDEE").Count);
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
