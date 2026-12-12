using System.Security.Cryptography;
using System.Text;
using CalSync.Domain;
using CalSync.Rules;

namespace CalSync.Engine;

public sealed record ReplicationPlan(
    IReadOnlyList<DesiredEvent> Create,
    IReadOnlyList<(TargetEvent Existing, DesiredEvent Desired)> Update,
    IReadOnlyList<TargetEvent> Delete,
    int SkippedForeign = 0)
{
    public bool IsEmpty => Create.Count == 0 && Update.Count == 0 && Delete.Count == 0;
}

/// <summary>Pure diff between "what should be on the target" and "what is on the target". No I/O.</summary>
public static class ReplicationPlanner
{
    /// <summary>Stable UID derived from the rule and the source event instance id, so a re-run finds its own copy again.</summary>
    public static string UidFor(ReplicationRule rule, SourceEvent source)
    {
        var input = $"{rule.Name}|{rule.Source}|{source.Id}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)))[..32].ToLowerInvariant();
        return $"calsync-{hash}@calsync";
    }

    private static string NormalizeTitle(string title) => title.Trim().ToUpperInvariant();

    public static IReadOnlyList<DesiredEvent> Desired(ReplicationRule rule, IEnumerable<SourceEvent> sourceEvents, DateTimeOffset windowEnd) =>
        sourceEvents
            .Where(e => e.Start < windowEnd && rule.Filter(e))
            .Select(e => new DesiredEvent(UidFor(rule, e), rule.TargetTitle, e.Start, e.End))
            .DistinctBy(d => d.Uid)
            .ToList();

    public static ReplicationPlan Plan(ReplicationRule rule, IReadOnlyList<DesiredEvent> desired, IEnumerable<TargetEvent> targetEvents)
    {
        // Only ever touch events that this rule created.
        var existing = targetEvents
            .Where(t => string.Equals(t.SyncRule, rule.Name, StringComparison.Ordinal))
            .GroupBy(t => t.Uid)
            .ToDictionary(g => g.Key, g => g.First());
        var desiredByUid = desired.ToDictionary(d => d.Uid);

        var foreign = rule.SkipIfSameTimeExists
            ? targetEvents.Where(t => t.SyncRule is null).Select(t => (t.Start, t.End, Title: NormalizeTitle(t.Title))).ToHashSet()
            : [];
        var skipped = 0;
        var create = new List<DesiredEvent>();
        var update = new List<(TargetEvent, DesiredEvent)>();
        foreach (var d in desired)
        {
            if (!existing.TryGetValue(d.Uid, out var current))
            {
                if (foreign.Contains((d.Start, d.End, NormalizeTitle(d.Title)))) skipped++;
                else create.Add(d);
            }
            else if (current.Title != d.Title || current.Start != d.Start || current.End != d.End || current.IsRecurring)
                update.Add((current, d));
        }

        var delete = existing.Values.Where(t => !desiredByUid.ContainsKey(t.Uid)).ToList();
        return new ReplicationPlan(create, update, delete, skipped);
    }
}
