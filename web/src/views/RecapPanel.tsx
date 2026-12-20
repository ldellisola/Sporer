import { useId, useMemo, useRef, useState } from "react";
import { useRecap } from "../api/queries";
import { navigate } from "../app/router";
import type { FitFeatures } from "../map/layers";
import { recapDates, recapLabel, recapPresets, recapYears, samePeriod, type RecapPeriod } from "../recap/period";
import { focusOf, recapCards, type RecapCard } from "../recap/recapFacts";
import { isDate, today } from "../time/dates";
import { RecapCardView } from "./RecapCardView";
import styles from "./RecapPanel.module.css";
import { RecapStory } from "./RecapStory";
import rows from "./Rows.module.css";
import { ErrorState, Loading } from "./States";

/**
 * The owner's own dates: two date fields and a button that shows the recap of them. They start at the dates of the period on show (all time
 * has none to give: the timeline's, once they are known). A start after the end is put right by swapping the two.
 */
function CustomRange({ from, to }: { from: string; to: string }) {
  const [start, setStart] = useState(from);
  const [end, setEnd] = useState(to);
  const valid = isDate(start) && isDate(end) && start >= "1970-01-01" && end <= "2099-12-31";
  return (
    <form
      className={styles.custom}
      aria-label="Your own dates"
      onSubmit={(event) => {
        event.preventDefault();
        if (!valid) return;
        const [a, b] = start <= end ? [start, end] : [end, start];
        navigate({ view: "recap", period: { kind: "range", from: a, to: b } });
      }}
    >
      <label className={styles.field}>
        From
        <input type="date" value={start} min="1970-01-01" max="2099-12-31" onChange={(event) => setStart(event.target.value)} />
      </label>
      <label className={styles.field}>
        To
        <input type="date" value={end} min="1970-01-01" max="2099-12-31" onChange={(event) => setEnd(event.target.value)} />
      </label>
      <button type="submit" className={styles.show} disabled={!valid}>
        Show
      </button>
    </form>
  );
}

/**
 * The panel of a recap: the periods to pick from (this year, last year, the last 12 months, this month, all time, each year of the timeline, and
 * dates of the owner's own), the Play button that tells the recap as a story over the map (`RecapStory`), and the same cards as a list to read
 * at a glance. A card about places brings the map to them (`onFocus`).
 */
export function RecapPanel({ period, onFocus }: { period: RecapPeriod; onFocus: (features: FitFeatures) => void }) {
  const recap = useRecap(period);
  const label = recapLabel(period);
  const now = today();
  const presets = recapPresets(now);
  const data = recap.data;
  const years = recapYears(data?.firstDate ?? null, data?.lastDate ?? null);
  const cards = useMemo<RecapCard[]>(() => (data === undefined ? [] : recapCards(data, label)), [data, label]);
  const [playing, setPlaying] = useState(false);
  const playButton = useRef<HTMLButtonElement>(null);
  const heading = useId();
  const dates = recapDates(period) ?? (data === undefined ? { from: now, to: now } : { from: data.from, to: data.to });

  return (
    <>
      <h2 id={heading} className={rows.heading}>
        Recap · {label}
      </h2>
      <div className={styles.picker} role="group" aria-label="Period">
        {presets.map((preset) => (
          <button
            key={preset.label}
            type="button"
            className={styles.choice}
            aria-pressed={samePeriod(preset.period, period)}
            onClick={() => navigate({ view: "recap", period: preset.period })}
          >
            {preset.label}
          </button>
        ))}
        {years.map((year) => (
          <button
            key={year}
            type="button"
            className={styles.choice}
            aria-pressed={samePeriod({ kind: "year", year }, period)}
            onClick={() => navigate({ view: "recap", period: { kind: "year", year } })}
          >
            {year}
          </button>
        ))}
      </div>
      <details className={styles.more}>
        <summary>Pick your own dates</summary>
        <CustomRange key={`${dates.from}..${dates.to}`} from={dates.from} to={dates.to} />
      </details>

      {recap.isError && <ErrorState error={recap.error} onRetry={() => void recap.refetch()} />}
      {data === undefined ? (
        !recap.isError && <Loading message="Adding it all up…" />
      ) : (
        <>
          {data.state === "pending" && <p className={styles.note}>Some of this period is still being processed: the numbers may grow.</p>}
          <button ref={playButton} type="button" className={styles.play} onClick={() => setPlaying(true)}>
            <span aria-hidden="true">▶</span> Play your recap
          </button>
          <ul className={styles.cards} aria-labelledby={heading}>
            {cards.map((card) => (
              <li key={card.id}>
                <RecapCardView card={card} compact onShow={card.focus === undefined ? undefined : () => onFocus(focusOf(card.focus!))} />
              </li>
            ))}
          </ul>
          {playing && (
            <RecapStory
              cards={cards}
              label={label}
              onFocus={onFocus}
              onClose={() => {
                setPlaying(false);
                playButton.current?.focus();
              }}
            />
          )}
        </>
      )}
    </>
  );
}
