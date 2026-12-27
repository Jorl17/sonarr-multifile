interface EpisodeNumbers {
  seasonNumber: number;
  episodeNumbers: number[];
}

/** For example 1x05, or 1x05-06 when one file contains both episodes. */
export default function getEpisodeName({
  seasonNumber,
  episodeNumbers,
}: EpisodeNumbers) {
  const numbers = episodeNumbers.map((n) => n.toString().padStart(2, '0'));

  return `${seasonNumber}x${numbers.join('-')}`;
}
