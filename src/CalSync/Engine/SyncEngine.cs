using CalSync.Domain;
using CalSync.Rules;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CalSync.Engine;

public sealed class SyncEngine(
    RuleSet rules,
    ISourceCalendars sources,
    ITargetCalendars targets,
    IOptions<CalSyncOptions> options,
    TimeProvider clock,
    ILogger<SyncEngine> log)
{
    private readonly CalSyncOptions _opt = options.Value;

    /// <summary>Runs every rule once. A failing rule is logged and does not stop the others. Returns the number of failed rules.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        var failures = 0;
        foreach (var rule in rules.Replication)
            failures += await Guard(rule.Name, () => ReplicateAsync(rule, ct));
        foreach (var rule in rules.Moves)
            failures += await Guard(rule.Name, () => MoveAsync(rule, ct));
        return failures;
    }

    private async Task<int> Guard(string name, Func<Task> action)
    {
        try { await action(); return 0; }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            log.LogError(ex, "Rule {Rule} failed", name);
            return 1;
        }
    }

    private async Task ReplicateAsync(ReplicationRule rule, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var end = now.AddDays(_opt.WindowDays);

        // If either read throws we stop here, so a Google outage can never cause deletions on the target.
        var sourceEvents = await sources.GetEventsAsync(rule.Source, now, end, ct);
        var targetEvents = await targets.GetEventsAsync(rule.Target, now, end, ct);

        var desired = ReplicationPlanner.Desired(rule, sourceEvents, end);
        var plan = ReplicationPlanner.Plan(rule, desired, targetEvents);

        log.LogInformation("[{Rule}] {Source} -> {Target}: {Src} source events, {Des} to replicate; +{C} ~{U} -{D}, skipped {S} (same time+title already exists; SkipIfSameTimeExists={Flag}; {Foreign} foreign events on target)",
            rule.Name, rule.Source, rule.Target, sourceEvents.Count, desired.Count, plan.Create.Count, plan.Update.Count, plan.Delete.Count, plan.SkippedForeign,
            rule.SkipIfSameTimeExists, targetEvents.Count(t => t.SyncRule is null));
        if (plan.IsEmpty) return;

        if (rule.SkipIfSameTimeExists)
            foreach (var d in plan.Create) LogNearMisses(rule, d, targetEvents);

        foreach (var d in plan.Create)
        {
            log.LogInformation("[{Rule}] create {Start:u} - {End:u}", rule.Name, d.Start, d.End);
            if (!_opt.DryRun) await targets.CreateAsync(rule.Target, d.Uid, Ics.Build(d, rule.Name, now), ct);
        }
        foreach (var (existing, d) in plan.Update)
        {
            log.LogInformation("[{Rule}] update {Uid}: {OldStart:u} -> {Start:u}", rule.Name, d.Uid, existing.Start, d.Start);
            if (!_opt.DryRun) await targets.ReplaceAsync(existing, Ics.Build(d, rule.Name, now), ct);
        }
        foreach (var existing in plan.Delete)
        {
            log.LogInformation("[{Rule}] delete {Uid} ({Start:u})", rule.Name, existing.Uid, existing.Start);
            if (!_opt.DryRun) await targets.DeleteAsync(existing, ct);
        }
    }

    /// <summary>Explains why a copy is about to be created although SkipIfSameTimeExists is on: shows what already sits at that time.</summary>
    private void LogNearMisses(ReplicationRule rule, DesiredEvent d, IEnumerable<TargetEvent> targetEvents)
    {
        var near = targetEvents.Where(t => t.SyncRule is null && t.Start < d.End && t.End > d.Start).Take(3).ToList();
        if (near.Count == 0)
            log.LogInformation("[{Rule}]   no foreign event overlaps {Start:u}-{End:u}", rule.Name, d.Start, d.End);
        foreach (var t in near)
            log.LogInformation("[{Rule}]   {Start:u}-{End:u} not matched by foreign '{Title}' {TStart:u}-{TEnd:u} (title equal: {TitleEq}, start equal: {StartEq}, end equal: {EndEq})",
                rule.Name, d.Start, d.End, t.Title, t.Start, t.End,
                string.Equals(t.Title.Trim(), d.Title.Trim(), StringComparison.OrdinalIgnoreCase), t.Start == d.Start, t.End == d.End);
    }

    /// <summary>Deletes every event on the rule's target calendar that was created by the named replication rule (honours DryRun).</summary>
    public async Task<int> PurgeAsync(string ruleName, CancellationToken ct)
    {
        var rule = rules.Replication.FirstOrDefault(r => r.Name == ruleName)
            ?? throw new InvalidOperationException($"Unknown rule '{ruleName}'. Known: {string.Join(", ", rules.Replication.Select(r => r.Name))}");
        var now = clock.GetUtcNow();
        var events = await targets.GetEventsAsync(rule.Target, now.AddDays(-7), now.AddDays(_opt.WindowDays + 1), ct);
        var own = events.Where(e => e.SyncRule == rule.Name).ToList();
        foreach (var e in own)
        {
            log.LogInformation("[{Rule}] purge {Uid} ({Start:u})", rule.Name, e.Uid, e.Start);
            if (!_opt.DryRun) await targets.DeleteAsync(e, ct);
        }
        log.LogInformation("[{Rule}] purged {Count} events{DryRun}", rule.Name, own.Count, _opt.DryRun ? " (DRY RUN, nothing deleted)" : "");
        return own.Count;
    }

    private async Task MoveAsync(MoveRule rule, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var events = await targets.GetEventsAsync(rule.From, now, now.AddDays(_opt.MoveWindowDays), ct);

        // Never move copies that CalSync itself replicated.
        // A recurring event shows up once per occurrence in the window, but it is one resource that moves as a whole.
        var matches = events.Where(e => e.SyncRule is null && rule.Match(e)).DistinctBy(e => e.Href).ToList();
        if (matches.Count == 0) return;

        string? organizer = null;
        if (rule.Invite.Count > 0)
        {
            organizer = targets.GetOrganizerEmail(rule.To.Account);
            if (organizer is null)
                log.LogWarning("[{Rule}] CalDav account '{Account}' has no Email configured; moving without invitations", rule.Name, rule.To.Account);
        }

        foreach (var ev in matches)
        {
            log.LogInformation("[{Rule}] move '{Title}' ({Start:u}) {From} -> {To}{Invite}", rule.Name, ev.Title, ev.Start, rule.From, rule.To,
                organizer is null ? "" : $", inviting {string.Join(", ", rule.Invite)}");
            if (_opt.DryRun) continue;

            // The copy gets a new UID because iCloud rejects the same UID in two calendars while the original still exists.
            var newUid = Ics.MovedUid(ev.Uid, rule.To.ToString());
            var ics = Ics.PrepareMove(ev.RawIcs, newUid, organizer, rule.Invite);
            // Create first, delete second: if we crash in between the next run just overwrites the same copy and retries the delete.
            await targets.CreateAsync(rule.To, newUid, ics, ct);
            await targets.DeleteAsync(ev, ct);
        }
    }
}
