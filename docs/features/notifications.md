---
layout: default
title: Notifications
parent: Features
nav_order: 3
---

# Notifications

LogMyDay keeps you on schedule with reminders that surface required tags and deliver gentle nudges when something slips. Whether you prefer checking the dashboard or receiving Android notifications, the system adapts to your routine.

## Daily reminders on the web

- The Home page always shows what is left for the selected day. Required tags are listed with buttons to fill them quickly.
- When you switch dates, the list updates instantly so you can backfill past days or plan ahead.
- Each reminder includes shortcuts to use a default value or open the full add-activity modal for more detail.

## Notifications on Android

- After you sign in, the mobile app quietly checks for required tags that are still empty and posts a notification if anything needs attention.
- Tapping the notification opens the exact tag ready to fill in. No digging around the app to find the right page.
- You can configure how often the app checks, set quiet hours, and limit how many reminders you want per day.

## Later today

- A reminder's notification can be moved to a later time today. Tomorrow the reminder rings at its regular time again.
- On Android, tapping a reminder notification opens a dialog for it: **Done** (as the notification's Mark Done), **Later today** (+15 min, +30 min, +1 h, +2 h or a time you pick), **Skip for today**, or **Close**. A reminder done or skipped in the meantime, on the web for example, says so.
- The notification also has a **Later** button that moves it without opening the app. Choose how far it moves the reminder in Settings → Reminders → Later on the notification (15 min, 30 min, 1 h or 2 h; 15 min by default). Its label shows the delay, and it isn't offered when that delay would pass midnight.
- The phone re-arms the alarm at once. If it can't reach the server then, it keeps the new time and sends it when you next open Reminders.
- A phone whose alarm rings for a reminder moved elsewhere (on another phone, with MCP or the API) waits for the new time instead.
- While it waits, the web reminder list shows the moved time, for example "Later 14:30", in place of the regular time.
- Completing or skipping the reminder clears it. Moving it again replaces the time.
- API: `POST /api/reminders/{id}/snooze` with `{ "until": "<UTC date-time>" }`. It answers `400` when the time isn't later today or the reminder has no notification time, and `409` when the reminder is already done or skipped today. `GET /api/reminders` reports the pending time as `snoozedUntil` (UTC).
- MCP: `snooze_reminder` takes `minutes` from now or `until`, a local time today.

## Managing the rules

- Configure notification schedules from the web dashboard alongside your tag settings.
- Decide which tags are important enough to trigger mobile alerts, set cooldowns between reminders, and pause notifications entirely when you need a break.

## Tips

- Keep the Android app signed in if you rely on background reminders; they pause automatically when you log out.
- During testing, shorten the interval to a few minutes to see how the workflow feels, then extend it once you are confident.
