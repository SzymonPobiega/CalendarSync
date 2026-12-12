using CalSync.Domain;

namespace CalSync.Engine;

public interface ISourceCalendars
{
    /// <summary>Events starting in [from, to), recurring events expanded.</summary>
    Task<IReadOnlyList<SourceEvent>> GetEventsAsync(CalendarRef calendar, DateTimeOffset from, DateTimeOffset to, CancellationToken ct);
}

public interface ITargetCalendars
{
    /// <summary>Events overlapping [from, to).</summary>
    Task<IReadOnlyList<TargetEvent>> GetEventsAsync(CalendarRef calendar, DateTimeOffset from, DateTimeOffset to, CancellationToken ct);

    /// <summary>Creates (or overwrites) the resource for <paramref name="uid"/> in the calendar.</summary>
    Task CreateAsync(CalendarRef calendar, string uid, string ics, CancellationToken ct);

    Task ReplaceAsync(TargetEvent existing, string ics, CancellationToken ct);
    Task DeleteAsync(TargetEvent existing, CancellationToken ct);

    /// <summary>E-mail address of the account owner (ORGANIZER for invitations), if configured.</summary>
    string? GetOrganizerEmail(string account);
}
