using System.Globalization;
using Calendar = Ical.Net.Calendar;
using System.Text;
using CalSync.Domain;
using Ical.Net;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;

#pragma warning disable CS0618 // RecurrenceRules: still the only way to detect legacy multi-RRULE data
namespace CalSync.Engine;

/// <summary>Reading, writing and patching iCalendar text.</summary>
public static class Ics
{
    public const string RuleProperty = "X-CALSYNC-RULE";

    /// <summary>Builds the iCalendar text of a replicated (one-off, UTC) event.</summary>
    public static string Build(DesiredEvent e, string ruleName, DateTimeOffset now)
    {
        var sb = new StringBuilder();
        void Line(string s) => sb.Append(s).Append("\r\n");
        Line("BEGIN:VCALENDAR");
        Line("VERSION:2.0");
        Line("PRODID:-//CalSync//EN");
        Line("BEGIN:VEVENT");
        Line($"UID:{e.Uid}");
        Line($"DTSTAMP:{Utc(now)}");
        Line($"DTSTART:{Utc(e.Start)}");
        Line($"DTEND:{Utc(e.End)}");
        Line($"SUMMARY:{Escape(e.Title)}");
        Line($"{RuleProperty}:{Escape(ruleName)}");
        Line("END:VEVENT");
        Line("END:VCALENDAR");
        return sb.ToString();
    }

    /// <summary>
    /// Parses a CalDAV resource into the event instances that overlap [from, to). Recurring events are expanded (honouring EXDATE and
    /// modified instances), so a weekly meeting that started a year ago is seen at this week's date, not at its original start.
    /// A one-off event yields one item (if it overlaps the window), a recurring series yields one item per occurrence.
    /// </summary>
    public static IReadOnlyList<TargetEvent> ParseOccurrences(Uri href, string? etag, string ics, DateTimeOffset from, DateTimeOffset to)
    {
        var calendar = Calendar.Load(ics);
        if (calendar is null) return [];

        var result = new List<TargetEvent>();
        foreach (var occurrence in calendar.GetOccurrences(new CalDateTime(from.UtcDateTime, "UTC")).TakeWhileBefore(new CalDateTime(to.UtcDateTime, "UTC")))
        {
            if (occurrence.Source is not CalendarEvent ev || ev.Uid is null) continue;
            var start = ToUtc(occurrence.Period.StartTime);
            // Every occurrence keeps the duration of its source VEVENT (Period.EndTime is not reliably filled in for expanded instances).
            var length = ev.DtEnd is not null ? ToUtc(ev.DtEnd) - ToUtc(ev.DtStart) : ev.Duration?.ToTimeSpan(ev.DtStart) ?? TimeSpan.Zero;
            var end = start + length;
            var isRecurring = ev.RecurrenceRule is not null || ev.RecurrenceRules.Count > 0 || ev.RecurrenceIdentifier is not null;
            result.Add(new TargetEvent("", href, etag, ev.Uid, ev.Summary ?? "", start, end, isRecurring,
                ev.Properties.Get<string>(RuleProperty), ics));
        }
        return result;
    }

    /// <summary>Adds ORGANIZER (if missing) and the given attendees to every VEVENT of the resource.</summary>
    public static string AddAttendees(string ics, string organizerEmail, IEnumerable<string> invitees)
    {
        var calendar = Calendar.Load(ics) ?? throw new InvalidOperationException("Cannot parse iCalendar data.");
        foreach (var ev in calendar.Events)
        {
            ev.Organizer ??= new Organizer($"mailto:{organizerEmail}");
            foreach (var email in invitees)
            {
                if (ev.Attendees.Any(a => string.Equals(a.Value?.ToString()?.Replace("mailto:", "", StringComparison.OrdinalIgnoreCase), email, StringComparison.OrdinalIgnoreCase)))
                    continue;
                ev.Attendees.Add(new Attendee($"mailto:{email}")
                {
                    ParticipationStatus = "NEEDS-ACTION",
                    Role = "REQ-PARTICIPANT",
                    Rsvp = true,
                });
            }
        }
        return new Ical.Net.Serialization.CalendarSerializer().SerializeToString(calendar)!;
    }

    private static DateTimeOffset ToUtc(CalDateTime dt) =>
        new(DateTime.SpecifyKind(dt.AsUtc, DateTimeKind.Utc));

    private static string Utc(DateTimeOffset t) => t.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    private static string Escape(string s) =>
        s.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\r\n", "\\n").Replace("\n", "\\n");
}
