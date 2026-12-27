import { compact, uniq } from 'lodash';
import multifileText from './multifileText';
import Version from './Version';

/** A kind of file that a person wants to keep, for example "4K" from 2160p.
 * Its range ends below the next higher start. */
interface Copy {
  id: number;
  name: string;
  start: number;
  /** The start of the next higher copy. Missing for the highest one. */
  upTo?: number | null;
}

export const LOWEST_START = 0;

/** The possible starts, highest first. */
export const COPY_STARTS = [2160, 1080, 720, LOWEST_START];

export function getStartName(start: number) {
  return start === LOWEST_START ? multifileText('LowestStart') : `${start}p`;
}

type CopyRange = Pick<Copy, 'start' | 'upTo'>;

export function isInRange(resolution: number, { start, upTo }: CopyRange) {
  return resolution >= start && (!upTo || resolution < upTo);
}

/** The resolutions of a copy, for example "Up to 720p" or "720p to 1080p". */
export function getRangeName(range: CopyRange) {
  const { start, upTo } = range;
  const highest = COPY_STARTS.find((s) => isInRange(s, range));

  if (start === LOWEST_START) {
    if (!upTo) {
      return multifileText('RangeAll');
    }

    return highest
      ? multifileText('RangeUpTo', { resolution: getStartName(highest) })
      : multifileText('RangeBelow', { resolution: getStartName(upTo) });
  }

  return !highest || highest === start
    ? getStartName(start)
    : multifileText('RangeBetween', {
        from: getStartName(start),
        to: getStartName(highest),
      });
}

export interface CopiesSummary {
  /** The copies of an item with files of more than one copy. */
  copyIds: number[];
  hasUnknownCopy: boolean;
}

/** Sum up the files of some items, each with a list of its files. */
export function getCopiesSummary(items: Version[][]): CopiesSummary {
  const copyIds = items
    .map((versions) => uniq(compact(versions.map((v) => v.copyId))))
    .filter((ids) => ids.length > 1);

  return {
    copyIds: uniq(copyIds.flat()),
    hasUnknownCopy: items.some((versions) => versions.some((v) => !v.copyId)),
  };
}

export default Copy;
