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

    /// <summary>Parses the main VEVENT (the series master if recurring). Returns null if there is none.</summary>
    public static TargetEvent? Parse(Uri href, string? etag, string ics)
    {
        var calendar = Calendar.Load(ics);
        var ev = calendar?.Events.FirstOrDefault(x => x.RecurrenceIdentifier == null) ?? calendar?.Events.FirstOrDefault();
        if (ev?.DtStart is null || ev.Uid is null) return null;

        var start = ToUtc(ev.DtStart);
        var end = ev.DtEnd is not null ? ToUtc(ev.DtEnd) : start + (ev.Duration?.ToTimeSpan(ev.DtStart) ?? TimeSpan.Zero);
        var rule = ev.Properties.Get<string>(RuleProperty);
        var isRecurring = ev.RecurrenceRule is not null || ev.RecurrenceRules.Count > 0;
        return new TargetEvent("", href, etag, ev.Uid, ev.Summary ?? "", start, end, isRecurring, rule, ics);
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
