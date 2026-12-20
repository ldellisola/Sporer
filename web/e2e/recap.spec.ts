import type { Locator, Page } from "@playwright/test";
import { expect, test } from "./base";
import { mockApi } from "./mockApi";
import { sheetAtRest } from "./sheet";
import { fixTime } from "./today";
import recapFixture from "./fixtures/recap.json" with { type: "json" };

declare const process: { env: Record<string, string | undefined> }; // the specs run in Node, whose types the app does not take

/** Where the screenshots of the recap go, when they are asked for (`RECAP_SHOTS`): for a person to look at the cards, not for a verdict. */
const shots = process.env["RECAP_SHOTS"];

// The browser is in Oslo, and today is in the year of the fixture's recap.
test.use({ timezoneId: "Europe/Oslo" });

const isWide = (page: Page): boolean => page.viewportSize()!.width >= 900;
const details = (page: Page): Locator => page.getByRole(isWide(page) ? "complementary" : "region", { name: "Details" });
const map = (page: Page): Locator => page.getByRole("region", { name: "Map view" });

test("recap_button_opens_this_years_recap_and_plays_it_as_a_story", { tag: "@smoke" }, async ({ page }) => {
  await fixTime(page, "2026-10-24T08:00:00Z");
  const api = await mockApi(page);
  await page.goto("/day/2026-10-22");
  await expect(map(page)).toHaveAttribute("data-map-state", "ready");

  await page.getByRole("button", { name: "Recap" }).click();

  await expect(page).toHaveURL(/\/recap\/2026$/);
  await expect(page.getByRole("heading", { level: 1, name: "Recap · 2026" })).toBeVisible();
  await expect(details(page).getByText("That's 78% of the way round the Earth.")).toBeVisible();
  expect(api.requests).toContain("/api/recap?from=2026-01-01&to=2026-12-31");
  await expect(page.getByRole("button", { name: "Heat map" })).toBeVisible(); // a year is short enough for the heat
  if (shots) await page.screenshot({ path: `${shots}/panel-${test.info().project.name}.png` });

  await details(page).getByRole("button", { name: /Play your recap/ }).click();

  const story = page.getByRole("dialog", { name: "Your recap: 2026" });
  await expect(story).toBeVisible();
  await expect(story.getByText("1 of 18")).toBeVisible();
  await story.getByRole("button", { name: "Pause" }).click();
  for (let k = 0; k < 6; k++) await page.keyboard.press("ArrowRight");
  await expect(story.getByText("14 cities")).toBeVisible();
  if (shots) {
    await page.waitForTimeout(1500); // the map flies to the cities
    await page.screenshot({ path: `${shots}/story-${test.info().project.name}.png` });
  }

  await page.keyboard.press("Escape");
  await expect(story).toHaveCount(0);
  await expect(details(page).getByRole("button", { name: /Play your recap/ })).toBeFocused();
});

test("recap_of_all_time_asks_for_all_of_it_and_has_no_heat_beyond_400_days", async ({ page }) => {
  await fixTime(page, "2026-10-24T08:00:00Z");
  const api = await mockApi(page, {
    recap: (request) => {
      const all = new URL(request.url()).searchParams.get("all") === "true";
      return { json: { ...recapOf(all ? "2024-01-01" : "2026-01-01", "2026-10-24") } };
    },
  });
  await page.goto("/recap/all");

  await expect(page.getByRole("heading", { level: 1, name: "Recap · All time" })).toBeVisible();
  await expect(details(page).getByRole("button", { name: "All time", pressed: true })).toBeVisible();
  await expect(details(page).getByText("That's 78% of the way round the Earth.")).toBeVisible();
  expect(api.requests).toContain("/api/recap?all=true");
  await expect(page.getByRole("button", { name: "Heat map" })).toHaveCount(0);
});

test("a_period_links_to_its_recap", async ({ page }) => {
  await fixTime(page, "2026-10-24T08:00:00Z");
  await mockApi(page);
  await page.goto("/month/2026-09");
  await expect(details(page).getByText("No data for this period")).toBeVisible();
  if (!isWide(page)) {
    // The link is at the end of the panel: on a phone, the sheet is pulled up to it.
    const grip = page.getByRole("button", { name: "Resize panel" });
    await grip.click(); // half
    await grip.click(); // full
    await sheetAtRest(page);
  }

  await details(page).getByRole("button", { name: "Recap this period ›" }).click();

  await expect(page).toHaveURL(/\/recap\/2026-09$/);
  await expect(page.getByRole("heading", { level: 1, name: "Recap · September 2026" })).toBeVisible();
});

/** The fixture's recap, for other dates. */
function recapOf(from: string, to: string) {
  return { ...recapFixture, from, to };
}
