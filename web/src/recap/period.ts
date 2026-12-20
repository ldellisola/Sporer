import { addDays, dateRangeLabel, isDate, isMonth, monthOf, periodRange } from "../time/dates";

/**
 * What a recap is of: all time, a year, a month, or a range of dates of the owner's choosing. Unlike the periods of the map, a recap has no
 * limit of days (it is numbers only, with nothing to draw), so a range may run over years.
 */
export type RecapPeriod =
  | { kind: "all" }
  | { kind: "year"; year: number }
  | { kind: "month"; month: string }
  | { kind: "range"; from: string; to: string };

const YEAR_PATTERN = /^\d{4}$/;

/**
 * The period of the argument of `/recap/…`, or null when it names none: `all`, `2026`, `2026-06` or `2026-01-01..2026-03-31` (a start that is
 * not after its end). A range of one date is a range; nothing is turned into another kind.
 */
export function parseRecapPeriod(arg: string): RecapPeriod | null {
  if (arg === "all") return { kind: "all" };
  if (YEAR_PATTERN.test(arg)) {
    const year = Number(arg);
    return year >= 1970 && year <= 2099 ? { kind: "year", year } : null;
  }
  if (isMonth(arg)) return arg >= "1970-01" && arg <= "2099-12" ? { kind: "month", month: arg } : null;
  const ends = arg.split("..");
  if (ends.length !== 2) return null;
  const [from, to] = ends as [string, string];
  if (!isDate(from) || !isDate(to) || from > to || from < "1970-01-01" || to > "2099-12-31") return null;
  return { kind: "range", from, to };
}

/** The argument of `/recap/…` for a period: what `parseRecapPeriod` reads back as the same one. */
export function formatRecapPeriod(period: RecapPeriod): string {
  switch (period.kind) {
    case "all":
      return "all";
    case "year":
      return String(period.year);
    case "month":
      return period.month;
    case "range":
      return `${period.from}..${period.to}`;
  }
}

/** The dates a period covers, both included, or null for all time (whose dates are the timeline's, which only the server knows). */
export function recapDates(period: RecapPeriod): { from: string; to: string } | null {
  switch (period.kind) {
    case "all":
      return null;
    case "year":
      return periodRange({ view: "year", year: period.year });
    case "month":
      return periodRange({ view: "month", month: period.month });
    case "range":
      return { from: period.from, to: period.to };
  }
}

const MONTH_NAMES = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];

/** What a period is called: "All time", "2026", "June 2026", "1 Jan – 31 Mar 2026". */
export function recapLabel(period: RecapPeriod): string {
  switch (period.kind) {
    case "all":
      return "All time";
    case "year":
      return String(period.year);
    case "month":
      return `${MONTH_NAMES[Number(period.month.slice(5, 7)) - 1]} ${period.month.slice(0, 4)}`;
    case "range":
      return dateRangeLabel(period.from, period.to, false);
  }
}

/** Whether two periods are the same one. */
export function samePeriod(a: RecapPeriod, b: RecapPeriod): boolean {
  return formatRecapPeriod(a) === formatRecapPeriod(b);
}

/** A choice of the picker: its label and the period it stands for. */
export interface RecapPreset {
  label: string;
  period: RecapPeriod;
}

/**
 * The periods the picker offers at once, on `today` (a date of the browser's zone): this year, last year, the last 12 months (up to today,
 * from the same day a year before, plus one), this month and all time.
 */
export function recapPresets(today: string): RecapPreset[] {
  const year = Number(today.slice(0, 4));
  const yearAgo = addDays(`${year - 1}${today.slice(4)}`.replace("-02-29", "-02-28"), 1);
  return [
    { label: "This year", period: { kind: "year", year } },
    { label: "Last year", period: { kind: "year", year: year - 1 } },
    { label: "Last 12 months", period: { kind: "range", from: yearAgo, to: today } },
    { label: "This month", period: { kind: "month", month: monthOf(today) } },
    { label: "All time", period: { kind: "all" } },
  ];
}

/** The years from the timeline's first date to its last, newest first: one chip each. None when the timeline is empty. */
export function recapYears(firstDate: string | null, lastDate: string | null): number[] {
  if (firstDate === null || lastDate === null) return [];
  const years: number[] = [];
  for (let year = Number(lastDate.slice(0, 4)); year >= Number(firstDate.slice(0, 4)); year--) years.push(year);
  return years;
}

/** The recap of the dates `from` to `to`: a whole year is that year, a whole month that month, anything else a range. */
export function recapPeriodOf(from: string, to: string): RecapPeriod {
  const year = from.slice(0, 4);
  if (from === `${year}-01-01` && to === `${year}-12-31`) return { kind: "year", year: Number(year) };
  const month = monthOf(from);
  const whole = periodRange({ view: "month", month });
  if (from === whole.from && to === whole.to) return { kind: "month", month };
  return { kind: "range", from, to };
}
