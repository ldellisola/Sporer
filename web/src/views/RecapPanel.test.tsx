import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { act, fireEvent, render, screen, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import recapFixture from "../../e2e/fixtures/recap.json";
import type { RecapResponse } from "../api/types";
import type { RecapPeriod } from "../recap/period";
import { RecapPanel } from "./RecapPanel";
import { CARD_MS } from "./RecapStory";

const RECAP = recapFixture as RecapResponse;

/** Answers every recap with the fixture; returns the paths asked for. */
function stubApi(): string[] {
  const paths: string[] = [];
  vi.stubGlobal(
    "fetch",
    vi.fn(async (path: string) => {
      paths.push(path);
      return Response.json(RECAP);
    }),
  );
  return paths;
}

function mount(period: RecapPeriod, onFocus = vi.fn()) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(
    <QueryClientProvider client={client}>
      <RecapPanel period={period} onFocus={onFocus} />
    </QueryClientProvider>,
  );
  return onFocus;
}

/** Whether the motion the owner asked for is less: `matchMedia` answers it. */
function preferLessMotion(reduce: boolean) {
  vi.stubGlobal("matchMedia", (query: string) => ({
    matches: reduce && query.includes("reduce"),
    media: query,
    addEventListener: () => undefined,
    removeEventListener: () => undefined,
  }));
}

beforeEach(() => {
  window.history.replaceState(null, "", "/recap/2026");
  preferLessMotion(false);
});

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

describe("RecapPanel", () => {
  test("RecapPanel_asks_for_the_period_and_lists_its_cards", async () => {
    const paths = stubApi();

    mount({ kind: "year", year: 2026 });

    expect(await screen.findByText("That's 78% of the way round the Earth.")).toBeInTheDocument();
    expect(paths).toEqual(["/api/recap?from=2026-01-01&to=2026-12-31"]);
    expect(screen.getByRole("heading", { name: "Recap · 2026" })).toBeInTheDocument();
    // A card of its own, each: the bars of a card are a list in it.
    expect(screen.getByRole("list", { name: "Recap · 2026" }).children).toHaveLength(18);
  });

  test("RecapPanel_of_all_time_asks_for_all_of_it", async () => {
    const paths = stubApi();

    mount({ kind: "all" });

    await screen.findByText("That's 78% of the way round the Earth.");
    expect(paths).toEqual(["/api/recap?all=true"]);
  });

  test("RecapPanel_offers_the_presets_and_each_year_of_the_timeline_and_goes_to_the_one_picked", async () => {
    stubApi();
    mount({ kind: "year", year: 2026 });
    await screen.findByText("That's 78% of the way round the Earth.");

    const picker = screen.getByRole("group", { name: "Period" });
    // 2026 is both "This year" (on the test's clock or not) and a year of the timeline: the year chip is pressed.
    expect(within(picker).getByRole("button", { name: "2026", pressed: true })).toBeInTheDocument();
    expect(within(picker).getByRole("button", { name: "2025" })).toBeInTheDocument();

    fireEvent.click(within(picker).getByRole("button", { name: "All time" }));
    expect(window.location.pathname).toBe("/recap/all");
    fireEvent.click(within(picker).getByRole("button", { name: "2025" }));
    expect(window.location.pathname).toBe("/recap/2025");
  });

  test("RecapPanel_takes_dates_of_the_owners_own_and_swaps_them_when_they_are_the_wrong_way_round", async () => {
    stubApi();
    mount({ kind: "year", year: 2026 });
    await screen.findByText("That's 78% of the way round the Earth.");

    const form = screen.getByRole("form", { name: "Your own dates" });
    fireEvent.change(within(form).getByLabelText("From"), { target: { value: "2026-06-30" } });
    fireEvent.change(within(form).getByLabelText("To"), { target: { value: "2025-07-01" } });
    fireEvent.click(within(form).getByRole("button", { name: "Show" }));

    expect(window.location.pathname).toBe("/recap/2025-07-01..2026-06-30");
  });

  test("RecapPanel_card_about_places_shows_them_on_the_map", async () => {
    stubApi();
    const onFocus = mount({ kind: "year", year: 2026 });
    await screen.findByText("That's 78% of the way round the Earth.");

    const cities = screen.getAllByText("14 cities")[0]!.closest("article")!; // the cities' card, and the summary's line after it
    fireEvent.click(within(cities).getByRole("button", { name: "Show on map" }));

    expect(onFocus).toHaveBeenCalledTimes(1);
    expect(onFocus.mock.calls[0]![0]).toHaveLength(4);
  });
});

