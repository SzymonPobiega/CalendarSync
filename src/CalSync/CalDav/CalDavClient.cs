using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Xml.Linq;

namespace CalSync.CalDav;

/// <summary>Minimal CalDAV client: calendar discovery, time-range query, PUT and DELETE. Works with iCloud, Radicale, Nextcloud, ...</summary>
public sealed class CalDavClient(HttpClient http, Uri baseUrl, string username, string password)
{
    private static readonly XNamespace D = "DAV:";
    private static readonly XNamespace C = "urn:ietf:params:xml:ns:caldav";

    private Dictionary<string, Uri>? _calendars;

    public sealed record RawEvent(Uri Href, string? ETag, string Ics);

    // ---- discovery -------------------------------------------------------------------------------------------

    public async Task<IReadOnlyDictionary<string, Uri>> GetCalendarsAsync(CancellationToken ct)
    {
        if (_calendars is not null) return _calendars;

        var principal = await FindHrefAsync(baseUrl, "current-user-principal", D, ct) ?? baseUrl;
        var home = await FindHrefAsync(principal, "calendar-home-set", C, ct)
            ?? throw new InvalidOperationException("CalDAV server did not return a calendar-home-set.");

        const string body = """
            <d:propfind xmlns:d="DAV:" xmlns:c="urn:ietf:params:xml:ns:caldav">
              <d:prop><d:displayname/><d:resourcetype/><c:supported-calendar-component-set/></d:prop>
            </d:propfind>
            """;
        var (_, xml, uri) = await SendAsync(new HttpMethod("PROPFIND"), home, body, ("Depth", "1"), ct);

        var result = new Dictionary<string, Uri>(StringComparer.OrdinalIgnoreCase);
        foreach (var (href, prop) in ParseMultiStatus(xml, uri))
        {
            if (prop.Element(D + "resourcetype")?.Element(C + "calendar") is null) continue;
            var components = prop.Element(C + "supported-calendar-component-set")?.Elements(C + "comp").Select(c => (string?)c.Attribute("name"));
            if (components is not null && components.Any() && !components.Contains("VEVENT")) continue;   // e.g. reminders lists
            var name = (string?)prop.Element(D + "displayname");
            if (!string.IsNullOrWhiteSpace(name)) result[name] = EnsureTrailingSlash(href);
        }
        return _calendars = result;
    }

    public async Task<Uri> GetCalendarUrlAsync(string name, CancellationToken ct)
    {
        var calendars = await GetCalendarsAsync(ct);
        return calendars.TryGetValue(name, out var url)
            ? url
            : throw new InvalidOperationException($"CalDAV calendar '{name}' not found. Available: {string.Join(", ", calendars.Keys.Select(k => $"'{k}'"))}");
    }

    private async Task<Uri?> FindHrefAsync(Uri url, string property, XNamespace ns, CancellationToken ct)
    {
        var body = $"""<d:propfind xmlns:d="DAV:" xmlns:c="urn:ietf:params:xml:ns:caldav"><d:prop>{(ns == D ? "<d:" : "<c:")}{property}/></d:prop></d:propfind>""";
        var (_, xml, uri) = await SendAsync(new HttpMethod("PROPFIND"), url, body, ("Depth", "0"), ct);
        foreach (var (_, prop) in ParseMultiStatus(xml, uri))
        {
            var href = (string?)prop.Element(ns + property)?.Element(D + "href");
            if (!string.IsNullOrWhiteSpace(href)) return new Uri(uri, href.Trim());
        }
        return null;
    }

    // ---- events ----------------------------------------------------------------------------------------------

    /// <summary>All events overlapping [from, to). Recurring events come back as their master resource.</summary>
    public async Task<IReadOnlyList<RawEvent>> QueryAsync(Uri calendarUrl, DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        static string F(DateTimeOffset t) => t.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var body = $"""
            <c:calendar-query xmlns:d="DAV:" xmlns:c="urn:ietf:params:xml:ns:caldav">
              <d:prop><d:getetag/><c:calendar-data/></d:prop>
              <c:filter><c:comp-filter name="VCALENDAR"><c:comp-filter name="VEVENT">
                <c:time-range start="{F(from)}" end="{F(to)}"/>
              </c:comp-filter></c:comp-filter></c:filter>
            </c:calendar-query>
            """;
        var (_, xml, uri) = await SendAsync(new HttpMethod("REPORT"), calendarUrl, body, ("Depth", "1"), ct);
        return ParseMultiStatus(xml, uri)
            .Select(r => new RawEvent(r.Href, (string?)r.Prop.Element(D + "getetag"), (string?)r.Prop.Element(C + "calendar-data") ?? ""))
            .Where(e => e.Ics.Length > 0)
            .ToList();
    }

