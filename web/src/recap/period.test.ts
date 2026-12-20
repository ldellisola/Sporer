import { describe, expect, test } from "vitest";
import { parseRoute } from "../app/router";
import {
  formatRecapPeriod,
  parseRecapPeriod,
  recapDates,
  recapLabel,
  recapPeriodOf,
  recapPresets,
  recapYears,
  type RecapPeriod,
} from "./period";

describe("recap periods", () => {
  test("parseRecapPeriod_reads_all_time_a_year_a_month_and_a_range_and_formats_them_back", () => {
    const periods: [string, RecapPeriod][] = [
      ["all", { kind: "all" }],
      ["2026", { kind: "year", year: 2026 }],
      ["2026-06", { kind: "month", month: "2026-06" }],
      ["2024-03-01..2026-02-28", { kind: "range", from: "2024-03-01", to: "2026-02-28" }], // longer than the map's 400 days: a recap has no limit
      ["2026-05-05..2026-05-05", { kind: "range", from: "2026-05-05", to: "2026-05-05" }],
    ];
    for (const [arg, period] of periods) {
      expect(parseRecapPeriod(arg)).toEqual(period);
      expect(formatRecapPeriod(period)).toBe(arg);
    }
  });

  test("parseRecapPeriod_refuses_what_is_no_period", () => {
    for (const arg of ["", "everything", "1969", "2100", "26", "2026-13", "2026-02-30..2026-03-01", "2026-03-02..2026-03-01", "2026-01-01..", "2026-01-01..2026-01-02..2026-01-03"]) {
      expect(parseRecapPeriod(arg)).toBeNull();
    }
  });

  test("the_router_knows_the_recap_and_a_bare_recap_is_this_year", () => {
    expect(parseRoute("/recap", "2026-12-20")).toEqual({ view: "recap", period: { kind: "year", year: 2026 } });
    expect(parseRoute("/recap/all", "2026-12-20")).toEqual({ view: "recap", period: { kind: "all" } });
    expect(parseRoute("/recap/2025/", "2026-12-20")).toEqual({ view: "recap", period: { kind: "year", year: 2025 } });
    expect(parseRoute("/recap/nonsense", "2026-12-20")).toBeNull();
  });

  test("recapDates_and_recapLabel_say_what_a_period_covers", () => {
    expect(recapDates({ kind: "all" })).toBeNull();
    expect(recapDates({ kind: "year", year: 2026 })).toEqual({ from: "2026-01-01", to: "2026-12-31" });
    expect(recapDates({ kind: "month", month: "2024-02" })).toEqual({ from: "2024-02-01", to: "2024-02-29" });
    expect(recapLabel({ kind: "all" })).toBe("All time");
    expect(recapLabel({ kind: "year", year: 2026 })).toBe("2026");
    expect(recapLabel({ kind: "month", month: "2026-06" })).toBe("June 2026");
    expect(recapLabel({ kind: "range", from: "2026-01-01", to: "2026-03-31" })).toBe("1 Jan – 31 Mar 2026");
  });

  test("recapPresets_are_this_year_last_year_the_last_12_months_this_month_and_all_time", () => {
    expect(recapPresets("2026-12-20")).toEqual([
      { label: "This year", period: { kind: "year", year: 2026 } },
      { label: "Last year", period: { kind: "year", year: 2025 } },
      { label: "Last 12 months", period: { kind: "range", from: "2025-12-21", to: "2026-12-20" } },
      { label: "This month", period: { kind: "month", month: "2026-12" } },
      { label: "All time", period: { kind: "all" } },
    ]);
    // A leap day has no day a year before it: the year before is counted from the day after the 28th.
    expect(recapPresets("2028-02-29")[2]!.period).toEqual({ kind: "range", from: "2027-03-01", to: "2028-02-29" });
  });

  test("recapYears_lists_the_years_of_the_timeline_newest_first", () => {
    expect(recapYears("2024-11-02", "2026-10-24")).toEqual([2026, 2025, 2024]);
    expect(recapYears(null, null)).toEqual([]);
  });

  test("recapPeriodOf_makes_a_whole_year_or_month_one_and_anything_else_a_range", () => {
    expect(recapPeriodOf("2026-01-01", "2026-12-31")).toEqual({ kind: "year", year: 2026 });
    expect(recapPeriodOf("2026-02-01", "2026-02-28")).toEqual({ kind: "month", month: "2026-02" });
    expect(recapPeriodOf("2026-10-19", "2026-10-25")).toEqual({ kind: "range", from: "2026-10-19", to: "2026-10-25" });
  });
});
