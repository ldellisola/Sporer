# Sporer v1.6.0

## New

- **The recap.** What a period adds up to, told like a year-end "wrapped" (the ✦ button of the top bar, `/recap/2026`):
  - trips and nights away from home, and the longest trip;
  - the distance, what it is like (round the Earth, to the Moon) and how it was travelled, mode by mode; the walking, in steps;
  - the cities and countries, and which of them were new; the cities of the nights away;
  - the flights and the longest of them; the places, the share of the time at home, the favourite place;
  - the furthest from home, the edges of the map (north, south, east, west), the biggest day, the busiest weekday and month, the time zones.
- **Any period.** This year, last year, the last 12 months, this month, all time, each year there is data for, or dates of your own, of any
  length (`/recap/all`, `/recap/2026-06`, `/recap/2025-07-01..2026-06-30`). A week, a month, a year or a range has "Recap this period" at the end of
  its panel.
- **Play your recap** tells it a card at a time: full screen on a phone, over the map on a wide window, where the map goes to the places each card
  is about. Tap the right for the next card and the left for the one before (or → and ←), Escape or × to close. It moves on by itself unless paused,
  or the device asks for less motion. A card opens what it is about: the trip, the place, the day.

## API

- `GET /api/recap?from=yyyy-MM-dd&to=yyyy-MM-dd`, or `?all=true`: the numbers of a period, with no limit of days (see the README).

## Upgrading

- No migration, and nothing is rebuilt: the recap reads what is stored.
- The app on the Home Screen picks the release up when it is next started. The native app has no recap yet.