    public Uri ResourceUrl(Uri calendarUrl, string uid) =>
        new(EnsureTrailingSlash(calendarUrl), Uri.EscapeDataString(uid) + ".ics");

    /// <summary>PUT without preconditions: creates or overwrites.</summary>
    public async Task PutAsync(Uri resource, string ics, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Put, resource) { Content = new StringContent(ics, Encoding.UTF8) };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("text/calendar") { CharSet = "utf-8" };
        await SendCoreAsync(req, ct);
    }

    public async Task DeleteAsync(Uri resource, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Delete, resource);
        try { await SendCoreAsync(req, ct); }
        catch (CalDavException ex) when (ex.StatusCode == 404) { /* already gone */ }
    }

    // ---- HTTP plumbing ---------------------------------------------------------------------------------------

    private async Task<(int Status, string Body, Uri Uri)> SendAsync(HttpMethod method, Uri url, string body, (string, string) header, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, url) { Content = new StringContent(body, Encoding.UTF8, "application/xml") };
        req.Headers.Add(header.Item1, header.Item2);
        return await SendCoreAsync(req, ct);
    }

    /// <summary>Sends the request, following redirects manually (keeping method, body and credentials, even across hosts).</summary>
    private async Task<(int Status, string Body, Uri Uri)> SendCoreAsync(HttpRequestMessage first, CancellationToken ct)
    {
        var auth = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username}:{password}")));
        var method = first.Method;
        var uri = first.RequestUri!;
        var headers = first.Headers.ToList();
        var content = first.Content is null ? null : await first.Content.ReadAsByteArrayAsync(ct);
        var contentHeaders = first.Content?.Headers.ToList();

        for (var hop = 0; hop < 5; hop++)
        {
            using var req = new HttpRequestMessage(method, uri);
            req.Headers.Authorization = auth;
            foreach (var h in headers) req.Headers.TryAddWithoutValidation(h.Key, h.Value);
            if (content is not null)
            {
                req.Content = new ByteArrayContent(content);
                foreach (var h in contentHeaders!) req.Content.Headers.TryAddWithoutValidation(h.Key, h.Value);
            }

            using var res = await http.SendAsync(req, ct);
            if ((int)res.StatusCode is 301 or 302 or 307 or 308 && res.Headers.Location is { } loc)
            {
                uri = new Uri(uri, loc);
                continue;
            }
            var text = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode) throw new CalDavException((int)res.StatusCode, $"{method} {uri} -> {(int)res.StatusCode} {res.ReasonPhrase}: {Truncate(text)}");
            return ((int)res.StatusCode, text, uri);
        }
        throw new InvalidOperationException($"Too many redirects for {first.RequestUri}");
    }

    private static string Truncate(string s) => s.Length <= 300 ? s : s[..300] + "…";

    private static Uri EnsureTrailingSlash(Uri u) => u.AbsolutePath.EndsWith('/') ? u : new Uri(u.GetLeftPart(UriPartial.Path) + "/" + u.Query);

    private static IEnumerable<(Uri Href, XElement Prop)> ParseMultiStatus(string xml, Uri requestUri)
    {
        if (string.IsNullOrWhiteSpace(xml)) yield break;
        var doc = XDocument.Parse(xml);
        foreach (var response in doc.Descendants(D + "response"))
        {
            var href = (string?)response.Element(D + "href");
            if (href is null) continue;
            // Merge all successful propstats into a single prop element.
            var merged = new XElement(D + "prop");
            foreach (var ps in response.Elements(D + "propstat"))
            {
                var status = (string?)ps.Element(D + "status") ?? "";
                if (!status.Contains(" 2")) continue;
                foreach (var p in ps.Elements(D + "prop").Elements()) merged.Add(p);
            }
            yield return (new Uri(requestUri, href.Trim()), merged);
        }
    }
}

public sealed class CalDavException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}
