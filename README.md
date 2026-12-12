# CalSync

Self-hosted calendar sync for a Home Assistant Green (or any Docker host). .NET 10, no database, no state.

* **Replication** (Google -> iCloud): copies events of the next 7 days as *one-off* events with a hard-coded title.
  Skips all-day, out-of-office, focus-time, declined, cancelled and not-yet-answered (neither accepted nor declined) events and anything whose title matches your filter.
  Every run diffs "what should exist" against "what exists" and creates / updates / deletes only the events it created
  itself (marked with `X-CALSYNC-RULE`, deterministic UID), so it is idempotent and stays correct as sources change.
* **Move rules** (CalDAV -> CalDAV): events matching a predicate are moved to another calendar and, optionally, invitations are sent.
* Rules are defined in the config file (`Replication` / `Moves` in `calsync.json`, no rebuild needed); rules needing arbitrary logic can be written in C# in [`src/CalSync/Rules/SyncRules.cs`](src/CalSync/Rules/SyncRules.cs).

## Code map

| Path | What |
|---|---|
| `Rules/` | `ReplicationRule`, `MoveRule`, filters, `RuleLoader` (config -> rules), optional code rules (`SyncRules.cs`) |
| `Engine/ReplicationPlanner.cs` | Pure diff logic (no I/O) |
| `Engine/SyncEngine.cs` | Runs rules, applies plans, dry-run, failure isolation |
| `Engine/Ics.cs` | Build / parse / patch iCalendar text (Ical.Net for parsing) |
| `Google/` | Google Calendar API source + one-off OAuth helper |
| `CalDav/` | Small CalDAV client (iCloud, Radicale, Nextcloud) |

Safety properties: if reading Google or the target fails, nothing is deleted; a failing rule does not stop other rules;
events not created by a rule are never modified by replication; moves are create-then-delete so a crash can't lose an event.

## Setup

Step-by-step instructions (Google Cloud console, OAuth consent screen, refresh tokens, iCloud app password, config, dry run):
**[docs/SETUP.md](docs/SETUP.md)**.

Commands: `run` (default, loops), `once`, `auth <google-account>`, `calendars`, `purge <rule>` (deletes the events a rule created).

## Home Assistant Green

CalSync is an add-on repository, so it installs from the add-on store by URL.

1. Settings -> Add-ons -> **Add-on store** -> ⋮ (top right) -> **Repositories** -> paste
   `https://github.com/SzymonPobiega/CalendarSync` -> Add.
2. Find **CalSync** in the store (reload the page if needed), **Install**, but do not start it yet.
3. Create the config file `calsync.json` in the add-on's config folder (`addon_configs/<something>_calsync/`, visible through
   the *Samba share* or *Advanced SSH* add-on). Start from `calsync.example.json`, see [docs/SETUP.md](docs/SETUP.md). Keep `"DryRun": true`.
4. Start the add-on and read the **Log** tab. When it looks right, set `"DryRun": false` and restart.

Changing rules or accounts later: edit `calsync.json`, restart the add-on.

### Publishing a new version (maintainer)
The add-on uses pre-built images `ghcr.io/szymonpobiega/calsync-{aarch64,amd64}:<version>`, built by
a GitHub Actions workflow when code changes are pushed to `main`. The workflow file is kept in
[`docs/addon-image.workflow.yml`](docs/addon-image.workflow.yml); **one-time:** copy it to `.github/workflows/addon-image.yml` and push
(`mkdir -p .github/workflows && cp docs/addon-image.workflow.yml .github/workflows/addon-image.yml`).
For a release, bump `version` in `calsync/config.yaml` in the same commit; Home Assistant then offers the update
(once the workflow has finished). One-time: after the first workflow run, open the package on GitHub
(profile -> Packages -> `calsync-aarch64` and `calsync-amd64` -> Package settings) and set the visibility to **Public**,
otherwise Home Assistant cannot pull the image. The repository itself must be public too for the store to read it.

## Tests
```bash
dotnet test                                    # unit tests (fakes, no network)
# plus a real CalDAV round trip against e.g. a local Radicale with auth disabled:
CALSYNC_TEST_CALDAV_URL=http://localhost:5232/ dotnet test
```
