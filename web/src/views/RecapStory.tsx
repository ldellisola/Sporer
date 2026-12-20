import { useCallback, useEffect, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { useMediaQuery } from "../app/useMediaQuery";
import type { FitFeatures } from "../map/layers";
import { focusOf, type RecapCard } from "../recap/recapFacts";
import { RecapCardView } from "./RecapCardView";
import styles from "./RecapStory.module.css";

/** How long a card is shown before the story moves on by itself. */
export const CARD_MS = 6500;

/**
 * The recap told as a story, a card at a time, over the map: a tap on the right of the card (or →, or Space when paused) goes on, a tap on the
 * left (or ←) goes back, Escape or × closes it. It moves on by itself every few seconds, with a bar at the top for each card that fills as it
 * is shown, unless it is paused or the owner asked for less motion; it stops on the last card. The map is brought to what each card is about
 * (`onFocus`), and stays where the card before left it for a card about no place. The story is a modal dialog: the focus is in it until it
 * closes, and goes back to what opened it (`onClose`).
 */
export function RecapStory({
  cards,
  label,
  onFocus,
  onClose,
}: {
  cards: readonly RecapCard[];
  label: string;
  onFocus: (features: FitFeatures) => void;
  onClose: () => void;
}) {
  const [index, setIndex] = useState(0);
  const reduced = useMediaQuery("(prefers-reduced-motion: reduce)");
  const [paused, setPaused] = useState(reduced);
  const dialog = useRef<HTMLDivElement>(null);
  const last = cards.length - 1;
  const card = cards[Math.min(index, last)];

  const next = useCallback(() => setIndex((at) => Math.min(at + 1, last)), [last]);
  const previous = useCallback(() => setIndex((at) => Math.max(at - 1, 0)), []);

  useEffect(() => {
    dialog.current?.focus();
  }, []);

  // The map goes to what the card is about.
  const focus = card?.focus;
  useEffect(() => {
    if (focus !== undefined) onFocus(focusOf(focus));
  }, [focus, onFocus]);

  // On by itself, card after card, until the last.
  useEffect(() => {
    if (paused || index >= last) return;
    const timer = window.setTimeout(next, CARD_MS);
    return () => window.clearTimeout(timer);
  }, [paused, index, last, next]);

  if (card === undefined) return null;

  return createPortal(
    <div className={styles.backdrop}>
      <div
        ref={dialog}
        className={styles.story}
        role="dialog"
        aria-modal="true"
        aria-label={`Your recap: ${label}`}
        tabIndex={-1}
        data-tone={card.tone}
        onKeyDown={(event) => {
          if (event.key === "Escape") onClose();
          else if (event.key === "ArrowRight") next();
          else if (event.key === "ArrowLeft") previous();
          else if (event.key === " " && event.target === dialog.current) {
            event.preventDefault();
            setPaused((was) => !was);
          } else if (event.key === "Tab") {
            // The focus stays in the dialog: from its last control back to its first, and the other way round.
            const controls = [...(dialog.current?.querySelectorAll<HTMLElement>("button") ?? [])];
            const first = controls[0];
            const end = controls.at(-1);
            if (first === undefined || end === undefined) return;
            if (event.shiftKey && (document.activeElement === first || document.activeElement === dialog.current)) {
              event.preventDefault();
              end.focus();
            } else if (!event.shiftKey && document.activeElement === end) {
              event.preventDefault();
              first.focus();
            }
          }
        }}
      >
        <div className={styles.progress} aria-hidden="true">
          {cards.map((each, at) => (
            <span key={each.id} className={styles.segment}>
              <span
                className={styles.filled}
                data-state={at < index ? "done" : at === index ? (paused || reduced ? "held" : "running") : "waiting"}
                style={at === index ? { animationDuration: `${CARD_MS}ms` } : undefined}
              />
            </span>
          ))}
        </div>
        <div className={styles.controls}>
          <span className={styles.count} aria-live="polite">
            {index + 1} of {cards.length}
          </span>
          <button type="button" className={styles.control} aria-label={paused ? "Play" : "Pause"} onClick={() => setPaused((was) => !was)}>
            {paused ? "▶" : "❚❚"}
          </button>
          <button type="button" className={styles.control} aria-label="Close the recap" onClick={onClose}>
            ×
          </button>
        </div>
        <button type="button" className={`${styles.zone} ${styles.back}`} aria-label="Previous card" disabled={index === 0} onClick={previous} />
        <button type="button" className={`${styles.zone} ${styles.forward}`} aria-label="Next card" disabled={index === last} onClick={next} />
        <div key={card.id} className={styles.slide}>
          <RecapCardView card={card} onLeave={onClose} />
        </div>
        {index === last && (
          <button type="button" className={styles.again} onClick={() => setIndex(0)}>
            Play again
          </button>
        )}
      </div>
    </div>,
    document.body,
  );
}
