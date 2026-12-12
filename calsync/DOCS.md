# CalSync

Replicates Google Calendar events to iCloud calendars and moves iCloud events between calendars, based on rules in a config file.

## Configuration

The add-on has no options in this UI. Everything (accounts, secrets, rules) is in one file:

**`calsync.json` in the add-on's config folder.**

1. Start the add-on once. The log says where it looks for the file and that it does not exist yet.
2. With the *Samba share* or *Advanced SSH* add-on, open the `addon_configs` share/folder. The folder for this add-on is named `<something>_calsync`.
3. Create `calsync.json` there. Start from [`calsync.example.json`](https://github.com/SzymonPobiega/CalendarSync/blob/main/calsync.example.json)
   and follow the [setup guide](https://github.com/SzymonPobiega/CalendarSync/blob/main/docs/SETUP.md)
   (Google OAuth client and refresh tokens, iCloud app-specific password, rules).
4. Keep `"DryRun": true` first and read the log (it lists what would be created, updated, deleted or moved). Then set it to `false`.
5. Restart the add-on after every change of the file.

Google refresh tokens are obtained once on a computer with a browser (`CalSync auth <account>`), not on Home Assistant.
