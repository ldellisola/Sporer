import type { RecapPlace, RecapResponse, RecapSpot } from "../api/types";
import type { Route } from "../app/router";
import { focusPoint, MODE_WORDS, modeColor, routeMode, type FitFeatures } from "../map/layers";
import { dateLabel, dateRangeLabel } from "../time/dates";
import { formatCount, formatDistance, formatDuration, formatInteger } from "../time/format";
import { UNNAMED } from "../views/placeNames";

// The recap as cards: each a fact of the period in a few words and one big figure, in the order the story tells them. What a number
// means is the server's (`GET /api/recap`); what is said of it, and what is left out because it would say nothing, is here.

/** The colour of a card. Each card has its own, in turn, so that two side by side never share one. */
export type RecapTone = "violet" | "orange" | "green" | "blue" | "pink" | "teal" | "yellow" | "red";

/** A bar of a card's chart: what it is, its figure as written, and how full it is (0 to 1 of the longest). `color` is its own, else the card's ink. */
export interface RecapBar {
  label: string;
  value: string;
  share: number;
  color?: string;
}

/** A position the map is brought to while a card is shown. */
export interface RecapPoint {
  lon: number;
  lat: number;
}

export interface RecapCard {
  /** What tells the card from the others, for React and the tests. */
  id: string;
  tone: RecapTone;
  /** A word or two over the figure: what the card is about. */
  kicker: string;
  /** The figure, written: "5,610 km", "3 trips", "Lisbon". */
  big: string;
  /** A sentence under it. */
  line: string;
  /** More lines, smaller. */
  details?: string[];
  bars?: RecapBar[];
  /** Where the map goes while the card is shown: none for a card that is about no place. */
  focus?: RecapPoint[];
  /** What a tap on the card's link opens, and what the link says. */
  open?: { route: Route; label: string };
}

/** The features the map is brought to for a card's points. */
export const focusOf = (points: readonly RecapPoint[]): FitFeatures => points.map((at) => focusPoint(at.lon, at.lat));

/** The Earth round the equator, and the Moon from the Earth, in metres: what a distance is compared with. */
const EARTH_METERS = 40_075_000;
const MOON_METERS = 384_400_000;
const MARATHON_METERS = 42_195;
/** About as many steps as a person of average height takes in a kilometre. */
const STEPS_PER_KM = 1_300;

/** A long time as a card says it: "7 days 2h" from two days up, else as the app writes a duration ("8h 32m"). */
export function longDuration(seconds: number): string {
  const days = Math.floor(seconds / 86_400);
  if (days < 2) return formatDuration(seconds);
  const hours = Math.floor((seconds % 86_400) / 3600);
  return hours > 0 ? `${formatInteger(days)} days ${hours}h` : `${formatInteger(days)} days`;
}

/** About how many steps a walk of `meters` is: to the hundred below ten thousand, to the thousand from there. */
export function roughSteps(meters: number): number {
  const steps = (meters / 1000) * STEPS_PER_KM;
  const unit = steps < 10_000 ? 100 : 1000;
  return Math.max(unit, Math.round(steps / unit) * unit);
}

const WEEKDAYS = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];
const MONTHS_SHORT = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];
const TONES: readonly RecapTone[] = ["violet", "orange", "green", "blue", "pink", "teal", "yellow", "red"];

/** A whole percentage: "18%", and "<1%" for a share that is there but rounds to nothing. */
export function percent(part: number, whole: number): string {
  if (whole <= 0 || part <= 0) return "0%";
  const value = (part * 100) / whole;
  return value < 1 ? "<1%" : `${Math.round(value)}%`;
}

/**
 * What a distance is like, in one sentence: times round the Earth from once round it, else the share of the way round, else marathons,
 * and the share of the way to the Moon, said as well once it is at least a hundredth of it. Nothing for no distance.
 */