describe("RecapStory", () => {
  async function play() {
    stubApi();
    const onFocus = mount({ kind: "year", year: 2026 });
    await screen.findByText("That's 78% of the way round the Earth.");
    fireEvent.click(screen.getByRole("button", { name: /Play your recap/ }));
    return { onFocus, dialog: screen.getByRole("dialog", { name: "Your recap: 2026" }) };
  }

  test("RecapStory_opens_on_the_first_card_and_steps_with_taps_and_keys", async () => {
    const { dialog } = await play();

    expect(dialog).toHaveFocus();
    expect(within(dialog).getByText("1 of 18")).toBeInTheDocument();
    expect(within(dialog).getByRole("button", { name: "Previous card" })).toBeDisabled();

    fireEvent.click(within(dialog).getByRole("button", { name: "Next card" }));
    expect(within(dialog).getByText("2 of 18")).toBeInTheDocument();
    expect(within(dialog).getByText("31,250 km")).toBeInTheDocument();

    fireEvent.keyDown(dialog, { key: "ArrowRight" });
    expect(within(dialog).getByText("3 of 18")).toBeInTheDocument();
    fireEvent.keyDown(dialog, { key: "ArrowLeft" });
    fireEvent.keyDown(dialog, { key: "ArrowLeft" });
    fireEvent.keyDown(dialog, { key: "ArrowLeft" }); // no further back than the first
    expect(within(dialog).getByText("1 of 18")).toBeInTheDocument();
  });

  test("RecapStory_moves_on_by_itself_until_paused", async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true }); // before the story starts its timer; the clock still runs for what the test waits on
    const { dialog } = await play();

    act(() => vi.advanceTimersByTime(CARD_MS));
    expect(within(dialog).getByText("2 of 18")).toBeInTheDocument();

    fireEvent.click(within(dialog).getByRole("button", { name: "Pause" }));
    act(() => vi.advanceTimersByTime(CARD_MS * 3));
    expect(within(dialog).getByText("2 of 18")).toBeInTheDocument();

    fireEvent.click(within(dialog).getByRole("button", { name: "Play" }));
    act(() => vi.advanceTimersByTime(CARD_MS));
    expect(within(dialog).getByText("3 of 18")).toBeInTheDocument();
  });

  test("RecapStory_holds_still_for_an_owner_who_asked_for_less_motion", async () => {
    preferLessMotion(true);
    vi.useFakeTimers({ shouldAdvanceTime: true });
    const { dialog } = await play();

    act(() => vi.advanceTimersByTime(CARD_MS * 3));

    expect(within(dialog).getByText("1 of 18")).toBeInTheDocument();
    expect(within(dialog).getByRole("button", { name: "Play" })).toBeInTheDocument();
  });

  test("RecapStory_brings_the_map_to_what_a_card_is_about", async () => {
    const { dialog, onFocus } = await play();
    onFocus.mockClear();

    // Intro, distance, modes, walking, trips, longest trip: none is about a place. The cities' card is.
    for (let k = 0; k < 6; k++) fireEvent.keyDown(dialog, { key: "ArrowRight" });

    expect(within(dialog).getByText("14 cities")).toBeInTheDocument();
    expect(onFocus).toHaveBeenCalledTimes(1);
    expect(onFocus.mock.calls[0]![0]).toHaveLength(4);
  });

  test("RecapStory_closes_with_Escape_and_gives_the_focus_back_to_Play", async () => {
    const { dialog } = await play();

    fireEvent.keyDown(dialog, { key: "Escape" });

    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Play your recap/ })).toHaveFocus();
  });

  test("RecapStory_link_closes_it_and_opens_what_the_card_is_about", async () => {
    const { dialog } = await play();
    for (let k = 0; k < 5; k++) fireEvent.keyDown(dialog, { key: "ArrowRight" });

    fireEvent.click(within(dialog).getByRole("button", { name: "Open the trip ›" }));

    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(window.location.pathname).toBe("/trip/2026-09-12");
  });
});
