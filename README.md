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

The Green is `aarch64`. Build the image for it on your PC and push it to a registry, then install it as a local add-on:

```bash
docker buildx build --platform linux/arm64 -t ghcr.io/<you>/calsync-aarch64:0.1.0 --push .
```
1. Copy `homeassistant/calsync/` to `/addons/calsync/` on the HA host (Samba or SSH add-on), set the `image:` in `config.yaml`
   (keep `{arch}`), and make sure the image name/tag matches `version`. Make the registry package public or log in.
2. Settings -> Add-ons -> Add-on store -> ⋮ -> Check for updates -> *Local add-ons* -> CalSync -> Install.
3. Put your config at `addon_configs/local_calsync/calsync.json` on the HA host (see `calsync.example.json`), start the add-on, watch the Log tab.

Changing rules or accounts only needs an edit of `calsync.json` and a restart of the add-on. Rebuild the image only when the code changes (including rules written in `SyncRules.cs`).

## Tests
```bash
dotnet test                                    # unit tests (fakes, no network)
# plus a real CalDAV round trip against e.g. a local Radicale with auth disabled:
CALSYNC_TEST_CALDAV_URL=http://localhost:5232/ dotnet test
```