export function compareDistance(meters: number): string[] {
  if (meters <= 0) return [];
  const said: string[] = [];
  if (meters >= EARTH_METERS) said.push(`That's ${(meters / EARTH_METERS).toFixed(1)}× round the Earth.`);
  else if (meters >= EARTH_METERS / 100) said.push(`That's ${percent(meters, EARTH_METERS)} of the way round the Earth.`);
  else if (meters >= MARATHON_METERS) said.push(`That's ${formatInteger(Math.floor(meters / MARATHON_METERS))} marathons, end to end.`);
  else said.push("Every metre counts.");
  if (meters >= MOON_METERS / 100) said.push(`Or ${percent(meters, MOON_METERS)} of the way to the Moon.`);
  return said;
}

/** What a place is called on a card: its name, else its city, else its country, else that it has none. */
const placeName = (place: { name: string | null; city: string | null; country: string | null }): string =>
  place.name ?? place.city ?? place.country ?? UNNAMED;

/** Where a spot is, in a few words: "Museum, Lisbon", or just the one name that it has. */
function spotName(spot: RecapSpot): string {
  const name = placeName(spot);
  const town = spot.city ?? spot.country;
  return town !== null && town !== name ? `${name}, ${town}` : name;
}

const point = (at: { lon: number; lat: number }): RecapPoint => ({ lon: at.lon, lat: at.lat });

const placeRoute = (place: { placeId?: number | null; id?: number }): Route | null => {
  const id = place.placeId ?? place.id ?? null;
  return id === null ? null : { view: "place", id };
};

/** Bars from some figures: each as a share of the largest. */
function barsOf<T>(items: readonly T[], amount: (item: T) => number, label: (item: T) => string, value: (item: T) => string, color?: (item: T) => string): RecapBar[] {
  const most = items.reduce((max, item) => Math.max(max, amount(item)), 0);
  return items.map((item) => ({
    label: label(item),
    value: value(item),
    share: most > 0 ? amount(item) / most : 0,
    ...(color === undefined ? {} : { color: color(item) }),
  }));
}

/**
 * The cards of a recap, in the order the story shows them, for a period called `label` ("2026", "All time"). A card whose figure would be
 * nothing (no trips, no flights, one time zone) is left out; the first card and the last are always there, so a period with nothing in it
 * is two cards that say so.
 */
