using System.Net.Http.Headers;
using System.Text;
using CalSync.CalDav;
using CalSync.Domain;
using CalSync.Engine;
using CalSync.Rules;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CalSync.Tests;

/// <summary>
/// Runs the real CalDAV client + engine against a live CalDAV server. Skipped unless CALSYNC_TEST_CALDAV_URL is set, e.g.
/// <c>docker run -p 5232:5232 ... radicale</c> with auth disabled, then <c>CALSYNC_TEST_CALDAV_URL=http://docker:5232/</c>.
/// </summary>
public class CalDavIntegrationTests
{
    private static readonly string? Url = Environment.GetEnvironmentVariable("CALSYNC_TEST_CALDAV_URL");

    [Fact]
    public async Task Replicates_and_moves_against_a_real_caldav_server()
    {
        if (Url is null) return;   // not configured: nothing to do (xunit 2 has no dynamic skip)

        var suffix = Guid.NewGuid().ToString("N")[..6];
        var home = $"Home-{suffix}";
        var family = $"Family-{suffix}";
        var options = new CalSyncOptions
        {
            CalDav = { ["icloud"] = new CalDavAccountOptions { Url = Url, Username = "tester", Password = "x", Email = "me@example.com" } },
        };
        var calendars = new CalDavCalendars(Options.Create(options), NullLogger<CalDavCalendars>.Instance);
        await MakeCalendar(home); await MakeCalendar(family);

        var now = DateTimeOffset.UtcNow;
        var source = new FakeSource();
        source.Events.Add(new("g1", "Secret board meeting", now.AddHours(2), now.AddHours(3), false, SourceEventType.Default, false, false));
        source.Events.Add(new("g2", "All day", now.AddHours(2), now.AddHours(26), true, SourceEventType.Default, false, false));

        var rules = new RuleSet(
            [new ReplicationRule("r1", new("work", "primary"), new("icloud", home), "Szymon's meeting", EventFilters.Standard())],
            [new MoveRule("m1", new("icloud", home), new("icloud", family), e => e.Title.Contains("Piotr"), ["partner@example.com"])]);
        var engine = new SyncEngine(rules, source, calendars, Options.Create(options), TimeProvider.System, NullLogger<SyncEngine>.Instance);

        // a user-created event that should be moved
        var userEvent = Ics.Build(new DesiredEvent("user-1@test", "Dentist Piotr", now.AddDays(2), now.AddDays(2).AddHours(1)), "x", now).Replace("X-CALSYNC-RULE:x\r\n", "");
        await calendars.CreateAsync(new("icloud", home), "user-1@test", userEvent, default);

        Assert.Equal(0, await engine.RunOnceAsync(default));

        var homeEvents = await calendars.GetEventsAsync(new("icloud", home), now.AddDays(-1), now.AddDays(30), default);
        var copy = Assert.Single(homeEvents);
        Assert.Equal("Szymon's meeting", copy.Title);
        Assert.Equal("r1", copy.SyncRule);
        var familyEvents = await calendars.GetEventsAsync(new("icloud", family), now.AddDays(-1), now.AddDays(30), default);
        var moved = Assert.Single(familyEvents);
        Assert.Equal("Dentist Piotr", moved.Title);
        Assert.Contains("partner@example.com", moved.RawIcs.Replace("\r\n ", "").Replace("\n ", ""));

        // reschedule in the source -> update in place; remove -> delete
        source.Events[0] = source.Events[0] with { Start = now.AddHours(5), End = now.AddHours(6) };
        await engine.RunOnceAsync(default);
        copy = Assert.Single(await calendars.GetEventsAsync(new("icloud", home), now.AddDays(-1), now.AddDays(30), default));
        Assert.Equal(now.AddHours(5).ToUnixTimeSeconds(), copy.Start.ToUnixTimeSeconds());

        source.Events.Clear();
        await engine.RunOnceAsync(default);
        Assert.Empty(await calendars.GetEventsAsync(new("icloud", home), now.AddDays(-1), now.AddDays(30), default));
        Assert.Single(await calendars.GetEventsAsync(new("icloud", family), now.AddDays(-1), now.AddDays(30), default));
    }

    private static async Task MakeCalendar(string name)
    {
        using var http = new HttpClient();
        var req = new HttpRequestMessage(new HttpMethod("MKCALENDAR"), new Uri(new Uri(Url!), $"tester/{name.ToLowerInvariant()}/"))
        {
            Content = new StringContent($"""
                <c:mkcalendar xmlns:d="DAV:" xmlns:c="urn:ietf:params:xml:ns:caldav"><d:set><d:prop>
                  <d:displayname>{name}</d:displayname>
                  <c:supported-calendar-component-set><c:comp name="VEVENT"/></c:supported-calendar-component-set>
                </d:prop></d:set></c:mkcalendar>
                """, Encoding.UTF8, "application/xml"),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String("tester:x"u8.ToArray()));
        (await http.SendAsync(req)).EnsureSuccessStatusCode();
    }
}
