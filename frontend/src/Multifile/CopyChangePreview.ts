export interface ChangedFile {
  seriesId: number;
  title: string;
  seasonNumber: number;
  episodeNumbers: number[];
  relativePath: string;
}

export interface FileWithNewCopy extends ChangedFile {
  fromCopyId?: number | null;
  /** Missing when the file has no copy after the change, because its size is
   * unknown. */
  toName?: string | null;
}

/** The effects of a changed list of copies on the files. The lists can be
 * shorter than the totals. */
interface CopyChangePreview {
  /** We send this when saving, because saving is refused when the library has
   * changed since the preview. */
  token: string;
  changesCopy: FileWithNewCopy[];
  totalChangesCopy: number;
  becomesKept: ChangedFile[];
  totalBecomesKept: number;
}

export function hasEffects({
  totalChangesCopy,
  totalBecomesKept,
}: CopyChangePreview) {
  return totalChangesCopy + totalBecomesKept > 0;
}

export default CopyChangePreview;
