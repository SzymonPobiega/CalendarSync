# Setup guide

You need to do four things once: create a Google OAuth client, get a refresh token per Google account,
create an iCloud app-specific password, and write a config file. Allow about 30 minutes.

Prerequisite for the token step: a computer with a web browser and the [.NET 10 SDK](https://dotnet.microsoft.com/download),
with this repo cloned. (The Home Assistant Green is *not* needed for this step.)

---

## 1. Google: create an OAuth client

Why: Google only lets an app read calendars if the app is registered with Google. OneCal registered theirs once for all
their users; for a self-hosted tool you register your own. It is free and you do it once for all your Google accounts
(personal and company can share one client).

Google moves these screens around from time to time. The names below are what the console currently uses;
if something looks different, the search bar at the top of the console finds any of them by name.

### 1.1 Create a project
1. Open <https://console.cloud.google.com/> and sign in with your **personal** Google account (it owns the project; it does not have to be the account whose calendar you sync).
2. Accept the terms if asked.
3. Click the **project picker** at the top left (next to the "Google Cloud" logo) -> **New project**.
4. Name: `CalSync`. Leave organisation/location as is -> **Create**. Wait a few seconds, then make sure `CalSync` is the selected project in the picker.

### 1.2 Enable the Calendar API
1. Menu **☰** (top left) -> **APIs & Services** -> **Library**.
2. Search `Google Calendar API` -> click it -> **Enable**.

### 1.3 Configure the consent screen ("Google Auth Platform")
This is the "OAuth consent screen". Open it via menu **☰ -> APIs & Services -> OAuth consent screen**
(or type `OAuth consent screen` / `Google Auth Platform` into the search bar). In newer consoles this opens the
**Google Auth Platform** page with the tabs *Overview, Branding, Audience, Clients, Data Access*.

1. If you see a **Get started** button, click it and fill in:
   - **App name:** `CalSync`; **User support email:** your address -> Next
   - **Audience:** **External** -> Next
   - **Contact information:** your address -> Next
   - Tick the policy agreement -> **Continue** -> **Create**.
   (Older consoles show a wizard with the same questions: choose user type **External**, then *Save and continue* through the screens.)
2. Tab **Data Access** -> **Add or remove scopes** -> tick `.../auth/calendar.readonly` ("See and download any calendar you can access using your Google Calendar"; if it isn't listed, paste `https://www.googleapis.com/auth/calendar.readonly` into the manual box) -> **Update** -> **Save**.
3. Tab **Audience**:
   - Under **Test users** -> **Add users** -> add **every Google account you want to sync** (personal and work address).
   - Click **Publish app** -> **Confirm** so the status becomes **In production**.
     This matters: while the status is *Testing*, Google expires refresh tokens after **7 days** and CalSync would silently stop.
     "In production" without verification is fine for private use: you just get an "unverified app" warning when you sign in (step 2).

### 1.4 Create the OAuth client
1. Tab **Clients** (or **☰ -> APIs & Services -> Credentials -> + Create credentials -> OAuth client ID**).
2. **Application type: Desktop app** (important - other types fail with `redirect_uri_mismatch`). Name: `CalSync` -> **Create**.
3. A dialog shows the **Client ID** and **Client secret**. Copy both (you can also download the JSON; the secret can be shown again later on the client's page).

---

## 2. Write the config file

```bash
cp calsync.example.json calsync.json      # calsync.json is git-ignored
```
Fill in `ClientId` / `ClientSecret` for each Google account entry (the same values for both accounts if you use one client),
and the iCloud section (step 4). The account names (`personal`, `work`, `icloud`) are the names you use in the rules (`Source`, `Target`, `From`, `To`).
Leave `RefreshToken` empty for now.

All commands below use the absolute path of the file:

```bash
export CALSYNC_CONFIG_FILE="$PWD/calsync.json"      # PowerShell: $env:CALSYNC_CONFIG_FILE = "$PWD\calsync.json"
```

## 3. Get a refresh token per Google account

```bash
dotnet run --project src/CalSync -- auth personal
```
1. It prints a long `https://accounts.google.com/...` URL. Open it in your browser (the browser must run on the same computer, because Google redirects back to `http://127.0.0.1:8765/`).
2. Sign in with the account that belongs to the config entry (`personal`).
3. Warning **"Google hasn't verified this app"** is expected: click **Advanced** -> **Go to CalSync (unsafe)** (it is your own app).
4. Tick the calendar permission -> **Continue**. The browser shows "Done".
5. The terminal prints the refresh token. Paste it into `calsync.json` as `RefreshToken`.

Repeat with `auth work` (sign in with the company account). Then check:
```bash
dotnet run --project src/CalSync -- calendars
```
This lists the calendar ids per Google account (`primary` is the main calendar) and the calendar names in iCloud.

### Company account problems
| Message | Meaning / fix |
|---|---|
| `Error 400: admin_policy_enforced` or "app blocked by your administrator" | Your Workspace admin restricts third-party apps. Ask them to trust your client ID (Admin console -> Security -> API controls -> App access control), or use a different method for that calendar. |
| `Access blocked: CalSync has not completed the Google verification process` | The account is not a *Test user* (step 1.3.3) - add it. |
| `redirect_uri_mismatch` | The client is not of type *Desktop app* (step 1.4). |
| No refresh token printed | You authorised before without offline access. Go to <https://myaccount.google.com/permissions>, remove CalSync, run `auth` again. |
| Works for a week, then `invalid_grant` | The app is still in *Testing* (step 1.3.3, publish it), then re-run `auth`. |
| Port 8765 in use | Stop whatever uses it and retry. |

---

## 4. iCloud

1. Two-factor authentication must be on for your Apple ID.
2. Go to <https://appleid.apple.com> -> sign in -> **Sign-In and Security** -> **App-Specific Passwords** -> **+** -> name it `CalSync` -> copy the generated password (`xxxx-xxxx-xxxx-xxxx`).
3. In `calsync.json`:
   - `Username`: your Apple ID e-mail
   - `Password`: the app-specific password (NOT your Apple ID password)
   - `Email`: the address invitations should come from (usually the same Apple ID e-mail)
4. Calendar names in the rules (`"Home"`, `"Family"`) are the names shown in the Calendar app; `calendars` prints the exact spelling.
   Create the target calendars in the Calendar app first if they don't exist.

If your Apple ID is not an e-mail address, or you use a different CalDAV server, change `Url`.

---

## 5. Rules and dry run

1. Define the rules in `calsync.json` under `Replication` and `Moves` (see `calsync.example.json`; comments are allowed).
   Calendars are written `"account/calendar"`: the account name from your config, then the Google calendar id (`primary`, or the address
   shown by `calendars`) or the exact iCloud calendar name. Changing rules needs no rebuild: edit the file, restart.

   | Replication rule field | Meaning |
   |---|---|
   | `Name` | Unique. It marks the events the rule creates, so don't rename it later or the old copies become "foreign". |
   | `Source`, `Target` | Google calendar -> iCloud calendar |
   | `Title` | Title of every copy |
   | `ExcludeTitleContains` | Don't replicate if the title contains any of these (case-insensitive) |
   | `IncludeUnanswered` | Default `false`: invitations you neither accepted nor declined are skipped |
   | `SkipIfSameTimeExists` | Don't duplicate entries another tool already created (see below) |

   All-day, out-of-office, focus-time, declined and cancelled events are always skipped.

   | Move rule field | Meaning |
   |---|---|
   | `Name` | Unique |
   | `From`, `To` | iCloud calendar -> iCloud calendar |
   | `TitleContainsAny` | Move events whose title contains any of these as a **whole word** (case-insensitive): `Ala` matches "ala", "Ala's recital", "(Ala)" but not "Pala" or "Alana". List each inflected form you need (e.g. `Ala`, `Alicja`, `Ali`). |
   | `Invite` | E-mail addresses to invite (needs `Email` on the CalDAV account) |

   Anything more exotic (arbitrary conditions) can still be written as C# in `src/CalSync/Rules/SyncRules.cs`; those rules are
   combined with the ones from the config file, and names must stay unique across both. At startup the rules are validated and
   mistakes (unknown account, bad calendar format, duplicate name) are reported together with a clear message.
2. Keep `"DryRun": true` in the config and run one pass:
   ```bash
   dotnet run --project src/CalSync -- once
   ```
   The log shows what would be created/updated/deleted and which events would be moved/invited. Nothing is written.
3. Set `"DryRun": false`, run `once` again, and check the iCloud calendar on your phone.
   Test the invitation with a throwaway event first, because iCloud's invitation behaviour is the least predictable part.

### Migrating from OneCal (or another sync tool)
Pause the OneCal sync (don't delete its entries yet) and set `"SkipIfSameTimeExists": true` on the replication rule.
CalSync never modifies or deletes events it didn't create, and with this option it also won't add a copy where an event with
exactly the same start, end and title (case-insensitive) already exists in the target calendar. Check the log line `skipped N (same time already exists)`.
Later, delete OneCal's entries when you're ready; CalSync fills in the gaps on its next run.
The title is compared with the rule's `TargetTitle`, so with two source calendars replicated as "Spotkanie Szymon" and "Spotkanie Monika"
into the same Apple calendar, each rule only recognises its own entries and a same-time entry with the other title doesn't suppress anything.
Make sure `TargetTitle` is spelled exactly like the titles OneCal produces.
Recurring events on the target (OneCal copies recurring meetings as recurring) are expanded, so every occurrence in the window is compared.
Limit: a hand-made event with the same time and title also suppresses a copy.

## 6. Home Assistant Green

Install the add-on from the store by repository URL (see the README, section "Home Assistant Green").
The config file goes into the add-on's config folder: with the *Samba share* add-on enabled it is the folder
`addon_configs/<something>_calsync/` (the prefix is generated; the add-on log prints the exact path it looks for), file name `calsync.json`.
Because accounts *and rules* live in that file, changing a rule is: edit `calsync.json`, restart the add-on. No rebuild.
