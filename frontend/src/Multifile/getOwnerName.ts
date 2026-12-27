import { ChangedFile } from './CopyChangePreview';
import getEpisodeName from './getEpisodeName';

export default function getOwnerName(file: ChangedFile) {
  return `${file.title} ${getEpisodeName(file)}`;
}
