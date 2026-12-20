import { describe, expect, test } from "vitest";
import recapFixture from "../../e2e/fixtures/recap.json";
import type { RecapResponse } from "../api/types";
import { compareDistance, longDuration, percent, recapCards, roughSteps } from "./recapFacts";

const RECAP = recapFixture as RecapResponse;

/** A recap with nothing in it, as the server answers for a period with no data. */
const EMPTY: RecapResponse = {
  from: "2026-01-01",
  to: "2026-12-31",
  state: "done",
  firstDate: null,
  lastDate: null,
  days: { total: 0, withData: 0 },
  nights: { total: 0, away: 0, home: 0, unknown: 0 },
  trips: { count: 0, longest: null, list: [] },
  distance: { totalMeters: 0, movingSeconds: 0, moves: 0, byMode: [] },
  flights: { count: 0, meters: 0, longest: null },
  cities: { visited: 0, slept: 0, new: 0, top: [] },
  countries: { count: 0, new: 0, list: [] },
  places: { count: 0, new: 0, homeSeconds: 0, totalSeconds: 0, top: [], mostVisited: null },
  records: { biggestDay: null, mostWalked: null, furthest: null, north: null, south: null, east: null, west: null },
  timeZones: [],
  weekdays: [1, 2, 3, 4, 5, 6, 7].map((day) => ({ day, meters: 0, seconds: 0 })),
  months: [],
};

describe("recap cards", () => {
  test("recapCards_tells_a_full_year_in_order_each_card_in_a_colour_of_its_own_next_to_the_last", () => {
    const cards = recapCards(RECAP, "2026");

    expect(cards.map((card) => card.id)).toEqual([
      "intro",
      "distance",
      "modes",
      "walking",
      "trips",
      "longest-trip",
      "cities",
      "countries",
      "flights",
      "places",
      "favourite",
      "furthest",
      "extremes",
      "biggest-day",
      "weekdays",
      "months",
      "time-zones",
      "summary",
    ]);
    for (let k = 1; k < cards.length; k++) expect(cards[k]!.tone).not.toBe(cards[k - 1]!.tone);
  });

  test("recapCards_puts_the_numbers_into_words", () => {
    const byId = new Map(recapCards(RECAP, "2026").map((card) => [card.id, card]));

    expect(byId.get("intro")).toMatchObject({ big: "2026", line: "281 days on the map, 1 Jan – 31 Dec 2026." });
    expect(byId.get("distance")).toMatchObject({ big: "31,250 km", line: "That's 78% of the way round the Earth." });
    expect(byId.get("distance")!.details).toEqual(["Or 8% of the way to the Moon.", "7 days 2h on the move, in 1,342 moves."]);
    expect(byId.get("modes")).toMatchObject({ big: "flight", line: "79% of the distance." });
    expect(byId.get("modes")!.bars!.map((bar) => bar.label)).toEqual(["Flight", "Drive", "Train", "Walk", "Cycle"]);
    expect(byId.get("modes")!.bars![0]!.share).toBe(1);
    expect(byId.get("walking")).toMatchObject({ big: "760 km", line: "About 988,000 steps." });
    expect(byId.get("trips")).toMatchObject({ big: "3 trips", line: "8 nights away from home: 3% of your nights." });
    expect(byId.get("longest-trip")).toMatchObject({ big: "Lisbon & Sintra", open: { route: { view: "trip", id: "2026-09-12" } } });
    expect(byId.get("cities")).toMatchObject({ big: "14 cities", line: "6 cities for the first time." });
    expect(byId.get("cities")!.focus).toHaveLength(4);
    expect(byId.get("countries")).toMatchObject({ big: "4 countries", line: "2 new ones: Portugal, United States." });
    expect(byId.get("flights")!.details).toEqual(["The longest: Oslo → New York, 5,870 km on Thu 22 Oct 2026."]);
    expect(byId.get("places")!.details).toEqual(["75% of your time was at home."]);
    expect(byId.get("favourite")).toMatchObject({ big: "Office", line: "190 visits, 20 days 20h in all.", open: { route: { view: "place", id: 2 } } });
    expect(byId.get("furthest")).toMatchObject({ big: "5,880 km", line: "Hotel Chelsea, New York, on Thu 22 Oct 2026." });
    expect(byId.get("extremes")!.details).toEqual([
      "North: Cabin, Lillehammer",
      "South: Belém Tower, Lisbon",
      "East: Nyhavn, Copenhagen",
      "West: MoMA, New York",
    ]);
    expect(byId.get("weekdays")!.big).toBe("Thursdays");
    expect(byId.get("months")).toMatchObject({ big: "Oct 2026" });
    expect(byId.get("time-zones")!.details).toEqual(["Oslo · Copenhagen · Lisbon · New York"]);
  });

  test("recapCards_of_a_period_with_nothing_in_it_is_the_first_card_and_the_last", () => {
    const cards = recapCards(EMPTY, "2026");

    expect(cards.map((card) => card.id)).toEqual(["intro", "summary"]);
    expect(cards[0]!.line).toBe("Nothing on the map for this period yet.");
  });

  test("compareDistance_goes_from_marathons_to_the_Earth_and_the_Moon", () => {
    expect(compareDistance(0)).toEqual([]);
    expect(compareDistance(5000)).toEqual(["Every metre counts."]);
    expect(compareDistance(100_000)).toEqual(["That's 2 marathons, end to end."]);
    expect(compareDistance(4_007_500)).toEqual(["That's 10% of the way round the Earth.", "Or 1% of the way to the Moon."]);
    expect(compareDistance(80_150_000)).toEqual(["That's 2.0× round the Earth.", "Or 21% of the way to the Moon."]);
  });

  test("percent_and_roughSteps_round_as_a_card_says_them", () => {
    expect(percent(1, 3)).toBe("33%");
    expect(percent(1, 1000)).toBe("<1%");
    expect(percent(0, 10)).toBe("0%");
    expect(percent(5, 0)).toBe("0%");
    expect(roughSteps(1000)).toBe(1300);
    expect(roughSteps(10)).toBe(100);
    expect(roughSteps(18_400)).toBe(24_000);
    expect(longDuration(3600 * 30)).toBe("30h 0m");
    expect(longDuration(86_400 * 3)).toBe("3 days");
  });
});
