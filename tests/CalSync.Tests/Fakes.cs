using CalSync.Domain;
using CalSync.Engine;

namespace CalSync.Tests;

public sealed class FakeSource : ISourceCalendars
{
    public List<SourceEvent> Events { get; } = [];
    public bool Fail { get; set; }
    public Task<IReadOnlyList<SourceEvent>> GetEventsAsync(CalendarRef calendar, DateTimeOffset from, DateTimeOffset to, CancellationToken ct) =>
        Fail ? throw new HttpRequestException("google down")
             : Task.FromResult<IReadOnlyList<SourceEvent>>(Events.Where(e => e.Start >= from && e.Start < to).ToList());
}

/// <summary>In-memory CalDAV stand-in that stores raw ICS per calendar and re-parses it, like a real server round trip.</summary>
public sealed class FakeTarget : ITargetCalendars
{
    public Dictionary<string, Dictionary<string, string>> Calendars { get; } = new();   // "account/calendar" -> uid -> ics
    public string? Organizer { get; set; } = "me@icloud.com";

    private Dictionary<string, string> Cal(CalendarRef c) => Calendars.TryGetValue(c.ToString(), out var d) ? d : Calendars[c.ToString()] = new();

    public void Seed(CalendarRef c, string uid, string ics) => Cal(c)[uid] = ics;

    public Task<IReadOnlyList<TargetEvent>> GetEventsAsync(CalendarRef calendar, DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        IReadOnlyList<TargetEvent> result = Cal(calendar)
            .SelectMany(kv => Ics.ParseOccurrences(new Uri($"http://fake/{calendar.Account}/{calendar.Calendar}/{kv.Key}.ics"), null, kv.Value, from, to))
            .Select(e => e with { Account = calendar.Account })
            .ToList();
        return Task.FromResult(result);
    }

    public Task CreateAsync(CalendarRef calendar, string uid, string ics, CancellationToken ct)
    {
        // iCloud answers 412 when the UID already exists in another calendar of the same account.
        foreach (var (name, events) in Calendars)
            if (name != calendar.ToString() && name.StartsWith(calendar.Account + "/") && events.ContainsKey(uid))
                throw new InvalidOperationException($"412 Precondition Failed: UID {uid} exists in {name}");
        Cal(calendar)[uid] = ics;
        return Task.CompletedTask;
    }

    public Task ReplaceAsync(TargetEvent existing, string ics, CancellationToken ct) { Cal(CalendarOf(existing))[existing.Uid] = ics; return Task.CompletedTask; }

    public Task DeleteAsync(TargetEvent existing, CancellationToken ct) { Cal(CalendarOf(existing)).Remove(existing.Uid); return Task.CompletedTask; }

    public string? GetOrganizerEmail(string account) => Organizer;

    private static CalendarRef CalendarOf(TargetEvent e) => new(e.Account, e.Href.Segments[^2].TrimEnd('/'));
}

public sealed class FakeClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
}
