namespace CalSync.Domain;

/// <summary>Points at one calendar: the configured account name plus the calendar within it
/// (Google calendar id such as "primary" or an e-mail address; CalDAV display name such as "Home").</summary>
public sealed record CalendarRef(string Account, string Calendar)
{
    public override string ToString() => $"{Account}/{Calendar}";
}

public enum SourceEventType { Default, OutOfOffice, FocusTime, WorkingLocation, Birthday, Other }

/// <summary>An event read from a source (Google) calendar. Recurring events are already expanded into instances.</summary>
public sealed record SourceEvent(
    string Id,
    string Title,
    DateTimeOffset Start,
    DateTimeOffset End,
    bool IsAllDay,
    SourceEventType Type,
    bool IsCancelled,
    bool IsDeclined,
    bool IsUnanswered = false);   // an invitation you have neither accepted, declined nor answered "maybe" to

/// <summary>An event read from a target (CalDAV / iCloud) calendar.</summary>
public sealed record TargetEvent(
    string Account,
    Uri Href,
    string? ETag,
    string Uid,
    string Title,
    DateTimeOffset Start,
    DateTimeOffset End,
    bool IsRecurring,
    string? SyncRule,      // name of the replication rule that created it, null for events the user created
    string RawIcs);

/// <summary>What a replicated event should look like on the target calendar.</summary>
public sealed record DesiredEvent(string Uid, string Title, DateTimeOffset Start, DateTimeOffset End);