export function recapCards(recap: RecapResponse, label: string): RecapCard[] {
  const cards: Omit<RecapCard, "tone">[] = [];
  const { days, nights, trips, distance, flights, cities, countries, places, records } = recap;

  cards.push({
    id: "intro",
    kicker: "Your recap",
    big: label,
    line:
      days.withData > 0
        ? `${formatCount(days.withData, "day")} on the map, ${dateRangeLabel(recap.from, recap.to)}.`
        : "Nothing on the map for this period yet.",
    details: days.total > 0 && days.withData < days.total ? [`${formatCount(days.total - days.withData, "day")} with no data.`] : undefined,
  });

  if (distance.totalMeters > 0) {
    cards.push({
      id: "distance",
      kicker: "You travelled",
      big: formatDistance(distance.totalMeters),
      line: compareDistance(distance.totalMeters)[0]!,
      details: [...compareDistance(distance.totalMeters).slice(1), `${longDuration(distance.movingSeconds)} on the move, in ${formatCount(distance.moves, "move")}.`],
    });

    const modes = distance.byMode.filter((mode) => mode.meters > 0);
    const top = modes[0];
    if (top !== undefined) {
      cards.push({
        id: "modes",
        kicker: "Mostly by",
        big: MODE_WORDS[routeMode(top.mode)].toLowerCase(),
        line: `${percent(top.meters, distance.totalMeters)} of the distance.`,
        bars: barsOf(
          modes,
          (mode) => mode.meters,
          (mode) => MODE_WORDS[routeMode(mode.mode)],
          (mode) => formatDistance(mode.meters),
          (mode) => modeColor(routeMode(mode.mode)),
        ),
      });
    }
  }

  const walk = distance.byMode.find((mode) => mode.mode === "walk");
  if (walk !== undefined && walk.meters > 0) {
    const most = records.mostWalked;
    cards.push({
      id: "walking",
      kicker: "On foot",
      big: formatDistance(walk.meters),
      line: `About ${formatInteger(roughSteps(walk.meters))} steps.`,
      details: most === null ? undefined : [`Your longest walking day: ${formatDistance(most.meters)} on ${dateLabel(most.date)}.`],
      open: most === null ? undefined : { route: { view: "day", date: most.date }, label: "See that day" },
    });
  }

  if (trips.count > 0) {
    const longest = trips.longest;
    cards.push({
      id: "trips",
      kicker: "You went away",
      big: formatCount(trips.count, "trip"),
      line: `${formatCount(nights.away, "night")} away from home: ${percent(nights.away, nights.total)} of your nights.`,
      details: trips.list.length > 1 ? [trips.list.map((trip) => trip.name).join(" · ")] : undefined,
      open: { route: { view: "trips" }, label: "All trips" },
    });
    if (longest !== null) {
      cards.push({
        id: "longest-trip",
        kicker: trips.count > 1 ? "Your longest trip" : "Your trip",
        big: longest.name,
        line: `${formatCount(longest.nights, "night")}, ${dateRangeLabel(longest.localStartDate, longest.localEndDate)}.`,
        details: longest.cities > 1 ? [`${formatCount(longest.cities, "city", "cities")} on the way.`] : undefined,
        open: { route: { view: "trip", id: longest.id }, label: "Open the trip" },
      });
    }
  }

  if (cities.visited > 0) {
    const top = cities.top.slice(0, 5);
    cards.push({
      id: "cities",
      kicker: "You were in",
      big: formatCount(cities.visited, "city", "cities"),
      line: cities.new > 0 ? `${formatCount(cities.new, "city", "cities")} for the first time.` : "All of them familiar.",
      details: [`You slept in ${formatCount(cities.slept, "city", "cities")}.`],
      bars: top.length > 0 ? barsOf(top, (city) => city.nights, (city) => city.name, (city) => formatCount(city.nights, "night")) : undefined,
      focus: top.length > 0 ? top.map(point) : undefined,
    });
  }

  if (countries.count > 1 || countries.new > 0) {
    cards.push({
      id: "countries",
      kicker: "Countries",
      big: formatCount(countries.count, "country", "countries"),
      line: countries.new > 0 ? `${formatCount(countries.new, "new one", "new ones")}: ${countries.list.filter((c) => c.new).map((c) => c.name).join(", ")}.` : "No new ones this time.",
      bars: barsOf(countries.list.slice(0, 6), (country) => country.days, (country) => country.name, (country) => formatCount(country.days, "day")),
    });
  }

  if (flights.count > 0) {
    const longest = flights.longest;
    const route = longest === null ? null : longest.from !== null && longest.to !== null ? `${longest.from} → ${longest.to}` : longest.to ?? longest.from;
    cards.push({
      id: "flights",
      kicker: "Up in the air",
      big: formatCount(flights.count, "flight"),
      line: `${formatDistance(flights.meters)} flown.`,
      details:
        longest === null
          ? undefined
          : [`The longest: ${route === null ? "" : `${route}, `}${formatDistance(longest.meters)} on ${dateLabel(longest.date)}.`],
      open: longest === null ? undefined : { route: { view: "day", date: longest.date }, label: "See that day" },
    });
  }

  if (places.count > 0) {
    const top: RecapPlace[] = places.top.slice(0, 5);
    cards.push({
      id: "places",
      kicker: "Places",
      big: formatCount(places.count, "place"),
      line: places.new > 0 ? `${formatCount(places.new, "place")} you had never been to.` : "Nowhere new: the old favourites.",
      details: places.totalSeconds > 0 ? [`${percent(places.homeSeconds, places.totalSeconds)} of your time was at home.`] : undefined,
      bars: top.length > 0 ? barsOf(top, (place) => place.seconds, placeName, (place) => longDuration(place.seconds)) : undefined,
      focus: top.length > 0 ? top.map(point) : undefined,
    });
  }

  const favourite = places.mostVisited;
  if (favourite !== null && favourite.visits > 1) {
    cards.push({
      id: "favourite",
      kicker: "Your go-to place",
      big: placeName(favourite),
      line: `${formatCount(favourite.visits, "visit")}, ${longDuration(favourite.seconds)} in all.`,
      details: favourite.city !== null && favourite.city !== placeName(favourite) ? [favourite.city] : undefined,
      focus: [point(favourite)],
      open: { route: { view: "place", id: favourite.id }, label: "Open the place" },
    });
  }

  const furthest = records.furthest;
  if (furthest !== null) {
    const opens = placeRoute(furthest);
    cards.push({
      id: "furthest",
      kicker: "The furthest from home",
      big: formatDistance(furthest.meters),
      line: `${spotName(furthest)}, on ${dateLabel(furthest.date)}.`,
      focus: [point(furthest)],
      open: opens === null ? undefined : { route: opens, label: "Open the place" },
    });
  }

  const ends: [string, RecapSpot | null][] = [
    ["North", records.north],
    ["South", records.south],
    ["East", records.east],
    ["West", records.west],
  ];
  const known = ends.flatMap(([word, spot]) => (spot === null ? [] : [[word, spot] as const]));
  if (known.length === 4 && new Set(known.map(([, spot]) => spotName(spot))).size > 1) {
    cards.push({
      id: "extremes",
      kicker: "The edges of your map",
      big: `${Math.abs(records.north!.lat - records.south!.lat).toFixed(1)}° north to south`,
      line: "As far as you got in every direction.",
      details: known.map(([word, spot]) => `${word}: ${spotName(spot)}`),
      focus: known.map(([, spot]) => point(spot)),
    });
  }

  const biggest = records.biggestDay;
  if (biggest !== null) {
    cards.push({
      id: "biggest-day",
      kicker: "Your biggest day",
      big: formatDistance(biggest.meters),
      line: `On ${dateLabel(biggest.date)}.`,
      open: { route: { view: "day", date: biggest.date }, label: "See that day" },
    });
  }

  const busiest = [...recap.weekdays].sort((a, b) => b.meters - a.meters || a.day - b.day)[0];
  if (busiest !== undefined && busiest.meters > 0) {
    cards.push({
      id: "weekdays",
      kicker: "Always on the go on",
      big: `${WEEKDAYS[busiest.day - 1]}s`,
      line: "The day of the week you moved the most.",
      bars: barsOf(recap.weekdays, (day) => day.meters, (day) => WEEKDAYS[day.day - 1]!.slice(0, 3), (day) => formatDistance(day.meters)),
    });
  }

  if (recap.months.length >= 3) {
    const months = recap.months.length > 12 ? recap.months.slice(-12) : recap.months;
    const top = [...recap.months].sort((a, b) => b.meters - a.meters || a.month.localeCompare(b.month))[0]!;
    if (top.meters > 0) {
      const name = (month: string) => `${MONTHS_SHORT[Number(month.slice(5, 7)) - 1]}${recap.months.length > 12 || month.slice(0, 4) !== recap.months[0]!.month.slice(0, 4) ? ` ${month.slice(2, 4)}` : ""}`;
      cards.push({
        id: "months",
        kicker: "Your busiest month",
        big: `${MONTHS_SHORT[Number(top.month.slice(5, 7)) - 1]} ${top.month.slice(0, 4)}`,
        line: `${formatDistance(top.meters)} travelled.`,
        details: recap.months.length > 12 ? ["The last 12 months:"] : undefined,
        bars: barsOf(months, (month) => month.meters, (month) => name(month.month), (month) => formatDistance(month.meters)),
      });
    }
  }

  if (recap.timeZones.length > 1) {
    cards.push({
      id: "time-zones",
      kicker: "Clocks changed",
      big: formatCount(recap.timeZones.length, "time zone"),
      line: "Every one you woke up in, or passed through.",
      details: [recap.timeZones.map((zone) => zone.split("/").at(-1)!.replaceAll("_", " ")).join(" · ")],
    });
  }

  cards.push({
    id: "summary",
    kicker: label,
    big: "That's a wrap",
    line: days.withData > 0 ? "Your period in numbers." : "Come back once there is something on the map.",
    details: [
      formatDistance(distance.totalMeters),
      formatCount(trips.count, "trip"),
      formatCount(nights.away, "night") + " away",
      formatCount(cities.visited, "city", "cities"),
      formatCount(countries.count, "country", "countries"),
      formatCount(places.count, "place"),
      formatCount(flights.count, "flight"),
    ],
  });

  return cards.map((card, index) => ({ ...card, tone: TONES[index % TONES.length]! }));
}
