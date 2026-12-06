# Changelog

All notable changes to this project will be documented in this file. The format roughly follows [Keep a Changelog](https://keepachangelog.com/en/1.0.0/). Release dates use the Europe/Prague timezone (UTC+01:00 during winter).
## Unreleased

**Upgrade from v0.7.2 or v0.7.3 on SQLite only.** The first start splits the database into one file per user; the original stays as `logmyday.before-v0.8.0.db`. Back up the database file first and read [Data, Backup and Upgrade](docs/setup/data-and-backup.md).

### Added

  - **A database per user.** The configured file is now the platform database (accounts, API keys, settings), and each user's data is a file of its own, `users/<user id>.db`, next to it. A user's rows never leave their file, so one user's backup, restore or clear cannot reach another's data.
  - The first start on a v0.7.2 or v0.7.3 database splits it: it builds the new files aside, compares the row counts of every table, and only then puts them in place. On any failure the original stays untouched and the app does not start.
  - Before a migration changes a database that holds data, a copy goes into the `snapshots` folder; each database keeps the copies of its last two upgrades. The platform database and every user's database are migrated at startup; one failure stops the start and names the file.
  - **Default values for record fields.** On **Record types** (web and mobile) each field can have a default, entered as a value of that field. A new record's form starts with the defaults, also when completing a reminder or todo on the record type; the values can be changed or cleared before saving, and only saving stores them. A record that already exists, such as the day's record of a "once per day" type, shows only its own values. The API refuses a default that doesn't fit its field. MCP: `create_record_type` and `update_record_type` take `defaultValue` per field.
  - **Pre-filled values per reminder.** A reminder on a record type can pre-fill some of the record's fields: in the reminder form (web and mobile), **Pre-filled values** shows the record type's fields. Completing the reminder opens the record form with these values; a field the reminder leaves empty starts with its own default, and everything can still be changed before saving. A value is checked as a value of its field; when a record type changes so that a value no longer fits, the value is dropped and the event log says so. Changing the reminder's target drops them too. JSON backups carry them by field name. API: `recordDefaults` on reminders (left out keeps them, `[]` clears them). MCP: `create_reminder` and `update_reminder` take `recordDefaults`, and the reminder tools return them.
  - Backup → **Database File**: download your data as one SQLite file, and restore it into the same account later. A restore checks the file first (a LogMyDay user database, of this version or an older one, with this account's data only) and keeps the replaced database in the `snapshots` folder, the three newest per user. Also `GET /api/backup/database` and `POST /api/backup/database/restore`; an admin reaches any user's database with `GET /api/backup/database/{userId}` and `POST /api/backup/database/{userId}/restore`.
  - The JSON backups carry colour schemes: the schemes with their entries, and which scheme each tag and record field uses. An import creates the schemes you don't have yet, by name. Before, a restored tag lost its colours.
  - Tests: every class the web and mobile pages use must have a CSS rule in a stylesheet the page loads, and no class name may be built from pieces (`w-@size`), which Tailwind never sees whole. The check reads the stylesheet the Tailwind build writes and is skipped, with the reason, while it is missing or older than the pages. The classes that already did nothing are listed in `TailwindClassExceptions` as defects to fix: Bootstrap and Font Awesome classes neither app loads, Bootstrap Icons on the web, which doesn't load them, the tailwind-scrollbar plugin's classes, and v3's `bg-opacity-75`.
  - Tests (prototype): the Color Schemes page is rendered in tests with bUnit, a test-only package. Four tests check that each entry shows its type as the selected option, that switching between Exact and Range keeps the typed number, that saving an unchanged scheme sends back the entries it loaded, and that removing an entry removes that row only.
  - Tests: the Timeline Comparison page is rendered in tests with bUnit too. Four tests check that the reference row never offers Remove, and no row does at the minimum; that Remove removes the row it belongs to; that removing the last row while its data loads, and clicking it again, keeps the page working; and that Add stops at the row limit.
  - Backup → **Export Whole Installation**, for admins: a zip archive with the platform database and every user's database. Unpacked into an empty data folder, LogMyDay runs on it. Also `GET /api/backup/export/installation`. It replaces v0.7.2's single-file export (`GET /api/backup/export/sqlite`).
  - A default place for the database: without a connection string it is `data/logmyday.db` in the application's folder. A relative `Data Source` counts from the application's folder on every host, and the startup log names the file in use.
  - **Todos: search and filters**, on the web and on the phone. The search finds text in an open item's title or notes, ignoring case and accents, and runs on Enter or **Search**. **Start** shows the started items (the default), the ones not started yet, or all open ones; an item not started yet shows when it starts. **Due** narrows the list to overdue items, items due today, items due in the next 7 days, or items with no due date. On the phone a search looks in every list and names each result's list. Each browser and each phone remembers its own search and filters until **Clear**. Reordering is off while a search or filter is on.
  - Docker: `ALLOWED_HOSTS` in `.env` lists the host names the app answers to (default `*`). A request for another name is refused, so a forged `Host` header can't redirect the app's calls to its API or a password reset link. See "Allowed hosts" in [Docker Deployment](docs/setup/docker-deployment.md).
  - Reminders: today's notification can be moved to later today; tomorrow the reminder rings at its regular time again. The web reminder list shows the moved time ("Later 14:30") until then, and completing or skipping the reminder clears it. Also `POST /api/reminders/{id}/snooze` with the new time in UTC, and the MCP tool `snooze_reminder` (minutes from now, or a local time today).
  - Mobile: tapping a reminder notification opens a dialog for it: Done, Later today (+15 min to +2 h, or a time you pick), Skip for today, or Close. The notification has a Later button too, which moves it without opening the app; choose its delay in Settings → Reminders (15 min by default). Without a connection the phone still rings at the new time and sends it to the server later.
  - Users → **API keys**, for admins: every user's API keys with owner, name, prefix, access, dates and status, and a Revoke button, for when someone leaves or a key may have leaked. Active keys by default; **Show revoked and expired** adds the others. The token is never shown, only the prefix. Also `GET /api/users/api-keys` and `DELETE /api/users/{userId}/api-keys/{keyId}`, and the MCP tools `admin_list_api_keys` and `admin_revoke_api_key` (MCP schema version 1.1).
  - Activities, daily view (web and mobile): when the add or edit form is on another day than the page shows, it offers **Go to <day> after saving**, ticked by default. Saving then moves the page to that day, so you see what you saved; untick it to stay, for example while filling in several past days. On the web the page moves when the form closes, to the day of the last save; in the mobile app it follows each save.
  - **To-dos ring on the phone.** A to-do with a **Remind me at** time now rings on the phone at that time on each day it is open, from its start date until it is done (a recurring one while the day's or week's item is open), and the phone's to-do form has the field too. To-dos use their own Android notification channel, **To-dos**, so they can be lowered or silenced without touching medication reminders; tapping one opens Todos. The phone checks the to-do before showing it and arms the next day itself, and re-arms after a restart. The web's browser notifications are unchanged.

### Changed

  - Units, quantities and input types are each user's own; every user starts with the default set.
  - Deleting a user deletes their database file and their snapshots. Before, their rows stayed behind.
  - The migrations start again from one initial migration per kind of database. A database older than v0.7.2 is refused with a message to install v0.7.2 first.
  - **LogMyDay runs on SQLite only.** `Database:Provider` is optional and must be `Sqlite` if set. Docker uses `DB_PATH` and the `logmyday-data` volume instead of the SQL Server settings and secrets.
  - The local deployment (Cake, Web Deploy) keeps the `data` folder on the server, next to `DataProtection-Keys`.
  - On IIS, the published `web.config` raises request filtering's limit so that a database restore of up to 1 GB gets through; the restore endpoints allow 1 MB more than the file for the form around it. IIS refused uploads over 30,000,000 bytes by default, so an API restore of a larger file never reached LogMyDay.
  - **The first admin gets the email and password you set.** A new installation creates an administrator with the email in `Admin:Email` and the password in `Admin:InitialPassword`, at least 10 characters (in Docker, `ADMIN_EMAIL` in `.env` and the `admin_password` secret), and does not start without them. Before, the admin was `admin` with a fixed, publicly known password, and the sign-in page did not accept `admin` as an email. An installation that already has accounts ignores the settings; in Docker, create an empty `secrets/admin_password.txt` before upgrading.
  - **API keys on REST.** A read-only key only reads: any REST request that changes data answers 403. An admin's read-only key passes no admin endpoint. Another user's database file, the installation export and the admin clear accept the web session and Basic only, never a key.
  - **Docker sits behind an HTTPS proxy.** `docker-compose.yml` publishes port 9099 on `127.0.0.1` only and trusts the proxy's `X-Forwarded-Proto` and `X-Forwarded-For` (`ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`), so sign-in works behind a proxy that serves HTTPS, and the sign-in rate limit and lockout count each client's own address. A proxy on another computer needs the port published on all interfaces and a firewall that lets only the proxy reach it. See "HTTPS and the reverse proxy" in [Docker Deployment](docs/setup/docker-deployment.md).
  - Timeline Comparison and Colour Schemes (web): the rules for adding, removing and changing comparison rows, and for colour scheme entries (switching Exact and Range, the checks before saving, the Yes/No layout), moved out of the pages into helpers with tests. Both pages work as before.

### Removed

  - Shared ("global") option lists, from the API, the MCP tools and the pages. On the upgrade each user whose tags used a shared list gets a copy; a shared list nobody used goes to the first admin.
  - `POST /api/auth/register-first` and its page, `/register-first`. They worked only on an installation without accounts, and the first start always creates the first admin.
  - Web: the page layout's own quick-add activity form, which nothing opened, and its Ctrl+M shortcut, which did nothing. Ctrl+M is the browser's again, and a page no longer loads the tag list for that form. Activities are added with the Add button on Activities, Journal and Scan, as before.
  - **SQL Server support.** This version does not start on SQL Server: a configuration that still points at it stops the start and says how to move. **Before upgrading**, move the installation on v0.7.2 or v0.7.3: export the database (Backup → Export Whole Database), put the file where the app can write, set `Database:Provider` to `Sqlite` and `ConnectionStrings:DefaultConnection` to `Data Source=<path to the file>`, and restart. In Docker, put the file at `DB_PATH` on the `logmyday-data` volume and remove `DB_HOST`, `DB_NAME`, `DB_USER` and the `db_password` secret: while any of them is set and no SQLite database exists, the start stops. Migrations no longer come with SQL Server scripts.

### Fixed

  - Clearing your data removes everything you logged and set up: reminders, colour schemes, day locks and the event log stayed before, and the API and MCP clear also left todo lists. The units and input types stay.
  - Mobile: the AI link no longer stays missing from the bottom bar for a whole session when the first check of the AI assistant fails, as it did on the first launch after an install. The app asks again after 2, 5, 15, 30 and then every 60 seconds until the server answers. The failure and its cause go to the Event Log as `[mobile] AI link hidden: …`.
  - Mobile: **Add another** in the activity form keeps the tag and the date for the next entry, as on the web; only the value starts empty. Before, the next entry started with no tag and on the page's day. The add button always starts a new entry on the page's day, however the form was closed before.
  - An admin's clear and backup of another user's data (`DELETE /api/backup/clear`, the MCP tools `admin_clear_all_data` and `admin_export_backup`) work on that user's data.
  - A todo's start and due date save with a date alone, on the web and in the mobile app. Each has a date and a time field; a new date's time starts at the next full hour (06:34 → 07:00) and can be changed. Before, a date without a time was refused as an invalid value. The times only order the items: no notification fires at them.
  - A new installation starts on an empty SQLite file. Before, the oldest migrations failed on SQLite, so only databases created by older versions worked.
  - A page opened over plain HTTP, where the app has no HTTPS address to redirect to, answers 400 with a page saying that LogMyDay needs HTTPS and what a reverse proxy has to send. Before, the sign-in page answered 500 with an empty page.
  - Docker: the container writes its log to the console (`docker logs`) and to daily files on the `logmyday-logs` volume. Before, the image had no log settings and the container logged nothing, not even why a start failed. Any start whose configuration names no Serilog sinks, such as one without `appsettings.json`, now logs as `appsettings.json.dist` does.
  - The Docker image builds. The `Dockerfile` copied the sources into the wrong folder and left out the MCP project, so `docker compose up --build` failed.
  - Docker: the container's health check works. It called curl, which the image doesn't have, so the container always showed as unhealthy. Now bash asks `/health` over `/dev/tcp`, with no extra package.
  - A deleted user's web sign-in ends with their next request. Before, their cookie stayed valid for up to 30 days, and their next request created a new, empty database for them.
  - A changed or reset password ends the web sign-ins made with the old one; before, they went on for up to 30 days, and longer while they were used. Changing your own password on the Profile page keeps the browser you do it in signed in. Sign-ins from before this version end once.
  - A changed admin right applies from the next request. Before, a web sign-in kept the right it began with.
  - **Save & next day** in the activity form, on the web and in the mobile app, opens the next day's value for editing when the tag doesn't allow multiple values and that day already has one. Before, it always opened a new, empty entry: saving it was refused, or for a number it was added to the existing value, which the form never showed. After editing an activity it also goes on to the next day; before, it closed the form. A refused Save & next day no longer makes the next plain Save move on as well. `GET /api/activities/check-duplicate` also returns `existingActivityId`.
  - **Logout ends every web sign-in of the account.** It deletes the browser's sign-in cookie, and other browsers, pages still open in other tabs and copied cookies are refused from their next request. Before, the browser kept its cookie, opening the app again needed no password, and a copied cookie stayed valid for up to 30 days. The mobile app, the CLI and API keys stay signed in; a logout with Basic auth (the CLI) ends no web sign-in.
  - An admin can't remove their own admin right; another admin can. Before, the only admin could leave the installation without one.
  - Changing your own password needs the current one, an admin's too. Before, an admin's open session was enough to change the admin's password.
  - Docker: rebuilding or recreating the container keeps everyone signed in. Its Data Protection keys are now on a volume of their own, `logmyday-keys`. Before, they stayed inside the container, and every `docker compose up --build` made new ones: everyone had to sign in again, and the AI key stored on Settings couldn't be decrypted. The first upgrade from v0.7.2 or v0.7.3 still signs everyone out once, unless you copy the old keys over (see [Docker Deployment](docs/setup/docker-deployment.md#data-protection-keys)).
  - An AI key stored on Settings that can't be decrypted, because the server's data protection keys changed, is ignored: the assistant uses the configured key (the `ai_api_key` secret in Docker), and Settings → AI and the log say to enter the key again. Before, the encrypted text was sent to the AI provider as the key, overriding the secret, and the log called it a plain-text key. Saving the AI settings without a new key now leaves the stored key as it is: before, it stored the key in use again, which turned an unreadable key into a lasting wrong one and copied the secret into the settings.
  - The sign-in page shows only its own messages. Before, a link could put any text in its error box.
  - The local deployment (Cake, Web Deploy) keeps the `Logs` folder at the root of the site on the server. Before, every deployment deleted the server's log files.
  - The web app's reminder and todo panels take "today" from your time zone. Before, on a server in another time zone (such as a container in UTC), they showed the server's day as today near midnight, and a completion then counted for the server's day. The Scan page's new activity and the new items' "monitor from" date also use your day.
  - Reports and Charts end their date ranges on your today, in your time zone: the default month of both exports, the Last Month / Quarter / Year presets, a cleared date picker, and the Charts' last 30, 90 and 365 days. Before, they ended on the server's day.
  - The Backup page's Danger Zone buttons read **Clear My Data** and **Delete My Data**. Before, they read "Clear All Data" and "Delete All Data", though only your own data is cleared.
  - On the web, completing a reminder or todo through its record form opens the form on your current time, in your time zone. Before, near midnight on a server in another time zone, it opened on the server's clock, another day than the panel's; once its time was edited, the record landed on that day and the completion was refused.
  - Web, Todos: the drag grip on each item and the check and x icons of the reminder's Yes/No dialog show. They were Bootstrap Icons, which the web app doesn't load; they now use the app's own icons. The activity form's backdrop lets the page show through again (grey at 75 %) instead of covering it solid grey.
  - Pages still written with Bootstrap or Font Awesome classes, which neither app loads, use Tailwind: web Settings, and on the phone Users, Diagnostics and Scan Mappings, and the breathing tool. Their layout, spacing, hint text, spinners and icons show as intended; on the phone, Users shows the user cards only, not the desktop table as well. Scan Mappings' **Add** and **Edit** open their dialog: it was hidden by a rule meant for unconverted Bootstrap dialogs, so it never showed.
  - The last Bootstrap classes are gone from the pages: the text fields and checkboxes of web Settings and of the phone's Users page, the phone's date fields, and the page margins of Settings, Users, Diagnostics and the breathing tool use the app's own classes and look as before. The Error page's heading is red, as it was meant to be. A test refuses Bootstrap class names, which the class check misses when app.css still mentions them.

## v0.7.3 — 2026‑11‑26

### Fixed

  - With several people signed in, a page could show another user's data: its calls to the API could carry the other user's sign-in cookie after the page lost its connection, or after the other user's cookie was renewed. Each page now has its own.

## v0.7.2 — 2026‑11‑20

### Fixed

  - The Backup page's **Danger Zone** clears only your own data. Before, it deleted the data of every user on the installation, together with the shared input types and patterns. The warning and the confirmation now say what is deleted and that other users' data stays.
  - The version in the navigation menu shows the app's real version; it had stayed at 0.7.0.

### Removed

  - The GitHub Actions deployment that ran on every tag. It built without the server's configuration and deleted `appsettings.json` on the hosting, so the site failed to start. Deployment runs locally with the Cake build (`build/README.md`).

## v0.7.1 — 2026‑11‑20

### Fixed

  - A tag a trigger reminds you to log can no longer become the computed tag of a rule, also not through a backup import. Completing or skipping that trigger's reminders failed with a server error. A trigger whose tag is already computed sets no reminder and says so in the Event Log.
  - A tag or record field that a rule, check or trigger uses keeps its type and option list; changing either is refused with the name of the relation, as deleting the tag is. Before, the change went through and the relation stopped working without a word. The tag edit pages on the web and mobile show the reason.
  - Completing a reminder or todo item whose value set a trigger's reminder now reports it like any other save: the save notice on the web and mobile, `reminders` in the REST and MCP (`complete_reminder`, `complete_todo_item`) results, and the phone arms the alarm at once.
  - Completing a reminder or todo item with a record no longer fails around midnight when the app runs in another time zone than the user (for example a web server in UTC). Today's completion now uses the same moment as the record form's default time instead of noon of the app's date.

## v0.7.0 — 2026‑11‑17

### Added

  - MCP server: LogMyDay now speaks the Model Context Protocol at `/mcp`, so AI agents such as Claude Code can work with your data — tools covering logging (`log_value` resolves a tag by name and encodes the value for its input type), tags and reference data, reminders, todo lists, day locks, scan mappings, a server-side `get_activity_summary` (totals, streaks, day/week/month buckets), event log, backup, Excel export, profile and admin; `logmyday://` resources; and three prompts (`daily_review`, `weekly_summary`, `log_by_conversation`). Destructive tools require a confirmation sentinel and report their impact first; every write is recorded in the Event Log under the new **MCP agent** type. See `docs/features/mcp.md`.
  - API keys: create read-only or read-write keys with optional expiry on the Profile page; the token is shown once, keys can be revoked, and they authenticate the MCP endpoint only. Keyed requests get their own rate-limit bucket (120/min per key).
  - Insights → Timeline Comparison: a new web view that lays two to five tags out as horizontal timeline rows over the same day columns. The first row is the reference; later rows either follow its dates or sit at a day offset from them, so relationships like coffee today against sleep the following night, or this year against the same period last year, can be read off directly. Each row picks its own aggregation (first value, sum, average, count, maximum), the visible period is 7/14/30/90 days with day, week, month, year and whole-period navigation, and cells reuse the existing tag color schemes.
  - Color Schemes: define reusable named schemes that map rating, score, percentage and integer values (exact values or ranges) to colors, assign one per tag, and see them applied across Activities, the Insights Calendar and Linear Calendar, and the shared rating displays. Ships direction-aware default colors out of the box (stars and percentage higher = better; scores lower = better) with per-tag overrides. A Yes/No scheme colors yes/no tags on every surface.
  - Tag Activity Relations, rules (Tags → Rules, web and mobile): a computed tag gets its daily value from other tags — a weighted sum (with negative factors), the average, minimum, maximum or count of the day's entries, a fixed value on days a tag is logged, or a value chosen by ordered conditions. Values follow every save, past days are filled through a recompute with a preview, computed values are marked and read-only everywhere (Activities, Calendar, Charts, Statistics, Excel, CLI, MCP), rules travel in backups and are recomputed after a restore, and MCP gets `list_tag_rules` / `get_tag_rule`.
  - Tag Activity Relations, checks: "If A …, then B …" checks on the same day, with the shortcuts **Not on the same day** and **Requires**. The **Rule review** (web and mobile) lists the days that break them. A **Warn** check also warns right after a save that breaks it: a notice on the web and mobile, and `warnings` in the REST, MCP (`log_value`, `create_activity`, `update_activity`, `log_record`, `update_record`) and CLI results. The value is saved anyway. MCP: `list_tag_checks`, `get_tag_check`, `review_tag_checks`.
  - Tag Activity Relations, triggers: logging a tag (or a value condition on it, e.g. "Alcohol is yes") sets a one-day reminder to log another tag or record type, a set time after the entry or at a time of day (that day or the next). The reminder is withdrawn when the condition stops holding and closes itself when the prompted tag is logged. The save notice says what was set and when; the phone arms the alarm right after its own save; save results over REST, MCP and the CLI carry `reminders`. MCP: `list_tag_triggers`, `get_tag_trigger`.
  - Records: one measurement made of several values at one moment (e.g. blood pressure). Record types with up to 20 fields, logged and shown as one entry on the web and mobile (Add activity, Quick, Activities, Journal), completion targets for reminders and todos (completing opens the record form), one Excel sheet per record type, MCP record tools and CLI output. Fields stay ordinary tags for charts, insights and rules.

### Changed

  - Mobile reminders: a reminder outside its monitoring window is no longer armed; the fire-time check shows the reminder's current text and works after a cold start, so reminders completed on the web stay silent. **Mark Done** in a notification opens the value dialog when the reminder needs a value, instead of logging an empty entry.
  - Activity edits enforce the tag's limits and the period total like new entries; the minimum value is enforced; edits and deletes are written to the Event Log; reminder skips no longer add repeated zero rows; adding to an existing value no longer depends on the server's culture.
  - Activity times are stored in the user's local time everywhere, including reminder and todo auto-logs; day locks use the stored local date.
  - Mobile Basic-auth requests reuse a recent password verification instead of running the full password hash on every request.
  - Mobile diagnostics recording is opt-in for admins (Diagnostics page).
  - Rate limiting is partitioned per user, and per key for API keys.

### Fixed

  - An activity, day lock, reminder or todo list can no longer reference another user's tag.
  - A request for an id that does not exist returns 404 instead of 500.
  - Journal edits no longer shift the time by the time-zone offset.

### Database

  - New migrations: `AddColorSchemes`, `AddApiKeys`, `AddTagRules`, `AddTagRuleTemplates`, `AddRecords`, `AddTagChecks`, `AddTagTriggers`. SQLite migrates on start; SQL Server needs the matching scripts from the wiki (`migrations/`), run in date order before deploying; each skips itself when already applied.

## v0.6.0 — 2026‑07‑08

### Added

  - Todo Lists v1 with per-list reminders
  - Reminders: boolean toggle for required tags, inline star/score pickers (numbered circles for score), per-day reminder state, background notifications with tap-to-reminder navigation and fulfilled-tag suppression
  - Event Log audit system with per-user event tracking, plus download, delete, filtering, sorting, and category/type filter by message prefix
  - `lmd` CLI tool
  - AI assistant in the mobile app with shared quick questions and markdown rendering
  - Full-width layout toggle next to the theme switcher
  - Quick-buttons navigation with smart visibility and a tag description field

### Changed

  - Upgraded Tailwind CSS from v3 to v4
  - Native WebView interop replacing browser JS interop paths
  - Security and logging hardening
  - Backup now applies streak compression to backup activities
  - Reminder scheduling arms the next occurrence and uses `setAlarmClock` so morning alarms fire; monitoring uses a date-range window
  - Quiet client-side SignalR circuit reconnect; raised the circuit receive-message cap

### Fixed

  - Event Log date filter now covers whole local days converted to UTC
  - Zero/empty activities are no longer logged
  - Mobile error handling and database provider guards
  - Layout constraints restored on nav and error UI; markdown helper in Assistant; wide-layout override for Tailwind v4 breakpoint class names
  - Resolved high-severity npm vulnerabilities in `src/ui`

## v0.5.0 — 2026‑03‑21

### Added

  - Barcode and QR code scanning
  - Tag groups
  - SQLite database support alongside SQL Server
  - Day navigation and save-and-next-day in activity modals

### Changed

  - Server URL is auto-detected; removed hardcoded `Api:BaseAddress` and password-reset URL
  - Optimized data loading performance

## v0.4.0 — 2026‑02‑24

### Added

  - AI integration

### Changed

  - v0.4.0 audit refactoring improvements

### Fixed

  - Separate tag selections for Excel and HTML reports
  - HTML reports now include all data

## v0.3.0 — 2026‑01‑31

### Added

  - Reports page with dedicated UI for data export features (Excel, CSV, backup)
  - Charts page with interactive line charts for visualizing numeric tag data over time
  - Multi-tag chart comparison for analyzing multiple metrics simultaneously
  - Per-tag chart type selection for customized visualizations
  - Correlation insights for discovering relationships between different tags
  - Integration test infrastructure with CustomWebApplicationFactory for ExportService testing
  - New icons for Excel export functionality

### Changed

  - Build system updated to run integration tests separately from unit tests
  - Excel export and backup UI refactored for improved user experience
## v0.2.0 — 2026‑01‑13

### Added

  - InputType editable flags (`IsRangeEditable`, `IsMinimumEditable`, `IsMaximumEditable`, `IsStepEditable`, `IsRepeatableEditable`) to control tag field editability in UI
  - InputType descriptions for better UI hints
  - Three new InputTypes: Rating 1-5, Rating 1-10, Percentage
  - Insights page for activity analytics
  - Journal page for daily activity overview
  - Statistics page for numeric tag analysis
  - New Icon component in LogMyDay.UI
  - InputTypeIds constants and InputTypeDefaults helper classes

### Fixed

  - Empty migration file (20260106191926_AddInputTypeEditableFlags) now contains proper schema changes
  - Excel export now properly filters by user ID
  - Backup.razor `GetAvailableTags` now passes required userId parameter

### Changed

  - TagCreate and TagEdit pages updated to respect InputType editable flags
  - DataSeeder extended with new InputTypes and editable flag values

## v0.1.0 — 2025‑11‑28

### Added

  - Initial public version