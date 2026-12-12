using System.Text;
using CalSync.Domain;
using CalSync.Rules;
using Microsoft.Extensions.Configuration;

namespace CalSync.Tests;

public class RuleLoaderTests
{
    private static CalSyncOptions Load(string json)
    {
        var config = new ConfigurationBuilder().AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(json))).Build();
        return config.GetSection(CalSyncOptions.Section).Get<CalSyncOptions>()!;
    }

    private const string Accounts = """
        "Google": { "work": { "ClientId": "x" }, "personal": { "ClientId": "x" } },
        "CalDav": { "icloud": { "Username": "u" } }
        """;

    private static readonly RuleSet NoCodeRules = new([], []);

    private static SourceEvent Ev(string title, bool unanswered = false, bool allDay = false) =>
        new("1", title, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddHours(1), allDay, SourceEventType.Default, false, false, unanswered);

    [Fact]
    public void Builds_replication_and_move_rules_from_config()
    {
        var options = Load($$"""
            { "CalSync": { {{Accounts}},
              "Replication": [ { "Name": "r1", "Source": "work/me@corp.com", "Target": "icloud/Work", "Title": "Spotkanie Szymon",
                                 "ExcludeTitleContains": ["Private"], "SkipIfSameTimeExists": true } ],
              "Moves": [ { "Name": "m1", "From": "icloud/Home", "To": "icloud/Family", "TitleContainsAny": ["Piotr", "Paweł"], "Invite": ["a@b.c"] } ] } }
            """);

        var rules = RuleLoader.Build(options, NoCodeRules);

        var r = Assert.Single(rules.Replication);
        Assert.Equal(new CalendarRef("work", "me@corp.com"), r.Source);
        Assert.Equal(new CalendarRef("icloud", "Work"), r.Target);
        Assert.Equal("Spotkanie Szymon", r.TargetTitle);
        Assert.True(r.SkipIfSameTimeExists);
        Assert.True(r.Filter(Ev("Standup")));
        Assert.False(r.Filter(Ev("my PRIVATE thing")));      // case-insensitive title exclusion
        Assert.False(r.Filter(Ev("Standup", unanswered: true)));   // unanswered excluded by default
        Assert.False(r.Filter(Ev("Holiday", allDay: true)));

        var m = Assert.Single(rules.Moves);
        Assert.Equal(new CalendarRef("icloud", "Family"), m.To);
        Assert.Equal(["a@b.c"], m.Invite);
    }

    [Fact]
    public void IncludeUnanswered_lets_unanswered_invitations_through_but_not_declined_ones()
    {
        var options = Load($$"""
            { "CalSync": { {{Accounts}},
              "Replication": [ { "Name": "r1", "Source": "work/primary", "Target": "icloud/Work", "Title": "t", "IncludeUnanswered": true } ] } }
            """);
        var filter = Assert.Single(RuleLoader.Build(options, NoCodeRules).Replication).Filter;
        Assert.True(filter(Ev("x", unanswered: true)));
        Assert.False(filter(Ev("x", unanswered: true) with { IsDeclined = true }));
    }

    [Fact]
    public void Calendar_names_may_contain_slashes()
    {
        var errors = new List<string>();
        Assert.Equal(new CalendarRef("icloud", "Work/Family"), RuleLoader.ParseCalendar("icloud/Work/Family", "x", errors));
        Assert.Empty(errors);
    }

    [Fact]
    public void Config_rules_are_combined_with_code_rules()
    {
        var options = Load($$"""
            { "CalSync": { {{Accounts}},
              "Replication": [ { "Name": "from-config", "Source": "work/primary", "Target": "icloud/Work", "Title": "t" } ] } }
            """);
        var code = new RuleSet([new ReplicationRule("from-code", new("personal", "primary"), new("icloud", "Home"), "t", _ => true)], []);

        var rules = RuleLoader.Build(options, code);
        Assert.Equal(["from-code", "from-config"], rules.Replication.Select(r => r.Name).Order());
    }

    [Theory]
    [InlineData("""{ "Name": "r", "Source": "work", "Target": "icloud/Work", "Title": "t" }""", "account/calendar")]
    [InlineData("""{ "Name": "r", "Source": "nobody/primary", "Target": "icloud/Work", "Title": "t" }""", "'nobody' is not under CalSync:Google")]
    [InlineData("""{ "Name": "r", "Source": "work/primary", "Target": "work/Work", "Title": "t" }""", "'work' is not under CalSync:CalDav")]
    [InlineData("""{ "Name": "r", "Source": "work/primary", "Target": "icloud/Work" }""", "Title is required")]
    [InlineData("""{ "Source": "work/primary", "Target": "icloud/Work", "Title": "t" }""", "has no Name")]
    public void Invalid_replication_rules_are_rejected_with_a_helpful_message(string rule, string expected)
    {
        var options = Load($$"""{ "CalSync": { {{Accounts}}, "Replication": [ {{rule}} ] } }""");
        var ex = Assert.Throws<InvalidOperationException>(() => RuleLoader.Build(options, NoCodeRules));
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void Duplicate_names_and_empty_move_criteria_are_rejected()
    {
        var options = Load($$"""
            { "CalSync": { {{Accounts}},
              "Replication": [ { "Name": "same", "Source": "work/primary", "Target": "icloud/Work", "Title": "t" } ],
              "Moves": [ { "Name": "same", "From": "icloud/Home", "To": "icloud/Family" } ] } }
            """);
        var ex = Assert.Throws<InvalidOperationException>(() => RuleLoader.Build(options, NoCodeRules));
        Assert.Contains("'same' is used more than once", ex.Message);
        Assert.Contains("TitleContainsAny needs at least one entry", ex.Message);
    }

    [Fact]
    public void The_shipped_example_config_is_valid()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "calsync.example.json"))) dir = dir.Parent;
        Assert.NotNull(dir);

        var config = new ConfigurationBuilder().AddJsonFile(Path.Combine(dir.FullName, "calsync.example.json")).Build();   // also proves comments are allowed
        var options = config.GetSection(CalSyncOptions.Section).Get<CalSyncOptions>()!;
        var rules = RuleLoader.Build(options, NoCodeRules);
        Assert.Equal(2, rules.Replication.Count);
        Assert.Single(rules.Moves);
    }
}
