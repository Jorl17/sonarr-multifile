import Language from 'Language/Language';
import { QualityModel } from 'Quality/Quality';
import CustomFormat from 'typings/CustomFormat';
import MediaInfo from 'typings/MediaInfo';

/** One file with one or more episodes: the main file or an extra one. */
interface Version {
  id: string;
  seriesId: number;
  episodeIds: number[];
  isMain: boolean;
  relativePath: string;
  path: string;
  size: number;
  dateAdded: string;
  /** Missing when the copy is unknown. */
  copyId?: number | null;
  copySetByUser: boolean;
  keep: boolean;
  quality: QualityModel;
  customFormats: CustomFormat[];
  customFormatScore: number;
  languages: Language[];
  releaseGroup?: string;
  mediaInfo?: MediaInfo;
  missing: boolean;
}

/** An episode with its files, or several episodes when one file contains more
 * than one of them. */
export interface VersionOwner {
  seriesId: number;
  title: string;
  seasonNumber: number;
  episodeNumbers: number[];
  versions: Version[];
}

export type ReleaseOutcome = 'replace' | 'add' | 'refuse';

/** What happens to the files of the episode when a person picks a release. */
export interface ReleaseResult {
  outcome: ReleaseOutcome;
  copyId?: number | null;
  replaces: string[];
  /** The reason of a refusal. The other outcomes have no message. */
  message?: string;
}

export default Version;
