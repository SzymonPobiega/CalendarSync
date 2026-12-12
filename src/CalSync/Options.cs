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
