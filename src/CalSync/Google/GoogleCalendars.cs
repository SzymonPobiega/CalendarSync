using CalSync.Domain;
using CalSync.Engine;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Flows;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Calendar.v3;
using Google.Apis.Calendar.v3.Data;
using Google.Apis.Services;
using Microsoft.Extensions.Options;

namespace CalSync.Google;

/// <summary>Source-side implementation of <see cref="ISourceCalendars"/> using the Google Calendar API (read-only scope).</summary>
public sealed class GoogleCalendars(IOptions<CalSyncOptions> options) : ISourceCalendars
{
    public static readonly string[] Scopes = [CalendarService.Scope.CalendarReadonly];

    private readonly Dictionary<string, CalendarService> _services = new(StringComparer.OrdinalIgnoreCase);

    public async Task<IReadOnlyList<SourceEvent>> GetEventsAsync(CalendarRef calendar, DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        var service = Service(calendar.Account);
        var result = new List<SourceEvent>();
        string? pageToken = null;
        do
        {
            var request = service.Events.List(calendar.Calendar);
            request.TimeMinDateTimeOffset = from;
            request.TimeMaxDateTimeOffset = to;
            request.SingleEvents = true;          // expand recurring events into individual instances
            request.ShowDeleted = false;
            request.MaxResults = 250;
            request.PageToken = pageToken;
            request.EventTypes = null;            // all types; we filter on EventType ourselves
            var page = await request.ExecuteAsync(ct);
            result.AddRange((page.Items ?? []).Select(Map).OfType<SourceEvent>());
            pageToken = page.NextPageToken;
        } while (pageToken is not null);
        return result;
    }

    public async Task<IReadOnlyList<(string Id, string Summary)>> ListAsync(string account, CancellationToken ct)
    {
        var list = await Service(account).CalendarList.List().ExecuteAsync(ct);
        return list.Items.Select(c => (c.Id, c.SummaryOverride ?? c.Summary)).ToList();
    }

    internal static SourceEvent? Map(Event e)
    {
        var isAllDay = e.Start?.DateTimeDateTimeOffset is null;
        DateTimeOffset? start = e.Start?.DateTimeDateTimeOffset ?? ParseDate(e.Start?.Date);
        DateTimeOffset? end = e.End?.DateTimeDateTimeOffset ?? ParseDate(e.End?.Date);
        if (start is null || end is null) return null;

        var self = e.Attendees?.FirstOrDefault(a => a.Self == true);
        return new SourceEvent(
            Id: e.Id,
            Title: e.Summary ?? "",
            Start: start.Value,
            End: end.Value,
            IsAllDay: isAllDay,
            Type: e.EventType switch
            {
                null or "default" => SourceEventType.Default,
                "outOfOffice" => SourceEventType.OutOfOffice,
                "focusTime" => SourceEventType.FocusTime,
                "workingLocation" => SourceEventType.WorkingLocation,
                "birthday" => SourceEventType.Birthday,
                _ => SourceEventType.Other,
            },
            IsCancelled: e.Status == "cancelled",
            IsDeclined: self?.ResponseStatus == "declined",
            IsUnanswered: self?.ResponseStatus == "needsAction");
    }

    private static DateTimeOffset? ParseDate(string? date) =>
        DateTime.TryParse(date, out var d) ? new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)) : null;

    private CalendarService Service(string account)
    {
        if (_services.TryGetValue(account, out var existing)) return existing;
        if (!options.Value.Google.TryGetValue(account, out var acc))
            throw new InvalidOperationException($"Google account '{account}' is not configured.");
        if (string.IsNullOrWhiteSpace(acc.RefreshToken))
            throw new InvalidOperationException($"Google account '{account}' has no RefreshToken. Run: CalSync auth {account}");

        var flow = CreateFlow(acc);
        var credential = new UserCredential(flow, account, new TokenResponse { RefreshToken = acc.RefreshToken });
        return _services[account] = new CalendarService(new BaseClientService.Initializer
        {
            HttpClientInitializer = credential,
            ApplicationName = "CalSync",
        });
    }

    internal static GoogleAuthorizationCodeFlow CreateFlow(GoogleAccountOptions acc) =>
        new(new GoogleAuthorizationCodeFlow.Initializer
        {
            ClientSecrets = new ClientSecrets { ClientId = acc.ClientId, ClientSecret = acc.ClientSecret },
            Scopes = Scopes,
        });
}
