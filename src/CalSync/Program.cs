using CalSync;
using CalSync.CalDav;
using CalSync.Engine;
using CalSync.Google;
using CalSync.Rules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

var command = args.FirstOrDefault() ?? "run";

var builder = Host.CreateApplicationBuilder();   // args are commands, not configuration
// Home Assistant add-on: put calsync.json into the add-on's config folder (mounted at /config). Environment variables also work: CalSync__DryRun=true
var configFile = Path.GetFullPath(Environment.GetEnvironmentVariable("CALSYNC_CONFIG_FILE") ?? "/config/calsync.json");   // relative paths: relative to the current directory
if (Environment.GetEnvironmentVariable("CALSYNC_CONFIG_FILE") is not null && !File.Exists(configFile))
    Console.Error.WriteLine($"Warning: config file '{configFile}' does not exist. Create it (see calsync.example.json); in the Home Assistant add-on it belongs in the add-on's config folder (addon_configs/<repo>_calsync).");
builder.Configuration.AddJsonFile(configFile, optional: true, reloadOnChange: false);
builder.Configuration.AddJsonFile("appsettings.local.json", optional: true);
builder.Logging.AddSimpleConsole(o => { o.SingleLine = true; o.TimestampFormat = "HH:mm:ss "; });

builder.Services.Configure<CalSyncOptions>(builder.Configuration.GetSection(CalSyncOptions.Section));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(sp =>
{
    var rules = RuleLoader.Build(sp.GetRequiredService<IOptions<CalSyncOptions>>().Value, SyncRules.Build());
    if (rules.Replication.Count + rules.Moves.Count == 0)
        sp.GetRequiredService<ILoggerFactory>().CreateLogger("CalSync").LogWarning("No rules configured: add CalSync:Replication / CalSync:Moves to the config file.");
    return rules;
});
builder.Services.AddSingleton<GoogleCalendars>();
builder.Services.AddSingleton<ISourceCalendars>(sp => sp.GetRequiredService<GoogleCalendars>());
builder.Services.AddSingleton<CalDavCalendars>();
builder.Services.AddSingleton<ITargetCalendars>(sp => sp.GetRequiredService<CalDavCalendars>());
builder.Services.AddSingleton<SyncEngine>();
builder.Services.AddHostedService<Worker>();

using var host = builder.Build();
var ct = CancellationToken.None;

if (command is "run" or "once" or "purge")
{
    try { _ = host.Services.GetRequiredService<CalSync.Rules.RuleSet>(); }   // validate the rules up front, with a readable message
    catch (InvalidOperationException ex) { Console.Error.WriteLine(ex.Message); return 1; }
}

switch (command)
{
    case "run":
        await host.RunAsync();
        return 0;

    case "once":      // one sync pass, then exit (honours CalSync:DryRun)
        return await host.Services.GetRequiredService<SyncEngine>().RunOnceAsync(ct) == 0 ? 0 : 1;

    case "auth":      // CalSync auth <google-account>  -> prints a refresh token
        return await GoogleAuth.RunAsync(host.Services, args.ElementAtOrDefault(1), ct);

    case "purge":     // CalSync purge <rule-name>  -> deletes the events that rule created (honours CalSync:DryRun)
        if (args.Length < 2) { Console.Error.WriteLine("Usage: CalSync purge <replication-rule-name>"); return 2; }
        await host.Services.GetRequiredService<SyncEngine>().PurgeAsync(args[1], ct);
        return 0;

    case "calendars": // list what each configured account offers (to fill in the rules)
        await Commands.ListCalendarsAsync(host.Services, ct);
        return 0;

    default:
        Console.Error.WriteLine("Usage: CalSync [run | once | auth <google-account> | calendars | purge <rule>]");
        return 2;
}
