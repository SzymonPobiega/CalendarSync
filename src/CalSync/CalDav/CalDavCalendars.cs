using CalSync.Domain;
using CalSync.Engine;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CalSync.CalDav;

/// <summary>Target-side implementation of <see cref="ITargetCalendars"/> on top of one <see cref="CalDavClient"/> per account.</summary>
public sealed class CalDavCalendars : ITargetCalendars
{
    private readonly CalSyncOptions _options;
    private readonly Dictionary<string, CalDavClient> _clients = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILogger<CalDavCalendars> _log;

    public CalDavCalendars(IOptions<CalSyncOptions> options, ILogger<CalDavCalendars> log)
    {
        _options = options.Value;
        _log = log;
        var handler = new SocketsHttpHandler { AllowAutoRedirect = false };   // redirects are followed by CalDavClient (credentials must survive host changes)
        var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };
        foreach (var (name, acc) in _options.CalDav)
            _clients[name] = new CalDavClient(http, new Uri(acc.Url), acc.Username, acc.Password);
    }

    public CalDavClient Client(string account) =>
        _clients.TryGetValue(account, out var c) ? c : throw new InvalidOperationException($"CalDAV account '{account}' is not configured.");

    public string? GetOrganizerEmail(string account) =>
        _options.CalDav.TryGetValue(account, out var a) && !string.IsNullOrWhiteSpace(a.Email) ? a.Email : null;

    public async Task<IReadOnlyList<TargetEvent>> GetEventsAsync(CalendarRef calendar, DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        var client = Client(calendar.Account);
        var url = await client.GetCalendarUrlAsync(calendar.Calendar, ct);
        var result = new List<TargetEvent>();
        foreach (var raw in await client.QueryAsync(url, from, to, ct))
        {
            try
            {
                result.AddRange(Ics.ParseOccurrences(raw.Href, raw.ETag, raw.Ics, from, to).Select(ev => ev with { Account = calendar.Account }));
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Skipping unparseable event {Href}", raw.Href);
            }
        }
        return result;
    }

    public async Task CreateAsync(CalendarRef calendar, string uid, string ics, CancellationToken ct)
    {
        var client = Client(calendar.Account);
        var url = await client.GetCalendarUrlAsync(calendar.Calendar, ct);
        await client.PutAsync(client.ResourceUrl(url, uid), ics, ct);
    }

    public Task ReplaceAsync(TargetEvent existing, string ics, CancellationToken ct) =>
        Client(existing.Account).PutAsync(existing.Href, ics, ct);

    public Task DeleteAsync(TargetEvent existing, CancellationToken ct) =>
        Client(existing.Account).DeleteAsync(existing.Href, ct);
}
