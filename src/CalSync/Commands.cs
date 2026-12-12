using CalSync.CalDav;
using CalSync.Google;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CalSync;

public static class Commands
{
    public static async Task ListCalendarsAsync(IServiceProvider sp, CancellationToken ct)
    {
        var options = sp.GetRequiredService<IOptions<CalSyncOptions>>().Value;

        if (options.Google.Count == 0 && options.CalDav.Count == 0)
            Console.WriteLine("No accounts configured. Create a config file (see calsync.example.json) and point CALSYNC_CONFIG_FILE at it.");

        foreach (var name in options.Google.Keys)
        {
            Console.WriteLine($"Google '{name}':");
            try
            {
                foreach (var (id, summary) in await sp.GetRequiredService<GoogleCalendars>().ListAsync(name, ct))
                    Console.WriteLine($"  id: {id,-50} {summary}");
            }
            catch (Exception ex) { Console.WriteLine($"  ERROR: {ex.Message}"); }
        }

        foreach (var name in options.CalDav.Keys)
        {
            Console.WriteLine($"CalDAV '{name}':");
            try
            {
                foreach (var cal in (await sp.GetRequiredService<CalDavCalendars>().Client(name).GetCalendarsAsync(ct)).Keys)
                    Console.WriteLine($"  name: {cal}");
            }
            catch (Exception ex) { Console.WriteLine($"  ERROR: {ex.Message}"); }
        }
    }
}
