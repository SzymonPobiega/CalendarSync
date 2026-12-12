using CalSync.Domain;

namespace CalSync.Rules;

/// <summary>Turns the rules from configuration plus the (optional) rules written in code into one validated <see cref="RuleSet"/>.</summary>
public static class RuleLoader
{
    public static RuleSet Build(CalSyncOptions options, RuleSet codeRules)
    {
        var errors = new List<string>();

        var replication = new List<ReplicationRule>(codeRules.Replication);
        foreach (var o in options.Replication) replication.Add(Convert(o, errors));

        var moves = new List<MoveRule>(codeRules.Moves);
        foreach (var o in options.Moves) moves.Add(Convert(o, errors));

        var set = new RuleSet(replication.Where(r => r is not null).ToList(), moves.Where(r => r is not null).ToList());
        Validate(set, options, errors);
        if (errors.Count > 0)
            throw new InvalidOperationException("Invalid rule configuration:\n  - " + string.Join("\n  - ", errors));
        return set;
    }

    private static ReplicationRule Convert(ReplicationRuleOptions o, List<string> errors)
    {
        var label = $"Replication rule '{o.Name}'";
        if (string.IsNullOrWhiteSpace(o.Name)) errors.Add("A replication rule has no Name.");
        if (string.IsNullOrWhiteSpace(o.Title)) errors.Add($"{label}: Title is required.");
        var source = ParseCalendar(o.Source, $"{label}: Source", errors);
        var target = ParseCalendar(o.Target, $"{label}: Target", errors);

        var standard = EventFilters.Standard(o.ExcludeTitleContains.Where(t => !string.IsNullOrWhiteSpace(t)).ToArray());
        Func<SourceEvent, bool> filter = o.IncludeUnanswered ? e => standard(e with { IsUnanswered = false }) : standard;
        return new ReplicationRule(o.Name, source, target, o.Title, filter, o.SkipIfSameTimeExists);
    }

    private static MoveRule Convert(MoveRuleOptions o, List<string> errors)
    {
        var label = $"Move rule '{o.Name}'";
        if (string.IsNullOrWhiteSpace(o.Name)) errors.Add("A move rule has no Name.");
        var from = ParseCalendar(o.From, $"{label}: From", errors);
        var to = ParseCalendar(o.To, $"{label}: To", errors);
        var fragments = o.TitleContainsAny.Where(t => !string.IsNullOrWhiteSpace(t)).ToList();
        if (fragments.Count == 0) errors.Add($"{label}: TitleContainsAny needs at least one entry.");
        return new MoveRule(o.Name, from, to, e => EventFilters.TitleContainsWord(e.Title, fragments), o.Invite.Where(i => !string.IsNullOrWhiteSpace(i)).ToList());
    }

    /// <summary>"account/calendar": split at the first slash, so calendar names may contain slashes.</summary>
    internal static CalendarRef ParseCalendar(string? value, string what, List<string> errors)
    {
        var i = value?.IndexOf('/') ?? -1;
        if (value is null || i <= 0 || i == value.Length - 1)
        {
            errors.Add($"{what} must look like \"account/calendar\" (got '{value}').");
            return new CalendarRef("", "");
        }
        return new CalendarRef(value[..i].Trim(), value[(i + 1)..].Trim());
    }

    private static void Validate(RuleSet rules, CalSyncOptions options, List<string> errors)
    {
        foreach (var dup in rules.Replication.Select(r => r.Name).Concat(rules.Moves.Select(r => r.Name))
                     .Where(n => !string.IsNullOrWhiteSpace(n)).GroupBy(n => n, StringComparer.Ordinal).Where(g => g.Count() > 1))
            errors.Add($"Rule name '{dup.Key}' is used more than once (names must be unique: they mark the events a rule created).");

        foreach (var r in rules.Replication)
        {
            if (r.Source.Account.Length > 0 && !options.Google.ContainsKey(r.Source.Account))
                errors.Add($"Rule '{r.Name}': Source account '{r.Source.Account}' is not under CalSync:Google (known: {Names(options.Google.Keys)}).");
            if (r.Target.Account.Length > 0 && !options.CalDav.ContainsKey(r.Target.Account))
                errors.Add($"Rule '{r.Name}': Target account '{r.Target.Account}' is not under CalSync:CalDav (known: {Names(options.CalDav.Keys)}).");
        }
        foreach (var r in rules.Moves)
            foreach (var c in new[] { r.From, r.To })
                if (c.Account.Length > 0 && !options.CalDav.ContainsKey(c.Account))
                    errors.Add($"Rule '{r.Name}': account '{c.Account}' is not under CalSync:CalDav (known: {Names(options.CalDav.Keys)}).");
    }

    private static string Names(IEnumerable<string> keys) => string.Join(", ", keys.Select(k => $"'{k}'").DefaultIfEmpty("none"));
}
