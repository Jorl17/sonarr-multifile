import React, { ReactNode } from 'react';
import CopiesSign from './CopiesSign';
import { useEpisodeCopies, useSeriesCopies } from './useMultifile';
import styles from './EpisodeCopiesSign.css';

interface EpisodeWithCopiesProps {
  episodeId: number;
  children: ReactNode;
}

/** The title of an episode with the signs next to it. */
export function EpisodeWithCopies({
  episodeId,
  children,
}: EpisodeWithCopiesProps) {
  return (
    <div className={styles.title}>
      {children}
      <CopiesSign {...useEpisodeCopies(episodeId)} className={styles.sign} />
    </div>
  );
}

interface SeriesCopiesSignProps {
  seriesId: number;
  isOnPoster?: boolean;
}

export function SeriesCopiesSign({
  seriesId,
  isOnPoster = false,
}: SeriesCopiesSignProps) {
  return (
    <CopiesSign
      {...useSeriesCopies(seriesId)}
      className={isOnPoster ? styles.poster : styles.sign}
    />
  );
}
