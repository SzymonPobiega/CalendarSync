# CalSync

Self-hosted calendar sync for a Home Assistant Green (or any Docker host). .NET 10, no database, no state.

* **Replication** (Google -> iCloud): copies events of the next 7 days as *one-off* events with a hard-coded title.
  Skips all-day, out-of-office, focus-time, declined and cancelled events and anything whose title matches your filter.
  Every run diffs "what should exist" against "what exists" and creates / updates / deletes only the events it created
  itself (marked with `X-CALSYNC-RULE`, deterministic UID), so it is idempotent and stays correct as sources change.
* **Move rules** (CalDAV -> CalDAV): events matching a predicate are moved to another calendar and, optionally, invitations are sent.
* Rules are plain C# in [`src/CalSync/Rules/SyncRules.cs`](src/CalSync/Rules/SyncRules.cs).

## Code map

| Path | What |
|---|---|
| `Rules/` | `ReplicationRule`, `MoveRule`, filters, **your rules** (`SyncRules.cs`) |
| `Engine/ReplicationPlanner.cs` | Pure diff logic (no I/O) |
| `Engine/SyncEngine.cs` | Runs rules, applies plans, dry-run, failure isolation |
| `Engine/Ics.cs` | Build / parse / patch iCalendar text (Ical.Net for parsing) |
| `Google/` | Google Calendar API source + one-off OAuth helper |
| `CalDav/` | Small CalDAV client (iCloud, Radicale, Nextcloud) |

Safety properties: if reading Google or the target fails, nothing is deleted; a failing rule does not stop other rules;
events not created by a rule are never modified by replication; moves are create-then-delete so a crash can't lose an event.

## Setup

### 1. Google (once per Google account)
1. <https://console.cloud.google.com> -> new project -> enable **Google Calendar API**.
2. OAuth consent screen -> User type *External* -> add your account(s) as test users, then **Publish app** ("In production").
   While in *Testing* status Google expires refresh tokens after 7 days. Unverified apps are fine for personal use (you click through a warning once).
3. Credentials -> *OAuth client ID* -> type **Desktop app**. Put ClientId/ClientSecret into the config (see `calsync.example.json`).
4. On a machine with a browser: `dotnet run --project src/CalSync -- auth personal` and sign in; paste the printed refresh token into the config. Repeat for `work`.

**Company account:** Workspace admins can block third-party OAuth apps. If sign-in is refused with "access blocked / admin policy",
you need the admin to allow your client ID (and check that your company's policy allows copying calendar data at all).
Only the scope `calendar.readonly` is requested; the company calendar is never written to.

### 2. iCloud
Create an **app-specific password** at <https://appleid.apple.com> (Sign-In and Security). Use your Apple ID as `Username`
and `Email` (used as ORGANIZER for invitations). Calendar names in rules are the display names shown in the Calendar app.

### 3. Rules
Edit `SyncRules.cs`. List what is available: `dotnet run --project src/CalSync -- calendars`.

### 4. Try it
Keep `"DryRun": true`, run `dotnet run --project src/CalSync -- once`, check the log, then set it to `false`.

Commands: `run` (default, loops), `once`, `auth <google-account>`, `calendars`.

## Home Assistant Green

The Green is `aarch64`. Build the image for it on your PC and push it to a registry, then install it as a local add-on:

```bash
docker buildx build --platform linux/arm64 -t ghcr.io/<you>/calsync-aarch64:0.1.0 --push .
```
1. Copy `homeassistant/calsync/` to `/addons/calsync/` on the HA host (Samba or SSH add-on), set the `image:` in `config.yaml`
   (keep `{arch}`), and make sure the image name/tag matches `version`. Make the registry package public or log in.
2. Settings -> Add-ons -> Add-on store -> ⋮ -> Check for updates -> *Local add-ons* -> CalSync -> Install.
3. Put your config at `/addon_configs/<id>_calsync/calsync.json` (see `calsync.example.json`), start the add-on, watch the Log tab.

Whenever you change rules: rebuild, push, bump `version`, update the add-on.

## Tests
```bash
dotnet test                                    # unit tests (fakes, no network)
# plus a real CalDAV round trip against e.g. a local Radicale with auth disabled:
CALSYNC_TEST_CALDAV_URL=http://localhost:5232/ dotnet test
```
