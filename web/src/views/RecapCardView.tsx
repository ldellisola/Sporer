import { navigate } from "../app/router";
import type { RecapCard } from "../recap/recapFacts";
import styles from "./RecapCardView.module.css";

/**
 * One card of a recap: its word or two, its big figure, its sentence, its bars and its lines, in its colour. `compact` is the card as the panel
 * lists it, small; without it, the card as the story shows it, filling the screen. `onShow` is a "Show on map" button, for a card about
 * places; its link opens what it is about, after `onLeave` (the story closes first).
 */
export function RecapCardView({
  card,
  compact = false,
  onShow,
  onLeave,
}: {
  card: RecapCard;
  compact?: boolean;
  onShow?: () => void;
  onLeave?: () => void;
}) {
  return (
    <article className={`${styles.card} ${compact ? styles.compact : styles.full}`} data-tone={card.tone} aria-roledescription="recap card">
      <p className={styles.kicker}>{card.kicker}</p>
      <p className={styles.big}>{card.big}</p>
      <p className={styles.line}>{card.line}</p>
      {card.bars !== undefined && card.bars.length > 0 && (
        <ul className={styles.bars}>
          {card.bars.map((bar) => (
            <li key={bar.label} className={styles.bar}>
              <span className={styles.barLabel}>{bar.label}</span>
              <span className={styles.track} aria-hidden="true">
                <span
                  className={styles.fill}
                  style={{ width: `${Math.max(2, Math.round(bar.share * 100))}%`, ...(bar.color === undefined ? {} : { background: bar.color }) }}
                />
              </span>
              <span className={styles.barValue}>{bar.value}</span>
            </li>
          ))}
        </ul>
      )}
      {card.details?.map((detail) => (
        <p key={detail} className={styles.detail}>
          {detail}
        </p>
      ))}
      {(onShow !== undefined || card.open !== undefined) && (
        <p className={styles.actions}>
          {onShow !== undefined && (
            <button type="button" className={styles.action} onClick={onShow}>
              Show on map
            </button>
          )}
          {card.open !== undefined && (
            <button
              type="button"
              className={styles.action}
              onClick={() => {
                onLeave?.();
                navigate(card.open!.route);
              }}
            >
              {card.open.label} ›
            </button>
          )}
        </p>
      )}
    </article>
  );
}
