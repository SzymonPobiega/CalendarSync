using CalSync.Engine;

namespace CalSync.Tests;

public class IcsTimeZoneTests
{
    private static string Wrap(string vevent, string tz = "") =>
        "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Apple Inc.//iCloud//EN\r\n" + tz + vevent + "END:VCALENDAR\r\n";

    private const string WarsawTz =
        "BEGIN:VTIMEZONE\r\nTZID:Europe/Warsaw\r\nBEGIN:STANDARD\r\nDTSTART:19701025T030000\r\nRRULE:FREQ=YEARLY;BYMONTH=10;BYDAY=-1SU\r\nTZOFFSETFROM:+0200\r\nTZOFFSETTO:+0100\r\nTZNAME:CET\r\nEND:STANDARD\r\n" +
        "BEGIN:DAYLIGHT\r\nDTSTART:19700329T020000\r\nRRULE:FREQ=YEARLY;BYMONTH=3;BYDAY=-1SU\r\nTZOFFSETFROM:+0100\r\nTZOFFSETTO:+0200\r\nTZNAME:CEST\r\nEND:DAYLIGHT\r\nEND:VTIMEZONE\r\n";

    private static string Event(string start, string end) =>
        $"BEGIN:VEVENT\r\nUID:x\r\nDTSTAMP:20261201T000000Z\r\n{start}\r\n{end}\r\nSUMMARY:Spotkanie Szymon\r\nEND:VEVENT\r\n";

    private static CalSync.Domain.TargetEvent Parse(string ics, DateTimeOffset dayStart) =>
        Ics.ParseOccurrences(new Uri("http://x/x.ics"), null, ics, dayStart, dayStart.AddDays(1)).Single();

    [Theory]
    [InlineData("DTSTART;TZID=Europe/Warsaw:20261215T100000", "DTEND;TZID=Europe/Warsaw:20261215T110000", true)]    // winter: UTC+1
    [InlineData("DTSTART;TZID=Europe/Warsaw:20261215T100000", "DTEND;TZID=Europe/Warsaw:20261215T110000", false)]   // no VTIMEZONE block
    [InlineData("DTSTART:20261215T090000Z", "DTEND:20261215T100000Z", false)]
    public void Local_and_utc_times_resolve_to_the_same_instant(string start, string end, bool withTz)
    {
        var ev = Parse(Wrap(Event(start, end), withTz ? WarsawTz : ""), new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero), ev.Start);
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero), ev.End);
    }

    [Fact]
    public void Summer_time_is_applied()
    {
        var ev = Parse(
            Wrap(Event("DTSTART;TZID=Europe/Warsaw:20260715T100000", "DTEND;TZID=Europe/Warsaw:20260715T110000"), WarsawTz), new DateTimeOffset(2026, 7, 15, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal(new DateTimeOffset(2026, 7, 15, 8, 0, 0, TimeSpan.Zero), ev.Start);   // UTC+2
    }
}
