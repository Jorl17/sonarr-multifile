import formatBytes from 'Utilities/Number/formatBytes';
import { useTotalSize } from './useMultifile';

interface TotalSizeProps {
  seriesId: number;
  seasonNumber?: number;
  officialSize: number;
}

function TotalSize({ seriesId, seasonNumber, officialSize }: TotalSizeProps) {
  return formatBytes(useTotalSize(seriesId, officialSize, seasonNumber));
}

export default TotalSize;
