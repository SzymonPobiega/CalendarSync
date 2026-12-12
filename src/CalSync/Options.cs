namespace CalSync;

public sealed class CalSyncOptions
{
    public const string Section = "CalSync";

    /// <summary>How often the sync runs.</summary>
    public int PollIntervalMinutes { get; set; } = 5;

    /// <summary>Replicated events are only created for this many days ahead.</summary>
    public int WindowDays { get; set; } = 7;

    /// <summary>Move rules look this many days ahead.</summary>
    public int MoveWindowDays { get; set; } = 90;

    /// <summary>Log what would change but do not write anything to the target calendars.</summary>
    public bool DryRun { get; set; }

    /// <summary>Replication rules defined in configuration (in addition to any rules written in <c>SyncRules.cs</c>).</summary>
    public List<ReplicationRuleOptions> Replication { get; set; } = [];

    /// <summary>Move rules defined in configuration (in addition to any rules written in <c>SyncRules.cs</c>).</summary>
    public List<MoveRuleOptions> Moves { get; set; } = [];

    public Dictionary<string, GoogleAccountOptions> Google { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, CalDavAccountOptions> CalDav { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class GoogleAccountOptions
{
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    /// <summary>Obtained once with <c>CalSync auth &lt;account&gt;</c>.</summary>
    public string RefreshToken { get; set; } = "";
}

public sealed class CalDavAccountOptions
{
    /// <summary>iCloud: https://caldav.icloud.com/</summary>
    public string Url { get; set; } = "https://caldav.icloud.com/";
    public string Username { get; set; } = "";
    /// <summary>iCloud: an app-specific password (appleid.apple.com -> Sign-In and Security).</summary>
    public string Password { get; set; } = "";
    /// <summary>E-mail address used as ORGANIZER when inviting people.</summary>
    public string? Email { get; set; }
}

/// <summary>A replication rule as written in the config file. Calendars are written as "account/calendar".</summary>
public sealed class ReplicationRuleOptions
{
    public string Name { get; set; } = "";
    /// <summary>"googleAccount/calendarId", e.g. "work/primary" or "work/me@company.com".</summary>
    public string Source { get; set; } = "";
    /// <summary>"caldavAccount/calendar name", e.g. "icloud/Work".</summary>
    public string Target { get; set; } = "";
    /// <summary>Title of every replicated event.</summary>
    public string Title { get; set; } = "";
    /// <summary>Events whose title contains any of these (case-insensitive) are not replicated.</summary>
    public List<string> ExcludeTitleContains { get; set; } = [];
    /// <summary>Also replicate invitations you have not answered yet (default: skipped).</summary>
    public bool IncludeUnanswered { get; set; }
    /// <summary>Do not create a copy where the target already has an event with the same start, end and title (migration from another sync tool).</summary>
    public bool SkipIfSameTimeExists { get; set; }
}

/// <summary>A move rule as written in the config file.</summary>
public sealed class MoveRuleOptions
{
    public string Name { get; set; } = "";
    /// <summary>"caldavAccount/calendar name", e.g. "icloud/Home".</summary>
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    /// <summary>Events whose title contains any of these as a whole word (case-insensitive) are moved: "Ala" matches "Ala's recital" but not "Pala".</summary>
    public List<string> TitleContainsAny { get; set; } = [];
    /// <summary>E-mail addresses to invite to the moved event (needs <c>Email</c> on the CalDAV account).</summary>
    public List<string> Invite { get; set; } = [];
}
